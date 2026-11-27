using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Civil.DatabaseServices.Styles;
using CivSurface = Autodesk.Civil.DatabaseServices.Surface;

namespace C3DTools
{
    /// <summary>
    /// Rede de esgotos gravítica ao longo de um Alignment: caudais, dimensionamento hidráulico,
    /// caixas com queda, criação da Pipe Network e verificação (critérios em C3DTools_esgotos.json).
    /// </summary>
    public class Esgotos
    {
        [CommandMethod("C3DESGOTOS")]
        public void CriarRede() => CriarRede(TipoRede.Domestica);

        /// Rede de drenagem de águas pluviais: o mesmo traçado e dimensionamento, com o caudal pelo método racional.
        [CommandMethod("C3DPLUVIAL")]
        public void CriarRedePluvial() => CriarRede(TipoRede.Pluvial);

        void CriarRede(TipoRede tipo)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database;
            var ed = doc.Editor;
            var civ = CivilApplication.ActiveDocument;
            TipoRede.Atual = tipo;

            try
            {
                var pasta = PastaDoDesenho(doc);
                bool criado; string cfg;
                CriteriosEsgotos c = tipo.EPluvial ? CriteriosPluvial.CarregarPluvial(pasta, out cfg, out criado) : CriteriosEsgotos.Carregar(pasta, out cfg, out criado);
                ed.WriteMessage(criado
                    ? $"\nCriado ficheiro de criterios (valores por defeito): {cfg}"
                    : $"\nCriterios lidos de: {cfg}");
                if (c is CriteriosPluvial cp)
                    ed.WriteMessage($"\nMetodo racional: regiao {cp.RegiaoPluviometrica}, T = {cp.PeriodoRetorno} anos, {(cp.SomarTempoPercurso ? $"tc = {cp.TempoEntrada_min:F0} min + tempo de percurso nos coletores (SomarTempoPercurso; false = tc fixo, caudais por excesso), I <= {cp.Intensidade(cp.TempoEntrada_min):F1} mm/h" : $"tc = {cp.TempoEntrada_min:F0} min, I = {cp.Intensidade(cp.TempoEntrada_min):F1} mm/h")}, C = {cp.CoefEscoamento:F2}, {cp.LarguraContribuicao:F0} m2 por metro de coletor");
                else
                    ed.WriteMessage($"\nPopulacao: {c.PopulacaoInicio:F0} hab (inicio) / {c.PopulacaoHorizonte:F0} hab (horizonte), capitacao {c.Capitacao_l_hab_dia:F0} l/hab/dia");

                List<Coletor> cols; ObjectId redeId;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var als = ProcurarColetores(civ, tr, c.Alinhamento);
                    if (als.Count == 0) { ed.WriteMessage($"\nAVISO: especialidade nao calculada - nenhum Alignment '{c.Alinhamento}' (ou '{c.Alinhamento} 1', '{c.Alinhamento} 2'...). Desenha o eixo na layer EIXO_{c.Alinhamento.ToUpperInvariant()} e corre o C3DBASE."); return; }
                    var sup = ProcurarSuperficie(civ, tr, c.Superficie);
                    if (sup == null) { ed.WriteMessage($"\nERRO: superficie '{c.Superficie}' nao existe."); return; }
                    CivSurface supRas = null;
                    if (string.IsNullOrWhiteSpace(c.SuperficieRasante))
                    {
                        // pavimento criado pelo C3DVIARIA: passa a ser a rasante sem configurar nada
                        supRas = ProcurarSuperficie(civ, tr, "Pavimento");
                        if (supRas != null) ed.WriteMessage("\nRasante lida da superficie 'Pavimento' (C3DVIARIA); fora do pavimento usa-se o terreno.");
                    }
                    else
                    {
                        supRas = ProcurarSuperficie(civ, tr, c.SuperficieRasante);
                        ed.WriteMessage(supRas == null
                            ? $"\nAVISO: superficie de rasante '{c.SuperficieRasante}' nao existe - rasante = terreno."
                            : $"\nRasante lida da superficie '{c.SuperficieRasante}'.");
                    }

                    // 1. ligações entre coletores, caixas de visita e numeração D1.1, D1.2...
                    cols = MontarRede(als, sup, supRas, c, ed, CaixasManuais(db, tr));
                    // pluvial: a "população" é a área drenante (m2), distribuída pelo comprimento dos coletores
                    if (c is CriteriosPluvial cpl)
                    {
                        double comp = cols.Sum(k => Enumerable.Range(0, k.Nos.Count - 1).Sum(i => Math.Sqrt(Math.Pow(k.Nos[i + 1].X - k.Nos[i].X, 2) + Math.Pow(k.Nos[i + 1].Y - k.Nos[i].Y, 2))));
                        c.PopulacaoInicio = c.PopulacaoHorizonte = cpl.LarguraContribuicao * comp;
                        c.CaudalMontante_l_s = cpl.Caudal(cpl.AreaMontante_m2);
                        ed.WriteMessage($"\nArea drenante: {c.PopulacaoHorizonte + cpl.AreaMontante_m2:F0} m2; caudal total {cpl.Caudal(c.PopulacaoHorizonte + cpl.AreaMontante_m2):F1} l/s");
                    }

                    // 2. dimensionamento (afluentes primeiro)
                    Dimensionamento.CalcularRede(cols, c);
                    Dimensionamento.AplicarLigacao(cols, c, m => ed.WriteMessage("\n" + m));

                    // 3. objetos Civil 3D (substitui a rede anterior com o mesmo nome)
#if LT
                    redeId = ObjectId.Null;
#else
                    redeId = CriarRedeCivil(civ, tr, als, sup, cols, ed, tipo.Nome);
#endif

                    // planta: a rede e os eixos de esgotos do Civil 3D ficam em layers desligadas (os estilos
                    // por defeito tornam a planta ilegível); a representação para impressão é a layer C-PLANTA-ESGOTOS
                    PlantaEsgotos.GarantirLayer(db, tr, LayerCaixas, tipo.Cor);
                    PlantaEsgotos.GarantirLayer(db, tr, tipo.LayerC3D, 8, desligada: true);
                    PlantaEsgotos.GarantirLayer(db, tr, tipo.LayerEixos, tipo.Cor, desligada: true);
#if !LT
                    if (!redeId.IsNull)
                    {
                        var rede = (Network)tr.GetObject(redeId, OpenMode.ForRead);
                        foreach (ObjectId id in rede.GetPipeIds()) TentarSet(() => ((Part)tr.GetObject(id, OpenMode.ForWrite)).Layer = tipo.LayerC3D);
                        foreach (ObjectId id in rede.GetStructureIds()) TentarSet(() => ((Part)tr.GetObject(id, OpenMode.ForWrite)).Layer = tipo.LayerC3D);
                    }
#endif
                    foreach (var a in als) TentarSet(() => { a.UpgradeOpen(); a.Layer = tipo.LayerEixos; });
                    PlantaEsgotos.Desenhar(db, tr, cols, c, Apresentacao.GarantirEstiloTexto(db, tr));
                    ed.WriteMessage($"\nPlanta da rede na layer {PlantaEsgotos.Layer} (textos para 1/{c.EscalaPlanta:F0}); caixas proprias: layer {LayerCaixas}.");

                    // folhas da planta de traçado (faixas ao longo dos coletores, como nas plantas da VIA)
                    var caminhos = cols.Select(k => k.Nos.Select(n => new Point2d(n.X, n.Y)).ToList()).ToList();
                    var legPlanta = new List<EntradaLegenda>
                    {
                        new() { Texto = tipo.TextoColetor, Amostra = (d, x, y, w) => d.Linha(x, y, x + w, y, tipo.Cor, LineWeight.LineWeight050) },
                        new() { Texto = "Sentido de escoamento", Amostra = (d, x, y, w) => { d.Linha(x, y, x + w, y, tipo.Cor, LineWeight.LineWeight050); d.HachuraEscala(new List<(double, double)> { (x + w / 2 + 1.5, y), (x + w / 2 - 1.5, y + 0.9), (x + w / 2 - 1.5, y - 0.9) }, tipo.Cor, "SOLID", 1); } },
                        new() { Texto = $"Caixa de visita Ø{c.DiametroCaixa * 1000:0} (CT - cota da tampa; CS - cota de soleira; h - profundidade)", Amostra = (d, x, y, w) =>
                            { d.Polilinha(Enumerable.Range(0, 25).Select(i => (x + w / 2 + 2.5 * Math.Cos(i * Math.PI / 12), y + 2.5 * Math.Sin(i * Math.PI / 12))), 7, LineWeight.LineWeight035); d.Polilinha(Enumerable.Range(0, 25).Select(i => (x + w / 2 + 1.5 * Math.Cos(i * Math.PI / 12), y + 1.5 * Math.Sin(i * Math.PI / 12))), 7, LineWeight.LineWeight018); } },
                        new() { Texto = tipo.EPluvial ? "Descarga na rede pluvial existente" : "Ligação à rede pública", Amostra = (d, x, y, w) => { d.Linha(x, y, x + w - 2, y, 1, LineWeight.LineWeight035); d.HachuraEscala(new List<(double, double)> { (x + w, y), (x + w - 2.5, y + 1), (x + w - 2.5, y - 1) }, 1, "SOLID", 1); } },
                    };
                    PlantaFaixas.Gerar(db, tr, tipo.LayoutPlanta, c.Formato, PlantaFaixas.Com(c.Legenda, tipo.TituloPlanta),
                                       c.EscalaPlanta, caminhos, legPlanta, PlantaFaixas.OcultasExceto(PlantaEsgotos.Layer), Apresentacao.GarantirEstiloTexto(db, tr), m => ed.WriteMessage("\n" + m));

                    // 4. perfis longitudinais desenhados (à direita do levantamento)
                    // à direita de tudo o que já existe (levantamento e perfis Civil 3D), para não sobrepor
                    var g = sup.GetGeneralProperties();
                    double xMax = g.MaximumCoordinateX;
                    foreach (ObjectId aid in civ.GetAlignmentIds())
                        foreach (ObjectId pvId in ((Alignment)tr.GetObject(aid, OpenMode.ForRead)).GetProfileViewIds())
                            try { xMax = Math.Max(xMax, ((Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(pvId, OpenMode.ForRead)).GeometricExtents.MaxPoint.X); } catch { }
                    // a pluvial fica também à direita dos perfis já desenhados (doméstica, viária e transversais)
                    if (tipo.EPluvial)
                    {
                        var camadas = new[] { TipoRede.Domestica.LayerPerfil, PerfilViaria.Layer, DesenhoTransversais.Layer };
                        var msx = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                        foreach (ObjectId id in msx)
                        {
                            if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Autodesk.AutoCAD.DatabaseServices.Entity)))) continue;
                            var e = (Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(id, OpenMode.ForRead);
                            if (camadas.Contains(e.Layer)) try { xMax = Math.Max(xMax, e.GeometricExtents.MaxPoint.X); } catch { }
                        }
                    }
                    var origem = new Point3d(xMax + 80, g.MinimumCoordinateY, 0);
                    PerfilEsgotos.Desenhar(db, tr, cols, c, origem, Apresentacao.GarantirEstiloTexto(db, tr), m => ed.WriteMessage("\n" + m));
                    ed.WriteMessage($"\nPerfis longitudinais na layer {PerfilEsgotos.Layer} (H 1/200, V 1/20), a direita do levantamento.");
                    tr.Commit();
                }

                Relatorio(pasta, ed, cols, c);
