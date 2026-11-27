using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using static C3DTools.Folhas;

namespace C3DTools
{
    /// <summary>Elemento do traçado em planta para a faixa "geometria em planta".</summary>
    public class ElementoPlanta
    {
        public double S0, S1;                 // distâncias à origem
        public bool Curva; public double Raio, Delta;   // Delta em radianos
    }

    /// <summary>
    /// Perfil longitudinal de um arruamento à escala H 1/200 (V 1/20, ou 1/50-1/100 se não couber), com grelha,
    /// terreno, rasante e as faixas: cotas de projeto, cotas de terreno, geometria do perfil e geometria em planta.
    /// Desenhado em model space (layer C-PL-VIARIA) e em folhas (layouts PL_Viaria_NN).
    /// </summary>
    public class PerfilViaria
    {
        public const string Layer = "C-PL-VIARIA";
        public string Prefixo { get; set; } = "PL_Viaria";   // layouts Prefixo_NN
        public bool Limpar { get; set; } = true;             // apaga o desenho anterior da layer (só na 1.ª via)
        const double PModel = 0.2;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        const short CorRasante = 1, CorTerreno = 8, CorGrelha = 9, CorTitulo = 30, CorCotaTerreno = 33;

        double P = PModel, H = 1;       // unidades de desenho por mm de papel / por metro de distância
        double LargCab => 44 * P;
        double[] Faixas => new[] { 12 * P, 12 * P, 15 * P, 17 * P };
        static readonly string[] Titulos = { "Cotas de projeto (m)", "Cotas de terreno (m)", "Geometria do perfil", "Geometria em planta" };

        class Painel { public double S0, S1, ZMin, ZMax, Larg, Alt, X, Y; public int Folha, Parte, Partes; }

        readonly CriteriosViaria c; readonly Rasante ras; readonly List<ElementoPlanta> planta;
        readonly List<(double s, double z)> terreno; readonly double comprimento;

        public PerfilViaria(CriteriosViaria c, Rasante ras, List<(double s, double z)> terreno, List<ElementoPlanta> planta, double comprimento)
        { this.c = c; this.ras = ras; this.terreno = terreno; this.planta = planta; this.comprimento = comprimento; }

        public void Desenhar(Database db, Transaction tr, Point3d origem, ObjectId estilo, Action<string> log)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            if (Limpar) LimparLayer(db, tr, Layer, 1);
            db.LineWeightDisplay = true;
            P = PModel; H = 1;
            var (ax, ay, aw, ah) = AreaUtil(c.Formato);
            double areaW = aw * P, areaH = ah * P, folga = 8 * P;

            // painéis: troços de comprimento múltiplo do intervalo das cotas. Procura-se a escala vertical mais
            // detalhada (1/20 de preferência) e, para ela, o maior comprimento de painel em que todos cabem na folha
            double passo = c.IntervaloCotas > 0 ? c.IntervaloCotas : 25;
            double dsMax = Math.Max(passo, Math.Floor((areaW - 2 * folga - LargCab - 10 * P) / H / passo) * passo);
            List<Painel> Dividir(double ds)
            {
                int nP = Math.Max(1, (int)Math.Ceiling(comprimento / ds - 1e-9));
                double d2 = Math.Ceiling(comprimento / nP / passo) * passo;
                var lista = new List<Painel>();
                for (int k = 0; k < nP; k++)
                {
                    double s0 = k * d2, s1 = Math.Min(comprimento, (k + 1) * d2);
                    if (s1 - s0 < 1e-3) continue;
                    var zs = terreno.Where(t => t.s >= s0 - 1e-6 && t.s <= s1 + 1e-6).Select(t => t.z)
                                    .Concat(Enumerable.Range(0, 21).Select(j => ras.Cota(s0 + (s1 - s0) * j / 20.0))).ToList();
                    lista.Add(new Painel { S0 = s0, S1 = s1, ZMin = Math.Floor(zs.Min() - 0.5), ZMax = Math.Ceiling(zs.Max() + 0.5) });
                }
                for (int k = 0; k < lista.Count; k++) { lista[k].Parte = k + 1; lista[k].Partes = lista.Count; }
                return lista;
            }
            int V = 20; List<Painel> paineis = null;
            foreach (int v in new[] { 20, 50, 100, 200 })
            {
                V = v;
                for (double ds = dsMax; ds >= Math.Min(2 * passo, dsMax) - 1e-6; ds -= passo)
                {
                    var tent = Dividir(ds);
                    if (tent.All(p => Altura(p, v) <= areaH - 2 * folga)) { paineis = tent; break; }
                }
                if (paineis != null) break;
            }
            paineis ??= Dividir(dsMax);
            if (V != 20) log($"Perfil longitudinal: escala vertical 1/{V} (a 1/20 nao cabe na folha {c.Formato})");
            foreach (var p in paineis) { p.Larg = LargCab + (p.S1 - p.S0) * H + 10 * P; p.Alt = Altura(p, V); }

