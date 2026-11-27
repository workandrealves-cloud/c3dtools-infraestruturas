using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace C3DTools
{
    /// Malha regular (valores em float; NaN = sem valor).
    public class Raster
    {
        public double X0, Y0, D; public int Nx, Ny; public float[] V;
        public Raster(double x0, double y0, double x1, double y1, double d)
        {
            X0 = x0; Y0 = y0; D = d; Nx = (int)Math.Ceiling((x1 - x0) / d) + 1; Ny = (int)Math.Ceiling((y1 - y0) / d) + 1;
            V = new float[Nx * Ny];
        }
        public double Xc(int i) => X0 + i * D;
        public double Yc(int j) => Y0 + j * D;
        public float this[int i, int j] { get => V[j * Nx + i]; set => V[j * Nx + i] = value; }
        public float Perto(double x, double y)
        {
            int i = (int)Math.Round((x - X0) / D), j = (int)Math.Round((y - Y0) / D);
            if (i < 0 || j < 0 || i >= Nx || j >= Ny) return float.NaN;
            return V[j * Nx + i];
        }
        public double Bil(double x, double y)
        {
            double fx = (x - X0) / D, fy = (y - Y0) / D;
            int i = (int)Math.Floor(fx), j = (int)Math.Floor(fy);
            i = Math.Max(0, Math.Min(Nx - 2, i)); j = Math.Max(0, Math.Min(Ny - 2, j));
            double tx = Math.Max(0, Math.Min(1, fx - i)), ty = Math.Max(0, Math.Min(1, fy - j));
            return (1 - tx) * (1 - ty) * V[j * Nx + i] + tx * (1 - ty) * V[j * Nx + i + 1] + (1 - tx) * ty * V[(j + 1) * Nx + i] + tx * ty * V[(j + 1) * Nx + i + 1];
        }
        /// Preenche os NaN com a média dos vizinhos (extrapolação para fora do modelo do terreno).
        public void Preencher()
        {
            for (int it = 0; it < 400 && V.Any(float.IsNaN); it++)
            {
                var n = (float[])V.Clone();
                for (int j = 0; j < Ny; j++)
                    for (int i = 0; i < Nx; i++)
                    {
                        if (!float.IsNaN(V[j * Nx + i])) continue;
                        double s = 0; int k = 0;
                        for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++)
                            {
                                int a = i + di, b = j + dj; if (a < 0 || b < 0 || a >= Nx || b >= Ny) continue;
                                var v = V[b * Nx + a]; if (!float.IsNaN(v)) { s += v; k++; }
                            }
                        if (k > 0) n[j * Nx + i] = (float)(s / k);
                    }
                V = n;
            }
        }
    }

    /// Ponto-fonte (segmento de uma fila de tráfego) com a potência sonora, ponderada A, por banda e período (W relativos).
    public class FontePonto { public double X, Y, Z; public double[,] W = new double[3, 8]; public int Via; }

    /// <summary>
    /// Método comum de avaliação do ruído CNOSSOS-EU (Diretiva (UE) 2015/996, na redação da Diretiva Delegada (UE) 2021/1226),
    /// parte rodoviária: emissão por categoria de veículo (rolamento e propulsão) e propagação em bandas de oitava 63 Hz–8 kHz,
    /// com divergência geométrica, absorção atmosférica (ISO 9613-1), efeito do solo e difração, em condições homogéneas e
    /// favoráveis, combinadas pela probabilidade de ocorrência de condições favoráveis em cada período.
    /// </summary>
    public static class Cnossos
    {
        public static readonly double[] F = { 63, 125, 250, 500, 1000, 2000, 4000, 8000 };
        public static readonly double[] PonderacaoA = { -26.2, -16.1, -8.6, -3.2, 0, 1.2, 1.0, -1.1 };
        /// Coeficiente de absorção atmosférica (dB/km), 15 °C e 70 % de humidade relativa (ISO 9613-1).
        public static readonly double[] Alfa = { 0.1, 0.4, 1.0, 1.9, 3.7, 9.7, 32.8, 117.0 };

        /// Coeficientes de emissão por categoria (1 ligeiros, 2 pesados médios, 3 pesados), bandas 63 Hz–8 kHz.
        public static readonly double[][] AR =
        {
            new[] { 83.1, 89.2, 87.7, 93.1, 100.1, 96.7, 86.8, 76.2 },
            new[] { 88.7, 93.2, 95.7, 100.9, 101.7, 95.1, 87.8, 83.6 },
            new[] { 91.7, 96.2, 98.2, 104.9, 105.1, 98.5, 91.1, 85.6 },
        };
        public static readonly double[][] BR =
        {
            new[] { 30.0, 41.5, 38.9, 25.7, 32.5, 37.2, 39.0, 40.0 },
            new[] { 30.0, 35.8, 32.6, 23.8, 30.1, 36.2, 38.3, 40.1 },
            new[] { 30.0, 33.5, 31.3, 25.4, 31.8, 37.1, 38.6, 40.6 },
        };
        public static readonly double[][] AP =
        {
            new[] { 97.9, 92.5, 90.7, 87.2, 84.7, 88.0, 84.4, 77.1 },
            new[] { 105.5, 100.2, 100.5, 98.7, 101.0, 97.8, 91.2, 85.0 },
            new[] { 108.8, 104.2, 103.5, 102.9, 102.6, 98.5, 93.8, 87.5 },
        };
        public static readonly double[][] BP =
        {
            new[] { -1.3, 7.2, 7.7, 8.0, 8.0, 8.0, 8.0, 8.0 },
            new[] { -1.9, 4.7, 6.4, 6.5, 6.5, 6.5, 6.5, 6.5 },
            new[] { 0.0, 3.0, 4.6, 5.0, 5.0, 5.0, 5.0, 5.0 },
        };
        static readonly double[] Ktemp = { 0.08, 0.04, 0.04 };
        const double Vref = 70, TauRef = 20;

        /// Potência sonora de um veículo da categoria m (0..2) à velocidade v, por banda (dB), a temperatura tau.
        public static double LW(int m, int b, double v, double tau, double dPav)
        {
            double lr = AR[m][b] + BR[m][b] * Math.Log10(Math.Max(v, 20) / Vref) + Ktemp[m] * (TauRef - tau) + dPav;
            double lp = AP[m][b] + BP[m][b] * (Math.Max(v, 20) - Vref) / Vref;
            return 10 * Math.Log10(Math.Pow(10, lr / 10) + Math.Pow(10, lp / 10));
        }

        /// Potência por metro de uma fila de tráfego (dB/m), para Q veículos/h da categoria m: L_W' = L_W + 10·lg(Q/(1000·v)).
        public static double LWm(int m, int b, double Q, double v, double tau, double dPav) =>
            Q <= 0 ? double.NegativeInfinity : LW(m, b, v, tau, dPav) + 10 * Math.Log10(Q / (1000 * Math.Max(v, 20)));

        public static double Soma(IEnumerable<double> dB) => 10 * Math.Log10(dB.Where(x => !double.IsNegativeInfinity(x)).Sum(x => Math.Pow(10, x / 10)));

        // ------------------------------------------------------------------ propagação

        static double Agnd(double zs, double zr, double dp, double Gw, double Gp, double f, double lim, bool reflet)
        {
            if (reflet) return lim;
            double k = 2 * Math.PI * f / 340.0;
            double w = 0.0185 * Math.Pow(f, 2.5) * Math.Pow(Gw, 2.6) / (Math.Pow(f, 1.5) * Math.Pow(Gw, 2.6) + 1.3e3 * Math.Pow(f, 0.75) * Math.Pow(Gw, 1.3) + 1.16e6);
            double cf = dp * (1 + 3 * w * dp * Math.Exp(-Math.Sqrt(w * dp))) / (1 + w * dp);
            double a = Math.Sqrt(2 * cf / k);
            double t1 = zs * zs - a * zs + cf / k, t2 = zr * zr - a * zr + cf / k;
            double v = 4 * k * k / (dp * dp) * Math.Max(t1, 1e-9) * Math.Max(t2, 1e-9);
            return Math.Max(-10 * Math.Log10(v), lim);
        }

        /// Atenuação do solo em condições homogéneas (H) e favoráveis (F), para uma banda.
        public static (double H, double F) Solo(double zs, double zr, double dp, double Gpath, double f)
        {
            zs = Math.Max(zs, 0); zr = Math.Max(zr, 0); dp = Math.Max(dp, 0.5);
            double lim30 = 30 * (zs + zr);
            double Gl = dp <= lim30 ? Gpath * dp / lim30 : Gpath;          // G'path (Gs = 0: fonte sobre a estrada)
            bool refl = Gpath <= 1e-6;
            double minH = -3 * (1 - Gl);
            double H = Agnd(zs, zr, dp, Gl, Gl, f, minH, refl);
            const double a0 = 2e-4;
            double dzs = a0 * Math.Pow(zs / Math.Max(zs + zr, 1e-6), 2) * dp * dp / 2, dzr = a0 * Math.Pow(zr / Math.Max(zs + zr, 1e-6), 2) * dp * dp / 2;
            double dzt = 6e-3 * dp / Math.Max(zs + zr, 1e-3);
            double minF = dp <= lim30 ? -3 * (1 - Gl) : -3 * (1 - Gl) * (1 + 2 * (1 - lim30 / dp));
            double Fv = Agnd(zs + dzs + dzt, zr + dzr + dzt, dp, Gpath, Gl, f, minF, refl);
            return (H, Fv);
        }

        public static double Dif(double delta, double lambda, double cpp)
        {
            double x = 40 / lambda * cpp * delta;
            return x >= -2 ? Math.Min(25, 10 * Math.Log10(3 + x)) : 0;
        }

        /// Cena de cálculo: terreno, cobertura (cota do topo dos edifícios; NaN fora deles) e fator de solo G.
        public class Cena
        {
            public Raster Terreno, Topo, G; public List<FontePonto> Fontes = new(); public double DistMax = 500;
            public double[] PFav = { 0.5, 0.75, 1.0 };
        }

        /// Níveis sonoros de longa duração (Ld, Le, Ln em dB(A)) num recetor à cota absoluta z.
        public static double[] Nivel(Cena c, double xr, double yr, double zr)
        {
            var acc = new double[3];
            var s = new List<(double s, double t, double top, double g)>(256);
            foreach (var f in c.Fontes)
            {
                double dx = xr - f.X, dy = yr - f.Y, d = Math.Sqrt(dx * dx + dy * dy);
                if (d > c.DistMax) continue;
                d = Math.Max(d, 0.5);
                double d3 = Math.Sqrt(d * d + (zr - f.Z) * (zr - f.Z));
                // perfil vertical do percurso
                s.Clear();
                double passo = Math.Max(1.0, d / 60);
                int n = Math.Max(2, (int)Math.Ceiling(d / passo));
                double sx = 0, sy = 0, sxx = 0, sxy = 0, gsum = 0;
                for (int i = 0; i <= n; i++)
                {
                    double u = (double)i / n, x = f.X + dx * u, y = f.Y + dy * u, si = d * u;
                    double t = c.Terreno.Bil(x, y);
                    float tp = c.Topo.Perto(x, y);
                    double top = float.IsNaN(tp) ? t : Math.Max(t, tp);
                    float g = c.G.Perto(x, y); double gv = float.IsNaN(g) ? 1 : g;
                    s.Add((si, t, top, gv));
                    sx += si; sy += t; sxx += si * si; sxy += si * t; gsum += gv;
                }
                int m = s.Count;
                double den = m * sxx - sx * sx, b = Math.Abs(den) < 1e-9 ? 0 : (m * sxy - sx * sy) / den, a = (sy - b * sx) / m;
                double zsE = Math.Max(0, f.Z - a), zrE = Math.Max(0, zr - (a + b * d));
                double Gpath = gsum / m;

                // obstrução da linha de vista (excluem-se os 1,5 m junto à fonte e ao recetor)
                bool obstr = false;
                for (int i = 1; i < m - 1; i++)
                {
                    if (s[i].s < 1.5 || d - s[i].s < 1.5) continue;
                    double lz = f.Z + (zr - f.Z) * s[i].s / d;
                    if (s[i].top > lz + 0.10) { obstr = true; break; }
                }
                double[] AH = new double[8], AF = new double[8];
                double adiv = 20 * Math.Log10(d3) + 11;
                if (!obstr)
                {
                    for (int k = 0; k < 8; k++)
                    {
                        var (gh, gf) = Solo(zsE, zrE, d, Gpath, F[k]);
                        double aatm = Alfa[k] * d3 / 1000;
                        AH[k] = adiv + aatm + gh; AF[k] = adiv + aatm + gf;
                    }
                }
                else
                {
                    // envolvente convexa superior (fonte, arestas, recetor): caminho difratado
                    var pts = new List<(double x, double z)> { (0, f.Z) };
                    for (int i = 1; i < m - 1; i++) if (s[i].s >= 1.5 && d - s[i].s >= 1.5) pts.Add((s[i].s, s[i].top));
                    pts.Add((d, zr));
                    var h = new List<(double x, double z)>();
                    foreach (var p in pts)
                    {
                        while (h.Count >= 2)
                        {
                            var p1 = h[^2]; var p2 = h[^1];
                            double cr = (p2.x - p1.x) * (p.z - p1.z) - (p2.z - p1.z) * (p.x - p1.x);
                            if (cr >= 0) h.RemoveAt(h.Count - 1); else break;
                        }
                        h.Add(p);
                    }
                    double Len(IList<(double x, double z)> q) { double L = 0; for (int i = 1; i < q.Count; i++) L += Math.Sqrt(Math.Pow(q[i].x - q[i - 1].x, 2) + Math.Pow(q[i].z - q[i - 1].z, 2)); return L; }
                    double dir = Math.Sqrt(d * d + (zr - f.Z) * (zr - f.Z));
                    double delta = Len(h) - dir;
                    double Gam = Math.Max(1000, 8 * d);
                    double Arc(double l) => 2 * Gam * Math.Asin(Math.Min(1, l / (2 * Gam)));
                    double deltaF = 0; for (int i = 1; i < h.Count; i++) deltaF += Arc(Math.Sqrt(Math.Pow(h[i].x - h[i - 1].x, 2) + Math.Pow(h[i].z - h[i - 1].z, 2)));
                    deltaF -= Arc(dir);
                    var o1 = h[1]; var o2 = h[^2];
                    double e = Math.Sqrt(Math.Pow(o2.x - o1.x, 2) + Math.Pow(o2.z - o1.z, 2));
                    // imagens da fonte e do recetor no plano médio do terreno
                    double zsImg = f.Z - 2 * zsE, zrImg = zr - 2 * zrE;
                    double dSl = Math.Sqrt(o1.x * o1.x + Math.Pow(o1.z - zsImg, 2)) + (Len(h) - Math.Sqrt(o1.x * o1.x + Math.Pow(o1.z - f.Z, 2))) - Math.Sqrt(d * d + Math.Pow(zr - zsImg, 2));
                    double dRl = Math.Sqrt(Math.Pow(d - o2.x, 2) + Math.Pow(o2.z - zrImg, 2)) + (Len(h) - Math.Sqrt(Math.Pow(d - o2.x, 2) + Math.Pow(o2.z - zr, 2))) - Math.Sqrt(d * d + Math.Pow(zrImg - f.Z, 2));
                    double zo1 = Math.Max(0, o1.z - (a + b * o1.x)), zo2 = Math.Max(0, o2.z - (a + b * o2.x));
                    double gSO = 0, gOR = 0; int nSO = 0, nOR = 0;
                    foreach (var q in s) { if (q.s <= o1.x) { gSO += q.g; nSO++; } if (q.s >= o2.x) { gOR += q.g; nOR++; } }
                    gSO = nSO > 0 ? gSO / nSO : Gpath; gOR = nOR > 0 ? gOR / nOR : Gpath;
                    for (int k = 0; k < 8; k++)
                    {
                        double lam = 340.0 / F[k];
                        double cpp = h.Count > 3 ? (1 + Math.Pow(5 * lam / Math.Max(e, 0.01), 2)) / (1.0 / 3 + Math.Pow(5 * lam / Math.Max(e, 0.01), 2)) : 1;
                        double dSR = Dif(delta, lam, cpp), dSR_F = Dif(deltaF, lam, cpp);
                        double dSpR = Dif(dSl, lam, cpp), dSRp = Dif(dRl, lam, cpp);
                        var (gSOh, gSOf) = Solo(zsE, zo1, Math.Max(o1.x, 0.5), gSO, F[k]);
                        var (gORh, gORf) = Solo(zo2, zrE, Math.Max(d - o2.x, 0.5), gOR, F[k]);
                        double Dg(double ag, double dd) => -20 * Math.Log10(Math.Max(1e-6, 1 + (Math.Pow(10, -ag / 20) - 1) * Math.Pow(10, -dd / 20)));
                        double aatm = Alfa[k] * d3 / 1000;
                        AH[k] = adiv + aatm + dSR + Dg(gSOh, dSpR - dSR) + Dg(gORh, dSRp - dSR);
                        AF[k] = adiv + aatm + dSR_F + Dg(gSOf, dSpR - dSR) + Dg(gORf, dSRp - dSR);
                    }
                }
                for (int p = 0; p < 3; p++)
                {
                    double pf = c.PFav[p], t = 0;
                    for (int k = 0; k < 8; k++) t += f.W[p, k] * (pf * Math.Pow(10, -AF[k] / 10) + (1 - pf) * Math.Pow(10, -AH[k] / 10));
                    acc[p] += t;
                }
            }
            return acc.Select(v => v > 0 ? 10 * Math.Log10(v) : double.NaN).ToArray();
        }

        /// Lden com os períodos do Regulamento Geral do Ruído: diurno 7h–20h (13 h), entardecer 20h–23h (3 h), noturno 23h–7h (8 h).
        public static double Lden(double ld, double le, double ln) =>
            10 * Math.Log10((13 * Math.Pow(10, ld / 10) + 3 * Math.Pow(10, (le + 5) / 10) + 8 * Math.Pow(10, (ln + 10) / 10)) / 24);

        public static double[][] Calcular(Cena c, IList<(double x, double y, double z)> recetores)
        {
            var r = new double[recetores.Count][];
            Parallel.For(0, recetores.Count, i => r[i] = Nivel(c, recetores[i].x, recetores[i].y, recetores[i].z));
            return r;
        }
    }
}
