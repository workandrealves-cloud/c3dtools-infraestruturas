using System.ComponentModel;
using System;
using System.Collections.Generic;
using System.Linq;

namespace C3DTools
{
    public class Camada
    {
        public override string ToString() => $"{Nome} ({Espessura:0.00} m)";
        [Category("Camada"), DisplayName("Camada")]
        public string Nome { get; set; } = "";
        [Category("Camada"), DisplayName("Espessura (m)")]
        public double Espessura { get; set; }     // m
    }

    /// <summary>Perfil transversal tipo (simétrico em relação ao eixo, exceto as larguras dos passeios).</summary>
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public class PerfilTipo
    {
        public override string ToString() => $"faixa {LarguraFaixa:0.00} m, passeios {PasseioEsquerdo:0.00} + {PasseioDireito:0.00} m";
        [Category("Perfil tipo"), DisplayName("Largura da faixa (m)")]
        public double LarguraFaixa { get; set; } = 6.5;           // faixa de rodagem total (m)
        [Category("Perfil tipo"), DisplayName("Inclinação transversal (m/m)")]
        public double InclinacaoTransversal { get; set; } = 0.025; // 2,5 %
        [Category("Perfil tipo"), DisplayName("Duas águas"), Description("Desligado = inclinação única.")]
        public bool DuasAguas { get; set; } = true;                // false = inclinação única, a descer para a direita
        [Category("Perfil tipo"), DisplayName("Altura do lancil (m)")]
        public double LancilAltura { get; set; } = 0.15;
        [Category("Perfil tipo"), DisplayName("Largura do lancil (m)")]
        public double LancilLargura { get; set; } = 0.15;
        [Category("Perfil tipo"), DisplayName("Passeio esquerdo (m)")]
        public double PasseioEsquerdo { get; set; } = 1.60;
        [Category("Perfil tipo"), DisplayName("Passeio direito (m)")]
        public double PasseioDireito { get; set; } = 1.60;
        [Category("Perfil tipo"), DisplayName("Inclinação dos passeios (m/m)")]
        public double InclinacaoPasseio { get; set; } = 0.02;      // a descer para a faixa
        [Category("Perfil tipo"), DisplayName("Talude de escavação (H/V)")]
        public double TaludeEscavacao { get; set; } = 1.0;         // H/V (1:1)
        [Category("Perfil tipo"), DisplayName("Talude de aterro (H/V)")]
        public double TaludeAterro { get; set; } = 1.5;            // H/V (3:2)
        [Category("Perfil tipo"), DisplayName("Pavimento da faixa")]
        public List<Camada> CamadasFaixa { get; set; } = new()
        {
            new() { Nome = "Camada de desgaste AC 14 surf 35/50 (BB)", Espessura = 0.05 },
            new() { Nome = "Camada de ligação AC 20 bin 35/50 (MB)", Espessura = 0.06 },
            new() { Nome = "Base em agregado britado de granulometria extensa (ABGE)", Espessura = 0.20 },
            new() { Nome = "Sub-base em ABGE", Espessura = 0.20 },
        };
        [Category("Perfil tipo"), DisplayName("Pavimento dos passeios")]
        public List<Camada> CamadasPasseio { get; set; } = new()
        {
            new() { Nome = "Pavimento em blocos de betão", Espessura = 0.06 },
            new() { Nome = "Almofada de areia", Espessura = 0.04 },
            new() { Nome = "Base em ABGE", Espessura = 0.15 },
        };

        [Browsable(false)] public double EspFaixa => CamadasFaixa.Sum(c => c.Espessura);
        [Browsable(false)] public double EspPasseio => CamadasPasseio.Sum(c => c.Espessura);
    }

    /// <summary>Secção transversal calculada num PK.</summary>
    public class Seccao
    {
        public string Nome; public double S, CP, CT;
        public List<(double x, double z)> Superficie = new();     // pavimento acabado (faixa, lancis, passeios)
        public List<(double x, double z)> Terraplenagem = new();  // fundo do pavimento + taludes, até ao terreno
        public List<(double x, double z)> Terreno = new();
        public double AE, AA;                                     // m2
        public double XEsq, XDir;                                 // pontos de entrada em terreno (offsets)
    }

    /// <summary>Cálculo das secções transversais (sem dependências do AutoCAD).</summary>
    public static class Transversais
    {
        const double Eps = 0.001;