#if !LT
                if (redeId.IsNull) { ed.WriteMessage("\nRede NAO criada no Civil 3D (ver mensagens acima).\n"); return; }
#endif
                ed.WriteMessage($"\n{tipo.Comando} concluido. Faz ZOOM EXTENTS.\n");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nERRO {tipo.Comando}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n");
            }
            finally { ModeloFolhas.Fechar(); TipoRede.Atual = TipoRede.Domestica; }
        }

        internal static string PastaDoDesenho(Document doc)
        {
            var pasta = Path.GetDirectoryName(doc.Name);
            return string.IsNullOrEmpty(pasta) || !Directory.Exists(pasta)
                ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : pasta;
        }

        /// Alignments dos coletores: nome igual ao prefixo ou "prefixo N".
        internal static List<Alignment> ProcurarColetores(CivilDocument civ, Transaction tr, string prefixo)
        {
            var lista = new List<Alignment>();
            foreach (ObjectId id in civ.GetAlignmentIds())
            {
                var a = (Alignment)tr.GetObject(id, OpenMode.ForRead);
                if (a.Name.Equals(prefixo, StringComparison.OrdinalIgnoreCase) ||
                    a.Name.StartsWith(prefixo + " ", StringComparison.OrdinalIgnoreCase)) lista.Add(a);
            }
            return lista.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal const double TolLigacao = 3.0;   // m: extremidade de um coletor a esta distância de outro = ligação

        /// Estação de 'p' no Alignment 'b' se o ponto estiver sobre o eixo (dentro da tolerância).
        internal static double? EstacaoSobre(Alignment b, Point3d p)
        {
            double st = 0, off = 0;
            try { b.StationOffset(p.X, p.Y, ref st, ref off); } catch { return null; }
            if (Math.Abs(off) > TolLigacao || st < b.StartingStation - TolLigacao || st > b.EndingStation + TolLigacao) return null;
            return Math.Min(Math.Max(st, b.StartingStation), b.EndingStation);
        }

        internal static Point3d PontoEm(Alignment al, double km)
        {
            double x = 0, y = 0;
            try { al.PointLocation(km, 0, ref x, ref y); }
            catch (Autodesk.Civil.PointNotOnEntityException)
            {
                al.PointLocation(Math.Min(Math.Max(km, al.StartingStation + 1e-4), al.EndingStation - 1e-4), 0, ref x, ref y);
            }
            return new Point3d(x, y, 0);
        }

        internal static double Cota(CivSurface s, double x, double y, double seFalhar)
        {
            if (s == null) return seFalhar;
            try { return s.FindElevationAtXY(x, y); } catch { return seFalhar; }
        }

        /// Ligações entre coletores (a extremidade de jusante de um afluente fica sobre outro coletor),
        /// caixas de visita, sentido de escoamento, numeração e perfil do terreno para desenho.
        public static string LayerCaixas => TipoRede.Atual.LayerCaixas;

        /// Posições de caixas desenhadas pelo projetista: pontos, círculos ou blocos na layer CAIXAS_ESGOTOS.
        static List<Point3d> CaixasManuais(Database db, Transaction tr)
        {
            var lista = new List<Point3d>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Autodesk.AutoCAD.DatabaseServices.Entity)))) continue;
                var e = (Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(id, OpenMode.ForRead);
                if (!e.Layer.Equals(LayerCaixas, StringComparison.OrdinalIgnoreCase)) continue;
                if (e is DBPoint pt) lista.Add(pt.Position);
                else if (e is Circle ci) lista.Add(ci.Center);
                else if (e is BlockReference br) lista.Add(br.Position);
            }
            return lista;
        }

        static List<Coletor> MontarRede(List<Alignment> als, CivSurface sup, CivSurface supRas, CriteriosEsgotos c, Editor ed, List<Point3d> manuais)
        {
            int n = als.Count;
            var recetor = new int[n]; var kmJ = new double[n]; var jusanteNoFim = new bool?[n];
            for (int i = 0; i < n; i++)
            {
                recetor[i] = -1;
                foreach (var fim in new[] { true, false })
                {
                    var p = PontoEm(als[i], fim ? als[i].EndingStation : als[i].StartingStation);
                    for (int j = 0; j < n; j++)
                    {
                        if (j == i) continue;
                        var st = EstacaoSobre(als[j], p);
                        if (st == null) continue;
                        if (recetor[i] >= 0)
                        {
                            // as duas extremidades tocam noutros coletores: jusante é a mais baixa
                            var pa = PontoEm(als[i], als[i].EndingStation); var pb = PontoEm(als[i], als[i].StartingStation);
                            if (Cota(sup, pa.X, pa.Y, 0) > Cota(sup, pb.X, pb.Y, 0) == fim) continue;
                        }
                        recetor[i] = j; kmJ[i] = st.Value; jusanteNoFim[i] = fim;
                        break;
                    }
                }
            }
            // pontas de vários coletores no mesmo ponto (ponta com ponta, sem atravessar outro coletor): o recetor é o
            // coletor cuja outra ponta é mais baixa (a água continua a descer); os restantes afluem a ele nesse ponto
            var pontas = new List<(int k, bool fim, Point3d p)>();
            for (int k = 0; k < n; k++) foreach (var fim in new[] { false, true }) pontas.Add((k, fim, PontoEm(als[k], fim ? als[k].EndingStation : als[k].StartingStation)));
            double D2(Point3d a, Point3d b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            double Outra(int k, bool fim) { var q = PontoEm(als[k], fim ? als[k].StartingStation : als[k].EndingStation); return Cota(sup, q.X, q.Y, 0); }
            var tratados = new HashSet<(int, bool)>();
            foreach (var e in pontas)
            {
                if (tratados.Contains((e.k, e.fim))) continue;
                var grupo = pontas.Where(o => D2(o.p, e.p) <= TolLigacao).ToList();
                foreach (var g in grupo) tratados.Add((g.k, g.fim));
                if (grupo.Select(g => g.k).Distinct().Count() < 2 || grupo.Select(g => g.k).Distinct().Count() != grupo.Count) continue;
                bool meioDeOutro = Enumerable.Range(0, n).Any(j => grupo.All(g => g.k != j) && EstacaoSobre(als[j], e.p) is double st
                                                                  && st - als[j].StartingStation > TolLigacao && als[j].EndingStation - st > TolLigacao);
                if (meioDeOutro) continue;
                var rec = grupo.OrderBy(g => Outra(g.k, g.fim)).First();
                foreach (var g in grupo.Where(g => g.k != rec.k))
                {
                    // se a outra ponta deste coletor for mais baixa e ligar a outro coletor, mantém-se essa ligação
                    if (recetor[g.k] >= 0 && jusanteNoFim[g.k] != g.fim && grupo.All(o => o.k != recetor[g.k]) && Outra(g.k, g.fim) < Cota(sup, g.p.X, g.p.Y, 0)) continue;
                    recetor[g.k] = rec.k; kmJ[g.k] = rec.fim ? als[rec.k].EndingStation : als[rec.k].StartingStation; jusanteNoFim[g.k] = g.fim;
                }
                if (recetor[rec.k] >= 0 && grupo.Any(g => g.k == recetor[rec.k]))
                {
                    // o recetor deixa de escoar para o grupo: escoa pela outra ponta (se tocar noutro coletor) ou é principal
                    recetor[rec.k] = -1; jusanteNoFim[rec.k] = null;
                    var q = PontoEm(als[rec.k], rec.fim ? als[rec.k].StartingStation : als[rec.k].EndingStation);
                    for (int j = 0; j < n; j++)
                        if (j != rec.k && grupo.All(g => g.k != j) && EstacaoSobre(als[j], q) is double st2)
                        { recetor[rec.k] = j; kmJ[rec.k] = st2; jusanteNoFim[rec.k] = !rec.fim; break; }
                }
            }
            // coletor que entronca a meio de outros coletores nas duas pontas (anel, arruamento entre dois arruamentos)
            for (int i = 0; i < n; i++)
            {
                int meio = 0;
                foreach (var fim in new[] { true, false })
                {
                    var p = PontoEm(als[i], fim ? als[i].EndingStation : als[i].StartingStation);
                    if (Enumerable.Range(0, n).Any(j => j != i && EstacaoSobre(als[j], p) is double st && st - als[j].StartingStation > TolLigacao && als[j].EndingStation - st > TolLigacao)) meio++;
                }
                if (meio == 2)
                    ed.WriteMessage($"\nAVISO: o coletor '{als[i].Name}' liga a outros coletores nas duas pontas: escoa todo para a ponta mais baixa. " +
                        "Num anel ou num arruamento entre dois arruamentos, desenha dois coletores, cada um do ponto alto para a sua ligacao (menos profundidade e menos caudal).");
            }
            // ligações mútuas (dois coletores que se tocam nas pontas): o recetor é o que continua para baixo,
            // isto é, aquele cuja outra ponta é mais baixa (a água segue a descer); em empate, o mais comprido
            double PontaLivre(int k, int outro)
            {
                var a = PontoEm(als[k], als[k].StartingStation); var b = PontoEm(als[k], als[k].EndingStation);
                var p = EstacaoSobre(als[outro], a) != null ? b : a;
                return Cota(sup, p.X, p.Y, 0);
            }
            for (int i = 0; i < n; i++)
                if (recetor[i] >= 0 && recetor[recetor[i]] == i)
                {
                    int j = recetor[i];
                    double zi = PontaLivre(i, j), zj = PontaLivre(j, i);
                    int rec = Math.Abs(zi - zj) > 0.05 ? (zi < zj ? i : j) : (als[i].Length >= als[j].Length ? i : j);
                    recetor[rec] = -1;
                }
            // ciclos maiores: corta-se no primeiro que reaparece
            for (int i = 0; i < n; i++)
            {
                var vistos = new HashSet<int> { i };
                for (int k = recetor[i]; k >= 0; k = recetor[k])
                    if (!vistos.Add(k)) { recetor[i] = -1; break; }
            }

            // caixas de cada coletor (com caixa obrigatória nos pontos de ligação dos afluentes)
            var cols = new Coletor[n];
            for (int i = 0; i < n; i++)
            {
                var extra = Enumerable.Range(0, n).Where(k => recetor[k] == i).Select(k => kmJ[k]).ToList();
                var meus = manuais.Select(p => EstacaoSobre(als[i], p)).Where(s => s != null).Select(s => s.Value).ToList();
                var nos = PosicionarCaixas(als[i], sup, supRas, c.DistMaxCaixas, extra, meus);
                if (meus.Count > 0) ed.WriteMessage($"\n'{als[i].Name}': {meus.Count} caixa(s) definidas na layer {LayerCaixas}");
                bool dir = recetor[i] >= 0 ? jusanteNoFim[i].Value : nos.First().Terreno >= nos.Last().Terreno;
                if (!dir) nos.Reverse();
                cols[i] = new Coletor { Alinhamento = als[i].Name, Nos = nos, DirKm = dir ? 1 : -1 };
            }
            for (int i = 0; i < n; i++)
            {
                if (recetor[i] < 0) continue;
                var rec = cols[recetor[i]];
                var noR = rec.Nos.OrderBy(x => Math.Abs(x.Km - kmJ[i])).First();
                cols[i].Recetor = rec; cols[i].NoRecetor = noR;
                // a última caixa do afluente é a caixa do recetor (cópia com as mesmas coordenadas e cotas)
                var ult = cols[i].Nos.Last();
                ult.X = noR.X; ult.Y = noR.Y; ult.Terreno = noR.Terreno; ult.Rasante = noR.Rasante;
                // caixa do afluente a menos de 3 m da caixa de ligação (desvio junto ao recetor): fica só a de ligação
                var pen = cols[i].Nos.Count > 2 ? cols[i].Nos[^2] : null;
                if (pen != null && Math.Sqrt((pen.X - ult.X) * (pen.X - ult.X) + (pen.Y - ult.Y) * (pen.Y - ult.Y)) < 3.0)
                    cols[i].Nos.RemoveAt(cols[i].Nos.Count - 2);
            }

            // numeração: principal = 1; afluentes pela ordem em que chegam, de jusante para montante
            int num = 0;
            var fila = new Queue<Coletor>(cols.Where(k => k.Recetor == null).OrderByDescending(k => k.Nos.Count));
            while (fila.Count > 0)
            {
                var k = fila.Dequeue();
                k.Num = ++num;
                int m = k.Nos.Count;
                for (int i = 0; i < m; i++) k.Nos[i].Nome = $"{c.PrefixoCaixa}{k.Num}.{m - i}";
                if (k.Recetor != null) k.Nos[m - 1].Nome = k.NoRecetor.Nome;
                foreach (var a in cols.Where(x => x.Recetor == k).OrderByDescending(x => k.Nos.IndexOf(x.NoRecetor)))
                    fila.Enqueue(a);
            }

            // perfil do terreno/rasante de metro a metro, para o desenho
            for (int i = 0; i < n; i++)
            {
                var k = cols[i];
                double comp = Math.Abs(k.Nos.Last().Km - k.Nos.First().Km);
                for (double s = 0; s <= comp + 1e-6; s += Math.Min(1.0, Math.Max(comp - s, 1e-3)))
                {
                    var p = PontoEm(als[i], k.Nos[0].Km + k.DirKm * s);
                    double zt = Cota(sup, p.X, p.Y, double.NaN);
                    if (double.IsNaN(zt)) continue;
                    k.Perfil.Add((s, zt, Cota(supRas, p.X, p.Y, zt)));
                    if (comp - s < 1e-3) break;
                }
                ed.WriteMessage($"\nColetor {k.Num}: Alignment '{k.Alinhamento}', {k.Nos.Count} caixas" +
                    (k.Recetor != null ? $", liga em {k.NoRecetor.Nome} (coletor {k.Recetor.Num})" : " (principal)"));
            }
            return cols.OrderBy(k => k.Num).ToList();
        }

        static List<No> PosicionarCaixas(Alignment al, CivSurface sup, CivSurface supRas, double distMax, List<double> obrigatorias, List<double> manuais)
        {
            double Limitar(double s) => Math.Min(Math.Max(Math.Round(s, 3), al.StartingStation), al.EndingStation);
            var kms = new List<double>();
            if (manuais.Count > 0)
            {
                // caixas definidas pelo projetista: só essas, mais as extremidades e as ligações de afluentes
                foreach (var s in manuais.Concat(obrigatorias).Append(al.StartingStation).Append(al.EndingStation)
                                         .Select(Limitar).OrderBy(s => s))
                    if (kms.Count == 0 || s - kms.Last() > 0.5) kms.Add(s);
                if (al.EndingStation - kms.Last() > 1e-3) kms[kms.Count - 1] = Limitar(al.EndingStation);
                return CaixasEm(al, sup, supRas, kms);
            }

            // automático: mudanças de direção do traçado (o coletor é reto entre caixas e não se afasta mais de
            // DesvioMaxTracado do eixo: uma caixa em cada vértice importante, não em todos os vértices de uma curva),
            // ligações de afluentes, extremos + divisão para não exceder distMax
            var chave = Inflexoes(al, DesvioMaxTracado)
                .Concat(obrigatorias)
                .Append(al.StartingStation).Append(al.EndingStation)
                // arredondar pode passar ligeiramente o fim do eixo -> PointNotOnEntity; limitar ao intervalo
                .Select(Limitar)
                .Distinct().OrderBy(s => s).ToList();

            // mudanças de direção a menos de 3 m de uma caixa obrigatória ou de outra: fica só uma caixa
            var fixas = obrigatorias.Select(Limitar).Append(Limitar(al.StartingStation)).Append(Limitar(al.EndingStation)).ToList();
            for (int i = chave.Count - 2; i >= 1; i--)
                if (!fixas.Any(f => Math.Abs(f - chave[i]) < 1e-3) && (chave[i] - chave[i - 1] < 3.0 || chave[i + 1] - chave[i] < 3.0))
                    chave.RemoveAt(i);
            for (int i = 0; i < chave.Count - 1; i++)
            {
                double a = chave[i], b = chave[i + 1];
                if (b - a < 0.5) continue;
                int n = (int)Math.Ceiling((b - a) / distMax - 1e-9);
                for (int k = 0; k < n; k++) kms.Add(a + (b - a) * k / n);
            }
            kms.Add(chave.Last());
            return CaixasEm(al, sup, supRas, kms);
        }

        internal const double DesvioMaxTracado = 0.5;   // m: afastamento máximo do coletor (reto entre caixas) ao eixo

        /// Estações onde o eixo muda de direção (Douglas-Peucker sobre o traçado amostrado de metro a metro e nos
        /// vértices): entre duas consecutivas, a corda não se afasta do eixo mais do que 'tol'.
        internal static List<double> Inflexoes(Alignment al, double tol)
        {
            double s0 = al.StartingStation, s1 = al.EndingStation;
            var ss = new List<double>();
            for (double s = s0; s < s1; s += 1.0) ss.Add(s);
            try { ss.AddRange(al.GetStationSet(StationTypes.GeometryPoint).Select(x => x.RawStation)); } catch { }
            ss.Add(s1);
            ss = ss.Select(s => Math.Min(Math.Max(s, s0), s1)).Distinct().OrderBy(s => s).ToList();
            var p = ss.Select(s => PontoEm(al, s)).ToList();
            var manter = new bool[ss.Count]; manter[0] = manter[^1] = true;
            void DP(int a, int b)
            {
                if (b - a < 2) return;
                double dmax = 0; int imax = -1;
                double ax = p[a].X, ay = p[a].Y, bx = p[b].X, by = p[b].Y;
                for (int i = a + 1; i < b; i++)
                {
                    double d = Infra.DistSeg(p[i].X, p[i].Y, ax, ay, bx, by);
                    if (d > dmax) { dmax = d; imax = i; }
                }
                if (imax > 0 && dmax > tol) { manter[imax] = true; DP(a, imax); DP(imax, b); }
            }
            DP(0, ss.Count - 1);
            return Enumerable.Range(0, ss.Count).Where(i => manter[i]).Select(i => ss[i]).ToList();
        }

        static List<No> CaixasEm(Alignment al, CivSurface sup, CivSurface supRas, List<double> kms)
        {

            var nos = new List<No>();
            foreach (var km in kms)
            {
                var p = PontoEm(al, km);
                double zt = sup.FindElevationAtXY(p.X, p.Y);
                nos.Add(new No { Km = km, X = p.X, Y = p.Y, Terreno = zt, Rasante = Cota(supRas, p.X, p.Y, zt) });
            }
            return nos;
        }

#if !LT
        static ObjectId CriarRedeCivil(CivilDocument civ, Transaction tr, List<Alignment> als, CivSurface sup,
                                       List<Coletor> cols, Editor ed, string nome)
        {
            if (!ObterPecas(civ, tr, ed, out var plId, out var famTubo, out var tamTubo, out var famCaixa, out var tamCaixa))
                return ObjectId.Null;

            ApagarRede(civ, tr, nome, ed);

            var redeId = Network.Create(civ, ref nome);
            var rede = (Network)tr.GetObject(redeId, OpenMode.ForWrite);
            rede.PartsListId = plId;
            rede.ReferenceAlignmentId = als.First(a => a.Name == cols[0].Alinhamento).ObjectId;
            rede.ReferenceSurfaceId = sup.ObjectId;

            // caixas por nome: a caixa de ligação de um afluente é a do coletor recetor
            var caixas = new Dictionary<string, ObjectId>();
            foreach (var n in cols.SelectMany(k => k.Nos))
            {
                if (caixas.ContainsKey(n.Nome)) continue;
                ObjectId sid = ObjectId.Null;
                rede.AddStructure(famCaixa, tamCaixa, new Point3d(n.X, n.Y, n.Rasante), 0, ref sid, false);
                var s = (Structure)tr.GetObject(sid, OpenMode.ForWrite);
                TentarSet(() => s.Name = n.Nome);
                TentarSet(() => s.RimElevation = n.Rasante);
                caixas[n.Nome] = sid;
            }

            var tubosPorColetor = new Dictionary<Coletor, List<ObjectId>>();
            foreach (var col in cols)
            foreach (var t in col.Trocos)
            {
                double r = t.Diam.DInt / 2;
                var p1 = new Point3d(t.De.X, t.De.Y, t.SolIni + r);
                var p2 = new Point3d(t.Para.X, t.Para.Y, t.SolFim + r);
                ObjectId pid = ObjectId.Null;
                rede.AddLinePipe(famTubo, tamTubo, new LineSegment3d(p1, p2), ref pid, false);
                var p = (Pipe)tr.GetObject(pid, OpenMode.ForWrite);
                TentarSet(() => p.Name = t.Nome);
                TentarSet(() => p.ResizeByInnerDiameterOrWidth(t.Diam.DInt, true));
                p.ConnectToStructure(ConnectorPositionType.Start, caixas[t.De.Nome], true);
                p.ConnectToStructure(ConnectorPositionType.End, caixas[t.Para.Nome], true);
                // reposição das cotas de cálculo (o redimensionamento pode deslocar o eixo do tubo)
                TentarSet(() => p.StartPoint = new Point3d(p.StartPoint.X, p.StartPoint.Y, t.SolIni + p.InnerDiameterOrWidth / 2));
                TentarSet(() => p.EndPoint = new Point3d(p.EndPoint.X, p.EndPoint.Y, t.SolFim + p.InnerDiameterOrWidth / 2));
                if (!tubosPorColetor.TryGetValue(col, out var lt)) tubosPorColetor[col] = lt = new List<ObjectId>();
                lt.Add(pid);
            }

            // caixas: fundo ao nível da soleira mais baixa
            foreach (var sid in caixas.Values)
            {
                var s = (Structure)tr.GetObject(sid, OpenMode.ForWrite);
                TentarSet(() => s.ControlSumpBy = StructureControlSumpType.ByDepth);
                TentarSet(() => s.SumpDepth = 0);
                TentarSet(() => s.ResizeByPipeDepths());
            }

            // peças de cada coletor nos perfis Civil 3D do respetivo Alignment
            foreach (var col in cols)
            {
                var al = als.First(a => a.Name == col.Alinhamento);
                foreach (ObjectId pvId in al.GetProfileViewIds())
                {
                    if (tubosPorColetor.TryGetValue(col, out var lt))
                        foreach (var id in lt) TentarSet(() => ((Part)tr.GetObject(id, OpenMode.ForWrite)).AddToProfileView(pvId));
                    foreach (var nm in col.Nos.Select(x => x.Nome).Distinct())
                        TentarSet(() => ((Part)tr.GetObject(caixas[nm], OpenMode.ForWrite)).AddToProfileView(pvId));
                }
            }
            ed.WriteMessage($"\nRede '{nome}': {caixas.Count} caixas, {cols.Sum(k => k.Trocos.Count)} trocos em {cols.Count} coletor(es).");
            return redeId;
        }

        /// Apaga a rede com este nome (e as suas peças) para a poder recriar.
        static void ApagarRede(CivilDocument civ, Transaction tr, string nome, Editor ed)
        {
            foreach (ObjectId id in civ.GetPipeNetworkIds())
            {
                var rede = (Network)tr.GetObject(id, OpenMode.ForRead);
                if (!rede.Name.Equals(nome, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (ObjectId pid in rede.GetPipeIds()) tr.GetObject(pid, OpenMode.ForWrite).Erase();
                foreach (ObjectId sid in rede.GetStructureIds()) tr.GetObject(sid, OpenMode.ForWrite).Erase();
                rede.UpgradeOpen();
                rede.Erase();
                ed.WriteMessage($"\nRede anterior '{nome}' substituida.");
            }
        }

        /// Procura (ou cria) um parts list com uma família de tubos circulares e uma de caixas cilíndricas.
        static bool ObterPecas(CivilDocument civ, Transaction tr, Editor ed, out ObjectId plId,
                               out ObjectId famTubo, out ObjectId tamTubo, out ObjectId famCaixa, out ObjectId tamCaixa)
        {
            famTubo = tamTubo = famCaixa = tamCaixa = ObjectId.Null;
            var set = civ.Styles.PartsListSet;

            plId = ObjectId.Null;
            foreach (ObjectId id in set)
                if (((PartsList)tr.GetObject(id, OpenMode.ForRead)).Name == "C3DTools") plId = id;
            if (plId.IsNull)
            {
                foreach (ObjectId id in set)
                {
                    var pl0 = (PartsList)tr.GetObject(id, OpenMode.ForRead);
                    if (TemFamiliaComTamanhos(tr, pl0, DomainType.Pipe) && TemFamiliaComTamanhos(tr, pl0, DomainType.Structure)) { plId = id; break; }
                }
            }
            if (plId.IsNull)
            {
                ed.WriteMessage("\nA criar parts list 'C3DTools'...");
                plId = set.Add("C3DTools");
            }
            var pl = (PartsList)tr.GetObject(plId, OpenMode.ForWrite);

            famTubo = GarantirFamilia(tr, pl, DomainType.Pipe, new[] { "PVC", "Circular" }, ed);
            famCaixa = GarantirFamilia(tr, pl, DomainType.Structure, new[] { "Concentric Cylindrical", "Cylindrical", "Cylinder" }, ed);
            if (famTubo.IsNull || famCaixa.IsNull) return false;

            tamTubo = GarantirTamanhosTubo(tr, famTubo);
            var fc = (PartFamily)tr.GetObject(famCaixa, OpenMode.ForWrite);
            if (fc.PartSizeCount == 0) fc.AddPartSize(fc.PartSizeFilter);
            tamCaixa = fc.PartSizeCount > 0 ? fc[0] : ObjectId.Null;
            if (tamTubo.IsNull || tamCaixa.IsNull) { ed.WriteMessage("\nERRO: sem tamanhos de tubo/caixa disponiveis."); return false; }
            return true;
        }

        static bool TemFamiliaComTamanhos(Transaction tr, PartsList pl, DomainType dom)
        {
            foreach (ObjectId id in pl.GetPartFamilyIdsByDomain(dom))
                if (((PartFamily)tr.GetObject(id, OpenMode.ForRead)).PartSizeCount > 0) return true;
            return false;
        }

        static ObjectId GarantirFamilia(Transaction tr, PartsList pl, DomainType dom, string[] preferidas, Editor ed)
        {
            ObjectId Procurar()
            {
                var ids = pl.GetPartFamilyIdsByDomain(dom).Cast<ObjectId>().ToList();
                foreach (var pref in preferidas)
                    foreach (var id in ids)
                        if (((PartFamily)tr.GetObject(id, OpenMode.ForRead)).Name.Contains(pref, StringComparison.OrdinalIgnoreCase)) return id;
                return ids.FirstOrDefault();
            }

            var existente = Procurar();
            if (!existente.IsNull) return existente;

            var disponiveis = PartsList.GetAvailablePartFamilies(dom);
            var escolhida = preferidas
                .Select(p => disponiveis.FirstOrDefault(f => f.Description.Contains(p, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(f => f != null) ?? disponiveis.FirstOrDefault();
            if (escolhida == null) { ed.WriteMessage($"\nERRO: catalogo sem familias de {dom}. Verifica o Pipe Network Catalog (Metric)."); return ObjectId.Null; }
            pl.AddPartFamilyByGuid(dom, escolhida.GUID);
            ed.WriteMessage($"\nFamilia adicionada: {escolhida.Description}");
            return Procurar();
        }

        /// Garante que a família de tubos tem os diâmetros do catálogo; devolve o primeiro tamanho.
        static ObjectId GarantirTamanhosTubo(Transaction tr, ObjectId famId)
        {
            var fam = (PartFamily)tr.GetObject(famId, OpenMode.ForWrite);
            if (fam.PartSizeCount <= 1)
            {
                var filtro = fam.PartSizeFilter;
                var campo = filtro.GetParamByContextAndIndex(PartContextType.PipeInnerDiameter, 0);
                if (campo?.ValueList != null)
                    for (int i = 0; i < campo.ValueList.Count; i++)
                    {
                        int k = i;
                        TentarSet(() => { campo.Value = campo.ValueList[k]; fam.AddPartSize(filtro); });
                    }
                if (fam.PartSizeCount == 0) fam.AddPartSize(filtro);
            }
            return fam.PartSizeCount > 0 ? fam[0] : ObjectId.Null;
        }

#endif
        static void Relatorio(string pasta, Editor ed, List<Coletor> cols, CriteriosEsgotos c)
        {
            var ci = CultureInfo.GetCultureInfo("pt-PT");
            var trocos = cols.SelectMany(k => k.Trocos).ToList();
            foreach (var col in cols)
            {
                ed.WriteMessage($"\n\nCOLETOR {col.Num} ('{col.Alinhamento}') - CAIXAS DE VISITA");
                ed.WriteMessage("\nCaixa   Km        Rasante   Soleira   Prof.   Queda");
                foreach (var n in col.Nos)
                    ed.WriteMessage($"\n{n.Nome,-7} {n.Km,8:F2}  {n.Rasante,8:F2}  {n.SoleiraSaida,8:F2}  {n.Rasante - n.SoleiraSaida,5:F2}   {(n.Queda > 0.005 ? n.Queda.ToString("F2") : "-")}");
                ed.WriteMessage($"\nTroco  De-Para        DN   L(m)   i(%)  Qp ini  Qp hor  h/D   V ini  V hor  Verificacao");
                foreach (var t in col.Trocos)
                    ed.WriteMessage($"\n{t.Nome,-6} {t.De.Nome}-{t.Para.Nome,-6} {t.Diam.DN,4} {t.L,6:F2} {t.Inc * 100,6:F2}  {t.QpIni,6:F2}  {t.QpHor,6:F2}  {t.HdHor,4:F2}  {t.VIni,5:F2}  {t.VHor,5:F2}  {(t.Avisos.Count == 0 ? "OK" : string.Join("; ", t.Avisos))}");
            }

            int quedas = cols.SelectMany(k => k.Nos).Count(n => n.Queda > 0.005);
            ed.WriteMessage($"\n\nResumo: {cols.Count} coletor(es), {trocos.Count} trocos, {trocos.Sum(t => t.L):F1} m, {quedas} caixas com queda, {trocos.Count(t => t.Avisos.Count > 0)} trocos com avisos.");

            try
            {
                var csv = Path.Combine(pasta, TipoRede.Atual.Csv);
                string cg = TipoRede.Atual.ColunaCarga;
                var sb = new StringBuilder();
                sb.AppendLine("Coletor;Troco;De;Para;Km De;Km Para;DN;L (m);Rasante De;Rasante Para;Soleira ini;Soleira fim;i (%);Recobr. ini;Recobr. fim;" +
                              $"{cg} ini;{cg} hor;Qp ini (l/s);Qp hor (l/s);h/D hor;V ini (m/s);V hor (m/s);Queda a jusante (m);" +
                              (TipoRede.Atual.EPluvial ? "tc (min);" : "") + "Verificacao");
                string F(double v, string f = "F2") => v.ToString(f, ci);
                foreach (var col in cols)
                foreach (var t in col.Trocos)
                    sb.AppendLine(string.Join(";", col.Num, t.Nome, t.De.Nome, t.Para.Nome, F(t.De.Km), F(t.Para.Km), t.Diam.DN, F(t.L),
                        F(t.De.Rasante), F(t.Para.Rasante), F(t.SolIni), F(t.SolFim), F(t.Inc * 100), F(t.RecIni), F(t.RecFim),
                        F(t.PopIni, "F0"), F(t.PopHor, "F0"), F(t.QpIni), F(t.QpHor), F(t.HdHor), F(t.VIni), F(t.VHor), F(t.Para.Queda)) +
                        (TipoRede.Atual.EPluvial ? ";" + F(t.Tc) : "") + ";" +
                        (t.Avisos.Count == 0 ? "OK" : string.Join(" | ", t.Avisos)));
                File.WriteAllText(csv, sb.ToString(), new UTF8Encoding(true));
                ed.WriteMessage($"\nTabela gravada em: {csv}");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nAVISO: nao foi possivel gravar CSV ({ex.Message})"); }
        }

        internal static Alignment ProcurarAlinhamento(CivilDocument civ, Transaction tr, string nome)
        {
            foreach (ObjectId id in civ.GetAlignmentIds())
            {
                var a = (Alignment)tr.GetObject(id, OpenMode.ForRead);
                if (a.Name.Equals(nome, StringComparison.OrdinalIgnoreCase)) return a;
            }
            // com um só eixo na layer o C3DBASE chama-lhe "Estrada" (sem número): "Estrada 1" e "Estrada" são o mesmo eixo
            string alt = nome == null ? null : nome.EndsWith(" 1") ? nome[..^2] : char.IsDigit(nome.LastOrDefault()) ? null : nome + " 1";
            if (alt != null)
                foreach (ObjectId id in civ.GetAlignmentIds())
                {
                    var a = (Alignment)tr.GetObject(id, OpenMode.ForRead);
                    if (a.Name.Equals(alt, StringComparison.OrdinalIgnoreCase)) return a;
                }
            return null;
        }

        internal static CivSurface ProcurarSuperficie(CivilDocument civ, Transaction tr, string nome)
        {
            foreach (ObjectId id in civ.GetSurfaceIds())
            {
                var s = (CivSurface)tr.GetObject(id, OpenMode.ForRead);
                if (s.Name == nome) return s;
            }
            return null;
        }

        static void TentarSet(Action a) { try { a(); } catch { } }
    }
}
