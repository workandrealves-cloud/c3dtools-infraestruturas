using System;
using System.Collections.Generic;
using System.Linq;

namespace C3DTools
{
    public class No
    {
        public string Nome; public double Km, X, Y, Terreno, Rasante, SoleiraSaida, Queda;
        // afluências de coletores que ligam nesta caixa (somadas aos troços a jusante)
        public double PopExtraIni, PopExtraHor, QExtra;                 // hab, hab, l/s
        public double SoleiraMaxSaida = double.PositiveInfinity;         // a saída não pode ficar acima da chegada do afluente
        public double GeratrizMaxSaida = double.PositiveInfinity;        // concordância pela geratriz superior com o afluente
        public double DIntMinSaida;                                      // o coletor de saída não é menor do que o afluente
        public double TempoChegada;                                      // min: maior tempo de concentração dos afluentes à chegada (pluvial)
        public double QMinSaida;                                         // l/s: maior caudal dos afluentes (pluvial: o caudal não diminui para jusante)
    }

    public class Troco
    {
        public string Nome; public No De, Para;
        public double L, SolIni, SolFim, Inc, RecIni, RecFim;
        public DiametroComercial Diam;
        public double PopIni, PopHor, QExtra, QpIni, QpHor;  // hab acumulados, l/s
        public double HdIni, VIni, HdHor, VHor;
        public double IncMaxV;                          // inclinação máx. para V <= VMax
        public double Tc;                               // min: tempo de concentração na secção de montante (pluvial)
        public List<string> Avisos = new();
    }

    /// <summary>Um coletor (um Alignment): caixas de montante para jusante e, se for afluente, a caixa onde liga.</summary>
    public class Coletor
    {
        public string Alinhamento; public int Num;
        public List<No> Nos = new(); public List<Troco> Trocos = new();
        public Coletor Recetor; public No NoRecetor;     // null no coletor principal
        public List<(double s, double terreno, double rasante)> Perfil = new();   // s = distância à 1.ª caixa
        public double DirKm = 1;                         // +1 se o escoamento segue o sentido do Alignment
        public double QuedaChegada;                      // m acima da soleira de saída do recetor
        public double? CotaLigacao; public bool LigacaoImposta; public double QuedaLigacao;   // coletor principal

        public double S(double km) => (km - Nos[0].Km) * DirKm;
        public int Profundidade() => Recetor == null ? 0 : 1 + Recetor.Profundidade();
    }

    /// <summary>Dimensionamento hidráulico e cotas de uma rede gravítica (sem dependências do AutoCAD).</summary>
    public static class Dimensionamento
    {
        /// Caudal de ponta (l/s) para uma população servida (DR 23/95: fp = 1,5 + 60/sqrt(P)) mais caudais concentrados.
        public static double CaudalPonta(CriteriosEsgotos c, double pop, double qExtra, double tc = double.NaN)
        {
            if (c is CriteriosPluvial cp) return cp.Caudal(Math.Max(pop, 0), tc) + qExtra;     // pop = área drenante (m2)
            if (pop <= 0) return qExtra;
            double qmed = pop * c.Capitacao_l_hab_dia * c.FatorAfluencia / 86400.0;
            double fp = 1.5 + 60.0 / Math.Sqrt(pop);
            return fp * qmed + c.FatorInfiltracao * qmed + qExtra;
        }

        static double Comprimento(List<No> nos)
        {
            double s = 0;
            for (int i = 0; i < nos.Count - 1; i++) s += Math.Sqrt(Math.Pow(nos[i + 1].X - nos[i].X, 2) + Math.Pow(nos[i + 1].Y - nos[i].Y, 2));
            return s;
        }

