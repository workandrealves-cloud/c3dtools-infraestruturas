using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using CivSurface = Autodesk.Civil.DatabaseServices.Surface;

namespace C3DTools
{
    public class Base
    {
        const string LayerPontos = "TOPO_PONTOS";
        const string NomeSuperficie = "TN";

        // Layer da polilinha em planta -> nome do Alignment
        static readonly (string layer, string nome)[] Eixos =
        {
            ("EIXO_ESTRADA", "Estrada"),
            ("EIXO_ESGOTOS", "Esgotos"),
            ("EIXO_PLUVIAL", "Pluvial"),
            ("EIXO_AGUAS", "Aguas"),
            ("EIXO_GAS", "Gas"),
            ("EIXO_ELETRICIDADE", "Eletricidade"),
            ("EIXO_ITUR", "ITUR"),
        };

        // Cria superfÃ­cie TN, Alignments a partir das polilinhas e perfis longitudinais do terreno.
        [CommandMethod("C3DBASE")]
        public void CriarBase() => Executar(false);

        /// automatico: sem pedir o ponto dos perfis (à direita do levantamento), para o C3DATUALIZAR.
        public static void Executar(bool automatico)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database;
            var ed = doc.Editor;
            var civ = CivilApplication.ActiveDocument;

            Point3d? ponto = null;
            if (!automatico)
            {
                var pick = ed.GetPoint("\nPonto de insercao do primeiro perfil longitudinal: ");
                if (pick.Status != PromptStatus.OK) return;
                ponto = pick.Value;
            }

