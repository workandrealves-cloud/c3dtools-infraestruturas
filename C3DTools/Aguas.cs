using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using CivSurface = Autodesk.Civil.DatabaseServices.Surface;
using Ent = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace C3DTools
{
    /// <summary>
    /// C3DAGUAS: rede de distribuição de água ao longo dos eixos "Aguas" (ramificada), com marcos de incêndio
    /// (layer MARCOS_INCENDIO), ramais domiciliários (layer RAMAIS_AGUA), válvulas, ventosas e descargas;
    /// cálculo hidráulico (DR 23/95), planta em faixas no layout do gabinete e quadro de cálculo.
    /// </summary>
    public class Aguas
    {
        public const string LayerPlanta = "C-PLANTA-AGUAS", LayerMarcos = "MARCOS_INCENDIO", LayerRamais = "RAMAIS_AGUA";
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        const short CorConduta = 3, CorValvula = 5, CorMarco = 1, CorRamal = 1;

        class Eixo { public Alignment Al; public List<NoAgua> Nos = new(); public int Recetor = -1; public double KmJ; public bool JusanteNoFim; public bool Inverter; }

        [CommandMethod("C3DAGUAS")]
        public void Rede()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database; var ed = doc.Editor; var civ = CivilApplication.ActiveDocument;
            void Log(string m) => ed.WriteMessage("\n" + m);
            try
            {
                var pasta = Esgotos.PastaDoDesenho(doc);
                var c = CriteriosAguas.Carregar(pasta, out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de criterios das aguas: {cfg}" : $"Criterios lidos de: {cfg}");

                using var tr = db.TransactionManager.StartTransaction();
                var als = Esgotos.ProcurarColetores(civ, tr, c.Alinhamento);
                if (als.Count == 0) { Log($"AVISO: sem eixos '{c.Alinhamento}' (layer EIXO_AGUAS vazia) - especialidade nao calculada. Se for necessaria, desenha o eixo nessa layer."); return; }
                var sup = Esgotos.ProcurarSuperficie(civ, tr, c.Superficie);
                if (sup == null) { Log($"ERRO: superficie '{c.Superficie}' nao existe."); return; }
                var pav = Esgotos.ProcurarSuperficie(civ, tr, "Pavimento");
                double Z(double x, double y) => Esgotos.Cota(pav, x, y, Esgotos.Cota(sup, x, y, double.NaN));

                var marcos = Pontos(db, tr, LayerMarcos);
                var ramais = Pontos(db, tr, LayerRamais);

                // 1. ligações entre eixos (o afluente termina sobre outro eixo)
                var eixos = als.Select(a => new Eixo { Al = a }).ToList();
                var lig = Infra.Ligacoes(als, c.LigacaoNoFim);
                for (int i = 0; i < eixos.Count; i++) { eixos[i].Recetor = lig[i].recetor; eixos[i].KmJ = lig[i].km; eixos[i].JusanteNoFim = lig[i].fim; }
                var principal = eixos.Where(e => e.Recetor < 0).OrderByDescending(e => e.Al.Name.Equals(c.Alinhamento, StringComparison.OrdinalIgnoreCase) || e.Al.Name.EndsWith(" 1")).ThenByDescending(e => e.Al.Length).First();
                foreach (var e in eixos.Where(e => e.Recetor < 0 && e != principal)) Log($"AVISO: eixo '{e.Al.Name}' nao liga a nenhum outro - ignorado.");

                // 2. nós de cálculo de cada eixo (extremos, pontos notáveis, ligações, marcos, máx. DistMaxNos)
                List<double> Estacoes(Eixo e)
                {
                    var al = e.Al;
                    var ch = al.GetStationSet(StationTypes.GeometryPoint).Where(s => !s.GeometryStationType.ToString().Contains("PI")).Select(s => s.RawStation)
                               .Concat(eixos.Where(x => x.Recetor == eixos.IndexOf(e)).Select(x => x.KmJ))
                               .Concat(marcos.Select(m => EstacaoPerto(al, m, 20)).Where(s => s != null).Select(s => s.Value))
                               .Append(al.StartingStation).Append(al.EndingStation)
                               .Select(s => Math.Min(Math.Max(Math.Round(s, 3), al.StartingStation), al.EndingStation)).Distinct().OrderBy(s => s).ToList();
                    var kms = new List<double>();
                    for (int i = 0; i < ch.Count - 1; i++)
                    {
                        double a = ch[i], b = ch[i + 1];
                        if (b - a < 0.5) continue;
                        int n = (int)Math.Ceiling((b - a) / c.DistMaxNos - 1e-9);
                        for (int k = 0; k < n; k++) kms.Add(a + (b - a) * k / n);
                    }
                    kms.Add(ch.Last());
                    return kms;
                }
                var trocos = new List<TrocoAgua>();
                var todos = new List<NoAgua>();
                var ordem = new List<Eixo> { principal };
                for (int q = 0; q < ordem.Count; q++)
                    ordem.AddRange(eixos.Where(e => e.Recetor == eixos.IndexOf(ordem[q]) && !ordem.Contains(e)));
                foreach (var e in ordem)
                {
                    var kms = Estacoes(e);
                    // sentido: do lado da ligação para fora
                    bool doFim = e == principal ? c.LigacaoNoFim : e.JusanteNoFim;
                    if (doFim) kms.Reverse();
                    foreach (var km in kms)
                    {
                        var p = Esgotos.PontoEm(e.Al, km);
                        e.Nos.Add(new NoAgua { X = p.X, Y = p.Y, Terreno = Z(p.X, p.Y), Coletor = e.Al.Name });
                    }
                    if (e != principal)
                    {
                        var rec = eixos[e.Recetor];
                        var noR = rec.Nos.OrderBy(n => Math.Pow(n.X - e.Nos[0].X, 2) + Math.Pow(n.Y - e.Nos[0].Y, 2)).First();
                        e.Nos[0] = noR; noR.Juncao = true;
                    }
                    for (int i = 1; i < e.Nos.Count; i++)
                    {
                        var a = e.Nos[i - 1]; var b = e.Nos[i];
                        var t = new TrocoAgua { De = a, Para = b, L = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) };
                        b.Pai = a; b.TrocoPai = t; a.Filhos.Add(b); trocos.Add(t);
                    }
                    e.Nos[^1].Extremo = true;
                    foreach (var n in e.Nos) if (!todos.Contains(n)) todos.Add(n);
                }
                var raiz = principal.Nos[0];

                // marcos: no nó mais próximo; sem marcos desenhados, um em cada extremo da rede
                var ligMarcos = new List<(NoAgua no, Point3d pt)>();
                foreach (var m in marcos)
                {
                    var n = todos.OrderBy(x => Math.Pow(x.X - m.X, 2) + Math.Pow(x.Y - m.Y, 2)).First();
                    if (Math.Sqrt(Math.Pow(n.X - m.X, 2) + Math.Pow(n.Y - m.Y, 2)) > 25) continue;
                    n.Marco = true; ligMarcos.Add((n, m));
                }
                if (marcos.Count == 0)
                {
                    foreach (var n in todos.Where(x => x.Extremo)) { n.Marco = true; ligMarcos.Add((n, Afastado(n, todos, 1.5))); }
                    Log($"Sem marcos de incendio na layer {LayerMarcos}: colocado um em cada extremo da rede ({ligMarcos.Count}). Desenha os teus nessa layer para os definires.");
                }

                // nomes: nós notáveis "Nó k" (ligação, junções, extremos, marcos); restantes n.k
                int nNo = 0, nAux = 0;
                foreach (var n in todos) n.Nome = (n == raiz || n.Juncao || n.Extremo || n.Marco) ? $"Nó {++nNo}" : $"n{++nAux}";
                for (int i = 0; i < trocos.Count; i++) trocos[i].Nome = $"T{i + 1}";

                // 3. cálculo. Pressão mínima de serviço: 100 + 40 n kPa (n = pisos acima do solo; art. 21.º do DR 23/95)
                var memA = DadosMemoria.Carregar(pasta, null, out _, out _);
                double pReg = 10 + 4 * Math.Max(1, memA.PisosAcimaSolo);
                if (pReg > c.PressaoMin_mca + 0.01) { Log($"Pressao minima de servico {pReg:F0} m c.a. para {memA.PisosAcimaSolo} pisos acima do solo (100 + 40 n kPa, DR 23/95), em vez de {c.PressaoMin_mca:F0}."); c.PressaoMin_mca = pReg; }
                Abastecimento.Calcular(raiz, trocos, c, Log);
                Relatorio(pasta, todos, trocos, c, Log, ramais, Z);

                // 4. planta (model space)
                var estilo = Apresentacao.GarantirEstiloTexto(db, tr);
                Folhas.GarantirLayer(db, tr, LayerMarcos, CorMarco, true);
                Folhas.GarantirLayer(db, tr, LayerRamais, CorRamal, true);
                var dn = DesenharPlanta(db, tr, c, ordem, todos, trocos, raiz, ligMarcos, ramais, estilo, Log);

                // 5. folhas: planta em faixas e quadro de cálculo
                var caminhos = ordem.Select(e => e.Nos.Select(n => new Point2d(n.X, n.Y)).ToList()).ToList();
                // nas plantas de águas só ficam o levantamento e a rede de águas
                var ocultas = PlantaFaixas.OcultasExceto(LayerPlanta);
                PlantaFaixas.Gerar(db, tr, "PL_Aguas", c.Formato, c.Legenda, c.EscalaPlanta, caminhos, Simbologia(c, dn), ocultas, estilo, Log);
                QuadroCalculo(db, tr, c, todos, trocos, estilo, Log);
                tr.Commit();
                Log("C3DAGUAS concluido.\n");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DAGUAS: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
            finally { ModeloFolhas.Fechar(); }
        }

        static double? EstacaoPerto(Alignment al, Point3d p, double tol)
        {
            double st = 0, off = 0;
            try { al.StationOffset(p.X, p.Y, ref st, ref off); } catch { return null; }
            return Math.Abs(off) <= tol && st >= al.StartingStation && st <= al.EndingStation ? st : null;
        }

        static Point3d Afastado(NoAgua n, List<NoAgua> todos, double d)
        {
            var viz = n.Pai ?? n.Filhos.FirstOrDefault();
            if (viz == null) return new Point3d(n.X + d, n.Y, 0);
            var v = new Vector2d(n.X - viz.X, n.Y - viz.Y); v = v.Length > 1e-6 ? v.GetNormal() : Vector2d.XAxis;
            return new Point3d(n.X - v.Y * d, n.Y + v.X * d, 0);
        }

        /// Pontos, círculos e blocos de uma layer.
        internal static List<Point3d> Pontos(Database db, Transaction tr, string layer)
        {
            var l = new List<Point3d>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Ent)))) continue;
                var e = (Ent)tr.GetObject(id, OpenMode.ForRead);
                if (!e.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase)) continue;
                if (e is DBPoint pt) l.Add(pt.Position); else if (e is Circle ci) l.Add(ci.Center); else if (e is BlockReference br) l.Add(br.Position);
            }
            return l;
        }

        // ---------------- planta ----------------

        /// Válvula (dois triângulos opostos) centrada em p, orientada segundo 'ang'.
        internal static void Valvula(Desenho d, double x, double y, double ang, double s, short cor)
        {
            double c = Math.Cos(ang), si = Math.Sin(ang);
            (double, double) R(double u, double v) => (x + u * c - v * si, y + u * si + v * c);
            d.HachuraEscala(new List<(double, double)> { R(-s, -s * 0.6), R(-s, s * 0.6), R(0, 0) }, cor, "SOLID", 1);
            d.HachuraEscala(new List<(double, double)> { R(s, -s * 0.6), R(s, s * 0.6), R(0, 0) }, cor, "SOLID", 1);
            d.Polilinha(new[] { R(-s, -s * 0.6), R(-s, s * 0.6), R(s, -s * 0.6), R(s, s * 0.6), R(-s, -s * 0.6) }, cor, LineWeight.LineWeight018);
        }

        static double Legivel(double a) { while (a > Math.PI / 2) a -= Math.PI; while (a <= -Math.PI / 2) a += Math.PI; return a; }

        static List<int> DesenharPlanta(Database db, Transaction tr, CriteriosAguas c, List<Eixo> ordem, List<NoAgua> todos, List<TrocoAgua> trocos,
                                        NoAgua raiz, List<(NoAgua no, Point3d pt)> marcos, List<Point3d> ramais, ObjectId estilo, Action<string> log)
        {
            double P = c.EscalaPlanta / 1000.0;
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            Folhas.LimparLayer(db, tr, LayerPlanta, CorConduta);
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = LayerPlanta };

            // condutas e etiqueta por eixo e diâmetro ("Rede a executar DN110 - PEAD")
            foreach (var t in trocos) d.Linha(t.De.X, t.De.Y, t.Para.X, t.Para.Y, CorConduta, LineWeight.LineWeight050);
            foreach (var e in ordem)
            {
                var ts = trocos.Where(t => e.Nos.Contains(t.Para) && e.Nos.Contains(t.De)).ToList();
                int i = 0;
                while (i < ts.Count)
                {
                    int j = i; while (j + 1 < ts.Count && ts[j + 1].Tubo.DN == ts[i].Tubo.DN) j++;
                    var maior = ts.Skip(i).Take(j - i + 1).OrderByDescending(t => t.L).First();
                    double ang = Math.Atan2(maior.Para.Y - maior.De.Y, maior.Para.X - maior.De.X), al = Legivel(ang);
                    double xm = (maior.De.X + maior.Para.X) / 2, ym = (maior.De.Y + maior.Para.Y) / 2;
                    d.Texto($"Rede a executar DN{ts[i].Tubo.DN} - PEAD", xm - Math.Sin(al) * 2 * P, ym + Math.Cos(al) * 2 * P, 3.0 * P, al, AttachmentPoint.BottomCenter);
                    i = j + 1;
                }
            }

            // nós notáveis
            foreach (var n in todos.Where(n => n.Nome.StartsWith("Nó")))
                d.Texto(n.Nome, n.X + 1.5 * P, n.Y - 1.5 * P, 2.8 * P, 0, AttachmentPoint.TopLeft);

            // válvulas de seccionamento: na ligação e no início de cada ramificação
            void ValvulaNoTroco(NoAgua a, NoAgua b)
            {
                var v = new Vector2d(b.X - a.X, b.Y - a.Y); double L = v.Length; if (L < 0.1) return;
                var u = v / L; double dd = Math.Min(2.0, L / 3);
                Valvula(d, a.X + u.X * dd, a.Y + u.Y * dd, Math.Atan2(u.Y, u.X), 1.4 * P, CorValvula);
            }
            if (raiz.Filhos.Count > 0) ValvulaNoTroco(raiz, raiz.Filhos[0]);
            foreach (var n in todos.Where(n => n.Juncao)) foreach (var f in n.Filhos) ValvulaNoTroco(n, f);

            // ventosas (pontos altos) e descargas (pontos baixos) ao longo de cada eixo
            int vent = 0, desc = 0;
            foreach (var e in ordem)
                for (int i = 1; i < e.Nos.Count - 1; i++)
                {
                    var a = e.Nos[i - 1]; var n = e.Nos[i]; var b = e.Nos[i + 1];
                    bool alto = n.Terreno > a.Terreno + 0.3 && n.Terreno > b.Terreno + 0.3, baixo = n.Terreno < a.Terreno - 0.3 && n.Terreno < b.Terreno - 0.3;
                    if (!alto && !baixo) continue;
                    var p = Afastado(n, todos, 2.0);
                    d.Linha(n.X, n.Y, p.X, p.Y, CorValvula, LineWeight.LineWeight025);
                    double ang = Math.Atan2(p.Y - n.Y, p.X - n.X);
                    Valvula(d, (n.X + p.X) / 2, (n.Y + p.Y) / 2, ang, 1.0 * P, CorValvula);
                    if (alto) { d.Retangulo(p.X - 0.8 * P, p.Y - 0.8 * P, p.X + 0.8 * P, p.Y + 0.8 * P, CorValvula, LineWeight.LineWeight025); vent++; }
                    else { d.HachuraEscala(new List<(double, double)> { (p.X - 0.9 * P, p.Y), (p.X + 0.9 * P, p.Y), (p.X, p.Y - 1.4 * P) }, CorValvula, "SOLID", 1); desc++; }
                }

            // marcos de incêndio: derivação, válvula e marco
            foreach (var (no, pt) in marcos)
            {
                d.Linha(no.X, no.Y, pt.X, pt.Y, CorMarco, LineWeight.LineWeight035);
                double ang = Math.Atan2(pt.Y - no.Y, pt.X - no.X);
                Valvula(d, (no.X + pt.X) / 2, (no.Y + pt.Y) / 2, ang, 1.0 * P, CorMarco);
                d.Polilinha(Enumerable.Range(0, 25).Select(i => (pt.X + 1.1 * P * Math.Cos(i * Math.PI / 12), pt.Y + 1.1 * P * Math.Sin(i * Math.PI / 12))), CorMarco, LineWeight.LineWeight035);
                d.HachuraEscala(Enumerable.Range(0, 24).Select(i => (pt.X + 0.55 * P * Math.Cos(i * Math.PI / 12), pt.Y + 0.55 * P * Math.Sin(i * Math.PI / 12))).ToList(), CorMarco, "SOLID", 1);
                d.Texto("MI", pt.X + 1.6 * P, pt.Y, 2.2 * P, 0, AttachmentPoint.MiddleLeft, CorMarco);
            }

            // ramais domiciliários: do ponto mais próximo da conduta até ao lote, com válvula de ramal
            int nr = 0;
            foreach (var r in ramais)
            {
                TrocoAgua melhor = null; Point2d proj = default; double dmin = double.MaxValue;
                foreach (var t in trocos)
                {
                    var a = new Point2d(t.De.X, t.De.Y); var b = new Point2d(t.Para.X, t.Para.Y); var v = b - a;
                    double u = v.Length < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((r.X - a.X) * v.X + (r.Y - a.Y) * v.Y) / (v.X * v.X + v.Y * v.Y)));
                    var q = a + v * u; double dist = q.GetDistanceTo(new Point2d(r.X, r.Y));
                    if (dist < dmin) { dmin = dist; proj = q; melhor = t; }
                }
                if (melhor == null || dmin > 40) continue;
                d.Linha(proj.X, proj.Y, r.X, r.Y, CorRamal, LineWeight.LineWeight035);
                double ang = Math.Atan2(r.Y - proj.Y, r.X - proj.X);
                Valvula(d, proj.X + (r.X - proj.X) * 0.8, proj.Y + (r.Y - proj.Y) * 0.8, ang, 1.0 * P, CorRamal);
                nr++;
            }

            // ligação à rede pública
            string lig = "Ligação à rede existente" + (c.DiametroCondutaPublica_mm is double dp ? $" DN{dp:0}" : "") + $" ({c.EntidadeLigacao})" +
                         (c.PressaoDisponivel_mca is double pd ? $"\\Ppressão disponível {pd.ToString("0.#", C)} m c.a." : "");
            d.MTexto(lig, raiz.X + 2 * P, raiz.Y + 6 * P, 2.5 * P, 70 * P, Folhas.CorTexto, AttachmentPoint.BottomLeft);
            log($"Planta de aguas na layer {LayerPlanta}: {trocos.Count} trocos, {marcos.Count} marcos, {nr} ramais, {vent} ventosas, {desc} descargas.");
            return trocos.Select(t => t.Tubo.DN).Distinct().OrderBy(x => x).ToList();
        }

        static List<EntradaLegenda> Simbologia(CriteriosAguas c, List<int> dns)
        {
            var l = new List<EntradaLegenda>
            {
                new() { Texto = "Conduta existente", Amostra = (d, x, y, w) => { d.Tracejado = Folhas.Tracejado(d.Db, d.Tr); d.LtEscala = Folhas.EscalaTracejado(d.Tr, d.Tracejado, 1); d.Linha(x, y, x + w, y, 6, LineWeight.LineWeight035, tracejado: true); } },
            };
            foreach (var dn in dns)
                l.Add(new() { Texto = $"Conduta {c.Material} - DN{dn} (a executar)", Amostra = (d, x, y, w) => d.Linha(x, y, x + w, y, CorConduta, LineWeight.LineWeight050) });
            l.Add(new() { Texto = "Válvula de seccionamento", Amostra = (d, x, y, w) => { d.Linha(x, y, x + w, y, CorValvula, LineWeight.LineWeight025); Valvula(d, x + w / 2, y, 0, 1.4, CorValvula); } });
            l.Add(new() { Texto = $"Ramal domiciliário {c.Ramal}", Amostra = (d, x, y, w) => { d.Linha(x, y, x + w, y, CorRamal, LineWeight.LineWeight035); Valvula(d, x + w * 0.8, y, 0, 1.0, CorRamal); } });
            l.Add(new() { Texto = $"Marco de incêndio ({c.CaudalMarco_l_s:0} l/s)", Amostra = (d, x, y, w) =>
            {
                d.Linha(x, y, x + w - 2, y, CorMarco, LineWeight.LineWeight035); Valvula(d, x + w / 2 - 2, y, 0, 1.0, CorMarco);
                d.Polilinha(Enumerable.Range(0, 25).Select(i => (x + w - 1 + 1.1 * Math.Cos(i * Math.PI / 12), y + 1.1 * Math.Sin(i * Math.PI / 12))), CorMarco, LineWeight.LineWeight035);
            } });
            l.Add(new() { Texto = "Ventosa (ponto alto)", Amostra = (d, x, y, w) => { d.Linha(x, y, x + w - 1, y, CorValvula, LineWeight.LineWeight025); Valvula(d, x + w / 2, y, 0, 1.0, CorValvula); d.Retangulo(x + w - 1.6, y - 0.8, x + w, y + 0.8, CorValvula, LineWeight.LineWeight025); } });
            l.Add(new() { Texto = "Descarga de fundo (ponto baixo)", Amostra = (d, x, y, w) => { d.Linha(x, y, x + w - 1, y, CorValvula, LineWeight.LineWeight025); Valvula(d, x + w / 2, y, 0, 1.0, CorValvula); d.HachuraEscala(new List<(double, double)> { (x + w - 1.8, y + 0.9), (x + w - 1.8, y - 0.9), (x + w, y) }, CorValvula, "SOLID", 1); } });
            return l;
        }

        // ---------------- quadro de cálculo e relatório ----------------

        static void QuadroCalculo(Database db, Transaction tr, CriteriosAguas c, List<NoAgua> nos, List<TrocoAgua> trocos, ObjectId estilo, Action<string> log)
        {
            Folhas.ApagarLayouts(tr, db, "QC_Aguas");     // folhas do quadro de uma atualização anterior
            var (ax, ay, aw, ah) = Folhas.AreaUtil(c.Formato);
            double h = 4.5;
            int porColuna = (int)((ah - 30) / h) - 3;
            var linhasT = trocos.Select(t => new[] { t.Nome, t.De.Nome, t.Para.Nome, F(t.L), $"DN{t.Tubo.DN}", (t.Tubo.DInt * 1000).ToString("0.0", C), F(t.Qponta), F(t.V), F(Abastecimento.VMax(t.Tubo.DInt)), (t.J * 1000).ToString("0.00", C), F(t.Hf), string.Join("; ", t.Avisos) }).ToList();
            var linhasN = nos.Select(n => new[] { n.Nome, F(n.Terreno), F(n.Piezometrica), F(n.PressaoPonta), n.Marco ? F(n.PressaoIncendio) : "-" }).ToList();
            string[] cabT = { "Troço", "De", "Para", "L (m)", "DN", "Dint (mm)", "Q ponta (l/s)", "V (m/s)", "Vmax (m/s)", "J (m/km)", "Δh (m)", "Observações" };
            double[] wT = { 14, 14, 14, 16, 14, 18, 22, 16, 18, 18, 14, 50 };
            string[] cabN = { "Nó", "Cota (m)", "Cota piez. (m)", "P ponta (m c.a.)", "P incêndio (m c.a.)" };
            double[] wN = { 16, 20, 24, 26, 28 };

            var leg = c.Legenda ?? new Legenda();
            var l2 = new Legenda { Requerente = leg.Requerente, Local = leg.Local, Concelho = leg.Concelho, Projeto = leg.Projeto, Tecnico = leg.Tecnico, Data = leg.Data, Numero = leg.Numero, Versao = leg.Versao, Desenho = "Quadro de cálculo hidráulico - Rede de distribuição de água" };
            int nPag = Math.Max(1, (int)Math.Ceiling(Math.Max(linhasT.Count, linhasN.Count) / (double)porColuna));
            for (int pg = 0; pg < nPag; pg++)
            {
                var ps = Folhas.CriarFolha(db, tr, "QC_Aguas", c.Formato, l2, null, "s/ escala", estilo, pg + 1, nPag, log);
                var d = new Desenho { Tr = tr, Bloco = ps, Db = db, Estilo = estilo, Layer = Folhas.LayerFolha };
                double yT = ay + ah - 8;
                if (pg == 0)
                {
                    d.Texto("Quadro de cálculo hidráulico - Rede de distribuição de água", ax + 6, yT, 4, 0, AttachmentPoint.TopLeft, 30);
                    string p = c.PressaoDisponivel_mca is double pd ? $"{pd:0.#} m c.a." : "não definida (40 m c.a. assumidos)";
                    d.MTexto($"População {c.Populacao:0} hab; capitação {c.Capitacao_l_hab_dia:0} l/hab/dia; fator de ponta {Abastecimento.FatorPonta(c.Populacao).ToString("0.00", C)}; " +
                             $"incêndio {c.CaudalMarco_l_s:0} l/s por marco. Pressão disponível na ligação: {p}. Perdas por Darcy-Weisbach (k = {c.Rugosidade_mm} mm) + 10 % localizadas. " +
                             $"Pressão de serviço entre {c.PressaoMin_mca:0} e {c.PressaoMax_mca:0} m c.a.; em incêndio ≥ {c.PressaoMinIncendio_mca:0} m c.a.", ax + 6, yT - 7, 2.2, aw - 12);
                }
                Tabela(d, ax + 6, yT - 20, cabT, wT, linhasT.Skip(pg * porColuna).Take(porColuna).ToList(), h);
                Tabela(d, ax + 6 + wT.Sum() + 12, yT - 20, cabN, wN, linhasN.Skip(pg * porColuna).Take(porColuna).ToList(), h);
            }
            try { LayoutManager.Current.CurrentLayout = "Model"; } catch { }
        }

        static void Tabela(Desenho d, double x, double y, string[] cab, double[] w, List<string[]> linhas, double h)
        {
            double xf = x + w.Sum(), yy = y;
            d.Linha(x, yy, xf, yy, Folhas.CorTexto, LineWeight.LineWeight035);
            double xc = x;
            for (int k = 0; k < cab.Length; k++) { d.MTexto(cab[k], xc + 0.8, yy - 0.8, 1.7, w[k] - 1.6); xc += w[k]; }
            yy -= 2 * h;
            d.Linha(x, yy, xf, yy, Folhas.CorTexto, LineWeight.LineWeight035);
            foreach (var l in linhas)
            {
                xc = x;
                for (int k = 0; k < cab.Length && k < l.Length; k++) { d.Texto(l[k], xc + w[k] / 2, yy - h / 2, 1.7, 0, AttachmentPoint.MiddleCenter); xc += w[k]; }
                yy -= h;
                d.Linha(x, yy, xf, yy, Folhas.CorFina, LineWeight.LineWeight013);
            }
            d.Linha(x, yy, xf, yy, Folhas.CorTexto, LineWeight.LineWeight035);
            xc = x;
            for (int k = 0; k <= cab.Length; k++) { d.Linha(xc, y, xc, yy, Folhas.CorTexto, k == 0 || k == cab.Length ? LineWeight.LineWeight035 : LineWeight.LineWeight013); if (k < cab.Length) xc += w[k]; }
        }

        static string F(double v) => double.IsNaN(v) ? "-" : (Math.Abs(v) < 0.005 ? 0 : v).ToString("F2", C);

        static void Relatorio(string pasta, List<NoAgua> nos, List<TrocoAgua> trocos, CriteriosAguas c, Action<string> log,
                              List<Point3d> ramais = null, Func<double, double, double> cota = null)
        {
            log($"Rede de aguas: {trocos.Count} trocos, {trocos.Sum(t => t.L):F1} m; Q ponta na ligacao {trocos.Where(t => t.De.Pai == null).Sum(t => t.Qponta):F2} l/s");
            foreach (var g in trocos.GroupBy(t => t.Tubo.DN).OrderBy(g => g.Key)) log($"  {c.Material} DN{g.Key}: {g.Sum(t => t.L):F1} m");
            var pmin = nos.OrderBy(n => n.PressaoPonta).First();
            log($"  pressao minima em ponta: {pmin.PressaoPonta:F1} m c.a. ({pmin.Nome}); maxima {nos.Max(n => n.PressaoPonta):F1} m c.a.");
            foreach (var m in nos.Where(n => n.Marco)) log($"  marco em {m.Nome}: {m.PressaoIncendio:F1} m c.a. com {c.CaudalMarco_l_s:0} l/s");
            try
            {
                var ci = CultureInfo.GetCultureInfo("pt-PT");
                var sb = new StringBuilder("Troco;De;Para;L (m);DN;Dint (mm);Q ponta (l/s);V (m/s);Vmax (m/s);J (m/km);Perda (m);Observacoes\n");
                foreach (var t in trocos)
                    sb.AppendLine(string.Join(";", t.Nome, t.De.Nome, t.Para.Nome, t.L.ToString("F2", ci), t.Tubo.DN, (t.Tubo.DInt * 1000).ToString("F1", ci), t.Qponta.ToString("F2", ci), t.V.ToString("F2", ci),
                        Abastecimento.VMax(t.Tubo.DInt).ToString("F2", ci), (t.J * 1000).ToString("F2", ci), t.Hf.ToString("F2", ci), string.Join(" | ", t.Avisos)));
                sb.AppendLine().AppendLine("No;Cota (m);Cota piezometrica (m);Pressao ponta (m c.a.);Pressao incendio (m c.a.);Tipo");
                foreach (var n in nos) sb.AppendLine(string.Join(";", n.Nome, n.Terreno.ToString("F2", ci), n.Piezometrica.ToString("F2", ci), n.PressaoPonta.ToString("F2", ci), n.Marco ? n.PressaoIncendio.ToString("F2", ci) : "",
                    n.Pai == null ? "ligacao" : n.Marco ? "marco" : n.Juncao ? "juncao" : n.Extremo ? "extremo" : ""));
                // ramais: pressão à entrada do lote (cota piezométrica interpolada no ponto de inserção na conduta)
                if (ramais != null && ramais.Count > 0)
                {
                    sb.AppendLine().AppendLine("Ramal;Troco;Cota entrada lote (m);Cota piezometrica (m);Pressao ponta (m c.a.)");
                    int k = 0;
                    foreach (var r in ramais)
                    {
                        TrocoAgua melhor = null; double dmin = double.MaxValue, um = 0;
                        foreach (var t in trocos)
                        {
                            double vx = t.Para.X - t.De.X, vy = t.Para.Y - t.De.Y, l2 = vx * vx + vy * vy;
                            double u = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((r.X - t.De.X) * vx + (r.Y - t.De.Y) * vy) / l2));
                            double dd = Math.Sqrt(Math.Pow(t.De.X + vx * u - r.X, 2) + Math.Pow(t.De.Y + vy * u - r.Y, 2));
                            if (dd < dmin) { dmin = dd; melhor = t; um = u; }
                        }
                        if (melhor == null || dmin > 40) continue;
                        double hp = melhor.De.Piezometrica + (melhor.Para.Piezometrica - melhor.De.Piezometrica) * um;
                        double z = cota?.Invoke(r.X, r.Y) ?? double.NaN; if (double.IsNaN(z)) z = r.Z;
                        sb.AppendLine(string.Join(";", $"R{++k}", melhor.Nome, z.ToString("F2", ci), hp.ToString("F2", ci), (hp - z).ToString("F2", ci)));
                    }
                }
                var f = Path.Combine(pasta, "Aguas_calculo.csv");
                File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
                log($"Tabela gravada em: {f}");
            }
            catch (System.Exception ex) { log($"AVISO: CSV nao gravado ({ex.Message})"); }
        }
    }
}