        /// terreno(x): cota do terreno no offset x (positivo à direita); null fora da superfície.
        public static Seccao Calcular(string nome, double s, double cp, Func<double, double?> terreno, PerfilTipo t, double meiaLargura = 30)
        {
            var sc = new Seccao { Nome = nome, S = s, CP = cp };
            double w = t.LarguraFaixa / 2, i = t.InclinacaoTransversal;
            double ZF(double x) => t.DuasAguas ? cp - Math.Abs(x) * i : cp - x * i;      // superfície da faixa

            // um lado (sinal = -1 esquerda, +1 direita): superfície acabada e fundo do pavimento
            (List<(double, double)> sup, List<(double, double)> fundo, double xe, double ze) Lado(int sg, double passeio)
            {
                var sup = new List<(double, double)>(); var fundo = new List<(double, double)>();
                double xr = sg * w, zr = ZF(xr);
                sup.Add((0, cp)); sup.Add((xr, zr));
                fundo.Add((0, cp - t.EspFaixa)); fundo.Add((xr, zr - t.EspFaixa));
                if (passeio <= 0) return (sup, fundo, xr, zr);
                double zc = zr + t.LancilAltura;
                double xs1 = xr + sg * (t.LancilLargura + passeio);
                double ze = zc + passeio * t.InclinacaoPasseio;
                sup.Add((xr + sg * Eps, zc)); sup.Add((xr + sg * t.LancilLargura, zc)); sup.Add((xs1, ze));
                fundo.Add((xr + sg * Eps, zc - t.EspPasseio)); fundo.Add((xs1, ze - t.EspPasseio));
                return (sup, fundo, xs1, ze);
            }
            var (supE, fundoE, xeE, zeE) = Lado(-1, t.PasseioEsquerdo);
            var (supD, fundoD, xeD, zeD) = Lado(+1, t.PasseioDireito);

            // taludes até ao terreno
            (double x, double z) Talude(int sg, double xe, double ze)
            {
                double? te = terreno(xe);
                if (te == null) return (xe, ze);
                bool esc = te.Value > ze;
                double k = esc ? t.TaludeEscavacao : t.TaludeAterro;
                double Zt(double x) => esc ? ze + Math.Abs(x - xe) / k : ze - Math.Abs(x - xe) / k;
                double prev = te.Value - ze;
                for (double d = 0.05; d <= meiaLargura; d += 0.05)
                {
                    double x = xe + sg * d;
                    double? tz = terreno(x);
                    if (tz == null) return (x, Zt(x));
                    double dif = tz.Value - Zt(x);
                    if (Math.Sign(dif) != Math.Sign(prev) || Math.Abs(dif) < 1e-4)
                    {
                        double f = prev / (prev - dif);           // interpolação no último passo
                        double xc = xe + sg * (d - 0.05 + 0.05 * f);
                        return (xc, Zt(xc));
                    }
                    prev = dif;
                }
                double xf = xe + sg * meiaLargura;
                return (xf, Zt(xf));
            }
            var cE = Talude(-1, xeE, zeE);
            var cD = Talude(+1, xeD, zeD);
            sc.XEsq = cE.x; sc.XDir = cD.x;

            sc.Superficie = supE.AsEnumerable().Reverse().Concat(supD.Skip(1)).ToList();
            // terraplenagem: talude esq., aresta da plataforma, fundo do pavimento, aresta, talude dir.
            sc.Terraplenagem = new List<(double, double)> { cE, (xeE, zeE), (xeE - Eps * -1, fundoE.Last().Item2) };
            sc.Terraplenagem.AddRange(fundoE.AsEnumerable().Reverse().Skip(1).Concat(fundoD.Skip(1).Take(fundoD.Count - 1)));
            sc.Terraplenagem.Add((xeD - Eps, fundoD.Last().Item2));
            sc.Terraplenagem.Add((xeD, zeD)); sc.Terraplenagem.Add(cD);
            sc.Terraplenagem = sc.Terraplenagem.OrderBy(p => p.Item1).ToList();

            // terreno para desenho e áreas
            double x0 = Math.Min(cE.x, xeE) - 3, x1 = Math.Max(cD.x, xeD) + 3;
            for (double x = x0; x <= x1 + 1e-6; x += 0.25) { var z = terreno(x); if (z != null) sc.Terreno.Add((x, z.Value)); }
            sc.CT = terreno(0) ?? double.NaN;

            // áreas: integra-se terreno - terraplenagem entre os pontos de entrada
            double F(double x) => Interp(sc.Terraplenagem, x);
            for (double x = cE.x; x < cD.x; x += 0.02)
            {
                double xm = Math.Min(x + 0.01, cD.x);
                var tz = terreno(xm);
                if (tz == null) continue;
                double dif = tz.Value - F(xm), dx = Math.Min(0.02, cD.x - x);
                if (dif > 0) sc.AE += dif * dx; else sc.AA -= dif * dx;
            }
            return sc;
        }

        public static double Interp(List<(double x, double z)> pts, double x)
        {
            if (x <= pts[0].x) return pts[0].z;
            for (int k = 0; k < pts.Count - 1; k++)
                if (x <= pts[k + 1].x)
                {
                    double dx = pts[k + 1].x - pts[k].x;
                    return dx < 1e-12 ? pts[k + 1].z : pts[k].z + (pts[k + 1].z - pts[k].z) * (x - pts[k].x) / dx;
                }
            return pts[^1].z;
        }

        /// Volumes pelo método das áreas médias entre perfis consecutivos.
        public static List<(double dist, double ve, double va)> Volumes(List<Seccao> s)
        {
            var r = new List<(double, double, double)>();
            for (int k = 1; k < s.Count; k++)
            {
                double d = s[k].S - s[k - 1].S;
                r.Add((d, d * (s[k].AE + s[k - 1].AE) / 2, d * (s[k].AA + s[k - 1].AA) / 2));
            }
            return r;
        }
    }
}
