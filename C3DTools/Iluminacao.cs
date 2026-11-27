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
using Autodesk.Civil.DatabaseServices;

namespace C3DTools
{
    /// <summary>Cálculo luminotécnico (EN 13201-3) com uma distribuição fotométrica genérica de luminária viária LED.</summary>
    public static class Fotometria
    {
        /// Requisitos da classe (EN 13201-2): iluminância média mantida, iluminância mínima (P) ou uniformidade (C).
        public static (double Em, double Emin, double Uo, bool peoes) Classe(string cl) => (cl ?? "P3").Trim().ToUpperInvariant() switch
        {
            "C0" => (50, 0, 0.40, false), "C1" => (30, 0, 0.40, false), "C2" => (20, 0, 0.40, false),
            "C3" => (15, 0, 0.40, false), "C4" => (10, 0, 0.40, false), "C5" => (7.5, 0, 0.40, false),
            "P1" => (15, 3.0, 0, true), "P2" => (10, 2.0, 0, true), "P3" => (7.5, 1.5, 0, true),
            "P4" => (5, 1.0, 0, true), "P5" => (3, 0.6, 0, true), "P6" => (2, 0.4, 0, true),
            _ => (7.5, 1.5, 0, true),
        };

        /// Intensidade relativa (forma da distribuição) para uma direção: (ao longo da via, para a faixa, para trás) em unidades de altura.
        /// Distribuição "asa de morcego" que dá iluminância horizontal ≈ uniforme até γ = 65° (corte total aos 78°, ULOR = 0 %).
        /// Ótica adaptada à via: alcance (tg 65° = 2,14) de 2,14·alonga·H ao longo da via, 2,14·fy·H para a faixa e 2,14·fb·H para trás.
        static double Irel(double ax, double ay, double alonga, double fy, double fb)
        {
            double sx = ax / alonga, sy = ay >= 0 ? ay / fy : ay / fb;
            double g = Math.Atan(Math.Sqrt(sx * sx + sy * sy)) * 180 / Math.PI;
            double cap = 1 / Math.Pow(Math.Cos(65 * Math.PI / 180), 3);
            if (g <= 65) return 1 / Math.Pow(Math.Cos(g * Math.PI / 180), 3);
            if (g >= 78) return 0;
            return cap * (78 - g) / 13;
        }

        static readonly Dictionary<(double, double, double), double> integral = new();

        /// Fator de normalização: ∫ E dA = Φ sobre o plano (todo o fluxo é emitido para baixo).
        static double J(double alonga, double fy, double fb)
        {
            var chave = (Math.Round(alonga, 3), Math.Round(fy, 3), Math.Round(fb, 3));
            lock (integral)
            {
                if (integral.TryGetValue(chave, out var j)) return j;
                double s = 0, h = 0.02;
                for (double x = -12; x <= 12; x += h)
                    for (double y = -12; y <= 12; y += h)
                    {
                        double g = Math.Atan(Math.Sqrt(x * x + y * y)), c3 = Math.Pow(Math.Cos(g), 3);
                        s += Irel(x, y, alonga, fy, fb) * c3 * h * h;
                    }
                integral[chave] = s; return s;
            }
        }

        /// Iluminância horizontal (lux) num ponto, a (dx ao longo da via, dy para a faixa) da luminária, à altura H.
        public static double E(double fluxo, double H, double dx, double dy, double alonga, double fy, double fb)
        {
            double ax = dx / H, ay = dy / H, g = Math.Atan(Math.Sqrt(ax * ax + ay * ay));
            return fluxo / J(alonga, fy, fb) * Irel(ax, ay, alonga, fy, fb) * Math.Pow(Math.Cos(g), 3) / (H * H);
        }

        public class Resultado
        {
            public double S, Emed, Emin, Emax, Uo, Largura; public Luminaria Lum; public bool Cumpre;
            public double PDI, AECI;      // W/(lx·m²), kWh/(m²·ano)
        }

