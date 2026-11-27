using System;
using System.IO;
using System.Linq;
using ACadSharp.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;

namespace Autodesk.AutoCAD.DatabaseServices
{
    /// Leitura do DWG/DXF de entrada e gravação do resultado.
    public static class Exportar
    {
        public static Database Abrir(string caminho)
        {
            var doc = LeituraDxf.Ler(caminho);
            return new Database(doc) { Filename = caminho };
        }

        /// Grava em DWG (2018) ou DXF conforme a extensão. As cores e espessuras de fundo definidas por
        /// viewport passam para as próprias layers (as folhas são todas geradas por este programa).
        public static void Gravar(Database db, string caminho)
        {
            foreach (var l in db.Doc.Layers.ToList())
                if (db.Envolver(l) is LayerTableRecord w)
                {
                    if (w.SobreporCor != null) l.Color = w.SobreporCor.ParaCad();
                    if (w.SobreporLw != null) l.LineWeight = Conv.Lw(w.SobreporLw.Value);
                }
            if (Environment.GetEnvironmentVariable("C3D_DIAG") is string lay && lay.Length > 1)
                foreach (var e in db.Doc.Layouts.First(l => l.Name == lay).AssociatedBlock.Entities)
                {
                    string bb; try { var b = e.GetBoundingBox(); bb = $"{b.Min.X:F0},{b.Min.Y:F0} -> {b.Max.X:F0},{b.Max.Y:F0}"; } catch { bb = "?"; }
                    string tx = e is ACadSharp.Entities.TextEntity t ? $"'{t.Value}' h={t.Height:F1}" : e is ACadSharp.Entities.MText m ? $"'{m.Value}' h={m.Height:F1}" : e is ACadSharp.Entities.Insert i ? $"bloco {i.Block?.Name} esc {i.XScale:F2}" : "";
                    Console.WriteLine($"ENT {e.GetType().Name,-12} {e.Layer?.Name,-14} {bb,-28} {tx}");
                }
            if (Environment.GetEnvironmentVariable("C3D_DIAG") == "1")
                foreach (var br in db.Doc.BlockRecords)
                    foreach (var e in br.Entities)
                    {
                        void V(string o, ACadSharp.CadObject x) { if (x != null && x.Document != db.Doc) Console.WriteLine($"ALHEIO: {br.Name} {e.GetType().Name} {o} {x.GetType().Name} {x.Handle}"); }
                        V("layer", e.Layer); V("tipo", e.LineType); V("material", e.Material); V("xdic", e.XDictionary);
                        if (e is ACadSharp.Entities.TextEntity t) V("estilo", t.Style);
                        if (e is ACadSharp.Entities.MText m) V("estilo", m.Style);
                        if (e is ACadSharp.Entities.Insert i) V("bloco", i.Block);
                        if (e is ACadSharp.Entities.RasterImage r) V("imagem", r.Definition);
                    }
            // entidades de fim de sequência soltas (vêm de alguns DXF lidos) não podem ser gravadas em DWG
            foreach (var br in db.Doc.BlockRecords)
                foreach (var e in br.Entities.Where(x => x is ACadSharp.Entities.Seqend).ToList()) br.Entities.Remove(e);
            if (Path.GetExtension(caminho).Equals(".dxf", StringComparison.OrdinalIgnoreCase))
                DxfWriter.Write(caminho, db.Doc, false);
            else
                DwgWriter.Write(caminho, db.Doc);
        }
    }
}

namespace C3DTools
{
    /// Estilo de texto das folhas (no Civil 3D está em Apresentacao.cs, que trata das vistas de perfil do Civil).
    internal static class Apresentacao
    {
        const string EstiloTexto = "C3D_ARIAL";
        internal static ObjectId GarantirEstiloTexto(Database db, Transaction tr)
        {
            var tt = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            if (tt.Has(EstiloTexto)) return tt[EstiloTexto];
            var ts = new TextStyleTableRecord { Name = EstiloTexto, FileName = "arial.ttf", XScale = 0.9 };
            var id = tt.Add(ts);
            tr.AddNewlyCreatedDBObject(ts, true);
            return id;
        }
    }
}
