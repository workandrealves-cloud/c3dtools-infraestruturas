using System;
using System.Collections.Generic;
using System.Linq;

namespace C3DTools
{
    public class NoAgua
    {
        public string Nome; public double X, Y, Terreno;
        public double Consumo;                 // l/s médios atribuídos ao nó
        public bool Marco, Juncao, Extremo;
        public double PressaoPonta, PressaoIncendio = double.NaN, Piezometrica;
        public NoAgua Pai; public TrocoAgua TrocoPai;
        public List<NoAgua> Filhos = new();
        public string Coletor;                 // eixo a que pertence
    }

    public class TrocoAgua
    {
        public string Nome; public NoAgua De, Para;
        public double L; public TuboComercial Tubo; public bool AlimentaMarco;
        public double Qponta, V, J, Hf;        // l/s, m/s, m/m, m
        public List<string> Avisos = new();
    }

    /// <summary>Rede ramificada de distribuição de água (DR 23/95), sem dependências do AutoCAD.</summary>
    public static class Abastecimento
    {
        const double G = 9.81, Nu = 1.01e-6;

        public static double FatorPonta(double pop) => pop > 0 ? 2 + 70 / Math.Sqrt(pop) : 2;
        public static double VMax(double dIntM) => 0.127 * Math.Pow(dIntM * 1000, 0.4);

        /// Perda de carga unitária (m/m) por Darcy-Weisbach com o fator de atrito de Swamee-Jain.
        public static double J(double qM3s, double d, double kMm)
        {
            if (qM3s <= 0) return 0;
            double a = Math.PI * d * d / 4, v = qM3s / a, re = v * d / Nu;
            double f = re < 2300 ? 64 / re : 0.25 / Math.Pow(Math.Log10(kMm / 1000 / (3.7 * d) + 5.74 / Math.Pow(re, 0.9)), 2);
            return f / d * v * v / (2 * G);
        }

