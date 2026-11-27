using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using static C3DTools.Folhas;

namespace C3DTools
{
    /// <summary>
    /// Perfis transversais à escala 1/200 (sem exagero) e quadro de movimento de terras, em model space
    /// (layer C-PT-VIARIA) e em folhas (layouts PT_Viaria_NN).
    /// </summary>
    public class DesenhoTransversais
    {
        public const string Layer = "C-PT-VIARIA";
        public string Prefixo { get; set; } = "PT_Viaria";
        public bool Limpar { get; set; } = true;
        const double PModel = 0.2;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        const short CorTerreno = 33, CorCP = 1, CorTitulo = 30, CorGrelha = 9, CorEsc = 41, CorAt = 11, CorCamadas = 8;

        double P = PModel, H = 1;      // unidades por mm de papel / por metro (1/200: 5 mm por metro)
        double LargCotas => 13 * P;    // coluna das cotas de cada lado
        double AltTopo => 12 * P;
        double AltBase => 26 * P;

        readonly CriteriosViaria c; readonly List<Seccao> secs; readonly List<(double dist, double ve, double va)> vols;

        class Item { public Seccao Sec; public bool Quadro; public double Meia, ZMin, ZMax, Larg, Alt, X, Y; public int Folha; }

        public DesenhoTransversais(CriteriosViaria c, List<Seccao> secs)
        { this.c = c; this.secs = secs; vols = Transversais.Volumes(secs); }

        public void Desenhar(Database db, Transaction tr, Point3d origem, ObjectId estilo, Action<string> log)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            if (Limpar) LimparLayer(db, tr, Layer, 1);
            P = PModel; H = 1;
            var (ax, ay, aw, ah) = AreaUtil(c.Formato);
            double areaW = aw * P, areaH = ah * P, folga = 8 * P;

            // itens: uma secção por perfil (largura comum, para colunas alinhadas) e o quadro de terras
            double meia = secs.Max(s => Math.Max(-s.XEsq, s.XDir)) + 3;
            var itens = new List<Item>();
            foreach (var s in secs)
            {
                var zs = s.Terreno.Select(p => p.z).Concat(s.Superficie.Select(p => p.z)).Concat(s.Terraplenagem.Select(p => p.z)).ToList();
                var it = new Item { Sec = s, Meia = meia, ZMin = Math.Floor(zs.Min() - 0.3), ZMax = Math.Ceiling(zs.Max() + 0.3) };
                it.Larg = 2 * LargCotas + 2 * meia * H; it.Alt = AltTopo + (it.ZMax - it.ZMin) * H + AltBase;
                itens.Add(it);
            }
            var quadro = new Item { Quadro = true, Larg = 130 * P, Alt = (secs.Count + 4) * 4.5 * P + 10 * P };
            itens.Add(quadro);

            // arrumação em colunas, de cima para baixo e da esquerda para a direita
            int folha = 0; double cx = folga, cy = areaH - folga, largCol = 0;
            foreach (var it in itens)
            {
                if (cy - it.Alt < folga && cy < areaH - folga) { cx += largCol + 10 * P; cy = areaH - folga; largCol = 0; }
                if (cx + it.Larg > areaW - folga && cx > folga) { folha++; cx = folga; cy = areaH - folga; largCol = 0; }
                it.Folha = folha; it.X = cx; it.Y = cy - it.Alt;
                cy -= it.Alt + 6 * P; largCol = Math.Max(largCol, it.Larg);
            }
            int nFolhas = folha + 1;

            var tracejado = Tracejado(db, tr);
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Tracejado = tracejado, Layer = Layer, LtEscala = EscalaTracejado(tr, tracejado, P) };
            double Rx(int f) => origem.X + f * (areaW + 40);
            foreach (var it in itens) Um(d, it, Rx(it.Folha) + it.X, origem.Y + it.Y);

