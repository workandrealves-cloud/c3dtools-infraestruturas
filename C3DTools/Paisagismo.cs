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
    /// C3DPAISAGISMO: espaços verdes de cedência (orla arbustiva, prado de sequeiro e arvoredo), arborização dos
    /// arruamentos onde o passeio o permite, rede de rega gota-a-gota (necessidades hídricas WUCOLS, setores e tempos
    /// de rega), plano de plantação com quadro de espécies e quantidades.
    /// </summary>
    public class Paisagismo
    {
        public const string LayerPlanta = "C-PLANTA-PAISAGISMO", LayerRega = "C-PLANTA-REGA";
        public const string Csv = "Paisagismo_calculo.csv";
        const short CorArvore = 94, CorArbusto = 3, CorPrado = 82, CorRega = 4;
        static readonly CultureInfo PT = CultureInfo.GetCultureInfo("pt-PT");

        public class Arvore { public Point2d P; public Especie E; public string Local; }
        public class Zona { public string Nome; public double Area, KL, NecessidadePico_l, Caudal_lh, Tempo_min; public int Emissores; public double Linhas_m; public double[] Mensal = new double[12]; }

        [CommandMethod("C3DPAISAGISMO")]
        public void Projeto()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database; var ed = doc.Editor; var civ = CivilApplication.ActiveDocument;
            void Log(string m) => ed.WriteMessage("\n" + m);
            try
            {
                var pasta = Esgotos.PastaDoDesenho(doc);
                var c = CriteriosPaisagismo.Carregar(pasta, out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de criterios do paisagismo: {cfg}" : $"Criterios lidos de: {cfg}");
                var cv = CriteriosViaria.Carregar(pasta, out _, out _);
                var pt = cv.PerfilTipo ?? new PerfilTipo();
                var mem = DadosMemoria.Carregar(pasta, null, out _, out _);
                using var tr = db.TransactionManager.StartTransaction();
                var espacos = Infra.Poligonos(db, tr, c.LayerEspacos);
                var lotes = Infra.Lotes(db, tr);
                var arvExist = Infra.PontosDe(db, tr, out _, "ARVORE").Select(p => new Point2d(p.X, p.Y)).ToList();
                var colunas = LerColunas(pasta);
                var rsu = LerRsu(pasta);
                if (espacos.Count == 0) Log($"AVISO: sem espacos verdes na layer {c.LayerEspacos} - so a arborizacao dos arruamentos.");

                Especie Esp(string cod) => c.Especies.FirstOrDefault(e => e.Codigo == cod);
                var arvParque = c.Especies.Where(e => e.Tipo.Equals("Arvore", StringComparison.OrdinalIgnoreCase)).ToList();
                var arbustos = c.Especies.Where(e => e.Tipo.StartsWith("Arbust", StringComparison.OrdinalIgnoreCase)).ToList();
                var prado = c.Especies.FirstOrDefault(e => e.Tipo.StartsWith("Prado", StringComparison.OrdinalIgnoreCase));

                // ---- espaços verdes: orla arbustiva, prado e árvores em linha a partir do limite
                var arvores = new List<Arvore>();
                double aEsp = 0, aArb = 0, aPrado = 0;
                var interiores = new List<List<Point2d>>(); var linhasArv = new List<List<Point2d>>();
                foreach (var e in espacos)
                {
                    double A = Infra.Area(e); aEsp += A;
                    var inter = Desvio(e, c.FaixaArbustos); var lin = Desvio(e, c.RecuoArvores);
                    double Ai = inter.Count >= 3 ? Infra.Area(inter) : 0;
                    aArb += A - Ai; aPrado += Ai; interiores.Add(inter); linhasArv.Add(lin);
                    if (arvParque.Count > 0)
                    {
                        int k = 0;
                        foreach (var p in Malha(e, c.RecuoArvores, c.CompassoParque))
                        {
                            if (arvExist.Any(q => q.GetDistanceTo(p) < 4)) continue;
                            arvores.Add(new Arvore { P = p, E = arvParque[k++ % arvParque.Count], Local = "Espaço verde" });
                        }
                    }
                }

                // ---- arborização dos arruamentos
                var notasArr = new List<string[]>();
                foreach (var ar in c.Arruamentos)
                {
                    var al = Esgotos.ProcurarAlinhamento(civ, tr, ar.Eixo);
                    if (al == null) { notasArr.Add(new[] { ar.Eixo, "–", "eixo não encontrado", "0" }); continue; }
                    double livre = ar.LarguraPasseio - c.Caldeira;
                    if (livre < c.LarguraLivre - 1e-6)
                    {
                        notasArr.Add(new[] { ar.Eixo, ar.LarguraPasseio.ToString("F2", PT), $"sem árvores: largura livre {livre.ToString("F2", PT)} m < {c.LarguraLivre.ToString("F2", PT)} m", "0" });
                        continue;
                    }
                    double soma = 0;
                    foreach (var l in lotes)
                    {
                        var cc = Infra.Centro(l.pol); double st = 0, off = 0;
                        try { al.StationOffset(cc.X, cc.Y, ref st, ref off); } catch { continue; }
                        if (st > al.StartingStation && st < al.EndingStation && Math.Abs(off) < 60) soma += Math.Sign(off);
                    }
                    int ladoLotes = soma >= 0 ? 1 : -1, lado = ar.Lado.StartsWith("Oposto", StringComparison.OrdinalIgnoreCase) ? -ladoLotes : ladoLotes;
                    double off0 = lado * (pt.LarguraFaixa / 2 + pt.LancilLargura + c.Caldeira / 2 + 0.10);
                    int n = 0; var esp = Esp(ar.Especie) ?? c.Especies.First();
                    for (double km = al.StartingStation + c.AfastExtremos; km <= al.EndingStation - c.AfastExtremos + 1e-6; km += c.Compasso)
                    {
                        double x = 0, y = 0; al.PointLocation(km, off0, ref x, ref y); var p = new Point2d(x, y);
                        if (colunas.Any(q => q.GetDistanceTo(p) < c.AfastColunas) || arvExist.Any(q => q.GetDistanceTo(p) < 4) || rsu.Any(q => q.GetDistanceTo(p) < 6)
                            || arvores.Any(q => q.P.GetDistanceTo(p) < c.Compasso * 0.6)) continue;
                        arvores.Add(new Arvore { P = p, E = esp, Local = $"Arruamento {al.Name}" }); n++;
                    }
                    notasArr.Add(new[] { ar.Eixo, ar.LarguraPasseio.ToString("F2", PT), $"caldeiras {c.Caldeira.ToString("F2", PT)} m, largura livre {livre.ToString("F2", PT)} m, {(lado == ladoLotes ? "lado dos lotes" : "lado oposto aos lotes")}", n.ToString() });
                }
                Log($"Paisagismo: {aEsp:F0} m2 de espacos verdes ({aArb:F0} m2 de orla arbustiva, {aPrado:F0} m2 de prado), {arvores.Count} arvores ({arvores.Count(a => a.Local.StartsWith("Arr"))} em arruamento).");
                int fogos = FogosLotes.Total(pasta, lotes.Count);
                var (aMin, baseMin) = AreaMinima(pasta, c, fogos);
                if (aMin > 0) Log($"Area de espacos verdes: {aEsp:F0} m2; minimo {aMin:F0} m2 (Portaria 216-B/2008: {baseMin}) - {(aEsp >= aMin ? "cumpre" : "NAO CUMPRE")}.");

                // ---- rega
                var zonas = Rega(c, arvores, arbustos, aArb, prado, aPrado, out var setores, out var dnPrincipal, Log);

                // ---- desenho
                var estilo = Apresentacao.GarantirEstiloTexto(db, tr);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                Folhas.LimparLayer(db, tr, LayerPlanta, CorArvore); Folhas.LimparLayer(db, tr, LayerRega, CorRega);
                var tipo = Folhas.Tracejado(db, tr);
                var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = LayerPlanta, Tracejado = tipo, LtEscala = Folhas.EscalaTracejado(tr, tipo, 0.5) };
                for (int i = 0; i < espacos.Count; i++)
                {
                    var e = espacos[i].Select(q => (q.X, q.Y)).ToList(); var inter = interiores[i].Select(q => (q.X, q.Y)).ToList();
                    d.Polilinha(e.Append(e[0]), CorArbusto, LineWeight.LineWeight035);
                    if (inter.Count >= 3)
                    {
                        d.HachuraEscala(inter, CorPrado, "DOTS", 0.25);
                        d.Polilinha(inter.Append(inter[0]), CorArbusto, LineWeight.LineWeight018);
                        // orla arbustiva: trama na faixa entre o limite e o prado (por troços quadrangulares)
                        for (int k = 0; k < e.Count; k++)
                        {
                            int k2 = (k + 1) % e.Count;
                            if (k >= inter.Count || k2 >= inter.Count) continue;
                            d.HachuraEscala(new List<(double, double)> { e[k], e[k2], inter[k2], inter[k] }, CorArbusto, "ANSI37", 0.35);
                        }
                    }
                }
                var ocup = new List<Extents2d>();
                foreach (var a in arvores)
                {
                    double r = Math.Max(1.5, a.E.Copa / 2);
                    d.Polilinha(Infra.Circulo(a.P.X, a.P.Y, r, 36).Append(Infra.Circulo(a.P.X, a.P.Y, r, 36).First()), CorArvore, LineWeight.LineWeight025);
                    d.HachuraEscala(Infra.Circulo(a.P.X, a.P.Y, 0.15).ToList(), CorArvore, "SOLID", 1);
                    if (a.Local.StartsWith("Arr")) { var q = Infra.Ret(a.P.X, a.P.Y, 0, c.Caldeira, c.Caldeira); d.Polilinha(q.Append(q[0]), 8, LineWeight.LineWeight018); }
                    d.Texto(a.E.Codigo, a.P.X + 0.4, a.P.Y + 0.4, 0.8, 0, AttachmentPoint.BottomLeft, CorArvore);
                }
                for (int i = 0; i < espacos.Count; i++)
                {
                    var cc = Infra.Centro(espacos[i]);
                    d.MTexto($"ESPAÇO VERDE DE CEDÊNCIA\\P{Infra.Area(espacos[i]):0} m²\\P{(prado?.Codigo ?? "P1")} – prado de sequeiro\\Porla arbustiva B1–B{arbustos.Count}", cc.X - 6, cc.Y + 2, 0.9, 14, CorArbusto);
                }
                // rega: anel nas árvores, linhas gotejadoras na orla e conduta principal
                var dr = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = LayerRega, Tracejado = tipo, LtEscala = Folhas.EscalaTracejado(tr, tipo, 0.25) };
                foreach (var a in arvores) dr.Polilinha(Infra.Circulo(a.P.X, a.P.Y, 0.6, 16).Append(Infra.Circulo(a.P.X, a.P.Y, 0.6, 16).First()), CorRega, LineWeight.LineWeight018);
                for (int i = 0; i < espacos.Count; i++)
                {
                    var mid = Desvio(espacos[i], c.FaixaArbustos / 2);
                    if (mid.Count >= 3) dr.Polilinha(mid.Select(q => (q.X, q.Y)).Append((mid[0].X, mid[0].Y)), CorRega, LineWeight.LineWeight025, true);
                }
                foreach (var g in arvores.Where(a => a.Local.StartsWith("Arr")).GroupBy(a => a.Local))
                {
                    var l = g.ToList(); for (int i = 1; i < l.Count; i++) dr.Linha(l[i - 1].P.X, l[i - 1].P.Y, l[i].P.X, l[i].P.Y, CorRega, LineWeight.LineWeight025, true);
                }
                // ligação à rede de água: nó da rede mais próximo do primeiro espaço verde
                var ag = Esgotos.ProcurarColetores(civ, tr, new CriteriosAguas().Alinhamento);
                Point2d? lig = null;
                if (ag.Count > 0 && espacos.Count > 0)
                {
                    var alvo = Infra.Centro(espacos[0]); double best = double.MaxValue;
                    foreach (var al in ag) for (double km = al.StartingStation; km <= al.EndingStation; km += 1) { var q = Esgotos.PontoEm(al, km); double dd = Math.Sqrt(Math.Pow(q.X - alvo.X, 2) + Math.Pow(q.Y - alvo.Y, 2)); if (dd < best) { best = dd; lig = new Point2d(q.X, q.Y); } }
                    if (lig != null)
                    {
                        var e0 = espacos[0]; var ent = e0.OrderBy(q => q.GetDistanceTo(lig.Value)).First();
                        dr.Linha(lig.Value.X, lig.Value.Y, ent.X, ent.Y, CorRega, LineWeight.LineWeight050);
                        dr.HachuraEscala(Infra.Ret(ent.X, ent.Y, 0, 1.0, 0.6), CorRega, "SOLID", 1);
                        Infra.Etiqueta(dr, ent.X, ent.Y, 1, new[] { "Caixa de rega: contador, válvula anti-retorno,", $"filtro, redutor de pressão e programador – PEAD Ø{dnPrincipal}" }, new short[] { CorRega, Folhas.CorTexto }, 0.25, ocup);
                    }
                }

                // ---- folha
                ModeloFolhas.EspecialidadeAtual = "Paisagismo";
                try
                {
                    var ext = new Extents3d(); bool tem = false;
                    void Add(double x, double y) { if (!tem) { ext = new Extents3d(new Point3d(x, y, 0), new Point3d(x, y, 0)); tem = true; } else ext.AddPoint(new Point3d(x, y, 0)); }
                    foreach (var l in lotes) foreach (var p in l.pol) Add(p.X, p.Y);
                    foreach (var e in espacos) foreach (var p in e) Add(p.X, p.Y);
                    foreach (var a in arvores) Add(a.P.X, a.P.Y);
                    if (!tem) { Log("AVISO: nada para desenhar na folha de paisagismo."); }
                    else
                    {
                        ext = new Extents3d(new Point3d(ext.MinPoint.X - 8, ext.MinPoint.Y - 8, 0), new Point3d(ext.MaxPoint.X + 8, ext.MaxPoint.Y + 8, 0));
                        int esc = FolhaUnica.Criar(db, tr, "PL_Paisagismo", c.Formato, c.Legenda, ext, new[] { LayerPlanta, LayerRega }, estilo,
                            (dd, x, y, w, h) => Coluna(dd, x, y, w, c, arvores, arbustos, prado, aArb, aPrado, zonas, setores, dnPrincipal), Log);
                        Log($"Folha de paisagismo a 1/{esc}.");
                    }
                }
                finally { ModeloFolhas.EspecialidadeAtual = null; ModeloFolhas.Fechar(); }
                Relatorio(pasta, c, espacos, aEsp, aArb, aPrado, arvores, arbustos, prado, zonas, setores, dnPrincipal, notasArr, fogos, aMin, baseMin, Log);
                tr.Commit();
                Log("C3DPAISAGISMO concluido.\n");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DPAISAGISMO: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
        }

        // ---------------- geometria ----------------

        /// Polígono desviado para o interior (bissetrizes dos vértices, com limite de esquadria).
        public static List<Point2d> Desvio(List<Point2d> pol, double d)
        {
            var p = pol.ToList(); int n = p.Count; if (n < 3) return new();
            double s = 0; for (int i = 0, j = n - 1; i < n; j = i++) s += p[j].X * p[i].Y - p[i].X * p[j].Y;
            double sentido = s > 0 ? 1 : -1;            // anti-horário: o interior fica à esquerda
            var r = new List<Point2d>();
            for (int i = 0; i < n; i++)
            {
                var a = p[(i - 1 + n) % n]; var b = p[i]; var c = p[(i + 1) % n];
                Vector2d u1 = (b - a).GetNormal(), u2 = (c - b).GetNormal();
                Vector2d n1 = new(-u1.Y * sentido, u1.X * sentido), n2 = new(-u2.Y * sentido, u2.X * sentido);
                var bis = n1 + n2; double L = bis.Length;
                if (L < 1e-6) { r.Add(b + n1 * d); continue; }
                bis = bis / L;
                double cos = bis.DotProduct(n1); double k = d / Math.Max(cos, 0.35);
                r.Add(b + bis * k);
            }
            // descarta se o desvio inverteu a orientação (polígono pequeno demais)
            double s2 = 0; for (int i = 0, j = n - 1; i < n; j = i++) s2 += r[j].X * r[i].Y - r[i].X * r[j].Y;
            return Math.Sign(s2) == Math.Sign(s) && Math.Abs(s2) < Math.Abs(s) ? r : new();
        }

        /// Malha de plantação alinhada com o eixo maior do espaço (análise das componentes principais dos vértices),
        /// com o compasso dado, dentro do espaço afastado 'recuo' do limite; numa faixa estreita fica uma fila central.
        static List<Point2d> Malha(List<Point2d> pol, double recuo, double compasso)
        {
            var c0 = Infra.Centro(pol);
            double sxx = 0, syy = 0, sxy = 0;
            foreach (var p in pol) { double dx = p.X - c0.X, dy = p.Y - c0.Y; sxx += dx * dx; syy += dy * dy; sxy += dx * dy; }
            double ang = 0.5 * Math.Atan2(2 * sxy, sxx - syy), ux = Math.Cos(ang), uy = Math.Sin(ang);
            var loc = pol.Select(p => (u: (p.X - c0.X) * ux + (p.Y - c0.Y) * uy, v: -(p.X - c0.X) * uy + (p.Y - c0.Y) * ux)).ToList();
            double u0 = loc.Min(q => q.u), u1 = loc.Max(q => q.u), v0 = loc.Min(q => q.v), v1 = loc.Max(q => q.v);
            bool Ok(Point2d p) => Infra.Dentro(pol, p.X, p.Y) && Infra.Distancia(pol, p.X, p.Y) >= recuo - 1e-6;
            var res = new List<Point2d>();
            // filas transversais: tantas quantas couberem, centradas
            int nv = Math.Max(1, (int)Math.Floor((v1 - v0 - 2 * recuo) / compasso) + 1);
            double vIni = (v0 + v1) / 2 - (nv - 1) * compasso / 2;
            for (int j = 0; j < nv; j++)
            {
                double v = vIni + j * compasso, desl = (j % 2) * compasso / 2;     // filas desencontradas (quincôncio)
                var fila = new List<Point2d>();
                for (double u = u0 + desl; u <= u1 + 1e-6; u += compasso / 4)
                {
                    var p = new Point2d(c0.X + u * ux - v * uy, c0.Y + u * uy + v * ux);
                    if (Ok(p) && (fila.Count == 0 || fila[^1].GetDistanceTo(p) >= compasso - 1e-6)) fila.Add(p);
                }
                res.AddRange(fila);
            }
            return res;
        }

        static IEnumerable<Point2d> AoLongo(List<Point2d> l, double passo, double inicio)
        {
            double acc = -inicio, prox = 0;
            for (int i = 1; i < l.Count; i++)
            {
                var a = l[i - 1]; var b = l[i]; double L = a.GetDistanceTo(b);
                while (prox <= acc + L) { double t = (prox - acc) / L; if (t >= 0) yield return new Point2d(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t); prox += passo; }
                acc += L;
            }
        }

        static List<Point2d> LerColunas(string pasta)
        {
            var t = TabelaCsv.Ler(Path.Combine(pasta, Iluminacao.Csv), 3);
            return t == null ? new() : t.Linhas.Select(l => new Point2d(t.D(l, "X"), t.D(l, "Y"))).Where(p => !double.IsNaN(p.X)).ToList();
        }

        static List<Point2d> LerRsu(string pasta)
        {
            var t = TabelaCsv.Ler(Path.Combine(pasta, Rsu.Csv), 3);
            return t == null ? new() : t.Linhas.Select(l => new Point2d(t.D(l, "X"), t.D(l, "Y"))).Where(p => !double.IsNaN(p.X)).ToList();
        }

        // ---------------- rega (WUCOLS) ----------------

        static readonly int[] Dias = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };

        static List<Zona> Rega(CriteriosPaisagismo c, List<Arvore> arvores, List<Especie> arbustos, double aArb, Especie prado, double aPrado,
                               out List<(string nome, double Q_ls, double tempo_min, List<string> zonas)> setores, out int dn, Action<string> log)
        {
            var zonas = new List<Zona>();
            int mes = Enumerable.Range(0, 12).OrderByDescending(m => c.ETo[m]).First();
            Zona Nova(string nome, double area, double ks, int emissores, double linhas)
            {
                var z = new Zona { Nome = nome, Area = area, KL = ks * c.Kd * c.Kmc, Emissores = emissores, Linhas_m = linhas };
                z.NecessidadePico_l = z.KL * c.ETo[mes] * area / c.Eficiencia;
                z.Caudal_lh = emissores * c.CaudalGotejador;
                z.Tempo_min = z.Caudal_lh > 0 ? z.NecessidadePico_l / z.Caudal_lh * 60 : 0;
                for (int m = 0; m < 12; m++) z.Mensal[m] = Math.Max(0, z.KL * c.ETo[m] * Dias[m] - c.FracaoEfetiva * c.Precipitacao[m]) * area / c.Eficiencia / 1000;   // m³
                zonas.Add(z); return z;
            }
            foreach (var g in arvores.GroupBy(a => a.Local.StartsWith("Arr") ? "Árvores de arruamento" : "Árvores do espaço verde"))
                Nova(g.Key, g.Count() * c.AreaArvore, g.Average(a => a.E.Ks), g.Count() * c.GotejadoresArvore, 0);
            if (aArb > 0 && arbustos.Count > 0)
            {
                double ks = arbustos.Sum(e => e.Ks * e.Proporcao) / Math.Max(1, arbustos.Sum(e => e.Proporcao));
                double lin = aArb / c.EspLinhas;
                Nova("Orla arbustiva", aArb, ks, (int)Math.Ceiling(lin / c.EspGotejadores), lin);
            }
            if (c.RegarPrado && aPrado > 0 && prado != null)
            {
                double lin = aPrado / c.EspLinhas;
                Nova("Prado", aPrado, prado.Ks, (int)Math.Ceiling(lin / c.EspGotejadores), lin);
            }
            // setores: cada zona num ou mais setores, com caudal até ao disponível
            setores = new();
            double Qmax = c.CaudalDisponivel * 3600;     // l/h
            foreach (var z in zonas)
            {
                int ns = Math.Max(1, (int)Math.Ceiling(z.Caudal_lh / Qmax));
                for (int k = 0; k < ns; k++) setores.Add(($"S{setores.Count + 1}", z.Caudal_lh / ns / 3600, z.Tempo_min, new List<string> { z.Nome + (ns > 1 ? $" ({k + 1}/{ns})" : "") }));
            }
            double Qs = setores.Count > 0 ? setores.Max(s => s.Q_ls) : 0;
            var dns = new[] { (25, 20.4), (32, 26.2), (40, 32.6), (50, 40.8), (63, 51.4) };
            dn = dns.First(x => Qs / 1000 / (Math.PI * Math.Pow(x.Item2 / 1000, 2) / 4) <= 1.5 || x.Item1 == 63).Item1;
            double total = setores.Sum(s => s.tempo_min) / 60;
            log($"Rega: {zonas.Count} hidrozonas, {setores.Count} setores, caudal maximo {Qs:F2} l/s, conduta PEAD {dn}; tempo de rega no mes de ponta {total:F1} h/dia (janela {c.JanelaRega:F0} h); consumo anual {zonas.Sum(z => z.Mensal.Sum()):F0} m3.");
            if (total > c.JanelaRega) log("AVISO: tempo total de rega superior a janela noturna - aumentar o caudal disponivel ou regar em dias alternados.");
            return zonas;
        }

        // ---------------- coluna da folha ----------------

        static void Coluna(Desenho d, double x, double y, double w, CriteriosPaisagismo c, List<Arvore> arvores, List<Especie> arbustos, Especie prado,
                           double aArb, double aPrado, List<Zona> zonas, List<(string nome, double Q_ls, double tempo_min, List<string> zonas)> setores, int dn)
        {
            d.Texto("QUADRO DE PLANTAÇÃO", x, y - 3, 2.2, 0, AttachmentPoint.MiddleLeft); y -= 7;
            var linhas = arvores.GroupBy(a => a.E).Select(g => new[] { g.Key.Codigo, g.Key.Nome, g.Key.Dimensao, $"{g.Count()} un" }).ToList();
            linhas.AddRange(arbustos.Select(e => new[] { e.Codigo, e.Nome, e.Dimensao, $"{Math.Ceiling(aArb * e.Proporcao / 100 * e.Densidade):0} un" }));
            if (prado != null) linhas.Add(new[] { prado.Codigo, prado.Nome, prado.Dimensao, $"{aPrado:0} m²" });
            y = FolhaUnica.Quadro(d, x, y, new[] { 7.0, 44, 30, 10 }, new[] { "Cód.", "Espécie", "Dimensão", "Quant." }, linhas, 1.4);
            d.Texto("SIMBOLOGIA", x, y - 2, 2.0, 0, AttachmentPoint.MiddleLeft); y -= 7;
            void E(Action<double, double> a, string t) { a(x + 4, y); d.Texto(t, x + 12, y, 1.5, 0, AttachmentPoint.MiddleLeft); y -= 5; }
            E((a, b) => { d.Polilinha(Infra.Circulo(a, b, 2.2, 24).Append(Infra.Circulo(a, b, 2.2, 24).First()), CorArvore, LineWeight.LineWeight025); }, "Árvore a plantar (copa adulta)");
            E((a, b) => { var q = Infra.Ret(a, b, 0, 3, 3); d.Polilinha(q.Append(q[0]), 8, LineWeight.LineWeight018); }, $"Caldeira {c.Caldeira:0.00} × {c.Caldeira:0.00} m com grelha");
            E((a, b) => d.HachuraEscala(Infra.Ret(a, b, 0, 6, 3), CorArbusto, "ANSI37", 0.25), "Orla arbustiva (espécies B)");
            E((a, b) => d.HachuraEscala(Infra.Ret(a, b, 0, 6, 3), CorPrado, "DOTS", 0.5), "Prado de sequeiro (P1)");
            E((a, b) => d.Linha(a - 3, b, a + 3, b, CorRega, LineWeight.LineWeight025, true), "Linha gotejadora / anel de rega");
            E((a, b) => d.Linha(a - 3, b, a + 3, b, CorRega, LineWeight.LineWeight050), $"Conduta de rega PEAD Ø{dn}");
            y -= 2;
            d.Texto("REDE DE REGA (MÊS DE PONTA)", x, y, 2.0, 0, AttachmentPoint.MiddleLeft); y -= 5;
            y = FolhaUnica.Quadro(d, x, y, new[] { 8.0, 34, 14, 15, 15 }, new[] { "Setor", "Hidrozona", "Q (l/s)", "Tempo (min)", "Água (l/dia)" },
                setores.Select(s => { var z = zonas.First(q => s.zonas[0].StartsWith(q.Nome)); return new[] { s.nome, s.zonas[0], s.Q_ls.ToString("F2", PT), s.tempo_min.ToString("F0", PT), (z.NecessidadePico_l / Math.Max(1, setores.Count(q => q.zonas[0].StartsWith(z.Nome)))).ToString("F0", PT) }; }), 1.4);
            d.MTexto($"Rega gota-a-gota com gotejadores autocompensantes de {c.CaudalGotejador:0.0} l/h, programador com sensor de chuva. Necessidades pelo método WUCOLS (ETo × KL / eficiência {c.Eficiencia:0.00}). Consumo anual estimado: {zonas.Sum(z => z.Mensal.Sum()):0} m³.", x, y, 1.4, w);
        }

        /// Área mínima de espaços verdes e de utilização coletiva (Portaria n.º 216-B/2008), lote a lote pelo uso:
        /// moradias 28 m²/fogo; habitação coletiva 28 m²/120 m² a.c.; comércio e serviços 28 m²/100 m² a.c.;
        /// indústria e armazéns 23 m²/100 m² a.c.; equipamentos não contam. Sem quadro sinótico: m²/fogo dos critérios.
        public static (double area, string descricao) AreaMinima(string pasta, CriteriosPaisagismo c, int fogos)
        {
            var mapa = FogosLotes.PorLote(pasta, out var m);
            List<LoteQuadro> q = null;
            var fr = Path.Combine(pasta, CriteriosRuido.NomeFicheiro);
            if (File.Exists(fr)) try { q = QuadroSinotico.DoProjeto(pasta, Json<CriteriosRuido>.Carregar(pasta, CriteriosRuido.NomeFicheiro, out _, out _).Lotes, null); } catch { }
            if (q == null || q.Count == 0) q = QuadroSinotico.DoProjeto(pasta, null, null);
            if (q.Count == 0) return (c.AreaPorFogo * fogos, $"{c.AreaPorFogo:0} m2 por fogo, {fogos} fogos");
            double mor = 0, col = 0, com = 0, ind = 0; int nMor = 0;
            foreach (var l in q)
            {
                string u = (l.Uso ?? "").ToLowerInvariant();
                int f = FogosLotes.Do(mapa, l.Lote, m);
                if (u.Contains("habita"))
                {
                    if (f <= 1 || l.SP <= 0) { mor += c.AreaPorFogo * Math.Max(1, f); nMor += Math.Max(1, f); }
                    else col += l.SP;
                }
                else if (u.Contains("ind") || u.Contains("armaz")) ind += l.SP;
                else if (u.Contains("com") || u.Contains("serv")) com += l.SP;
            }
            double a = mor + 28.0 * col / 120 + 28.0 * com / 100 + 23.0 * ind / 100;
            var partes = new List<string>();
            if (nMor > 0) partes.Add($"{nMor} fogos em moradia x {c.AreaPorFogo:0} m2");
            if (col > 0) partes.Add($"habitacao coletiva {col:0} m2 a.c. x 28/120");
            if (com > 0) partes.Add($"comercio/servicos {com:0} m2 a.c. x 28/100");
            if (ind > 0) partes.Add($"industria/armazens {ind:0} m2 a.c. x 23/100");
            return (a, partes.Count > 0 ? string.Join(" + ", partes) : "sem usos com cedencia");
        }

        static void Relatorio(string pasta, CriteriosPaisagismo c, List<List<Point2d>> espacos, double aEsp, double aArb, double aPrado, List<Arvore> arvores,
                              List<Especie> arbustos, Especie prado, List<Zona> zonas, List<(string nome, double Q_ls, double tempo_min, List<string> zonas)> setores, int dn,
                              List<string[]> notasArr, int fogos, double aMin, string baseMin, Action<string> log)
        {
            try
            {
                var sb = new StringBuilder("Codigo;Especie;Tipo;Dimensao;Quantidade;Unidade;Local\n");
                foreach (var g in arvores.GroupBy(a => (a.E, a.Local))) sb.AppendLine($"{g.Key.E.Codigo};{g.Key.E.Nome};{g.Key.E.Tipo};{g.Key.E.Dimensao};{g.Count()};un;{g.Key.Local}");
                foreach (var e in arbustos) sb.AppendLine($"{e.Codigo};{e.Nome};{e.Tipo};{e.Dimensao};{Math.Ceiling(aArb * e.Proporcao / 100 * e.Densidade):0};un;Orla arbustiva");
                if (prado != null) sb.AppendLine($"{prado.Codigo};{prado.Nome};{prado.Tipo};{prado.Dimensao};{aPrado.ToString("F0", PT)};m2;Espaço verde");
                sb.AppendLine().AppendLine("Hidrozona;Area (m2);KL;Necessidade de ponta (l/dia);Emissores;Linhas (m);Caudal (l/h);Tempo (min);" + string.Join(";", new[] { "Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez" }.Select(m => m + " (m3)")) + ";Anual (m3)");
                foreach (var z in zonas) sb.AppendLine(string.Join(";", new[] { z.Nome, z.Area.ToString("F1", PT), z.KL.ToString("F2", PT), z.NecessidadePico_l.ToString("F0", PT), z.Emissores.ToString(), z.Linhas_m.ToString("F0", PT), z.Caudal_lh.ToString("F0", PT), z.Tempo_min.ToString("F0", PT) }.Concat(z.Mensal.Select(v => v.ToString("F2", PT))).Append(z.Mensal.Sum().ToString("F1", PT))));
                sb.AppendLine().AppendLine("Setor;Hidrozona;Caudal (l/s);Tempo (min)");
                foreach (var s in setores) sb.AppendLine($"{s.nome};{s.zonas[0]};{s.Q_ls.ToString("F3", PT)};{s.tempo_min.ToString("F0", PT)}");
                sb.AppendLine().AppendLine("Arruamento;Passeio (m);Solucao;Arvores");
                foreach (var n in notasArr) sb.AppendLine(string.Join(";", n));
                sb.AppendLine().AppendLine("Parametro;Valor");
                sb.AppendLine($"Area de espacos verdes (m2);{aEsp.ToString("F1", PT)}").AppendLine($"Orla arbustiva (m2);{aArb.ToString("F1", PT)}").AppendLine($"Prado (m2);{aPrado.ToString("F1", PT)}")
                  .AppendLine($"Fogos;{fogos}").AppendLine($"Area minima (m2);{aMin.ToString("F1", PT)}").AppendLine($"Base da area minima;{baseMin}").AppendLine($"Conduta principal;PEAD {dn}")
                  .AppendLine($"Consumo anual (m3);{zonas.Sum(z => z.Mensal.Sum()).ToString("F1", PT)}");
                var f = Path.Combine(pasta, Csv);
                File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
                log($"Tabela gravada em: {f}");
            }
            catch (System.Exception ex) { log($"AVISO: CSV nao gravado ({ex.Message})"); }
        }
    }
}
