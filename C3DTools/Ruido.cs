using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Ent = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace C3DTools
{
    /// <summary>
    /// C3DRUIDO: mapa de ruído do loteamento (Lden e Ln, a 4 m do solo) pelo método CNOSSOS-EU, a partir dos eixos dos
    /// arruamentos e do tráfego de cada via, do modelo do terreno, dos edifícios existentes (layer EDIFICIO) e das
    /// implantações propostas (layer IMPLANTACAO, com cotas de soleira e alturas do quadro sinótico); níveis nas fachadas
    /// de cada lote e verificação dos valores limite do Regulamento Geral do Ruído.
    /// </summary>
    public class Ruido
    {
        public const string LayerLden = "C-RUIDO-LDEN", LayerLn = "C-RUIDO-LN", LayerLdenRef = "C-RUIDO-LDEN-REF", LayerLnRef = "C-RUIDO-LN-REF", LayerFachadas = "C-RUIDO-FACHADAS";
        public const string Csv = "Ruido_resultados.csv";
        static readonly CultureInfo PT = CultureInfo.GetCultureInfo("pt-PT");

        /// Classes de 5 dB e cores (aproximação ACI da escala da NP ISO 1996-2 usada nos mapas de ruído).
        public static readonly double[] LimitesClasses = { 35, 40, 45, 50, 55, 60, 65, 70, 75, 80 };
        public static readonly short[] CoresClasses = { 81, 80, 94, 50, 42, 30, 10, 242, 210, 150, 174 };
        public static string NomeClasse(int i) => i == 0 ? $"≤ {LimitesClasses[0]:0}" : i == LimitesClasses.Length ? $"> {LimitesClasses[^1]:0}" : $"{LimitesClasses[i - 1]:0} – {LimitesClasses[i]:0}";
        public static int Classe(double v) { int i = 0; while (i < LimitesClasses.Length && v > LimitesClasses[i]) i++; return i; }

        class Edificio { public List<Point2d> Pol; public double Base, Altura; public string Lote; public LoteQuadro Q; public bool Novo; }
        public class Lacunas { public int Pontos, Calibracao; public double PctMalha, Desvio, DesvioPadrao; }
        public class Fachada { public string Lote; public double X, Y, Z, Ld, Le, Ln, Lden, LdenRef, LnRef; public int Piso; public string Orientacao; }

        [CommandMethod("C3DRUIDO")]
        public void Mapa()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database; var ed = doc.Editor; var civ = CivilApplication.ActiveDocument;
            void Log(string m) => ed.WriteMessage("\n" + m);
            var rel = Stopwatch.StartNew();
            try
            {
                var pasta = Esgotos.PastaDoDesenho(doc);
                var c = CriteriosRuido.Carregar(pasta, out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de criterios do ruido: {cfg}" : $"Criterios lidos de: {cfg}");
                var cv = CriteriosViaria.Carregar(pasta, out _, out _);
                var quadro = QuadroSinotico.DoProjeto(pasta, c.Lotes, Log);
                if (quadro.Count > 0 && (c.Lotes == null || c.Lotes.Count == 0)) { c.Lotes = quadro; c.Gravar(cfg); }

                using var tr = db.TransactionManager.StartTransaction();
                var sup = Esgotos.ProcurarSuperficie(civ, tr, cv.Superficie);
                if (sup == null) { Log($"ERRO: superficie '{cv.Superficie}' nao existe. Corre o C3DBASE."); return; }

                // ---- vias (2 filas de tráfego a ±1/4 da largura da faixa)
                var vias = new List<(FonteRuido f, List<List<Point2d>> filas, double L)>();
                foreach (var fr in c.Fontes)
                {
                    var al = Esgotos.ProcurarAlinhamento(civ, tr, fr.Eixo);
                    var filas = new List<List<Point2d>>();
                    double L = 0;
                    if (al != null)
                    {
                        L = al.Length;
                        foreach (var off in new[] { -fr.Largura / 4, fr.Largura / 4 })
                        {
                            var fila = new List<Point2d>();
                            int n = Math.Max(2, (int)Math.Ceiling(al.Length / 2.0));
                            for (int i = 0; i <= n; i++) { double x = 0, y = 0; al.PointLocation(al.StartingStation + al.Length * i / n, off, ref x, ref y); fila.Add(new Point2d(x, y)); }
                            filas.Add(fila);
                        }
                    }
                    else foreach (var pl in Polilinhas(db, tr, fr.Eixo)) { filas.Add(pl); L += Comp(pl); }
                    if (filas.Count == 0) { Log($"AVISO: via '{fr.Nome}': eixo/layer '{fr.Eixo}' nao encontrado - ignorada."); continue; }
                    vias.Add((fr, filas, L));
                }

                // ---- tráfego das zonas habitacionais existentes e tráfego gerado pelo loteamento (TMDA adicional por via)
                var extraRef = new double[vias.Count]; var extraGer = new double[vias.Count];
                foreach (var z in c.Habitacao ?? new())
                {
                    var pols = Infra.Poligonos(db, tr, z.Layer); if (pols.Count == 0 && z.Fogos <= 0) continue;
                    int fogosZ = z.Fogos > 0 ? z.Fogos : pols.Count;
                    int vi = vias.FindIndex(v => v.f.Eixo.Equals(z.Via, StringComparison.OrdinalIgnoreCase) || v.f.Nome.Equals(z.Via, StringComparison.OrdinalIgnoreCase));
                    if (vi < 0) { Log($"AVISO: zona habitacional '{z.Layer}': via '{z.Via}' nao encontrada - trafego ignorado."); continue; }
                    extraRef[vi] += fogosZ * z.CarrosPorFogo * z.Viagens;
                    Log($"Ruido: zona habitacional {z.Layer}: {fogosZ} fogos x {z.CarrosPorFogo:F1} carros x {z.Viagens:F1} viagens = {fogosZ * z.CarrosPorFogo * z.Viagens:F0} veic/dia em {vias[vi].f.Nome}.");
                }
                var mem = DadosMemoria.Carregar(pasta, null, out _, out _);
                int fogos = FogosLotes.Total(pasta, quadro.Count);
                double tmdaGer = fogos * c.CarrosPorFogo * c.ViagensPorCarro;
                // lotes sem habitação: viagens geradas pela superfície de pavimento (valores de referência para estudos de tráfego)
                double Taxa(string uso)
                {
                    uso = (uso ?? "").ToLowerInvariant();
                    return uso.Contains("habita") ? 0 : uso.Contains("ind") || uso.Contains("armaz") ? 1.5 : uso.Contains("com") || uso.Contains("serv") ? 8.0
                         : uso.Contains("tur") ? 3.0 : uso.Contains("equip") ? 4.0 : 0;
                }
                double spAct = quadro.Where(q => Taxa(q.Uso) > 0).Sum(q => q.SP), tmdaAct = quadro.Sum(q => q.SP / 100 * Taxa(q.Uso));
                tmdaAtividades = tmdaAct;
                if (tmdaAct > 0)
                {
                    Log($"Ruido: trafego gerado pelas atividades (industria/armazens 1,5; comercio/servicos 8; turismo 3; equipamentos 4 viagens/dia por 100 m2): {spAct:F0} m2 de pavimento = {tmdaAct:F0} veic/dia.");
                    tmdaGer += tmdaAct;
                }
                if (tmdaGer <= 0) tmdaGer = Math.Max(quadro.Count, 1) * c.CarrosPorFogo * c.ViagensPorCarro;
                var acessos = Enumerable.Range(0, vias.Count).Where(i => vias[i].f.Acesso).ToList();
                foreach (var i in acessos) extraGer[i] = tmdaGer / acessos.Count;
                Log($"Ruido: trafego gerado pelo loteamento: {fogos} fogos x {c.CarrosPorFogo:F1} carros x {c.ViagensPorCarro:F1} viagens = {fogos * c.CarrosPorFogo * c.ViagensPorCarro:F0} veic/dia" + (tmdaAct > 0 ? $" + {tmdaAct:F0} das atividades" : "") + $"; total {tmdaGer:F0} veic/dia, repartido por {acessos.Count} via(s) de acesso.");

                // ---- edifícios: existentes e propostos (lotes do quadro sinótico)
                var lotes = Infra.Lotes(db, tr);
                var eds = new List<Edificio>();
                foreach (var p in Infra.Poligonos(db, tr, Infra.LayerImplantacao))
                {
                    var cc = Infra.Centro(p);
                    var lote = lotes.FirstOrDefault(l => Infra.Dentro(l.pol, cc.X, cc.Y)).nome;
                    var q = quadro.FirstOrDefault(x => x.Lote.Equals(lote, StringComparison.OrdinalIgnoreCase));
                    double t = Esgotos.Cota(sup, cc.X, cc.Y, 0);
                    eds.Add(new Edificio { Pol = p, Lote = lote, Q = q, Novo = true, Base = q != null && q.CotaSoleira > 0 ? q.CotaSoleira : t, Altura = q?.AlturaFachada > 0 ? q.AlturaFachada : 3 * 2 + 1 });
                }
                foreach (var p in Infra.Poligonos(db, tr, Infra.LayerEdificios))
                {
                    if (Infra.Area(p) < 6) continue;
                    var cc = Infra.Centro(p);
                    eds.Add(new Edificio { Pol = p, Base = Esgotos.Cota(sup, cc.X, cc.Y, 0), Altura = c.AlturaExistentes });
                }
                var industrias = (c.Industrias ?? new()).SelectMany(f => Infra.Poligonos(db, tr, f.Layer).Select(p => (f, p))).ToList();
                Log($"Ruido: {vias.Count} vias, {industrias.Count} areas industriais, {eds.Count(e => e.Novo)} edificios propostos e {eds.Count(e => !e.Novo)} existentes; {quadro.Count} lotes no quadro sinotico.");

                // ---- situação de referência: mapas municipais inseridos no desenho ou modelo
                MapaImagem mLden = null, mLn = null;
                string modo = (c.Referencia ?? "").ToLowerInvariant();
                if (!modo.StartsWith("modelo"))
                {
                    mLden = MapaImagem.Ler(db, tr, c.LayerMapaLden, c.PaletaLden, Log);
                    mLn = MapaImagem.Ler(db, tr, c.LayerMapaLn, c.PaletaLn, Log);
                    if ((mLden == null) != (mLn == null)) { Log("AVISO: so um dos mapas municipais (Lden/Ln) esta no desenho - usado o modelo para a situacao de referencia."); mLden = mLn = null; }
                    if (modo.StartsWith("mapa") && mLden == null) Log($"AVISO: modo 'Mapa municipal' mas sem imagens nas layers {c.LayerMapaLden}/{c.LayerMapaLn} - usado o modelo.");
                }
                bool porMapa = mLden != null;
                Log(porMapa ? "Ruido: situacao de referencia a partir dos mapas de ruido municipais." : "Ruido: situacao de referencia calculada (vias, industrias e habitacao existentes).");

                // ---- extensão do mapa: lotes (ou implantações / fontes) com margem
                var ext = new Extents3d();
                bool tem = false;
                void Add(double x, double y) { if (!tem) { ext = new Extents3d(new Point3d(x, y, 0), new Point3d(x, y, 0)); tem = true; } else ext.AddPoint(new Point3d(x, y, 0)); }
                foreach (var l in lotes) foreach (var p in l.pol) Add(p.X, p.Y);
                if (!tem) foreach (var e in eds.Where(e => e.Novo)) foreach (var p in e.Pol) Add(p.X, p.Y);
                if (!tem) foreach (var v in vias) foreach (var f in v.filas) foreach (var p in f) Add(p.X, p.Y);
                double mx0 = Math.Floor((ext.MinPoint.X - c.Margem) / c.Malha) * c.Malha, my0 = Math.Floor((ext.MinPoint.Y - c.Margem) / c.Malha) * c.Malha;
                double mx1 = ext.MaxPoint.X + c.Margem, my1 = ext.MaxPoint.Y + c.Margem;

                // ---- cena: terreno (2 m), topo dos edifícios e solo (1 m); a referência não tem os edifícios propostos
                double rx0 = mx0 - 20, ry0 = my0 - 20, rx1 = mx1 + 20, ry1 = my1 + 20;
                foreach (var v in vias) foreach (var f in v.filas) foreach (var p in f)
                        { rx0 = Math.Min(rx0, p.X - 20); ry0 = Math.Min(ry0, p.Y - 20); rx1 = Math.Max(rx1, p.X + 20); ry1 = Math.Max(ry1, p.Y + 20); }
                var ter = new Raster(rx0, ry0, rx1, ry1, 2.0);
                for (int j = 0; j < ter.Ny; j++) for (int i = 0; i < ter.Nx; i++) ter[i, j] = (float)Esgotos.Cota(sup, ter.Xc(i), ter.Yc(j), double.NaN);
                ter.Preencher();
                (Raster topo, Raster g) Cobertura(bool comPropostos)
                {
                    var topo = new Raster(rx0, ry0, rx1, ry1, 1.0); var gr = new Raster(rx0, ry0, rx1, ry1, 1.0);
                    Array.Fill(topo.V, float.NaN); Array.Fill(gr.V, (float)c.GSolo);
                    foreach (var e in eds.Where(e => comPropostos || !e.Novo))
                    {
                        double x0 = e.Pol.Min(p => p.X), x1 = e.Pol.Max(p => p.X), y0 = e.Pol.Min(p => p.Y), y1 = e.Pol.Max(p => p.Y);
                        for (int j = Math.Max(0, (int)((y0 - ry0) / 1.0)); j <= Math.Min(topo.Ny - 1, (int)((y1 - ry0) / 1.0) + 1); j++)
                            for (int i = Math.Max(0, (int)((x0 - rx0) / 1.0)); i <= Math.Min(topo.Nx - 1, (int)((x1 - rx0) / 1.0) + 1); i++)
                                if (Infra.Dentro(e.Pol, topo.Xc(i), topo.Yc(j))) { topo[i, j] = (float)(e.Base + e.Altura); gr[i, j] = 0; }
                    }
                    foreach (var v in vias)
                        foreach (var fila in v.filas)
                            for (int k = 1; k < fila.Count; k++)
                            {
                                var a = fila[k - 1]; var b = fila[k]; double hw = v.f.Largura / 4 + 0.5;
                                for (double y = Math.Min(a.Y, b.Y) - hw; y <= Math.Max(a.Y, b.Y) + hw; y += 1)
                                    for (double x = Math.Min(a.X, b.X) - hw; x <= Math.Max(a.X, b.X) + hw; x += 1)
                                        if (Infra.DistSeg(x, y, a.X, a.Y, b.X, b.Y) <= hw)
                                        {
                                            int i = (int)Math.Round(x - rx0), j = (int)Math.Round(y - ry0);
                                            if (i >= 0 && j >= 0 && i < gr.Nx && j < gr.Ny) gr[i, j] = 0;
                                        }
                            }
                    return (topo, gr);
                }
                var (topoF, grF) = Cobertura(true);
                var (topoR, grR) = porMapa ? (topoF, grF) : Cobertura(false);

                // ---- emissão (CNOSSOS-EU), segmentos de 2 m; tráfego por período: horário indicado ou repartição do TMDA
                double[] horas = { 13, 3, 8 }, pct = { c.PctDia, c.PctEntardecer, c.PctNoite };
                string[] nomesP = { "Diurno (7h-20h)", "Entardecer (20h-23h)", "Noturno (23h-7h)" };
                var emissao = new List<string[]>();
                double[] Qh(FonteRuido fr, double tmda, double extra)
                {
                    var q = new double[3];
                    double[] dado = { fr.QDia, fr.QEntardecer, fr.QNoite };
                    for (int p = 0; p < 3; p++) q[p] = (tmda <= 0 ? 0 : dado[p] > 0 ? dado[p] : tmda * pct[p] / 100 / horas[p]) + extra * pct[p] / 100 / horas[p];
                    return q;
                }
                Cnossos.Cena Cena(Raster topo, Raster gr, Func<int, (double tmda, double extra)> trafego, bool comIndustria, bool registar)
                {
                    var cena = new Cnossos.Cena { Terreno = ter, Topo = topo, G = gr, DistMax = c.DistMax, PFav = new[] { c.PFavDia, c.PFavEntardecer, c.PFavNoite } };
                    for (int vi = 0; vi < vias.Count; vi++)
                    {
                        var (fr, filas, _) = vias[vi];
                        var (tmda, extra) = trafego(vi);
                        var q = Qh(fr, tmda, extra);
                        if (q.Sum() <= 0) continue;
                        int nf = filas.Count;
                        double[] fr3 = { (100 - fr.PesadosMedios_pct - fr.Pesados_pct) / 100, fr.PesadosMedios_pct / 100, fr.Pesados_pct / 100 };
                        var lwm = new double[3, 8];
                        for (int p = 0; p < 3; p++)
                        {
                            for (int b = 0; b < 8; b++)
                                lwm[p, b] = Cnossos.Soma(Enumerable.Range(0, 3).Select(m => Cnossos.LWm(m, b, q[p] * fr3[m] / nf, fr.Velocidade, c.Temperatura, fr.CorrecaoPavimento)));
                            if (registar)
                            {
                                double tot = Cnossos.Soma(Enumerable.Range(0, 8).Select(b => lwm[p, b] + Cnossos.PonderacaoA[b])) + 10 * Math.Log10(nf);
                                emissao.Add(new[] { fr.Nome, nomesP[p], (q[p] * fr3[0]).ToString("F1", PT), (q[p] * fr3[1]).ToString("F1", PT), (q[p] * fr3[2]).ToString("F1", PT), fr.Velocidade.ToString("F0", PT), tot.ToString("F1", PT) });
                            }
                        }
                        foreach (var fila in filas)
                            for (int k = 1; k < fila.Count; k++)
                            {
                                var a = fila[k - 1]; var b2 = fila[k]; double l = a.GetDistanceTo(b2); if (l < 1e-3) continue;
                                double xm = (a.X + b2.X) / 2, ym = (a.Y + b2.Y) / 2;
                                var fp = new FontePonto { X = xm, Y = ym, Z = ter.Bil(xm, ym) + 0.05, Via = vi };
                                for (int p = 0; p < 3; p++) for (int b = 0; b < 8; b++) fp.W[p, b] = double.IsNegativeInfinity(lwm[p, b]) || double.IsNaN(lwm[p, b]) ? 0 : Math.Pow(10, (lwm[p, b] + 10 * Math.Log10(l) + Cnossos.PonderacaoA[b]) / 10);
                                cena.Fontes.Add(fp);
                            }
                    }
                    if (comIndustria)
                    {
                        double[] forma = { -15, -10, -6, -4, -4, -6, -10, -16 };          // espetro tipo (dB(A) relativos), normalizado
                        double norma = 10 * Math.Log10(forma.Sum(v => Math.Pow(10, v / 10)));
                        foreach (var (f, pol) in industrias)
                        {
                            double x0 = pol.Min(p => p.X), x1 = pol.Max(p => p.X), y0 = pol.Min(p => p.Y), y1 = pol.Max(p => p.Y);
                            for (double y = y0 + 2.5; y < y1; y += 5)
                                for (double x = x0 + 2.5; x < x1; x += 5)
                                {
                                    if (!Infra.Dentro(pol, x, y)) continue;
                                    var fp = new FontePonto { X = x, Y = y, Z = ter.Bil(x, y) + f.Altura, Via = -1 };
                                    bool[] on = { f.Dia, f.Entardecer, f.Noite };
                                    for (int p = 0; p < 3; p++) for (int b = 0; b < 8; b++) fp.W[p, b] = on[p] ? Math.Pow(10, (f.LwA_m2 + 10 * Math.Log10(25) + forma[b] - norma) / 10) : 0;
                                    cena.Fontes.Add(fp);
                                }
                        }
                    }
                    return cena;
                }

                // ---- recetores: malha a 4 m do solo e fachadas (0,5 m à frente, a 1,5 m de cada piso)
                int nx = (int)Math.Ceiling((mx1 - mx0) / c.Malha) + 1, ny = (int)Math.Ceiling((my1 - my0) / c.Malha) + 1;
                var rec = new List<(double x, double y, double z)>();
                var dentroF = new bool[nx * ny]; var dentroR = new bool[nx * ny];
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                    {
                        double x = mx0 + i * c.Malha, y = my0 + j * c.Malha;
                        dentroF[j * nx + i] = !float.IsNaN(topoF.Perto(x, y)); dentroR[j * nx + i] = !float.IsNaN(topoR.Perto(x, y));
                        rec.Add((x, y, ter.Bil(x, y) + c.AlturaRecetor));
                    }
                var fach = new List<Fachada>();
                foreach (var e in eds.Where(e => e.Novo))
                {
                    var pol = e.Pol; bool ccw = Area2(pol) > 0;
                    int pisos = e.Q?.Pisos > 0 ? e.Q.Pisos : 2;
                    for (int k = 0; k < pol.Count; k++)
                    {
                        var a = pol[k]; var b = pol[(k + 1) % pol.Count]; double l = a.GetDistanceTo(b); if (l < 1) continue;
                        double ux = (b.X - a.X) / l, uy = (b.Y - a.Y) / l, nxv = ccw ? uy : -uy, nyv = ccw ? -ux : ux;   // normal exterior
                        int np = Math.Max(1, (int)Math.Ceiling(l / 3.0));
                        string ori = Orientacao(Math.Atan2(nyv, nxv));
                        for (int q = 0; q < np; q++)
                        {
                            double t = (q + 0.5) / np, x = a.X + (b.X - a.X) * t + nxv * 0.5, y = a.Y + (b.Y - a.Y) * t + nyv * 0.5;
                            for (int pz = 0; pz < pisos; pz++) fach.Add(new Fachada { Lote = e.Lote ?? "?", X = x, Y = y, Z = e.Base + 1.5 + pz * c.PeDireito, Piso = pz, Orientacao = ori });
                        }
                    }
                }
                var todos = rec.Concat(fach.Select(f => (f.X, f.Y, f.Z))).ToList();
                double E(double v) => double.IsNaN(v) ? 0 : Math.Pow(10, v / 10);
                double Db(double e) => e > 0 ? 10 * Math.Log10(e) : double.NaN;

                // ---- cálculo das duas situações
                int nt = todos.Count;
                var ldenR = new double[nt]; var lnR = new double[nt]; var ldenF = new double[nt]; var lnF = new double[nt];
                var ldF = new double[nt]; var leF = new double[nt];
                Cnossos.Cena cenaF;
                Lacunas lacD = null, lacN = null; string viasFora = "";
                Lacunas Preencher(double[] mapa, double[] mod, string ind, List<ClasseCor> pal)
                {
                    // classes abertas ("inferior a 45", "superior a 75"): valor convencional, excluídas da calibração
                    var abertas = (pal ?? new()).Where(p => p.Min <= 0 || p.Max >= 99).Select(p => p.Min <= 0 ? p.Max - 2.5 : p.Min + 2.5).ToList();
                    var cal = Enumerable.Range(0, rec.Count).Where(i => !dentroR[i] && !double.IsNaN(mapa[i]) && !double.IsNaN(mod[i]) && mod[i] > 0 && !abertas.Any(a => Math.Abs(a - mapa[i]) < 1e-6)).ToList();
                    var res = cal.Select(i => mapa[i] - mod[i]).ToArray();
                    double med = res.Length > 0 ? res.Average() : 0, dp = res.Length > 1 ? Math.Sqrt(res.Sum(v => (v - med) * (v - med)) / (res.Length - 1)) : 0;
                    double R = Math.Max(10, c.RaioLacunas), R2 = R * R;
                    var vazios = Enumerable.Range(0, nt).Where(i => double.IsNaN(mapa[i]) && (i >= rec.Count || !dentroR[i])).ToList();
                    var novo = new double[nt]; int n = 0, nGlob = 0;
                    foreach (var i in vazios)
                    {
                        novo[i] = double.NaN;
                        bool temMod = !double.IsNaN(mod[i]) && mod[i] > 0;
                        double sw = 0, sv = 0;
                        for (int k = 0; k < cal.Count; k++)
                        {
                            int q = cal[k]; double dx = todos[q].Item1 - todos[i].Item1, dy = todos[q].Item2 - todos[i].Item2, d2 = dx * dx + dy * dy;
                            if (d2 > R2) continue;
                            double w = 1 / Math.Max(d2, 1); sw += w; sv += w * (temMod ? res[k] : mapa[q]);
                        }
                        if (sw > 0) novo[i] = temMod ? mod[i] + sv / sw : sv / sw;
                        else if (temMod && res.Length > 0) { novo[i] = mod[i] + med; nGlob++; }
                        if (!double.IsNaN(novo[i])) n++;
                    }
                    foreach (var i in vazios) mapa[i] = novo[i];
                    int nMalha = vazios.Count(i => i < rec.Count && !double.IsNaN(mapa[i])), nLeg = Enumerable.Range(0, rec.Count).Count(i => !dentroR[i]);
                    var l = new Lacunas { Pontos = n, PctMalha = nLeg > 0 ? 100.0 * nMalha / nLeg : 0, Desvio = med, DesvioPadrao = dp, Calibracao = res.Length };
                    Log($"Ruido: {ind} - {n} pontos preenchidos ({l.PctMalha:F0} % da malha{(nGlob > 0 ? $", {nGlob} com o desvio medio global" : "")}); desvio mapa-modelo em {res.Length} pontos legiveis: {med:+0.0;-0.0} dB, desvio padrao {dp:F1} dB.");
                    return l;
                }
                if (porMapa)
                {
                    for (int i = 0; i < nt; i++) { ldenR[i] = mLden.Nivel(todos[i].Item1, todos[i].Item2); lnR[i] = mLn.Nivel(todos[i].Item1, todos[i].Item2); }
                    int falta = Enumerable.Range(0, rec.Count).Count(i => double.IsNaN(ldenR[i]) && !dentroR[i]);
                    if (falta > rec.Count / 2) Log($"AVISO: {100 * falta / rec.Count} % da malha sem nivel lido dos mapas (fora da imagem ou cores fora da legenda) - rever o alinhamento da imagem e a paleta.");
                    // lacunas (marcadores, legendas, textos sobre o mapa): modelo das vias existentes corrigido pelo desvio mapa-modelo vizinho
                    var (topoE, grE) = Cobertura(false);
                    if (Enumerable.Range(0, nt).Any(i => (double.IsNaN(ldenR[i]) || double.IsNaN(lnR[i])) && (i >= rec.Count || !dentroR[i])))
                    {
                        bool NoMapa(int vi) => vias[vi].f.Existente && vias[vi].f.IncluidaNoMapa;
                        var cenaE = Cena(topoE, grE, vi => (NoMapa(vi) ? vias[vi].f.TMDA : 0, NoMapa(vi) ? extraRef[vi] : 0), false, false);
                        Log($"Ruido: lacunas nos mapas municipais - a calcular o modelo das vias do mapa ({cenaE.Fontes.Count} segmentos) para as preencher...");
                        var me = Cnossos.Calcular(cenaE, todos);
                        var modD = me.Select(r => Cnossos.Lden(r[0], r[1], r[2])).ToArray(); var modN = me.Select(r => r[2]).ToArray();
                        lacD = Preencher(ldenR, modD, "Lden", c.PaletaLden); lacN = Preencher(lnR, modN, "Ln", c.PaletaLn);
                    }
                    // vias existentes que o mapa municipal não modelou: tráfego atual calculado e somado à referência
                    var fora = Enumerable.Range(0, vias.Count).Where(vi => vias[vi].f.Existente && !vias[vi].f.IncluidaNoMapa && vias[vi].f.TMDA + extraRef[vi] > 0).ToList();
                    if (fora.Count > 0)
                    {
                        var cenaX = Cena(topoE, grE, vi => fora.Contains(vi) ? (vias[vi].f.TMDA, extraRef[vi]) : (0, 0), false, false);
                        Log($"Ruido: {fora.Count} via(s) existente(s) fora do mapa municipal ({string.Join(", ", fora.Select(vi => vias[vi].f.Nome))}) - a somar o seu trafego atual a referencia...");
                        var mx = Cnossos.Calcular(cenaX, todos);
                        for (int i = 0; i < nt; i++)
                        {
                            if (!double.IsNaN(ldenR[i])) ldenR[i] = Db(E(ldenR[i]) + E(Cnossos.Lden(mx[i][0], mx[i][1], mx[i][2])));
                            if (!double.IsNaN(lnR[i])) lnR[i] = Db(E(lnR[i]) + E(mx[i][2]));
                        }
                        viasFora = string.Join(", ", fora.Select(vi => vias[vi].f.Nome));
                    }
                    cenaF = Cena(topoF, grF, vi => (0, extraGer[vi]), false, true);
                    Log($"Ruido: {cenaF.Fontes.Count} segmentos de fonte do trafego gerado; a calcular o acrescimo...");
                    var ger = Cnossos.Calcular(cenaF, todos);
                    for (int i = 0; i < nt; i++)
                    {
                        double gden = Cnossos.Lden(ger[i][0], ger[i][1], ger[i][2]);
                        ldenF[i] = double.IsNaN(ldenR[i]) ? double.NaN : Db(E(ldenR[i]) + E(gden));
                        lnF[i] = double.IsNaN(lnR[i]) ? double.NaN : Db(E(lnR[i]) + E(ger[i][2]));
                        ldF[i] = leF[i] = double.NaN;
                    }
                }
                else
                {
                    var cenaR = Cena(topoR, grR, vi => (vias[vi].f.Existente ? vias[vi].f.TMDA : 0, vias[vi].f.Existente ? extraRef[vi] : 0), true, false);
                    cenaF = Cena(topoF, grF, vi => (vias[vi].f.TMDA, extraRef[vi] + extraGer[vi]), true, true);
                    Log($"Ruido: {cenaR.Fontes.Count} segmentos de fonte na referencia e {cenaF.Fontes.Count} na situacao futura, {rec.Count} recetores na malha de {c.Malha:F0} m e {fach.Count} de fachada; a calcular...");
                    var rr = Cnossos.Calcular(cenaR, todos); var rf = Cnossos.Calcular(cenaF, todos);
                    for (int i = 0; i < nt; i++)
                    {
                        lnR[i] = rr[i][2]; ldenR[i] = Cnossos.Lden(rr[i][0], rr[i][1], rr[i][2]);
                        ldF[i] = rf[i][0]; leF[i] = rf[i][1]; lnF[i] = rf[i][2]; ldenF[i] = Cnossos.Lden(rf[i][0], rf[i][1], rf[i][2]);
                    }
                }
                double[] NaMalha(double[] v, bool[] dentro) => Enumerable.Range(0, rec.Count).Select(i => dentro[i] ? double.NaN : v[i]).ToArray();
                var lden = NaMalha(ldenF, dentroF); var ln = NaMalha(lnF, dentroF); var ldenRef = NaMalha(ldenR, dentroR); var lnRef = NaMalha(lnR, dentroR);
                for (int i = 0; i < fach.Count; i++)
                {
                    int k = rec.Count + i; var f = fach[i];
                    f.Ld = ldF[k]; f.Le = leF[k]; f.Ln = lnF[k]; f.Lden = ldenF[k]; f.LdenRef = ldenR[k]; f.LnRef = lnR[k];
                }
                Log($"Ruido: calculo concluido em {rel.Elapsed.TotalSeconds:F0} s. Lden futuro na malha {lden.Where(v => !double.IsNaN(v)).DefaultIfEmpty().Min():F1} a {lden.Where(v => !double.IsNaN(v)).DefaultIfEmpty().Max():F1} dB(A).");

                // ---- desenho e folhas
                var estilo = Apresentacao.GarantirEstiloTexto(db, tr);
                var lim = c.Limites();
                Desenhar(db, tr, LayerLden, lden, nx, ny, mx0, my0, c.Malha, eds, lotes, estilo);
                Desenhar(db, tr, LayerLn, ln, nx, ny, mx0, my0, c.Malha, eds, lotes, estilo);
                Desenhar(db, tr, LayerLdenRef, ldenRef, nx, ny, mx0, my0, c.Malha, eds.Where(e => !e.Novo).ToList(), lotes, estilo);
                Desenhar(db, tr, LayerLnRef, lnRef, nx, ny, mx0, my0, c.Malha, eds.Where(e => !e.Novo).ToList(), lotes, estilo);
                var porLote = fach.GroupBy(f => f.Lote).OrderBy(g => int.TryParse(g.Key.Replace("Lote ", ""), out var n) ? n : 999).ToList();
                Fachadas(db, tr, porLote, eds, estilo);
                var ext2 = new Extents3d(new Point3d(mx0, my0, 0), new Point3d(mx0 + (nx - 1) * c.Malha, my0 + (ny - 1) * c.Malha, 0));
                string origem = porMapa ? $"Situação de referência: mapa de ruído municipal{(string.IsNullOrWhiteSpace(c.MapaFonte) ? "" : $" ({c.MapaFonte})")}, níveis lidos por classe de 5 dB."
                                        : "Situação de referência: modelo CNOSSOS-EU das vias, indústrias e habitação existentes.";
                Folhas_(db, tr, c, ext2, porLote, lim, estilo, origem, tmdaGer, Log);
                Relatorio(pasta, c, porLote, quadro, emissao, lden, ln, ldenRef, lnRef, lim, rec.Count, fach.Count, cenaF.Fontes.Count, porMapa, tmdaGer, fogos, mLden?.Ficheiro, mLn?.Ficheiro, lacD, lacN, viasFora, Log);
                tr.Commit();
                foreach (var g in porLote)
                {
                    var mxd = g.Max(f => f.Lden); var mxn = g.Max(f => f.Ln);
                    var pd = g.OrderByDescending(f => f.Lden).First(); var pn = g.OrderByDescending(f => f.Ln).First();
                    static string Ref(double v) => double.IsNaN(v) ? "– (sem fontes na referência)" : v.ToString("F1");
                    Log($"  {g.Key}: fachada mais exposta Lden {Ref(pd.LdenRef)} -> {mxd:F1} dB(A), Ln {Ref(pn.LnRef)} -> {mxn:F1} dB(A) - {(Cumpre(mxd, lim.lden) && Cumpre(mxn, lim.ln) ? "cumpre" : "EXCEDE")} (limites {lim.lden:F0}/{lim.ln:F0}).");
                }
                Log($"C3DRUIDO concluido em {rel.Elapsed.TotalSeconds:F0} s.\n");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DRUIDO: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
        }

        /// Comparação com o valor limite com o indicador arredondado às unidades (NP ISO 1996 / guia da APA).
        public static bool Cumpre(double v, double limite) => Math.Round(v, 0, MidpointRounding.AwayFromZero) <= limite;

        static double Area2(List<Point2d> p) { double a = 0; for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) a += p[j].X * p[i].Y - p[i].X * p[j].Y; return a / 2; }
        static double Comp(List<Point2d> p) { double l = 0; for (int i = 1; i < p.Count; i++) l += p[i - 1].GetDistanceTo(p[i]); return l; }

        static string Orientacao(double ang)
        {
            // ângulo da normal (a partir do eixo X, anti-horário) -> rumo
            double az = (90 - ang * 180 / Math.PI + 360) % 360;
            string[] r = { "N", "NE", "E", "SE", "S", "SO", "O", "NO" };
            return r[(int)Math.Round(az / 45) % 8];
        }

        static List<List<Point2d>> Polilinhas(Database db, Transaction tr, string layer)
        {
            var res = new List<List<Point2d>>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Ent)))) continue;
                var e = (Ent)tr.GetObject(id, OpenMode.ForRead);
                if (!e.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase) || e is not Polyline pl || pl.NumberOfVertices < 2) continue;
                var p = new List<Point2d>();
                for (int i = 1; i < pl.NumberOfVertices; i++)
                {
                    var a = pl.GetPoint2dAt(i - 1); var b = pl.GetPoint2dAt(i); int n = Math.Max(1, (int)Math.Ceiling(a.GetDistanceTo(b) / 2));
                    for (int k = 0; k < n; k++) p.Add(new Point2d(a.X + (b.X - a.X) * k / n, a.Y + (b.Y - a.Y) * k / n));
                }
                p.Add(pl.GetPoint2dAt(pl.NumberOfVertices - 1));
                res.Add(p);
            }
            return res;
        }

        // ---------------- desenho do mapa ----------------

        static void Desenhar(Database db, Transaction tr, string layer, double[] v, int nx, int ny, double x0, double y0, double h,
                             List<Edificio> eds, List<(string nome, List<Point2d> pol)> lotes, ObjectId estilo)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            Folhas.LimparLayer(db, tr, layer, 7);
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = layer };
            double V(int i, int j) => v[j * nx + i];
            // células refinadas (interpolação bilinear), agrupadas em retângulos da mesma classe (faixas horizontais juntadas na vertical)
            int sub = Math.Max(1, (int)Math.Round(h / 1.0));
            double hs = h / sub;
            int ncx = (nx - 1) * sub, ncy = (ny - 1) * sub;
            var abertos = new Dictionary<(int a, int b, int c), int>();      // (início, fim, classe) -> linha inicial
            void Fechar((int a, int b, int c) k, int j0, int j1)
            {
                double xa = x0 + k.a * hs, xb = x0 + k.b * hs, ya = y0 + j0 * hs, yb = y0 + j1 * hs;
                d.HachuraEscala(new List<(double, double)> { (xa, ya), (xb, ya), (xb, yb), (xa, yb) }, CoresClasses[k.c], "SOLID", 1);
            }
            for (int j = 0; j <= ncy; j++)
            {
                var linha = new List<(int a, int b, int c)>();
                if (j < ncy)
                {
                    double yc = y0 + (j + 0.5) * hs;
                    int ja = Math.Min(ny - 2, (int)((yc - y0) / h)); double ty = (yc - y0) / h - ja;
                    int ini = 0, cl = -2;
                    for (int i = 0; i <= ncx; i++)
                    {
                        int c2 = -1;
                        if (i < ncx)
                        {
                            double xc = x0 + (i + 0.5) * hs;
                            int ia = Math.Min(nx - 2, (int)((xc - x0) / h)); double tx = (xc - x0) / h - ia;
                            double[] q = { V(ia, ja), V(ia + 1, ja), V(ia, ja + 1), V(ia + 1, ja + 1) };
                            double[] w = { (1 - tx) * (1 - ty), tx * (1 - ty), (1 - tx) * ty, tx * ty };
                            double sw = 0, sv = 0;
                            for (int k = 0; k < 4; k++) if (!double.IsNaN(q[k])) { sw += w[k]; sv += w[k] * q[k]; }
                            c2 = sw > 1e-9 ? Classe(sv / sw) : -1;
                        }
                        if (c2 != cl) { if (cl >= 0) linha.Add((ini, i, cl)); ini = i; cl = c2; }
                    }
                }
                var atuais = new HashSet<(int, int, int)>(linha);
                foreach (var k in abertos.Keys.ToList()) if (!atuais.Contains(k)) { Fechar(k, abertos[k], j); abertos.Remove(k); }
                foreach (var k in linha) if (!abertos.ContainsKey(k)) abertos[k] = j;
            }
            // isófonas (marching squares nos limites das classes)
            foreach (var nivel in LimitesClasses)
            {
                var segs = new List<(Point2d a, Point2d b)>();
                for (int j = 0; j < ny - 1; j++)
                    for (int i = 0; i < nx - 1; i++)
                    {
                        double[] q = { V(i, j), V(i + 1, j), V(i + 1, j + 1), V(i, j + 1) };
                        if (q.Any(double.IsNaN)) continue;
                        var px = new[] { (x0 + i * h, y0 + j * h), (x0 + (i + 1) * h, y0 + j * h), (x0 + (i + 1) * h, y0 + (j + 1) * h), (x0 + i * h, y0 + (j + 1) * h) };
                        var cortes = new List<Point2d>();
                        for (int k = 0; k < 4; k++)
                        {
                            double va = q[k], vb = q[(k + 1) % 4];
                            if ((va > nivel) != (vb > nivel))
                            {
                                double t = (nivel - va) / (vb - va);
                                cortes.Add(new Point2d(px[k].Item1 + (px[(k + 1) % 4].Item1 - px[k].Item1) * t, px[k].Item2 + (px[(k + 1) % 4].Item2 - px[k].Item2) * t));
                            }
                        }
                        if (cortes.Count == 2) segs.Add((cortes[0], cortes[1]));
                        else if (cortes.Count == 4) { segs.Add((cortes[0], cortes[1])); segs.Add((cortes[2], cortes[3])); }
                    }
                foreach (var linha in Encadear(segs)) d.Polilinha(linha.Select(p => (p.X, p.Y)), 7, LineWeight.LineWeight018);
            }
            // edifícios e lotes por cima do mapa
            foreach (var e in eds)
            {
                var pol = e.Pol.Select(p => (p.X, p.Y)).ToList();
                d.HachuraEscala(pol, 255, "SOLID", 1); d.HachuraEscala(pol, 8, "ANSI31", 0.25);
                d.Polilinha(pol.Append(pol[0]), 7, e.Novo ? LineWeight.LineWeight035 : LineWeight.LineWeight018);
            }
            foreach (var l in lotes) { var pol = l.pol.Select(p => (p.X, p.Y)).ToList(); d.Polilinha(pol.Append(pol[0]), 7, LineWeight.LineWeight025); }
        }

        static List<List<Point2d>> Encadear(List<(Point2d a, Point2d b)> segs)
        {
            string K(Point2d p) => $"{Math.Round(p.X * 100)}|{Math.Round(p.Y * 100)}";
            var por = new Dictionary<string, List<int>>();
            for (int i = 0; i < segs.Count; i++) foreach (var p in new[] { segs[i].a, segs[i].b }) { var k = K(p); if (!por.TryGetValue(k, out var l)) por[k] = l = new(); l.Add(i); }
            var usado = new bool[segs.Count]; var res = new List<List<Point2d>>();
            for (int s = 0; s < segs.Count; s++)
            {
                if (usado[s]) continue;
                usado[s] = true;
                var linha = new LinkedList<Point2d>(); linha.AddLast(segs[s].a); linha.AddLast(segs[s].b);
                foreach (var fim in new[] { true, false })
                    for (int guard = 0; guard < 100000; guard++)
                    {
                        var p = fim ? linha.Last.Value : linha.First.Value;
                        int prox = por[K(p)].FirstOrDefault(i => !usado[i], -1);
                        if (prox < 0) break;
                        usado[prox] = true;
                        var q = K(segs[prox].a) == K(p) ? segs[prox].b : segs[prox].a;
                        if (fim) linha.AddLast(q); else linha.AddFirst(q);
                    }
                if (linha.Count >= 3) res.Add(linha.ToList());
            }
            return res;
        }

        static void Fachadas(Database db, Transaction tr, List<IGrouping<string, Fachada>> porLote, List<Edificio> eds, ObjectId estilo)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            Folhas.LimparLayer(db, tr, LayerFachadas, 7);
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = LayerFachadas };
            var ocup = new List<Extents2d>();
            foreach (var g in porLote)
            {
                var pior = g.OrderByDescending(f => f.Lden).First();
                d.HachuraEscala(Infra.Circulo(pior.X, pior.Y, 0.4).ToList(), 7, "SOLID", 1);
                Infra.Etiqueta(d, pior.X, pior.Y, 1, new[] { $"{g.Key} – fachada {pior.Orientacao}", $"Lden {g.Max(f => f.Lden):0} / Ln {g.Max(f => f.Ln):0} dB(A)" }, new short[] { 7, 7 }, 0.25, ocup);
            }
        }

        static void Folhas_(Database db, Transaction tr, CriteriosRuido c, Extents3d ext, List<IGrouping<string, Fachada>> porLote, (double lden, double ln) lim, ObjectId estilo, string origem, double tmdaGer, Action<string> log)
        {
            ModeloFolhas.EspecialidadeAtual = "Ruido";
            try
            {
                var (ax, ay, aw, ah) = Folhas.AreaUtil(c.Formato);
                double colLeg = 82;                                  // coluna da legenda do mapa (mm)
                double vw = aw - colLeg - 6, vh = ah - 4;
                double lx = ext.MaxPoint.X - ext.MinPoint.X, ly = ext.MaxPoint.Y - ext.MinPoint.Y;
                int esc = new[] { 200, 250, 500, 1000, 2000, 5000 }.FirstOrDefault(e => lx * 1000 / e <= vw && ly * 1000 / e <= vh); if (esc == 0) esc = 5000;
                Folhas.ApagarLayouts(tr, db, "PL_Ruido");
                Fundo.Normalizar(db, tr, log);
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                var centro = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) / 2, (ext.MinPoint.Y + ext.MaxPoint.Y) / 2, 0);
                var mapas = new[] { LayerLdenRef, LayerLnRef, LayerLden, LayerLn };
                // manchas de ruído por baixo de tudo: o levantamento e a planta base (XREF) leem-se por cima das cores
                try
                {
                    var msO = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                    var manchas = new ObjectIdCollection();
                    foreach (ObjectId id in msO)
                        if (tr.GetObject(id, OpenMode.ForRead) is Hatch h && mapas.Contains(h.Layer, StringComparer.OrdinalIgnoreCase)) manchas.Add(id);
                    if (manchas.Count > 0) ((DrawOrderTable)tr.GetObject(msO.DrawOrderTableId, OpenMode.ForWrite)).MoveToBottom(manchas);
                }
                catch (System.Exception ex) { log($"AVISO: ordem de desenho das manchas de ruido nao alterada ({ex.Message})."); }
                var folhas = new[]
                {
                    (LayerLdenRef, "Mapa de ruído – situação de referência – Lden", "Lden", lim.lden, false),
                    (LayerLnRef, "Mapa de ruído – situação de referência – Ln", "Ln", lim.ln, false),
                    (LayerLden, "Mapa de ruído – situação futura (com o loteamento) – Lden", "Lden", lim.lden, true),
                    (LayerLn, "Mapa de ruído – situação futura (com o loteamento) – Ln", "Ln", lim.ln, true),
                };
                for (int k = 0; k < folhas.Length; k++)
                {
                    var (layer, titulo, ind, limite, futura) = folhas[k];
                    var leg = PlantaFaixas.Com(c.Legenda, titulo);
                    var ps = Folhas.CriarFolha(db, tr, "PL_Ruido", c.Formato, leg, null, $"esc.: 1/{esc}", estilo, k + 1, folhas.Length, log);
                    var vp = new Viewport { CenterPoint = new Point3d(ax + colLeg + 6 + vw / 2, ay + ah / 2, 0), Width = vw, Height = vh, Layer = Folhas.LayerViewport };
                    ps.AppendEntity(vp); tr.AddNewlyCreatedDBObject(vp, true);
                    vp.ViewDirection = Vector3d.ZAxis; vp.ViewTarget = centro; vp.ViewCenter = Point2d.Origin; vp.CustomScale = 1000.0 / esc;
                    try { vp.On = true; } catch { }
                    var ocultas = PlantaFaixas.OcultasExceto(layer, futura ? LayerFachadas : layer).Concat(mapas.Where(m => m != layer)).Append(c.LayerMapaLden).Append(c.LayerMapaLn).Append("TOPO_COTAS")
                                  .Concat(futura ? Array.Empty<string>() : new[] { Infra.LayerImplantacao, LayerFachadas }).Distinct().Where(n => lt.Has(n)).Select(n => lt[n]).ToList();
                    ocultas.AddRange(Fundo.Aplicar(db, tr, vp, ocultas));
                    try { vp.FreezeLayersInViewport(ocultas.GetEnumerator()); } catch { }
                    vp.Locked = true;
                    Legenda(db, tr, ps, estilo, ax + 2, ay + ah - 2, colLeg - 4, ind, limite, c, porLote, futura, origem, tmdaGer);
                }
                try { LayoutManager.Current.CurrentLayout = "Model"; } catch { }
                log($"Folhas do mapa de ruido: referencia e situacao futura, Lden e Ln, a 1/{esc}.");
            }
            finally { ModeloFolhas.EspecialidadeAtual = null; ModeloFolhas.Fechar(); }
        }

        static void Legenda(Database db, Transaction tr, BlockTableRecord ps, ObjectId estilo, double x, double yTopo, double w, string ind, double limite, CriteriosRuido c,
                            List<IGrouping<string, Fachada>> porLote, bool futura, string origem, double tmdaGer)
        {
            var d = new Desenho { Tr = tr, Bloco = ps, Db = db, Estilo = estilo, Layer = Folhas.LayerFolha };
            double y = yTopo - 4;
            d.Texto($"{ind.ToUpperInvariant()} – dB(A)", x + 2, y, 2.5, 0, AttachmentPoint.MiddleLeft); y -= 5;
            d.Texto(futura ? "SITUAÇÃO FUTURA (COM O LOTEAMENTO)" : "SITUAÇÃO DE REFERÊNCIA (EXISTENTE)", x + 2, y, 1.8, 0, AttachmentPoint.MiddleLeft); y -= 4;
            d.Texto(ind == "Lden" ? "indicador diurno-entardecer-noturno" : "indicador noturno (23h – 7h)", x + 2, y, 1.6, 0, AttachmentPoint.MiddleLeft); y -= 5;
            for (int i = 0; i <= LimitesClasses.Length; i++)
            {
                d.HachuraEscala(new List<(double, double)> { (x + 2, y - 1.6), (x + 12, y - 1.6), (x + 12, y + 1.6), (x + 2, y + 1.6) }, CoresClasses[i], "SOLID", 1);
                d.Retangulo(x + 2, y - 1.6, x + 12, y + 1.6, 7, LineWeight.LineWeight013);
                d.Texto(NomeClasse(i), x + 15, y, 1.8, 0, AttachmentPoint.MiddleLeft);
                y -= 4;
            }
            y -= 2;
            d.MTexto($"Valor limite ({c.Zona.ToLowerInvariant()}, art.º 11.º do RGR): {ind} ≤ {limite:0} dB(A).", x + 2, y, 1.6, w - 4); y -= 9;
            d.MTexto(origem + (futura ? $" Situação futura: referência + tráfego gerado pelo loteamento ({tmdaGer:0} veíc./dia) e edifícios propostos, método CNOSSOS-EU." : ""), x + 2, y, 1.5, w - 4);
            y -= 20;
            d.Texto("NÍVEIS NA FACHADA MAIS EXPOSTA", x + 2, y, 1.8, 0, AttachmentPoint.MiddleLeft); y -= 4.5;
            double[] cx = { x + 2, x + 18, x + 30, x + 43, x + 54, x + 66 };
            string[] cab = { "Lote", "Fachada", "Ref.", "Futuro", "ΔL", "RGR" };
            for (int i = 0; i < cab.Length; i++) d.Texto(cab[i], cx[i], y, 1.6, 0, AttachmentPoint.MiddleLeft);
            d.Linha(x + 2, y - 2, x + w - 2, y - 2, 7, LineWeight.LineWeight013); y -= 4.5;
            var (limD, limN) = c.Limites();
            foreach (var g in porLote)
            {
                var p = g.OrderByDescending(f => ind == "Lden" ? f.Lden : f.Ln).First();
                // comparação no mesmo ponto: o da fachada mais exposta na situação futura
                double rf = ind == "Lden" ? p.LdenRef : p.LnRef, fu = ind == "Lden" ? p.Lden : p.Ln;
                bool ok = Cumpre(fu, limite);
                var v = new[] { g.Key, p.Orientacao, double.IsNaN(rf) ? "–" : $"{rf:0}", $"{fu:0}", double.IsNaN(rf) ? "–" : $"{fu - rf:+0.0;-0.0;0.0}", ok ? "cumpre" : "excede" };
                for (int i = 0; i < v.Length; i++) d.Texto(v[i], cx[i], y, 1.5, 0, AttachmentPoint.MiddleLeft, i == 5 && !ok ? (short)1 : Folhas.CorTexto);
                y -= 3.6;
            }
        }

        static double tmdaAtividades;

        static void Relatorio(string pasta, CriteriosRuido c, List<IGrouping<string, Fachada>> porLote, List<LoteQuadro> quadro, List<string[]> emissao,
                              double[] lden, double[] ln, double[] ldenRef, double[] lnRef, (double lden, double ln) lim, int nRec, int nFach, int nFontes,
                              bool porMapa, double tmdaGer, int fogos, string mapaLden, string mapaLn, Lacunas lacD, Lacunas lacN, string viasFora, Action<string> log)
        {
            try
            {
                bool sens = (c.Zona ?? "").StartsWith("sens", StringComparison.OrdinalIgnoreCase);
                var sb = new StringBuilder("Lote;Uso;Cota de soleira (m);Pisos;Fachada mais exposta;Ld (dB(A));Le (dB(A));Ln (dB(A));Lden (dB(A));Limite Lden;Limite Ln;Verifica;D2m,nT,w minimo (dB);Lden referencia;Ln referencia;Delta Lden;Delta Ln\n");
                foreach (var g in porLote)
                {
                    var q = quadro.FirstOrDefault(x => x.Lote.Equals(g.Key, StringComparison.OrdinalIgnoreCase));
                    var p = g.OrderByDescending(f => f.Lden).First();
                    bool ok = Cumpre(g.Max(f => f.Lden), lim.lden) && Cumpre(g.Max(f => f.Ln), lim.ln);
                    var pN = g.OrderByDescending(f => f.Ln).First();
                    double rD = p.LdenRef, rN = pN.LnRef, fD = p.Lden, fN = pN.Ln;
                    string F(double v) => double.IsNaN(v) ? "" : v.ToString("F1", PT);
                    sb.AppendLine(string.Join(";", g.Key, q?.Uso ?? "Habitação", (q?.CotaSoleira ?? 0).ToString("F2", PT), q?.Pisos ?? 2, p.Orientacao, F(g.Max(f => f.Ld)), F(g.Max(f => f.Le)),
                        F(fN), F(fD), lim.lden.ToString("F0", PT), lim.ln.ToString("F0", PT), ok ? "Sim" : "Nao", sens ? "28" : "33", F(rD), F(rN), F(fD - rD), F(fN - rN)));
                }
                sb.AppendLine().AppendLine("Via;Periodo;Ligeiros (veic/h);Pesados medios (veic/h);Pesados (veic/h);Velocidade (km/h);LW' total (dB(A)/m)");
                foreach (var e in emissao) sb.AppendLine(string.Join(";", e));
                sb.AppendLine().AppendLine("Classe (dB(A));Area Lden (m2);Area Ln (m2);Area Lden referencia (m2);Area Ln referencia (m2)");
                double a = c.Malha * c.Malha;
                string Ar(double[] v, int i) => (v.Count(x => !double.IsNaN(x) && Classe(x) == i) * a).ToString("F0", PT);
                for (int i = 0; i <= LimitesClasses.Length; i++) sb.AppendLine($"{NomeClasse(i)};{Ar(lden, i)};{Ar(ln, i)};{Ar(ldenRef, i)};{Ar(lnRef, i)}");
                sb.AppendLine().AppendLine("Parametro;Valor");
                sb.AppendLine($"Recetores na malha;{nRec}").AppendLine($"Recetores de fachada;{nFach}").AppendLine($"Segmentos de fonte;{nFontes}")
                  .AppendLine($"Lden maximo na malha;{lden.Where(v => !double.IsNaN(v)).DefaultIfEmpty().Max().ToString("F1", PT)}")
                  .AppendLine($"Lden minimo na malha;{lden.Where(v => !double.IsNaN(v)).DefaultIfEmpty().Min().ToString("F1", PT)}")
                  .AppendLine($"Area acima do limite Lden (m2);{(lden.Count(v => v > lim.lden) * a).ToString("F0", PT)}")
                  .AppendLine($"Area acima do limite Ln (m2);{(ln.Count(v => v > lim.ln) * a).ToString("F0", PT)}")
                  .AppendLine($"Area acima do limite Lden referencia (m2);{(ldenRef.Count(v => v > lim.lden) * a).ToString("F0", PT)}")
                  .AppendLine($"Area acima do limite Ln referencia (m2);{(lnRef.Count(v => v > lim.ln) * a).ToString("F0", PT)}")
                  .AppendLine($"Origem da referencia;{(porMapa ? "Mapa municipal" : "Modelo")}")
                  .AppendLine($"Mapa Lden;{(mapaLden == null ? "" : Path.GetFileName(mapaLden))}").AppendLine($"Mapa Ln;{(mapaLn == null ? "" : Path.GetFileName(mapaLn))}")
                  .AppendLine($"Trafego gerado (veic/dia);{tmdaGer.ToString("F0", PT)}").AppendLine($"Trafego das atividades (veic/dia);{tmdaAtividades.ToString("F0", PT)}").AppendLine($"Fogos;{fogos}").AppendLine($"Vias fora do mapa municipal;{viasFora}");
                foreach (var (l, ind) in new[] { (lacD, "Lden"), (lacN, "Ln") })
                    if (l != null && l.Pontos > 0)
                        sb.AppendLine($"Lacunas {ind} preenchidas (% da malha);{l.PctMalha.ToString("F0", PT)}").AppendLine($"Desvio mapa-modelo {ind} (dB);{l.Desvio.ToString("F1", PT)}")
                          .AppendLine($"Desvio padrao mapa-modelo {ind} (dB);{l.DesvioPadrao.ToString("F1", PT)}").AppendLine($"Pontos de calibracao {ind};{l.Calibracao}");
                sb
                  .AppendLine($"Delta Lden maximo na malha;{Enumerable.Range(0, lden.Length).Where(i => !double.IsNaN(lden[i]) && !double.IsNaN(ldenRef[i])).Select(i => lden[i] - ldenRef[i]).DefaultIfEmpty().Max().ToString("F1", PT)}");
                var f = Path.Combine(pasta, Csv);
                File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
                log($"Resultados gravados em: {f}");
            }
            catch (System.Exception ex) { log($"AVISO: CSV nao gravado ({ex.Message})"); }
        }
    }
}
