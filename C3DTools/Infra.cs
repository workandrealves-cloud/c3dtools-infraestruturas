using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.DatabaseServices;
using Ent = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace C3DTools
{
    // ---------------------------------------------------------------------------------------------
    // Rede ramificada genérica (cabos e tubagens) ao longo de eixos, com ligações aos lotes
    // ---------------------------------------------------------------------------------------------

    public class NoRede
    {
        public string Nome; public double X, Y;
        public NoRede Pai; public TrocoRede TrocoPai; public List<NoRede> Filhos = new();
        public bool Extremo, Juncao; public string Eixo;
        public double Queda_pct;                 // queda de tensão acumulada até ao nó
        public Point2d P => new(X, Y);
    }

    public class TrocoRede
    {
        public string Nome; public NoRede De, Para; public double L;
        public int Lotes;                        // lotes servidos a jusante
        public Cabo Cabo; public double S_kVA, I_A, Queda_pct, Fusivel;
    }

    public class LigacaoLote
    {
        public string Nome, Lote; public Point3d Ponto; public NoRede No; public double L;
        public NoRede Armario;                   // eletricidade: armário de onde parte o ramal
        public double Queda_pct;
        public int Fogos = 1;                    // eletricidade: fogos servidos pela portinhola (1 nos lotes sem habitação)
    }

    public class RedeInfra
    {
        public NoRede Raiz; public List<NoRede> Nos = new(); public List<TrocoRede> Trocos = new(); public List<LigacaoLote> Ligacoes = new();
        public List<List<NoRede>> Caminhos = new();   // por eixo, pela ordem a partir da ligação (para as plantas em faixas)

        /// Ordem a partir da raiz (pais antes dos filhos).
        public List<NoRede> Ordem()
        {
            var o = new List<NoRede>(); var f = new Queue<NoRede>(); f.Enqueue(Raiz);
            while (f.Count > 0) { var n = f.Dequeue(); o.Add(n); foreach (var x in n.Filhos) f.Enqueue(x); }
            return o;
        }

        /// Comprimento, ao longo da rede, entre dois nós (via o antepassado comum).
        public static double DistRede(NoRede a, NoRede b)
        {
            var anc = new Dictionary<NoRede, double>(); double d = 0;
            for (var q = a; q != null; q = q.Pai) { anc[q] = d; d += q.TrocoPai?.L ?? 0; }
            d = 0;
            for (var q = b; q != null; q = q.Pai) { if (anc.TryGetValue(q, out var da)) return da + d; d += q.TrocoPai?.L ?? 0; }
            return double.MaxValue;
        }
    }

    public static class Infra
    {
        /// Pontos da primeira layer (da lista) que tenha pontos, círculos ou blocos.
        public static List<Point3d> PontosDe(Database db, Transaction tr, out string usada, params string[] layers)
        {
            foreach (var l in layers.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var p = Aguas.Pontos(db, tr, l);
                if (p.Count > 0) { usada = l; return p; }
            }
            usada = null; return new List<Point3d>();
        }

        /// Ligações entre eixos de uma rede ramificada: cada eixo liga a outro (recetor) pela ponta que fica sobre ele.
        /// Procuram-se primeiro as pontas iniciais (os ramais desenham-se a partir da rede) e depois as finais; nunca
        /// se aceita uma ligação que feche um ciclo (anéis, eixos que se tocam nas duas pontas), para haver sempre raiz.
        public static (int recetor, double km, bool fim)[] Ligacoes(List<Alignment> als, bool ligacaoNoFim = false)
        {
            int n = als.Count;
            var res = Enumerable.Repeat((recetor: -1, km: 0.0, fim: false), n).ToArray();
            bool Ciclo(int i, int j) { for (int k = j, g = 0; k >= 0 && g <= n; k = res[k].recetor, g++) if (k == i) return true; return false; }
            foreach (var fim in ligacaoNoFim ? new[] { true, false } : new[] { false, true })
                for (int i = 0; i < n; i++)
                {
                    if (res[i].recetor >= 0) continue;
                    var p = Esgotos.PontoEm(als[i], fim ? als[i].EndingStation : als[i].StartingStation);
                    for (int j = 0; j < n; j++)
                    {
                        if (j == i || Ciclo(i, j)) continue;
                        var st = Esgotos.EstacaoSobre(als[j], p);
                        if (st == null) continue;
                        res[i] = (j, st.Value, fim);
                        break;
                    }
                }
            return res;
        }

        /// Muda a raiz da rede (ex.: posto de transformação no centro de cargas): reorienta pais, filhos e troços.
        public static void Reenraizar(RedeInfra r, NoRede nova)
        {
            var adj = new Dictionary<NoRede, List<(NoRede n, TrocoRede t)>>();
            foreach (var t in r.Trocos)
            {
                if (!adj.TryGetValue(t.De, out var a)) adj[t.De] = a = new(); a.Add((t.Para, t));
                if (!adj.TryGetValue(t.Para, out var b)) adj[t.Para] = b = new(); b.Add((t.De, t));
            }
            foreach (var n in r.Nos) { n.Pai = null; n.TrocoPai = null; n.Filhos.Clear(); }
            var vistos = new HashSet<NoRede> { nova }; var fila = new Queue<NoRede>(); fila.Enqueue(nova);
            while (fila.Count > 0)
            {
                var n = fila.Dequeue();
                if (!adj.TryGetValue(n, out var viz)) continue;
                foreach (var (m, t) in viz)
                {
                    if (!vistos.Add(m)) continue;
                    if (t.De != n) { t.Para = t.De; t.De = n; }
                    m.Pai = n; m.TrocoPai = t; n.Filhos.Add(m); fila.Enqueue(m);
                }
            }
            r.Raiz = nova;
        }

        /// Nó da rede que minimiza a soma (carga × distância ao longo da rede) aos pontos de entrega.
        public static NoRede CentroCargas(RedeInfra r, Func<LigacaoLote, double> peso)
        {
            var adj = new Dictionary<NoRede, List<(NoRede n, double L)>>();
            foreach (var t in r.Trocos)
            {
                if (!adj.TryGetValue(t.De, out var a)) adj[t.De] = a = new(); a.Add((t.Para, t.L));
                if (!adj.TryGetValue(t.Para, out var b)) adj[t.Para] = b = new(); b.Add((t.De, t.L));
            }
            var carga = r.Ligacoes.GroupBy(l => l.No).ToDictionary(g => g.Key, g => g.Sum(peso));
            NoRede melhor = null; double best = double.MaxValue;
            foreach (var cand in r.Nos.Where(n => adj.ContainsKey(n)))
            {
                var dist = new Dictionary<NoRede, double> { [cand] = 0 }; var fila = new Queue<NoRede>(); fila.Enqueue(cand);
                while (fila.Count > 0) { var n = fila.Dequeue(); foreach (var (m, L) in adj[n]) if (!dist.ContainsKey(m)) { dist[m] = dist[n] + L; fila.Enqueue(m); } }
                double s = carga.Sum(kv => kv.Value * (dist.TryGetValue(kv.Key, out var d) ? d : 1e6));
                if (s < best) { best = s; melhor = cand; }
            }
            return melhor;
        }

        /// Monta a rede ramificada a partir dos eixos (o principal é o maior sem recetor) e das ligações aos lotes.
        public static RedeInfra Construir(List<Alignment> als, List<Point3d> pontos, bool ligacaoNoFim, double distMax, Action<string> log,
                                     List<(string nome, List<Point2d> pol)> lotes = null)
        {
            var r = new RedeInfra();
            var lig = Ligacoes(als, ligacaoNoFim);
            var eixos = als.Select((a, i) => (Al: a, Recetor: lig[i].recetor, KmJ: lig[i].km, Fim: lig[i].fim)).ToList();
            int principal = Enumerable.Range(0, eixos.Count).Where(i => eixos[i].Recetor < 0).OrderByDescending(i => eixos[i].Al.Length).First();
            var ordem = new List<int> { principal };
            for (int q = 0; q < ordem.Count; q++) ordem.AddRange(Enumerable.Range(0, eixos.Count).Where(i => eixos[i].Recetor == ordem[q] && !ordem.Contains(i)));
            foreach (var i in Enumerable.Range(0, eixos.Count).Where(i => !ordem.Contains(i)))
                log?.Invoke($"AVISO: eixo '{eixos[i].Al.Name}' nao liga a rede (a ponta inicial ou final tem de ficar sobre outro eixo) - ignorado; os pontos de entrega ligam-se ao eixo mais proximo.");

            // tomadas: projeção de cada ponto de entrega no eixo mais próximo
            var tomadas = new Dictionary<int, List<double>>();
            var proj = new List<(Point3d p, int eixo, double km, double d)>();
            foreach (var f in pontos)
            {
                int melhor = -1; double kmM = 0, dM = double.MaxValue;
                foreach (var e in ordem)
                {
                    double st = 0, off = 0;
                    try { eixos[e].Al.StationOffset(f.X, f.Y, ref st, ref off); } catch { continue; }
                    if (st < eixos[e].Al.StartingStation - 0.01 || st > eixos[e].Al.EndingStation + 0.01) continue;
                    if (Math.Abs(off) < dM) { dM = Math.Abs(off); melhor = e; kmM = st; }
                }
                if (melhor < 0 || dM > distMax) { log?.Invoke($"AVISO: ponto em ({f.X:F1},{f.Y:F1}) longe da rede - ignorado."); continue; }
                if (!tomadas.ContainsKey(melhor)) tomadas[melhor] = new List<double>();
                tomadas[melhor].Add(kmM); proj.Add((f, melhor, kmM, dM));
            }

            var nosEixo = new Dictionary<int, List<NoRede>>();
            foreach (var e in ordem)
            {
                var al = eixos[e].Al;
                var kms = al.GetStationSet(StationTypes.GeometryPoint).Where(s => !s.GeometryStationType.ToString().Contains("PI")).Select(s => s.RawStation)
                            .Concat(Enumerable.Range(0, eixos.Count).Where(x => eixos[x].Recetor == e).Select(x => eixos[x].KmJ))
                            .Concat(tomadas.TryGetValue(e, out var tl) ? tl : new List<double>())
                            .Append(al.StartingStation).Append(al.EndingStation)
                            .Select(s => Math.Min(Math.Max(Math.Round(s, 2), al.StartingStation), al.EndingStation)).Distinct().OrderBy(s => s).ToList();
                if (e == principal ? ligacaoNoFim : eixos[e].Fim) kms.Reverse();
                var nos = new List<NoRede>();
                foreach (var km in kms) { var p = Esgotos.PontoEm(al, km); nos.Add(new NoRede { X = p.X, Y = p.Y, Eixo = al.Name }); }
                if (e != principal)
                {
                    var noR = ordem.Where(o => nosEixo.ContainsKey(o)).SelectMany(o => nosEixo[o]).OrderBy(n => Math.Pow(n.X - nos[0].X, 2) + Math.Pow(n.Y - nos[0].Y, 2)).First();
                    nos[0] = noR; noR.Juncao = true;
                }
                for (int i = 1; i < nos.Count; i++)
                {
                    var a = nos[i - 1]; var b = nos[i];
                    double L = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
                    if (L < 0.01) { nos[i] = a; continue; }
                    var t = new TrocoRede { De = a, Para = b, L = L };
                    b.Pai = a; b.TrocoPai = t; a.Filhos.Add(b); r.Trocos.Add(t);
                }
                nos[^1].Extremo = true;
                nosEixo[e] = nos;
                foreach (var n in nos) if (!r.Nos.Contains(n)) r.Nos.Add(n);
                r.Caminhos.Add(nos.Distinct().ToList());
            }
            r.Raiz = nosEixo[principal][0];

            // ligações (pela ordem da rede)
            foreach (var (p, e, km, d) in proj)
            {
                var pe = Esgotos.PontoEm(eixos[e].Al, km);
                var no = nosEixo[e].OrderBy(n => Math.Pow(n.X - pe.X, 2) + Math.Pow(n.Y - pe.Y, 2)).First();
                string lote = lotes?.FirstOrDefault(l => Dentro(l.pol, p.X, p.Y)).nome
                              ?? lotes?.OrderBy(l => Distancia(l.pol, p.X, p.Y)).FirstOrDefault(l => Distancia(l.pol, p.X, p.Y) < 3).nome;
                r.Ligacoes.Add(new LigacaoLote { Ponto = p, No = no, L = Math.Sqrt(Math.Pow(p.X - no.X, 2) + Math.Pow(p.Y - no.Y, 2)), Lote = lote });
            }
            var ord = r.Ordem();
            r.Ligacoes = r.Ligacoes.OrderBy(l => ord.IndexOf(l.No)).ThenBy(l => l.Lote).ToList();
            for (int i = 0; i < r.Ligacoes.Count; i++) r.Ligacoes[i].Nome = r.Ligacoes[i].Lote ?? $"Lote {i + 1}";
            return r;
        }

        // ---------------- lotes e edifícios do desenho ----------------

        public const string LayerLotes = "LOTES", LayerImplantacao = "IMPLANTACAO", LayerEdificios = "EDIFICIO";

        /// Polígonos fechados de uma layer (polilinhas fechadas, ou com o último vértice igual ao primeiro).
        public static List<List<Point2d>> Poligonos(Database db, Transaction tr, string layer)
        {
            var res = new List<List<Point2d>>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Ent)))) continue;
                var e = (Ent)tr.GetObject(id, OpenMode.ForRead);
                if (!e.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase) || e is not Polyline pl || pl.NumberOfVertices < 3) continue;
                var p = Enumerable.Range(0, pl.NumberOfVertices).Select(i => pl.GetPoint2dAt(i)).ToList();
                bool fechada = pl.Closed || p[0].GetDistanceTo(p[^1]) < 0.01;
                if (!fechada) continue;
                if (p[0].GetDistanceTo(p[^1]) < 0.01) p.RemoveAt(p.Count - 1);
                if (p.Count >= 3) res.Add(p);
            }
            return res;
        }

        /// Lotes do desenho (layer LOTES) com o nome do texto "Lote N" que está dentro de cada um.
        public static List<(string nome, List<Point2d> pol)> Lotes(Database db, Transaction tr)
        {
            // polilinhas fechadas, antigas e contornos formados por linhas soltas (sem o ponto final repetido)
            var lido = Contornos.Ler(db, tr, LayerLotes);
            var pols = Contornos.Lotes(lido.Contornos, out _).Select(i => lido.Contornos[i])
                .Select(c => c.Take(c.Count - 1).Select(q => new Point2d(q.X, q.Y)).ToList()).Where(c => c.Count >= 3).ToList();
            var textos = new List<(string t, Point2d p)>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Ent)))) continue;
                var e = (Ent)tr.GetObject(id, OpenMode.ForRead);
                if (!e.Layer.Equals(LayerLotes, StringComparison.OrdinalIgnoreCase)) continue;
                if (e is DBText t) textos.Add((t.TextString, new Point2d(t.Position.X, t.Position.Y)));
                else if (e is MText mt) textos.Add((mt.Contents, new Point2d(mt.Location.X, mt.Location.Y)));
            }
            var res = new List<(string, List<Point2d>)>();
            for (int i = 0; i < pols.Count; i++)
            {
                var t = textos.FirstOrDefault(x => Dentro(pols[i], x.p.X, x.p.Y) && System.Text.RegularExpressions.Regex.IsMatch(x.t ?? "", @"lote\s*\d+", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                string nome = t.t == null ? $"Lote {i + 1}" : "Lote " + System.Text.RegularExpressions.Regex.Match(t.t, @"\d+").Value.TrimStart('0');
                res.Add((nome, pols[i]));
            }
            return res.OrderBy(x => int.TryParse(x.Item1.Replace("Lote ", ""), out var n) ? n : 999).ToList();
        }

        /// Entrada de cada lote: o ponto do limite do lote mais próximo de um dos eixos (a frente para o arruamento).
        public static List<(string nome, Point3d p)> EntradasLotes(List<(string nome, List<Point2d> pol)> lotes, List<Alignment> vias)
        {
            var res = new List<(string, Point3d)>();
            foreach (var l in lotes)
            {
                // pontos do limite com o afastamento ao eixo; a entrada é o ponto da frente (até 1,5 m do mínimo) mais próximo do centro do lote
                var cand = new List<(Point2d p, double off)>();
                for (int i = 0, j = l.pol.Count - 1; i < l.pol.Count; j = i++)
                    for (int k = 0; k <= 10; k++)
                    {
                        var p = new Point2d(l.pol[j].X + (l.pol[i].X - l.pol[j].X) * k / 10, l.pol[j].Y + (l.pol[i].Y - l.pol[j].Y) * k / 10);
                        double dm = double.MaxValue;
                        foreach (var al in vias)
                        {
                            double st = 0, off = 0;
                            try { al.StationOffset(p.X, p.Y, ref st, ref off); } catch { continue; }
                            if (st < al.StartingStation || st > al.EndingStation) continue;
                            dm = Math.Min(dm, Math.Abs(off));
                        }
                        if (dm < double.MaxValue) cand.Add((p, dm));
                    }
                var cc = Centro(l.pol);
                var melhor = cand.Count == 0 ? cc : cand.Where(q => q.off <= cand.Min(z => z.off) + 1.5).OrderBy(q => q.p.GetDistanceTo(cc)).First().p;
                res.Add((l.nome, new Point3d(melhor.X, melhor.Y, 0)));
            }
            return res;
        }

        public static bool Dentro(IList<Point2d> p, double x, double y)
        {
            bool c = false;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                if ((p[i].Y > y) != (p[j].Y > y) && x < p[i].X + (y - p[i].Y) * (p[j].X - p[i].X) / (p[j].Y - p[i].Y)) c = !c;
            return c;
        }

        public static double Distancia(IList<Point2d> p, double x, double y)
        {
            double m = double.MaxValue;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) m = Math.Min(m, DistSeg(x, y, p[j].X, p[j].Y, p[i].X, p[i].Y));
            return m;
        }

        public static double DistSeg(double x, double y, double ax, double ay, double bx, double by)
        {
            double dx = bx - ax, dy = by - ay, L2 = dx * dx + dy * dy;
            double t = L2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((x - ax) * dx + (y - ay) * dy) / L2));
            return Math.Sqrt(Math.Pow(x - ax - t * dx, 2) + Math.Pow(y - ay - t * dy, 2));
        }

        public static double Area(IList<Point2d> p)
        {
            double a = 0;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) a += p[j].X * p[i].Y - p[i].X * p[j].Y;
            return Math.Abs(a) / 2;
        }

        public static Point2d Centro(IList<Point2d> p) => new(p.Average(q => q.X), p.Average(q => q.Y));

        /// Direção da rede num nó (troço de montante ou, na origem, primeiro troço de jusante).
        public static double AngNo(NoRede n)
        {
            var a = n.Pai ?? n; var b = n.Pai != null ? n : n.Filhos.FirstOrDefault() ?? n;
            return Math.Atan2(b.Y - a.Y, b.X - a.X);
        }

        /// Faixas das plantas da especialidade em curso (para os textos ficarem direitos em cada faixa).
        public static List<(Point2d c, double ang, double comp, double alt)> FaixasAtuais;

        /// Rotação do texto legível na faixa onde o ponto aparece (ou, sem faixas, entre −90° e 90°).
        public static double RotTexto(double rot, double x, double y)
        {
            if (FaixasAtuais == null || FaixasAtuais.Count == 0) return Legivel(rot);
            var f = FaixasAtuais.OrderBy(q =>
            {
                double dx = x - q.c.X, dy = y - q.c.Y, u = dx * Math.Cos(q.ang) + dy * Math.Sin(q.ang), w = -dx * Math.Sin(q.ang) + dy * Math.Cos(q.ang);
                return Math.Max(0, Math.Abs(u) - q.comp / 2) + Math.Max(0, Math.Abs(w) - q.alt / 2);
            }).First();
            while (rot - f.ang > Math.PI / 2 + 1e-9) rot -= Math.PI;
            while (rot - f.ang <= -Math.PI / 2 + 1e-9) rot += Math.PI;
            return rot;
        }

        /// Lado (+1 à esquerda, −1 à direita) de um ponto em relação a uma direção, no referencial rodado da etiqueta.
        public static int Lado(double ang, double x0, double y0, double x, double y)
        {
            double r = RotTexto(ang, x0, y0);
            return Math.Cos(r) * (y - y0) - Math.Sin(r) * (x - x0) >= 0 ? 1 : -1;
        }

        /// Ângulo de texto legível (entre −90° e 90°).
        public static double Legivel(double a)
        {
            while (a > Math.PI / 2 + 1e-9) a -= Math.PI;
            while (a <= -Math.PI / 2 + 1e-9) a += Math.PI;
            return a;
        }

        /// Etiqueta com chamada (linha a 45° e patamar), na primeira posição livre; como nas plantas de gás.
        /// rot: rotação do texto (ex.: direção da rede), para se ler na horizontal das plantas em faixas.
        public static void Etiqueta(Desenho d, double x, double y, int lado, string[] linhas, short[] cores, double P, List<Extents2d> ocupadas, double rot = 0)
        {
            rot = RotTexto(rot, x, y);
            double cr = Math.Cos(rot), sr = Math.Sin(rot);
            (double, double) W(double lx, double ly) => (x + lx * cr - ly * sr, y + lx * sr + ly * cr);
            double larg = linhas.Max(s => Folhas.LarguraTexto(s, 1.8 * P)) * 0.85, alt = linhas.Length * 2.4 * P;
            (double dx, double dy, int sx, Extents2d r) Caixa(int ld, int sx, double k)
            {
                double dx = 3 * P * k * sx, dy = 3 * P * k * ld;
                double xt = dx + 2.5 * P * sx, y0 = ld > 0 ? dy - 0.9 * P : dy - alt + 1.5 * P;
                double xa = sx > 0 ? xt : xt - larg;
                var cantos = new[] { W(xa - 0.5 * P, y0 - 0.5 * P), W(xa + larg + 0.5 * P, y0 - 0.5 * P), W(xa + larg + 0.5 * P, y0 + alt + 0.5 * P), W(xa - 0.5 * P, y0 + alt + 0.5 * P) };
                return (dx, dy, sx, new Extents2d(cantos.Min(q => q.Item1), cantos.Min(q => q.Item2), cantos.Max(q => q.Item1), cantos.Max(q => q.Item2)));
            }
            bool Livre(Extents2d r) => !ocupadas.Any(o => r.MinPoint.X < o.MaxPoint.X && r.MaxPoint.X > o.MinPoint.X && r.MinPoint.Y < o.MaxPoint.Y && r.MaxPoint.Y > o.MinPoint.Y);
            var cands = new List<(double dx, double dy, int sx, Extents2d r)>();
            foreach (var k in new[] { 1.0, 2.0, 3.5, 5.0, 7.0 })
                foreach (var ld in new[] { lado, -lado })
                    foreach (var sx in new[] { 1, -1 }) cands.Add(Caixa(ld, sx, k));
            var c = cands.FirstOrDefault(q => Livre(q.r));
            if (c.r.MaxPoint.X == 0 && c.r.MinPoint.X == 0) c = cands[0];
            ocupadas.Add(c.r);
            var (xp, yp) = W(c.dx, c.dy); var (xq, yq) = W(c.dx + 2 * P * c.sx, c.dy);
            d.Linha(x, y, xp, yp, Folhas.CorTexto, LineWeight.LineWeight013);
            d.Linha(xp, yp, xq, yq, Folhas.CorTexto, LineWeight.LineWeight013);
            double y0b = c.dy > 0 ? c.dy - 0.9 * P : c.dy - alt + 1.5 * P;
            for (int i = 0; i < linhas.Length; i++)
            {
                // sempre alinhado à esquerda (texto rodado e alinhado à direita é mal desenhado por alguns visualizadores)
                double li = Folhas.LarguraTexto(linhas[i], 1.8 * P) * 0.85;
                var (tx, ty) = W(c.dx + 2.5 * P * c.sx - (c.sx > 0 ? 0 : li), y0b + (linhas.Length - 1 - i) * 2.4 * P);
                d.Texto(linhas[i], tx, ty, 1.8 * P, rot, AttachmentPoint.BottomLeft, cores[Math.Min(i, cores.Length - 1)]);
            }
        }

        public static IEnumerable<(double x, double y)> Circulo(double cx, double cy, double r, int n = 24) =>
            Enumerable.Range(0, n).Select(i => (cx + r * Math.Cos(i * 2 * Math.PI / n), cy + r * Math.Sin(i * 2 * Math.PI / n)));

        /// Retângulo rodado (centro, comprimento ao longo do ângulo, largura).
        public static List<(double x, double y)> Ret(double cx, double cy, double ang, double comp, double larg)
        {
            double c = Math.Cos(ang), s = Math.Sin(ang), a = comp / 2, b = larg / 2;
            return new() { (cx - c * a + s * b, cy - s * a - c * b), (cx + c * a + s * b, cy + s * a - c * b), (cx + c * a - s * b, cy + s * a + c * b), (cx - c * a - s * b, cy - s * a + c * b) };
        }
    }
}
