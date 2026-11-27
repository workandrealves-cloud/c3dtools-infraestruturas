using System;
using System.Collections.Generic;
using System.Linq;

namespace C3DTools
{
    /// <summary>Vértice da rasante com a concordância parabólica (comprimento L, raio R = L / |Δi|).</summary>
    public class Vertice
    {
        public double S, Z, L, R;
        public double I1, I2;             // inclinações antes e depois
        public bool Convexo => I2 < I1;
    }

    /// <summary>Rasante: traineis retos e concordâncias parabólicas simétricas (sem dependências do AutoCAD).</summary>
    public class Rasante
    {
        public List<Vertice> V = new();
        public List<string> Avisos = new();

        public double Cota(double s)
        {
            if (s <= V[0].S) return V[0].Z + V[0].I2 * (s - V[0].S);
            for (int k = 1; k < V.Count - 1; k++)
            {
                var v = V[k];
                if (v.L > 0 && s >= v.S - v.L / 2 && s <= v.S + v.L / 2)
                {
                    double x = s - (v.S - v.L / 2);
                    double z0 = v.Z - v.I1 * v.L / 2;
                    return z0 + v.I1 * x + (v.I2 - v.I1) * x * x / (2 * v.L);
                }
            }
            for (int k = 0; k < V.Count - 1; k++)
                if (s <= V[k + 1].S) return V[k].Z + (V[k + 1].Z - V[k].Z) * (s - V[k].S) / (V[k + 1].S - V[k].S);
            var u = V[^1];
            return u.Z + u.I1 * (s - u.S);
        }

        /// Troços para a faixa "geometria do perfil": traineis (entre concordâncias) e concordâncias.
        public IEnumerable<(bool curva, double s0, double s1, double i, double r)> Elementos()
        {
            double ini = V[0].S;
            for (int k = 1; k < V.Count; k++)
            {
                var v = V[k];
                double fimTrainel = k < V.Count - 1 ? v.S - v.L / 2 : v.S;
                if (fimTrainel - ini > 1e-3) yield return (false, ini, fimTrainel, V[k - 1].I2, 0);
                if (k < V.Count - 1 && v.L > 1e-3) yield return (true, v.S - v.L / 2, v.S + v.L / 2, 0, v.R);
                ini = k < V.Count - 1 ? v.S + v.L / 2 : v.S;
            }
        }

        static void Inclinacoes(List<Vertice> v)
        {
            for (int k = 0; k < v.Count; k++)
            {
                v[k].I1 = k > 0 ? (v[k].Z - v[k - 1].Z) / (v[k].S - v[k - 1].S) : 0;
                v[k].I2 = k < v.Count - 1 ? (v[k + 1].Z - v[k].Z) / (v[k + 1].S - v[k].S) : 0;
            }
            if (v.Count > 1) { v[0].I1 = v[0].I2; v[^1].I2 = v[^1].I1; }
        }

        /// Concordâncias com o raio mínimo (ou o indicado), reduzidas se não couberem entre vértices.
        static void Concordancias(Rasante r, CriteriosViaria c, Dictionary<int, double> raioIndicado = null)
        {
            var v = r.V;
            Inclinacoes(v);
            for (int k = 1; k < v.Count - 1; k++)
            {
                double di = Math.Abs(v[k].I2 - v[k].I1);
                if (di < 1e-5) { v[k].L = 0; v[k].R = 0; continue; }
                double rmin = v[k].Convexo ? c.RaioConvexoMin : c.RaioConcavoMin;
                double rr = raioIndicado != null && raioIndicado.TryGetValue(k, out var ri) ? ri : rmin;
                double L = rr * di;
                // metade de cada trainel para cada concordância vizinha (nos extremos o trainel é todo desta)
                double t1 = (v[k].S - v[k - 1].S) * (k - 1 == 0 ? 1 : 0.5);
                double t2 = (v[k + 1].S - v[k].S) * (k + 1 == v.Count - 1 ? 1 : 0.5);
                double Lmax = 2 * Math.Min(t1, t2);
                if (L > Lmax)
                {
                    L = Lmax;
                    if (L / di < rmin - 0.5)
                        r.Avisos.Add($"vertice km {v[k].S:F2}: raio {L / di:F0} m < minimo {rmin:F0} m ({(v[k].Convexo ? "convexa" : "concava")})");
                }
                v[k].L = L; v[k].R = L / di;
            }
        }