        /// Rede ramificada: a população distribui-se por todo o comprimento; os afluentes são calculados
        /// primeiro e entregam população, caudal e cota de chegada à caixa do coletor recetor.
        public static void CalcularRede(List<Coletor> cols, CriteriosEsgotos c)
        {
            double total = cols.Sum(k => Comprimento(k.Nos));
            double densIni = total > 0 ? c.PopulacaoInicio / total : 0, densHor = total > 0 ? c.PopulacaoHorizonte / total : 0;

            foreach (var k in cols.Where(k => k.Recetor == null)) k.Nos[0].QExtra += c.CaudalMontante_l_s;
            foreach (var k in cols.OrderByDescending(k => k.Profundidade()))
            {
                k.Trocos = Calcular(k.Nos, c, densIni, densHor, $"C{k.Num}.");
                if (k.Recetor == null || k.Trocos.Count == 0) continue;
                var ult = k.Trocos.Last();
                k.NoRecetor.PopExtraIni += ult.PopIni;
                k.NoRecetor.PopExtraHor += ult.PopHor;
                k.NoRecetor.QExtra += ult.QExtra;
                k.NoRecetor.SoleiraMaxSaida = Math.Min(k.NoRecetor.SoleiraMaxSaida, ult.SolFim);
                k.NoRecetor.GeratrizMaxSaida = Math.Min(k.NoRecetor.GeratrizMaxSaida, ult.SolFim + ult.Diam.DInt);
                k.NoRecetor.DIntMinSaida = Math.Max(k.NoRecetor.DIntMinSaida, ult.Diam.DInt);
                k.NoRecetor.TempoChegada = Math.Max(k.NoRecetor.TempoChegada, ult.Tc + TempoPercurso(ult, c));
                k.NoRecetor.QMinSaida = Math.Max(k.NoRecetor.QMinSaida, ult.QpHor);
            }
            // afluente que chega acima da soleira de saída do recetor: queda na caixa de ligação
            foreach (var k in cols.Where(k => k.Recetor != null && k.Trocos.Count > 0))
            {
                var ult = k.Trocos.Last();
                k.QuedaChegada = Math.Max(0, ult.SolFim - k.NoRecetor.SoleiraSaida);
                if (k.QuedaChegada > c.QuedaGuiadaAcimaDe)
                    ult.Avisos.Add($"chega {k.QuedaChegada:F2}m acima da soleira de {k.NoRecetor.Nome} (queda guiada)");
            }
        }

        /// Coletor isolado (população toda no coletor).
        public static List<Troco> Calcular(List<No> nos, CriteriosEsgotos c)
        {
            double L = Comprimento(nos);
            nos[0].QExtra += c.CaudalMontante_l_s;
            return Calcular(nos, c, L > 0 ? c.PopulacaoInicio / L : 0, L > 0 ? c.PopulacaoHorizonte / L : 0, "C");
        }

        /// nos: ordenados de montante para jusante, com X, Y, Terreno e Rasante preenchidos.
        public static List<Troco> Calcular(List<No> nos, CriteriosEsgotos c, double densIni, double densHor, string prefixo)
        {
            foreach (var n in nos) if (n.Rasante == 0) n.Rasante = n.Terreno;
            var trocos = new List<Troco>();
            for (int i = 0; i < nos.Count - 1; i++)
            {
                var a = nos[i]; var b = nos[i + 1];
                trocos.Add(new Troco
                {
                    Nome = $"{prefixo}{i + 1}", De = a, Para = b,
                    L = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)),
                });
            }
            if (trocos.Count == 0) return trocos;

