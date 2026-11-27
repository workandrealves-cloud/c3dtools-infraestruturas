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
    /// <summary>
    /// C3DGAS: rede de gás em polietileno ao longo dos eixos "Gas" (ramificada), com um ramal por fogo
    /// (pontos na layer RAMAIS_GAS), cálculo em média pressão (Renouard) e folhas no modelo do gabinete:
    /// implantação da rede de tubos e diagrama da rede (s/ escala), no estilo das peças desenhadas do gabinete.
    /// </summary>
    public class Gas
    {
        public const string LayerPlanta = "C-PLANTA-GAS", LayerDiagrama = "C-DIAG-GAS", LayerRamais = "RAMAIS_GAS";
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        const short CorRede = 1, CorRamal = 1, CorFogo = 3, CorComp = 6;

        class Eixo { public Alignment Al; public List<NoAgua> Nos = new(); public int Recetor = -1; public double KmJ; public bool JusanteNoFim; }
        class Ramal { public Point3d Fogo; public NoAgua No; public string Nome; public double L; public int Fogos = 1; public string Lote; }

        static double S(int n) => n <= 0 ? 0 : (19.0 + n) / (10.0 * (n + 1));     // coeficiente de simultaneidade

        [CommandMethod("C3DGAS")]
        public void Rede()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database; var ed = doc.Editor; var civ = CivilApplication.ActiveDocument;
            void Log(string m) => ed.WriteMessage("\n" + m);
            try
            {
                var pasta = Esgotos.PastaDoDesenho(doc);
                var c = CriteriosGas.Carregar(pasta, out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de criterios do gas: {cfg}" : $"Criterios lidos de: {cfg}");

                using var tr = db.TransactionManager.StartTransaction();
                var als = Esgotos.ProcurarColetores(civ, tr, c.Alinhamento);
                if (als.Count == 0) { Log($"AVISO: sem eixos '{c.Alinhamento}' (layer EIXO_GAS vazia) - especialidade nao calculada. Se for necessaria, desenha o eixo nessa layer."); return; }
                Folhas.GarantirLayer(db, tr, LayerRamais, CorRamal, true);
                var fogos = Aguas.Pontos(db, tr, LayerRamais);

                // 1. ligações entre eixos e ordem a partir da ligação
                var eixos = als.Select(a => new Eixo { Al = a }).ToList();
                var lig = Infra.Ligacoes(als, c.LigacaoNoFim);
                for (int i = 0; i < eixos.Count; i++) { eixos[i].Recetor = lig[i].recetor; eixos[i].KmJ = lig[i].km; eixos[i].JusanteNoFim = lig[i].fim; }
                var principal = eixos.Where(e => e.Recetor < 0).OrderByDescending(e => e.Al.Length).First();
                var ordem = new List<Eixo> { principal };
                for (int q = 0; q < ordem.Count; q++) ordem.AddRange(eixos.Where(e => e.Recetor == eixos.IndexOf(ordem[q]) && !ordem.Contains(e)));

                // ramais: tomada no eixo mais próximo
                var ramais = new List<Ramal>();
                var tomadas = new Dictionary<Eixo, List<double>>();
                foreach (var f in fogos)
                {
                    Eixo melhor = null; double kmM = 0, dM = double.MaxValue;
                    foreach (var e in ordem)
                    {
                        double st = 0, off = 0;
                        try { e.Al.StationOffset(f.X, f.Y, ref st, ref off); } catch { continue; }
                        if (st < e.Al.StartingStation || st > e.Al.EndingStation) continue;
                        if (Math.Abs(off) < dM) { dM = Math.Abs(off); melhor = e; kmM = st; }
                    }
                    if (melhor == null || dM > 40) { Log($"AVISO: fogo em ({f.X:F1},{f.Y:F1}) longe da rede - ignorado."); continue; }
                    if (!tomadas.ContainsKey(melhor)) tomadas[melhor] = new List<double>();
                    tomadas[melhor].Add(kmM);
                    ramais.Add(new Ramal { Fogo = f, L = dM });
                }

                // fogos servidos por cada ramal: os do lote onde está o ponto (quadro sinótico); 1 se não houver dados
                var fogosLote = FogosLotes.PorLote(pasta, out var mem);
                if (fogosLote.Count > 0)
                {
                    var lotesG = Infra.Lotes(db, tr);
                    foreach (var r in ramais)
                    {
                        var lt = lotesG.Where(l => Infra.Dentro(l.pol, r.Fogo.X, r.Fogo.Y) || Infra.Distancia(l.pol, r.Fogo.X, r.Fogo.Y) < 3)
                                       .OrderBy(l => Infra.Dentro(l.pol, r.Fogo.X, r.Fogo.Y) ? 0 : Infra.Distancia(l.pol, r.Fogo.X, r.Fogo.Y)).Select(l => l.nome).FirstOrDefault();
                        r.Lote = lt;
                    }
                    // vários pontos no mesmo lote: os fogos do lote repartem-se por eles
                    foreach (var g in ramais.Where(r => r.Lote != null).GroupBy(r => r.Lote))
                    {
                        int f = FogosLotes.Do(fogosLote, g.Key, mem), n = g.Count(), i = 0;
                        foreach (var r in g) { r.Fogos = f / n + (i < f % n ? 1 : 0); i++; }
                    }
                    int sem = ramais.Count(r => r.Fogos == 0);
                    if (sem > 0) Log($"Gas: {sem} ponto(s) em lotes sem fogos (outros usos) - sem consumo domestico.");
                }

                // 2. nós: extremos, pontos notáveis, ligações e tomadas
                var trocos = new List<TrocoAgua>(); var todos = new List<NoAgua>();
                foreach (var e in ordem)
                {
                    var al = e.Al;
                    var kms = al.GetStationSet(StationTypes.GeometryPoint).Where(s => !s.GeometryStationType.ToString().Contains("PI")).Select(s => s.RawStation)
                                .Concat(eixos.Where(x => x.Recetor == eixos.IndexOf(e)).Select(x => x.KmJ))
                                .Concat(tomadas.TryGetValue(e, out var tl) ? tl : new List<double>())
                                .Append(al.StartingStation).Append(al.EndingStation)
                                .Select(s => Math.Min(Math.Max(Math.Round(s, 2), al.StartingStation), al.EndingStation)).Distinct().OrderBy(s => s).ToList();
                    if (e == principal ? c.LigacaoNoFim : e.JusanteNoFim) kms.Reverse();
                    foreach (var km in kms) { var p = Esgotos.PontoEm(al, km); e.Nos.Add(new NoAgua { X = p.X, Y = p.Y, Coletor = al.Name }); }
                    if (e != principal)
                    {
                        var noR = ordem.Where(o => o.Nos.Count > 0 && o != e).SelectMany(o => o.Nos).OrderBy(n => Math.Pow(n.X - e.Nos[0].X, 2) + Math.Pow(n.Y - e.Nos[0].Y, 2)).First();
                        e.Nos[0] = noR; noR.Juncao = true;
                    }
                    for (int i = 1; i < e.Nos.Count; i++)
                    {
                        var a = e.Nos[i - 1]; var b = e.Nos[i];
                        double L = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
                        if (L < 0.01) continue;
                        var t = new TrocoAgua { De = a, Para = b, L = L };
                        b.Pai = a; b.TrocoPai = t; a.Filhos.Add(b); trocos.Add(t);
                    }
                    e.Nos[^1].Extremo = true;
                    foreach (var n in e.Nos) if (!todos.Contains(n)) todos.Add(n);
                }
                var raiz = principal.Nos[0];
                // cada fogo na tomada (nó) mais próxima; numeração E1.. pela ordem da rede
                foreach (var r in ramais) r.No = todos.OrderBy(n => Math.Pow(n.X - r.Fogo.X, 2) + Math.Pow(n.Y - r.Fogo.Y, 2) - 0).First(n => true);
                foreach (var r in ramais)
                {
                    // tomada = projeção do fogo no eixo (nó criado na estação da tomada)
                    r.No = todos.OrderBy(n => Math.Pow(n.X - r.Fogo.X, 2) + Math.Pow(n.Y - r.Fogo.Y, 2)).First();
                }
                int k = 0;
                foreach (var n in todos) foreach (var r in ramais.Where(x => x.No == n)) r.Nome = $"E{++k}";

                // 3. cálculo (Renouard, média pressão)
                Calcular(raiz, todos, trocos, ramais, c, Log);

                // 4. escala da implantação (a que cabe na área da folha) e desenho com textos para essa escala
                ModeloFolhas.EspecialidadeAtual = "Gas";
                var estilo = Apresentacao.GarantirEstiloTexto(db, tr);
                var ext = new Extents3d(new Point3d(raiz.X, raiz.Y, 0), new Point3d(raiz.X, raiz.Y, 0));
                foreach (var n in todos) ext.AddPoint(new Point3d(n.X, n.Y, 0));
                foreach (var r in ramais) ext.AddPoint(r.Fogo);
                var (_, _, aw, ah) = Folhas.AreaUtil(c.Formato);
                double lx = ext.MaxPoint.X - ext.MinPoint.X + 40, ly = ext.MaxPoint.Y - ext.MinPoint.Y + 40;
                int esc = new[] { 200, 250, 500, 1000, 2000 }.FirstOrDefault(e => lx * 1000 / e <= aw && ly * 1000 / e <= ah);
                if (esc == 0) esc = 5000;
                Desenhar(db, tr, c, todos, trocos, ramais, raiz, estilo, esc / 1000.0, Log);

                // 5. folhas no modelo do gabinete para o gás (se configurado) ou no geral
                try { Folhas_(db, tr, c, ext, esc, estilo, Log); }
                finally { ModeloFolhas.EspecialidadeAtual = null; }
                Relatorio(pasta, trocos, ramais, todos, c, Log);
                tr.Commit();
                Log("C3DGAS concluido.\n");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DGAS: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
            finally { ModeloFolhas.Fechar(); ModeloFolhas.EspecialidadeAtual = null; }
        }

        // ---------------- cálculo ----------------

        static void Calcular(NoAgua raiz, List<NoAgua> todos, List<TrocoAgua> trocos, List<Ramal> ramais, CriteriosGas c, Action<string> log)
        {
            var tubos = c.Tubos.OrderBy(t => t.DN).ToList();
            foreach (var t in trocos) t.Tubo = tubos.FirstOrDefault(x => x.DN >= c.DNMin) ?? tubos.Last();
            var ordem = new List<NoAgua>(); var fila = new Queue<NoAgua>(); fila.Enqueue(raiz);
            while (fila.Count > 0) { var n = fila.Dequeue(); ordem.Add(n); foreach (var f in n.Filhos) fila.Enqueue(f); }
            var nf = new Dictionary<NoAgua, int>();
            for (int i = ordem.Count - 1; i >= 0; i--) nf[ordem[i]] = ramais.Where(r => r.No == ordem[i]).Sum(r => r.Fogos) + ordem[i].Filhos.Sum(f => nf[f]);

            double Pabs0 = c.PressaoLigacao_bar + 1.013;
            void Escoar()
            {
                raiz.PressaoPonta = c.PressaoLigacao_bar;
                var p2 = new Dictionary<NoAgua, double> { [raiz] = Pabs0 * Pabs0 };
                foreach (var n in ordem.Skip(1))
                {
                    var t = n.TrocoPai; int nn = nf[n];
                    double Q = nn * c.ConsumoFogo_m3h * S(nn), D = t.Tubo.DInt * 1000;
                    // perdas singulares: comprimento equivalente 20 % superior ao real
                    double dp2 = 48600 * c.DensidadeRelativa * (1.2 * t.L / 1000) * Math.Pow(Q, 1.82) * Math.Pow(D, -4.82);
                    p2[n] = Math.Max(0.0001, p2[n.Pai] - dp2);
                    double pabs = Math.Sqrt(p2[n]);
                    t.Qponta = Q; t.Hf = Math.Sqrt(p2[n.Pai]) - pabs; t.V = 354 * Q / (D * D * pabs);
                    n.PressaoPonta = pabs - 1.013;
                }
            }
            for (int it = 0; it < 100; it++)
            {
                Escoar();
                var vm = trocos.Where(t => t.V > c.VelocidadeMax && t.Tubo != tubos.Last()).OrderByDescending(t => t.V).FirstOrDefault();
                var pior = ordem.OrderBy(n => n.PressaoPonta).First();
                TrocoAgua aum = vm;
                if (aum == null && pior.PressaoPonta < c.PressaoMinima_bar)
                {
                    var cam = new List<TrocoAgua>(); for (var q = pior; q.TrocoPai != null; q = q.Pai) cam.Add(q.TrocoPai);
                    aum = cam.Where(t => t.Tubo != tubos.Last()).OrderByDescending(t => t.Hf / t.L).FirstOrDefault();
                }
                if (aum == null) break;
                aum.Tubo = tubos[tubos.IndexOf(aum.Tubo) + 1];
            }
            Escoar();
            var pmin = ordem.OrderBy(n => n.PressaoPonta).First();
            log($"Rede de gas: {trocos.Sum(t => t.L):F1} m de {c.Material}, {nf[raiz]} fogos em {ramais.Count} ramais; caudal de calculo {nf[raiz] * c.ConsumoFogo_m3h * S(nf[raiz]):F2} m3(n)/h; " +
                $"pressao minima {pmin.PressaoPonta:F2} bar (ligacao a {c.PressaoLigacao_bar:F1} bar)");
            if (pmin.PressaoPonta < c.PressaoMinima_bar) log($"AVISO: pressao abaixo de {c.PressaoMinima_bar:F1} bar - rever com a distribuidora.");
        }

        // ---------------- desenho ----------------

        /// Chamada (linha a 45° e patamar) e texto junto ao patamar, como nas peças do gabinete; lado = +1 para cima, -1 para baixo.
        /// Procura a primeira posição livre (lado, para a direita/esquerda, chamada mais longa) entre as já ocupadas.
        static void Etiqueta(Desenho d, double x, double y, int lado, string[] linhas, short[] cores, double P, List<Extents2d> ocupadas)
        {
            double larg = linhas.Max(s => Folhas.LarguraTexto(s, 1.8 * P)) * 0.85, alt = linhas.Length * 2.4 * P;
            (double dx, double dy, int sx, Extents2d r) Caixa(int ld, int sx, double k)
            {
                double dx = 3 * P * k * sx, dy = 3 * P * k * ld;
                double xt = x + dx + 2.5 * P * sx, y0 = ld > 0 ? y + dy - 0.9 * P : y + dy - alt + 1.5 * P;
                double xa = sx > 0 ? xt : xt - larg;
                return (dx, dy, sx, new Extents2d(xa - 0.5 * P, y0 - 0.5 * P, xa + larg + 0.5 * P, y0 + alt + 0.5 * P));
            }
            bool Livre(Extents2d r) => !ocupadas.Any(o => r.MinPoint.X < o.MaxPoint.X && r.MaxPoint.X > o.MinPoint.X && r.MinPoint.Y < o.MaxPoint.Y && r.MaxPoint.Y > o.MinPoint.Y);
            var cands = new List<(double dx, double dy, int sx, Extents2d r)>();
            foreach (var k in new[] { 1.0, 2.0, 3.5, 5.0 })
                foreach (var ld in new[] { lado, -lado })
                    foreach (var sx in new[] { 1, -1 }) cands.Add(Caixa(ld, sx, k));
            var c = cands.FirstOrDefault(q => Livre(q.r));
            if (c.r.MaxPoint.X == 0 && c.r.MinPoint.X == 0) c = cands[0];
            ocupadas.Add(c.r);
            double xp = x + c.dx, yp = y + c.dy;
            d.Linha(x, y, xp, yp, Folhas.CorTexto, LineWeight.LineWeight013);
            d.Linha(xp, yp, xp + 2 * P * c.sx, yp, Folhas.CorTexto, LineWeight.LineWeight013);
            bool cima = c.dy > 0;
            double y0b = cima ? yp - 0.9 * P : yp - alt + 1.5 * P;
            for (int i = 0; i < linhas.Length; i++)
                d.Texto(linhas[i], xp + 2.5 * P * c.sx, y0b + (linhas.Length - 1 - i) * 2.4 * P, 1.8 * P, 0,
                        c.sx > 0 ? AttachmentPoint.BottomLeft : AttachmentPoint.BottomRight, cores[i]);
        }

        static void Desenhar(Database db, Transaction tr, CriteriosGas c, List<NoAgua> todos, List<TrocoAgua> trocos, List<Ramal> ramais,
                             NoAgua raiz, ObjectId estilo, double Pp, Action<string> log)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            Folhas.LimparLayer(db, tr, LayerPlanta, CorRede);
            Folhas.LimparLayer(db, tr, LayerDiagrama, CorRede);
            var tipo = Folhas.Tracejado(db, tr);
            foreach (var (layer, P, diag) in new[] { (LayerPlanta, Pp, false), (LayerDiagrama, Pp, true) })
            {
                var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = layer, Tracejado = tipo, LtEscala = Folhas.EscalaTracejado(tr, tipo, P) };
                foreach (var t in trocos) d.Linha(t.De.X, t.De.Y, t.Para.X, t.Para.Y, CorRede, LineWeight.LineWeight050, tracejado: true);

                var ocupadas = new List<Extents2d>();
                // ramais: tomada em carga (ponto vermelho), tubo e identificação do fogo (uma só chamada por ramal)
                foreach (var r in ramais)
                {
                    var a = new Point2d(r.No.X, r.No.Y);
                    d.Linha(a.X, a.Y, r.Fogo.X, r.Fogo.Y, CorRamal, LineWeight.LineWeight035);
                    d.HachuraEscala(Enumerable.Range(0, 24).Select(i => (a.X + 0.9 * P * Math.Cos(i * Math.PI / 12), a.Y + 0.9 * P * Math.Sin(i * Math.PI / 12))).ToList(), CorRamal, "SOLID", 1);
                    Etiqueta(d, r.Fogo.X, r.Fogo.Y, r.Fogo.Y >= a.Y ? 1 : -1,
                        new[] { $"{r.Nome} - {c.Material} DN {c.DNRamal}", r.Fogos > 1 ? $"{c.TextoFogo} ({r.Fogos} fogos)" : c.TextoFogo }, new short[] { Folhas.CorTexto, CorFogo }, P, ocupadas);
                }
                // conduta: uma etiqueta por trecho (troços seguidos com o mesmo DN, até uma junção ou extremo),
                // no troço mais afastado das tomadas, do lado contrário aos fogos
                double lados = ramais.Sum(r => Math.Sign(r.Fogo.Y - r.No.Y));
                int ladoTubo = lados > 0 ? -1 : 1;
                var vistos = new HashSet<TrocoAgua>();
                foreach (var t0 in trocos)
                {
                    if (vistos.Contains(t0)) continue;
                    // recua até ao início do trecho
                    var ini = t0;
                    while (ini.De.TrocoPai != null && ini.De.Filhos.Count == 1 && ini.De.TrocoPai.Tubo.DN == ini.Tubo.DN && !vistos.Contains(ini.De.TrocoPai)) ini = ini.De.TrocoPai;
                    var trecho = new List<TrocoAgua> { ini }; vistos.Add(ini);
                    for (var q = ini.Para; q.Filhos.Count == 1 && q.Filhos[0].TrocoPai.Tubo.DN == ini.Tubo.DN && !vistos.Contains(q.Filhos[0].TrocoPai); q = q.Filhos[0])
                    { trecho.Add(q.Filhos[0].TrocoPai); vistos.Add(q.Filhos[0].TrocoPai); }
                    double Ltr = trecho.Sum(x => x.L);
                    if (Ltr < 8) continue;
                    double Afast(TrocoAgua x)
                    {
                        double xm = (x.De.X + x.Para.X) / 2, ym = (x.De.Y + x.Para.Y) / 2;
                        return ramais.Count == 0 ? x.L : Math.Min(x.L / 2, ramais.Min(r => Math.Sqrt(Math.Pow(r.No.X - xm, 2) + Math.Pow(r.No.Y - ym, 2))));
                    }
                    var m = trecho.OrderByDescending(Afast).First();
                    var lin = diag ? new[] { $"{c.Material} DN {m.Tubo.DN}", $"{Ltr:0}m" } : new[] { $"{c.Material} DN {m.Tubo.DN}" };
                    var cor = diag ? new short[] { Folhas.CorTexto, CorComp } : new short[] { Folhas.CorTexto };
                    Etiqueta(d, (m.De.X + m.Para.X) / 2, (m.De.Y + m.Para.Y) / 2, ladoTubo, lin, cor, P, ocupadas);
                }
                // extremos: terminação com válvula de corte (futura expansão) e ligação à rede existente
                int ix = 0;
                foreach (var n in todos.Where(x => x.Extremo))
                {
                    var p = n.Pai; if (p == null) continue;
                    double ang = Math.Atan2(n.Y - p.Y, n.X - p.X);
                    Aguas.Valvula(d, n.X - Math.Cos(ang) * 1.5 * P, n.Y - Math.Sin(ang) * 1.5 * P, ang, 1.0 * P, CorRede);
                    // "D" (tampão) perpendicular ao tubo
                    double px = -Math.Sin(ang), py = Math.Cos(ang);
                    d.Linha(n.X + px * 1.2 * P, n.Y + py * 1.2 * P, n.X - px * 1.2 * P, n.Y - py * 1.2 * P, CorRede, LineWeight.LineWeight035);
                    d.Polilinha(Enumerable.Range(0, 13).Select(i => { double a2 = -Math.PI / 2 + i * Math.PI / 12; return (n.X + Math.Cos(ang) * 1.2 * P * Math.Cos(a2) - Math.Sin(ang) * 1.2 * P * Math.Sin(a2), n.Y + Math.Sin(ang) * 1.2 * P * Math.Cos(a2) + Math.Cos(ang) * 1.2 * P * Math.Sin(a2)); }), CorRede, LineWeight.LineWeight035);
                    d.Texto($"({(char)('a' + ix++)})", n.X + 2 * P, n.Y + 2 * P, 1.8 * P, 0, AttachmentPoint.BottomLeft);
                }
                if (raiz.Filhos.Count > 0)
                {
                    var f = raiz.Filhos[0]; double ang = Math.Atan2(f.Y - raiz.Y, f.X - raiz.X);
                    Aguas.Valvula(d, raiz.X + Math.Cos(ang) * 1.5 * P, raiz.Y + Math.Sin(ang) * 1.5 * P, ang, 1.0 * P, CorRede);
                    d.Texto("Ligação à rede existente", raiz.X + 2 * P, raiz.Y - 2 * P, 1.8 * P, 0, AttachmentPoint.TopLeft);
                }
            }
            log($"Planta de gas na layer {LayerPlanta} e diagrama na layer {LayerDiagrama}: {trocos.Count} trocos, {ramais.Count} ramais.");
        }

        // ---------------- folhas ----------------

        static void Folhas_(Database db, Transaction tr, CriteriosGas c, Extents3d ext, int esc, ObjectId estilo, Action<string> log)
        {
            var (ax, ay, aw, ah) = Folhas.AreaUtil(c.Formato);
            double lx = ext.MaxPoint.X - ext.MinPoint.X + 30, ly = ext.MaxPoint.Y - ext.MinPoint.Y + 30;
            double kDiag = 0.92 * Math.Min(aw / lx, ah / ly);     // diagrama s/ escala: ocupa a área toda
            var centro = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) / 2, (ext.MinPoint.Y + ext.MaxPoint.Y) / 2, 0);

            var m = ModeloFolhas.Carregar();
            string prefixo = !string.IsNullOrWhiteSpace(m.NomeLayout) ? m.NomeLayout.Split('{')[0] : "PL_Gas";
            Folhas.ApagarLayouts(tr, db, prefixo);
            var todasLayers = new List<string>();

            var outras = PlantaFaixas.OcultasExceto(LayerPlanta).ToArray();
            foreach (var n in outras) Folhas.GarantirLayer(db, tr, n, 7, true);

            Fundo.Normalizar(db, tr, log);
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            foreach (ObjectId id in lt) todasLayers.Add(((LayerTableRecord)tr.GetObject(id, OpenMode.ForRead)).Name);
            var L = c.Legenda ?? new Legenda();
            Legenda Com(string desenho) => new() { Requerente = L.Requerente, Local = L.Local, Concelho = L.Concelho, Projeto = L.Projeto, Tecnico = L.Tecnico, Data = L.Data, Numero = L.Numero, Versao = L.Versao, Desenho = desenho };
            var folhas = new[]
            {
                (Com(L.Desenho), $"1/{esc}", outras.ToList(), 1000.0 / esc),
                (Com("Diagrama rede de tubos"), "S/ESC.", todasLayers.Where(x => !x.Equals(LayerDiagrama, StringComparison.OrdinalIgnoreCase) && x != "0").ToList(), kDiag),
            };
            for (int f = 0; f < folhas.Length; f++)
            {
                var (leg, escala, ocultas, kv) = folhas[f];
                var ps = Folhas.CriarFolha(db, tr, prefixo.TrimEnd('_', '-'), c.Formato, leg, null, $"esc.: {escala}", estilo, f + 1, folhas.Length, log);
                var vp = new Viewport { CenterPoint = new Point3d(ax + aw / 2, ay + ah / 2, 0), Width = aw, Height = ah, Layer = Folhas.LayerViewport };
                ps.AppendEntity(vp); tr.AddNewlyCreatedDBObject(vp, true);
                vp.ViewDirection = Vector3d.ZAxis; vp.ViewTarget = centro; vp.ViewCenter = Point2d.Origin; vp.CustomScale = kv;
                try { vp.On = true; } catch { }
                var ids = new ObjectIdCollection();
                foreach (var n in ocultas) if (lt.Has(n)) ids.Add(lt[n]);
                var congelar = ids.Cast<ObjectId>().ToList();
                if (f == 0) congelar.AddRange(Fundo.Aplicar(db, tr, vp, congelar));   // implantação: fundo neutro
                if (congelar.Count > 0) try { vp.FreezeLayersInViewport(congelar.GetEnumerator()); } catch { }
                vp.Locked = true;
                Simbologia(db, tr, ps, estilo, m, ext, todasLayers.Where(x => !new[] { LayerPlanta, LayerDiagrama, "0" }.Contains(x) && (ocultas.Contains(x) || x.StartsWith("C-"))).ToList(), log);
            }
            try { LayoutManager.Current.CurrentLayout = "Model"; } catch { }
            log($"Folhas de gas: implantacao a 1/{esc} e diagrama s/ escala.");
        }

        /// Quadro de simbologia, notas e código de cores (textos das peças do gabinete) e planta de localização.
        static void Simbologia(Database db, Transaction tr, BlockTableRecord ps, ObjectId estilo, ModeloFolhas m, Extents3d ext, List<string> ocultasLoc, Action<string> log)
        {
            var d = new Desenho { Tr = tr, Bloco = ps, Db = db, Estilo = estilo, Layer = Folhas.LayerFolha };
            var tipo = Folhas.Tracejado(db, tr); d.Tracejado = tipo; d.LtEscala = Folhas.EscalaTracejado(tr, tipo, 1);
            var cx = m.Caixa("Simbologia");
            if (cx is var (x, y, w, h))
            {
                d.Retangulo(x, y, x + w, y + h, Folhas.CorTexto, LineWeight.LineWeight025);
                double yy = y + h - 5;
                d.Texto("SIMBOLOGIA", x + 3, yy, 2.2, 0, AttachmentPoint.MiddleLeft);
                yy -= 7;
                void E(Action<double, double> amostra, string txt)
                {
                    amostra(x + 3, yy);
                    var t = d.MTexto("- " + txt, x + 22, yy + 1.2, 1.5, w - 26);
                    double alt = 2; try { alt = t.GeometricExtents.MaxPoint.Y - t.GeometricExtents.MinPoint.Y; } catch { }
                    yy -= Math.Max(4.2, alt + 2);
                }
                E((a, b) => d.Linha(a, b, a + 15, b, 5, LineWeight.LineWeight035, true), "TUBAGEM EM POLIETILENO, COM O DIÂMETRO DE 110MM (EXISTENTE/INSTALADO).");
                E((a, b) => d.Linha(a, b, a + 15, b, CorRede, LineWeight.LineWeight035, true), "TUBAGEM EM POLIETILENO DE ALTA DENSIDADE (PE), COM O DIÂMETRO INDICADO, ESTABELECIDA ENTERRADA EM VALA.");
                E((a, b) => d.Linha(a, b, a + 15, b, CorRede, LineWeight.LineWeight035), "TUBAGEM EM POLIETILENO DE ALTA DENSIDADE (PE) ESTABELECIDA ENTERRADA EM VALA (DIÂMETRO A DEFINIR).");
                E((a, b) => { d.Linha(a, b + 0.6, a + 15, b + 0.6, 6, LineWeight.LineWeight025, true); d.Linha(a, b - 0.6, a + 15, b - 0.6, 6, LineWeight.LineWeight025, true); }, "PROTEÇÃO MECÂNICA, CONSTITUÍDA POR TUBAGEM EM FERRO FUNDIDO DÚCTIL (FFD), COM O DIÂMETRO DE 200mm, ESTABELECIDA ENTERRADA EM VALA.");
                E((a, b) => { d.Linha(a, b, a + 13, b, CorRamal, LineWeight.LineWeight050); d.HachuraEscala(Enumerable.Range(0, 24).Select(i => (a + 13 + 0.9 * Math.Cos(i * Math.PI / 12), b + 0.9 * Math.Sin(i * Math.PI / 12))).ToList(), CorRamal, "SOLID", 1); }, "TOMADA EM CARGA, VÁLVULA DE SECCIONAMENTO E RAMAL DE ALIMENTAÇÃO DA FRAÇÃO, EXECUTADO, QUANDO NÃO INDICADO, A TUBO POLIETILENO DE ALTA DENSIDADE (PE).");
                E((a, b) => { d.Linha(a, b, a + 13, b, 5, LineWeight.LineWeight050); d.HachuraEscala(Enumerable.Range(0, 24).Select(i => (a + 13 + 0.9 * Math.Cos(i * Math.PI / 12), b + 0.9 * Math.Sin(i * Math.PI / 12))).ToList(), 5, "SOLID", 1); }, "TOMADA EM CARGA, VÁLVULA DE SECCIONAMENTO E RAMAL DE ALIMENTAÇÃO DA FRAÇÃO (EXISTENTE).");
                E((a, b) => { Aguas.Valvula(d, a + 6, b, 0, 1.0, CorRede); d.Linha(a + 9, b - 1.2, a + 9, b + 1.2, CorRede, LineWeight.LineWeight035); d.Polilinha(Enumerable.Range(0, 13).Select(i => (a + 9 + 1.2 * Math.Cos(-Math.PI / 2 + i * Math.PI / 12), b + 1.2 * Math.Sin(-Math.PI / 2 + i * Math.PI / 12))), CorRede, LineWeight.LineWeight035); }, "TERMINAÇÃO DA REDE COM VÁLVULA DE CORTE EM LINHA PARA FUTURA EXPANSÃO.");
                E((a, b) => { d.Linha(a + 9, b - 1.2, a + 9, b + 1.2, CorRede, LineWeight.LineWeight035); d.Polilinha(Enumerable.Range(0, 13).Select(i => (a + 9 + 1.2 * Math.Cos(-Math.PI / 2 + i * Math.PI / 12), b + 1.2 * Math.Sin(-Math.PI / 2 + i * Math.PI / 12))), CorRede, LineWeight.LineWeight035); }, "TERMINAÇÃO DA REDE COM PURGA.");
                E((a, b) => Aguas.Valvula(d, a + 7, b, 0, 1.2, CorRede), "VÁLVULA DE SECCIONAMENTO.");
                E((a, b) => Aguas.Valvula(d, a + 7, b, 0, 1.2, 5), "VÁLVULA DE SECCIONAMENTO (EXISTENTE).");
                E((a, b) => { d.Linha(a + 4, b, a + 9, b, CorRede, LineWeight.LineWeight035); d.Linha(a + 9, b - 1, a + 9, b + 1, CorRede, LineWeight.LineWeight035); }, "PONTA TAMPONADA.");
                yy -= 3;
                d.Texto("NOTAS:", x + 3, yy, 1.6, 0, AttachmentPoint.MiddleLeft); yy -= 4;
                d.Texto("- AS VÁLVULAS DE CORTE EM LINHA E AS PURGAS, SERÃO INSTALADAS EM CAIXAS DE VISITA Ø200.", x + 5, yy, 1.5, 0, AttachmentPoint.MiddleLeft); yy -= 3.5;
                d.Texto("- AS VÁLVULAS DE PURGA E DE RAMAL, SERÃO INSTALADAS EM CAIXA DE VISITA Ø100.", x + 5, yy, 1.5, 0, AttachmentPoint.MiddleLeft); yy -= 5;
                d.Texto("CÓDIGO DE CORES:", x + 3, yy, 1.6, 0, AttachmentPoint.MiddleLeft); yy -= 4;
                d.Texto("- REDE EXISTENTE; (COR AZUL)", x + 5, yy, 1.5, 0, AttachmentPoint.MiddleLeft); yy -= 3.5;
                d.Texto("- REDE EXISTENTE E A RETIRAR; (COR AZUL E AMARELO)", x + 5, yy, 1.5, 0, AttachmentPoint.MiddleLeft); yy -= 3.5;
                d.Texto("- REDE EXISTENTE E A COLOCAR; (COR AZUL E VERMELHO)", x + 5, yy, 1.5, 0, AttachmentPoint.MiddleLeft);
            }
            // planta de localização na caixa "LIMITE INTERVENÇÃO"
            var cl = m.Caixa("Localizacao");
            if (cl is var (lxp, lyp, lw, lh))
            {
                var vp = new Viewport { CenterPoint = new Point3d(lxp + lw / 2, lyp + lh / 2, 0), Width = lw - 2, Height = lh - 2, Layer = Folhas.LayerViewport };
                ps.AppendEntity(vp); tr.AddNewlyCreatedDBObject(vp, true);
                var c0 = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) / 2, (ext.MinPoint.Y + ext.MaxPoint.Y) / 2, 0);
                double lx = ext.MaxPoint.X - ext.MinPoint.X + 120, ly = ext.MaxPoint.Y - ext.MinPoint.Y + 120;
                vp.ViewDirection = Vector3d.ZAxis; vp.ViewTarget = c0; vp.ViewCenter = Point2d.Origin; vp.CustomScale = Math.Min((lw - 2) / lx, (lh - 2) / ly);
                try { vp.On = true; } catch { }
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                var ids = new ObjectIdCollection();
                foreach (var n in ocultasLoc.Append("TOPO_COTAS").Append(LayerDiagrama)) if (lt.Has(n)) ids.Add(lt[n]);
                if (ids.Count > 0) try { vp.FreezeLayersInViewport(ids.Cast<ObjectId>().GetEnumerator()); } catch { }
                vp.Locked = true;
            }
        }

        static void Relatorio(string pasta, List<TrocoAgua> trocos, List<Ramal> ramais, List<NoAgua> nos, CriteriosGas c, Action<string> log)
        {
            try
            {
                var ci = CultureInfo.GetCultureInfo("pt-PT");
                var sb = new StringBuilder("Troco;L (m);DN;Q (m3(n)/h);V (m/s);Perda (bar);Pressao no fim (bar)\n");
                foreach (var t in trocos)
                    sb.AppendLine(string.Join(";", $"{t.De.Nome ?? "-"}-{t.Para.Nome ?? "-"}", t.L.ToString("F2", ci), t.Tubo.DN, t.Qponta.ToString("F2", ci), t.V.ToString("F2", ci), t.Hf.ToString("F7", ci), t.Para.PressaoPonta.ToString("F5", ci)));
                sb.AppendLine().AppendLine("Fogo;Ramal DN;Comprimento (m);Fogos servidos");
                foreach (var r in ramais) sb.AppendLine($"{r.Nome};{c.DNRamal};{r.L.ToString("F1", ci)};{r.Fogos}");
                var f = Path.Combine(pasta, "Gas_calculo.csv");
                File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
                log($"Tabela gravada em: {f}");
            }
            catch (System.Exception ex) { log($"AVISO: CSV nao gravado ({ex.Message})"); }
        }
    }
}
