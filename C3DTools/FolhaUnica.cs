using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace C3DTools
{
    /// <summary>
    /// Folha com uma só vista da zona do loteamento, à maior escala normalizada que cabe, com uma coluna à esquerda
    /// para legenda, quadros e notas (desenhados pela função 'coluna' em coordenadas da folha, em mm).
    /// </summary>
    public static class FolhaUnica
    {
        public static int Criar(Database db, Transaction tr, string prefixo, string formato, Legenda legenda, Extents3d ext,
                                IEnumerable<string> visiveis, ObjectId estilo, Action<Desenho, double, double, double, double> coluna, Action<string> log,
                                double colLeg = 95, int nr = 1, int total = 1, bool apagar = true)
        {
            var (ax, ay, aw, ah) = Folhas.AreaUtil(formato);
            double vw = aw - colLeg - 6, vh = ah - 4;
            double lx = ext.MaxPoint.X - ext.MinPoint.X, ly = ext.MaxPoint.Y - ext.MinPoint.Y;
            int esc = new[] { 100, 200, 250, 500, 1000, 2000, 5000 }.FirstOrDefault(e => lx * 1000 / e <= vw && ly * 1000 / e <= vh);
            if (esc == 0) esc = 10000;
            if (apagar) Folhas.ApagarLayouts(tr, db, prefixo);
            Fundo.Normalizar(db, tr, log);
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            var centro = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) / 2, (ext.MinPoint.Y + ext.MaxPoint.Y) / 2, 0);
            var ps = Folhas.CriarFolha(db, tr, prefixo, formato, legenda, null, $"esc.: 1/{esc}", estilo, nr, total, log);
            var vp = new Viewport { CenterPoint = new Point3d(ax + colLeg + 6 + vw / 2, ay + ah / 2, 0), Width = vw, Height = vh, Layer = Folhas.LayerViewport };
            ps.AppendEntity(vp); tr.AddNewlyCreatedDBObject(vp, true);
            vp.ViewDirection = Vector3d.ZAxis; vp.ViewTarget = centro; vp.ViewCenter = Point2d.Origin; vp.CustomScale = 1000.0 / esc;
            try { vp.On = true; } catch { }
            var ocultas = PlantaFaixas.OcultasExceto(visiveis.ToArray()).Append("TOPO_COTAS").Where(n => lt.Has(n)).Select(n => lt[n]).ToList();
            ocultas.AddRange(Fundo.Aplicar(db, tr, vp, ocultas));
            try { vp.FreezeLayersInViewport(ocultas.GetEnumerator()); } catch { }
            vp.Locked = true;
            var d = new Desenho { Tr = tr, Bloco = ps, Db = db, Estilo = estilo, Layer = Folhas.LayerFolha };
            var tipo = Folhas.Tracejado(db, tr); d.Tracejado = tipo; d.LtEscala = Folhas.EscalaTracejado(tr, tipo, 1);
            coluna(d, ax + 2, ay + ah - 2, colLeg - 4, ah - 4);
            try { LayoutManager.Current.CurrentLayout = "Model"; } catch { }
            return esc;
        }

        /// Quadro simples (cabeçalho + linhas) em mm; devolve a cota y seguinte.
        public static double Quadro(Desenho d, double x, double y, double[] larguras, string[] cab, IEnumerable<string[]> linhas, double h = 1.5)
        {
            double w = larguras.Sum(), lh = h * 2.2;
            d.Retangulo(x, y - lh, x + w, y, Folhas.CorTexto, LineWeight.LineWeight018);
            double cx = x;
            for (int i = 0; i < cab.Length; i++) { d.Texto(cab[i], cx + 0.8, y - lh / 2, h, 0, AttachmentPoint.MiddleLeft); cx += larguras[i]; }
            y -= lh;
            foreach (var l in linhas)
            {
                cx = x;
                for (int i = 0; i < Math.Min(l.Length, larguras.Length); i++) { d.Texto(l[i], cx + 0.8, y - lh / 2, h * 0.92, 0, AttachmentPoint.MiddleLeft); cx += larguras[i]; }
                d.Linha(x, y - lh, x + w, y - lh, Folhas.CorFina, LineWeight.LineWeight009);
                y -= lh;
            }
            d.Retangulo(x, y, x + w, y + lh * (linhas.Count() + 1), Folhas.CorTexto, LineWeight.LineWeight018);
            return y - 3;
        }
    }
}
