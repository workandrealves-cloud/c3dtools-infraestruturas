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
    /// C3DRSU: deposição de resíduos urbanos: produção por fração, número e capacidade dos contentores (indiferenciados e
    /// ecoponto), escolha do ponto de recolha ao longo dos arruamentos (distância pedonal máxima a todos os lotes,
    /// inclinação, curvas, entroncamentos, tráfego da via e iluminação), baia de contentores, planta e quadros.
    /// </summary>
    public class Rsu
    {
        public const string LayerPlanta = "C-PLANTA-RSU";
        public const string Csv = "RSU_calculo.csv";
        static readonly CultureInfo PT = CultureInfo.GetCultureInfo("pt-PT");

        public class Calc { public FracaoRsu F; public double Kg, V_dia, V_recolha; public int N; }
        class Via { public Alignment Al; public double TMDA; public List<(double kmProprio, int outra, double kmOutra)> Juncoes = new(); public int LadoLotes; }
        class Cand { public Via V; public double Km, X, Y, Ang, Incl, Raio, DistJunc; public double[] Dist; public int Violacoes; public double Pontos; }

        [CommandMethod("C3DRSU")]
        public void Projeto()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database; var ed = doc.Editor; var civ = CivilApplication.ActiveDocument;
            void Log(string m) => ed.WriteMessage("\n" + m);
            try
            {
                var pasta = Esgotos.PastaDoDesenho(doc);
                var c = CriteriosRsu.Carregar(pasta, out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de criterios dos RSU: {cfg}" : $"Criterios lidos de: {cfg}");
                var cv = CriteriosViaria.Carregar(pasta, out _, out _); var pt = cv.PerfilTipo ?? new PerfilTipo();
                var cr = CriteriosRuido.Carregar(pasta, out _, out _);
                var mem = DadosMemoria.Carregar(pasta, null, out _, out _);
                // compostagem doméstica só em moradias com logradouro
                if (c.CompostagemDomestica && (mem.Uso ?? "").IndexOf("unifamiliar", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    c.CompostagemDomestica = false;
                    Log($"RSU: uso '{mem.Uso}' sem moradias com logradouro - nao se considera compostagem domestica.");
                }
                using var tr = db.TransactionManager.StartTransaction();
                var als = Esgotos.ProcurarColetores(civ, tr, cv.Alinhamento);
                if (als.Count == 0) { Log("AVISO: sem arruamentos novos (layer EIXO_ESTRADA vazia) - ponto de recolha de RSU a definir na rua existente com a entidade gestora."); return; }
                var sup = Esgotos.ProcurarSuperficie(civ, tr, cv.SuperficiePavimento) ?? Esgotos.ProcurarSuperficie(civ, tr, cv.Superficie);
                var lotes = Infra.Lotes(db, tr);
                // uma entrada por lote (frente do lote para o arruamento); sem lotes desenhados, os pontos dos ramais
                List<Point3d> entradas; List<string> nomes;
                if (lotes.Count > 0)
                {
                    var el = Infra.EntradasLotes(lotes, als); entradas = el.Select(e => e.p).ToList(); nomes = el.Select(e => e.nome).ToList();
                    // entradas desenhadas pelo projetista (layer ENTRADAS_LOTES) substituem as calculadas
                    foreach (var p in Aguas.Pontos(db, tr, "ENTRADAS_LOTES"))
                    {
                        int i = Enumerable.Range(0, lotes.Count).OrderBy(k => Infra.Dentro(lotes[k].pol, p.X, p.Y) ? 0 : Infra.Distancia(lotes[k].pol, p.X, p.Y)).First();
                        if (Infra.Dentro(lotes[i].pol, p.X, p.Y) || Infra.Distancia(lotes[i].pol, p.X, p.Y) < 3) entradas[i] = p;
                    }
                }
                else { entradas = Infra.PontosDe(db, tr, out _, Gas.LayerRamais, Aguas.LayerRamais); nomes = entradas.Select((p, i) => $"Lote {i + 1}").ToList(); }
                int fogos = FogosLotes.Total(pasta, Math.Max(entradas.Count, lotes.Count));
                double hab = fogos * mem.HabPorFogo;
                if (hab <= 0)
                {
                    // sem fogos (turismo, comércio, indústria): população equivalente da drenagem doméstica
                    var ce = CriteriosEsgotos.Carregar(pasta, out _, out _);
                    if (ce.PopulacaoHorizonte > 0) { hab = ce.PopulacaoHorizonte; Log($"RSU: sem fogos de habitacao - usada a populacao equivalente da drenagem domestica ({hab:0} hab)."); }
                }

                // ---- produção e contentores
                var calc = Contentores(c, hab, out double kgTot, out double kgComp, Log);

                // ---- vias e ligações entre elas
                var vias = als.Select(a => new Via { Al = a, TMDA = cr.Fontes.FirstOrDefault(f => f.Eixo.Equals(a.Name, StringComparison.OrdinalIgnoreCase))?.TMDA ?? 0 }).ToList();
                for (int i = 0; i < vias.Count; i++)
                    foreach (var km in new[] { vias[i].Al.StartingStation, vias[i].Al.EndingStation })
                    {
                        var p = Esgotos.PontoEm(vias[i].Al, km);
                        for (int j = 0; j < vias.Count; j++)
                        {
                            if (j == i) continue;
                            var st = Esgotos.EstacaoSobre(vias[j].Al, p);
                            if (st == null) { double s2 = 0, o2 = 0; try { vias[j].Al.StationOffset(p.X, p.Y, ref s2, ref o2); } catch { continue; } if (Math.Abs(o2) > 8 || s2 < vias[j].Al.StartingStation || s2 > vias[j].Al.EndingStation) continue; st = s2; }
                            vias[i].Juncoes.Add((km, j, st.Value)); vias[j].Juncoes.Add((st.Value, i, km));
                        }
                    }
                foreach (var v in vias)
                {
                    double soma = 0;
                    foreach (var e in entradas) { double s = 0, o = 0; try { v.Al.StationOffset(e.X, e.Y, ref s, ref o); } catch { continue; } if (s > v.Al.StartingStation && s < v.Al.EndingStation && Math.Abs(o) < 40) soma += Math.Sign(o); }
                    v.LadoLotes = soma >= 0 ? 1 : -1;
                }
                // projeção de cada entrada de lote na via mais próxima
                var proj = entradas.Select(e =>
                {
                    int best = -1; double bs = 0, bo = double.MaxValue;
                    for (int i = 0; i < vias.Count; i++) { double s = 0, o = 0; try { vias[i].Al.StationOffset(e.X, e.Y, ref s, ref o); } catch { continue; } if (s < vias[i].Al.StartingStation - 1 || s > vias[i].Al.EndingStation + 1) continue; if (Math.Abs(o) < Math.Abs(bo)) { bo = o; bs = s; best = i; } }
                    return (via: best, km: bs, off: Math.Abs(bo));
                }).ToList();

                double Percurso(int vc, double kmc, int le)
                {
                    var (ve, kme, offe) = proj[le];
                    if (ve < 0) return entradas[le].DistanceTo(Esgotos.PontoEm(vias[vc].Al, kmc)) * 1.3;
                    double extra = offe + pt.LarguraFaixa / 2;
                    if (ve == vc) return Math.Abs(kme - kmc) + extra;
                    var jn = vias[ve].Juncoes.Where(j => j.outra == vc).ToList();
                    if (jn.Count == 0) return entradas[le].DistanceTo(Esgotos.PontoEm(vias[vc].Al, kmc)) * 1.3;
                    return jn.Min(j => Math.Abs(kme - j.kmProprio) + Math.Abs(j.kmOutra - kmc)) + extra;
                }
                double Cota(Alignment al, double km) { var p = Esgotos.PontoEm(al, Math.Max(al.StartingStation, Math.Min(al.EndingStation, km))); return Esgotos.Cota(sup, p.X, p.Y, double.NaN); }
                var colunas = TabelaCsv.Ler(Path.Combine(pasta, Iluminacao.Csv), 3) is TabelaCsv tc ? tc.Linhas.Select(l => new Point2d(tc.D(l, "X"), tc.D(l, "Y"))).ToList() : new List<Point2d>();

                // ---- candidatos (ou localização imposta)
                var impostas = Aguas.Pontos(db, tr, c.LayerImposta);
                var cands = new List<Cand>();
                double maxTMDA = Math.Max(1, vias.Max(v => v.TMDA));
                foreach (var v in vias.Select((v, i) => (v, i)))
                {
                    var al = v.v.Al;
                    IEnumerable<double> kms = impostas.Count > 0
                        ? impostas.Select(p => { double s = 0, o = 0; try { al.StationOffset(p.X, p.Y, ref s, ref o); } catch { return double.NaN; } return Math.Abs(o) < 15 && s >= al.StartingStation && s <= al.EndingStation ? s : double.NaN; }).Where(s => !double.IsNaN(s))
                        : Enumerable.Range(0, (int)(al.Length / 2) + 1).Select(k => al.StartingStation + k * 2.0);
                    foreach (var km in kms)
                    {
                        var k = new Cand { V = v.v, Km = km };
                        double x = 0, y = 0; al.PointLocation(km, v.v.LadoLotes * (pt.LarguraFaixa / 2 + c.BaiaLargura / 2), ref x, ref y); k.X = x; k.Y = y;
                        var a = Esgotos.PontoEm(al, Math.Max(al.StartingStation, km - 1)); var b = Esgotos.PontoEm(al, Math.Min(al.EndingStation, km + 1)); k.Ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
                        double z1 = Cota(al, km - 5), z2 = Cota(al, km + 5);
                        k.Incl = double.IsNaN(z1) || double.IsNaN(z2) ? 0 : Math.Abs(z2 - z1) / Math.Min(10, al.Length) * 100;
                        var p0 = Esgotos.PontoEm(al, Math.Max(al.StartingStation, km - 10)); var p1 = Esgotos.PontoEm(al, km); var p2 = Esgotos.PontoEm(al, Math.Min(al.EndingStation, km + 10));
                        k.Raio = Raio(p0, p1, p2);
                        k.DistJunc = Math.Min(Math.Min(km - al.StartingStation, al.EndingStation - km), v.v.Juncoes.Count > 0 ? v.v.Juncoes.Min(j => Math.Abs(j.kmProprio - km)) : double.MaxValue);
                        k.Dist = Enumerable.Range(0, entradas.Count).Select(le => Percurso(v.i, km, le)).ToArray();
                        double exc = k.Dist.Sum(dd => Math.Max(0, dd - c.DistMax));
                        k.Violacoes = (exc > 0 ? 1 : 0) + (k.Incl > c.InclinacaoMax ? 1 : 0) + (k.Raio < c.RaioMin ? 1 : 0) + (k.DistJunc < c.AfastEntroncamento ? 1 : 0);
                        k.Pontos = exc * 2 + Math.Max(0, k.Incl - c.InclinacaoMax) * 20 + (k.Raio < c.RaioMin ? 30 : 0) + Math.Max(0, c.AfastEntroncamento - k.DistJunc) * 2
                                   + (c.EvitarTrafego ? 25 * v.v.TMDA / maxTMDA : 0) + (k.Dist.Length > 0 ? k.Dist.Max() / 20 : 0);
                        cands.Add(k);
                    }
                }
                if (cands.Count == 0) { Log("ERRO: nenhuma posicao candidata para o ponto de recolha."); return; }
                // ---- escolha: um ponto de recolha se servir todos os lotes a menos de DistMax; senão vários,
                //      escolhidos um a um pelo n.º de lotes ainda não servidos (sem violar os outros critérios, se possível)
                var best = cands.OrderBy(k => k.Violacoes).ThenBy(k => k.Pontos).First();
                var pontos = new List<Cand> { best };
                int Outras(Cand k) => (k.Incl > c.InclinacaoMax ? 1 : 0) + (k.Raio < c.RaioMin ? 1 : 0) + (k.DistJunc < c.AfastEntroncamento ? 1 : 0);
                if (hab <= 0) Log("RSU: sem fogos de habitacao (industria, armazens ou equipamentos): os residuos das atividades sao geridos pelos produtores; previsto um ponto de recolha para os residuos equiparados a urbanos.");
                if (hab > 0 && impostas.Count == 0 && entradas.Count > 0 && best.Dist.Any(x => x > c.DistMax))
                {
                    pontos.Clear();
                    var porServir = new HashSet<int>(Enumerable.Range(0, entradas.Count));
                    while (porServir.Count > 0)
                    {
                        var esc = cands.Where(k => pontos.All(q => Math.Sqrt(Math.Pow(q.X - k.X, 2) + Math.Pow(q.Y - k.Y, 2)) > 2 * c.BaiaComprimento + 20))
                                       .Select(k => (k, n: porServir.Count(i => k.Dist[i] <= c.DistMax))).Where(t => t.n > 0)
                                       .OrderBy(t => Outras(t.k)).ThenByDescending(t => t.n).ThenBy(t => t.k.Pontos).FirstOrDefault();
                        if (esc.k == null) break;
                        pontos.Add(esc.k);
                        porServir.RemoveWhere(i => esc.k.Dist[i] <= c.DistMax);
                    }
                    if (pontos.Count == 0) pontos.Add(best);
                }
                // cada lote no ponto mais próximo; contentores de cada ponto pela população que serve
                var servido = Enumerable.Range(0, entradas.Count).Select(i => pontos.OrderBy(q => q.Dist[i]).First()).ToArray();
                var dist = Enumerable.Range(0, entradas.Count).Select(i => servido[i].Dist[i]).ToArray();
                var calcP = new List<List<Calc>>(); var habP = new List<double>();
                for (int q = 0; q < pontos.Count; q++)
                {
                    double share = entradas.Count > 0 ? (double)servido.Count(x => x == pontos[q]) / entradas.Count : 1.0 / pontos.Count;
                    habP.Add(hab * share);
                    calcP.Add(pontos.Count == 1 ? calc : Contentores(c, hab * share, out _, out _, null));
                }
                if (pontos.Count > 1) foreach (var k in calc) k.N = calcP.Sum(l => l.First(x => x.F == k.F).N);
                var dIPs = pontos.Select(b => colunas.Count > 0 ? colunas.Min(q => Math.Sqrt(Math.Pow(q.X - b.X, 2) + Math.Pow(q.Y - b.Y, 2))) : double.NaN).ToList();
                for (int q = 0; q < pontos.Count; q++)
                {
                    var b = pontos[q];
                    var dq = Enumerable.Range(0, entradas.Count).Where(i => servido[i] == b).Select(i => dist[i]).DefaultIfEmpty(0).Max();
                    Log($"RSU: ponto de recolha {(pontos.Count > 1 ? $"RSU{q + 1} " : "")}em {b.V.Al.Name} km {b.Km:F0}; {servido.Count(x => x == b)} lotes, distancia maxima {dq:F0} m (limite {c.DistMax:F0} m), inclinacao {b.Incl:F1} %, raio {Math.Min(b.Raio, 9999):F0} m, a {b.DistJunc:F0} m do entroncamento; {(double.IsNaN(dIPs[q]) ? "iluminacao nao verificada" : $"coluna de IP a {dIPs[q]:F0} m")}" +
                        (pontos.Count > 1 ? "; " + string.Join(" + ", calcP[q].Where(k => k.N > 0).Select(k => $"{k.N}x{k.F.Capacidade:0} l {k.F.Nome.Split(' ')[0].ToLowerInvariant()}")) : "") + ".");
                }
                if (pontos.Count > 1) Log($"RSU: {pontos.Count} pontos de recolha para que nenhum lote fique a mais de {c.DistMax:F0} m.");
                bool viola = dist.Any(x => x > c.DistMax + 1e-6) || pontos.Any(b => Outras(b) > 0);
                if (viola) Log("AVISO: nenhuma localizacao cumpre todos os criterios - escolhida a menos desfavoravel (justificar na memoria e com a entidade gestora).");

                // ---- desenho
                var estilo = Apresentacao.GarantirEstiloTexto(db, tr);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                Folhas.LimparLayer(db, tr, LayerPlanta, 30);
                var tipo = Folhas.Tracejado(db, tr);
                var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = LayerPlanta, Tracejado = tipo, LtEscala = Folhas.EscalaTracejado(tr, tipo, 0.5) };
                short Cor(string cor) => cor switch { "azul" => 5, "amarelo" => 2, "verde" => 3, _ => 8 };
                var ocup = new List<Extents2d>();
                for (int q = 0; q < pontos.Count; q++)
                {
                    var b = pontos[q];
                    var baia = Infra.Ret(b.X, b.Y, b.Ang, c.BaiaComprimento, c.BaiaLargura);
                    d.HachuraEscala(baia, 8, "ANSI31", 0.06); d.Polilinha(baia.Append(baia[0]), 7, LineWeight.LineWeight035);
                    // contentores alinhados na baia
                    double ux = Math.Cos(b.Ang), uy = Math.Sin(b.Ang), pos = -c.BaiaComprimento / 2 + 0.6;
                    foreach (var k in calcP[q])
                        for (int n = 0; n < k.N; n++)
                        {
                            bool eco = k.F.Capacidade >= 2000; double lg = eco ? 1.6 : 1.37;
                            double cx = b.X + ux * (pos + lg / 2), cy = b.Y + uy * (pos + lg / 2);
                            if (eco) d.HachuraEscala(Infra.Circulo(cx, cy, 0.8, 24).ToList(), Cor(k.F.Cor), "SOLID", 1);
                            else d.HachuraEscala(Infra.Ret(cx, cy, b.Ang, 1.37, 1.07), Cor(k.F.Cor), "SOLID", 1);
                            pos += lg + 0.4;
                        }
                    Infra.Etiqueta(d, b.X, b.Y, 1, new[] { pontos.Count > 1 ? $"PONTO DE RECOLHA DE RSU {q + 1}" : "PONTO DE RECOLHA DE RSU", string.Join(" + ", calcP[q].Where(k => k.N > 0).Select(k => $"{k.N}×{k.F.Capacidade:0} l {k.F.Nome.Split(' ')[0].ToLowerInvariant()}")) }, new short[] { 30, Folhas.CorTexto }, 0.5, ocup, b.Ang);
                    d.Polilinha(Infra.Circulo(b.X, b.Y, c.DistMax, 96).Append(Infra.Circulo(b.X, b.Y, c.DistMax, 96).First()), 30, LineWeight.LineWeight018, true);
                }
                string Ponto(int i) => pontos.Count > 1 ? $"RSU{pontos.IndexOf(servido[i]) + 1}: " : "";
                for (int i = 0; i < entradas.Count; i++)
                {
                    bool ok = dist[i] <= c.DistMax;
                    d.HachuraEscala(Infra.Circulo(entradas[i].X, entradas[i].Y, 0.5).ToList(), ok ? (short)3 : (short)1, "SOLID", 1);
                    Infra.Etiqueta(d, entradas[i].X, entradas[i].Y, 1, new[] { $"{nomes[i]}: {Ponto(i)}{dist[i]:0} m" }, new short[] { ok ? Folhas.CorTexto : (short)1 }, 0.5, ocup);
                }

                // ---- folha
                ModeloFolhas.EspecialidadeAtual = "RSU";
                try
                {
                    var ext = new Extents3d(new Point3d(best.X, best.Y, 0), new Point3d(best.X, best.Y, 0));
                    foreach (var b in pontos) ext.AddPoint(new Point3d(b.X, b.Y, 0));
                    foreach (var l in lotes) foreach (var p in l.pol) ext.AddPoint(new Point3d(p.X, p.Y, 0));
                    foreach (var e in entradas) ext.AddPoint(e);
                    ext = new Extents3d(new Point3d(ext.MinPoint.X - 15, ext.MinPoint.Y - 15, 0), new Point3d(ext.MaxPoint.X + 15, ext.MaxPoint.Y + 15, 0));
                    var crit = CriteriosTodos(c, pontos, dIPs, servido, dist);
                    int esc = FolhaUnica.Criar(db, tr, "PL_RSU", c.Formato, c.Legenda, ext, new[] { LayerPlanta }, estilo, (dd, x, y, w, h) =>
                    {
                        dd.Texto("EQUIPAMENTOS DE DEPOSIÇÃO", x, y - 3, 2.2, 0, AttachmentPoint.MiddleLeft); y -= 7;
                        y = FolhaUnica.Quadro(dd, x, y, new[] { 28.0, 14, 14, 14, 18 }, new[] { "Fração", "kg/dia", "m³/recolha", "N.º", "Contentor" },
                            calc.Select(k => new[] { k.F.Nome, k.Kg.ToString("F1", PT), k.V_recolha.ToString("F2", PT), k.N.ToString(), $"{k.F.Capacidade:0} l" }), 1.4);
                        dd.Texto("VERIFICAÇÃO DA LOCALIZAÇÃO", x, y - 2, 2.0, 0, AttachmentPoint.MiddleLeft); y -= 6;
                        y = FolhaUnica.Quadro(dd, x, y, new[] { 36.0, 16, 18, 18 }, new[] { "Critério", "Limite", "Valor", "Verificação" }, crit, 1.4);
                        dd.Texto("DISTÂNCIA PEDONAL AOS LOTES", x, y - 2, 2.0, 0, AttachmentPoint.MiddleLeft); y -= 6;
                        y = FolhaUnica.Quadro(dd, x, y, new[] { 30.0, 25, 25 }, new[] { "Lote", "Distância (m)", "Verificação" },
                            Enumerable.Range(0, entradas.Count).OrderBy(i => nomes[i]).Select(i => new[] { nomes[i], Ponto(i) + dist[i].ToString("F0", PT), dist[i] <= c.DistMax ? "Verifica" : "Não verifica" }), 1.4);
                        dd.MTexto($"Produção: {hab:0} habitantes × {c.Capitacao:0.00} kg/hab/dia = {kgTot:0.0} kg/dia" + (c.CompostagemDomestica ? $"; {kgComp:0.0} kg/dia de biorresíduos desviados por compostagem doméstica nos lotes." : "."), x, y, 1.4, w);
                    }, Log);
                    Log($"Folha de RSU a 1/{esc}.");
                }
                finally { ModeloFolhas.EspecialidadeAtual = null; ModeloFolhas.Fechar(); }
                Relatorio(pasta, c, calc, hab, kgTot, kgComp, pontos, habP, servido, dist, nomes, dIPs, Log);
                tr.Commit();
                Log("C3DRSU concluido.\n");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DRSU: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
        }

        static double Raio(Point3d a, Point3d b, Point3d c)
        {
            double A = a.DistanceTo(b), B = b.DistanceTo(c), C = c.DistanceTo(a);
            double s = Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) / 2;
            return s < 1e-6 ? double.MaxValue : A * B * C / (4 * s);
        }

        public static List<Calc> Contentores(CriteriosRsu c, double hab, out double kgTot, out double kgComp, Action<string> log)
        {
            kgTot = hab * c.Capitacao;
            kgComp = c.CompostagemDomestica ? kgTot * c.Biorresiduos_pct / 100 * c.Compostada_pct / 100 : 0;
            double somaSel = c.Fracoes.Where(f => f.Percentagem > 0).Sum(f => f.Percentagem);
            var res = new List<Calc>();
            foreach (var f in c.Fracoes)
            {
                double kg = f.Percentagem > 0 ? kgTot * f.Percentagem / 100 : kgTot * (100 - somaSel) / 100 - kgComp;
                var k = new Calc { F = f, Kg = Math.Max(0, kg) };
                k.V_dia = k.Kg / Math.Max(1, f.Densidade); k.V_recolha = k.V_dia * f.Intervalo;
                k.N = Math.Max(1, (int)Math.Ceiling(k.V_recolha / (f.Capacidade / 1000 * c.Enchimento)));
                res.Add(k);
            }
            log?.Invoke($"RSU: {hab:0} habitantes, {kgTot:F1} kg/dia; " + string.Join("; ", res.Select(k => $"{k.F.Nome} {k.N} x {k.F.Capacidade:0} l ({k.V_recolha:F2} m3 por recolha)")) + ".");
            return res;
        }

        static List<string[]> CriteriosTodos(CriteriosRsu c, List<Cand> pontos, List<double> dIPs, Cand[] servido, double[] dist)
        {
            var res = new List<string[]>();
            for (int q = 0; q < pontos.Count; q++)
            {
                var dq = Enumerable.Range(0, dist.Length).Where(i => servido[i] == pontos[q]).Select(i => dist[i]).DefaultIfEmpty(0).Max();
                foreach (var l in Criterios(c, pontos[q], dIPs[q], dq))
                    res.Add(pontos.Count > 1 ? new[] { $"RSU{q + 1} – {l[0]}", l[1], l[2], l[3] } : l);
            }
            return res;
        }

        static List<string[]> Criterios(CriteriosRsu c, Cand b, double dIP, double dMax) => new()
        {
            new[] { "Distância pedonal máxima aos lotes", $"≤ {c.DistMax:0} m", $"{dMax:0} m", dMax <= c.DistMax ? "Verifica" : "Não verifica" },
            new[] { "Inclinação longitudinal da via", $"≤ {c.InclinacaoMax:0.#} %", $"{b.Incl:0.0} %", b.Incl <= c.InclinacaoMax ? "Verifica" : "Não verifica" },
            new[] { "Raio em planta (fora de curva)", $"≥ {c.RaioMin:0} m", b.Raio > 5000 ? "reta" : $"{b.Raio:0} m", b.Raio >= c.RaioMin ? "Verifica" : "Não verifica" },
            new[] { "Afastamento a entroncamentos", $"≥ {c.AfastEntroncamento:0} m", $"{b.DistJunc:0} m", b.DistJunc >= c.AfastEntroncamento ? "Verifica" : "Não verifica" },
            new[] { "Iluminação do local (coluna de IP)", "≤ 15 m", double.IsNaN(dIP) ? "–" : $"{dIP:0} m", double.IsNaN(dIP) ? "a verificar" : dIP <= 15 ? "Verifica" : "Não verifica" },
            new[] { "Recolha sem bloqueio da via", "baia própria", $"{c.BaiaComprimento:0.0} × {c.BaiaLargura:0.0} m", "Verifica" },
        };

        static void Relatorio(string pasta, CriteriosRsu c, List<Calc> calc, double hab, double kgTot, double kgComp, List<Cand> pontos, List<double> habP, Cand[] servido, double[] dist, List<string> nomes, List<double> dIPs, Action<string> log)
        {
            try
            {
                var sb = new StringBuilder("Fracao;Percentagem (%);Producao (kg/dia);Massa volumica (kg/m3);Volume (m3/dia);Intervalo (dias);Volume por recolha (m3);Contentor;Capacidade (l);Numero\n");
                foreach (var k in calc) sb.AppendLine(string.Join(";", k.F.Nome, (k.F.Percentagem > 0 ? k.F.Percentagem : 100 - c.Fracoes.Where(f => f.Percentagem > 0).Sum(f => f.Percentagem)).ToString("F0", PT), k.Kg.ToString("F2", PT), k.F.Densidade.ToString("F0", PT), k.V_dia.ToString("F3", PT), k.F.Intervalo.ToString("F0", PT), k.V_recolha.ToString("F3", PT), k.F.Contentor, k.F.Capacidade.ToString("F0", PT), k.N));
                sb.AppendLine().AppendLine("Lote;Distancia (m);Verifica;Ponto");
                for (int i = 0; i < nomes.Count; i++) sb.AppendLine($"{nomes[i]};{dist[i].ToString("F1", PT)};{(dist[i] <= c.DistMax ? "Sim" : "Nao")};RSU{pontos.IndexOf(servido[i]) + 1}");
                sb.AppendLine().AppendLine("Criterio;Limite;Valor;Verificacao");
                foreach (var l in CriteriosTodos(c, pontos, dIPs, servido, dist)) sb.AppendLine(string.Join(";", l));
                sb.AppendLine().AppendLine("Ponto;Via;Km;X;Y;Habitantes;Producao (kg/dia);Compostagem (kg/dia)");
                for (int q = 0; q < pontos.Count; q++)
                {
                    var b = pontos[q]; double fr = hab > 0 ? habP[q] / hab : 1.0 / pontos.Count;
                    sb.AppendLine($"RSU{q + 1};{b.V.Al.Name};{b.Km.ToString("F1", PT)};{b.X.ToString("F2", PT)};{b.Y.ToString("F2", PT)};{habP[q].ToString("F0", PT)};{(kgTot * fr).ToString("F1", PT)};{(kgComp * fr).ToString("F1", PT)}");
                }
                var f = Path.Combine(pasta, Csv);
                File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
                log($"Tabela gravada em: {f}");
            }
            catch (System.Exception ex) { log($"AVISO: CSV nao gravado ({ex.Message})"); }
        }
    }
}
