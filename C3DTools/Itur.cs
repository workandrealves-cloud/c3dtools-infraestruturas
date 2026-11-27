using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;

namespace C3DTools
{
    /// <summary>
    /// C3DITUR: infraestrutura de telecomunicações da urbanização (ITUR): rede de tubagens ao longo dos eixos "ITUR"
    /// (layer EIXO_ITUR), câmaras de visita na ligação aos operadores, nas derivações, nas mudanças de direção, em frente
    /// dos lotes e a uma distância máxima entre si, e ligação de cada lote; planta em faixas e mapa de quantidades.
    /// </summary>
    public class Itur
    {
        public const string LayerPlanta = "C-PLANTA-ITUR";
        const short CorRede = 3, CorCamara = 3, CorLote = 4;
        public const string Csv = "ITUR_calculo.csv";

        public class Camara { public string Nome; public NoRede No; public Point2d P; public CamaraItur Tipo; public string Motivo; public double Ang; }

        [CommandMethod("C3DITUR")]
        public void Rede()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database; var ed = doc.Editor; var civ = CivilApplication.ActiveDocument;
            void Log(string m) => ed.WriteMessage("\n" + m);
            try
            {
                var pasta = Esgotos.PastaDoDesenho(doc);
                var c = CriteriosItur.Carregar(pasta, out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de criterios do ITUR: {cfg}" : $"Criterios lidos de: {cfg}");
                using var tr = db.TransactionManager.StartTransaction();
                var als = Esgotos.ProcurarColetores(civ, tr, c.Alinhamento);
                if (als.Count == 0) { Log($"AVISO: sem eixos '{c.Alinhamento}' (layer EIXO_ITUR vazia) - especialidade nao calculada. Se for necessaria, desenha o eixo nessa layer."); return; }
                var pts = Infra.PontosDe(db, tr, out var lay, c.LayerEntradas, Gas.LayerRamais, Aguas.LayerRamais);
                Log(pts.Count > 0 ? $"Entradas dos lotes: {pts.Count} pontos da layer {lay}." : "AVISO: sem pontos de entrada dos lotes.");
                var r = Infra.Construir(als, pts, c.LigacaoNoFim, 40, Log, Infra.Lotes(db, tr));
                var cams = Camaras(r, c);
                foreach (var t in r.Trocos.Select((t, i) => (t, i))) t.t.Nome = $"T{t.i + 1}";

                var estilo = Apresentacao.GarantirEstiloTexto(db, tr);
                var caminhos = r.Caminhos.Select(cm => cm.Select(n => n.P).ToList()).ToList();
                Infra.FaixasAtuais = PlantaFaixas.Faixas(c.Formato, c.EscalaPlanta, caminhos);
                try { Desenhar(db, tr, r, cams, c, estilo, Log); } finally { Infra.FaixasAtuais = null; }
                PlantaFaixas.Gerar(db, tr, "PL_ITUR", c.Formato, c.Legenda, c.EscalaPlanta, caminhos, Simbologia(c), PlantaFaixas.OcultasExceto(LayerPlanta), estilo, Log);
                Relatorio(pasta, r, cams, c, Log);
                tr.Commit();
                Log("C3DITUR concluido.\n");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DITUR: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
        }

        public static string TextoPrincipal(CriteriosItur c) =>
            $"{c.TubosPrincipal} tubos PEAD Ø{c.DiamPrincipal}" + (c.Tritubos > 0 ? $" + {c.Tritubos} tritubo{(c.Tritubos > 1 ? "s" : "")} Ø40" : "");
        public static string TextoLote(CriteriosItur c) => $"{c.TubosLote} tubos PEAD Ø{c.DiamLote}";

        static CamaraItur Tipo(CriteriosItur c, string uso) =>
            c.Camaras.FirstOrDefault(x => x.Uso.Equals(uso, StringComparison.OrdinalIgnoreCase)) ?? c.Camaras.FirstOrDefault() ?? new CamaraItur { Tipo = "CV", Comprimento = 0.8, Largura = 0.6, Altura = 0.8 };

        /// Câmaras: ligação, derivações, mudanças de direção, tomadas dos lotes (juntando as próximas) e distância máxima.
        static List<Camara> Camaras(RedeInfra r, CriteriosItur c)
        {
            var res = new List<Camara>();
            var ordem = r.Ordem();
            void Por(NoRede n, string motivo, string uso)
            {
                var ja = res.FirstOrDefault(x => RedeInfra.DistRede(x.No, n) < 6);
                if (ja != null) { if (uso == "Derivação") ja.Tipo = Tipo(c, uso); if (!ja.Motivo.Contains(motivo)) ja.Motivo += ", " + motivo; return; }
                res.Add(new Camara { No = n, P = n.P, Tipo = Tipo(c, uso), Motivo = motivo });
            }
            Por(r.Raiz, "ligação aos operadores", "Derivação");
            foreach (var n in ordem.Where(n => n.Filhos.Count > 1 || n.Juncao)) Por(n, "derivação", "Derivação");
            foreach (var n in ordem.Where(n => n.Pai != null && n.Filhos.Count == 1))
            {
                double a1 = Math.Atan2(n.Y - n.Pai.Y, n.X - n.Pai.X), a2 = Math.Atan2(n.Filhos[0].Y - n.Y, n.Filhos[0].X - n.X);
                double da = Math.Abs(Math.Atan2(Math.Sin(a2 - a1), Math.Cos(a2 - a1))) * 180 / Math.PI;
                if (da > c.AnguloCamara) Por(n, "mudança de direção", "Principal");
            }
            foreach (var l in r.Ligacoes) Por(l.No, "ligação de lotes", "Principal");
            foreach (var n in ordem.Where(n => n.Extremo)) Por(n, "extremo da rede", "Principal");
            // distância máxima: câmaras intermédias ao longo de cada troço entre câmaras
            bool alterou = true;
            for (int it = 0; it < 50 && alterou; it++)
            {
                alterou = false;
                foreach (var n in ordem)
                {
                    if (n.Pai == null || !res.Any(x => x.No == n)) continue;
                    var cam = new List<NoRede> { n };
                    var q = n.Pai; double L = n.TrocoPai.L;
                    while (q != null && !res.Any(x => x.No == q)) { cam.Add(q); L += q.TrocoPai?.L ?? 0; q = q.Pai; }
                    if (q == null || L <= c.DistMaxCamaras) continue;
                    // ponto a meio do percurso (no nó mais próximo do meio, ou interpolado no troço)
                    double alvo = L / 2, acc = 0;
                    for (var x = n; x != q; x = x.Pai)
                    {
                        double l = x.TrocoPai.L;
                        if (acc + l >= alvo)
                        {
                            double t = (alvo - acc) / l;
                            var novo = new NoRede { X = x.X + (x.Pai.X - x.X) * t, Y = x.Y + (x.Pai.Y - x.Y) * t, Eixo = x.Eixo };
                            // divide o troço
                            var tro = x.TrocoPai; var p0 = x.Pai;
                            p0.Filhos.Remove(x); p0.Filhos.Add(novo); novo.Pai = p0;
                            var t1 = new TrocoRede { De = p0, Para = novo, L = l * (1 - t) }; novo.TrocoPai = t1;
                            tro.De = novo; tro.L = l * t; x.Pai = novo; novo.Filhos.Add(x);
                            r.Trocos.Insert(r.Trocos.IndexOf(tro), t1); r.Nos.Add(novo);
                            foreach (var cm in r.Caminhos) { int ix = cm.IndexOf(x); if (ix > 0 && cm[ix - 1] == p0) cm.Insert(ix, novo); }
                            res.Add(new Camara { No = novo, P = novo.P, Tipo = Tipo(c, "Principal"), Motivo = "distância máxima" });
                            alterou = true; break;
                        }
                        acc += l;
                    }
                    if (alterou) break;
                }
                ordem = r.Ordem();
            }
            ordem = r.Ordem();
            res = res.OrderBy(x => ordem.IndexOf(x.No)).ToList();
            for (int i = 0; i < res.Count; i++)
            {
                res[i].Nome = $"CV{i + 1}";
                var n = res[i].No; var o = n.Pai ?? n.Filhos.FirstOrDefault();
                res[i].Ang = o == null ? 0 : Math.Atan2(n.Y - o.Y, n.X - o.X);
            }
            return res;
        }

        static void Desenhar(Database db, Transaction tr, RedeInfra r, List<Camara> cams, CriteriosItur c, ObjectId estilo, Action<string> log)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            Folhas.LimparLayer(db, tr, LayerPlanta, CorRede);
            double P = c.EscalaPlanta / 1000.0;
            var tipo = Folhas.Tracejado(db, tr);
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = LayerPlanta, Tracejado = tipo, LtEscala = Folhas.EscalaTracejado(tr, tipo, P) };
            foreach (var t in r.Trocos) d.Linha(t.De.X, t.De.Y, t.Para.X, t.Para.Y, CorRede, LineWeight.LineWeight050, tracejado: true);
            var ocupadas = new List<Extents2d>();
            foreach (var k in cams)
            {
                var ret = Infra.Ret(k.P.X, k.P.Y, k.Ang, k.Tipo.Comprimento, k.Tipo.Largura);
                d.Polilinha(ret.Append(ret[0]), CorCamara, LineWeight.LineWeight035);
                d.Linha(ret[0].x, ret[0].y, ret[2].x, ret[2].y, CorCamara, LineWeight.LineWeight018);
                d.Linha(ret[1].x, ret[1].y, ret[3].x, ret[3].y, CorCamara, LineWeight.LineWeight018);
                Infra.Etiqueta(d, k.P.X, k.P.Y, 1, new[] { $"{k.Nome} – {k.Tipo.Tipo}" }, new short[] { CorCamara }, P, ocupadas, k.Ang);
            }
            foreach (var l in r.Ligacoes)
            {
                var cam = cams.OrderBy(x => RedeInfra.DistRede(x.No, l.No)).First();
                d.Linha(cam.P.X, cam.P.Y, l.Ponto.X, l.Ponto.Y, CorLote, LineWeight.LineWeight025, tracejado: true);
                var lt = Tipo(c, "Lote");
                double a = Math.Atan2(l.Ponto.Y - cam.P.Y, l.Ponto.X - cam.P.X);
                var ret = Infra.Ret(l.Ponto.X, l.Ponto.Y, a, lt.Comprimento, lt.Largura);
                d.Polilinha(ret.Append(ret[0]), CorLote, LineWeight.LineWeight025);
                Infra.Etiqueta(d, l.Ponto.X, l.Ponto.Y, Infra.Lado(cam.Ang, cam.P.X, cam.P.Y, l.Ponto.X, l.Ponto.Y), new[] { $"{l.Nome} – {lt.Tipo} / CEMU", TextoLote(c) }, new short[] { CorLote, Folhas.CorTexto }, P, ocupadas, cam.Ang);
                l.L = l.Ponto.DistanceTo(new Point3d(cam.P.X, cam.P.Y, 0));
            }
            // tubagem principal: uma etiqueta por eixo
            foreach (var cm in r.Caminhos)
            {
                var ts = r.Trocos.Where(t => cm.Contains(t.Para) && cm.Contains(t.De)).ToList(); if (ts.Count == 0) continue;
                var m = ts.OrderByDescending(t => t.L).First();
                Infra.Etiqueta(d, (m.De.X + m.Para.X) / 2, (m.De.Y + m.Para.Y) / 2, -1, new[] { TextoPrincipal(c), $"{ts.Sum(t => t.L):0} m" }, new short[] { Folhas.CorTexto, 6 }, P, ocupadas, Math.Atan2(m.Para.Y - m.De.Y, m.Para.X - m.De.X));
            }
            Infra.Etiqueta(d, r.Raiz.X, r.Raiz.Y, -1, new[] { "Ligação às redes dos operadores", "(câmara de entrada a confirmar)" }, new short[] { CorCamara, Folhas.CorTexto }, P, ocupadas, Infra.AngNo(r.Raiz));
            log($"Planta ITUR na layer {LayerPlanta}: {r.Trocos.Sum(t => t.L):F1} m de tubagem, {cams.Count} camaras, {r.Ligacoes.Count} ligacoes de lote.");
        }

