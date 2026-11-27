using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using static C3DTools.Folhas;

namespace C3DTools
{
    /// <summary>Entrada do quadro LEGENDA das plantas: amostra desenhada por uma função e texto.</summary>
    public class EntradaLegenda
    {
        public string Texto; public Action<Desenho, double, double, double> Amostra;   // (d, x, y, largura) em mm
    }

    /// <summary>
    /// Plantas em faixas ao longo dos eixos (como as plantas de traçado da VIA): viewports rodados ao longo do
    /// arruamento à escala da planta, duas faixas por folha, grelha de coordenadas nas margens, seta do norte,
    /// nota do levantamento e quadro LEGENDA ao lado da legenda da folha.
    /// </summary>
    public static class PlantaFaixas
    {
        static readonly CultureInfo PT = CultureInfo.GetCultureInfo("pt-PT");
        const double GrelhaM = 20;              // m entre linhas da grelha
        public static string NotaLevantamento = "Levantamento topográfico ligado por GNSS ao Sistema PT-TM06 / ETRS89, Projecção Gauss-Krüger - Elipsóide GRS80 da estação permanente RENEP";

        class Faixa { public Point3d Centro; public double Ang, Comp; }

        /// Layers do plugin e auxiliares do Civil 3D que não aparecem numa planta de especialidade (exceto as próprias).
        public static IEnumerable<string> OcultasExceto(params string[] proprias)
        {
            var todas = new[]
            {
                TipoRede.Domestica.LayerPlanta, TipoRede.Domestica.LayerPerfil, TipoRede.Pluvial.LayerPlanta, TipoRede.Pluvial.LayerPerfil, PerfilViaria.Layer, DesenhoTransversais.Layer, Aguas.LayerPlanta, Gas.LayerPlanta, Gas.LayerDiagrama,
                PlantaViaria.Layer, TipoRede.Domestica.LayerCaixas, TipoRede.Pluvial.LayerCaixas, Aguas.LayerMarcos, Aguas.LayerRamais, Gas.LayerRamais,
                "C-ESGOTOS-C3D", "C-PLUVIAL-C3D", "C-EIXOS", "C-EIXOS-ESGOTOS", "C-EIXOS-PLUVIAL", "EIXO_PLUVIAL",
                "C-SUPERFICIE", "C-SUPERFICIE-PAV", "C-PERFIS", "EIXO_ESTRADA", "EIXO_ESGOTOS", "EIXO_AGUAS", "EIXO_GAS", "NOTAS",
                Eletricidade.LayerPlanta, Iluminacao.LayerPlanta, Itur.LayerPlanta, Ruido.LayerLden, Ruido.LayerLn, Ruido.LayerLdenRef, Ruido.LayerLnRef, Ruido.LayerFachadas, "RUIDO_MAPA_LDEN", "RUIDO_MAPA_LN", "RUIDO_INDUSTRIA", "RUIDO_HABITACAO", Rsu.LayerPlanta, Paisagismo.LayerPlanta, Paisagismo.LayerRega,
                "EIXO_ELETRICIDADE", "EIXO_ITUR", "RAMAIS_ELETRICIDADE", "RAMAIS_ITUR", "COLUNAS_IP", "ENTRADAS_LOTES", "RSU",
            };
            return todas.Where(l => !proprias.Contains(l, StringComparer.OrdinalIgnoreCase));
        }

        /// Cópia da legenda com outro título de desenho.
        public static Legenda Com(Legenda L, string desenho)
        {
            L ??= new Legenda();
            return new Legenda { Requerente = L.Requerente, Local = L.Local, Concelho = L.Concelho, Projeto = L.Projeto, Tecnico = L.Tecnico,
                                 Data = L.Data, Numero = L.Numero, Versao = L.Versao, Desenho = desenho };
        }

        static string Coord(double v)
        {
            // -88340.00 -> "-88.340,00" (como nas plantas da VIA)
            var s = Math.Abs(v).ToString("#,0.00", CultureInfo.InvariantCulture).Replace(",", " ").Replace(".", ",").Replace(" ", ".");
            return (v < 0 ? "-" : "") + s;
        }