        /// Campo de cálculo entre duas luminárias consecutivas (EN 13201-3): malha com D ≤ 3 m e pelo menos 3 pontos transversais;
        /// contributos das luminárias até 5H. u = 0 no lancil do lado das colunas; faixa em [0, W]; passeios fora.
        public static Resultado Calcular(Luminaria lum, double H, double S, double W, double passeioA, double passeioB, bool peoes, bool alternada,
                                         double afastLancil, double avanco, double mf, double alonga)
        {
            double u0 = peoes ? -passeioA : 0, u1 = peoes ? W + passeioB : W, Wc = u1 - u0;
            int nx = Math.Max(10, (int)Math.Ceiling(S / 3.0)), ny = Math.Max(3, (int)Math.Ceiling(Wc / 1.5));
            double Dx = S / nx, Dy = Wc / ny;
            var lums = new List<(double x, double u, int sentido)>();
            int alcance = (int)Math.Ceiling(5 * H / S) + 1;
            for (int k = -alcance; k <= alcance + 1; k++)
            {
                bool lado2 = alternada && (k % 2 != 0);
                lums.Add((k * S, lado2 ? W + afastLancil - avanco : -afastLancil + avanco, lado2 ? -1 : 1));
            }
            // ótica escolhida para a largura a iluminar: alcance para a faixa até ao limite oposto (+0,5 m) e, para trás, até ao passeio
            double uL = -afastLancil + avanco;
            double fy = Math.Max(0.30, (u1 - uL + 0.5) / (2.14 * H) / (alternada ? 1.6 : 1)), fb = Math.Max(0.12, (uL - u0 + 0.5) / (2.14 * H));
            double soma = 0, mn = double.MaxValue, mx = 0; int n = 0;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    double x = (i + 0.5) * Dx, u = u0 + (j + 0.5) * Dy, e = 0;
                    foreach (var l in lums) e += E(lum.Fluxo_lm, H, x - l.x, (u - l.u) * l.sentido, alonga, fy, fb);
                    e *= mf; soma += e; n++; mn = Math.Min(mn, e); mx = Math.Max(mx, e);
                }
            var r = new Resultado { S = S, Emed = soma / n, Emin = mn, Emax = mx, Lum = lum, Largura = Wc };
            r.Uo = r.Emin / r.Emed;
            r.PDI = lum.Potencia_W / (r.Emed * Wc * S * (alternada ? 1 : 1));
            return r;
        }
    }

    /// <summary>
    /// C3DILUMINACAO: iluminação pública dos arruamentos (eixos "Estrada"): classe EN 13201-2 por via, escolha da luminária
    /// e do espaçamento de menor potência por km que cumpre a classe, implantação das colunas no passeio do lado dos lotes,
    /// circuito de alimentação a partir do quadro de IP, indicadores energéticos (EN 13201-5), planta e quadro.
    /// </summary>
    public class Iluminacao
    {
        public const string LayerPlanta = "C-PLANTA-IP";
        const short CorColuna = 2, CorCabo = 2, CorQuadro = 1;
        public const string Csv = "Iluminacao_calculo.csv";

        class Via { public Alignment Al; public ViaIluminacao Cfg; public Fotometria.Resultado R; public int Lado; public double Offset; public List<(Point3d p, double ang)> Colunas = new(); }

        [CommandMethod("C3DILUMINACAO")]
        public void Rede()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database; var ed = doc.Editor; var civ = CivilApplication.ActiveDocument;
            void Log(string m) => ed.WriteMessage("\n" + m);
            try
            {
                var pasta = Esgotos.PastaDoDesenho(doc);
                var c = CriteriosIluminacao.Carregar(pasta, out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de criterios da iluminacao publica: {cfg}" : $"Criterios lidos de: {cfg}");
                var cv = CriteriosViaria.Carregar(pasta, out _, out _);
                var pt = cv.PerfilTipo ?? new PerfilTipo();
                using var tr = db.TransactionManager.StartTransaction();
                var als = Esgotos.ProcurarColetores(civ, tr, cv.Alinhamento);
                if (als.Count == 0) { Log($"AVISO: sem arruamentos novos (layer EIXO_ESTRADA vazia) - iluminacao publica nao calculada (a das ruas existentes e da entidade gestora)."); return; }
                var lotes = Infra.Lotes(db, tr);
                var alvos = lotes.Select(l => Infra.Centro(l.pol)).ToList();
                if (alvos.Count == 0) alvos = Infra.PontosDe(db, tr, out _, Gas.LayerRamais, Aguas.LayerRamais).Select(p => new Point2d(p.X, p.Y)).ToList();

                var vias = new List<Via>();
                foreach (var al in als.OrderByDescending(a => a.Length))
                {
                    var v = new Via { Al = al, Cfg = c.Vias.FirstOrDefault(x => x.Eixo.Equals(al.Name, StringComparison.OrdinalIgnoreCase)) ?? new ViaIluminacao { Eixo = al.Name, Classe = c.ClassePorDefeito, Altura = c.AlturaPorDefeito } };
                    // lado dos lotes: sinal do afastamento dos lotes (à direita = positivo)
                    double soma = 0;
                    foreach (var p in alvos)
                    {
                        double st = 0, off = 0;
                        try { al.StationOffset(p.X, p.Y, ref st, ref off); } catch { continue; }
                        if (st > al.StartingStation && st < al.EndingStation && Math.Abs(off) < 60) soma += Math.Sign(off);
                    }
                    v.Lado = soma >= 0 ? 1 : -1;
                    v.Offset = v.Lado * (pt.LarguraFaixa / 2 + c.AfastLancil);
                    vias.Add(v);
                }

                // dimensionamento por via
                foreach (var v in vias) v.R = Dimensionar(v.Cfg, c, pt, Log, v.Al.Name);

                // colunas: impostas (layer) ou implantadas ao longo do eixo, a evitar as das vias já tratadas
                var impostas = Aguas.Pontos(db, tr, c.LayerColunas);
                var todas = new List<Point3d>();
                foreach (var v in vias)
                {
                    if (impostas.Count > 0)
                    {
                        foreach (var p in impostas)
                        {
                            double st = 0, off = 0;
                            try { v.Al.StationOffset(p.X, p.Y, ref st, ref off); } catch { continue; }
                            if (st >= v.Al.StartingStation && st <= v.Al.EndingStation && Math.Abs(off) < pt.LarguraFaixa / 2 + 4 && !todas.Any(q => q.DistanceTo(p) < 0.5))
                            { v.Colunas.Add((p, Angulo(v.Al, st) + (off > 0 ? Math.PI / 2 : -Math.PI / 2))); todas.Add(p); }
                        }
                        continue;
                    }
                    double L = v.Al.Length; int n = Math.Max(1, (int)Math.Ceiling(L / v.R.S - 1e-6));
                    double s = L / n;
                    for (int k = 0; k <= n; k++)
                    {
                        double km = v.Al.StartingStation + Math.Min(L, k * s);
                        int lado = v.Cfg.Disposicao.StartsWith("Bi", StringComparison.OrdinalIgnoreCase) && k % 2 == 1 ? -v.Lado : v.Lado;
                        double x = 0, y = 0;
                        v.Al.PointLocation(km, lado * (pt.LarguraFaixa / 2 + c.AfastLancil), ref x, ref y);
                        var p = new Point3d(x, y, 0);
                        if (todas.Any(q => q.DistanceTo(p) < 0.6 * v.R.S)) continue;
                        v.Colunas.Add((p, Angulo(v.Al, km) - lado * Math.PI / 2 + Math.PI)); todas.Add(p);
                    }
                }

                // circuito: quadro de IP junto à origem da rede elétrica (ou ao início da via principal); árvore pelo vizinho mais próximo
                var ce = CriteriosEletricidade.Carregar(pasta, out _, out _);
                var ee = Esgotos.ProcurarColetores(civ, tr, ce.Alinhamento);
                Point3d qip;
                if (ee.Count > 0) { var a0 = ee.OrderByDescending(a => a.Length).First(); qip = Esgotos.PontoEm(a0, ce.LigacaoNoFim ? a0.EndingStation : a0.StartingStation); }
                else { double x = 0, y = 0; vias[0].Al.PointLocation(vias[0].Al.StartingStation, vias[0].Offset, ref x, ref y); qip = new Point3d(x, y, 0); }
                var circ = Circuito(qip, vias, c, out var quedaMax, out var Ltotal, Log);

                var estilo = Apresentacao.GarantirEstiloTexto(db, tr);
                var caminhos = vias.Select(v => Enumerable.Range(0, 41).Select(i => { var q = Esgotos.PontoEm(v.Al, v.Al.StartingStation + v.Al.Length * i / 40); return new Point2d(q.X, q.Y); }).ToList()).ToList();
                Infra.FaixasAtuais = PlantaFaixas.Faixas(c.Formato, c.EscalaPlanta, caminhos);
                try { Desenhar(db, tr, vias, circ, qip, c, estilo, Log); } finally { Infra.FaixasAtuais = null; }
                PlantaFaixas.Gerar(db, tr, "PL_Iluminacao", c.Formato, c.Legenda, c.EscalaPlanta, caminhos, Simbologia(c), PlantaFaixas.OcultasExceto(LayerPlanta), estilo, Log);
                Relatorio(pasta, vias, circ, c, pt, quedaMax, Ltotal, Log);
                tr.Commit();
                Log("C3DILUMINACAO concluido.\n");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DILUMINACAO: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
        }

        static double Angulo(Alignment al, double km)
        {
            var a = Esgotos.PontoEm(al, Math.Max(al.StartingStation, km - 0.5)); var b = Esgotos.PontoEm(al, Math.Min(al.EndingStation, km + 0.5));
            return Math.Atan2(b.Y - a.Y, b.X - a.X);
        }

        /// Luminária e espaçamento de menor potência por quilómetro que cumprem a classe.
        static Fotometria.Resultado Dimensionar(ViaIluminacao v, CriteriosIluminacao c, PerfilTipo pt, Action<string> log, string nome)
        {
            var (Em, Emin, Uo, peoes) = Fotometria.Classe(v.Classe);
            bool alt = v.Disposicao.StartsWith("Bi", StringComparison.OrdinalIgnoreCase);
            Fotometria.Resultado melhor = null; double wkm = double.MaxValue;
            foreach (var lum in c.Luminarias.OrderBy(l => l.Fluxo_lm))
                for (double S = Math.Floor(2 * Math.Min(c.EspMax, c.RelacaoEspAltura * v.Altura)) / 2; S >= c.EspMin - 1e-9; S -= 0.5)
                {
                    var r = Fotometria.Calcular(lum, v.Altura, S, pt.LarguraFaixa, pt.PasseioEsquerdo, pt.PasseioDireito, peoes, alt, c.AfastLancil, c.Avanco, c.FatorManutencao, c.Alongamento);
                    // EN 13201-2: valor médio mínimo, sem exceder 1,5 vezes o da classe (nota da norma); P: Emin; C: Uo
                    r.Cumpre = r.Emed >= Em && r.Emed <= 1.5 * Em && (peoes ? r.Emin >= Emin : r.Uo >= Uo);
                    if (!r.Cumpre) continue;
                    double w = lum.Potencia_W * 1000 / S;
                    if (w < wkm - 1e-6) { wkm = w; melhor = r; }
                    break;                  // para esta luminária, o maior espaçamento que cumpre
                }
            if (melhor == null)
            {
                // nenhuma combinação cumpre: a mais próxima (maior luminária, menor espaçamento)
                var lum = c.Luminarias.OrderByDescending(l => l.Fluxo_lm).First();
                melhor = Fotometria.Calcular(lum, v.Altura, c.EspMin, pt.LarguraFaixa, pt.PasseioEsquerdo, pt.PasseioDireito, peoes, alt, c.AfastLancil, c.Avanco, c.FatorManutencao, c.Alongamento);
                log($"AVISO: {nome}: nenhuma luminaria/espacamento cumpre a classe {v.Classe} - rever altura ou luminarias.");
            }
            double hEf = c.HorasAno * (1 - c.Regulacao_pct / 100.0 * 6.0 / 11.2);
            melhor.AECI = melhor.Lum.Potencia_W * hEf / 1000 / (melhor.Largura * melhor.S);
            log($"IP {nome}: classe {v.Classe}, {melhor.Lum} a {v.Altura:F1} m, espacamento {melhor.S:F1} m: Emed {melhor.Emed:F1} lx, Emin {melhor.Emin:F1} lx, Uo {melhor.Uo:F2}; PDI {melhor.PDI:F3} W/(lx.m2), AECI {melhor.AECI:F2} kWh/(m2.ano).");
            return melhor;
        }

        public class Troco { public string Nome; public Point3d De, Para; public double L, P_W, I_A, Queda, QuedaAc; public int Colunas; public string ColunaFim; }

        /// Árvore do circuito: cada coluna liga-se à coluna já ligada mais próxima (a começar no quadro).
        static List<Troco> Circuito(Point3d qip, List<Via> vias, CriteriosIluminacao c, out double quedaMax, out double Ltot, Action<string> log)
        {
            var col = vias.SelectMany(v => v.Colunas.Select(x => (p: x.p, P: v.R.Lum.Potencia_W))).ToList();
            var ligados = new List<int>(); var pai = new int[col.Count]; var distPai = new double[col.Count];
            var resta = Enumerable.Range(0, col.Count).ToList();
            while (resta.Count > 0)
            {
                int best = -1, bp = -1; double bd = double.MaxValue;
                foreach (var i in resta)
                {
                    double d0 = col[i].p.DistanceTo(qip);
                    if (ligados.Count == 0 && d0 < bd) { bd = d0; best = i; bp = -1; }
                    foreach (var j in ligados) { double d = col[i].p.DistanceTo(col[j].p); if (d < bd) { bd = d; best = i; bp = j; } }
                }
                pai[best] = bp; distPai[best] = bd; ligados.Add(best); resta.Remove(best);
            }
            var cabo = new CriteriosEletricidade().Cabos.FirstOrDefault(x => x.Designacao == c.Cabo) ?? new Cabo { Designacao = c.Cabo, Seccao = 16, R = 2.29, X = 0.09, Iz = 75 };
            var ce = new CriteriosEletricidade { CosPhi = 0.95 };
            // potência a jusante de cada coluna
            var Pj = new double[col.Count]; var nj = new int[col.Count];
            for (int q = ligados.Count - 1; q >= 0; q--)
            {
                int i = ligados[q]; Pj[i] += col[i].P; nj[i] += 1;
                if (pai[i] >= 0) { Pj[pai[i]] += Pj[i]; nj[pai[i]] += nj[i]; }
            }
            var res = new List<Troco>(); var qAc = new double[col.Count];
            int k = 0;
            foreach (var i in ligados)
            {
                double L = distPai[i] * 1.05 + 2;       // percurso ao longo da vala + subida na coluna
                double I = Pj[i] / (Math.Sqrt(3) * 400 * 0.95);
                double q = Eletricidade.Queda(ce, cabo, I, L);
                qAc[i] = (pai[i] >= 0 ? qAc[pai[i]] : 0) + q;
                res.Add(new Troco { Nome = $"I{++k}", De = pai[i] >= 0 ? col[pai[i]].p : qip, Para = col[i].p, L = L, P_W = Pj[i], I_A = I, Queda = q, QuedaAc = qAc[i], Colunas = nj[i], ColunaFim = $"C{ligados.IndexOf(i) + 1}" });
            }
            quedaMax = res.Count > 0 ? res.Max(t => t.QuedaAc) : 0; Ltot = res.Sum(t => t.L);
            log($"Circuito de IP: {col.Count} colunas, {Ltot:F0} m de {c.Cabo}, potencia {col.Sum(x => x.P):F0} W, queda de tensao maxima {quedaMax:F2} % (limite {c.QuedaMax_pct:F1} %).");
            if (quedaMax > c.QuedaMax_pct) log("AVISO: queda de tensao no circuito de IP acima do limite - dividir em mais circuitos ou aumentar a seccao.");
            return res;
        }

        static void Desenhar(Database db, Transaction tr, List<Via> vias, List<Troco> circ, Point3d qip, CriteriosIluminacao c, ObjectId estilo, Action<string> log)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            Folhas.LimparLayer(db, tr, LayerPlanta, CorColuna);
            double P = c.EscalaPlanta / 1000.0;
            var tipo = Folhas.Tracejado(db, tr);
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = LayerPlanta, Tracejado = tipo, LtEscala = Folhas.EscalaTracejado(tr, tipo, P) };
            var ocupadas = new List<Extents2d>();
            foreach (var t in circ) d.Linha(t.De.X, t.De.Y, t.Para.X, t.Para.Y, CorCabo, LineWeight.LineWeight035, tracejado: true);
            int k = 0;
            foreach (var v in vias)
                foreach (var (p, ang) in v.Colunas)
                {
                    k++;
                    d.HachuraEscala(Infra.Circulo(p.X, p.Y, 0.20).ToList(), CorColuna, "SOLID", 1);
                    d.Polilinha(Infra.Circulo(p.X, p.Y, 0.35).Append(Infra.Circulo(p.X, p.Y, 0.35).First()), CorColuna, LineWeight.LineWeight025);
                    // braço e luminária (para o lado da faixa)
                    double bx = p.X + Math.Cos(ang) * c.Avanco * 2, by = p.Y + Math.Sin(ang) * c.Avanco * 2;
                    d.Linha(p.X, p.Y, bx, by, CorColuna, LineWeight.LineWeight035);
                    d.HachuraEscala(Infra.Ret(bx, by, ang, 0.6, 0.25), CorColuna, "SOLID", 1);
                    Infra.Etiqueta(d, p.X, p.Y, 1, new[] { $"C{k}", $"{v.R.Lum.Potencia_W:0} W – {v.Cfg.Altura:0} m" }, new short[] { CorColuna, Folhas.CorTexto }, P, ocupadas, ang + Math.PI / 2);
                }
            d.HachuraEscala(Infra.Ret(qip.X, qip.Y, 0, 1.0, 0.5), CorQuadro, "SOLID", 1);
            Infra.Etiqueta(d, qip.X, qip.Y, -1, new[] { "QIP – quadro de iluminação pública", "(junto ao PT / ligação da rede BT)" }, new short[] { CorQuadro, Folhas.CorTexto }, P, ocupadas, circ.Count > 0 ? Math.Atan2(circ[0].Para.Y - circ[0].De.Y, circ[0].Para.X - circ[0].De.X) : 0);
            // uma etiqueta do cabo por via (no troço mais comprido)
            foreach (var t in circ.OrderByDescending(x => x.L).Take(Math.Max(1, vias.Count)))
                Infra.Etiqueta(d, (t.De.X + t.Para.X) / 2, (t.De.Y + t.Para.Y) / 2, -1, new[] { $"{c.Cabo} mm²", "em tubo PEAD Ø90" }, new short[] { Folhas.CorTexto, 6 }, P, ocupadas, Math.Atan2(t.Para.Y - t.De.Y, t.Para.X - t.De.X));
            log($"Planta de IP na layer {LayerPlanta}: {k} colunas, {circ.Count} trocos de circuito.");
        }

        static List<EntradaLegenda> Simbologia(CriteriosIluminacao c) => new()
        {
            new() { Texto = "Coluna de iluminação pública com luminária LED (potência e altura indicadas)", Amostra = (d, x, y, w) => { d.HachuraEscala(Infra.Circulo(x + 3, y, 1.0).ToList(), CorColuna, "SOLID", 1); d.Linha(x + 3, y, x + 9, y, CorColuna, LineWeight.LineWeight035); d.HachuraEscala(Infra.Ret(x + 10, y, 0, 3, 1.2), CorColuna, "SOLID", 1); } },
            new() { Texto = $"Circuito de iluminação pública ({c.Cabo}), enterrado em tubo PEAD Ø90", Amostra = (d, x, y, w) => d.Linha(x, y, x + w, y, CorCabo, LineWeight.LineWeight035, true) },
            new() { Texto = "Quadro de iluminação pública (QIP), com proteção, contagem e comando por relógio astronómico", Amostra = (d, x, y, w) => d.HachuraEscala(Infra.Ret(x + w / 2, y, 0, 5, 2.5), CorQuadro, "SOLID", 1) },
        };

        static void Relatorio(string pasta, List<Via> vias, List<Troco> circ, CriteriosIluminacao c, PerfilTipo pt, double quedaMax, double Ltot, Action<string> log)
        {
            try
            {
                var ci = CultureInfo.GetCultureInfo("pt-PT");
                var sb = new StringBuilder("Via;Classe;Em req (lx);Emin req (lx);Uo req;Altura (m);Disposicao;Fluxo (lm);Potencia (W);Espacamento (m);Largura calculo (m);Emed (lx);Emin (lx);Emax (lx);Uo obtido;PDI (W/lx.m2);AECI (kWh/m2.ano);Colunas;Cumpre\n");
                foreach (var v in vias)
                {
                    var (Em, Emin, Uo, _) = Fotometria.Classe(v.Cfg.Classe);
                    var r = v.R;
                    sb.AppendLine(string.Join(";", v.Al.Name, v.Cfg.Classe, Em.ToString("F1", ci), Emin.ToString("F1", ci), Uo.ToString("F2", ci), v.Cfg.Altura.ToString("F1", ci), v.Cfg.Disposicao,
                        r.Lum.Fluxo_lm.ToString("F0", ci), r.Lum.Potencia_W.ToString("F0", ci), r.S.ToString("F1", ci), r.Largura.ToString("F2", ci), r.Emed.ToString("F2", ci), r.Emin.ToString("F2", ci), r.Emax.ToString("F2", ci),
                        r.Uo.ToString("F2", ci), r.PDI.ToString("F4", ci), r.AECI.ToString("F2", ci), v.Colunas.Count, r.Cumpre ? "Sim" : "Nao"));
                }
                sb.AppendLine().AppendLine("Troco;Ate;L (m);Colunas a jusante;P (W);I (A);Queda (%);Queda acumulada (%)");
                foreach (var t in circ) sb.AppendLine(string.Join(";", t.Nome, t.ColunaFim, t.L.ToString("F1", ci), t.Colunas, t.P_W.ToString("F0", ci), t.I_A.ToString("F2", ci), t.Queda.ToString("F3", ci), t.QuedaAc.ToString("F3", ci)));
                sb.AppendLine().AppendLine("Parametro;Valor");
                sb.AppendLine($"Cabo;{c.Cabo}").AppendLine($"Comprimento do circuito (m);{Ltot.ToString("F1", ci)}").AppendLine($"Queda maxima (%);{quedaMax.ToString("F3", ci)}")
                  .AppendLine($"Fator de manutencao;{c.FatorManutencao.ToString("F2", ci)}").AppendLine($"Temperatura de cor (K);{c.TemperaturaCor:F0}")
                  .AppendLine($"Horas por ano;{c.HorasAno:F0}").AppendLine($"Regulacao (%);{c.Regulacao_pct:F0}").AppendLine($"Largura da faixa (m);{pt.LarguraFaixa.ToString("F2", ci)}");
                sb.AppendLine().AppendLine("Coluna;Via;X;Y");
                int kc = 0;
                foreach (var v in vias) foreach (var (p, _) in v.Colunas) sb.AppendLine($"C{++kc};{v.Al.Name};{p.X.ToString("F2", ci)};{p.Y.ToString("F2", ci)}");
                var f = Path.Combine(pasta, Csv);
                File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
                log($"Tabela gravada em: {f}");
            }
            catch (System.Exception ex) { log($"AVISO: CSV nao gravado ({ex.Message})"); }
        }
    }
}
