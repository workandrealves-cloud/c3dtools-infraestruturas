using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace C3DTools
{
    /// <summary>
    /// Folhas de impressão comuns a todas as especialidades: layouts com papel ISO e impressão em PDF configurada,
    /// moldura, marcas de dobragem, coluna com notas e legenda; e o desenhador de entidades usado nos perfis.
    /// </summary>
    public static class Folhas
    {
        public const double MargemEsq = 20, Margem = 10, LargLegenda = 115;   // mm
        public const string LayerFolha = "C-FOLHA", LayerViewport = "C-VIEWPORT";
        public const short CorTexto = 7, CorFina = 8, CorDesenho = 14;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        public static (double w, double h, string media) Papel(string formato) => formato?.ToUpperInvariant() switch
        {
            "A0" => (1189, 841, "ISO_full_bleed_A0_(1189.00_x_841.00_MM)"),
            "A2" => (594, 420, "ISO_full_bleed_A2_(594.00_x_420.00_MM)"),
            "A3" => (420, 297, "ISO_full_bleed_A3_(420.00_x_297.00_MM)"),
            _ => (841, 594, "ISO_full_bleed_A1_(841.00_x_594.00_MM)"),
        };

        /// Área útil para o desenho (mm), à esquerda da coluna da legenda.
        public static (double x, double y, double w, double h) AreaUtil(string formato)
        {
            // folhas a partir do layout-modelo do gabinete, se configurado
            var m = ModeloFolhas.Carregar();
            if (m.Ativo(formato))
                try { var a = m.Area(formato); if (a != null) return a.Value; } catch { }
            var (pw, ph, _) = Papel(formato);
            return (MargemEsq, Margem, pw - MargemEsq - Margem - LargLegenda, ph - 2 * Margem);
        }

        public static double LarguraTexto(string s, double h) => s.Length * h * 0.72;

        public static void ApagarLayouts(Transaction tr, Database db, string prefixo)
        {
            var lm = LayoutManager.Current;
            var dict = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
            var nomes = new List<string>();
            foreach (DBDictionaryEntry e in dict)
                if (e.Key.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase)) nomes.Add(e.Key);
            if (nomes.Contains(lm.CurrentLayout)) try { lm.CurrentLayout = "Model"; } catch { }
            foreach (var n in nomes) try { lm.DeleteLayout(n); } catch { }
        }

        /// Cria o layout "prefixo_NN" com moldura, notas e legenda; devolve o espaço de papel para desenhar.
        public static BlockTableRecord CriarFolha(Database db, Transaction tr, string prefixo, string formato, Legenda legenda,
                                                  IList<string> notas, string escala, ObjectId estilo, int nr, int total, Action<string> log)
        {
            GarantirLayer(db, tr, LayerFolha, 7, true);
            GarantirLayer(db, tr, LayerViewport, 8, false);
            var modelo = ModeloFolhas.Carregar();
            if (modelo.Ativo(formato))
            {
                try { return modelo.CriarFolha(db, tr, $"{prefixo}_{nr:00}", formato, legenda ?? new Legenda(), legenda?.Desenho, escala, nr, total, log); }
                catch (System.Exception ex) { log($"AVISO: layout-modelo nao usado ({ex.Message}) - folha com legenda propria."); }
            }
            var (pw, ph, media) = Papel(formato);
            var lm = LayoutManager.Current;
            string nome = $"{prefixo}_{nr:00}";
            var layId = lm.CreateLayout(nome);
            var lay = (Layout)tr.GetObject(layId, OpenMode.ForWrite);

            // configuração de impressão: PDF, papel ISO, 1:1 em mm (cada passo isolado para saber qual falha)
            var psv = PlotSettingsValidator.Current;
            var falhas = new List<string>();
            void Passo(string n, Action a) { try { a(); } catch (System.Exception ex) { falhas.Add($"{n}: {ex.Message}"); } }
            Passo("dispositivo", () => { psv.RefreshLists(lay); psv.SetPlotConfigurationName(lay, "DWG To PDF.pc3", media); });
            Passo("papel", () =>
            {
                psv.RefreshLists(lay);
                var lista = psv.GetCanonicalMediaNameList(lay).Cast<string>().ToList();
                string fmt = "_" + (formato ?? "A1").ToUpperInvariant() + "_";
                string papel = lista.FirstOrDefault(m => m.Equals(media, StringComparison.OrdinalIgnoreCase))
                    ?? lista.FirstOrDefault(m => m.Contains(fmt) && m.Contains("full_bleed", StringComparison.OrdinalIgnoreCase))
                    ?? lista.FirstOrDefault(m => m.Contains(fmt));
                if (papel == null) throw new System.Exception($"{media} nao existe ({lista.Count} papeis)");
                psv.SetCanonicalMediaName(lay, papel);
            });
            Passo("unidades", () => psv.SetPlotPaperUnits(lay, PlotPaperUnit.Millimeters));
            Passo("rotacao", () => psv.SetPlotRotation(lay, PlotRotation.Degrees000));
            Passo("tipo", () => psv.SetPlotType(lay, Autodesk.AutoCAD.DatabaseServices.PlotType.Layout));
            Passo("escala", () => { psv.SetUseStandardScale(lay, true); psv.SetStdScaleType(lay, StdScaleType.StdScale1To1); });
            Passo("estilo", () => psv.SetCurrentStyleSheet(lay, "acad.ctb"));
            if (falhas.Count > 0) log($"AVISO folha {nr}: " + string.Join("; ", falhas));

            // ativar a folha inicializa o viewport do papel; o viewport automático para o model space é apagado,
            // porque o desenho é feito na própria folha
            try { lm.CurrentLayout = nome; } catch (System.Exception ex) { log($"AVISO folha {nr}: nao ativada ({ex.Message})"); }
            var ps = (BlockTableRecord)tr.GetObject(lay.BlockTableRecordId, OpenMode.ForWrite);
            foreach (ObjectId id in ps)
                if (id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Viewport))))
                {
                    var v = (Viewport)tr.GetObject(id, OpenMode.ForWrite);
                    if (v.Number != 1) v.Erase();
                }

            var d = new Desenho { Tr = tr, Bloco = ps, Db = db, Estilo = estilo, Layer = LayerFolha };
            double x1 = MargemEsq, y1 = Margem, x2 = pw - Margem, y2 = ph - Margem, xl = x2 - LargLegenda;

            // moldura, marcas de dobragem e coluna da legenda
            d.Retangulo(0, 0, pw, ph, CorFina, LineWeight.LineWeight009);
            d.Retangulo(x1, y1, x2, y2, CorTexto, LineWeight.LineWeight050);
            d.Linha(xl, y1, xl, y2, CorTexto, LineWeight.LineWeight035);
            for (double xf = pw - 190; xf > MargemEsq; xf -= 190) d.Linha(xf, 0, xf, 5, CorFina, LineWeight.LineWeight013);
            for (double yf = 297; yf < ph; yf += 297) d.Linha(0, yf, 5, yf, CorFina, LineWeight.LineWeight013);

            DesenharLegenda(d, legenda ?? new Legenda(), notas, escala, xl, y1, x2, y2, nr, total);
            return ps;
        }

        /// Impressão em PDF, papel ISO do formato, 1:1 em mm, folha na origem (usada também nos modelos convertidos).
        public static void ImpressaoMm(Layout lay, string formato, Action<string> log, int nr)
        {
            var (_, _, media) = Papel(formato);
            var psv = PlotSettingsValidator.Current;
            var falhas = new List<string>();
            void Passo(string n, Action a) { try { a(); } catch (System.Exception ex) { falhas.Add($"{n}: {ex.Message}"); } }
            Passo("dispositivo", () => { psv.RefreshLists(lay); psv.SetPlotConfigurationName(lay, "DWG To PDF.pc3", media); });
            Passo("unidades", () => psv.SetPlotPaperUnits(lay, PlotPaperUnit.Millimeters));
            Passo("tipo", () => psv.SetPlotType(lay, Autodesk.AutoCAD.DatabaseServices.PlotType.Layout));
            Passo("escala", () => { psv.SetUseStandardScale(lay, true); psv.SetStdScaleType(lay, StdScaleType.StdScale1To1); });
            Passo("estilo", () => psv.SetCurrentStyleSheet(lay, "acad.ctb"));
            if (falhas.Count > 0) log($"AVISO folha {nr}: " + string.Join("; ", falhas));
        }

        static void DesenharLegenda(Desenho d, Legenda L, IList<string> notas, string escala,
                                    double xl, double y0, double x2, double yTopo, int nr, int total)
        {
            double w = x2 - xl, xm = xl + 3;
            string data = string.IsNullOrWhiteSpace(L.Data)
                ? DateTime.Now.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("pt-PT")) : L.Data;
            data = char.ToUpper(data[0]) + data.Substring(1);

            // faixa inferior: técnico | data / escala | número | versão
            double hInf = 24, yInf = y0 + hInf;
            double c1 = xl + 36, c2 = xl + 72, c3 = xl + 98;
            d.Linha(xl, yInf, x2, yInf, CorTexto, LineWeight.LineWeight035);
            foreach (var xc in new[] { c1, c2, c3 }) d.Linha(xc, y0, xc, yInf, CorTexto, LineWeight.LineWeight025);
            d.Texto("Técnico", xl + 1.5, yInf - 1.5, 1.8, 0, AttachmentPoint.TopLeft);
            d.MTexto(L.Tecnico, xl + 1.5, yInf - 7, 2.2, 33);
            d.Texto("Data", c1 + 1.5, yInf - 1.5, 1.8, 0, AttachmentPoint.TopLeft);
            d.Texto(data, c1 + 1.5, yInf - 8, 2.4, 0, AttachmentPoint.TopLeft);
            d.Texto(escala, c1 + 1.5, y0 + 2.5, 1.8, 0, AttachmentPoint.BottomLeft);
            d.Texto("Número", c2 + 1.5, yInf - 1.5, 1.8, 0, AttachmentPoint.TopLeft);
            d.Texto(string.IsNullOrWhiteSpace(L.Numero) ? nr.ToString("00", C) : L.Numero, (c2 + c3) / 2, y0 + 11, 8, 0, AttachmentPoint.MiddleCenter, CorDesenho);
            d.Texto($"folha {nr} de {total}", (c2 + c3) / 2, y0 + 2.5, 1.8, 0, AttachmentPoint.BottomCenter);
            d.Texto("Versão", c3 + 1.5, yInf - 1.5, 1.8, 0, AttachmentPoint.TopLeft);
            d.Texto(L.Versao, (c3 + x2) / 2, y0 + 10, 5, 0, AttachmentPoint.MiddleCenter);

            // campos de identificação (de baixo para cima)
            double y = yInf + 4;
            void Campo(string rotulo, string valor, short cor = CorTexto, double h = 2.5)
            {
                var m = d.MTexto(string.IsNullOrWhiteSpace(valor) ? "-" : valor, xm, y, h, w - 6, cor, AttachmentPoint.BottomLeft);
                double alt = h * 1.2;
                try { alt = m.GeometricExtents.MaxPoint.Y - m.GeometricExtents.MinPoint.Y; } catch { }
                y += alt + 1.5;
                d.Texto(rotulo, xm, y, 1.8, 0, AttachmentPoint.BottomLeft);
                y += 6;
            }
            Campo("Desenho:", L.Desenho, CorDesenho, 3.0);
            Campo("Projeto:", L.Projeto);
            Campo("Concelho:", L.Concelho);
            Campo("Local da obra:", L.Local);
            Campo("Requerente:", L.Requerente);
            d.Linha(xl, y, x2, y, CorTexto, LineWeight.LineWeight050);

            // notas no topo da coluna
            if (notas == null || notas.Count == 0) return;
            double yn = yTopo - 5;
            d.Texto("NOTAS", xm, yn, 2.5, 0, AttachmentPoint.TopLeft);
            yn -= 7;
            for (int i = 0; i < notas.Count; i++)
            {
                d.Texto($"{i + 1}.", xm, yn, 2.0, 0, AttachmentPoint.TopLeft);
                var m = d.MTexto(notas[i], xm + 5, yn, 2.0, w - 11);
                double alt = 2.4;
                try { alt = m.GeometricExtents.MaxPoint.Y - m.GeometricExtents.MinPoint.Y; } catch { }
                yn -= alt + 2.5;
            }
        }

        public static ObjectId Tracejado(Database db, Transaction tr)
        {
            var lt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
            if (!lt.Has("DASHED"))
                try { db.LoadLineTypeFile("DASHED", "acadiso.lin"); } catch { }
            return lt.Has("DASHED") ? lt["DASHED"] : ObjectId.Null;
        }

        /// Escala do tracejado para traços de ~3 mm no papel, qualquer que seja a definição do tipo de linha
        /// (o DASHED dos templates Civil está em polegadas; o do acadiso.lin em mm).
        public static double EscalaTracejado(Transaction tr, ObjectId tipo, double unidadesPorMm)
        {
            double padrao = 0;
            try { if (!tipo.IsNull) padrao = ((LinetypeTableRecord)tr.GetObject(tipo, OpenMode.ForRead)).PatternLength; } catch { }
            return padrao > 1e-9 ? 4.5 * unidadesPorMm / padrao : unidadesPorMm;
        }

        public static ObjectId GarantirLayer(Database db, Transaction tr, string nome, short cor, bool imprime)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(nome)) return lt[nome];
            lt.UpgradeOpen();
            var ltr = new LayerTableRecord { Name = nome, Color = Color.FromColorIndex(ColorMethod.ByAci, cor), IsPlottable = imprime };
            var id = lt.Add(ltr);
            tr.AddNewlyCreatedDBObject(ltr, true);
            return id;
        }

        /// Apaga todas as entidades de uma layer no model space.
        public static ObjectId LimparLayer(Database db, Transaction tr, string layer, short cor)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            var layerId = GarantirLayer(db, tr, layer, cor, true);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Entity)))) continue;
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead);
                if (e.LayerId == layerId) { e.UpgradeOpen(); e.Erase(); }
            }
            return layerId;
        }
    }

    /// <summary>Desenhador de entidades (linhas, textos, polilinhas) num bloco: model space ou folha.</summary>
    public class Desenho
    {
        public Transaction Tr; public BlockTableRecord Bloco; public Database Db; public ObjectId Estilo, Tracejado; public string Layer;
        public double LtEscala = 0.1;      // escala do tipo de linha tracejado
        public static string UltimoErroHachura;

        void Add(Entity e, short cor, LineWeight lw = LineWeight.ByLayer)
        {
            e.Layer = Layer;
            e.Color = Color.FromColorIndex(ColorMethod.ByAci, cor);
            if (lw != LineWeight.ByLayer) e.LineWeight = lw;
            Bloco.AppendEntity(e); Tr.AddNewlyCreatedDBObject(e, true);
        }

        public void Linha(double x1, double y1, double x2, double y2, short cor, LineWeight lw, bool tracejado = false)
        {
            var l = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));
            if (tracejado && !Tracejado.IsNull) { l.LinetypeId = Tracejado; l.LinetypeScale = LtEscala; }
            Add(l, cor, lw);
        }

        public void Polilinha(IEnumerable<(double x, double y)> pts, short cor, LineWeight lw, bool tracejado = false)
        {
            var pl = new Polyline();
            int i = 0;
            foreach (var (x, y) in pts) pl.AddVertexAt(i++, new Point2d(x, y), 0, 0, 0);
            if (tracejado && !Tracejado.IsNull) { pl.LinetypeId = Tracejado; pl.LinetypeScale = LtEscala; pl.Plinegen = true; }
            Add(pl, cor, lw);
        }

        public void Retangulo(double x1, double y1, double x2, double y2, short cor, LineWeight lw)
        {
            var pl = new Polyline();
            pl.AddVertexAt(0, new Point2d(x1, y1), 0, 0, 0);
            pl.AddVertexAt(1, new Point2d(x2, y1), 0, 0, 0);
            pl.AddVertexAt(2, new Point2d(x2, y2), 0, 0, 0);
            pl.AddVertexAt(3, new Point2d(x1, y2), 0, 0, 0);
            pl.Closed = true;
            Add(pl, cor, lw);
        }

        /// Texto dentro de uma caixa de cantos arredondados.
        public void Cabeca(string nome, double x, double y, double h)
        {
            double rr = h * 0.9, a = Math.Max(Folhas.LarguraTexto(nome, h) / 2, rr);
            var pl = new Polyline();
            pl.AddVertexAt(0, new Point2d(x - a, y - rr), 0, 0, 0);
            pl.AddVertexAt(1, new Point2d(x + a, y - rr), 1, 0, 0);
            pl.AddVertexAt(2, new Point2d(x + a, y + rr), 0, 0, 0);
            pl.AddVertexAt(3, new Point2d(x - a, y + rr), 1, 0, 0);
            pl.Closed = true;
            Add(pl, Folhas.CorTexto, LineWeight.LineWeight025);
            Texto(nome, x, y, h, 0, AttachmentPoint.MiddleCenter);
        }

        public DBText Texto(string s, double x, double y, double h, double rot, AttachmentPoint just, short cor = Folhas.CorTexto, bool obliquo = false)
        {
            var p = new Point3d(x, y, 0);
            var t = new DBText { TextString = s ?? "", Height = h, Rotation = rot, TextStyleId = Estilo, Position = p };
            if (obliquo) t.Oblique = 15 * Math.PI / 180;
            if (just != AttachmentPoint.BaseLeft) { t.Justify = just; t.AlignmentPoint = p; }
            Add(t, cor);
            t.AdjustAlignment(Db);
            return t;
        }

        public MText MTexto(string s, double x, double y, double h, double largura, short cor = Folhas.CorTexto, AttachmentPoint at = AttachmentPoint.TopLeft)
        {
            var m = new MText { Contents = (s ?? "").Replace("\n", "\\P"), TextHeight = h, Width = largura, Location = new Point3d(x, y, 0), Attachment = at, TextStyleId = Estilo };
            Add(m, cor);
            return m;
        }

        /// Tracejado (hatch) de um polígono fechado; 'espacamento' em unidades de desenho.
        public void Hachura(IList<(double x, double y)> poligono, short cor, double espacamento, string padrao = "ANSI31")
            => HachuraEscala(poligono, cor, padrao, espacamento / 3.175);     // ANSI31: linhas a 3,175 unidades

        public void HachuraEscala(IList<(double x, double y)> poligono, short cor, string padrao, double escala)
        {
            if (poligono.Count < 3) return;
            Hatch h = null;
            try
            {
                h = new Hatch();
                h.SetDatabaseDefaults(Db);
                h.Layer = Layer;
                h.Color = Color.FromColorIndex(ColorMethod.ByAci, cor);
                Bloco.AppendEntity(h); Tr.AddNewlyCreatedDBObject(h, true);
                h.PatternScale = escala;
                h.SetHatchPattern(HatchPatternType.PreDefined, padrao);
                h.Associative = false;
                var pts = new Point2dCollection(); var bul = new DoubleCollection();
                foreach (var (x, y) in poligono) { pts.Add(new Point2d(x, y)); bul.Add(0); }
                pts.Add(new Point2d(poligono[0].x, poligono[0].y)); bul.Add(0);
                h.AppendLoop(HatchLoopTypes.Polyline, pts, bul);
                h.EvaluateHatch(true);
            }
            catch (System.Exception ex)
            {
                UltimoErroHachura = $"{padrao}: {ex.Message}";
                try { if (h != null && !h.IsErased) h.Erase(); } catch { }   // uma hachura inválida não fica no desenho
            }
        }

        /// Arco por três pontos (concordâncias na faixa da geometria).
        public void Arco3(Point2d a, Point2d m, Point2d b, short cor, LineWeight lw)
        {
            var ca = new CircularArc2d(a, m, b);
            double ang0 = Math.Atan2(a.Y - ca.Center.Y, a.X - ca.Center.X), ang1 = Math.Atan2(b.Y - ca.Center.Y, b.X - ca.Center.X);
            // sentido anti-horário de a para b se o ponto médio estiver desse lado
            double cross = (m.X - a.X) * (b.Y - a.Y) - (m.Y - a.Y) * (b.X - a.X);
            var arc = cross < 0
                ? new Arc(new Point3d(ca.Center.X, ca.Center.Y, 0), ca.Radius, ang0, ang1)
                : new Arc(new Point3d(ca.Center.X, ca.Center.Y, 0), ca.Radius, ang1, ang0);
            Add(arc, cor, lw);
        }
    }
}