        /// raiz: nó de ligação à rede pública; nós e troços já ligados em árvore (Pai/Filhos/TrocoPai).
        public static List<TrocoAgua> Calcular(NoAgua raiz, List<TrocoAgua> trocos, CriteriosAguas c, Action<string> log)
        {
            var nos = Ordem(raiz);
            double total = trocos.Sum(t => t.L);
            double qMed = c.Populacao * c.Capitacao_l_hab_dia / 86400.0;          // l/s
            double fp = FatorPonta(c.Populacao);
            foreach (var n in nos) n.Consumo = 0;
            foreach (var t in trocos) { double q = total > 0 ? qMed * t.L / total : 0; t.De.Consumo += q / 2; t.Para.Consumo += q / 2; }

            // condutas que alimentam marcos: todo o caminho desde a ligação
            foreach (var n in nos.Where(n => n.Marco))
                for (var k = n; k.TrocoPai != null; k = k.Pai) k.TrocoPai.AlimentaMarco = true;

            var tubos = c.Tubos.OrderBy(t => t.DN).ToList();
            foreach (var t in trocos)
                t.Tubo = tubos.FirstOrDefault(x => x.DN >= (t.AlimentaMarco ? c.DNMinMarco : c.DNMin)) ?? tubos.Last();

            double hFonte = (c.CotaLigacao ?? raiz.Terreno) + (c.PressaoDisponivel_mca ?? 40);
            if (c.PressaoDisponivel_mca == null) log("AVISO: pressao disponivel na ligacao nao definida (C3DLIGACAO) - usados 40 m c.a. para o calculo.");

            // dimensionamento: aumenta-se o diâmetro onde a velocidade excede o máximo ou onde a pressão não chega
            for (int it = 0; it < 20 * trocos.Count + 200; it++)
            {
                var (minP, pior) = Cenarios(raiz, nos, trocos, c, fp, hFonte);
                TrocoAgua aumentar = null;
                var vmax = trocos.Where(t => t.V > VMax(t.Tubo.DInt) + 1e-3 && t.Tubo != tubos.Last()).OrderByDescending(t => t.V / VMax(t.Tubo.DInt)).FirstOrDefault();
                if (vmax != null) aumentar = vmax;
                else if (pior != null && minP < 0)
                {
                    // no caminho até ao nó mais desfavorável, o troço com maior perda unitária
                    // perdas unitárias no cenário que falha (incêndio no marco 'pior' ou ponta)
                    var caminho = new List<TrocoAgua>();
                    for (var k = pior; k.TrocoPai != null; k = k.Pai) caminho.Add(k.TrocoPai);
                    var jc = JCenario(nos, c, pior.Marco && pior.PressaoIncendio - c.PressaoMinIncendio_mca <= pior.PressaoPonta - c.PressaoMin_mca
                        ? (Func<NoAgua, double>)(n => n.Consumo + (n == pior ? c.CaudalMarco_l_s : 0)) : n => n.Consumo * fp);
                    aumentar = caminho.Where(t => t.Tubo != tubos.Last()).OrderByDescending(t => jc[t]).FirstOrDefault();
                }
                if (aumentar == null) break;
                aumentar.Tubo = tubos[tubos.IndexOf(aumentar.Tubo) + 1];
            }
            Cenarios(raiz, nos, trocos, c, fp, hFonte);

            // verificações
            foreach (var t in trocos)
            {
                t.Avisos.Clear();
                if (t.V > VMax(t.Tubo.DInt) + 1e-3) t.Avisos.Add($"V>{VMax(t.Tubo.DInt):F2}m/s");
                if (t.V < c.VelocidadeMin && t.Qponta > 0) t.Avisos.Add($"V<{c.VelocidadeMin:F2}m/s (estagnação)");
            }
            // avisos de pressão resumidos (zona sem pressão estática -> sobrepressora; excesso -> redutor)
            var baixos = nos.Where(n => n.PressaoPonta < c.PressaoMin_mca - 0.05).ToList();
            if (baixos.Count > 0)
            {
                var pior = baixos.OrderBy(n => n.PressaoPonta).First();
                var semEst = baixos.Where(n => hFonte - n.Terreno < c.PressaoMin_mca + 0.5).ToList();
                log($"AVISO: {baixos.Count} no(s) com pressao em ponta abaixo de {c.PressaoMin_mca:F0} m c.a. (minima {pior.PressaoPonta:F1} em {pior.Nome})" +
                    (semEst.Count > 0
                        ? $"; {semEst.Count} acima da cota {hFonte - c.PressaoMin_mca:F1} m nao tem pressao estatica suficiente: prever sobrepressora (altura manometrica ~{c.PressaoMin_mca - pior.PressaoPonta + 5:F0} m c.a.) para essa zona, reservatorio elevado ou outro ponto de ligacao."
                        : " mesmo com o maior diametro do catalogo - rever a ligacao ou prever sobrepressora."));
            }
            var altos = nos.Where(n => n.PressaoPonta > c.PressaoMax_mca + 0.05).ToList();
            if (altos.Count > 0)
            {
                var m = altos.OrderByDescending(n => n.PressaoPonta).First();
                log($"AVISO: {altos.Count} no(s) com pressao acima de {c.PressaoMax_mca:F0} m c.a. (maxima {m.PressaoPonta:F1} em {m.Nome}, abaixo da cota {hFonte - c.PressaoMax_mca:F1} m): prever valvula redutora de pressao.");
            }
            var marcosMaus = nos.Where(n => n.Marco && n.PressaoIncendio < c.PressaoMinIncendio_mca - 0.05).ToList();
            if (marcosMaus.Count > 0)
            {
                bool est = marcosMaus.Any(n => hFonte - n.Terreno <= c.PressaoMinIncendio_mca + 0.5);
                log($"AVISO: {marcosMaus.Count} marco(s) de incendio com menos de {c.PressaoMinIncendio_mca:F0} m c.a. com {c.CaudalMarco_l_s:0} l/s: " +
                    string.Join(", ", marcosMaus.Take(6).Select(n => $"{n.Nome} ({n.PressaoIncendio:F1})")) + (marcosMaus.Count > 6 ? "..." : "") +
                    (est ? " - parte da zona fica acima da cota piezometrica da ligacao (sobrepressora ou outro ponto de ligacao)." : " mesmo com o maior diametro do catalogo - rever o ponto de ligacao ou o caudal do marco."));
            }
            return trocos;
        }