            // arrumação em filas, de cima para baixo
            int folha = 0, fila = 0; double cx = folga, cy = folga, altFila = 0;
            var filas = new Dictionary<(int, int), (double y, double h)>(); var filaDe = new Dictionary<Painel, int>();
            foreach (var p in paineis)
            {
                if (cx + p.Larg > areaW - folga && cx > folga) { cx = folga; cy += altFila + 10 * P; altFila = 0; fila++; }
                if (cy + p.Alt > areaH - folga && cy > folga) { folha++; fila = 0; cx = folga; cy = folga; altFila = 0; }
                p.Folha = folha; p.X = cx; p.Y = cy; filaDe[p] = fila;
                cx += p.Larg + 12 * P; altFila = Math.Max(altFila, p.Alt);
                filas[(folha, fila)] = (cy, altFila);
            }
            foreach (var p in paineis) { var (y, h) = filas[(p.Folha, filaDe[p])]; p.Y = areaH - y - h; }
            int nFolhas = folha + 1;

            // model space
            var tracejado = Tracejado(db, tr);
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Tracejado = tracejado, Layer = Layer, LtEscala = EscalaTracejado(tr, tracejado, P) };
            double Rx(int f) => origem.X + f * (areaW + 40);
            foreach (var p in paineis) UmPainel(d, p, V, Rx(p.Folha) + p.X, origem.Y + p.Y);

