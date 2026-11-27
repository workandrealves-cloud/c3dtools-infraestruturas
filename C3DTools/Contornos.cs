using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using P = C3DTools.Geom2D.P;
using Ent = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace C3DTools
{
    /// <summary>
    /// Contornos fechados de uma layer, como os desenha a arquitetura: polilinhas fechadas (leves ou antigas) e, sobretudo,
    /// linhas soltas, arcos e polilinhas abertas que só em conjunto fecham os lotes (a frente numa linha comprida, as
    /// divisórias a acabar sobre ela em T). As linhas soltas transformam-se num grafo plano (pontas próximas juntas, linhas
    /// partidas nos cruzamentos e nas ligações em T, folgas pequenas fechadas no prolongamento da linha) e os contornos
    /// são as faces desse grafo. Lotes() aplica depois os filtros comuns (edifícios dentro dos lotes, quarteirões, faixas).
    /// </summary>
    public static class Contornos
    {
        const double Tol = 0.10;       // m: pontas a menos disto juntam-se; ponta a menos disto de uma linha liga-se em T
        const double Folga = 0.5;      // m: folga máxima fechada a partir de uma ponta solta
        const double AreaMin = 20;     // m²: faces menores (cotagens, setas, pormenores) não são contornos
        const double Flecha = 0.02;    // m: erro máximo das cordas que aproximam os arcos
        const double CompMax = 2000;   // m: linhas mais compridas não são de lotes (e não entram no índice)

        public class Leitura
        {
            public List<List<P>> Contornos = new();   // fechados, primeiro ponto repetido no fim
            public HashSet<int> DeLinhas = new();      // índices dos contornos formados por linhas soltas
            public string Inventario = "";
        }

        /// Contornos fechados da layer (polilinhas fechadas e faces das linhas soltas); círculos não contam.
        public static Leitura Ler(Database db, Transaction tr, string camada)
        {
            var r = new Leitura(); var fechados = r.Contornos; var segs = new List<(P a, P b)>();
            var conta = new Dictionary<string, int>();
            void Contar(string k) => conta[k] = conta.GetValueOrDefault(k) + 1;
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            int longas = 0;
            foreach (ObjectId id in ms)
            {
                string dxf = id.ObjectClass.DxfName;
                if (dxf != "LWPOLYLINE" && dxf != "LINE" && dxf != "POLYLINE" && dxf != "ARC" && dxf != "CIRCLE") continue;
                Ent e; try { e = tr.GetObject(id, OpenMode.ForRead) as Ent; } catch { continue; }
                if (e == null || !e.Layer.Equals(camada, StringComparison.OrdinalIgnoreCase)) continue;
                switch (e)
                {
                    case Polyline pl:
                    {
                        var pts = PontosPolilinha(pl);
                        bool fechada = pl.Closed || (pts.Count > 2 && Geom2D.Dist(pts[0], pts[^1]) < 0.01);
                        if (fechada && pts.Count >= 3) { Fechar(pts); fechados.Add(pts); Contar("polilinhas fechadas"); }
                        else { Segmentos(pts, segs); Contar("polilinhas abertas"); }
                        break;
                    }
                    case Line ln:
                        segs.Add((new P(ln.StartPoint.X, ln.StartPoint.Y), new P(ln.EndPoint.X, ln.EndPoint.Y))); Contar("linhas"); break;
                    case Arc ar:
                        Segmentos(PontosArco(ar), segs); Contar("arcos"); break;
                    case Circle:
                        Contar("círculos (ignorados)"); break;
                    case Polyline2d or Polyline3d:
                    {
                        var (pts, fechada) = PontosAntiga(e, tr);
                        if (pts.Count < 2) break;
                        if ((fechada || (pts.Count > 2 && Geom2D.Dist(pts[0], pts[^1]) < 0.01)) && pts.Count >= 3) { Fechar(pts); fechados.Add(pts); Contar("polilinhas antigas fechadas"); }
                        else { Segmentos(pts, segs); Contar("polilinhas antigas abertas"); }
                        break;
                    }
                }
            }
            longas = segs.RemoveAll(s => Geom2D.Dist(s.a, s.b) > CompMax);
            // faces das linhas soltas, com as arestas das polilinhas fechadas (lotes meio em polilinhas, meio em linhas);
            // a face que coincide com uma polilinha fechada (área a ± 5 %) já está contada
            if (segs.Count >= 3)
            {
                var originais = fechados.ToList(); var areaOrig = originais.Select(Area).ToList();
                var todos = new List<(P, P)>(segs);
                foreach (var f in originais) for (int i = 0; i + 1 < f.Count; i++) todos.Add((f[i], f[i + 1]));
                foreach (var face in Faces(todos))
                {
                    var pi = Arruamentos.PontoInterior(face); double a = Area(face);
                    if (originais.Where((f, k) => Math.Abs(areaOrig[k] - a) <= 0.05 * a && Geom2D.Dentro(f, pi)).Any()) continue;
                    r.DeLinhas.Add(fechados.Count); fechados.Add(face);
                }
            }
            r.Inventario = conta.Count == 0 ? "layer vazia ou inexistente" : string.Join(", ", conta.Select(kv => $"{kv.Value} {kv.Key}"));
            if (r.DeLinhas.Count > 0) r.Inventario += $"; {r.DeLinhas.Count} contorno(s) fechado(s) formados por linhas soltas";
            if (longas > 0) r.Inventario += $"; {longas} linha(s) com mais de {CompMax:F0} m ignoradas";
            return r;
        }

        public static double Area(List<P> q) { double a = 0; for (int i = 0; i + 1 < q.Count; i++) a += q[i].X * q[i + 1].Y - q[i + 1].X * q[i].Y; return Math.Abs(a) / 2; }
        static double Perimetro(List<P> q) { double s = 0; for (int i = 0; i + 1 < q.Count; i++) s += Geom2D.Dist(q[i], q[i + 1]); return s; }

        /// Lotes entre os contornos: sem os pequenos (≤ 1 m²) e as faixas estreitas (área/perímetro < 1 m: paredes duplas,
        /// passeios desenhados na layer); um contorno que tem outros dentro é um quarteirão / limite (sai ele) se esses
        /// cobrem a maior parte (≥ 60 %) da sua área; senão são edifícios ou anexos dentro do lote (saem eles).
        public static List<int> Lotes(List<List<P>> polis, out int ignorados)
        {
            var areas = polis.Select(Area).ToList();
            var ok = polis.Select((p, i) => areas[i] > 1.0 && areas[i] / Math.Max(1e-9, Perimetro(p)) >= 1.0).ToList();
            var interior = polis.Select(Arruamentos.PontoInterior).ToList();
            var tirar = new HashSet<int>();
            for (int i = 0; i < polis.Count; i++)
            {
                if (!ok[i]) continue;
                var filhos = Enumerable.Range(0, polis.Count).Where(j => j != i && ok[j] && areas[i] > areas[j] * 1.05 && Geom2D.Dentro(polis[i], interior[j])).ToList();
                if (filhos.Count == 0) continue;
                if (filhos.Sum(j => areas[j]) >= 0.6 * areas[i]) tirar.Add(i);    // quarteirão ou limite na layer dos lotes
                else foreach (int j in filhos) tirar.Add(j);                       // edifícios / anexos dentro do lote
            }
            var res = Enumerable.Range(0, polis.Count).Where(i => ok[i] && !tirar.Contains(i)).ToList();
            ignorados = polis.Count - res.Count;
            return res;
        }

        static void Fechar(List<P> pts) { if (Geom2D.Dist(pts[0], pts[^1]) > 1e-6) pts.Add(pts[0]); else pts[^1] = pts[0]; }
        static void Segmentos(List<P> pts, List<(P, P)> segs) { for (int i = 0; i + 1 < pts.Count; i++) if (Geom2D.Dist(pts[i], pts[i + 1]) > 1e-6) segs.Add((pts[i], pts[i + 1])); }

        /// Número de cordas para um arco de raio r e ângulo th com erro (flecha) ≤ 2 cm.
        static int Cordas(double r, double th)
        {
            double c = 1 - Flecha / Math.Max(r, Flecha * 1.01);
            double passo = 2 * Math.Acos(Math.Clamp(c, -1, 1));
            return Math.Clamp((int)Math.Ceiling(Math.Abs(th) / Math.Max(passo, 1e-6)), 2, 720);
        }

        static List<P> PontosArco(Arc ar)
        {
#if LT
            double a0 = ar.StartAngle, a1 = ar.EndAngle; if (a1 < a0) a1 += 2 * Math.PI;
            int n = Cordas(ar.Radius, a1 - a0);
            return Enumerable.Range(0, n + 1).Select(k => { double t = a0 + (a1 - a0) * k / n; return new P(ar.Center.X + ar.Radius * Math.Cos(t), ar.Center.Y + ar.Radius * Math.Sin(t)); }).ToList();
#else
            // pelo parâmetro da curva: em coordenadas do mundo, também para arcos espelhados (normal −Z)
            double t0 = ar.StartParam, t1 = ar.EndParam; int n = Cordas(ar.Radius, t1 - t0);
            return Enumerable.Range(0, n + 1).Select(k => { var q = ar.GetPointAtParameter(t0 + (t1 - t0) * k / n); return new P(q.X, q.Y); }).ToList();
#endif
        }

        /// Vértices de uma polilinha leve, com os arcos (bulge) aproximados por cordas com flecha ≤ 2 cm.
        public static List<P> PontosPolilinha(Polyline pl)
        {
            var r = new List<P>(); int n = pl.NumberOfVertices; int segs = pl.Closed ? n : n - 1;
            for (int i = 0; i < n; i++)
            {
                var a2 = pl.GetPoint2dAt(i); var a = new P(a2.X, a2.Y); r.Add(a);
                if (i >= segs) continue;
                double b = pl.GetBulgeAt(i); if (Math.Abs(b) < 1e-9) continue;
                var c2 = pl.GetPoint2dAt((i + 1) % n); r.AddRange(Arco(a, new P(c2.X, c2.Y), b));
            }
            return r;
        }

        /// Pontos intermédios do arco de a para c com bulge b (sem os extremos).
        static IEnumerable<P> Arco(P a, P c, double b)
        {
            double corda = Geom2D.Dist(a, c); if (corda < 1e-9) yield break;
            double th = 4 * Math.Atan(b);                               // ângulo ao centro com sinal (+ = anti-horário)
            var mid = (a + c) * 0.5; var u = (c - a).Unit; var esq = new P(-u.Y, u.X);
            var cen = mid + esq * (corda * (1 - b * b) / (4 * b));
            double r = Geom2D.Dist(cen, a), a0 = Math.Atan2(a.Y - cen.Y, a.X - cen.X);
            int n = Cordas(r, th);
            for (int k = 1; k < n; k++) { double t = a0 + th * k / n; yield return new P(cen.X + r * Math.Cos(t), cen.Y + r * Math.Sin(t)); }
        }

        /// Vértices de uma polilinha antiga (POLYLINE 2D ou 3D; sem os vértices de controlo das splines) e se está fechada.
        static (List<P> pts, bool fechada) PontosAntiga(Ent e, Transaction tr)
        {
            var vs = new List<(P p, double b)>(); bool fechada = false;
#if LT
            if (e is Polyline2d p2) { fechada = p2.Closed; vs.AddRange(p2.Vertices.Select(v => (new P(v.p.X, v.p.Y), v.b))); }
            else if (e is Polyline3d p3) { fechada = p3.Closed; vs.AddRange(p3.Vertices.Select(v => (new P(v.p.X, v.p.Y), 0.0))); }
#else
            if (e is Polyline2d p2)
            {
                fechada = p2.Closed;
                foreach (ObjectId v in p2)
                    if (tr.GetObject(v, OpenMode.ForRead) is Vertex2d vx && vx.VertexType != Vertex2dType.SplineControlVertex)
                    { var w = p2.VertexPosition(vx); vs.Add((new P(w.X, w.Y), vx.Bulge)); }
            }
            else if (e is Polyline3d p3)
            {
                fechada = p3.Closed;
                foreach (ObjectId v in p3)
                    if (tr.GetObject(v, OpenMode.ForRead) is PolylineVertex3d vx && vx.VertexType != Vertex3dType.ControlVertex)
                        vs.Add((new P(vx.Position.X, vx.Position.Y), 0.0));
            }
#endif
            var r = new List<P>();
            for (int i = 0; i < vs.Count; i++)
            {
                r.Add(vs[i].p);
                if (Math.Abs(vs[i].b) > 1e-9 && (i + 1 < vs.Count || fechada)) r.AddRange(Arco(vs[i].p, vs[(i + 1) % vs.Count].p, vs[i].b));
            }
            return (r, fechada);
        }

        // ------------------------------------------------------------------ faces de um conjunto de segmentos

        /// Índice espacial de segmentos em células de 'c' m (cada segmento nas células que atravessa).
        sealed class Indice
        {
            readonly double c; readonly Dictionary<(long, long), List<int>> m = new();
            public Indice(double cel) { c = cel; }
            public void Por(int id, P a, P b)
            {
                int n = Math.Max(1, (int)Math.Ceiling(Geom2D.Dist(a, b) / (c / 2)));
                var vistos = new HashSet<(long, long)>();
                for (int k = 0; k <= n; k++)
                {
                    var q = a + (b - a) * ((double)k / n);
                    long cx = (long)Math.Floor(q.X / c), cy = (long)Math.Floor(q.Y / c);
                    for (long x = cx - 1; x <= cx + 1; x++) for (long y = cy - 1; y <= cy + 1; y++)
                        if (vistos.Add((x, y))) { if (!m.TryGetValue((x, y), out var l)) m[(x, y)] = l = new(); l.Add(id); }
                }
            }
            public IEnumerable<int> Perto(P p)
            {
                if (m.TryGetValue(((long)Math.Floor(p.X / c), (long)Math.Floor(p.Y / c)), out var l)) foreach (int i in l) yield return i;
            }
            public IEnumerable<List<int>> Celulas => m.Values;
        }

        /// Faces limitadas (contornos fechados, sentido anti-horário, primeiro ponto repetido) do grafo plano dos segmentos.
        public static List<List<P>> Faces(List<(P a, P b)> segs)
        {
            // 1. pontas próximas juntam-se (grelha de Tol)
            var nos = new List<P>(); var grelha = new Dictionary<(long, long), List<int>>();
            int No(P p)
            {
                long cx = (long)Math.Floor(p.X / Tol), cy = (long)Math.Floor(p.Y / Tol);
                for (long a = cx - 1; a <= cx + 1; a++) for (long b = cy - 1; b <= cy + 1; b++)
                    if (grelha.TryGetValue((a, b), out var l)) foreach (int k in l) if (Geom2D.Dist(nos[k], p) <= Tol) return k;
                nos.Add(p); if (!grelha.TryGetValue((cx, cy), out var m)) grelha[(cx, cy)] = m = new(); m.Add(nos.Count - 1);
                return nos.Count - 1;
            }
            var arestas = segs.Select(s => (a: No(s.a), b: No(s.b))).Where(s => s.a != s.b).Distinct().ToList();

            // 2. cada segmento parte-se nos nós que lhe ficam em cima (ligações em T) e nos cruzamentos com outros
            var cortes = arestas.Select(_ => new List<int>()).ToList();
            var idx = new Indice(10);
            for (int i = 0; i < arestas.Count; i++) idx.Por(i, nos[arestas[i].a], nos[arestas[i].b]);
            var pares = new HashSet<(int, int)>();
            foreach (var l in idx.Celulas)
                for (int u = 0; u < l.Count; u++) for (int v = u + 1; v < l.Count; v++) pares.Add(l[u] < l[v] ? (l[u], l[v]) : (l[v], l[u]));
            foreach (var (i, j) in pares)
            {
                var (a, b) = arestas[i]; var (c, d) = arestas[j];
                foreach (var (n, s) in new[] { (c, i), (d, i), (a, j), (b, j) })
                {
                    var (s0, s1) = (nos[arestas[s].a], nos[arestas[s].b]);
                    if (n == arestas[s].a || n == arestas[s].b) continue;
                    double t = Param(s0, s1, nos[n]);
                    if (t > 1e-6 && t < 1 - 1e-6 && Geom2D.Dist(nos[n], s0 + (s1 - s0) * t) <= Tol) cortes[s].Add(n);
                }
                if (a == c || a == d || b == c || b == d) continue;
                if (Cruzam(nos[a], nos[b], nos[c], nos[d], out var x))
                {
                    int k = No(x);
                    if (k != a && k != b) cortes[i].Add(k);
                    if (k != c && k != d) cortes[j].Add(k);
                }
            }
            var viz = new Dictionary<int, HashSet<int>>();
            void Ligar(int a, int b)
            {
                if (a == b) return;
                if (!viz.TryGetValue(a, out var va)) viz[a] = va = new(); va.Add(b);
                if (!viz.TryGetValue(b, out var vb)) viz[b] = vb = new(); vb.Add(a);
            }
            void Desligar(int a, int b) { viz[a].Remove(b); viz[b].Remove(a); }
            for (int i = 0; i < arestas.Count; i++)
            {
                var (a, b) = arestas[i]; var (pa, pb) = (nos[a], nos[b]);
                var seq = new List<int> { a }; seq.AddRange(cortes[i].Distinct().OrderBy(n => Param(pa, pb, nos[n]))); seq.Add(b);
                for (int k = 0; k + 1 < seq.Count; k++) Ligar(seq[k], seq[k + 1]);
            }

            // 3a. folgas até 0,5 m: a ponta solta prolonga-se (cone de 60° em torno da sua direção) até à ponta solta ou à
            // linha mais próxima, sem atravessar outra linha
            var lista = viz.SelectMany(kv => kv.Value.Where(v => kv.Key < v).Select(v => (a: kv.Key, b: v))).ToList();
            var idxA = new Indice(2);
            for (int i = 0; i < lista.Count; i++) idxA.Por(i, nos[lista[i].a], nos[lista[i].b]);
            bool Viva((int a, int b) e) => viz.TryGetValue(e.a, out var s) && s.Contains(e.b);
            void Juntar(int a, int b) { lista.Add((a, b)); idxA.Por(lista.Count - 1, nos[a], nos[b]); Ligar(a, b); }
            bool Atravessa(P p, P q, int n)
            {
                foreach (int i in idxA.Perto(p).Concat(idxA.Perto(q)).Distinct())
                {
                    var e = lista[i]; if (!Viva(e) || e.a == n || e.b == n) continue;
                    if (Cruzam(p, q, nos[e.a], nos[e.b], out _)) return true;
                }
                return false;
            }
            var soltas = viz.Where(kv => kv.Value.Count == 1).Select(kv => kv.Key).ToList();
            var gSoltas = new Indice(2);
            for (int i = 0; i < soltas.Count; i++) gSoltas.Por(i, nos[soltas[i]], nos[soltas[i]]);
            var feitas = new HashSet<int>();
            foreach (int n in soltas)
            {
                if (feitas.Contains(n) || viz[n].Count != 1) continue;
                int viz1 = viz[n].First(); var dir = (nos[n] - nos[viz1]).Unit; var pn = nos[n];
                bool NoCone(P q) { var v = q - pn; double l = v.Len; return l < Tol || (v.X * dir.X + v.Y * dir.Y) / l >= 0.5; }
                double dm = Folga + 1e-9; Action fazer = null;
                foreach (int k in gSoltas.Perto(pn))
                {
                    int m = soltas[k];
                    if (m == n || feitas.Contains(m) || viz[n].Contains(m) || viz[m].Count != 1) continue;
                    double d = Geom2D.Dist(pn, nos[m]);
                    if (d < dm && NoCone(nos[m]) && !Atravessa(pn, nos[m], n)) { dm = d; int mm = m; fazer = () => { Ligar(n, mm); feitas.Add(mm); }; }
                }
                foreach (int i in idxA.Perto(pn).Distinct().ToList())
                {
                    var e = lista[i]; if (!Viva(e) || e.a == n || e.b == n || viz[n].Contains(e.a) || viz[n].Contains(e.b)) continue;
                    var (pa, pb) = (nos[e.a], nos[e.b]);
                    // pé da perpendicular e interseção do prolongamento com a linha; fica o mais próximo dentro do cone
                    var cand = new List<P>();
                    double t = Math.Clamp(Param(pa, pb, pn), 0, 1); cand.Add(pa + (pb - pa) * t);
                    if (Cruzam(pn, pn + dir * Folga, pa, pb, out var xr)) cand.Add(xr);
                    foreach (var q in cand)
                    {
                        double d = Geom2D.Dist(pn, q);
                        if (d >= dm || !NoCone(q) || Atravessa(pn, q, n)) continue;
                        dm = d; var ee = e; var qq = q;
                        fazer = () =>
                        {
                            int k = Geom2D.Dist(qq, nos[ee.a]) <= Tol ? ee.a : Geom2D.Dist(qq, nos[ee.b]) <= Tol ? ee.b : -1;
                            if (k < 0 && Viva(ee)) { nos.Add(qq); k = nos.Count - 1; Desligar(ee.a, ee.b); Juntar(ee.a, k); Juntar(k, ee.b); }
                            if (k >= 0) Juntar(n, k);
                        };
                    }
                }
                if (fazer != null) { fazer(); feitas.Add(n); }
            }

            // 3b. pontas soltas (grau 1) e pontes (ligações de um só lado, ex.: edifício ligado ao lote por uma linha)
            // saem, repetidamente: não limitam nenhuma face
            while (true)
            {
                var fila = new Queue<int>(viz.Where(kv => kv.Value.Count <= 1).Select(kv => kv.Key));
                while (fila.Count > 0)
                {
                    int n = fila.Dequeue(); if (!viz.TryGetValue(n, out var vn) || vn.Count > 1) continue;
                    foreach (int m in vn.ToList()) { viz[m].Remove(n); if (viz[m].Count <= 1) fila.Enqueue(m); }
                    viz.Remove(n);
                }
                var pontes = Pontes(viz);
                if (pontes.Count == 0) break;
                foreach (var (a, b) in pontes) Desligar(a, b);
            }

            // 4. faces: em cada nó, as saídas por ângulo; a seguir a u→v vem a saída de v imediatamente no sentido
            // horário de v→u (a face fica à esquerda); as faces limitadas têm área positiva
            var ordem = viz.ToDictionary(kv => kv.Key, kv => kv.Value.OrderBy(m => Math.Atan2(nos[m].Y - nos[kv.Key].Y, nos[m].X - nos[kv.Key].X)).ToList());
            var visto = new HashSet<(int, int)>(); var res = new List<List<P>>();
            foreach (var (u0, lst) in ordem)
                foreach (int v0 in lst)
                {
                    if (visto.Contains((u0, v0))) continue;
                    var ciclo = new List<int>(); int u = u0, v = v0; bool ok = true;
                    while (visto.Add((u, v)))
                    {
                        ciclo.Add(u);
                        var sv = ordem[v]; int k = sv.IndexOf(u);
                        int w = sv[(k - 1 + sv.Count) % sv.Count];
                        u = v; v = w;
                        if (ciclo.Count > 100000) { ok = false; break; }
                    }
                    if (!ok || u != u0 || v != v0 || ciclo.Count < 3) continue;
                    var pol = ciclo.Select(n => nos[n]).ToList(); pol.Add(pol[0]);
                    double area = 0; for (int i = 0; i + 1 < pol.Count; i++) area += pol[i].X * pol[i + 1].Y - pol[i + 1].X * pol[i].Y;
                    if (area / 2 >= AreaMin) res.Add(pol);
                }
            return res;
        }

        /// Pontes do grafo (arestas cuja remoção o desliga), por Tarjan iterativo.
        static List<(int, int)> Pontes(Dictionary<int, HashSet<int>> viz)
        {
            var disc = new Dictionary<int, int>(); var low = new Dictionary<int, int>(); var res = new List<(int, int)>(); int t = 0;
            foreach (int raiz in viz.Keys)
            {
                if (disc.ContainsKey(raiz)) continue;
                var pilha = new Stack<(int n, int pai, IEnumerator<int> it)>();
                disc[raiz] = low[raiz] = t++; pilha.Push((raiz, -1, viz[raiz].ToList().GetEnumerator()));
                while (pilha.Count > 0)
                {
                    var (n, pai, it) = pilha.Peek();
                    if (it.MoveNext())
                    {
                        int m = it.Current; if (m == pai) continue;
                        if (disc.TryGetValue(m, out int dm)) { low[n] = Math.Min(low[n], dm); continue; }
                        disc[m] = low[m] = t++; pilha.Push((m, n, viz[m].ToList().GetEnumerator()));
                    }
                    else
                    {
                        pilha.Pop();
                        if (pai >= 0) { low[pai] = Math.Min(low[pai], low[n]); if (low[n] > disc[pai]) res.Add((pai, n)); }
                    }
                }
            }
            return res;
        }

        static double Param(P a, P b, P p) { var d = b - a; double l2 = d.X * d.X + d.Y * d.Y; return l2 < 1e-18 ? 0 : ((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / l2; }

        static bool Cruzam(P a, P b, P c, P d, out P x)
        {
            x = default;
            double r1 = b.X - a.X, r2 = b.Y - a.Y, s1 = d.X - c.X, s2 = d.Y - c.Y, den = r1 * s2 - r2 * s1;
            if (Math.Abs(den) < 1e-12) return false;
            double t = ((c.X - a.X) * s2 - (c.Y - a.Y) * s1) / den, u = ((c.X - a.X) * r2 - (c.Y - a.Y) * r1) / den;
            if (t <= 1e-9 || t >= 1 - 1e-9 || u <= 1e-9 || u >= 1 - 1e-9) return false;
            x = new P(a.X + r1 * t, a.Y + r2 * t); return true;
        }
    }
}
