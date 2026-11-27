using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using static C3DTools.Folhas;

namespace C3DTools
{
    /// <summary>
    /// Perfis longitudinais dos coletores, prontos a imprimir: desenho em model space à escala H 1/200 e V 1/20
    /// (desenho em metros; 1 mm de papel = 0,2 m) e uma folha (layout) por página, com moldura, legenda
    /// e viewport a 1/200. Coletores que não cabem numa folha são divididos em troços pelas caixas.
    /// </summary>
    public static class PerfilEsgotos
    {
        public static string Layer => TipoRede.Atual.LayerPerfil;
        static string PrefixoLayout => TipoRede.Atual.LayoutPerfil;
        // O mesmo desenho é feito duas vezes: em model space (metros, 1/200) e na folha (mm de papel).
        // P = unidades de desenho por mm de papel; H = unidades por metro de distância. A escala vertical (1/V) é de cada troço.
        const double PModel = 0.2;
        static double P = PModel, H = 1.0;
        static void EscalaModel() { P = PModel; H = 1.0; }        // H 1/200 em metros
        static void EscalaPapel() { P = 1.0; H = 5.0; }          // o mesmo, em mm de papel
        static double AltLinha => 5 * P;      // linhas da guitarra com 5 mm
        static double LargCab => 76 * P;      // coluna dos títulos da guitarra
        static double MargemDir => 18 * P;
        static double LargLigacao => 48 * P;  // espaço à direita da caixa final para a nota de ligação
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        const short CorTexto = 7, CorFina = 8, CorTerreno = 33, CorRasante = 7, CorAviso = 1, CorDesenho = 14;
        static short CorColetor => TipoRede.Atual.Cor; static short CorTitulo => TipoRede.Atual.Cor;
        static readonly LineWeight LwFina = LineWeight.LineWeight013, LwMedia = LineWeight.LineWeight025,
                                   LwForte = LineWeight.LineWeight035, LwColetor = LineWeight.LineWeight050;

        static readonly string[] Titulos =
        {
            "Distância à origem (m)", "Cota rasante (m)", "Cota terreno (m)", "Prof. caixa (m)",
            "Profundidade entrada colector (m)", "Profundidade saída colector (m)",
            "Profundidade escavação entrada (m)", "Profundidade escavação saída (m)",
        };

        // ---------------- folhas ----------------


        class Seg
        {
            public Coletor Col; public int I0, I1, Parte, Partes;
            public double ZMin, ZMax, Larg, Alt;     // m de desenho
            public double X, Y;                      // canto inferior esquerdo (model)
            public int Folha, V;                    // escala vertical 1/V
        }