        static List<EntradaLegenda> Simbologia(CriteriosItur c) => new()
        {
            new() { Texto = $"Rede de tubagens ITUR ({TextoPrincipal(c)}), em {c.Material}", Amostra = (d, x, y, w) => d.Linha(x, y, x + w, y, CorRede, LineWeight.LineWeight050, true) },
            new() { Texto = $"Ligação ao lote ({TextoLote(c)}) até à câmara/CEMU do lote", Amostra = (d, x, y, w) => d.Linha(x, y, x + w, y, CorLote, LineWeight.LineWeight025, true) },
            new() { Texto = "Câmara de visita multioperador (tipo indicado)", Amostra = (d, x, y, w) => { var q = Infra.Ret(x + w / 2, y, 0, 5, 3); d.Polilinha(q.Append(q[0]), CorCamara, LineWeight.LineWeight035); d.Linha(q[0].x, q[0].y, q[2].x, q[2].y, CorCamara, LineWeight.LineWeight018); d.Linha(q[1].x, q[1].y, q[3].x, q[3].y, CorCamara, LineWeight.LineWeight018); } },
            new() { Texto = "Câmara de entrada do lote (fronteira com a ITED do edifício)", Amostra = (d, x, y, w) => { var q = Infra.Ret(x + w / 2, y, 0, 3, 2); d.Polilinha(q.Append(q[0]), CorLote, LineWeight.LineWeight025); } },
        };