        /// Perda de carga unitária de cada troço num cenário de consumos.
        static Dictionary<TrocoAgua, double> JCenario(List<NoAgua> nos, CriteriosAguas c, Func<NoAgua, double> consumo)
        {
            var q = new Dictionary<NoAgua, double>(); var res = new Dictionary<TrocoAgua, double>();
            for (int i = nos.Count - 1; i >= 0; i--) { var n = nos[i]; q[n] = consumo(n) + n.Filhos.Sum(f => q[f]); }
            foreach (var n in nos) if (n.TrocoPai != null) res[n.TrocoPai] = J(q[n] / 1000, n.TrocoPai.Tubo.DInt, c.Rugosidade_mm);
            return res;
        }

        static List<NoAgua> Ordem(NoAgua raiz)
        {
            var l = new List<NoAgua>(); var q = new Queue<NoAgua>(); q.Enqueue(raiz);
            while (q.Count > 0) { var n = q.Dequeue(); l.Add(n); foreach (var f in n.Filhos) q.Enqueue(f); }
            return l;
        }

        /// Cenário de ponta e um cenário de incêndio por marco; devolve a menor folga de pressão e o nó correspondente.
        static (double folga, NoAgua no) Cenarios(NoAgua raiz, List<NoAgua> nos, List<TrocoAgua> trocos, CriteriosAguas c, double fp, double hFonte)
        {
            double folga = double.MaxValue; NoAgua pior = null;
            // ponta
            // só contam os nós em que a pressão estática chega: se nem sem perdas chega, aumentar diâmetros não resolve
            bool Resolvivel(NoAgua n, double pmin) => hFonte - n.Terreno > pmin + 0.5;
            Escoar(raiz, nos, c, n => n.Consumo * fp, hFonte, gravar: true);
            foreach (var n in nos)
            {
                n.PressaoPonta = n.Piezometrica - n.Terreno;
                double f = n.PressaoPonta - c.PressaoMin_mca;
                if (f < folga && Resolvivel(n, c.PressaoMin_mca)) { folga = f; pior = n; }
            }
            // incêndio: consumo médio + caudal do marco em cada marco (um de cada vez)
            foreach (var m in nos.Where(n => n.Marco))
            {
                var hs = Escoar(raiz, nos, c, n => n.Consumo + (n == m ? c.CaudalMarco_l_s : 0), hFonte, gravar: false);
                m.PressaoIncendio = hs[m] - m.Terreno;
                double f = m.PressaoIncendio - c.PressaoMinIncendio_mca;
                if (f < folga && Resolvivel(m, c.PressaoMinIncendio_mca)) { folga = f; pior = m; }
            }
            // repor velocidades e perdas do cenário de ponta (o que fica nos quadros)
            Escoar(raiz, nos, c, n => n.Consumo * fp, hFonte, gravar: true);
            return (folga, pior);
        }

        static Dictionary<NoAgua, double> Escoar(NoAgua raiz, List<NoAgua> nos, CriteriosAguas c, Func<NoAgua, double> consumo, double hFonte, bool gravar)
        {
            // caudal em cada troço = soma dos consumos a jusante (percorre-se a árvore do fim para o início)
            var q = new Dictionary<NoAgua, double>();
            for (int i = nos.Count - 1; i >= 0; i--)
            {
                var n = nos[i];
                q[n] = consumo(n) + n.Filhos.Sum(f => q[f]);
            }
            var h = new Dictionary<NoAgua, double> { [raiz] = hFonte };
            foreach (var n in nos)
            {
                if (n == raiz) continue;
                var t = n.TrocoPai;
                double Q = q[n] / 1000, d = t.Tubo.DInt;
                double j = J(Q, d, c.Rugosidade_mm), hf = j * t.L * 1.10;          // +10 % perdas localizadas
                h[n] = h[n.Pai] - hf;
                if (gravar) { t.Qponta = q[n]; t.V = Q / (Math.PI * d * d / 4); t.J = j; t.Hf = hf; }
            }
            if (gravar) foreach (var n in nos) n.Piezometrica = h[n];
            return h;
        }
    }
}