            ApagarLayouts(tr, db, Prefixo);
            var L = c.Legenda ?? new Legenda();
            var leg = new Legenda { Requerente = L.Requerente, Local = L.Local, Concelho = L.Concelho, Projeto = L.Projeto, Tecnico = L.Tecnico,
                                    Data = L.Data, Numero = L.Numero, Versao = L.Versao, Desenho = $"Perfis transversais - {c.NomeVia}" };
            var folhas = new List<BlockTableRecord>();
            for (int f = 0; f < nFolhas; f++)
                folhas.Add(CriarFolha(db, tr, Prefixo, c.Formato, leg, Notas(), "esc.: 1/200", estilo, f + 1, nFolhas, log));
            P = 1; H = 5;
            try
            {
                foreach (var it in itens)
                {
                    var dp = new Desenho { Tr = tr, Bloco = folhas[it.Folha], Db = db, Estilo = estilo, Tracejado = tracejado, Layer = Layer, LtEscala = EscalaTracejado(tr, tracejado, P) };
                    Um(dp, it, ax + it.X / PModel, ay + it.Y / PModel);
                }
            }
            finally { P = PModel; H = 1; }
            try { LayoutManager.Current.CurrentLayout = "Model"; } catch { }
            log($"Perfis transversais: {secs.Count} perfis em {nFolhas} folha(s) {c.Formato} - layouts '{Prefixo}_01'...");
        }

        List<string> Notas()
        {
            var t = c.PerfilTipo;
            string F2(double v) => v.ToString("F2", C);
            var n = new List<string>
            {
                "Cotas e distâncias em metros; áreas em m2 e volumes em m3.",
                "CP = cota de projeto no eixo; CT = cota do terreno no eixo; AE = área de escavação; AA = área de aterro.",
                $"Faixa de rodagem com {F2(t.LarguraFaixa)} m e inclinação transversal de {(t.InclinacaoTransversal * 100).ToString("F1", C)} %" + (t.DuasAguas ? " (duas águas)." : "."),
                $"Passeios com {F2(t.PasseioEsquerdo)} m (esq.) e {F2(t.PasseioDireito)} m (dir.); lancil com {F2(t.LancilAltura)} m de espelho.",
                $"Taludes: escavação {F2(t.TaludeEscavacao)}/1 e aterro {F2(t.TaludeAterro)}/1 (H/V).",
                "Pavimento da faixa: " + string.Join("; ", t.CamadasFaixa.Select(k => $"{k.Nome} ({(k.Espessura * 100).ToString("F0", C)} cm)")) + ".",
                "Pavimento dos passeios: " + string.Join("; ", t.CamadasPasseio.Select(k => $"{k.Nome} ({(k.Espessura * 100).ToString("F0", C)} cm)")) + ".",
                "Volumes calculados pelo método das áreas médias entre perfis consecutivos.",
            };
            return n;
        }

        static string F(double v) => (Math.Abs(v) < 0.005 ? 0 : v).ToString("F2", C);
        static string Pk(double s) { s = Math.Max(0, Math.Round(s, 2)); int km = (int)Math.Floor(s / 1000 + 1e-9); return $"{km}+{(s - km * 1000).ToString("000.##", C)}"; }

        void Um(Desenho d, Item it, double xL, double yB)
        {
            if (it.Quadro) { Quadro(d, xL, yB, it); return; }
            var s = it.Sec; var t = c.PerfilTipo;
            var lwF = LineWeight.LineWeight013; var lwM = LineWeight.LineWeight025; var lwG = LineWeight.LineWeight035; var lwP = LineWeight.LineWeight050;
            double xEixo = xL + LargCotas + it.Meia * H;
            double yZ0 = yB + AltBase;
            double X(double x) => xEixo + x * H;
            double Y(double z) => yZ0 + (z - it.ZMin) * H;
            double xa = X(-it.Meia), xb = X(it.Meia);

            // grelha de cotas
            for (double z = it.ZMin; z <= it.ZMax + 1e-6; z += 1)
            {
                d.Linha(xa, Y(z), xb, Y(z), CorGrelha, lwF);
                d.Texto(z.ToString("F2", C), xa - 1 * P, Y(z), 1.8 * P, 0, AttachmentPoint.MiddleRight);
                d.Texto(z.ToString("F2", C), xb + 1 * P, Y(z), 1.8 * P, 0, AttachmentPoint.MiddleLeft);
            }
            // eixo
            double yTop = Y(it.ZMax) + 3 * P;
            d.Linha(X(0), Y(it.ZMin), X(0), yTop, CorFina, lwF, tracejado: true);
            d.Linha(X(0) - 2 * P, yTop + 1.5 * P, X(0) + 2 * P, yTop - 1.5 * P, CorFina, lwF);
            d.Linha(X(0) - 2 * P, yTop - 1.5 * P, X(0) + 2 * P, yTop + 1.5 * P, CorFina, lwF);
            d.Texto(s.Nome, X(0), yTop + 2.5 * P, 2.5 * P, 0, AttachmentPoint.BottomCenter, CorTitulo);

            // escavação e aterro (hachuras entre o terreno e a terraplenagem)
            if (s.Terreno.Count > 1)
            {
                double Tz(double x) => Transversais.Interp(s.Terreno, x);
                double Fz(double x) => Transversais.Interp(s.Terraplenagem, x);
                var xs = new List<double>();
                for (double x = s.XEsq; x < s.XDir; x += 0.05) xs.Add(x);
                xs.Add(s.XDir);
                int k = 0;
                while (k < xs.Count - 1)
                {
                    int sg = Math.Sign(Tz((xs[k] + xs[k + 1]) / 2) - Fz((xs[k] + xs[k + 1]) / 2));
                    int j = k;
                    while (j < xs.Count - 1 && Math.Sign(Tz((xs[j] + xs[j + 1]) / 2) - Fz((xs[j] + xs[j + 1]) / 2)) == sg) j++;
                    if (sg != 0 && j - k >= 1)
                    {
                        var pol = new List<(double, double)>();
                        for (int q = k; q <= j; q++) pol.Add((X(xs[q]), Y(Tz(xs[q]))));
                        for (int q = j; q >= k; q--) pol.Add((X(xs[q]), Y(Fz(xs[q]))));
                        d.Hachura(pol, sg > 0 ? CorEsc : CorAt, 1.2 * P);
                    }
                    k = j;
                }
                d.Polilinha(s.Terreno.Where(p => p.x >= -it.Meia && p.x <= it.Meia).Select(p => (X(p.x), Y(p.z))), CorTerreno, lwM);
            }

            // terraplenagem (fundo do pavimento e taludes) e camadas
            d.Polilinha(s.Terraplenagem.Select(p => (X(p.x), Y(p.z))), CorTexto, lwG);
            void Camadas(List<Camada> cs, double x0, double x1, Func<double, double> zs)
            {
                double acum = 0;
                foreach (var cam in cs.Take(cs.Count - 1))
                {
                    acum += cam.Espessura;
                    d.Linha(X(x0), Y(zs(x0) - acum), X(x1), Y(zs(x1) - acum), CorCamadas, lwF);
                }
            }
            double w = t.LarguraFaixa / 2;
            double Zs(double x) => Transversais.Interp(s.Superficie, x);
            Camadas(t.CamadasFaixa, -w, 0, Zs); Camadas(t.CamadasFaixa, 0, w, Zs);
            if (t.PasseioDireito > 0) Camadas(t.CamadasPasseio, w + 0.002, w + t.LancilLargura + t.PasseioDireito, Zs);
            if (t.PasseioEsquerdo > 0) Camadas(t.CamadasPasseio, -w - t.LancilLargura - t.PasseioEsquerdo, -w - 0.002, Zs);
            // pavimento acabado
            d.Polilinha(s.Superficie.Select(p => (X(p.x), Y(p.z))), CorTexto, lwP);
            // lancis (bloco de 0,15 x 0,30 aprox.)
            foreach (int sg in new[] { -1, 1 })
            {
                if ((sg < 0 ? t.PasseioEsquerdo : t.PasseioDireito) <= 0) continue;
                double xr = sg * w, zr = Zs(xr - sg * 0.01), zt = zr + t.LancilAltura;
                double xo = xr + sg * t.LancilLargura, zb = zr - 0.15;
                d.Polilinha(new[] { (X(xr), Y(zt)), (X(xo), Y(zt)), (X(xo), Y(zb)), (X(xr), Y(zb)), (X(xr), Y(zt)) }, CorTexto, lwM);
            }

            // identificação e áreas
            double ym = yB + AltBase - 4 * P;
            d.Texto($"PK {Pk(s.S)}", X(0), ym, 2.5 * P, 0, AttachmentPoint.TopCenter);
            d.Texto($"CP={F(s.CP)}", X(0), ym - 4.5 * P, 1.8 * P, 0, AttachmentPoint.TopCenter, CorCP);
            d.Texto($"CT={(double.IsNaN(s.CT) ? "-" : F(s.CT))}", X(0), ym - 8 * P, 1.8 * P, 0, AttachmentPoint.TopCenter, CorTerreno);
            double bx = X(0) - 9 * P, by = ym - 12 * P;
            d.Retangulo(bx, by - 3.6 * P, bx + 18 * P, by, CorEsc, lwF);
            d.Retangulo(bx, by - 7.2 * P, bx + 18 * P, by - 3.6 * P, CorAt, lwF);
            d.Texto($"AE={F(s.AE)}", X(0), by - 1.8 * P, 1.8 * P, 0, AttachmentPoint.MiddleCenter);
            d.Texto($"AA={F(s.AA)}", X(0), by - 5.4 * P, 1.8 * P, 0, AttachmentPoint.MiddleCenter);
        }

        void Quadro(Desenho d, double xL, double yB, Item it)
        {
            var lwF = LineWeight.LineWeight013; var lwM = LineWeight.LineWeight025;
            double h = 4.5 * P, yT = yB + it.Alt;
            double[] cx = { 0, 16, 36, 52, 70, 88, 108, 130 };
            double X(int k) => xL + cx[k] * P;
            d.Texto($"Movimento de terras - {c.NomeVia}", xL, yT, 2.5 * P, 0, AttachmentPoint.TopLeft);
            double y = yT - 6 * P;
            // cabeçalho em duas linhas
            d.Linha(X(0), y, X(7), y, CorTexto, lwM);
            d.Texto("Escavação", (X(3) + X(5)) / 2, y - h / 2, 1.8 * P, 0, AttachmentPoint.MiddleCenter);
            d.Texto("Aterro", (X(5) + X(7)) / 2, y - h / 2, 1.8 * P, 0, AttachmentPoint.MiddleCenter);
            d.Linha(X(3), y - h, X(7), y - h, CorTexto, lwF);
            string[] cab = { "Perfil", "PK", "Dist. (m)", "Área (m2)", "Volume (m3)", "Área (m2)", "Volume (m3)" };
            for (int k = 0; k < cab.Length; k++) d.Texto(cab[k], (X(k) + X(k + 1)) / 2, y - 1.5 * h, 1.6 * P, 0, AttachmentPoint.MiddleCenter);
            y -= 2 * h;
            d.Linha(X(0), y, X(7), y, CorTexto, lwM);
            for (int i = 0; i < secs.Count; i++)
            {
                var s = secs[i];
                string[] v =
                {
                    s.Nome, Pk(s.S), i > 0 ? F(vols[i - 1].dist) : "", F(s.AE), i > 0 ? F(vols[i - 1].ve) : "", F(s.AA), i > 0 ? F(vols[i - 1].va) : "",
                };
                for (int k = 0; k < v.Length; k++) d.Texto(v[k], (X(k) + X(k + 1)) / 2, y - h / 2, 1.6 * P, 0, AttachmentPoint.MiddleCenter);
                y -= h;
                d.Linha(X(0), y, X(7), y, CorFina, lwF);
            }
            d.Linha(X(0), y, X(7), y, CorTexto, lwM);
            d.Texto("Total", (X(0) + X(3)) / 2, y - h / 2, 1.8 * P, 0, AttachmentPoint.MiddleCenter);
            d.Texto(F(vols.Sum(v => v.ve)), (X(4) + X(5)) / 2, y - h / 2, 1.8 * P, 0, AttachmentPoint.MiddleCenter);
            d.Texto(F(vols.Sum(v => v.va)), (X(6) + X(7)) / 2, y - h / 2, 1.8 * P, 0, AttachmentPoint.MiddleCenter);
            y -= h;
            d.Linha(X(0), y, X(7), y, CorTexto, lwM);
            double yTab = yT - 6 * P;
            for (int k = 0; k <= 7; k++)
                d.Linha(X(k), (k == 4 || k == 6) ? yTab - h : yTab, X(k), y, CorTexto, k == 0 || k == 7 || k == 3 || k == 5 ? lwM : lwF);
        }
    }
}