        static void Relatorio(string pasta, RedeInfra r, List<Camara> cams, CriteriosItur c, Action<string> log)
        {
            try
            {
                var ci = CultureInfo.GetCultureInfo("pt-PT");
                var sb = new StringBuilder("Camara;Tipo;Comprimento (m);Largura (m);Profundidade (m);Motivo;X;Y\n");
                foreach (var k in cams) sb.AppendLine(string.Join(";", k.Nome, k.Tipo.Tipo, k.Tipo.Comprimento.ToString("F2", ci), k.Tipo.Largura.ToString("F2", ci), k.Tipo.Altura.ToString("F2", ci), k.Motivo, k.P.X.ToString("F2", ci), k.P.Y.ToString("F2", ci)));
                sb.AppendLine().AppendLine("Ligacao;Camara;Tubos;L (m)");
                foreach (var l in r.Ligacoes) sb.AppendLine($"{l.Nome};{cams.OrderBy(x => RedeInfra.DistRede(x.No, l.No)).First().Nome};{TextoLote(c)};{l.L.ToString("F1", ci)}");
                sb.AppendLine().AppendLine("Troco;De;Para;L (m);Tubos");
                foreach (var t in r.Trocos) sb.AppendLine($"{t.Nome};{cams.FirstOrDefault(k => k.No == t.De)?.Nome ?? "-"};{cams.FirstOrDefault(k => k.No == t.Para)?.Nome ?? "-"};{t.L.ToString("F2", ci)};{TextoPrincipal(c)}");
                var f = Path.Combine(pasta, Csv);
                File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
                log($"Tabela gravada em: {f}");
            }
            catch (System.Exception ex) { log($"AVISO: CSV nao gravado ({ex.Message})"); }
        }
    }
}