            // folhas
            ApagarLayouts(tr, db, Prefixo);
            var folhas = new List<BlockTableRecord>();
            var notas = Notas();
            for (int f = 0; f < nFolhas; f++)
                folhas.Add(CriarFolha(db, tr, Prefixo, c.Formato, c.Legenda, notas, $"esc.: v 1/{V} | h 1/200", estilo, f + 1, nFolhas, log));
            P = 1; H = 5;
            try
            {
                foreach (var p in paineis)
                {
                    var dp = new Desenho { Tr = tr, Bloco = folhas[p.Folha], Db = db, Estilo = estilo, Tracejado = tracejado, Layer = Layer, LtEscala = EscalaTracejado(tr, tracejado, P) };
                    UmPainel(dp, p, V, ax + p.X / PModel, ay + p.Y / PModel);
                }
            }
            finally { P = PModel; H = 1; }
            try { LayoutManager.Current.CurrentLayout = "Model"; } catch { }
            log($"Perfil longitudinal: {paineis.Count} painel(eis) em {nFolhas} folha(s) {c.Formato} - layouts '{Prefixo}_01'...");
        }

        double Altura(Painel p, int v) => Faixas.Sum() + 8 * P + (p.ZMax - p.ZMin) * P * 1000.0 / v + 16 * P;

        List<string> Notas() => new()
        {
            "Cotas e distâncias em metros.",
            $"Inclinação longitudinal máxima {(c.InclinacaoMax * 100).ToString("F1", C)} %; mínima {(c.InclinacaoMin * 100).ToString("F1", C)} % (escoamento).",
            $"Concordâncias verticais parabólicas: raio mínimo {c.RaioConvexoMin.ToString("F0", C)} m (convexas) e {c.RaioConcavoMin.ToString("F0", C)} m (côncavas).",
            "Na geometria do perfil: i = inclinação do trainel, d = desenvolvimento, r = raio da concordância.",
            "Na geometria em planta: a = ângulo ao centro (grados), r = raio, d = desenvolvimento, t = tangente, b = bissetriz.",
        };

        static string F(double v) => (Math.Abs(v) < 0.005 ? 0 : v).ToString("F2", C);
        static string Pk(double s) { s = Math.Max(0, Math.Round(s, 3)); int km = (int)Math.Floor(s / 1000 + 1e-9); return $"{km}+{(s - km * 1000).ToString("000", C)}"; }

        void UmPainel(Desenho d, Painel p, int V, double xL, double yB)
        {
            double ex = P * 1000.0 / V;
            double x0 = xL + LargCab;
            double X(double s) => x0 + (s - p.S0) * H;
            double yTopoFaixas = yB + Faixas.Sum();
            double yD = yTopoFaixas + 6 * P;                      // base do quadro do perfil
            double Y(double z) => yD + (z - p.ZMin) * ex;
            double xF = X(p.S1), yT = Y(p.ZMax);
            double passo = c.IntervaloCotas > 0 ? c.IntervaloCotas : 25;
            var lwF = LineWeight.LineWeight013; var lwM = LineWeight.LineWeight025; var lwG = LineWeight.LineWeight035;

            // ---- quadro, grelha e cotas
            d.Retangulo(x0, yD, xF, yT, CorTexto, lwM);
            for (double z = p.ZMin; z <= p.ZMax + 1e-6; z += 1)
            {
                if (z > p.ZMin && z < p.ZMax) d.Linha(x0, Y(z), xF, Y(z), CorGrelha, lwF);
                if (z > p.ZMin) d.Texto(z.ToString("F2", C), x0 - 1.5 * P, Y(z), 1.8 * P, 0, AttachmentPoint.MiddleRight);
            }
            var marcas = new List<double>();
            for (double s = Math.Ceiling(p.S0 / passo - 1e-9) * passo; s <= p.S1 + 1e-6; s += passo) marcas.Add(s);
            if (marcas.Count == 0 || marcas[0] - p.S0 > 1) marcas.Insert(0, p.S0);
            if (p.S1 - marcas[^1] > 1) marcas.Add(p.S1);
            foreach (var s in marcas)
            {
                if (s > p.S0 + 1e-6 && s < p.S1 - 1e-6) d.Linha(X(s), yD, X(s), yT, CorGrelha, lwF);
                d.Texto(Pk(s), X(s), yD - 0.8 * P, 1.8 * P, 0, AttachmentPoint.TopCenter);
            }

            // ---- terreno (tracejado) e rasante
            var tp = terreno.Where(t => t.s >= p.S0 - 1e-6 && t.s <= p.S1 + 1e-6).Select(t => (X(t.s), Y(t.z))).ToList();
            if (tp.Count > 1) d.Polilinha(tp, CorTerreno, lwM, tracejado: true);
            int nr = Math.Max(2, (int)((p.S1 - p.S0) / 0.5));
            d.Polilinha(Enumerable.Range(0, nr + 1).Select(j => { double s = p.S0 + (p.S1 - p.S0) * j / nr; return (X(s), Y(ras.Cota(s))); }), CorRasante, lwG);
            // vértices: linha de chamada fina até ao quadro superior
            foreach (var v in ras.V.Where(v => v.S > p.S0 + 0.5 && v.S < p.S1 - 0.5 && v.L > 0))
            {
                d.Linha(X(v.S), Y(v.Z), X(v.S), yT, CorRasante, lwF, tracejado: true);
                d.Texto($"V km {Pk(v.S)}  z={F(v.Z)}", X(v.S) + 0.8 * P, yT - 1 * P, 1.6 * P, Math.PI / 2, AttachmentPoint.TopRight, CorRasante);
            }

            // ---- título
            string tit = c.NomeVia + (p.Partes > 1 ? $"  ({p.Parte}/{p.Partes})" : "");
            d.Texto(tit, x0, yT + 3 * P, 4 * P, 0, AttachmentPoint.BottomLeft, CorTitulo);

            // ---- faixas
            double[] fx = Faixas; double yTopo = yTopoFaixas;
            var ys = new double[fx.Length + 1]; ys[0] = yTopo;
            for (int k = 0; k < fx.Length; k++) ys[k + 1] = ys[k] - fx[k];
            double xCab = x0 - LargCab;
            for (int k = 0; k <= fx.Length; k++) d.Linha(xCab, ys[k], xF, ys[k], CorTexto, k == 0 || k == fx.Length ? lwM : lwF);
            d.Linha(xCab, ys[0], xCab, ys[^1], CorTexto, lwM);
            d.Linha(x0, ys[0], x0, ys[^1], CorTexto, lwM);
            d.Linha(xF, ys[0], xF, ys[^1], CorTexto, lwM);
            for (int k = 0; k < fx.Length; k++)
                d.Texto(Titulos[k], xCab + 1.5 * P, (ys[k] + ys[k + 1]) / 2, 2.0 * P, 0, AttachmentPoint.MiddleLeft);

            // cotas de projeto e de terreno (texto vertical)
            var pontos = marcas.Concat(ras.V.Where(v => v.S > p.S0 + 3 && v.S < p.S1 - 3).Select(v => v.S)).Distinct().OrderBy(s => s).ToList();
            foreach (var s in pontos)
            {
                d.Linha(X(s), ys[0], X(s), ys[0] - 1 * P, CorTexto, lwF);
                d.Texto(F(ras.Cota(s)), X(s), (ys[0] + ys[1]) / 2, 1.8 * P, Math.PI / 2, AttachmentPoint.BottomCenter, CorRasante);
                var zt = TerrenoEm(s);
                if (zt != null) d.Texto(F(zt.Value), X(s), (ys[1] + ys[2]) / 2, 1.8 * P, Math.PI / 2, AttachmentPoint.BottomCenter, CorCotaTerreno);
            }

            // geometria do perfil: traineis inclinados e concordâncias em arco
            double yA = ys[3] + 2.5 * P, yC = ys[2] - 2.5 * P, yM = (ys[2] + ys[3]) / 2;
            foreach (var e in ras.Elementos())
            {
                double a0 = Math.Max(e.s0, p.S0), a1 = Math.Min(e.s1, p.S1);
                if (a1 - a0 < 0.05) continue;
                double xa = X(a0), xb = X(a1);
                d.Linha(xb, ys[2], xb, ys[3], CorTexto, lwF);
                if (!e.curva)
                {
                    double yi = e.i >= 0 ? yA : yC, yf = e.i >= 0 ? yC : yA;
                    if (Math.Abs(e.i) < 1e-4) yi = yf = yM;
                    d.Linha(xa, yi, xb, yf, CorRasante, lwM);
                    if (xb - xa > 12 * P)
                    {
                        d.Texto($"i={(e.i * 100).ToString("F2", C)}%", (xa + xb) / 2, yM + 0.8 * P, 1.6 * P, 0, AttachmentPoint.BottomCenter);
                        d.Texto($"d={F(e.s1 - e.s0)}", (xa + xb) / 2, yM - 0.8 * P, 1.6 * P, 0, AttachmentPoint.TopCenter);
                    }
                }
                else
                {
                    var vtx = ras.V.First(v => Math.Abs(v.S - (e.s0 + e.s1) / 2) < 1e-3);
                    bool convexa = vtx.Convexo;
                    double ym = convexa ? yC : yA, ye = convexa ? yA : yC;
                    // símbolo da concordância: parábola (convexa para cima, côncava para baixo)
                    if (xb - xa > 1 * P)
                        d.Polilinha(Enumerable.Range(0, 17).Select(j =>
                        {
                            double u = j / 16.0 * 2 - 1;      // -1..1
                            return ((xa + xb) / 2 + u * (xb - xa) / 2, ye + (ym - ye) * (1 - u * u));
                        }), CorRasante, lwM);
                    if (xb - xa > 9 * P)
                    {
                        d.Texto($"d={F(e.s1 - e.s0)}", (xa + xb) / 2, yM + 0.8 * P, 1.6 * P, 0, AttachmentPoint.BottomCenter);
                        d.Texto($"r={F(e.r)}", (xa + xb) / 2, yM - 0.8 * P, 1.6 * P, 0, AttachmentPoint.TopCenter);
                    }
                }
            }

            // geometria em planta: retas e curvas circulares
            foreach (var e in planta)
            {
                double a0 = Math.Max(e.S0, p.S0), a1 = Math.Min(e.S1, p.S1);
                if (a1 - a0 < 0.05) continue;
                double xa = X(a0), xb = X(a1), ym = (ys[3] + ys[4]) / 2;
                if (e.S0 > p.S0 + 1e-3) d.Linha(xa, ys[3], xa, ys[4], CorTexto, lwG);
                if (!e.Curva)
                {
                    if (xb - xa > 18 * P) d.Texto($"Reta em: {F(e.S1 - e.S0)}", (xa + xb) / 2, ym, 1.6 * P, 0, AttachmentPoint.MiddleCenter);
                }
                else
                {
                    double a = Math.Abs(e.Delta), r = e.Raio;
                    var linhas = new[]
                    {
                        $"a: {(a * 200 / Math.PI).ToString("000.00", C)}g", $"r: {F(r)}", $"d: {F(e.S1 - e.S0)}",
                        $"t: {F(r * Math.Tan(a / 2))}", $"b: {(r * (1 / Math.Cos(a / 2) - 1)).ToString("F3", C)}",
                    };
                    double xm = (xa + xb) / 2, y0 = ys[3] - 1.2 * P;
                    for (int k = 0; k < linhas.Length; k++)
                        d.Texto(linhas[k], xm, y0 - k * 2.9 * P, 1.6 * P, 0, AttachmentPoint.TopCenter);
                }
            }
        }

        double? TerrenoEm(double s)
        {
            for (int k = 0; k < terreno.Count - 1; k++)
                if (s >= terreno[k].s - 1e-6 && s <= terreno[k + 1].s + 1e-6)
                {
                    double f = terreno[k + 1].s - terreno[k].s > 1e-9 ? (s - terreno[k].s) / (terreno[k + 1].s - terreno[k].s) : 0;
                    return terreno[k].z + f * (terreno[k + 1].z - terreno[k].z);
                }
            return null;
        }
    }
}
