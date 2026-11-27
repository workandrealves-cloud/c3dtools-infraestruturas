using System;
using System.Collections.Generic;
using System.Linq;

namespace C3DTools
{
    /// <summary>
    /// Geometria 2D simples sobre polilinhas (listas de pontos), sem dependências da API do AutoCAD: serve o
    /// pré-traçado no Civil 3D e no LT (o LT não tem GetOffsetCurves).
    /// </summary>
    public static class Geom2D
    {
        public readonly record struct P(double X, double Y)
        {
            public static P operator +(P a, P b) => new(a.X + b.X, a.Y + b.Y);
            public static P operator -(P a, P b) => new(a.X - b.X, a.Y - b.Y);
            public static P operator *(P a, double k) => new(a.X * k, a.Y * k);
            public double Len => Math.Sqrt(X * X + Y * Y);
            public P Unit => Len < 1e-12 ? new(0, 0) : new(X / Len, Y / Len);
            public P Esq => new(-Y, X);                         // perpendicular à esquerda
        }

        public static double Dist(P a, P b) => (a - b).Len;
        public static double Comprimento(IReadOnlyList<P> pl) { double s = 0; for (int i = 1; i < pl.Count; i++) s += Dist(pl[i - 1], pl[i]); return s; }

        /// Ponto à distância s do início (limitada ao comprimento).
        public static P PontoA(IReadOnlyList<P> pl, double s)
        {
            if (s <= 0) return pl[0];
            for (int i = 1; i < pl.Count; i++)
            {
                double L = Dist(pl[i - 1], pl[i]);
                if (s <= L) return pl[i - 1] + (pl[i] - pl[i - 1]) * (L < 1e-12 ? 0 : s / L);
                s -= L;
            }
            return pl[^1];
        }

        /// Direção (unitária) da polilinha à distância s.
        public static P DirecaoA(IReadOnlyList<P> pl, double s)
        {
            for (int i = 1; i < pl.Count; i++)
            {
                double L = Dist(pl[i - 1], pl[i]);
                if (s <= L || i == pl.Count - 1) return (pl[i] - pl[i - 1]).Unit;
                s -= L;
            }
            return (pl[^1] - pl[0]).Unit;
        }

        /// Projeção de um ponto: distância ao longo da polilinha, ponto projetado e distância perpendicular.
        public static (double s, P q, double d) Projetar(IReadOnlyList<P> pl, P p)
        {
            double best = double.MaxValue, sBest = 0, acum = 0; P qBest = pl[0];
            for (int i = 1; i < pl.Count; i++)
            {
                P a = pl[i - 1], b = pl[i], ab = b - a; double L2 = ab.X * ab.X + ab.Y * ab.Y, L = Math.Sqrt(L2);
                double t = L2 < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / L2, 0, 1);
                P q = a + ab * t; double d = Dist(p, q);
                if (d < best) { best = d; qBest = q; sBest = acum + t * L; }
                acum += L;
            }
            return (sBest, qBest, best);
        }

        /// Troço da polilinha entre as distâncias s0 e s1 (s0 &lt; s1).
        public static List<P> Troco(IReadOnlyList<P> pl, double s0, double s1)
        {
            double L = Comprimento(pl); s0 = Math.Clamp(s0, 0, L); s1 = Math.Clamp(s1, 0, L);
            if (s1 < s0) (s0, s1) = (s1, s0);
            var r = new List<P> { PontoA(pl, s0) }; double acum = 0;
            for (int i = 1; i < pl.Count; i++)
            {
                acum += Dist(pl[i - 1], pl[i]);
                if (acum > s0 + 1e-6 && acum < s1 - 1e-6) r.Add(pl[i]);
            }
            r.Add(PontoA(pl, s1));
            return Limpar(r);
        }

        /// Paralela à distância d (positiva = à esquerda do sentido da polilinha), com cantos em esquadria limitada
        /// e laçadas removidas nas curvas apertadas (lado de dentro).
        public static List<P> Paralela(IReadOnlyList<P> pl, double d)
        {
            var p = Limpar(pl.ToList());
            if (p.Count < 2 || Math.Abs(d) < 1e-9) return p;
            var r = new List<P>();
            for (int i = 0; i < p.Count; i++)
            {
                if (i == 0) { r.Add(p[0] + (p[1] - p[0]).Unit.Esq * d); continue; }
                if (i == p.Count - 1) { r.Add(p[i] + (p[i] - p[i - 1]).Unit.Esq * d); continue; }
                P u1 = (p[i] - p[i - 1]).Unit, u2 = (p[i + 1] - p[i]).Unit, n1 = u1.Esq, n2 = u2.Esq;
                P bis = (n1 + n2).Unit; double c = bis.X * n1.X + bis.Y * n1.Y;
                if (c < 0.3) { r.Add(p[i] + n1 * d); r.Add(p[i] + n2 * d); }      // ângulo muito fechado: dois pontos
                else r.Add(p[i] + bis * (d / c));
            }
            return SemLacadas(r, Math.Abs(d));
        }

        /// Remove vértices duplicados ou quase.
        public static List<P> Limpar(List<P> pl, double tol = 1e-4)
        {
            var r = new List<P>();
            foreach (var q in pl) if (r.Count == 0 || Dist(r[^1], q) > tol) r.Add(q);
            return r;
        }

        /// Remove laçadas (auto-interseções locais) que as paralelas criam no lado de dentro das curvas.
        static List<P> SemLacadas(List<P> p, double d)
        {
            var r = new List<P>(p);
            for (int guarda = 0; guarda < 200; guarda++)
            {
                bool mudou = false;
                for (int i = 0; i < r.Count - 3 && !mudou; i++)
                    for (int j = i + 2; j < Math.Min(r.Count - 1, i + 40) && !mudou; j++)
                        if (Intersecao(r[i], r[i + 1], r[j], r[j + 1], out var x))
                        {
                            r.RemoveRange(i + 1, j - i); r.Insert(i + 1, x); mudou = true;
                        }
                if (!mudou) break;
            }
            return Limpar(r);
        }

        public static bool Intersecao(P a, P b, P c, P d, out P x)
        {
            x = default; P r = b - a, s = d - c; double den = r.X * s.Y - r.Y * s.X;
            if (Math.Abs(den) < 1e-12) return false;
            double t = ((c.X - a.X) * s.Y - (c.Y - a.Y) * s.X) / den, u = ((c.X - a.X) * r.Y - (c.Y - a.Y) * r.X) / den;
            if (t <= 1e-9 || t >= 1 - 1e-9 || u <= 1e-9 || u >= 1 - 1e-9) return false;
            x = a + r * t; return true;
        }

        public static bool Dentro(IReadOnlyList<P> poli, P p)
        {
            bool c = false;
            for (int i = 0, j = poli.Count - 1; i < poli.Count; j = i++)
                if ((poli[i].Y > p.Y) != (poli[j].Y > p.Y) && p.X < (poli[j].X - poli[i].X) * (p.Y - poli[i].Y) / (poli[j].Y - poli[i].Y) + poli[i].X) c = !c;
            return c;
        }

        public static P Centroide(IReadOnlyList<P> poli) => new(poli.Average(q => q.X), poli.Average(q => q.Y));

        /// Lado de um ponto em relação à polilinha: +1 esquerda, −1 direita.
        public static int Lado(IReadOnlyList<P> pl, P p)
        {
            var (s, q, _) = Projetar(pl, p); var u = DirecaoA(pl, s);
            return (u.X * (p.Y - q.Y) - u.Y * (p.X - q.X)) >= 0 ? 1 : -1;
        }
    }
}