        /// Rasante definida pelo projetista (vértices do ficheiro de critérios).
        public static Rasante DeVertices(List<VerticeRasante> vs, CriteriosViaria c)
        {
            var r = new Rasante();
            var ord = vs.OrderBy(x => x.Km).ToList();
            var raios = new Dictionary<int, double>();
            for (int k = 0; k < ord.Count; k++)
            {
                r.V.Add(new Vertice { S = ord[k].Km, Z = ord[k].Cota });
                if (ord[k].Raio is double rr && rr > 0) raios[k] = rr;
            }
            Concordancias(r, c, raios);
            Verificar(r, c);
            return r;
        }

        /// Rasante automática: simplificação do terreno (Douglas-Peucker), limites de inclinação e concordâncias.
        /// s, z: terreno amostrado ao longo do eixo (s crescente).
        public static Rasante Automatica(double[] s, double[] z, CriteriosViaria c)
        {
            int n = s.Length;
            // 1. terreno suavizado (média móvel de ~10 m)
            var zs = new double[n];
            for (int i = 0; i < n; i++)
            {
                double soma = 0; int cnt = 0;
                for (int j = 0; j < n; j++) if (Math.Abs(s[j] - s[i]) <= 5.0) { soma += z[j]; cnt++; }
                zs[i] = soma / cnt;
            }
            zs[0] = c.CotaInicio ?? z[0];
            zs[n - 1] = c.CotaFim ?? z[n - 1];

            // 2. Douglas-Peucker
            var manter = new bool[n]; manter[0] = manter[n - 1] = true;
            void DP(int a, int b)
            {
                double dmax = 0; int imax = -1;
                for (int i = a + 1; i < b; i++)
                {
                    double zl = zs[a] + (zs[b] - zs[a]) * (s[i] - s[a]) / (s[b] - s[a]);
                    double d = Math.Abs(zs[i] - zl);
                    if (d > dmax) { dmax = d; imax = i; }
                }
                if (imax > 0 && dmax > c.Tolerancia) { manter[imax] = true; DP(a, imax); DP(imax, b); }
            }
            DP(0, n - 1);
            var idx = Enumerable.Range(0, n).Where(i => manter[i]).ToList();

            // 3. vértices demasiado próximos: de entre os que estão perto de um vizinho, retira-se
            //    o que menos se afasta da reta entre os seus vizinhos (o menos significativo)
            while (idx.Count > 2)
            {
                int pior = -1; double menor = double.MaxValue;
                for (int k = 1; k < idx.Count - 1; k++)
                {
                    bool perto = s[idx[k]] - s[idx[k - 1]] < c.DistMinVertices || s[idx[k + 1]] - s[idx[k]] < c.DistMinVertices;
                    if (!perto) continue;
                    int a = idx[k - 1], b = idx[k + 1], m = idx[k];
                    double d = Math.Abs(zs[m] - (zs[a] + (zs[b] - zs[a]) * (s[m] - s[a]) / (s[b] - s[a])));
                    if (d < menor) { menor = d; pior = k; }
                }
                if (pior < 0) break;
                idx.RemoveAt(pior);
            }

            var r = new Rasante();
            foreach (var i in idx) r.V.Add(new Vertice { S = s[i], Z = zs[i] });

            // 4. limitar inclinações (os extremos ficam fixos; ajustam-se os vértices intermédios).
            //    Se o desnível total não cabe na inclinação máxima, o fim deixa de estar preso ao terreno.
            var r0 = r.V[0]; var rN = r.V[^1];
            double desnivelMax = c.InclinacaoMax * (rN.S - r0.S);
            if (Math.Abs(rN.Z - r0.Z) > desnivelMax)
            {
                double zFim = r0.Z + Math.Sign(rN.Z - r0.Z) * desnivelMax;
                r.Avisos.Add($"desnivel do terreno acima de {c.InclinacaoMax * 100:F0}% em todo o eixo: rasante a {c.InclinacaoMax * 100:F0}%, fim a {zFim:F2} (terreno {rN.Z:F2})");
                double z0 = r0.Z, dz = zFim - z0, ds = rN.S - r0.S;
                foreach (var v in r.V) v.Z = Math.Min(Math.Max(v.Z, Math.Min(z0, zFim)), Math.Max(z0, zFim));
                rN.Z = zFim;
            }
            for (int it = 0; it < 50; it++)
            {
                bool ok = true;
                for (int k = 1; k < r.V.Count; k++)
                {
                    var a = r.V[k - 1]; var b = r.V[k];
                    double dz = b.Z - a.Z, lim = c.InclinacaoMax * (b.S - a.S);
                    if (Math.Abs(dz) <= lim + 1e-6) continue;
                    ok = false;
                    double exc = Math.Abs(dz) - lim, sg = Math.Sign(dz);
                    bool aFixo = k - 1 == 0, bFixo = k == r.V.Count - 1;
                    if (!aFixo && !bFixo) { a.Z += sg * exc / 2; b.Z -= sg * exc / 2; }
                    else if (!bFixo) b.Z -= sg * exc;
                    else if (!aFixo) a.Z += sg * exc;
                }
                if (ok) break;
            }

            // 4b. inclinação mínima (drenagem longitudinal): os traineis quase horizontais passam à mínima,
            //     mantendo o sentido do terreno. O início fica fixo; o fim só se a cota final for imposta.
            bool fimFixo = c.CotaFim != null;
            double sgGeral = Math.Sign(rN.Z - r0.Z); if (sgGeral == 0) sgGeral = 1;
            // arruamento preso nas duas pontas (entre dois entroncamentos) quase horizontal: ponto alto a meio,
            // com a inclinação mínima para cada lado, para as águas escoarem para os dois entroncamentos
            if (fimFixo && r.V.Count == 2 && Math.Abs(rN.Z - r0.Z) < c.InclinacaoMin * (rN.S - r0.S) - 1e-6)
            {
                double im = c.InclinacaoMin * 1.0001;
                double sm = (rN.Z - r0.Z + im * (rN.S + r0.S)) / (2 * im);      // as duas rampas à mínima encontram-se aqui
                double zm = r0.Z + im * (sm - r0.S);
                r.V.Insert(1, new Vertice { S = sm, Z = zm });
                r.Avisos.Add($"arruamento entre dois entroncamentos quase horizontal: ponto alto a km {sm:F2} (cota {zm:F2}) com {c.InclinacaoMin * 100:F1}% para cada lado");
            }
            for (int it = 0; it < 50; it++)
            {
                bool ok = true;
                for (int k = 1; k < r.V.Count; k++)
                {
                    var a = r.V[k - 1]; var b = r.V[k];
                    double dz = b.Z - a.Z, lim = c.InclinacaoMin * (b.S - a.S);
                    if (Math.Abs(dz) >= lim - 1e-6) continue;
                    double sg = Math.Abs(dz) > 1e-6 ? Math.Sign(dz) : sgGeral, falta = lim - Math.Abs(dz);
                    bool bFixo = k == r.V.Count - 1 && fimFixo, aFixo = k - 1 == 0;
                    if (!bFixo) { b.Z += sg * falta; ok = false; }
                    else if (!aFixo) { a.Z -= sg * falta; ok = false; }
                }
                if (ok) break;
            }

            // 5. vértices sem mudança de inclinação não são vértices
            for (int k = r.V.Count - 2; k >= 1; k--)
            {
                double i1 = (r.V[k].Z - r.V[k - 1].Z) / (r.V[k].S - r.V[k - 1].S);
                double i2 = (r.V[k + 1].Z - r.V[k].Z) / (r.V[k + 1].S - r.V[k].S);
                if (Math.Abs(i2 - i1) < 0.001) r.V.RemoveAt(k);
            }

            Concordancias(r, c);
            Verificar(r, c);
            return r;
        }

        static void Verificar(Rasante r, CriteriosViaria c)
        {
            for (int k = 0; k < r.V.Count - 1; k++)
            {
                double i = r.V[k].I2;
                if (Math.Abs(i) > c.InclinacaoMax + 1e-4) r.Avisos.Add($"trainel km {r.V[k].S:F2}-{r.V[k + 1].S:F2}: i={i * 100:F2}% > maximo {c.InclinacaoMax * 100:F1}%");
                if (Math.Abs(i) < c.InclinacaoMin - 1e-4) r.Avisos.Add($"trainel km {r.V[k].S:F2}-{r.V[k + 1].S:F2}: i={i * 100:F2}% < minimo {c.InclinacaoMin * 100:F1}% (drenagem)");
            }
        }
    }
}
