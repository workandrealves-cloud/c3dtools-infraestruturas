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
    /// C3DELETRICIDADE: rede de distribuição de energia elétrica em baixa tensão (400/230 V), subterrânea, ao longo dos
    /// eixos "Eletricidade" (layer EIXO_ELETRICIDADE), com armários de distribuição e uma portinhola por lote;
    /// dimensionamento por intensidade admissível, proteção por fusíveis gG e queda de tensão; planta em faixas e quadro.
    /// </summary>
    public class Eletricidade
    {
        public const string LayerPlanta = "C-PLANTA-ELETRICIDADE";
        const short CorRede = 30, CorRamal = 30, CorArmario = 1, CorPortinhola = 3;
        public const string Csv = "Eletricidade_calculo.csv";

        [CommandMethod("C3DELETRICIDADE")]
        public void Rede()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database; var ed = doc.Editor; var civ = CivilApplication.ActiveDocument;
            void Log(string m) => ed.WriteMessage("\n" + m);
            try
            {
                var pasta = Esgotos.PastaDoDesenho(doc);
                var c = CriteriosEletricidade.Carregar(pasta, out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de criterios da eletricidade: {cfg}" : $"Criterios lidos de: {cfg}");
                using var tr = db.TransactionManager.StartTransaction();
                var als = Esgotos.ProcurarColetores(civ, tr, c.Alinhamento);
                if (als.Count == 0) { Log($"AVISO: sem eixos '{c.Alinhamento}' (layer EIXO_ELETRICIDADE vazia) - especialidade nao calculada. Se for necessaria, desenha o eixo nessa layer."); return; }
                var pts = Infra.PontosDe(db, tr, out var lay, c.LayerPortinholas, Gas.LayerRamais, Aguas.LayerRamais);
                Log(pts.Count > 0 ? $"Portinholas: {pts.Count} pontos da layer {lay}." : "AVISO: sem pontos de entrega (portinholas) - rede sem cargas.");
                var lotes = Infra.Lotes(db, tr);
                var r = Infra.Construir(als, pts, c.LigacaoNoFim, 40, Log, lotes);
                // fogos de cada portinhola: os do lote (quadro sinótico); lotes sem habitação contam como uma instalação
                var fogosLote = FogosLotes.PorLote(pasta, out var mem);
                if (fogosLote.Count > 0)
                {
                    foreach (var l in r.Ligacoes) l.Fogos = Math.Max(1, FogosLotes.Do(fogosLote, l.Lote, mem));
                    foreach (var g in r.Ligacoes.Where(l => l.Lote != null).GroupBy(l => l.Lote).Where(g => g.Count() > 1))
                    {
                        int f = g.First().Fogos, n = g.Count(), i = 0;
                        foreach (var l in g) { l.Fogos = Math.Max(1, f / n + (i < f % n ? 1 : 0)); i++; }
                    }
                }

                var armarios = Armarios(r, c);
                ptNoCentro = false;
                if (c.PTNoCentroCargas && r.Ligacoes.Count > 0)
                {
                    // com a alimentação no início do eixo, a queda de tensão cumpre? senão, PT no centro de cargas
                    Calcular(r, armarios, c, _ => { });
                    double q0 = r.Ligacoes.Max(l => l.Queda_pct);
                    var centro = q0 > c.QuedaMax_pct ? Infra.CentroCargas(r, l => l.Fogos) : null;
                    if (centro != null && centro != r.Raiz)
                    {
                        Infra.Reenraizar(r, centro);
                        foreach (var n in r.Nos) n.Nome = null;
                        foreach (var l in r.Ligacoes) l.Armario = null;
                        armarios = Armarios(r, c);
                        ptNoCentro = true;
                        Log($"Rede BT: com a alimentacao no inicio do eixo a queda de tensao seria {q0:F1} % (limite {c.QuedaMax_pct:F1} %) - posto de transformacao proposto no centro de cargas da rede ({centro.X:F1}; {centro.Y:F1}); a alimentacao em MT ao PT e a definir com o operador da rede.");
                    }
                }
                Calcular(r, armarios, c, Log);

                var estilo = Apresentacao.GarantirEstiloTexto(db, tr);
                var caminhos = r.Caminhos.Select(cm => cm.Select(n => n.P).ToList()).ToList();
                Infra.FaixasAtuais = PlantaFaixas.Faixas(c.Formato, c.EscalaPlanta, caminhos);
                try { Desenhar(db, tr, r, armarios, c, estilo, Log); } finally { Infra.FaixasAtuais = null; }
                PlantaFaixas.Gerar(db, tr, "PL_Eletricidade", c.Formato, c.Legenda, c.EscalaPlanta, caminhos, Simbologia(c), PlantaFaixas.OcultasExceto(LayerPlanta), estilo, Log);
                Relatorio(pasta, r, armarios, c, Log);
                tr.Commit();
                Log("C3DELETRICIDADE concluido.\n");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DELETRICIDADE: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
        }

        // ---------------- armários de distribuição ----------------

        /// Agrupa as portinholas consecutivas (pela ordem da rede) em armários de distribuição.
        static bool ptNoCentro;

        static List<NoRede> Armarios(RedeInfra r, CriteriosEletricidade c)
        {
            var arm = new List<NoRede>();
            var grupo = new List<LigacaoLote>();
            void Fechar()
            {
                if (grupo.Count == 0) return;
                var no = grupo[(grupo.Count - 1) / 2].No;          // nó central do grupo
                if (!arm.Contains(no)) arm.Add(no);
                foreach (var g in grupo) g.Armario = no;
                grupo.Clear();
            }
            // pela ordem da rede (ramo a ramo, ao longo de cada ramo), não pela ordem dos pontos no desenho:
            // senão portinholas de ramos diferentes alternam e cada alternância fecha um armário
            var pos = new Dictionary<NoRede, (int c, int i)>();
            for (int ci = 0; ci < r.Caminhos.Count; ci++)
                for (int ni = 0; ni < r.Caminhos[ci].Count; ni++)
                    if (!pos.ContainsKey(r.Caminhos[ci][ni])) pos[r.Caminhos[ci][ni]] = (ci, ni);
            foreach (var l in r.Ligacoes.OrderBy(l => pos.TryGetValue(l.No, out var p) ? p.c : int.MaxValue).ThenBy(l => pos.TryGetValue(l.No, out var p) ? p.i : 0))
            {
                if (grupo.Count >= Math.Max(1, c.LotesPorArmario) || (grupo.Count > 0 && RedeInfra.DistRede(grupo[0].No, l.No) > c.DistArmario)) Fechar();
                grupo.Add(l);
            }
            Fechar();
            for (int i = 0; i < arm.Count; i++) arm[i].Nome = $"AD{i + 1}";
            return arm;
        }

        // ---------------- cálculo ----------------

        public static double Simultaneidade(CriteriosEletricidade c, int n)
        {
            if (n <= 0) return 0;
            double k = 1;
            foreach (var p in (c.Simultaneidade ?? new()).Where(p => p.Length >= 2).OrderBy(p => p[0])) if (n >= p[0]) k = p[1];
            return k;
        }

        public static double Queda(CriteriosEletricidade c, Cabo cb, double I, double L) =>
            100 * Math.Sqrt(3) * I * L / 1000 * (cb.R * c.CosPhi + cb.X * Math.Sin(Math.Acos(c.CosPhi))) / c.Tensao;

        static void Calcular(RedeInfra r, List<NoRede> armarios, CriteriosEletricidade c, Action<string> log)
        {
            var cabos = c.Cabos.Where(x => x.Seccao >= c.SeccaoMinRede).OrderBy(x => x.Seccao).ToList();
            if (cabos.Count == 0) cabos = c.Cabos.OrderBy(x => x.Seccao).ToList();
            var ramal = c.Cabos.FirstOrDefault(x => x.Designacao == c.CaboRamal) ?? c.Cabos.OrderBy(x => x.Seccao).First();
            foreach (var t in r.Trocos) t.Cabo = cabos[0];
            var ordem = r.Ordem();
            var nLotes = new Dictionary<NoRede, int>();
            for (int i = ordem.Count - 1; i >= 0; i--) nLotes[ordem[i]] = r.Ligacoes.Where(l => l.Armario == ordem[i]).Sum(l => l.Fogos) + ordem[i].Filhos.Sum(f => nLotes[f]);
            double fusivel(double I) => c.Fusiveis.OrderBy(x => x).FirstOrDefault(x => x >= I - 1e-9) is var f && f > 0 ? f : c.Fusiveis.Max();

            void Escoar()
            {
                r.Raiz.Queda_pct = 0;
                foreach (var n in ordem.Skip(1))
                {
                    var t = n.TrocoPai; int nl = nLotes[n];
                    t.Lotes = nl; t.S_kVA = nl * c.PotenciaLote_kVA * Simultaneidade(c, nl);
                    t.I_A = t.S_kVA * 1000 / (Math.Sqrt(3) * c.Tensao);
                    t.Queda_pct = Queda(c, t.Cabo, t.I_A, t.L);
                    n.Queda_pct = n.Pai.Queda_pct + t.Queda_pct;
                    t.Fusivel = fusivel(t.I_A);
                }
                foreach (var l in r.Ligacoes)
                {
                    double I = l.Fogos * c.PotenciaLote_kVA * Simultaneidade(c, l.Fogos) * 1000 / (Math.Sqrt(3) * c.Tensao);
                    var a = l.Armario ?? l.No;
                    double L = Math.Sqrt(Math.Pow(l.Ponto.X - a.X, 2) + Math.Pow(l.Ponto.Y - a.Y, 2)) + 1.0;   // + 1 m de subida ao armário/portinhola
                    l.L = L;
                    l.Queda_pct = a.Queda_pct + Queda(c, ramal, I, L);
                }
            }
            for (int it = 0; it < 200; it++)
            {
                Escoar();
                // 1) intensidade admissível e proteção contra sobrecargas (Ib ≤ In ≤ Iz' e 1,6·In ≤ 1,45·Iz')
                var sobre = r.Trocos.Where(t => t.Cabo != cabos.Last() && (t.I_A > c.FatorIz * t.Cabo.Iz || 1.6 * t.Fusivel > 1.45 * c.FatorIz * t.Cabo.Iz)).FirstOrDefault();
                TrocoRede aum = sobre;
                // 2) queda de tensão na portinhola mais desfavorável
                if (aum == null && r.Ligacoes.Count > 0)
                {
                    var pior = r.Ligacoes.OrderByDescending(l => l.Queda_pct).First();
                    if (pior.Queda_pct > c.QuedaMax_pct)
                    {
                        var cam = new List<TrocoRede>(); for (var q = pior.Armario ?? pior.No; q.TrocoPai != null; q = q.Pai) cam.Add(q.TrocoPai);
                        aum = cam.Where(t => t.Cabo != cabos.Last()).OrderByDescending(t => t.Queda_pct).FirstOrDefault();
                    }
                }
                if (aum == null) break;
                aum.Cabo = cabos[cabos.IndexOf(aum.Cabo) + 1];
            }
            Escoar();
            int k = 0; foreach (var t in r.Trocos) t.Nome = $"T{++k}";
            int nN = 0; foreach (var n in ordem) if (n.Nome == null) n.Nome = n == r.Raiz ? "PT" : $"n{++nN}";
            var raizT = r.Raiz.Filhos.Select(f => f.TrocoPai).ToList();
            int nF = r.Ligacoes.Sum(l => l.Fogos);
            double Stot = nF * c.PotenciaLote_kVA * Simultaneidade(c, nF);
            double qmax = r.Ligacoes.Count > 0 ? r.Ligacoes.Max(l => l.Queda_pct) : 0;
            log($"Rede BT: {r.Trocos.Sum(t => t.L):F1} m, {armarios.Count} armarios, {r.Ligacoes.Count} portinholas ({nF} fogos); potencia de calculo {Stot:F1} kVA " +
                $"({nF} x {c.PotenciaLote_kVA:F2} kVA x {Simultaneidade(c, nF):F2}); queda de tensao maxima {qmax:F2} % (limite {c.QuedaMax_pct:F1} %).");
            if (qmax > c.QuedaMax_pct)
            {
                int nPT = (int)Math.Ceiling(Stot / 630.0);
                log(ptNoCentro
                    ? $"AVISO: queda de tensao de {qmax:F1} % acima do limite de {c.QuedaMax_pct:F1} % mesmo com o PT no centro de cargas e o maior cabo ({nF} fogos, {Stot:F0} kVA): prever {Math.Max(2, nPT)} postos de transformacao, cada um a servir parte dos lotes, e pedir as condicoes de ligacao ao operador da rede."
                    : $"AVISO: queda de tensao de {qmax:F1} % acima do limite de {c.QuedaMax_pct:F1} % mesmo com o maior cabo: um so ponto de alimentacao nao serve {nF} fogos ({Stot:F0} kVA). " +
                      $"Prever posto de transformacao no loteamento, no centro de cargas{(nPT > 1 ? $" ({nPT} PT de 630 kVA)" : "")}, ou varias saidas do PT, e pedir as condicoes de ligacao ao operador da rede.");
            }
            if (c.PotenciaPT_kVA > 0 && Stot > c.PotenciaPT_kVA) log($"AVISO: potencia de calculo superior a disponivel no PT ({c.PotenciaPT_kVA:F0} kVA).");
        }

        // ---------------- desenho ----------------

        static void Desenhar(Database db, Transaction tr, RedeInfra r, List<NoRede> armarios, CriteriosEletricidade c, ObjectId estilo, Action<string> log)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            Folhas.LimparLayer(db, tr, LayerPlanta, CorRede);
            double P = c.EscalaPlanta / 1000.0;
            var tipo = Folhas.Tracejado(db, tr);
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = LayerPlanta, Tracejado = tipo, LtEscala = Folhas.EscalaTracejado(tr, tipo, P) };
            foreach (var t in r.Trocos) d.Linha(t.De.X, t.De.Y, t.Para.X, t.Para.Y, CorRede, LineWeight.LineWeight050);
            var ocupadas = new List<Extents2d>();

            // armários: retângulo 1,00 × 0,40 m, junto ao limite dos lotes que servem
            foreach (var a in armarios)
            {
                var servidas = r.Ligacoes.Where(l => l.Armario == a).ToList();
                var m = servidas[(servidas.Count - 1) / 2].Ponto;
                double ang = Math.Atan2(m.Y - a.Y, m.X - a.X), dist = Math.Min(Math.Max(0, Math.Sqrt(Math.Pow(m.X - a.X, 2) + Math.Pow(m.Y - a.Y, 2)) - 0.3), 1.0);
                double ax = a.X + Math.Cos(ang) * dist, ay = a.Y + Math.Sin(ang) * dist;
                d.HachuraEscala(Infra.Ret(ax, ay, ang + Math.PI / 2, 1.0, 0.4), CorArmario, "SOLID", 1);
                d.Polilinha(Infra.Ret(ax, ay, ang + Math.PI / 2, 1.0, 0.4).Append(Infra.Ret(ax, ay, ang + Math.PI / 2, 1.0, 0.4)[0]), Folhas.CorTexto, LineWeight.LineWeight025);
                d.Linha(a.X, a.Y, ax, ay, CorRede, LineWeight.LineWeight050);
                foreach (var l in servidas)
                {
                    d.Linha(ax, ay, l.Ponto.X, l.Ponto.Y, CorRamal, LineWeight.LineWeight025, tracejado: true);
                    double an2 = Math.Atan2(l.Ponto.Y - ay, l.Ponto.X - ax);
                    d.HachuraEscala(Infra.Ret(l.Ponto.X, l.Ponto.Y, an2 + Math.PI / 2, 0.5, 0.25), CorPortinhola, "SOLID", 1);
                    Infra.Etiqueta(d, l.Ponto.X, l.Ponto.Y, Infra.Lado(Infra.AngNo(a), ax, ay, l.Ponto.X, l.Ponto.Y), new[] { $"P – {l.Nome}", $"{c.CaboRamal} – {c.PotenciaLote_kVA:0.00} kVA" }, new short[] { CorPortinhola, Folhas.CorTexto }, P, ocupadas, Infra.AngNo(a));
                }
                Infra.Etiqueta(d, ax, ay, -1, new[] { $"{a.Nome} – armário de distribuição", $"{servidas.Count} saídas ({string.Join(", ", servidas.Select(s => s.Nome.Replace("Lote ", "L")))})" }, new short[] { CorArmario, Folhas.CorTexto }, P, ocupadas, Infra.AngNo(a));
            }
            // cabo da rede: uma etiqueta por trecho com o mesmo cabo
            var vistos = new HashSet<TrocoRede>();
            foreach (var t0 in r.Trocos)
            {
                if (vistos.Contains(t0)) continue;
                var trecho = new List<TrocoRede> { t0 }; vistos.Add(t0);
                for (var q = t0.Para; q.Filhos.Count == 1 && q.Filhos[0].TrocoPai.Cabo == t0.Cabo && !vistos.Contains(q.Filhos[0].TrocoPai); q = q.Filhos[0])
                { trecho.Add(q.Filhos[0].TrocoPai); vistos.Add(q.Filhos[0].TrocoPai); }
                double Ltr = trecho.Sum(x => x.L); if (Ltr < 8) continue;
                var m = trecho.OrderByDescending(x => x.L).First();
                Infra.Etiqueta(d, (m.De.X + m.Para.X) / 2, (m.De.Y + m.Para.Y) / 2, 1, new[] { $"{m.Cabo.Designacao} mm²", $"{Ltr:0} m" }, new short[] { Folhas.CorTexto, 6 }, P, ocupadas, Math.Atan2(m.Para.Y - m.De.Y, m.Para.X - m.De.X));
            }
            // origem
            var f = r.Raiz.Filhos.FirstOrDefault();
            if (f != null)
            {
                double an = Math.Atan2(f.Y - r.Raiz.Y, f.X - r.Raiz.X);
                d.HachuraEscala(Infra.Ret(r.Raiz.X, r.Raiz.Y, an, 1.2, 1.2), CorArmario, "ANSI31", 0.02);
                d.Polilinha(Infra.Ret(r.Raiz.X, r.Raiz.Y, an, 1.2, 1.2).Append(Infra.Ret(r.Raiz.X, r.Raiz.Y, an, 1.2, 1.2)[0]), CorArmario, LineWeight.LineWeight035);
                Infra.Etiqueta(d, r.Raiz.X, r.Raiz.Y, -1, ptNoCentro ? new[] { "Posto de transformação proposto", "(centro de cargas; alimentação MT a indicar pelo operador)" } : new[] { "Ligação à rede de distribuição", "(PT / rede BT a indicar pelo operador)" }, new short[] { CorArmario, Folhas.CorTexto }, P, ocupadas, an);
            }
            log($"Planta da rede BT na layer {LayerPlanta}: {r.Trocos.Count} trocos, {armarios.Count} armarios, {r.Ligacoes.Count} portinholas.");
        }

        static List<EntradaLegenda> Simbologia(CriteriosEletricidade c) => new()
        {
            new() { Texto = "Rede subterrânea de distribuição em BT (cabo indicado), enterrada em vala sob o passeio", Amostra = (d, x, y, w) => d.Linha(x, y, x + w, y, CorRede, LineWeight.LineWeight050) },
            new() { Texto = $"Ramal de ligação ao lote ({c.CaboRamal})", Amostra = (d, x, y, w) => d.Linha(x, y, x + w, y, CorRamal, LineWeight.LineWeight025, true) },
            new() { Texto = "Armário de distribuição (AD)", Amostra = (d, x, y, w) => d.HachuraEscala(Infra.Ret(x + w / 2, y, 0, 6, 2.4), CorArmario, "SOLID", 1) },
            new() { Texto = "Portinhola de entrada do lote (P), no muro de vedação", Amostra = (d, x, y, w) => d.HachuraEscala(Infra.Ret(x + w / 2, y, 0, 3, 1.5), CorPortinhola, "SOLID", 1) },
            new() { Texto = "Ligação à rede de distribuição existente", Amostra = (d, x, y, w) => d.Polilinha(Infra.Ret(x + w / 2, y, 0, 3, 3).Append(Infra.Ret(x + w / 2, y, 0, 3, 3)[0]), CorArmario, LineWeight.LineWeight035) },
        };

        static void Relatorio(string pasta, RedeInfra r, List<NoRede> armarios, CriteriosEletricidade c, Action<string> log)
        {
            try
            {
                var ci = CultureInfo.GetCultureInfo("pt-PT");
                var sb = new StringBuilder("Troco;De;Para;L (m);Fogos;Coef. simult.;S (kVA);Ib (A);Cabo;Iz' (A);Fusivel (A);Queda (%);Queda acumulada (%)\n");
                foreach (var t in r.Trocos)
                    sb.AppendLine(string.Join(";", t.Nome, t.De.Nome, t.Para.Nome, t.L.ToString("F2", ci), t.Lotes, Simultaneidade(c, t.Lotes).ToString("F2", ci), t.S_kVA.ToString("F2", ci),
                        t.I_A.ToString("F1", ci), t.Cabo.Designacao, (c.FatorIz * t.Cabo.Iz).ToString("F0", ci), t.Fusivel.ToString("F0", ci), t.Queda_pct.ToString("F3", ci), t.Para.Queda_pct.ToString("F3", ci)));
                sb.AppendLine().AppendLine("Portinhola;Armario;Cabo;L (m);S (kVA);Queda total (%)");
                foreach (var l in r.Ligacoes) sb.AppendLine(string.Join(";", l.Nome, l.Armario?.Nome ?? "-", c.CaboRamal, l.L.ToString("F1", ci), (l.Fogos * c.PotenciaLote_kVA * Simultaneidade(c, l.Fogos)).ToString("F2", ci), l.Queda_pct.ToString("F3", ci)));
                sb.AppendLine().AppendLine("Armario;Saidas;Lotes servidos");
                foreach (var a in armarios) { var s = r.Ligacoes.Where(l => l.Armario == a).ToList(); sb.AppendLine($"{a.Nome};{s.Count};{string.Join(", ", s.Select(x => x.Nome))}"); }
                var f = Path.Combine(pasta, Csv);
                File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
                log($"Tabela gravada em: {f}");
            }
            catch (System.Exception ex) { log($"AVISO: CSV nao gravado ({ex.Message})"); }
        }
    }
}