        /// Faixas (centro, ângulo, comprimento e altura em metros) que cobrem os caminhos, pela mesma regra das folhas.
        public static List<(Point2d c, double ang, double comp, double alt)> Faixas(string formato, double escala, List<List<Point2d>> caminhos)
        {
            var (ax, ay, aw, ah) = AreaUtil(formato);
            double k = 1000.0 / escala;
            double largLeg = 78, gapV = 16, margemCoord = 14;
            double vpW = aw - largLeg - margemCoord - 6, vpH = (ah - 2 * gapV - 2 * margemCoord) / 2;
            double compM = vpW / k, altM = vpH / k;
            // ---- faixas ao longo dos caminhos (as partes já cobertas por faixas anteriores são saltadas)
            var faixas = new List<Faixa>();
            bool Coberto(Point2d p) => faixas.Any(f =>
            {
                var v = p - new Point2d(f.Centro.X, f.Centro.Y);
                double u = v.X * Math.Cos(f.Ang) + v.Y * Math.Sin(f.Ang), w = -v.X * Math.Sin(f.Ang) + v.Y * Math.Cos(f.Ang);
                return Math.Abs(u) <= f.Comp / 2 - 1 && Math.Abs(w) <= altM / 2 - 1;
            });
            foreach (var cam in caminhos)
            {
                var pts = Densificar(cam, 1.0);
                int i = 0;
                while (i < pts.Count - 1)
                {
                    while (i < pts.Count - 1 && Coberto(pts[i])) i++;
                    if (i >= pts.Count - 1) break;
                    // maior troço que cabe numa faixa (reta entre extremos, todos os pontos dentro da altura)
                    int j = i + 1, melhor = i + 1;
                    while (j < pts.Count)
                    {
                        var a = pts[i]; var b = pts[j];
                        double L = a.GetDistanceTo(b);
                        if (L > compM - 6) break;
                        double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
                        bool cabe = true;
                        for (int q = i; q <= j && cabe; q++)
                        {
                            var v = pts[q] - a;
                            cabe = Math.Abs(-v.X * Math.Sin(ang) + v.Y * Math.Cos(ang)) <= altM / 2 - 4;
                        }
                        if (!cabe) break;
                        melhor = j; j++;
                    }
                    var p0 = pts[i]; var p1 = pts[melhor];
                    double angF = Math.Atan2(p1.Y - p0.Y, p1.X - p0.X);
                    if (angF > Math.PI / 2) angF -= Math.PI; else if (angF <= -Math.PI / 2) angF += Math.PI;     // texto legível
                    var meio = new Point3d((p0.X + p1.X) / 2, (p0.Y + p1.Y) / 2, 0);
                    faixas.Add(new Faixa { Centro = meio, Ang = angF, Comp = compM });
                    i = melhor;
                }
            }
            return faixas.Select(f => (new Point2d(f.Centro.X, f.Centro.Y), f.Ang, f.Comp, altM)).ToList();
        }

