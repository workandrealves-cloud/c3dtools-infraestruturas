using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using P = C3DTools.Geom2D.P;

namespace C3DTools
{
    /// <summary>
    /// Deduz os eixos dos arruamentos novos a partir da planta dos lotes (sem a API do AutoCAD).
    /// O espaço livre entre frentes de lotes que se olham, com largura entre o mínimo e o máximo de um arruamento,
    /// é o canal da rua; o eixo é a linha média desse canal (esqueleto calculado numa grelha de 0,5 m com o lote mais
    /// próximo de cada célula). Cruzamentos acertados pela interseção das direções das ruas que lá chegam.
    /// Os eixos saem ordenados como os comandos de cálculo os querem: a raiz começa na via existente e cada filho
    /// começa sobre o arruamento de que deriva; uma rua que fecha um anel termina sobre outra.
    /// </summary>
    public static class Arruamentos
    {
        public class Saida
        {
            public readonly List<List<P>> Eixos = new();
            public readonly List<double> Larguras = new();
            public readonly List<string> Lido = new(), Avisos = new(), Regras = new();
        }

        static string N(double v, int d = 1) => v.ToString("N" + d, CultureInfo.GetCultureInfo("pt-PT"));

        /// <param name="lotes">polígonos dos lotes (fechados)</param>
        /// <param name="obstaculos">limite da operação, zonas verdes, parcelas cedidas: o espaço entre estes e os lotes também pode ser rua</param>
        /// <param name="existentes">eixos das vias existentes: a rede liga-se a elas e não se duplicam</param>
        /// <param name="ligacao">ponto de ligação à via existente indicado pelo projetista (opcional)</param>
        /// <param name="meiaLargura">meia largura do perfil tipo (faixa/2 + passeio): afastamento do eixo às frentes nas ruas com lotes de um só lado</param>
        public static Saida Deduzir(List<List<P>> lotes, List<List<P>> obstaculos, List<List<P>> existentes, P? ligacao, double larguraMin, double larguraMax, double meiaLargura)
        {
            lotes = lotes.Where(l => l.Count >= 3).Select(Fechar).ToList();
            obstaculos ??= new(); existentes ??= new();
            if (lotes.Count < 2) { var o0 = new Saida(); o0.Avisos.Add("São precisos pelo menos 2 lotes para deduzir os arruamentos."); return o0; }
            double hMax = larguraMax / 2, h = meiaLargura;
            var cen = lotes.Select(PontoInterior).ToList();
            var perto = Enumerable.Range(0, lotes.Count).Where(i => Enumerable.Range(0, lotes.Count).Any(j => j != i && Geom2D.Dist(cen[i], cen[j]) < 300)).ToList();
            int isolados = lotes.Count - perto.Count;
            if (isolados > 0 && perto.Count >= 2) lotes = perto.Select(i => lotes[i]).ToList(); else isolados = 0;
            var o = Nucleo(lotes, obstaculos, new(), new(), existentes, ligacao, larguraMin, larguraMax);
            // lotes sem frente para nenhuma rua (ruas com lotes de um só lado): frente oposta virtual a 2 × meia largura e nova dedução
            var semRua = SemRua(lotes, o.Eixos, existentes, hMax);
            if (semRua.Count > 0)
            {
                var virt = FrentesVirtuais(lotes, obstaculos, existentes, semRua, h);
                if (virt.Count > 0 || obstaculos.Count > 0)
                {
                    var o2 = Nucleo(lotes, obstaculos, virt, semRua.ToHashSet(), existentes, ligacao, larguraMin, larguraMax);
                    int sem2 = SemRua(lotes, o2.Eixos, existentes, hMax).Count;
                    if (sem2 < semRua.Count)
                    {
                        o = o2;
                        o.Lido.Add($"{semRua.Count - sem2} lote(s) sem lotes em frente (ruas com lotes de um só lado): eixo a {N(h, 2)} m da frente (meia largura do perfil tipo).");
                        o.Regras.Add($"Cada lote tem frente para um arruamento: nos lotes sem outros em frente, o eixo fica a {N(h, 2)} m da frente livre (a virada para o resto do loteamento) | P (todos os processos analisados; frente para via pública)");
                        o.Avisos.Add($"{semRua.Count - sem2} lote(s) ficaram servidos por arruamentos com lotes de um só lado, traçados pela regra da meia largura: confirma o lado da frente e a largura (indica o limite da operação ou as zonas verdes para o programa usar o espaço real).");
                    }
                }
                int sem = SemRua(lotes, o.Eixos, existentes, hMax).Count;
                if (sem > 0) o.Avisos.Add($"{sem} lote(s) continuam sem frente para nenhuma rua (interiores ou rodeados por outros lotes): desenha o acesso em EIXO_ESTRADA.");
            }
            if (isolados > 0) o.Avisos.Add($"{isolados} contorno(s) da layer dos lotes a mais de 300 m de qualquer outro lote ficaram de fora da dedução dos arruamentos.");
            return o;
        }