        public static void Desenhar(Database db, Transaction tr, List<Coletor> cols, CriteriosEsgotos c, Point3d origem, ObjectId estiloTexto, Action<string> log)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var layerId = GarantirLayer(db, tr, Layer, 7, true);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Entity)))) continue;
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead);
                if (e.LayerId == layerId) { e.UpgradeOpen(); e.Erase(); }
            }
            GarantirLayer(db, tr, LayerFolha, 7, true);
            GarantirLayer(db, tr, LayerViewport, 8, false);
            db.LineWeightDisplay = true;

            EscalaModel();
            var (pw, ph, media) = Papel(c.Formato);
            var (ax, ay, aw, ah) = AreaUtil(c.Formato);
            double areaW = aw * P, areaH = ah * P;   // área útil da folha em m de desenho
            double folga = 8 * P;

            // 1. troços que cabem na folha
            var segs = new List<Seg>();
            foreach (var col in cols.Where(k => k.Trocos.Count > 0).OrderBy(k => k.Num))
            {
                // escala vertical: a mais detalhada em que a altura não obriga a partir o coletor mais do que a largura
                List<Seg> Dividir(int v, bool comAltura)
                {
                    var lista = new List<Seg>();
                    int i0 = 0, n = col.Nos.Count;
                    while (i0 < n - 1)
                    {
                        int i1 = i0 + 1;
                        while (i1 < n - 1 && Cabe(Medir(col, i0, i1 + 1, c, v), areaW - 2 * folga, comAltura ? areaH - 2 * folga : double.MaxValue)) i1++;
                        lista.Add(Medir(col, i0, i1, c, v));
                        i0 = i1;
                    }
                    return lista;
                }
                List<Seg> doCol = null;
                foreach (int v in new[] { 20, 50, 100, 200 })
                {
                    doCol = Dividir(v, true);
                    if (doCol.All(sg => Cabe(sg, areaW - 2 * folga, areaH - 2 * folga)) && doCol.Count <= Dividir(v, false).Count) break;
                }
                if (doCol[0].V != 20) log($"Coletor {col.Num}: escala vertical 1/{doCol[0].V} (a 1/20 nao cabe na folha {c.Formato})");
                for (int k = 0; k < doCol.Count; k++) { doCol[k].Parte = k + 1; doCol[k].Partes = doCol.Count; }
                segs.AddRange(doCol);
            }

            // 2. arrumação por folhas em filas; a leitura faz-se de cima para baixo e da esquerda para a direita
            int folha = 0, fila = 0; double cx = folga, cy = folga, altFila = 0;
            var filas = new Dictionary<(int folha, int fila), (double y, double h)>();
            var filaDe = new Dictionary<Seg, int>();
            foreach (var s in segs)
            {
                if (cx + s.Larg > areaW - folga && cx > folga) { cx = folga; cy += altFila + 12 * P; altFila = 0; fila++; }
                if (cy + s.Alt > areaH - folga && cy > folga) { folha++; fila = 0; cx = folga; cy = folga; altFila = 0; }
                s.Folha = folha; s.X = cx; s.Y = cy; filaDe[s] = fila;
                cx += s.Larg + 15 * P; altFila = Math.Max(altFila, s.Alt);
                filas[(folha, fila)] = (cy, altFila);
            }
            int nFolhas = folha + 1;
            foreach (var s in segs)
            {
                var (y, h) = filas[(s.Folha, filaDe[s])];
                s.Y = areaH - y - h;          // primeira fila em cima
            }

            // 3. desenho em model space: cada folha numa região própria
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estiloTexto, Tracejado = Tracejado(db, tr), Layer = Layer, LtEscala = EscalaTracejado(tr, Tracejado(db, tr), P) };
            double Rx(int f) => origem.X + f * (areaW + 40);
            foreach (var s in segs) UmTroco(d, s, c, Rx(s.Folha) + s.X, origem.Y + s.Y);

            // 4. layouts (uma folha por página), com o perfil desenhado diretamente em mm de papel
            ApagarLayouts(tr, db, PrefixoLayout);
            var folhas = new List<BlockTableRecord>();
            for (int f = 0; f < nFolhas; f++)
                folhas.Add(CriarFolha(db, tr, PrefixoLayout, c.Formato, c.Legenda, NotasEsgotos(c),
                    "esc.: v " + string.Join(" e ", segs.Where(sg => sg.Folha == f).Select(sg => sg.V).Distinct().OrderBy(v => v).Select(v => $"1/{v}")) + " | h 1/200",
                    estiloTexto, f + 1, nFolhas, log));
            try
            {
                EscalaPapel();
                foreach (var s in segs)
                {
                    var dp = new Desenho { Tr = tr, Bloco = folhas[s.Folha], Db = db, Estilo = estiloTexto, Tracejado = d.Tracejado, Layer = Layer, LtEscala = EscalaTracejado(tr, Tracejado(db, tr), P) };
                    UmTroco(dp, s, c, ax + s.X / PModel, ay + s.Y / PModel);
                }
            }
            finally { EscalaModel(); }
            try { LayoutManager.Current.CurrentLayout = "Model"; } catch { }
            log($"{segs.Count} perfil(is) em {nFolhas} folha(s) {c.Formato} - layouts '{PrefixoLayout}_01'...");
        }

        static bool Cabe(Seg s, double w, double h) => s.Larg <= w && s.Alt <= h;

        /// Distância à origem de cada caixa = soma dos comprimentos reais dos troços (coerente com as distâncias parciais).
        static double[] Estacoes(Coletor col)
        {
            var r = new double[col.Nos.Count];
            for (int i = 1; i < r.Length; i++) r[i] = r[i - 1] + col.Trocos[i - 1].L;
            return r;
        }

        /// Perfil do terreno passado das estações do Alignment para as distâncias acumuladas dos troços.
        static List<(double s, double terreno, double rasante)> PerfilNasDistancias(Coletor col)
        {
            var sc = Estacoes(col);
            var sa = col.Nos.Select(n => col.S(n.Km)).ToArray();
            var lista = new List<(double, double, double)>();
            foreach (var p in col.Perfil)
            {
                int i = 0;
                while (i < sa.Length - 2 && p.s > sa[i + 1]) i++;
                double f = sa[i + 1] - sa[i] > 1e-9 ? (p.s - sa[i]) / (sa[i + 1] - sa[i]) : 0;
                lista.Add((sc[i] + f * (sc[i + 1] - sc[i]), p.terreno, p.rasante));
            }
            return lista;
        }

        static Seg Medir(Coletor col, int i0, int i1, CriteriosEsgotos c, int v)
        {
            var s = Estacoes(col);
            double zInf = Enumerable.Range(i0, i1 - i0 + 1).Min(i => SoleiraMaisBaixa(col, i));
            double zSup = Enumerable.Range(i0, i1 - i0 + 1).Max(i => Math.Max(col.Nos[i].Rasante, col.Nos[i].Terreno));
            foreach (var p in PerfilNasDistancias(col).Where(p => p.s >= s[i0] - 1e-6 && p.s <= s[i1] + 1e-6))
                zSup = Math.Max(zSup, Math.Max(p.terreno, p.rasante));
            double zMin = Math.Floor(zInf - 0.5), zMax = Math.Ceiling(zSup + 0.5);
            bool ligacao = col.Recetor == null && i1 == col.Nos.Count - 1;
            return new Seg
            {
                Col = col, I0 = i0, I1 = i1, ZMin = zMin, ZMax = zMax,
                Larg = LargCab + (s[i1] - s[i0]) * H + MargemDir + (ligacao ? LargLigacao : 0),
                Alt = Titulos.Length * AltLinha + 6 * P + (zMax - zMin) * P * 1000.0 / v + 12 * P, V = v,
            };
        }

        // ---------------- perfil de um troço ----------------

        static void UmTroco(Desenho d, Seg sg, CriteriosEsgotos c, double xL, double yB)
        {
            var col = sg.Col; var nos = col.Nos;
            double[] s = Estacoes(col);
            double s0 = s[sg.I0];
            double zMin = sg.ZMin, zMax = sg.ZMax;

            double x0 = xL + LargCab;
            double yTopoGuitarra = yB + Titulos.Length * AltLinha;
            double yD = yTopoGuitarra + 6 * P;
            double X(double si) => x0 + (si - s0) * H;
            double ex = P * 1000.0 / sg.V;                      // unidades por metro de cota
            double Y(double z) => yD + (z - zMin) * ex;
            double yCabecas = Y(zMax) + 7 * P;
            double xFimPerfil = X(s[sg.I1]);
            var idx = Enumerable.Range(sg.I0, sg.I1 - sg.I0 + 1).ToList();

            // ---- eixo de cotas
            double xa = x0 - 6 * P;
            d.Linha(xa, Y(zMin), xa, Y(zMax), CorTexto, LwMedia);
            for (double z = zMin; z <= zMax + 1e-6; z += 1)
            {
                d.Linha(xa - 1.5 * P, Y(z), xa, Y(z), CorTexto, LwMedia);
                d.Texto($"{z.ToString("F0", C)} m", xa - 2.5 * P, Y(z), 1.8 * P, 0, AttachmentPoint.MiddleRight);
            }
            d.Linha(xa, yD, xFimPerfil + MargemDir * 0.8, yD, CorTexto, LwMedia);

            // ---- terreno e rasante
            var perfil = PerfilNasDistancias(col).Where(p => p.s >= s0 - 1e-6 && p.s <= s[sg.I1] + 1e-6).ToList();
            if (perfil.Count > 1)
            {
                d.Polilinha(perfil.Select(p => (X(p.s), Y(p.terreno))), CorTerreno, LwMedia);
                if (perfil.Any(p => Math.Abs(p.rasante - p.terreno) > 0.005))
                    d.Polilinha(perfil.Select(p => (X(p.s), Y(p.rasante))), CorRasante, LwForte);
            }

            // ---- caixas
            double r = c.DiametroCaixa / 2;
            foreach (int i in idx)
            {
                var n = nos[i];
                double xi = X(s[i]);
                double fundo = SoleiraMaisBaixa(col, i);
                d.Linha(xi, yD, xi, yCabecas - 2.4 * P, CorFina, LwFina, tracejado: true);
                d.Cabeca(n.Nome, xi, yCabecas, 2.0 * P);
                d.Retangulo(xi - r * H, Y(fundo), xi + r * H, Y(n.Rasante), CorTexto, LwForte);
                if (n.Queda > 0.005)
                    d.Texto($"queda {n.Queda.ToString("F2", C)} m", xi + r * H + 1 * P, Y(n.SoleiraSaida + n.Queda) + 1 * P, 1.6 * P, 0, AttachmentPoint.BottomLeft, CorAviso);
                if (i == nos.Count - 1 && col.QuedaChegada > 0.005)
                    d.Texto($"queda {col.QuedaChegada.ToString("F2", C)} m", xi + r * H + 1 * P, Y(fundo + col.QuedaChegada), 1.6 * P, 0, AttachmentPoint.MiddleLeft, CorAviso);
            }

            // ---- coletores (soleira e geratriz superior) com etiqueta
            for (int i = sg.I0; i < sg.I1; i++)
            {
                var t = col.Trocos[i];
                double sa = s[i] + r, sb = s[i + 1] - r;
                if (sb <= sa) { sa = s[i]; sb = s[i + 1]; }
                double Z(double si, double z0, double z1) => z0 + (z1 - z0) * (si - s[i]) / (s[i + 1] - s[i]);
                double za = Z(sa, t.SolIni, t.SolFim), zb = Z(sb, t.SolIni, t.SolFim);
                d.Linha(X(sa), Y(za), X(sb), Y(zb), CorColetor, LwColetor);
                d.Linha(X(sa), Y(za + t.Diam.DInt), X(sb), Y(zb + t.Diam.DInt), CorColetor, LwColetor);

                double ang = Math.Atan2(Y(zb) - Y(za), X(sb) - X(sa));
                double xm = (X(sa) + X(sb)) / 2, ym = (Y(za + t.Diam.DInt) + Y(zb + t.Diam.DInt)) / 2;
                double off = 1.5 * P;
                var txt = $"{t.L.ToString("F2", C)} m - {(TipoRede.Atual.EPluvial ? "PP" : "PVC")} DN{t.Diam.DN} ({(t.Inc * 100).ToString("F2", C)}%)";
                d.Texto(txt, xm - Math.Sin(ang) * off, ym + Math.Cos(ang) * off, 1.8 * P, ang, AttachmentPoint.BottomCenter);

                d.Texto($"{(s[i + 1] - s[i]).ToString("F2", C)} m", (X(s[i]) + X(s[i + 1])) / 2, yD - 3 * P, 1.8 * P, 0, AttachmentPoint.MiddleCenter);
            }

            // ---- ligação à rede pública (caixa final do coletor principal)
            if (col.Recetor == null && sg.I1 == nos.Count - 1 && col.CotaLigacao is double cl)
            {
                double xi = X(s[sg.I1]) + r * H + 3 * P;
                double yl = Y(nos[sg.I1].Rasante) + 2 * P;
                d.Linha(X(s[sg.I1]) + r * H, Y(cl), xi + 40 * P, Y(cl), CorAviso, LwMedia);
                d.Texto(TipoRede.Atual.TextoLigacao, xi, yl + 9 * P, 2.2 * P, 0, AttachmentPoint.BottomLeft, CorAviso);
                d.Texto(col.LigacaoImposta
                        ? $"Cota de soleira imposta ({c.EntidadeLigacao}): {cl.ToString("F2", C)}"
                        : $"Cota de soleira proposta: {cl.ToString("F2", C)}",
                    xi, yl + 5 * P, 1.8 * P, 0, AttachmentPoint.BottomLeft);
                d.Texto(col.LigacaoImposta ? "(a confirmar em obra)" : $"(a confirmar com a entidade gestora - {c.EntidadeLigacao})",
                    xi, yl + 1.5 * P, 1.6 * P, 0, AttachmentPoint.BottomLeft, obliquo: true);
                if (col.QuedaLigacao > 0.005)
                    d.Texto($"queda na ligação {col.QuedaLigacao.ToString("F2", C)} m", xi, Y(cl) + 1 * P, 1.6 * P, 0, AttachmentPoint.BottomLeft, CorAviso);
                else if (col.QuedaLigacao < -0.005)
                    d.Texto($"ESTAÇÃO ELEVATÓRIA: rede {(-col.QuedaLigacao).ToString("F2", C)} m abaixo da ligação", xi, Y(cl) + 1 * P, 1.6 * P, 0, AttachmentPoint.BottomLeft, CorAviso);
            }

            // ---- guitarra
            double xCab = x0 - LargCab, xFim = xFimPerfil + MargemDir * 0.8;
            for (int k = 0; k <= Titulos.Length; k++)
            {
                double y = yTopoGuitarra - k * AltLinha;
                bool borda = k == 0 || k == Titulos.Length;
                d.Linha(xCab, y, xFim, y, borda ? CorTexto : CorFina, borda ? LwForte : LwFina);
            }
            d.Linha(xCab, yTopoGuitarra, xCab, yB, CorTexto, LwForte);
            d.Linha(xFim, yTopoGuitarra, xFim, yB, CorTexto, LwForte);
            d.Linha(xa, yTopoGuitarra, xa, yB, CorTexto, LwMedia);
            double LinhaY(int k) => yTopoGuitarra - (k + 0.5) * AltLinha;
            for (int k = 0; k < Titulos.Length; k++)
                d.Texto(Titulos[k], xCab + 1.2 * P, LinhaY(k), 2.0 * P, 0, AttachmentPoint.MiddleLeft);

            double dx = 0.8 * P;
            foreach (int i in idx)
            {
                var n = nos[i];
                double xi = X(s[i]);
                d.Linha(xi, yD, xi, yB, CorFina, LwFina);
                // valores únicos à direita do eixo da caixa; entrada à esquerda, saída à direita
                d.Texto(F(s[i]), xi + dx, LinhaY(0), 2.0 * P, 0, AttachmentPoint.MiddleLeft);
                d.Texto(F(n.Rasante), xi + dx, LinhaY(1), 2.0 * P, 0, AttachmentPoint.MiddleLeft);
                d.Texto(F(n.Terreno), xi + dx, LinhaY(2), 2.0 * P, 0, AttachmentPoint.MiddleLeft);
                d.Texto(F(n.Rasante - SoleiraMaisBaixa(col, i)), xi + dx, LinhaY(3), 2.0 * P, 0, AttachmentPoint.MiddleLeft);
                // entrada/saída de uma caixa partilhada por dois troços de folha aparecem só uma vez
                if (i > 0 && i > sg.I0)
                {
                    var t = col.Trocos[i - 1];
                    double prof = n.Rasante - t.SolFim;
                    d.Texto(F(prof), xi - dx, LinhaY(4), 2.0 * P, 0, AttachmentPoint.MiddleRight);
                    d.Texto(F(prof + Escavacao(t, c)), xi - dx, LinhaY(6), 2.0 * P, 0, AttachmentPoint.MiddleRight);
                }
                if (i < col.Trocos.Count && i < sg.I1)
                {
                    var t = col.Trocos[i];
                    double prof = n.Rasante - t.SolIni;
                    d.Texto(F(prof), xi + dx, LinhaY(5), 2.0 * P, 0, AttachmentPoint.MiddleLeft);
                    d.Texto(F(prof + Escavacao(t, c)), xi + dx, LinhaY(7), 2.0 * P, 0, AttachmentPoint.MiddleLeft);
                }
            }

            // ---- título e escalas
            double yTit = yD + 15 * P;
            var tt = d.Texto(c.TituloColetor, xCab, yTit, 4.0 * P, 0, AttachmentPoint.BottomLeft, CorTitulo);
            double xNum = xCab + c.TituloColetor.Length * 4.0 * P * 0.6;
            try { xNum = tt.GeometricExtents.MaxPoint.X; } catch { }
            var tn = d.Texto(col.Num.ToString(C), xNum + 1.5 * P, yTit, 6.0 * P, 0, AttachmentPoint.BottomLeft, CorTitulo);
            if (sg.Partes > 1)
            {
                double xp = xNum + 6 * P;
                try { xp = tn.GeometricExtents.MaxPoint.X + 1.5 * P; } catch { }
                d.Texto($"({sg.Parte}/{sg.Partes})", xp, yTit, 2.5 * P, 0, AttachmentPoint.BottomLeft, CorTitulo);
            }
            d.Texto($"Escala Vertical:      1/{sg.V}", xCab, yTit - 5 * P, 2.2 * P, 0, AttachmentPoint.BottomLeft, obliquo: true);
            d.Texto("Escala Horizontal:  1/200", xCab, yTit - 9 * P, 2.2 * P, 0, AttachmentPoint.BottomLeft, obliquo: true);
        }

        /// Soleira mais baixa na caixa i (chegada ou saída).
        static double SoleiraMaisBaixa(Coletor col, int i)
        {
            double v = double.PositiveInfinity;
            if (i > 0) v = Math.Min(v, col.Trocos[i - 1].SolFim);
            if (i < col.Trocos.Count) v = Math.Min(v, col.Trocos[i].SolIni);
            // caixa de ligação de um afluente: o fundo é o da saída do coletor recetor
            if (i == col.Nos.Count - 1 && col.Recetor != null) v = Math.Min(v, col.NoRecetor.SoleiraSaida);
            return v;
        }

        /// Da soleira ao fundo da vala: espessura da parede do tubo + leito de assentamento.
        static double Escavacao(Troco t, CriteriosEsgotos c) => (t.Diam.DN / 1000.0 - t.Diam.DInt) / 2 + c.EspessuraLeito;

        static string F(double v) => (Math.Abs(v) < 0.005 ? 0 : v).ToString("F2", C);


        // ---------------- layouts ----------------

        static List<string> NotasEsgotos(CriteriosEsgotos c)
        {
            string Num(double v, string f = "F2") => v.ToString(f, C);
            return new List<string>
            {
                "Cotas e distâncias em metros.",
                $"Coletores em {(TipoRede.Atual.EPluvial ? "PP corrugado SN8" : "PVC")}; diâmetros nominais (DN) indicados em cada troço. Rugosidade Ks = {Num(c.Ks, "F0")} m^1/3/s.",
                $"Caixas de visita Ø{Num(c.DiametroCaixa * 1000, "F0")} mm; profundidade mínima {Num(c.ProfundidadeMin)} m (da rasante à soleira).",
                $"Recobrimento mínimo do coletor {Num(c.RecobrimentoMin)} m; inclinação entre {Num(c.InclinacaoMin * 100, "F1")} % e {Num(c.InclinacaoMax * 100, "F0")} %.",
                $"Profundidade de escavação = profundidade da soleira + parede do tubo + leito de {Num(c.EspessuraLeito)} m.",
                "Quedas superiores a " + Num(c.QuedaGuiadaAcimaDe) + " m executadas com queda guiada.",
                c.CotaLigacao is double cl
                    ? $"Ligação à rede pública à cota de soleira {Num(cl)}, imposta pela entidade gestora ({c.EntidadeLigacao})."
                    : $"Cota de ligação à rede pública proposta, a confirmar com a entidade gestora ({c.EntidadeLigacao}).",
            };
        }
    }
}