        /// caminhos: polilinhas dos eixos (coordenadas do model space), cobertos por faixas pela ordem dada.
        public static void Gerar(Database db, Transaction tr, string prefixo, string formato, Legenda legenda, double escala,
                                 List<List<Point2d>> caminhos, List<EntradaLegenda> entradas, IEnumerable<string> layersOcultas,
                                 ObjectId estilo, Action<string> log)
        {
            var (ax, ay, aw, ah) = AreaUtil(formato);
            double k = 1000.0 / escala;                         // mm de papel por metro
            double largLeg = 78;                                // coluna do quadro LEGENDA (mm)
            double gapV = 16, margemCoord = 14;
            double vpW = aw - largLeg - margemCoord - 6, vpH = (ah - 2 * gapV - 2 * margemCoord) / 2;
            double compM = vpW / k, altM = vpH / k;

            var faixas = Faixas(formato, escala, caminhos).Select(f => new Faixa { Centro = new Point3d(f.c.X, f.c.Y, 0), Ang = f.ang, Comp = f.comp }).ToList();
            if (faixas.Count == 0) return;
            int nFolhas = (faixas.Count + 1) / 2;

            // ---- folhas
            ApagarLayouts(tr, db, prefixo);
            // as layers das outras especialidades são criadas já (mesmo vazias) para ficarem congeladas nestes viewports
            foreach (var n in layersOcultas ?? Enumerable.Empty<string>()) GarantirLayer(db, tr, n, 7, true);
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            var ocultas = new ObjectIdCollection();
            foreach (var n in layersOcultas ?? Enumerable.Empty<string>()) if (lt.Has(n)) ocultas.Add(lt[n]);
            Fundo.Normalizar(db, tr, log);
            for (int f = 0; f < nFolhas; f++)
            {
                var ps = CriarFolha(db, tr, prefixo, formato, legenda, null, $"esc.: 1/{escala:0}", estilo, f + 1, nFolhas, log);
                var d = new Desenho { Tr = tr, Bloco = ps, Db = db, Estilo = estilo, Layer = LayerFolha };
                for (int q = 0; q < 2; q++)
                {
                    int idx = f * 2 + q;
                    if (idx >= faixas.Count) break;
                    var fx = faixas[idx];
                    double cx = ax + margemCoord + vpW / 2, cy = ay + ah - margemCoord - gapV / 2 - vpH / 2 - q * (vpH + gapV + margemCoord);
                    Viewport(db, tr, ps, d, fx, cx, cy, vpW, vpH, k, ocultas);
                }
                // quadro LEGENDA
                Quadro(d, entradas, ax + aw - largLeg + 4, ay + 6 + 12 + entradas.Count * 9, largLeg - 6);
            }
            try { LayoutManager.Current.CurrentLayout = "Model"; } catch { }
            log($"Planta: {faixas.Count} faixa(s) em {nFolhas} folha(s) {formato} a 1/{escala:0} - layouts '{prefixo}_01'...");
        }

        static List<Point2d> Densificar(List<Point2d> pts, double passo)
        {
            var r = new List<Point2d>();
            for (int i = 0; i < pts.Count - 1; i++)
            {
                double L = pts[i].GetDistanceTo(pts[i + 1]);
                int n = Math.Max(1, (int)Math.Ceiling(L / passo));
                for (int q = 0; q < n; q++) r.Add(pts[i] + (pts[i + 1] - pts[i]) * q / n);
            }
            r.Add(pts[^1]);
            return r;
        }