        /// Ponto garantidamente dentro do polígono (o centróide dos vértices pode cair fora em lotes em L ou em bandeira).
        public static P PontoInterior(List<P> poli)
        {
            var c = Geom2D.Centroide(poli); if (Geom2D.Dentro(poli, c)) return c;
            double y = c.Y; var xs = new List<double>();
            for (int k = 0; k + 1 < poli.Count; k++) { var a = poli[k]; var b = poli[k + 1]; if ((a.Y > y) != (b.Y > y)) xs.Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X)); }
            xs.Sort();
            if (xs.Count >= 2) { int m = 0; double w = 0; for (int k = 0; k + 1 < xs.Count; k += 2) if (xs[k + 1] - xs[k] > w) { w = xs[k + 1] - xs[k]; m = k; } return new P((xs[m] + xs[m + 1]) / 2, y); }
            return c;
        }

        const int VIRT = -1_000_000;      // dono das fontes das frentes virtuais: VIRT − índice do lote

        /// <param name="comObst">lotes para os quais o espaço até um obstáculo (limite, zona verde) pode ser rua: só os que não têm outra</param>
        static Saida Nucleo(List<List<P>> lotes, List<List<P>> obstaculos, List<(int lote, P a, P b)> virtuais, HashSet<int> comObst, List<List<P>> existentes, P? ligacao, double larguraMin, double larguraMax)
        {
            var o = new Saida();

            // ---------- grelha
            double minX = lotes.SelectMany(l => l).Min(p => p.X), maxX = lotes.SelectMany(l => l).Max(p => p.X);
            double minY = lotes.SelectMany(l => l).Min(p => p.Y), maxY = lotes.SelectMany(l => l).Max(p => p.Y);
            double marg = larguraMax / 2 + 6; minX -= marg; minY -= marg; maxX += marg; maxY += marg;
            double g = 0.5;
            while ((maxX - minX) / g * ((maxY - minY) / g) > 6e6) g *= 1.5;
            if (g > 0.51) o.Avisos.Add($"Planta de lotes muito extensa ({N(maxX - minX, 0)} × {N(maxY - minY, 0)} m): grelha de {N(g, 2)} m em vez de 0,50 m - eixos menos rigorosos; confirma se a layer dos lotes não tem contornos longe do loteamento.");
            int nx = (int)Math.Ceiling((maxX - minX) / g), ny = (int)Math.Ceiling((maxY - minY) / g);
            P C(int ix, int iy) => new(minX + (ix + 0.5) * g, minY + (iy + 0.5) * g);

            // ---------- ocupado (dentro de lotes ou de obstáculos fechados)
            var ocup = new bool[nx * ny];
            void Preencher(List<P> poli)
            {
                var xs = new List<double>();
                for (int iy = 0; iy < ny; iy++)
                {
                    double y = minY + (iy + 0.5) * g; xs.Clear();
                    for (int k = 0; k + 1 < poli.Count; k++)
                    {
                        var a = poli[k]; var b = poli[k + 1];
                        if ((a.Y > y) != (b.Y > y)) xs.Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X));
                    }
                    xs.Sort();
                    for (int k = 0; k + 1 < xs.Count; k += 2)
                    {
                        int i0 = Math.Max(0, (int)Math.Ceiling((xs[k] - minX) / g - 0.5)), i1 = Math.Min(nx - 1, (int)Math.Floor((xs[k + 1] - minX) / g - 0.5));
                        for (int ix = i0; ix <= i1; ix++) ocup[iy * nx + ix] = true;
                    }
                }
            }
            foreach (var l in lotes) Preencher(l);
            // obstáculos fechados ocupam o interior (zona verde, cedência); um limite que envolve lotes fica só como contorno
            var obstFech = obstaculos.Where(f => f.Count >= 4 && Geom2D.Dist(f[0], f[^1]) < 0.01 && !lotes.Any(l => Geom2D.Dentro(f, PontoInterior(l)))).ToList();
            foreach (var f in obstFech) Preencher(f);

            // ---------- fontes: contornos dos lotes e dos obstáculos a cada 0,25 m (dono ≥ 0 = lote; < 0 = obstáculo)
            var src = new List<P>(); var dono = new List<int>();
            void Fontes(List<P> pl, int d)
            {
                for (int k = 0; k + 1 < pl.Count; k++)
                {
                    var a = pl[k]; var b = pl[k + 1]; double L = Geom2D.Dist(a, b); int n = Math.Max(1, (int)Math.Ceiling(L / 0.25));
                    for (int j = 0; j < n; j++) { src.Add(a + (b - a) * (j / (double)n)); dono.Add(d); }
                }
            }
            for (int i = 0; i < lotes.Count; i++) Fontes(lotes[i], i);
            for (int i = 0; i < obstaculos.Count; i++) Fontes(obstaculos[i], -1 - i);
            foreach (var (l, a, b) in virtuais) Fontes(new List<P> { a, b }, VIRT - l);
            // lotes contíguos (a frente virtual de um lote também conta para os vizinhos da mesma fila)
            var viz = new Dictionary<int, HashSet<int>>();
            foreach (var l in virtuais.Select(v => v.lote).Distinct())
                viz[l] = Enumerable.Range(0, lotes.Count).Where(j => j != l && lotes[l].Any(v => Geom2D.Projetar(lotes[j], v).d < 0.5)).ToHashSet();

            // ---------- fonte mais próxima de cada célula (propagação em varrimentos, tipo 8SSEDT)
            var near = new int[nx * ny]; Array.Fill(near, -1);
            var d2 = new double[nx * ny]; Array.Fill(d2, double.MaxValue);
            for (int s = 0; s < src.Count; s++)
            {
                int ix = (int)((src[s].X - minX) / g), iy = (int)((src[s].Y - minY) / g);
                if (ix < 0 || iy < 0 || ix >= nx || iy >= ny) continue;
                int c = iy * nx + ix; double dd = Sq(C(ix, iy) - src[s]);
                if (dd < d2[c]) { d2[c] = dd; near[c] = s; }
            }
            void Tentar(int c, int ix, int iy, int jx, int jy)
            {
                if (jx < 0 || jy < 0 || jx >= nx || jy >= ny) return;
                int s = near[jy * nx + jx]; if (s < 0) return;
                double dd = Sq(C(ix, iy) - src[s]); if (dd < d2[c]) { d2[c] = dd; near[c] = s; }
            }
            for (int rep = 0; rep < 2; rep++)
            {
                for (int iy = 0; iy < ny; iy++)
                {
                    for (int ix = 0; ix < nx; ix++) { int c = iy * nx + ix; Tentar(c, ix, iy, ix - 1, iy); Tentar(c, ix, iy, ix - 1, iy - 1); Tentar(c, ix, iy, ix, iy - 1); Tentar(c, ix, iy, ix + 1, iy - 1); }
                    for (int ix = nx - 1; ix >= 0; ix--) Tentar(iy * nx + ix, ix, iy, ix + 1, iy);
                }
                for (int iy = ny - 1; iy >= 0; iy--)
                {
                    for (int ix = nx - 1; ix >= 0; ix--) { int c = iy * nx + ix; Tentar(c, ix, iy, ix + 1, iy); Tentar(c, ix, iy, ix + 1, iy + 1); Tentar(c, ix, iy, ix, iy + 1); Tentar(c, ix, iy, ix - 1, iy + 1); }
                    for (int ix = 0; ix < nx; ix++) Tentar(iy * nx + ix, ix, iy, ix - 1, iy);
                }
            }

            // ---------- crista: células livres cujas fontes e as da vizinha estão em lados opostos (frentes que se olham)
            double hMin = larguraMin / 2, hMax = larguraMax / 2;
            var crista = new bool[nx * ny];
            int[] vx = { 1, 0, 1, 1 }, vy = { 0, 1, 1, -1 };
            for (int iy = 0; iy < ny; iy++)
                for (int ix = 0; ix < nx; ix++)
                {
                    int c = iy * nx + ix; if (ocup[c] || near[c] < 0) continue;
                    double dc = Math.Sqrt(d2[c]);
                    for (int k = 0; k < 4; k++)
                    {
                        int jx = ix + vx[k], jy = iy + vy[k]; if (jx < 0 || jy < 0 || jx >= nx || jy >= ny) continue;
                        int n = jy * nx + jx; if (ocup[n] || near[n] < 0) continue;
                        int a = near[c], b = near[n]; int da = dono[a], db = dono[b];
                        if (da < 0 && db < 0) continue;                                              // só entre obstáculos: não é rua dos lotes
                        if ((da < 0 && da > VIRT && !comObst.Contains(db)) || (db < 0 && db > VIRT && !comObst.Contains(da))) continue;   // traseiras junto ao limite não são rua
                        if (da <= VIRT || db <= VIRT)
                        {   // frente virtual: só com o próprio lote ou os contíguos
                            int lv = da <= VIRT ? VIRT - da : VIRT - db, lr = da <= VIRT ? db : da;
                            if (lr != lv && !viz[lv].Contains(lr)) continue;
                        }
                        double dm = Math.Min(dc, Math.Sqrt(d2[n]));
                        if (dm < hMin || dm > hMax) continue;
                        if (Geom2D.Dist(src[a], src[b]) < 1.4 * dm) continue;                        // fontes do mesmo lado (ex.: estrema entre lotes vizinhos)
                        crista[dc >= Math.Sqrt(d2[n]) ? c : n] = true;
                    }
                }
            // vias existentes: o canal que elas ocupam não é arruamento novo
            int tiradas = 0;
            if (existentes.Count > 0)
                for (int iy = 0; iy < ny; iy++)
                    for (int ix = 0; ix < nx; ix++)
                    {
                        int c = iy * nx + ix; if (!crista[c]) continue;
                        var q = C(ix, iy); double dc = Math.Sqrt(d2[c]);
                        if (existentes.Any(e => e.Count >= 2 && Geom2D.Projetar(e, q).d < Math.Max(4.0, 0.6 * dc))) { crista[c] = false; tiradas++; }
                    }
            // fecha falhas de uma célula e afina para uma célula de largura
            crista = Fechar1(crista, nx, ny);
            Afinar(crista, nx, ny);

            // ---------- grafo de píxeis → troços entre nós (pontas e cruzamentos)
            int Viz(int c) { int ix = c % nx, iy = c / nx, n = 0; for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { if (dx == 0 && dy == 0) continue; int jx = ix + dx, jy = iy + dy; if (jx >= 0 && jy >= 0 && jx < nx && jy < ny && crista[jy * nx + jx]) n++; } return n; }
            IEnumerable<int> Vizinhas(int c) { int ix = c % nx, iy = c / nx; for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { if (dx == 0 && dy == 0) continue; int jx = ix + dx, jy = iy + dy; if (jx >= 0 && jy >= 0 && jx < nx && jy < ny && crista[jy * nx + jx]) yield return jy * nx + jx; } }
            var pix = Enumerable.Range(0, nx * ny).Where(c => crista[c]).ToList();
            var grau = pix.ToDictionary(c => c, Viz);
            // nós: píxeis de grau ≠ 2, agrupados quando contíguos (cruzamentos com vários píxeis)
            var noDe = new Dictionary<int, int>(); var nos = new List<List<int>>();
            foreach (var c in pix.Where(c => grau[c] != 2))
            {
                if (noDe.ContainsKey(c)) continue;
                var grupo = new List<int> { c }; noDe[c] = nos.Count;
                for (int k = 0; k < grupo.Count; k++)
                    foreach (var v in Vizinhas(grupo[k])) if (grau[v] != 2 && !noDe.ContainsKey(v)) { noDe[v] = nos.Count; grupo.Add(v); }
                nos.Add(grupo);
            }
            var arestas = new List<Aresta>(); var usado = new HashSet<int>();
            // segue uma cadeia de píxeis de grau 2 desde um nó até ao nó seguinte (nós contíguos já estão agrupados)
            void Tracar(int no, int c0, int v)
            {
                var cad = new List<int> { v }; usado.Add(v); int prev = c0, cur = v, fim = -1;
                for (int guarda = 0; guarda < nx * ny; guarda++)
                {
                    int nxt = -1;
                    foreach (var w in Vizinhas(cur))
                    {
                        if (w == prev) continue;
                        if (noDe.TryGetValue(w, out var nw)) { if (nw == no && cad.Count < 3) continue; fim = nw; break; }
                        if (!usado.Contains(w)) { nxt = w; break; }
                    }
                    if (fim >= 0 || nxt < 0) break;
                    prev = cur; cur = nxt; cad.Add(cur); usado.Add(cur);
                }
                if (fim < 0) return;
                var pts = new List<P> { Centro(nos[no]) }; pts.AddRange(cad.Select(c => C(c % nx, c / nx))); pts.Add(Centro(nos[fim]));
                arestas.Add(new Aresta { A = no, B = fim, Pl = pts, H = Mediana(cad.Select(c => Math.Sqrt(d2[c]))) });
            }
            P Centro(List<int> grupo) => new(grupo.Average(c => C(c % nx, c / nx).X), grupo.Average(c => C(c % nx, c / nx).Y));
            for (int no = 0; no < nos.Count; no++)
                foreach (var c in nos[no])
                    foreach (var v in Vizinhas(c))
                        if (!noDe.ContainsKey(v) && !usado.Contains(v)) Tracar(no, c, v);
            var NoPos = nos.Select(Centro).ToList();

            // ---------- limpeza: pontas curtas para dentro (esquinas, irregularidades das frentes) e pedaços soltos
            bool Aberta(int no, Aresta a)
            {   // a ponta abre para fora do conjunto de lotes? (raio de 15 m na direção da ponta sem tocar em lotes)
                var pl = a.A == no ? Enumerable.Reverse(a.Pl).ToList() : a.Pl;
                double Lp = Geom2D.Comprimento(pl); var u = (pl[^1] - Geom2D.PontoA(pl, Math.Max(0, Lp - 6))).Unit; var p0 = pl[^1];
                return !Corta(lotes, p0, p0 + u * 15);
            }
            arestas = Unir(arestas, NoPos.Count);
            for (int volta = 0; volta < 4; volta++)
            {
                var gr = Graus(arestas, NoPos.Count); bool mudou = false;
                foreach (var a in arestas.ToList())
                {
                    int folha = gr[a.A] == 1 ? a.A : gr[a.B] == 1 ? a.B : -1; if (folha < 0) continue;
                    int outro = folha == a.A ? a.B : a.A;
                    double La = Geom2D.Comprimento(a.Pl);
                    if (gr[outro] >= 3 && (La < 4 || (La < 12 && !Aberta(folha, a)))) { arestas.Remove(a); mudou = true; gr = Graus(arestas, NoPos.Count); }
                }
                arestas = Unir(arestas, NoPos.Count);
                if (!mudou) break;
            }
            arestas = Unir(arestas, NoPos.Count);
            // componentes pequenas
            foreach (var comp in Componentes(arestas, NoPos.Count))
                if (comp.Sum(a => Geom2D.Comprimento(a.Pl)) < 20) foreach (var a in comp) arestas.Remove(a);
            bool semCanais = arestas.Count == 0;
            string avisoSemCanais = null;
            if (semCanais)
            {
                avisoSemCanais = ($"Não encontrei canais de rua entre os lotes (frentes a {N(larguraMin)}–{N(larguraMax)} m umas das outras){(tiradas > 0 ? "; os que havia coincidem com as vias existentes" : "")}. Se os lotes só têm frente para vias existentes, desenha-as em EIXO_VIA_EXISTENTE; se há ruas com lotes de um só lado, indica o limite da operação ou as zonas verdes como obstáculos; ou desenha os eixos em EIXO_ESTRADA.");
            }

            // ---------- simplificação (degraus da grelha) e acerto dos cruzamentos
            foreach (var a in arestas) a.Pl = Douglas(a.Pl, 0.6);
            var gr2 = Graus(arestas, NoPos.Count);
            for (int no = 0; no < NoPos.Count; no++)
            {
                if (gr2[no] < 3) continue;
                var inc = arestas.Where(a => a.A == no || a.B == no).ToList();
                double R = inc.Max(a => a.H) + 1.0;
                var linhas = new List<(P p, P u)>();
                foreach (var a in inc)
                {
                    var pl = a.A == no ? a.Pl : Enumerable.Reverse(a.Pl).ToList(); double L = Geom2D.Comprimento(pl);
                    if (L < R + 3) continue;
                    var p1 = Geom2D.PontoA(pl, R); var p2 = Geom2D.PontoA(pl, Math.Min(L, R + 15));
                    linhas.Add((p1, (p2 - p1).Unit));
                }
                if (linhas.Count < 2) continue;
                // ponto que minimiza a soma dos quadrados das distâncias às direções das ruas
                double a11 = 0, a12 = 0, a22 = 0, b1 = 0, b2 = 0;
                foreach (var (p, u) in linhas) { double m11 = 1 - u.X * u.X, m12 = -u.X * u.Y, m22 = 1 - u.Y * u.Y; a11 += m11; a12 += m12; a22 += m22; b1 += m11 * p.X + m12 * p.Y; b2 += m12 * p.X + m22 * p.Y; }
                double det = a11 * a22 - a12 * a12; if (Math.Abs(det) < 1e-3) continue;
                var nv = new P((b1 * a22 - b2 * a12) / det, (a11 * b2 - a12 * b1) / det);
                if (Geom2D.Dist(nv, NoPos[no]) > Math.Max(3.0, R)) continue;
                NoPos[no] = nv;
                foreach (var a in inc)
                {
                    bool ini = a.A == no; var pl = ini ? a.Pl : Enumerable.Reverse(a.Pl).ToList(); double L = Geom2D.Comprimento(pl);
                    var resto = L > R + 0.5 ? Geom2D.Troco(pl, R, L) : new List<P> { pl[^1] };
                    var novo = new List<P> { nv }; novo.AddRange(resto);
                    a.Pl = ini ? novo : Enumerable.Reverse(novo).ToList();
                }
            }
            foreach (var a in arestas) { a.Pl = Douglas(Geom2D.Limpar(a.Pl, 0.05), 0.3); }

            // ---------- ramos que param pouco antes de outra rua: prolongados até ela (sem atravessar lotes)
            {
                var grL = Graus(arestas, NoPos.Count);
                for (int no = 0; no < NoPos.Count; no++)
                {
                    if (no >= grL.Length || grL[no] != 1) continue;
                    var a = arestas.FirstOrDefault(x => x.A == no || x.B == no); if (a == null) continue;
                    var pl = a.A == no ? Enumerable.Reverse(a.Pl).ToList() : a.Pl.ToList();       // termina na folha
                    double La = Geom2D.Comprimento(pl); if (La < 3) continue;
                    var p0 = pl[^1]; var u = (p0 - Geom2D.PontoA(pl, Math.Max(0, La - 6))).Unit;
                    double alcance = Math.Min(30, 2 * a.H + 15);
                    double dEx = double.MaxValue;                                                    // a via existente fica para o passo seguinte
                    foreach (var e in existentes) for (int k = 0; k + 1 < e.Count; k++)
                            if (Geom2D.Intersecao(p0, p0 + u * alcance, e[k], e[k + 1], out var xe)) dEx = Math.Min(dEx, Geom2D.Dist(p0, xe));
                    Aresta alvo = null; int seg = -1; P hit = default; double dm = double.MaxValue;
                    foreach (var b in arestas)
                    {
                        if (b == a) continue;
                        for (int k = 0; k + 1 < b.Pl.Count; k++)
                            if (Geom2D.Intersecao(p0 + u * 0.5, p0 + u * alcance, b.Pl[k], b.Pl[k + 1], out var x) && Geom2D.Dist(p0, x) < dm) { dm = Geom2D.Dist(p0, x); alvo = b; seg = k; hit = x; }
                    }
                    if (alvo == null || dm >= dEx || Corta(lotes, p0, hit)) continue;
                    int destino, outroA = a.A == no ? a.B : a.A;
                    if (Geom2D.Dist(hit, alvo.Pl[0]) < 1.0) { destino = alvo.A; hit = alvo.Pl[0]; if (destino == outroA) continue; }
                    else if (Geom2D.Dist(hit, alvo.Pl[^1]) < 1.0) { destino = alvo.B; hit = alvo.Pl[^1]; if (destino == outroA) continue; }
                    else
                    {   // parte o troço de chegada em dois
                        destino = NoPos.Count; NoPos.Add(hit);
                        var p1 = alvo.Pl.Take(seg + 1).Append(hit).ToList(); var p2 = new List<P> { hit }.Concat(alvo.Pl.Skip(seg + 1)).ToList();
                        arestas.Remove(alvo);
                        arestas.Add(new Aresta { A = alvo.A, B = destino, Pl = p1, H = alvo.H }); arestas.Add(new Aresta { A = destino, B = alvo.B, Pl = p2, H = alvo.H });
                    }
                    pl.Add(hit);
                    if (a.A == no) { a.Pl = Enumerable.Reverse(pl).ToList(); a.A = destino; } else { a.Pl = pl; a.B = destino; }
                    grL = Graus(arestas, NoPos.Count);
                }
            }

            // ---------- ligação à via existente: pontas abertas prolongadas até ela
            var gr3 = Graus(arestas, NoPos.Count);
            var folhas = new List<(int no, Aresta a, bool aberta, bool liga, double ext)>();
            for (int no = 0; no < NoPos.Count; no++)
            {
                if (gr3[no] != 1) continue;
                var a = arestas.First(x => x.A == no || x.B == no); bool ab = Aberta(no, a); bool liga = false; double ext = 0;
                var pl = a.A == no ? Enumerable.Reverse(a.Pl).ToList() : a.Pl;           // termina na folha
                var u = (pl[^1] - pl[Math.Max(0, pl.Count - 2)]).Unit; var p0 = pl[^1];
                if (Geom2D.Comprimento(pl) > 2 && existentes.Count > 0)
                {
                    double alcance = a.H * 2 + 20; P? melhor = null; double dm = double.MaxValue;
                    foreach (var e in existentes) for (int k = 0; k + 1 < e.Count; k++)
                            if (Geom2D.Intersecao(p0, p0 + u * alcance, e[k], e[k + 1], out var x) && Geom2D.Dist(p0, x) < dm) { dm = Geom2D.Dist(p0, x); melhor = x; }
                    if (melhor is P m) { liga = true; ext = dm; pl = pl.Append(m).ToList(); }
                }
                else if (ab) { pl = pl.Append(p0 + u * 3.0).ToList(); }
                a.Pl = a.A == no ? Enumerable.Reverse(pl).ToList() : pl;
                folhas.Add((no, a, ab, liga, ext));
            }

            // ---------- raiz e ordenação dos eixos (filhos começam sobre o pai)
            var comps = Componentes(arestas, NoPos.Count);
            if (comps.Count > 1) o.Avisos.Add($"Os arruamentos deduzidos formam {comps.Count} redes separadas (sem ligação entre si pelos lotes): cada uma começa na sua ligação à via existente - confirma.");
            var visN = new HashSet<int>(); var visA = new HashSet<Aresta>();
            foreach (var comp in comps.OrderByDescending(cp => cp.Sum(a => Geom2D.Comprimento(a.Pl))))
            {
                var nosC = comp.SelectMany(a => new[] { a.A, a.B }).ToHashSet();
                var fC = folhas.Where(f => nosC.Contains(f.no)).ToList();
                int raiz, fundir = -1; string porque;
                if (ligacao is P lp && (fC.Count > 0 || nosC.Count > 0))
                {
                    var cand = fC.Count > 0 ? fC.Select(f => f.no) : nosC;
                    raiz = cand.OrderBy(n => Geom2D.Dist(Ponta(n, comp, NoPos), lp)).First();
                    porque = "ponto de ligação indicado";
                    var fr = fC.FirstOrDefault(f => f.no == raiz);
                    if (fr.a != null && !fr.liga && Geom2D.Dist(Ponta(raiz, comp, NoPos), lp) < 30)
                    {   // prolonga até ao ponto indicado
                        var a = fr.a; var pl = a.A == raiz ? Enumerable.Reverse(a.Pl).ToList() : a.Pl; pl.Add(lp); a.Pl = a.A == raiz ? Enumerable.Reverse(pl).ToList() : pl;
                    }
                }
                else if (fC.Any(f => f.liga)) { var f = fC.Where(f => f.liga).OrderBy(f => f.ext).First(); raiz = f.no; porque = "ponta que chega à via existente"; }
                else if (existentes.Concat(o.Eixos).Any(e => e.Count >= 2) && fC.Select(f =>
                         {   // alvo: via existente ou arruamento já traçado (redes separadas ligam-se à mais próxima)
                             var pt = Ponta(f.no, comp, NoPos);
                             var pr = existentes.Select(e => (e, ex: true, i: -1)).Concat(o.Eixos.Select((e, i) => (e, ex: false, i))).Where(t => t.e.Count >= 2)
                                      .Select(t => (pj: Geom2D.Projetar(t.e, pt), t.ex, t.i)).OrderBy(x => x.pj.d).First();
                             return (f, pt, pr.pj.q, pr.pj.d, pr.ex, pr.i);
                         }).Where(z => z.d <= 300 && !Corta(lotes, z.pt, z.q)).OrderBy(z => z.d).FirstOrDefault() is var acc && acc.f.a != null)
                {   // acesso pelo caminho mais curto, sem atravessar lotes
                    raiz = acc.f.no; porque = $"ligação mais curta {(acc.ex ? "à via existente" : "a outro arruamento")} sem atravessar lotes ({N(acc.d)} m)";
                    var q = acc.q;
                    if (!acc.ex && Geom2D.Dist(q, o.Eixos[acc.i][^1]) < 3.5) { fundir = acc.i; q = o.Eixos[acc.i][^1]; }
                    var a = acc.f.a; var pl = a.A == raiz ? Enumerable.Reverse(a.Pl).ToList() : a.Pl.ToList(); pl.Add(q); a.Pl = a.A == raiz ? Enumerable.Reverse(pl).ToList() : pl;
                }
                else if (fC.Any(f => f.aberta)) { var f = fC.Where(f => f.aberta).OrderByDescending(f => f.a.H).First(); raiz = f.no; porque = "ponta aberta mais larga (sem via existente desenhada)"; }
                else if (fC.Count > 0) { raiz = fC.OrderByDescending(f => f.a.H).First().no; porque = "ponta mais larga (todas fechadas)"; }
                else { raiz = nosC.First(); porque = "rede em anel sem pontas"; }
                if (porque.StartsWith("ligação mais curta"))
                    o.Avisos.Add($"Acesso traçado pela {porque}, a partir de ({N(Ponta(raiz, comp, NoPos).X, 2)}; {N(Ponta(raiz, comp, NoPos).Y, 2)}): confirma - define o sentido dos esgotos e o início das redes.");
                else if (porque.StartsWith("ponta aberta") || porque.StartsWith("ponta mais") || porque.StartsWith("rede"))
                    o.Avisos.Add($"Ligação à via existente escolhida automaticamente ({porque}) em ({N(Ponta(raiz, comp, NoPos).X, 2)}; {N(Ponta(raiz, comp, NoPos).Y, 2)}): confirma - define o sentido dos esgotos e o início das redes. Desenha a via existente em EIXO_VIA_EXISTENTE ou indica o ponto de ligação.");
                else o.Lido.Add($"Ligação à via existente: {porque}.");
                foreach (var f in fC.Where(f => f.no != raiz && f.liga))
                    o.Avisos.Add($"Outra ligação à via existente em ({N(Ponta(f.no, comp, NoPos).X, 2)}; {N(Ponta(f.no, comp, NoPos).Y, 2)}): o arruamento termina aí.");

                // percurso: cada eixo segue sempre pela continuação mais a direito; as outras saídas ficam como filhos
                var fila = new Queue<(int no, Aresta a)>();
                foreach (var a in comp.Where(a => a.A == raiz || a.B == raiz)) fila.Enqueue((raiz, a));
                bool primeiro = true;
                while (fila.Count > 0)
                {
                    var (n0, a0) = fila.Dequeue(); if (visA.Contains(a0)) continue;
                    var pl = new List<P>(); var hs = new List<double>(); int no = n0; var a = a0; visN.Add(no);
                    while (a != null)
                    {
                        visA.Add(a);
                        var seg = a.A == no ? a.Pl : Enumerable.Reverse(a.Pl).ToList();
                        if (pl.Count > 0) seg = seg.Skip(1).ToList();
                        pl.AddRange(seg); hs.Add(a.H);
                        no = a.A == no ? a.B : a.A;
                        if (visN.Contains(no)) break;                                  // fecha um anel: termina sobre outro eixo
                        visN.Add(no);
                        var u = (pl[^1] - pl[Math.Max(0, pl.Count - 2)]).Unit;
                        var seguintes = comp.Where(x => !visA.Contains(x) && (x.A == no || x.B == no)).ToList();
                        if (seguintes.Count == 0) break;
                        var prox = seguintes.OrderByDescending(x => { var s2 = x.A == no ? x.Pl : Enumerable.Reverse(x.Pl).ToList(); var w = (s2[Math.Min(1, s2.Count - 1)] - s2[0]).Unit; return u.X * w.X + u.Y * w.Y; }).First();
                        int noAqui = no;
                        foreach (var x in seguintes.Where(x => x != prox)) fila.Enqueue((noAqui, x));
                        a = prox;
                    }
                    pl = Geom2D.Limpar(pl, 0.05);
                    if (pl.Count < 2 || Geom2D.Comprimento(pl) < 3) continue;
                    if (primeiro && fundir >= 0) o.Eixos[fundir] = Geom2D.Limpar(o.Eixos[fundir].Concat(pl.Skip(1)).ToList(), 0.05);   // continua o eixo a que se liga
                    else { o.Eixos.Add(pl); o.Larguras.Add(2 * Mediana(hs)); }
                    primeiro = false;
                }
            }

            if (o.Eixos.Count == 0) { if (avisoSemCanais != null) o.Avisos.Add(avisoSemCanais); return o; }

            o.Lido.Add($"Arruamentos deduzidos da planta dos lotes: {o.Eixos.Count} eixo(s), {N(o.Eixos.Sum(Geom2D.Comprimento))} m; larguras entre frentes de lotes: {string.Join(", ", o.Larguras.Select(w => N(w) + " m"))}.");
            o.Regras.Add($"Eixos deduzidos como linha média do espaço livre entre frentes de lotes que se olham, a {N(larguraMin)}–{N(larguraMax)} m umas das outras; cruzamentos pela interseção das direções das ruas; raiz na via existente | C (pré-traçado do C3DTools; rever e ajustar o desenho urbano)");
            return o;
        }

        static List<int> SemRua(List<List<P>> lotes, List<List<P>> eixos, List<List<P>> existentes, double hMax)
        {
            var rede = eixos.Concat(existentes).Where(e => e.Count >= 2).ToList();
            return Enumerable.Range(0, lotes.Count).Where(i => !(rede.Count > 0 && Amostras(lotes[i], 1.0).Any(v => rede.Any(e => Geom2D.Projetar(e, v).d <= hMax + 1.5)))).ToList();
        }

        /// <summary>
        /// Frente oposta virtual dos lotes sem rua: a aresta livre (sem lotes nem obstáculos à frente numa faixa de 2 × meia largura)
        /// mais virada para o resto do loteamento (ou para a via existente), copiada para fora a 2 × meia largura. A nova dedução
        /// põe o eixo a meio, à meia largura do perfil tipo, com curvas e cruzamentos tratados como os outros.
        /// </summary>
        static List<(int lote, P a, P b)> FrentesVirtuais(List<List<P>> lotes, List<List<P>> obst, List<List<P>> existentes, List<int> semRua, double h)
        {
            var res = new List<(int, P, P)>();
            var centro = new P(lotes.SelectMany(l => l).Average(p => p.X), lotes.SelectMany(l => l).Average(p => p.Y));
            foreach (var i in semRua)
            {
                var pl = lotes[i]; double ar = 0; for (int k = 0; k + 1 < pl.Count; k++) ar += pl[k].X * pl[k + 1].Y - pl[k + 1].X * pl[k].Y;
                (P a, P b, P n, double score)? melhor = null;
                for (int k = 0; k + 1 < pl.Count; k++)
                {
                    var a = pl[k]; var b = pl[k + 1]; if (Geom2D.Dist(a, b) < 3) continue;
                    var u = (b - a).Unit; var n = ar > 0 ? new P(u.Y, -u.X) : u.Esq;          // normal para fora do lote
                    int livres = 0;
                    foreach (double f in new[] { 0.25, 0.5, 0.75 })
                    {
                        var m0 = a + (b - a) * f; var p0 = m0 + n * 0.3; var p1 = m0 + n * (2 * h + 1);
                        if (!Corta(lotes, p0, p1) && !Corta(obst, p0, p1)) livres++;
                    }
                    if (livres < 2) continue;
                    var m = (a + b) * 0.5;
                    double score = Dot(n, (centro - m).Unit) + 0.1 * Geom2D.Dist(a, b) / 20;     // virada para o loteamento
                    var ex = existentes.Where(e => e.Count >= 2).Select(e => Geom2D.Projetar(e, m)).OrderBy(q => q.d).Select(q => (P?)q.q).FirstOrDefault();
                    if (ex is P q) score += 0.5 * Dot(n, (q - m).Unit);                                // ou para a via existente
                    if (melhor == null || score > melhor.Value.score) melhor = (a, b, n, score);
                }
                if (melhor == null) continue;
                var (ma, mb, mn, _) = melhor.Value;
                var uu = (mb - ma).Unit;
                var va = ma + mn * (2 * h) - uu * (0.5 * h); var vb = mb + mn * (2 * h) + uu * (0.5 * h);
                if (lotes.Any(l => Geom2D.Dentro(l, (va + vb) * 0.5))) continue;
                res.Add((i, va, vb));
            }
            return res;
        }

        static double Dot(P a, P b) => a.X * b.X + a.Y * b.Y;
        static IEnumerable<P> Amostras(List<P> pl, double h)
        {
            for (int k = 0; k + 1 < pl.Count; k++)
            {
                var a = pl[k]; var b = pl[k + 1]; int n = Math.Max(1, (int)Math.Ceiling(Geom2D.Dist(a, b) / h));
                for (int j = 0; j < n; j++) yield return a + (b - a) * (j / (double)n);
            }
        }

        // =============================================================== auxiliares
        class Aresta { public int A, B; public List<P> Pl; public double H; }

        static double Sq(P v) => v.X * v.X + v.Y * v.Y;
        static double Mediana(IEnumerable<double> v) { var l = v.OrderBy(x => x).ToList(); return l.Count == 0 ? 0 : l[l.Count / 2]; }
        static List<P> Fechar(List<P> p) => Geom2D.Dist(p[0], p[^1]) < 1e-6 ? p : p.Append(p[0]).ToList();

        static P Ponta(int no, List<Aresta> comp, List<P> pos)
        {
            var a = comp.FirstOrDefault(x => x.A == no || x.B == no);
            if (a == null) return pos[no];
            return a.A == no ? a.Pl[0] : a.Pl[^1];
        }

        static bool Corta(List<List<P>> polis, P a, P b)
        {
            foreach (var pl in polis) for (int k = 0; k + 1 < pl.Count; k++) if (Geom2D.Intersecao(a, b, pl[k], pl[k + 1], out _)) return true;
            return false;
        }

        static int[] Graus(List<Aresta> ar, int n) { var g = new int[n]; foreach (var a in ar) { g[a.A]++; g[a.B]++; } return g; }

        /// Junta troços que se encontram num nó de grau 2.
        static List<Aresta> Unir(List<Aresta> ar, int n)
        {
            bool mudou = true;
            while (mudou)
            {
                mudou = false; var g = Graus(ar, n);
                for (int no = 0; no < n && !mudou; no++)
                {
                    if (g[no] != 2) continue;
                    var dois = ar.Where(a => a.A == no || a.B == no).ToList();
                    if (dois.Count != 2 || dois[0] == dois[1]) continue;
                    var x = dois[0]; var y = dois[1];
                    if ((x.A == no && x.B == no) || (y.A == no && y.B == no)) continue;
                    var px = x.B == no ? x.Pl : Enumerable.Reverse(x.Pl).ToList(); int ax = x.B == no ? x.A : x.B;
                    var py = y.A == no ? y.Pl : Enumerable.Reverse(y.Pl).ToList(); int by = y.A == no ? y.B : y.A;
                    double lx = Geom2D.Comprimento(px), ly = Geom2D.Comprimento(py);
                    var nova = new Aresta { A = ax, B = by, Pl = px.Concat(py.Skip(1)).ToList(), H = (x.H * lx + y.H * ly) / Math.Max(1e-6, lx + ly) };
                    ar.Remove(x); ar.Remove(y); ar.Add(nova); mudou = true;
                }
            }
            return ar;
        }

        static List<List<Aresta>> Componentes(List<Aresta> ar, int n)
        {
            var res = new List<List<Aresta>>(); var vis = new HashSet<Aresta>();
            foreach (var a0 in ar)
            {
                if (vis.Contains(a0)) continue;
                var comp = new List<Aresta>(); var pilha = new Stack<Aresta>(); pilha.Push(a0); vis.Add(a0);
                while (pilha.Count > 0)
                {
                    var a = pilha.Pop(); comp.Add(a);
                    foreach (var b in ar) if (!vis.Contains(b) && (b.A == a.A || b.A == a.B || b.B == a.A || b.B == a.B)) { vis.Add(b); pilha.Push(b); }
                }
                res.Add(comp);
            }
            return res;
        }

        static List<P> Douglas(List<P> pl, double tol)
        {
            if (pl.Count < 3) return pl;
            var keep = new bool[pl.Count]; keep[0] = keep[^1] = true;
            var st = new Stack<(int, int)>(); st.Push((0, pl.Count - 1));
            while (st.Count > 0)
            {
                var (i, j) = st.Pop(); double dm = 0; int km = -1;
                var a = pl[i]; var b = pl[j]; var u = (b - a).Unit; double L = Geom2D.Dist(a, b);
                for (int k = i + 1; k < j; k++)
                {
                    var v = pl[k] - a; double d = L < 1e-9 ? v.Len : Math.Abs(v.X * u.Y - v.Y * u.X);
                    if (d > dm) { dm = d; km = k; }
                }
                if (km >= 0 && dm > tol) { keep[km] = true; st.Push((i, km)); st.Push((km, j)); }
            }
            return pl.Where((p, k) => keep[k]).ToList();
        }

        /// Fecha falhas de uma célula (dilatação seguida de afinamento).
        static bool[] Fechar1(bool[] m, int nx, int ny)
        {
            var r = (bool[])m.Clone();
            for (int iy = 1; iy < ny - 1; iy++)
                for (int ix = 1; ix < nx - 1; ix++)
                {
                    int c = iy * nx + ix; if (m[c]) continue;
                    if ((m[c - 1] && m[c + 1]) || (m[c - nx] && m[c + nx]) || (m[c - nx - 1] && m[c + nx + 1]) || (m[c - nx + 1] && m[c + nx - 1])) r[c] = true;
                }
            return r;
        }

        /// Afinamento de Zhang-Suen (esqueleto com uma célula de largura).
        static void Afinar(bool[] m, int nx, int ny)
        {
            var apagar = new List<int>(); bool mudou = true;
            while (mudou)
            {
                mudou = false;
                for (int passo = 0; passo < 2; passo++)
                {
                    apagar.Clear();
                    for (int iy = 1; iy < ny - 1; iy++)
                        for (int ix = 1; ix < nx - 1; ix++)
                        {
                            int c = iy * nx + ix; if (!m[c]) continue;
                            bool p2 = m[c + nx], p3 = m[c + nx + 1], p4 = m[c + 1], p5 = m[c - nx + 1], p6 = m[c - nx], p7 = m[c - nx - 1], p8 = m[c - 1], p9 = m[c + nx - 1];
                            int b = (p2 ? 1 : 0) + (p3 ? 1 : 0) + (p4 ? 1 : 0) + (p5 ? 1 : 0) + (p6 ? 1 : 0) + (p7 ? 1 : 0) + (p8 ? 1 : 0) + (p9 ? 1 : 0);
                            if (b < 2 || b > 6) continue;
                            bool[] s = { p2, p3, p4, p5, p6, p7, p8, p9, p2 }; int a = 0; for (int k = 0; k < 8; k++) if (!s[k] && s[k + 1]) a++;
                            if (a != 1) continue;
                            if (passo == 0 ? (p2 && p4 && p6) || (p4 && p6 && p8) : (p2 && p4 && p8) || (p2 && p6 && p8)) continue;
                            apagar.Add(c);
                        }
                    foreach (var c in apagar) m[c] = false;
                    if (apagar.Count > 0) mudou = true;
                }
            }
        }
    }
}