            // pluvial com tempo de percurso: o caudal de cada troço depende do tempo de concentração, que depende das
            // velocidades; começa-se com tc = tempo de entrada (caudais por excesso) e repete-se com as velocidades obtidas
            // (cada troço depende só dos de montante: o troço k fica exato ao fim de k rodadas, daí o limite)
            var cp = c as CriteriosPluvial;
            bool comPercurso = cp != null && cp.SomarTempoPercurso;
            for (int rodada = 0; rodada < (comPercurso ? trocos.Count + 2 : 1); rodada++)
            {
                var tcAnt = trocos.Select(t => t.Tc).ToList();
                Rodada(trocos, nos, c, densIni, densHor, rodada > 0 && comPercurso);
                if (!comPercurso || (rodada > 0 && trocos.Select((t, i) => Math.Abs(t.Tc - tcAnt[i])).Max() < 0.05)) break;
            }
            return trocos;
        }

        /// Tempo de percurso (min) no troço, à velocidade do caudal de cálculo (mínimo 0,3 m/s para não exagerar o tempo nos troços quase vazios).
        static double TempoPercurso(Troco t, CriteriosEsgotos c) =>
            c is CriteriosPluvial cp && cp.SomarTempoPercurso ? t.L / Math.Max(t.VHor, 0.3) / 60.0 : 0;

        /// Caudais, diâmetros e cotas de um coletor; 'percurso' = tempo de concentração com as velocidades da rodada anterior.
        static void Rodada(List<Troco> trocos, List<No> nos, CriteriosEsgotos c, double densIni, double densHor, bool percurso)
        {
            var cp = c as CriteriosPluvial;
            double te = cp?.TempoEntrada_min ?? 0;
            var diams = c.Diametros.OrderBy(d => d.DInt).ToList();
            // 1. caudais: população distribuída pelo comprimento + afluentes que entram nas caixas
            double popI = 0, popH = 0, qx = 0, tc = te;
            for (int k = 0; k < trocos.Count; k++)
            {
                var t = trocos[k];
                popI += t.De.PopExtraIni + densIni * t.L;
                popH += t.De.PopExtraHor + densHor * t.L;
                qx += t.De.QExtra;
                // tc na secção de montante do troço: o maior entre o caminho pelo próprio coletor e a chegada dos afluentes
                if (percurso && k > 0) tc = trocos[k - 1].Tc + TempoPercurso(trocos[k - 1], c);
                tc = Math.Max(Math.Max(tc, te), percurso ? t.De.TempoChegada : 0);
                t.Tc = cp != null ? (percurso ? tc : te) : 0;
                t.PopIni = popI; t.PopHor = popH; t.QExtra = qx;
                t.QpIni = CaudalPonta(c, popI, qx, cp != null ? t.Tc : double.NaN);
                t.QpHor = CaudalPonta(c, popH, qx, cp != null ? t.Tc : double.NaN);
                if (cp != null)
                {
                    // com tc maior a jusante (afluente lento) C·I·A pode baixar: o caudal nunca é inferior ao que chega à caixa
                    double qMin = Math.Max(k > 0 ? trocos[k - 1].QpHor : 0, t.De.QMinSaida);
                    t.QpHor = Math.Max(t.QpHor, qMin);
                    t.QpIni = Math.Max(t.QpIni, Math.Max(k > 0 ? trocos[k - 1].QpIni : 0, t.De.QMinSaida));
                }
            }

            // 2. diâmetro: o menor que cumpre h/D máx. à inclinação que o terreno permite (entre a mínima e a
            // máxima); nunca diminui para jusante. Se, já com as cotas, um troço exceder h/D máx., o seu
            // diâmetro passa ao seguinte e repete-se o cálculo das cotas.
            static double DExt(Troco t) => t.Diam.DN / 1000.0;
            // recobrimento mínimo sobre o extradorso e profundidade mínima da soleira nas caixas
            double SoleiraMax(No n, Troco t) => Math.Min(n.Rasante - c.RecobrimentoMin - DExt(t), n.Rasante - c.ProfundidadeMin);
            var minIdx = new Dictionary<Troco, int>();
            for (int volta = 0; volta < 8; volta++)
            {
                int idx = 0;
                foreach (var t in trocos)
                {
                    double iRef = Math.Min(Math.Max((t.De.Rasante - t.Para.Rasante) / t.L, c.InclinacaoMin), c.InclinacaoMax);
                    if (minIdx.TryGetValue(t, out var m0)) idx = Math.Max(idx, m0);
                    // a jusante de uma ligação o diâmetro não é inferior ao do afluente (o diâmetro nunca diminui)
                    while (idx < diams.Count - 1 && diams[idx].DInt < t.De.DIntMinSaida - 1e-9) idx++;
                    while (idx < diams.Count - 1 &&
                           Hidraulica.Escoamento(diams[idx].DInt, iRef, c.Ks, t.QpHor / 1000).hD > c.AlturaMaxRelativa)
                        idx++;
                    t.Diam = diams[idx];
                }

                // 3. cotas de soleira de montante para jusante
                foreach (var n in nos) n.Queda = 0;
                nos[0].SoleiraSaida = Math.Min(Math.Min(SoleiraMax(nos[0], trocos[0]), nos[0].SoleiraMaxSaida), nos[0].GeratrizMaxSaida - trocos[0].Diam.DInt);
                for (int k = 0; k < trocos.Count; k++)
                {
                    var t = trocos[k];
                    // concordância pela geratriz superior quando o diâmetro aumenta
                    double ini = t.De.SoleiraSaida;
                    if (k > 0 && t.Diam.DInt > trocos[k - 1].Diam.DInt) ini -= t.Diam.DInt - trocos[k - 1].Diam.DInt;
                    ini = Math.Min(Math.Min(ini, SoleiraMax(t.De, t)), Math.Min(t.De.SoleiraMaxSaida, t.De.GeratrizMaxSaida - t.Diam.DInt));
                    t.SolIni = ini;
                    // a saída da caixa fica abaixo da chegada (afluente mais baixo ou concordância): degrau na caixa
                    t.De.SoleiraSaida = ini;
                    if (k > 0)
                    {
                        double degrau = trocos[k - 1].SolFim - ini - Math.Max(0, t.Diam.DInt - trocos[k - 1].Diam.DInt);
                        t.De.Queda = degrau > 0.005 ? degrau : 0;
                    }

                    t.IncMaxV = Hidraulica.InclinacaoMaxPorVelocidade(t.Diam.DInt, c.Ks, t.QpHor / 1000, c.VMax, c.InclinacaoMin, c.InclinacaoMax);
                    double fim = Math.Min(ini - c.InclinacaoMin * t.L, SoleiraMax(t.Para, t)); // segue o terreno
                    if ((ini - fim) / t.L > t.IncMaxV)
                    {
                        // terreno mais inclinado do que o admissível: o coletor sai mais baixo da caixa de
                        // montante (caixa com queda) para chegar a jusante com a profundidade mínima
                        double ini2 = fim + t.IncMaxV * t.L;
                        if (k > 0) t.De.Queda += ini - ini2;
                        ini = ini2;
                        t.SolIni = ini;
                        t.De.SoleiraSaida = ini;
                    }
                    t.SolFim = fim;
                    t.Para.SoleiraSaida = fim;
                    Verificar(t, c);
                }
                var cheios = trocos.Where(t => t.HdHor > c.AlturaMaxRelativa + 0.005 && diams.IndexOf(t.Diam) < diams.Count - 1).ToList();
                if (cheios.Count == 0) break;
                foreach (var t in cheios) minIdx[t] = diams.IndexOf(t.Diam) + 1;
            }
        }

        /// Inclinação, recobrimentos, escoamento e avisos de um troço com as cotas já definidas.
        static void Verificar(Troco t, CriteriosEsgotos c)
        {
            double dext = t.Diam.DN / 1000.0;
            t.Avisos.Clear();
            t.Inc = (t.SolIni - t.SolFim) / t.L;
            t.RecIni = t.De.Rasante - (t.SolIni + dext);
            t.RecFim = t.Para.Rasante - (t.SolFim + dext);
            (t.HdIni, t.VIni) = Hidraulica.Escoamento(t.Diam.DInt, t.Inc, c.Ks, t.QpIni / 1000);
            (t.HdHor, t.VHor) = Hidraulica.Escoamento(t.Diam.DInt, t.Inc, c.Ks, t.QpHor / 1000);

            if (t.L > c.DistMaxCaixas + 0.01) t.Avisos.Add($"L>{c.DistMaxCaixas:F0}m");
            if (t.Inc < c.InclinacaoMin - 1e-6) t.Avisos.Add("i<min");
            if (t.Inc > c.InclinacaoMax + 1e-6) t.Avisos.Add("i>max");
            if (t.RecIni < c.RecobrimentoMin - 0.005 || t.RecFim < c.RecobrimentoMin - 0.005) t.Avisos.Add("recobr.<min");
            if (Math.Max(t.RecIni, t.RecFim) + dext > c.ProfundidadeAviso) t.Avisos.Add($"prof.>{c.ProfundidadeAviso:F1}m");
            if (t.VHor > c.VMax + 0.005) t.Avisos.Add($"V>{c.VMax:F1}m/s");
            if (t.HdHor > c.AlturaMaxRelativa + 0.005) t.Avisos.Add($"h/D>{c.AlturaMaxRelativa:F2}");
            if (t.VIni < c.VMinAutolimpeza) t.Avisos.Add($"V ini<{c.VMinAutolimpeza:F1}m/s (autolimpeza)");
            if (t.De.Queda > c.QuedaGuiadaAcimaDe) t.Avisos.Add($"queda {t.De.Queda:F2}m em {t.De.Nome} (guiada)");
        }

        /// Sobe o coletor de jusante para montante para que a chegada à caixa final não fique abaixo de 'cotaMin'
        /// (cota de ligação imposta ou soleira de saída do recetor), mantendo a inclinação mínima. Devolve a subida máxima.
        static double SubirAte(Coletor k, double cotaMin, CriteriosEsgotos c)
        {
            double subida = 0, alvo = cotaMin;
            for (int j = k.Trocos.Count - 1; j >= 0; j--)
            {
                var t = k.Trocos[j];
                double fim = Math.Max(t.SolFim, alvo);
                double ini = Math.Max(t.SolIni, fim + c.InclinacaoMin * t.L);
                subida = Math.Max(subida, Math.Max(fim - t.SolFim, ini - t.SolIni));
                t.SolFim = fim; t.SolIni = ini;
                // a chegada do troço de montante não pode ficar abaixo desta saída (mais a concordância pela geratriz
                // quando o diâmetro aumenta, como no cálculo inicial)
                alvo = ini + (j > 0 ? Math.Max(0, t.Diam.DInt - k.Trocos[j - 1].Diam.DInt) : 0);
            }
            // atualizar caixas (soleira de saída e quedas) e verificações
            for (int j = 0; j < k.Trocos.Count; j++)
            {
                var t = k.Trocos[j];
                t.De.SoleiraSaida = t.SolIni;
                // como no cálculo inicial: a concordância pela geratriz (aumento de diâmetro) não é queda
                double degrau = j > 0 ? k.Trocos[j - 1].SolFim - t.SolIni - Math.Max(0, t.Diam.DInt - k.Trocos[j - 1].Diam.DInt) : 0;
                t.De.Queda = degrau > 0.005 ? degrau : 0;
            }
            if (k.Trocos.Count > 0 && k.Recetor == null) k.Nos.Last().SoleiraSaida = k.Trocos.Last().SolFim;
            foreach (var t in k.Trocos) Verificar(t, c);
            return subida;
        }

        /// Ligação à rede pública: cota imposta (sobe a rede se necessário) ou proposta (a do cálculo).
        public static void AplicarLigacao(List<Coletor> cols, CriteriosEsgotos c, Action<string> log)
        {
            var principal = cols.FirstOrDefault(k => k.Recetor == null && k.Trocos.Count > 0);
            if (principal == null) return;
            var ult = principal.Trocos.Last();
            if (c.CotaLigacao is not double cl)
            {
                principal.CotaLigacao = ult.SolFim; principal.LigacaoImposta = false;
                log($"Ligacao a rede publica em {ult.Para.Nome}: cota de soleira PROPOSTA {ult.SolFim:F2} (sem cota imposta no ficheiro de criterios)");
                return;
            }
            principal.CotaLigacao = cl; principal.LigacaoImposta = true;
            if (ult.SolFim >= cl)
            {
                principal.QuedaLigacao = ult.SolFim - cl;
                log($"Ligacao em {ult.Para.Nome}: cota imposta {cl:F2}; a rede chega a {ult.SolFim:F2} (queda {principal.QuedaLigacao:F2} m na ligacao)");
                return;
            }
            // subir a rede só até onde o recobrimento mínimo o permite: se a cota imposta fica acima disso, a ligação
            // gravítica é impossível (a rede ficaria acima do terreno) e prevê-se uma estação elevatória
            double folga = principal.Trocos.Min(t => Math.Min(t.RecIni - c.RecobrimentoMin, t.RecFim - c.RecobrimentoMin));
            if (cl - ult.SolFim > folga + 0.05)
            {
                principal.QuedaLigacao = ult.SolFim - cl;
                log($"ATENCAO: ligacao gravitica impossivel em {ult.Para.Nome}: a cota imposta {cl:F2} fica {cl - ult.SolFim:F2} m acima da chegada da rede ({ult.SolFim:F2}) e a rede so pode subir {Math.Max(0, folga):F2} m sem perder o recobrimento minimo. " +
                    $"Prever estacao elevatoria junto de {ult.Para.Nome} (altura geometrica ~{cl - ult.SolFim + 1.0:F1} m) ou outro ponto de ligacao - confirmar com a entidade gestora.");
                return;
            }
            double sub = SubirAte(principal, cl, c);
            log($"Ligacao em {ult.Para.Nome}: cota imposta {cl:F2} acima do calculado - rede subida ate {sub:F2} m, de jusante para montante");
            // afluentes que passariam a chegar abaixo da saída do recetor também sobem
            foreach (var k in cols.Where(k => k.Recetor != null).OrderBy(k => k.Num))
            {
                double s = k.Trocos.Count > 0 && k.Trocos.Last().SolFim < k.NoRecetor.SoleiraSaida ? SubirAte(k, k.NoRecetor.SoleiraSaida, c) : 0;
                if (s > 0.005) log($"Coletor {k.Num} subido ate {s:F2} m para ligar em {k.NoRecetor.Nome}");
                if (k.Trocos.Count > 0) k.QuedaChegada = Math.Max(0, k.Trocos.Last().SolFim - k.NoRecetor.SoleiraSaida);
            }
            var maus = cols.SelectMany(k => k.Trocos).Where(t => t.Avisos.Contains("recobr.<min")).Select(t => t.Nome).ToList();
            if (maus.Count > 0)
                log($"ATENCAO: a cota de ligacao imposta deixa recobrimento insuficiente em {string.Join(", ", maus)} - rever com a entidade gestora (ou prever protecao/elevacao).");
        }
    }
}