        static void Viewport(Database db, Transaction tr, BlockTableRecord ps, Desenho d, Faixa fx, double cx, double cy,
                             double w, double h, double k, ObjectIdCollection ocultas)
        {
            var vp = new Viewport { CenterPoint = new Point3d(cx, cy, 0), Width = w, Height = h, Layer = LayerViewport };
            ps.AppendEntity(vp); tr.AddNewlyCreatedDBObject(vp, true);
            vp.ViewDirection = Vector3d.ZAxis;
            vp.ViewTarget = fx.Centro;
            vp.ViewCenter = Point2d.Origin;
            vp.TwistAngle = -fx.Ang;
            vp.CustomScale = k;
            try { vp.On = true; } catch { }
            // fundo neutro (levantamento e outras peças) e ruído congelado; a rede da especialidade fica a cor viva
            var congelar = ocultas.Cast<ObjectId>().Concat(Fundo.Aplicar(db, tr, vp, ocultas.Cast<ObjectId>())).ToList();
            if (congelar.Count > 0) try { vp.FreezeLayersInViewport(congelar.GetEnumerator()); } catch { }
            vp.Locked = true;

            // moldura, grelha de coordenadas, seta do norte e nota
            double x0 = cx - w / 2, x1 = cx + w / 2, y0 = cy - h / 2, y1 = cy + h / 2;
            d.Retangulo(x0, y0, x1, y1, CorTexto, LineWeight.LineWeight025);
            Point2d P(double X, double Y)
            {
                double dx = X - fx.Centro.X, dy = Y - fx.Centro.Y, c = Math.Cos(-fx.Ang), s = Math.Sin(-fx.Ang);
                return new Point2d(cx + (dx * c - dy * s) * k, cy + (dx * s + dy * c) * k);
            }
            // limites do modelo visíveis (caixa envolvente da janela rodada)
            double rx = w / k / 2, ry = h / k / 2, R = Math.Sqrt(rx * rx + ry * ry);
            for (int eixo = 0; eixo < 2; eixo++)
            {
                double c0 = (eixo == 0 ? fx.Centro.X : fx.Centro.Y) - R, c1 = (eixo == 0 ? fx.Centro.X : fx.Centro.Y) + R;
                for (double v = Math.Ceiling(c0 / GrelhaM) * GrelhaM; v <= c1; v += GrelhaM)
                {
                    var a = eixo == 0 ? P(v, fx.Centro.Y - R) : P(fx.Centro.X - R, v);
                    var b = eixo == 0 ? P(v, fx.Centro.Y + R) : P(fx.Centro.X + R, v);
                    if (!Recortar(ref a, ref b, x0, y0, x1, y1)) continue;
                    d.Linha(a.X, a.Y, b.X, b.Y, 252, LineWeight.LineWeight009);
                    // etiqueta no extremo que toca o bordo superior ou direito
                    string txt = Coord(v);
                    if (Math.Abs(a.Y - y1) < 0.01) d.Texto(txt, a.X, y1 + 1.2, 1.6, Math.PI / 2, AttachmentPoint.MiddleLeft);
                    else if (Math.Abs(b.Y - y1) < 0.01) d.Texto(txt, b.X, y1 + 1.2, 1.6, Math.PI / 2, AttachmentPoint.MiddleLeft);
                    else if (Math.Abs(a.X - x1) < 0.01) d.Texto(txt, x1 + 1.2, a.Y, 1.6, 0, AttachmentPoint.MiddleLeft);
                    else if (Math.Abs(b.X - x1) < 0.01) d.Texto(txt, x1 + 1.2, b.Y, 1.6, 0, AttachmentPoint.MiddleLeft);
                }
            }
            // seta do norte (rodada com a vista)
            double nx = x1 - 14, ny = y1 - 14, nr = 9;
            d.Polilinha(Enumerable.Range(0, 37).Select(i => (nx + nr * Math.Cos(i * Math.PI / 18), ny + nr * Math.Sin(i * Math.PI / 18))), CorFina, LineWeight.LineWeight013);
            double an = Math.PI / 2 - fx.Ang;               // direção do norte no papel
            var pN = (nx + nr * Math.Cos(an), ny + nr * Math.Sin(an));
            var pE = (nx + 2.2 * Math.Cos(an - Math.PI / 2), ny + 2.2 * Math.Sin(an - Math.PI / 2));
            var pW = (nx + 2.2 * Math.Cos(an + Math.PI / 2), ny + 2.2 * Math.Sin(an + Math.PI / 2));
            d.HachuraEscala(new List<(double, double)> { pN, pE, (nx, ny) }, CorTexto, "SOLID", 1);
            d.Polilinha(new[] { pN, pW, (nx, ny), pN }, CorTexto, LineWeight.LineWeight013);
            d.Texto("NORTE", nx, ny, 1.8, an - Math.PI / 2, AttachmentPoint.MiddleCenter);
            d.Texto(NotaLevantamento, x0, y0 - 1.5, 1.6, 0, AttachmentPoint.TopLeft);
        }

        /// Recorte de um segmento por um retângulo (Liang-Barsky).
        static bool Recortar(ref Point2d a, ref Point2d b, double x0, double y0, double x1, double y1)
        {
            double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y;
            foreach (var (p, q) in new[] { (-dx, a.X - x0), (dx, x1 - a.X), (-dy, a.Y - y0), (dy, y1 - a.Y) })
            {
                if (Math.Abs(p) < 1e-12) { if (q < 0) return false; continue; }
                double r = q / p;
                if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
                else { if (r < t0) return false; if (r < t1) t1 = r; }
            }
            var a2 = new Point2d(a.X + t0 * dx, a.Y + t0 * dy); b = new Point2d(a.X + t1 * dx, a.Y + t1 * dy); a = a2;
            return true;
        }

        static void Quadro(Desenho d, List<EntradaLegenda> entradas, double x, double yTopo, double larg)
        {
            d.Texto("LEGENDA", x, yTopo, 2.8, 0, AttachmentPoint.BottomLeft, 30);
            d.Linha(x, yTopo - 1.5, x + larg, yTopo - 1.5, CorFina, LineWeight.LineWeight013);
            double y = yTopo - 7;
            foreach (var e in entradas)
            {
                e.Amostra?.Invoke(d, x + 1, y, 16);
                d.MTexto(e.Texto, x + 21, y + 1.6, 1.9, larg - 22);
                y -= 9;
            }
        }
    }
}
