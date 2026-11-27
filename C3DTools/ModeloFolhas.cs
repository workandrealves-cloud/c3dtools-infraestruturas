using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace C3DTools
{
    /// <summary>
    /// Folhas a partir de um layout de um DWG do gabinete (moldura, legenda e logótipos tal e qual).
    /// Configuração em Documentos\C3DTools\C3DTools_folhas.json:
    ///   ModeloDWG: DWG com os layouts-modelo; Layouts: formato -> nome do layout (ex.: "A0": "03 - Plong");
    ///   PastaLogos: onde procurar as imagens dos logótipos se o caminho guardado no DWG não existir.
    /// A área de desenho é a polilinha da layer de moldura (CamadaMoldura); os campos da legenda são
    /// encontrados pelos rótulos ("Desenho:", "Data", "esc.", "Número", "Versão", ...).
    /// </summary>
    public class ModeloFolhas
    {
        public string ModeloDWG { get; set; } = "";
        public Dictionary<string, string> Layouts { get; set; } = new() { ["A0"] = "", ["A1"] = "" };
        public string CamadaMoldura { get; set; } = "0_Folha";
        public string PastaLogos { get; set; } = "";
        /// Referencial de arquitetura anexado como XREF por baixo das redes (vazio: procura *ARQ*.dwg numa pasta XREF junto do desenho).
        public string PlantaBase { get; set; } = "";

        // --- modelos por especialidade (ex.: "Gas": legenda do gabinete), com o mesmo formato ---
        public Dictionary<string, ModeloFolhas> Especialidades { get; set; } = new();
        public double Escala { get; set; } = 1;                  // mm por unidade do layout-modelo (ex.: 10 se estiver em cm)
        public double[] Origem { get; set; } = null;             // canto inferior esquerdo da folha no layout-modelo
        public double[] AreaFixa { get; set; } = null;           // área de desenho em mm [x, y, largura, altura] (já convertida)
        public Dictionary<string, string> Substituir { get; set; } = null;   // texto do modelo -> campo (desenho, escala, data, numero, versao, vazio)
        public string NomeLayout { get; set; } = null;           // ex.: "PL-GC-01-{0:000}-V0-R0"
        public Dictionary<string, double[]> Caixas { get; set; } = null;  // zonas do modelo em mm: "Simbologia", "Localizacao"

        /// Retângulo absoluto (coordenadas do layout) de uma caixa do modelo, se existir.
        public (double x, double y, double w, double h)? Caixa(string nome) =>
            Caixas != null && Caixas.TryGetValue(nome, out var c) && c?.Length == 4 ? (OrigemP.X + c[0], OrigemP.Y + c[1], c[2], c[3]) : null;

        /// Especialidade das folhas que estão a ser criadas (definida pelo comando).
        public static string EspecialidadeAtual;

        static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static string Pasta => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "C3DTools");

        /// Caminhos relativos à pasta C3DTools; um caminho absoluto que não exista neste PC (configuração copiada
        /// de outro computador) é procurado pelo nome na subpasta indicada.
        static string Resolver(string p, string sub)
        {
            if (string.IsNullOrWhiteSpace(p)) return p;
            if (!Path.IsPathRooted(p)) return Path.GetFullPath(Path.Combine(Pasta, p));
            if (File.Exists(p) || Directory.Exists(p)) return p;
            var alt = Path.Combine(Pasta, sub, Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            return File.Exists(alt) || Directory.Exists(alt) ? alt : (Directory.Exists(Path.Combine(Pasta, sub)) && sub == "logos" ? Path.Combine(Pasta, sub) : p);
        }

        public static ModeloFolhas Carregar()
        {
            var f = Path.Combine(Pasta, "C3DTools_folhas.json");
            try
            {
                if (File.Exists(f))
                {
                    var m = JsonSerializer.Deserialize<ModeloFolhas>(File.ReadAllText(f), Opts) ?? new ModeloFolhas();
                    if (EspecialidadeAtual != null && m.Especialidades != null && m.Especialidades.TryGetValue(EspecialidadeAtual, out var esp) && esp != null)
                    {
                        if (string.IsNullOrWhiteSpace(esp.PastaLogos)) esp.PastaLogos = m.PastaLogos;
                        m = esp;
                    }
                    m.ModeloDWG = Resolver(m.ModeloDWG, "Modelos");
                    m.PastaLogos = Resolver(m.PastaLogos, "logos");
                    return m;
                }
                Directory.CreateDirectory(Pasta);
                File.WriteAllText(f, JsonSerializer.Serialize(new ModeloFolhas(), Opts));
            }
            catch { }
            return new ModeloFolhas();
        }

        /// Campo PlantaBase do nivel de topo de C3DTools_folhas.json (comum a todas as especialidades).
        public static string PlantaBaseConfig()
        {
            try
            {
                var f = Path.Combine(Pasta, "C3DTools_folhas.json");
                if (!File.Exists(f)) return null;
                return JsonSerializer.Deserialize<ModeloFolhas>(File.ReadAllText(f), Opts)?.PlantaBase;
            }
            catch { return null; }
        }

        public string LayoutPara(string formato) =>
            Layouts == null ? null
            : Layouts.TryGetValue((formato ?? "A1").ToUpperInvariant(), out var n) && !string.IsNullOrWhiteSpace(n) ? n
            : Layouts.TryGetValue("*", out var t) && !string.IsNullOrWhiteSpace(t) ? t : null;

        // a folha fica com o canto inferior esquerdo no mesmo ponto do modelo (a área de impressão do layout
        // copiado continua a começar aí) e passa a estar em mm
        Point3d OrigemP => Origem == null ? Point3d.Origin : new Point3d(Origem[0], Origem[1], 0);
        Matrix3d ParaMm => Matrix3d.Scaling(Escala, OrigemP);
        bool Converter => Math.Abs(Escala - 1) > 1e-9 || Origem != null;

        public bool Ativo(string formato) => !string.IsNullOrWhiteSpace(ModeloDWG) && File.Exists(ModeloDWG) && LayoutPara(formato) != null;

        // ---------------- base de dados do modelo (aberta uma vez por comando) ----------------

        static Database fonte; static string fonteCaminho;

        public static void Fechar() { try { fonte?.Dispose(); } catch { } fonte = null; fonteCaminho = null; }

        Database Fonte()
        {
            if (fonte != null && fonteCaminho == ModeloDWG) return fonte;
            Fechar();
            var db = new Database(false, true);
            db.ReadDwgFile(ModeloDWG, FileOpenMode.OpenForReadAndAllShare, true, "");
            db.CloseInput(true);
            fonte = db; fonteCaminho = ModeloDWG;
            return db;
        }

        (Layout lay, ObjectId btr) LayoutFonte(Transaction trF, string nome)
        {
            var dict = (DBDictionary)trF.GetObject(Fonte().LayoutDictionaryId, OpenMode.ForRead);
            foreach (DBDictionaryEntry e in dict)
                if (e.Key.Equals(nome, StringComparison.OrdinalIgnoreCase))
                {
                    var l = (Layout)trF.GetObject(e.Value, OpenMode.ForRead);
                    return (l, l.BlockTableRecordId);
                }
            return (null, ObjectId.Null);
        }

        /// Área de desenho (mm de papel, coordenadas do layout) = polilinha da layer de moldura.
        public (double x, double y, double w, double h)? Area(string formato)
        {
            if (AreaFixa != null && AreaFixa.Length == 4) return (OrigemP.X + AreaFixa[0], OrigemP.Y + AreaFixa[1], AreaFixa[2], AreaFixa[3]);
            var nome = LayoutPara(formato);
            if (nome == null) return null;
            using var trF = Fonte().TransactionManager.StartTransaction();
            var (lay, btrId) = LayoutFonte(trF, nome);
            if (lay == null) return null;
            Extents3d? melhor = null; double areaMax = 0;
            foreach (ObjectId id in (BlockTableRecord)trF.GetObject(btrId, OpenMode.ForRead))
            {
                if (!(trF.GetObject(id, OpenMode.ForRead) is Polyline pl)) continue;
                if (!pl.Layer.Equals(CamadaMoldura, StringComparison.OrdinalIgnoreCase)) continue;
                var ex = pl.GeometricExtents;
                double a = (ex.MaxPoint.X - ex.MinPoint.X) * (ex.MaxPoint.Y - ex.MinPoint.Y);
                if (a > areaMax) { areaMax = a; melhor = ex; }
            }
            if (melhor == null) return null;
            var e2 = melhor.Value;
            return (e2.MinPoint.X + 3, e2.MinPoint.Y + 3, e2.MaxPoint.X - e2.MinPoint.X - 6, e2.MaxPoint.Y - e2.MinPoint.Y - 6);
        }

        /// Copia o layout-modelo para um layout novo e preenche os campos da legenda.
        public BlockTableRecord CriarFolha(Database db, Transaction tr, string nomeNovo, string formato, Legenda L,
                                           string desenho, string escala, int nr, int total, Action<string> log)
        {
            var lm = LayoutManager.Current;
            if (!string.IsNullOrWhiteSpace(NomeLayout)) nomeNovo = string.Format(NomeLayout, nr);
            var layId = lm.CreateLayout(nomeNovo);
            var lay = (Layout)tr.GetObject(layId, OpenMode.ForWrite);
            var ids = new ObjectIdCollection();
            string pastaModelo = Path.GetDirectoryName(ModeloDWG);
            using (var trF = Fonte().TransactionManager.StartTransaction())
            {
                var (src, btrId) = LayoutFonte(trF, LayoutPara(formato));
                try { lay.CopyFrom(src); } catch (System.Exception ex) { log($"AVISO: configuracao de impressao do modelo nao copiada ({ex.Message})"); }
                foreach (ObjectId id in (BlockTableRecord)trF.GetObject(btrId, OpenMode.ForRead))
                    if (!(trF.GetObject(id, OpenMode.ForRead) is Viewport)) ids.Add(id);
                trF.Commit();
            }
            try { lm.CurrentLayout = nomeNovo; } catch { }
            var ps = (BlockTableRecord)tr.GetObject(lay.BlockTableRecordId, OpenMode.ForWrite);
            // o viewport automático (model space) não interessa: o desenho é feito na folha
            foreach (ObjectId id in ps)
                if (tr.GetObject(id, OpenMode.ForRead) is Viewport v && v.Number != 1) { v.UpgradeOpen(); v.Erase(); }
            var map = new IdMapping();
            Fonte().WblockCloneObjects(ids, ps.ObjectId, map, DuplicateRecordCloning.Ignore, false);

            // layout-modelo noutras unidades (ex.: cm): converte-se para mm com a folha na origem e imprime-se a 1:1
            if (Converter)
            {
                var m = ParaMm;
                foreach (IdPair par in map)
                    if (par.IsCloned && par.IsPrimary && tr.GetObject(par.Value, OpenMode.ForRead) is Entity ent && ent.OwnerId == ps.ObjectId)
                    { ent.UpgradeOpen(); ent.TransformBy(m); }
                Folhas.ImpressaoMm(lay, formato, log, nr);
            }

            // xrefs (ex.: legenda do gabinete) com caminho relativo ao DWG-modelo
            var xrefs = new ObjectIdCollection();
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            foreach (ObjectId bid in bt)
            {
                var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead);
                if (!b.IsFromExternalReference || b.IsResolved) continue;
                string p = b.PathName ?? "";
                // caminho relativo ao próprio desenho (ex.: planta base ..\XREF\...-ARQ.dwg): fica como está
                try { if (!Path.IsPathRooted(p) && !string.IsNullOrEmpty(db.Filename) && File.Exists(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(db.Filename), p)))) continue; } catch { }
                var cand = new[] { p, Path.GetFullPath(Path.Combine(pastaModelo, p)), Path.Combine(pastaModelo, Path.GetFileName(p)), Path.Combine(Pasta, "XREF", Path.GetFileName(p)) };
                var ok = cand.FirstOrDefault(x => { try { return File.Exists(x); } catch { return false; } });
                if (ok == null) { log($"AVISO: xref nao encontrado: {p}"); continue; }
                b.UpgradeOpen(); b.PathName = ok; xrefs.Add(bid);
            }
            if (xrefs.Count > 0) try { db.ReloadXrefs(xrefs); } catch (System.Exception ex) { log($"AVISO: xref nao recarregado ({ex.Message})"); }

            // imagens (logótipos): caminhos relativos ao DWG-modelo ou na pasta de logótipos
            foreach (ObjectId id in ps)
            {
                if (!(tr.GetObject(id, OpenMode.ForRead) is RasterImage img) || img.ImageDefId.IsNull) continue;
                var def = (RasterImageDef)tr.GetObject(img.ImageDefId, OpenMode.ForWrite);
                string orig = def.SourceFileName ?? "";
                log($"imagem do modelo: {orig} (existe={File.Exists(orig)}, carregada={def.IsLoaded})");
                if (File.Exists(orig)) continue;
                var cand = new List<string>();
                string nomeF = Path.GetFileName(orig.Replace('/', '\\'));
                if (!Path.IsPathRooted(orig)) cand.Add(Path.GetFullPath(Path.Combine(pastaModelo, orig)));
                foreach (var pasta in new[] { PastaLogos, Path.Combine(pastaModelo, "logos"), Path.Combine(Pasta, "logos") })
                    if (!string.IsNullOrWhiteSpace(pasta))
                    {
                        cand.Add(Path.Combine(pasta, nomeF));
                        cand.Add(Path.Combine(pasta, Path.ChangeExtension(nomeF, ".png")));
                    }
                var ok = cand.FirstOrDefault(File.Exists);
                if (ok != null) { try { def.SourceFileName = ok; def.ActiveFileName = ok; def.Load(); } catch (System.Exception ex) { log($"AVISO: imagem {ok}: {ex.Message}"); } log($"logo: {orig} -> {ok} (carregada={def.IsLoaded})"); }
                else log($"AVISO: imagem do modelo nao encontrada: {orig}");
            }

            PreencherCampos(tr, ps, LegendaCompleta(db, L), desenho, escala, nr, total);
            return ps;
        }

        // ---------------- campos da legenda ----------------

        static string TextoDe(Entity e) => e is DBText t ? t.TextString : e is MText m ? m.Text : null;
        static Point3d PosDe(Entity e) => e is DBText t ? t.Position : ((MText)e).Location;

        static void Escrever(Entity e, string valor)
        {
            e.UpgradeOpen();
            if (e is DBText t) t.TextString = valor;
            else if (e is MText m) { m.Contents = valor.Replace("\n", "\\P"); if (valor.Length > 40 && (m.Width < 1 || m.Width > 98)) m.Width = 98; }   // textos longos partem dentro da legenda
        }

        /// Campos da obra vazios na legenda da especialidade: vão-se buscar aos dados da operação (C3DTools_memorias.json,
        /// na pasta do desenho), comuns a todas as especialidades. Não altera a legenda gravada nos critérios.
        static Legenda LegendaCompleta(Database db, Legenda L)
        {
            var r = L == null ? new Legenda() : new Legenda { Requerente = L.Requerente, Local = L.Local, Concelho = L.Concelho, Projeto = L.Projeto, Desenho = L.Desenho, Tecnico = L.Tecnico, Data = L.Data, Numero = L.Numero, Versao = L.Versao };
            try
            {
                var pasta = Path.GetDirectoryName(db.Filename ?? "");
                var f = string.IsNullOrEmpty(pasta) ? null : Path.Combine(pasta, DadosMemoria.NomeFicheiro);
                if (f == null || !File.Exists(f)) return r;
                var m = DadosMemoria.Carregar(pasta, null, out _, out _);
                string Ou(string a, string b) => string.IsNullOrWhiteSpace(a) ? (b ?? "") : a;
                string local = string.Join(" - ", new[] { m.Morada, m.Freguesia }.Where(s => !string.IsNullOrWhiteSpace(s) && !s.StartsWith("(")));
                r.Requerente = Ou(r.Requerente, m.Requerente);
                r.Local = Ou(r.Local, local);
                r.Concelho = Ou(r.Concelho, m.Concelho);
                r.Tecnico = Ou(r.Tecnico, m.Tecnico);
            }
            catch { }
            return r;
        }

        void PreencherCampos(Transaction tr, BlockTableRecord ps, Legenda L, string desenho, string escala, int nr, int total)
        {
            var textos = new List<Entity>();
            foreach (ObjectId id in ps)
                if (tr.GetObject(id, OpenMode.ForRead) is Entity e && (e is DBText || e is MText)) textos.Add(e);

            if (Substituir != null && Substituir.Count > 0)
            {
                string dataS = string.IsNullOrWhiteSpace(L?.Data) ? DateTime.Now.ToString("yyyy.MM") : L.Data;
                foreach (var e in textos)
                {
                    var t = (TextoDe(e) ?? "").Trim();
                    if (!Substituir.TryGetValue(t, out var campo)) continue;
                    string v = campo?.ToLowerInvariant() switch
                    {
                        "desenho" => (desenho ?? "").ToUpperInvariant(),
                        "escala" => escala.Replace("esc.: ", "").Replace("esc.:", "").Trim().ToUpperInvariant(),
                        "data" => dataS,
                        "numero" => string.IsNullOrWhiteSpace(L?.Numero) ? nr.ToString("000") : L.Numero,
                        "versao" => L?.Versao ?? "0",
                        "vazio" => "",
                        _ => null,
                    };
                    if (v != null) Escrever(e, v);
                }
                return;
            }

            string Norm(string s) => (s ?? "").Trim().TrimEnd(':').Trim().ToLowerInvariant();
            var rotulos = new Dictionary<string, string[]>
            {
                ["desenho"] = new[] { "desenho" }, ["data"] = new[] { "data" }, ["escala"] = new[] { "esc.", "esc", "escala", "escalas" },
                ["numero"] = new[] { "número", "numero", "n.º", "nº" }, ["versao"] = new[] { "versão", "versao" },
                ["requerente"] = new[] { "requerente" }, ["local"] = new[] { "local do prédio", "local da obra", "local" },
                ["concelho"] = new[] { "concelho" }, ["projeto"] = new[] { "projecto de licenciamento", "projeto de licenciamento", "projeto", "projecto" },
                ["tecnico"] = new[] { "técnico", "tecnico" },
            };
            var todosRotulos = rotulos.Values.SelectMany(v => v).ToHashSet();
            var usados = new HashSet<Entity>();

            Entity ValorDe(string chave)
            {
                var lab = textos.FirstOrDefault(t => rotulos[chave].Contains(Norm(TextoDe(t))));
                if (lab == null) return null;
                var p = PosDe(lab);
                return textos.Where(t => t != lab && !usados.Contains(t) && !todosRotulos.Contains(Norm(TextoDe(t))))
                             .Select(t => (t, q: PosDe(t)))
                             .Where(x => x.q.X >= p.X - 3 && x.q.X <= p.X + 30 && x.q.Y <= p.Y + 1.5 && x.q.Y >= p.Y - 12)
                             .OrderBy(x => p.Y - x.q.Y).ThenBy(x => Math.Abs(x.q.X - p.X)).Select(x => x.t).FirstOrDefault();
            }
            void Por(string chave, string valor)
            {
                if (string.IsNullOrWhiteSpace(valor)) return;
                var e = ValorDe(chave);
                if (e == null) return;
                usados.Add(e);
                Escrever(e, valor);
            }
            string data = string.IsNullOrWhiteSpace(L?.Data) ? DateTime.Now.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("pt-PT")) : L.Data;
            data = char.ToUpper(data[0]) + data.Substring(1);
            Por("desenho", desenho);
            Por("data", data);
            Por("escala", escala.Replace("esc.: ", "").Replace("esc.:", "").Trim());
            Por("numero", string.IsNullOrWhiteSpace(L?.Numero) ? nr.ToString("00") : (total > 1 ? $"{L.Numero}.{nr}" : L.Numero));
            Por("versao", L?.Versao);
            // dados da obra: vazio apaga o texto do modelo (que traz os da obra onde o modelo foi feito)
            void PorObra(string chave, string valor) => Por(chave, string.IsNullOrWhiteSpace(valor) ? " " : valor);
            PorObra("requerente", L?.Requerente);
            PorObra("local", L?.Local);
            PorObra("concelho", L?.Concelho);
            PorObra("tecnico", L?.Tecnico);
            // "Operação de Loteamento - Obras de Urbanização - Rede Viária": troca-se só a especialidade (último troço)
            if (!string.IsNullOrWhiteSpace(L?.Projeto))
            {
                var e = ValorDe("projeto");
                if (e != null)
                {
                    string atual = (TextoDe(e) ?? "").Replace("\r", "").Replace("\n", " ").Trim();
                    // códigos unicode do MText (\U+00E7) que chegam sem a barra
                    atual = System.Text.RegularExpressions.Regex.Replace(atual, @"[\\]?U\+([0-9A-Fa-f]{4})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
                    int k = atual.LastIndexOf(" - ", StringComparison.Ordinal);
                    Escrever(e, k > 0 ? atual.Substring(0, k + 3) + L.Projeto : L.Projeto);
                }
            }
        }
    }
}