            try
            {
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var layEixos = GarantirLayer(db, tr, "C-EIXOS", 1);
                    var laySup = GarantirLayer(db, tr, "C-SUPERFICIE", 8);
                    var layPerf = GarantirLayer(db, tr, "C-PERFIS", 3);

                    // 1. SuperfÃ­cie TIN a partir dos pontos
                    var supId = ObterSuperficie(civ, tr, NomeSuperficie);
                    if (supId.IsNull)
                    {
                        var pts = new ObjectIdCollection();
                        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                        foreach (ObjectId id in ms)
                        {
                            if (id.ObjectClass.DxfName != "POINT") continue;
                            var p = (DBPoint)tr.GetObject(id, OpenMode.ForRead);
                            if (p.Layer.Equals(LayerPontos, StringComparison.OrdinalIgnoreCase))
                                pts.Add(id);
                        }
                        // levantamentos de topografia: pontos cotados como blocos/pontos noutras layers (ex.: V-NODE-TEXT)
                        string origemPts = "";
                        var vertices = pts.Count < 3 ? PontosLevantamento(db, tr, out origemPts) : null;
                        if (pts.Count < 3 && (vertices == null || vertices.Count < 3))
                        { ed.WriteMessage($"\nERRO: poucos pontos na layer {LayerPontos} (nem pontos cotados nas layers {string.Join(", ", LayersLevantamento)})."); return; }

                        supId = TinSurface.Create(db, NomeSuperficie);
                        var sup = (TinSurface)tr.GetObject(supId, OpenMode.ForWrite);
                        sup.Layer = LayerNome(tr, laySup);
                        if (vertices == null) sup.DrawingObjectsDefinition.AddFromPoints(pts, $"Pontos da layer {LayerPontos}");
                        else { sup.AddVertices(vertices); ed.WriteMessage($"\nPontos cotados do levantamento: {vertices.Count} ({origemPts})."); }
                        // limite do terreno: sem ele o TIN fecha sobre o contorno convexo dos pontos e inventa triângulos
                        // compridos nas zonas côncavas (entre ramos do levantamento, para lá dos últimos pontos)
                        var xy = vertices != null ? vertices.Cast<Point3d>().ToList()
                                                  : pts.Cast<ObjectId>().Select(i => ((DBPoint)tr.GetObject(i, OpenMode.ForRead)).Position).ToList();
                        // limite desenhado pelo projetista: o maior contorno fechado da layer LIMITE_TERRENO
                        var plsLim = ProcurarPolilinhas(db, tr, LayerLimiteTerreno);
                        var fechados = plsLim.Where(id => ((Polyline)tr.GetObject(id, OpenMode.ForRead)).Closed).ToList();
                        if (fechados.Count > 0)
                        {
                            sup.BoundariesDefinition.AddBoundaries(new ObjectIdCollection { fechados[0] }, 0.1, Autodesk.Civil.SurfaceBoundaryType.Outer, true);
                            ed.WriteMessage($"\nLimite exterior do terreno: contorno fechado da layer {LayerLimiteTerreno}" +
                                            (fechados.Count > 1 ? $" (o maior; {fechados.Count - 1} outro(s) ignorado(s))." : "."));
                        }
                        else if (plsLim.Count > 0)
                            ed.WriteMessage($"\nAVISO: a layer {LayerLimiteTerreno} tem polilinhas mas nenhuma fechada - limite ignorado (fecha-a com a propriedade Closed).");
                        sup.Rebuild();
                        AplicarLadoMaximo(db, tr, sup, xy, ed);
                        var prop = sup.GetGeneralProperties();
                        ed.WriteMessage($"\nSuperficie '{NomeSuperficie}': {(vertices == null ? pts.Count : vertices.Count)} pontos, Z {prop.MinimumElevation:F2} a {prop.MaximumElevation:F2} m");
                    }
                    else ed.WriteMessage($"\nSuperficie '{NomeSuperficie}' ja existe - reutilizada (sem recalcular o limite do terreno; para o refazer apaga a superficie e corre de novo).");

                    // 2. Alignments + 3. perfis do terreno + Profile Views
#if LT
                    ObjectId alStyle = ObjectId.Null, alLabels = ObjectId.Null;
#else
                    var alStyle = civ.Styles.AlignmentStyles[0];
                    var alLabels = civ.Styles.LabelSetStyles.AlignmentLabelSetStyles[0];
                    var prStyle = civ.Styles.ProfileStyles[0];
                    var prLabels = civ.Styles.LabelSetStyles.ProfileLabelSetStyles[0];
                    var pvStyle = civ.Styles.ProfileViewStyles[0];
                    var pvBands = civ.Styles.ProfileViewBandSetStyles[0];
#endif

                    var existentes = new Dictionary<string, Alignment>(StringComparer.OrdinalIgnoreCase);
                    foreach (ObjectId id in civ.GetAlignmentIds())
                    {
                        var a0 = (Alignment)tr.GetObject(id, OpenMode.ForRead);
                        existentes[a0.Name] = a0;
                    }

                    Point3d ins;
                    if (ponto != null) ins = ponto.Value;
                    else
                    {
                        var gs = ((CivSurface)tr.GetObject(supId, OpenMode.ForRead)).GetGeneralProperties();
                        ins = new Point3d(gs.MaximumCoordinateX + 200, gs.MinimumCoordinateY, 0);
                    }
                    // uma polilinha -> "Esgotos"; vÃ¡rias (ex.: coletores de uma rede ramificada) -> "Esgotos 1", "Esgotos 2"...
                    var eixos = new List<(ObjectId pl, string nome)>();
                    foreach (var (layer, nomeBase) in Eixos)
                    {
                        var pls = ProcurarPolilinhas(db, tr, layer);
                        if (pls.Count == 0) { ed.WriteMessage($"\nAVISO: sem polilinha na layer {layer}."); continue; }
                        for (int i = 0; i < pls.Count; i++) eixos.Add((pls[i], pls.Count == 1 ? nomeBase : $"{nomeBase} {i + 1}"));
                    }

                    foreach (var (plId, nome) in eixos)
                    {
                        // eixo já existente: fica se a polilinha não mudou; se mudou, é refeito (com os perfis)
                        if (existentes.TryGetValue(nome, out var antigo))
                        {
                            if (IgualAPolilinha(antigo, (Polyline)tr.GetObject(plId, OpenMode.ForRead))) { ed.WriteMessage($"\nEixo '{nome}' sem alteracoes."); continue; }
                            ApagarEixo(tr, antigo);
                            ed.WriteMessage($"\nEixo '{nome}' alterado - refeito a partir da polilinha.");
                        }

                        var opts = new PolylineOptions
                        {
                            PlineId = plId,
                            AddCurvesBetweenTangents = false,
                            EraseExistingEntities = false,
                        };
                        var alId = Alignment.Create(civ, opts, nome, ObjectId.Null, layEixos, alStyle, alLabels);
                        var al = (Alignment)tr.GetObject(alId, OpenMode.ForRead);

#if LT
                        ed.WriteMessage($"\nEixo '{nome}': {al.Length:F2} m");
                        continue;
#else
                        var prId = Profile.CreateFromSurface($"{nome} - TN", alId, supId, layPerf, prStyle, prLabels);
                        // coletores de esgotos: o perfil longitudinal é desenhado pelo C3DESGOTOS
                        if (nome.StartsWith("Esgotos", StringComparison.OrdinalIgnoreCase) || nome.StartsWith("Gas", StringComparison.OrdinalIgnoreCase))
                        {
                            ed.WriteMessage($"\nAlignment '{nome}': {al.Length:F2} m  ->  perfil TN criado (perfil longitudinal no C3DESGOTOS)");
                            continue;
                        }
                        var pvId = ProfileView.Create(alId, ins, $"PL {nome}", pvBands, pvStyle);
                        var pv = (ProfileView)tr.GetObject(pvId, OpenMode.ForWrite);
                        pv.Layer = LayerNome(tr, layPerf);

                        ed.WriteMessage($"\nAlignment '{nome}': {al.Length:F2} m  ->  perfil TN + Profile View criados");

                        // empilha o perfil seguinte por baixo do anterior
                        var ext = pv.GeometricExtents;
                        double alt = ext.MaxPoint.Y - ext.MinPoint.Y;
                        ins = new Point3d(ins.X, ins.Y - alt * 1.3 - 60.0, 0); // folga para o tÃ­tulo do perfil seguinte
#endif
                    }
                    tr.Commit();
                }
                ed.WriteMessage("\nC3DBASE concluido. Faz ZOOM EXTENTS para ver os perfis.\n");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nERRO C3DBASE: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n");
            }
        }

        // layers de pontos cotados em levantamentos (blocos ou pontos com cota no Z)
        static readonly string[] LayersLevantamento = { "V-NODE-TEXT", "V-NODE", "PONTOS", "PONTOS_COTADOS", "TOPO", "PUNTOS", "SPOT" };

        /// Layer com nome típico de pontos cotados (português, espanhol, inglês, exportações de topografia)?
        static bool LayerDePontos(string l) =>
            LayersLevantamento.Contains(l) || l.Contains("PONTO") || l.Contains("PUNTO") || l.Contains("NODE") || l.Contains("SPOT") || l.Contains("COTAS");

        /// Pontos cotados de um levantamento: blocos (ponto de inserção) e pontos com Z nas layers típicas
        /// (ou em layers com "PONTO"/"PUNTO"/"NODE" no nome); sem layer típica, os POINT com Z de qualquer layer;
        /// sem duplicados e só com Z > 0.
        static Point3dCollection PontosLevantamento(Database db, Transaction tr, out string origem)
        {
            var res = new Point3dCollection(); var vistos = new HashSet<(long, long)>();
            var porLayer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            var outros = new List<(Point3d p, string lay)>();   // POINT com Z noutras layers
            foreach (ObjectId id in ms)
            {
                string dxf = id.ObjectClass.DxfName;
                if (dxf != "INSERT" && dxf != "POINT") continue;
                var e = (Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(id, OpenMode.ForRead);
                string l = e.Layer.ToUpperInvariant();
                var p = e is BlockReference br ? br.Position : ((DBPoint)e).Position;
                if (p.Z <= 0) continue;
                if (!LayerDePontos(l)) { if (dxf == "POINT") outros.Add((p, e.Layer)); continue; }
                if (!vistos.Add(((long)Math.Round(p.X * 100), (long)Math.Round(p.Y * 100)))) continue;
                res.Add(p);
                porLayer[e.Layer] = porLayer.TryGetValue(e.Layer, out var n) ? n + 1 : 1;
            }
            if (res.Count < 20)
                foreach (var (p, lay) in outros)
                {
                    if (!vistos.Add(((long)Math.Round(p.X * 100), (long)Math.Round(p.Y * 100)))) continue;
                    res.Add(p); porLayer[lay] = porLayer.TryGetValue(lay, out var n) ? n + 1 : 1;
                }
            // sem pontos cotados suficientes: cotas escritas como texto na planta (levantamentos vindos de PDF, plantas
            // de arquitetura): um número com 1 ou 2 casas decimais é uma cota no ponto de inserção do texto
            if (res.Count < 20)
            {
                var txt = new List<(Point3d p, string lay)>();
                foreach (ObjectId id in ms)
                {
                    string dxf = id.ObjectClass.DxfName;
                    if (dxf != "TEXT" && dxf != "MTEXT") continue;
                    var e = (Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(id, OpenMode.ForRead);
                    string l = e.Layer.ToUpperInvariant();
                    if (l.StartsWith("EIXO_") || l.StartsWith("C-") || l.Contains("LOTE") || l.Contains("DIM") || l.Contains("COTAGEM") || l.Contains("LEGENDA")) continue;
                    string v = (e is DBText dt ? dt.TextString : ((MText)e).Text).Trim();
                    if (!System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d{1,4}[.,]\d{1,2}$")) continue;
                    double z = double.Parse(v.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                    var ip = e is DBText d2 ? d2.Position : ((MText)e).Location;
                    txt.Add((new Point3d(ip.X, ip.Y, z), e.Layer));
                }
                if (txt.Count >= 20)
                {
                    foreach (var (pt, lay) in CotasCoerentes(txt))
                    {
                        if (!vistos.Add(((long)Math.Round(pt.X * 100), (long)Math.Round(pt.Y * 100)))) continue;
                        res.Add(pt); string k = lay + " (cotas em texto)";
                        porLayer[k] = porLayer.TryGetValue(k, out var n) ? n + 1 : 1;
                    }
                }
            }
            origem = string.Join(", ", porLayer.Select(kv => $"{kv.Value} na layer {kv.Key}"));
            return res;
        }

        /// Cotas em texto que são mesmo cotas de terreno: números como larguras de vias (5.5, 6.0), áreas ou
        /// cotagens de arquitetura são descartados em três passos:
        /// 1) gama global larga (só números absurdos): mediana ± 60 m;
        /// 2) a layer com mais cotas é a referência e verifica-se a si própria: sai, por passagens, a cota que se
        ///    afasta mais de max(3 m, 3 × desvio local, 20 % da distância aos vizinhos) da mediana das 6 cotas mais próximas a menos de 40 m;
        /// 3) as cotas das outras layers (etiquetas de curvas de nível, textos soltos) só entram se cumprirem o mesmo
        ///    critério contra as cotas da referência (ou, sem referência por perto, se estiverem na gama dela ± 3 m):
        ///    assim números juntos uns dos outros não se validam entre si.
        internal static List<(Point3d p, string lay)> CotasCoerentes(List<(Point3d p, string lay)> txt)
        {
            static double Mediana(List<double> v) { v.Sort(); int n = v.Count; return n % 2 == 1 ? v[n / 2] : (v[n / 2 - 1] + v[n / 2]) / 2; }
            if (txt.Count == 0) return txt;
            double med = Mediana(txt.Select(t => t.p.Z).ToList());
            const double banda = 60;   // o filtro local (passos 2 e 3) é que separa; aqui só os números absurdos
            var g = txt.Where(t => Math.Abs(t.p.Z - med) <= banda).ToList();
            if (g.Count == 0) return g;
            string principal = g.GroupBy(t => t.lay, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).First().Key;
            var refs = g.Where(t => t.lay.Equals(principal, StringComparison.OrdinalIgnoreCase)).Select(t => t.p).ToList();

            // razão desvio/tolerância de p contra as cotas de 'pts' (grelha de 40 m); null sem 3 vizinhos
            double? Razao(Point3d p, List<Point3d> pts, Dictionary<(long, long), List<int>> cel)
            {
                long cx = (long)Math.Floor(p.X / 40), cy = (long)Math.Floor(p.Y / 40);
                var viz = new List<(double d, double z)>();
                for (long a = cx - 1; a <= cx + 1; a++)
                    for (long b = cy - 1; b <= cy + 1; b++)
                        if (cel.TryGetValue((a, b), out var l))
                            foreach (int j in l)
                            {
                                double d = Math.Sqrt((pts[j].X - p.X) * (pts[j].X - p.X) + (pts[j].Y - p.Y) * (pts[j].Y - p.Y));
                                if (d <= 40 && d > 0.01) viz.Add((d, pts[j].Z));
                            }
                if (viz.Count < 3) return null;
                var z6 = viz.OrderBy(v => v.d).Take(6).Select(v => v.z).ToList();
                double mz = Mediana(z6.ToList());
                double dl = Mediana(z6.Select(z => Math.Abs(z - mz)).ToList()) * 1.4826;
                // tolerância: 3 m, o desvio local, ou 20 % da distância aos vizinhos (encostas inclinadas e pontos esparsos)
                double dv = Mediana(viz.OrderBy(v => v.d).Take(6).Select(v => v.d).ToList());
                return Math.Abs(p.Z - mz) / Math.Max(Math.Max(3, 3 * dl), 0.2 * dv);
            }
            Dictionary<(long, long), List<int>> Grelha(List<Point3d> pts)
            {
                var cel = new Dictionary<(long, long), List<int>>();
                for (int i = 0; i < pts.Count; i++)
                {
                    var k = ((long)Math.Floor(pts[i].X / 40), (long)Math.Floor(pts[i].Y / 40));
                    if (!cel.TryGetValue(k, out var l)) cel[k] = l = new();
                    l.Add(i);
                }
                return cel;
            }

            // 2) a referência limpa-se a si própria (no máximo 20 passagens; em cada uma sai o pior de cada zona de 40 m)
            for (int it = 0; it < 20; it++)
            {
                var cel = Grelha(refs);
                var r = refs.Select(p => Razao(p, refs, cel) ?? 0).ToList();
                var piores = new HashSet<int>();
                foreach (var l in cel.Values)
                {
                    int k = l.OrderByDescending(i => r[i]).First();
                    if (r[k] > 1) piores.Add(k);
                }
                if (piores.Count == 0) break;
                refs = refs.Where((p, i) => !piores.Contains(i)).ToList();
            }
            var celR = Grelha(refs);
            double lo = refs.Min(p => p.Z) - 3, hi = refs.Max(p => p.Z) + 3;
            var setR = new HashSet<Point3d>(refs);
            var res = new List<(Point3d p, string lay)>();
            foreach (var t in g)
            {
                if (t.lay.Equals(principal, StringComparison.OrdinalIgnoreCase)) { if (setR.Contains(t.p)) res.Add(t); continue; }
                var r = Razao(t.p, refs, celR);
                if (r == null ? t.p.Z >= lo && t.p.Z <= hi : r <= 1) res.Add(t);
            }
            return res;
        }

        const string LayerLimiteTerreno = "LIMITE_TERRENO";

        /// Lado máximo dos triângulos com salvaguarda: o limite só fica se nenhum eixo, implantação ou lancil, no
        /// máximo 5 % dos vértices dos lotes (cantos fora do levantamento, com cota inventada) e no máximo 2 % dos
        /// pontos do levantamento que estavam sobre o terreno ficarem fora dele; senão alarga-se (× 1,5) até 200 m e,
        /// se não chegar (levantamentos por perfis), fica sem limite.
        static void AplicarLadoMaximo(Database db, Transaction tr, TinSurface sup, List<Point3d> xy, Editor ed)
        {
            bool Sobre(Point2d p) { try { return !double.IsNaN(sup.FindElevationAtXY(p.X, p.Y)); } catch { return false; } }
            // amostras: elementos do projeto e (até 2000) pontos do levantamento, os que estão sobre o terreno sem limite
            var proj = new List<Point2d>(); var lotes = new List<Point2d>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass.DxfName != "LWPOLYLINE") continue;
                var pl = (Polyline)tr.GetObject(id, OpenMode.ForRead);
                string l = pl.Layer.ToUpperInvariant();
                bool eixo = l.StartsWith("EIXO_"), lote = l == "LOTES" || l == "IMPLANTACAO" || l == "EDIFICIO" || l == "LANCIL";
                if (!eixo && !lote) continue;
                for (int i = 0; i < pl.NumberOfVertices; i++)
                {
                    var a = pl.GetPoint2dAt(i); (l == "LOTES" ? lotes : proj).Add(a);
                    if (eixo && i + 1 < pl.NumberOfVertices)
                    {
                        var b = pl.GetPoint2dAt(i + 1); int n = (int)(a.GetDistanceTo(b) / 5);
                        for (int k = 1; k < n; k++) proj.Add(new Point2d(a.X + (b.X - a.X) * k / n, a.Y + (b.Y - a.Y) * k / n));
                    }
                }
            }
            int passo = Math.Max(1, xy.Count / 2000);
            var lev = xy.Where((p, i) => i % passo == 0).Select(p => new Point2d(p.X, p.Y)).ToList();
            proj = proj.Where(Sobre).ToList(); lotes = lotes.Where(Sobre).ToList(); lev = lev.Where(Sobre).ToList();

            double L = ComprimentoMaxTriangulo(xy, out double esp);
            for (; L <= LadoMax + 1e-6; L *= 1.5)
            {
                sup.BuildOptions.UseMaximumTriangleLength = true;
                sup.BuildOptions.MaximumTriangleLength = L;
                sup.Rebuild();
                int foraP = proj.Count(p => !Sobre(p)), foraL = lev.Count(p => !Sobre(p)), foraLt = lotes.Count(p => !Sobre(p));
                if (foraP == 0 && foraL <= 0.02 * lev.Count && foraLt <= 0.05 * lotes.Count)
                {
                    ed.WriteMessage($"\nLimite do terreno: triangulos do bordo com lado > {L:F0} m eliminados (espacamento tipico dos pontos {esp:F1} m; " +
                                    $"eixos e implantacoes continuam sobre o terreno, {lev.Count - foraL} de {lev.Count} pontos verificados).");
                    if (foraLt > 0) ed.WriteMessage($"\nAVISO: {foraLt} vertice(s) de lotes ficam fora do terreno (zona sem pontos cotados, cota antes inventada) - acrescenta pontos nessa zona se forem precisos.");
                    return;
                }
            }
            sup.BuildOptions.UseMaximumTriangleLength = false;
            sup.Rebuild();
            ed.WriteMessage($"\nAVISO: levantamento irregular (ex.: por perfis) - o terreno fica sem limite automatico, sobre o contorno convexo dos pontos. " +
                            $"Desenha o limite numa polilinha fechada na layer {LayerLimiteTerreno}.");
        }
        const double LadoMin = 40, LadoMax = 200;

        /// Lado máximo dos triângulos do terreno: 6 × o percentil 90 da distância de cada ponto ao vizinho mais
        /// próximo (o espaçamento típico do levantamento), entre 40 e 200 m. Nos levantamentos em grelha
        /// (8 a 20 m) não corta nada; corta os triângulos que atravessam zonas sem pontos.
        internal static double ComprimentoMaxTriangulo(List<Point3d> p, out double espacamento)
        {
            espacamento = 0;
            if (p.Count < 3) return LadoMax;
            double minX = p.Min(q => q.X), minY = p.Min(q => q.Y), maxX = p.Max(q => q.X), maxY = p.Max(q => q.Y);
            double cel = Math.Max(1, Math.Sqrt(Math.Max(1, (maxX - minX) * (maxY - minY)) / p.Count) * 2);
            var g = new Dictionary<(long, long), List<int>>();
            for (int i = 0; i < p.Count; i++)
            {
                var k = ((long)Math.Floor((p[i].X - minX) / cel), (long)Math.Floor((p[i].Y - minY) / cel));
                if (!g.TryGetValue(k, out var l)) g[k] = l = new();
                l.Add(i);
            }
            var nn = new List<double>();
            for (int i = 0; i < p.Count; i++)
            {
                long cx = (long)Math.Floor((p[i].X - minX) / cel), cy = (long)Math.Floor((p[i].Y - minY) / cel);
                double best = double.MaxValue;
                for (int r = 1; r <= 64 && (best == double.MaxValue || best > (r - 1) * cel); r++)
                    for (long a = cx - r; a <= cx + r; a++)
                        for (long b = cy - r; b <= cy + r; b++)
                        {
                            if (Math.Max(Math.Abs(a - cx), Math.Abs(b - cy)) != r && r > 1) continue;   // só o anel novo
                            if (!g.TryGetValue((a, b), out var l)) continue;
                            foreach (int j in l)
                                if (j != i) { double d = Math.Sqrt((p[j].X - p[i].X) * (p[j].X - p[i].X) + (p[j].Y - p[i].Y) * (p[j].Y - p[i].Y)); if (d > 0.01 && d < best) best = d; }
                        }
                if (best < double.MaxValue) nn.Add(best);
            }
            if (nn.Count == 0) return LadoMax;
            nn.Sort();
            espacamento = nn[(int)Math.Min(nn.Count - 1, Math.Floor(0.9 * nn.Count))];
            return Math.Min(LadoMax, Math.Max(LadoMin, 6 * espacamento));
        }

        static ObjectId ObterSuperficie(CivilDocument civ, Transaction tr, string nome)
        {
            foreach (ObjectId id in civ.GetSurfaceIds())
                if (((CivSurface)tr.GetObject(id, OpenMode.ForRead)).Name == nome) return id;
            return ObjectId.Null;
        }

        /// Polilinhas da layer, da mais comprida para a mais curta.
        /// O eixo coincide com a polilinha (comprimento e extremos, ao centímetro)?
        static bool IgualAPolilinha(Alignment al, Polyline pl)
        {
            if (Math.Abs(al.Length - pl.Length) > 0.01) return false;
            double x0 = 0, y0 = 0, x1 = 0, y1 = 0;
            try { al.PointLocation(al.StartingStation, 0, ref x0, ref y0); al.PointLocation(al.EndingStation, 0, ref x1, ref y1); }
            catch { return false; }
            var a = pl.GetPoint3dAt(0); var b = pl.GetPoint3dAt(pl.NumberOfVertices - 1);
            return Math.Abs(a.X - x0) < 0.01 && Math.Abs(a.Y - y0) < 0.01 && Math.Abs(b.X - x1) < 0.01 && Math.Abs(b.Y - y1) < 0.01;
        }

        /// Apaga um eixo com as vistas de perfil e os perfis.
        static void ApagarEixo(Transaction tr, Alignment al)
        {
            foreach (ObjectId id in al.GetProfileViewIds()) try { tr.GetObject(id, OpenMode.ForWrite).Erase(); } catch { }
            foreach (ObjectId id in al.GetProfileIds()) try { tr.GetObject(id, OpenMode.ForWrite).Erase(); } catch { }
            al.UpgradeOpen(); al.Erase();
        }

        static List<ObjectId> ProcurarPolilinhas(Database db, Transaction tr, string layer)
        {
            var lista = new List<(ObjectId id, double comp)>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass.DxfName != "LWPOLYLINE") continue;
                var pl = (Polyline)tr.GetObject(id, OpenMode.ForRead);
                if (pl.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase)) lista.Add((id, pl.Length));
            }
            return lista.OrderByDescending(p => p.comp).Select(p => p.id).ToList();
        }

        static ObjectId GarantirLayer(Database db, Transaction tr, string nome, short cor)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(nome)) return lt[nome];
            lt.UpgradeOpen();
            var ltr = new LayerTableRecord
            {
                Name = nome,
                Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, cor),
            };
            var id = lt.Add(ltr);
            tr.AddNewlyCreatedDBObject(ltr, true);
            return id;
        }

        static string LayerNome(Transaction tr, ObjectId layerId) =>
            ((LayerTableRecord)tr.GetObject(layerId, OpenMode.ForRead)).Name;
    }
}
