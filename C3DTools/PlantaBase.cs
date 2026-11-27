using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using AcEntity = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace C3DTools
{
    /// <summary>
    /// Planta base das folhas: o referencial de arquitetura do gabinete (ex.: 05_PRJ\PL\XREF\NCH24-136-ARQ.dwg),
    /// anexado como XREF (overlay) na layer 00_ARQ, como nos desenhos de especialidade feitos à mão.
    ///   - se o desenho já tem um XREF no model space, não se faz nada;
    ///   - o ficheiro é o indicado em C3DTools_folhas.json ("PlantaBase") ou, se vazio, o *ARQ*.dwg de uma pasta
    ///     XREF junto do desenho (até 4 pastas acima);
    ///   - a posição verifica-se pelas layers comuns ao levantamento (edifícios, lancis, muros): se o desenho estiver
    ///     noutro referencial (ex.: PT-TM06 e a arquitetura em coordenadas locais), calcula-se a translação que faz
    ///     coincidir os vértices e só se aceita se pelo menos metade coincidir a menos de 5 cm.
    /// </summary>
    public static class PlantaBase
    {
        public const string Layer = "00_ARQ";
        static readonly string[] Comuns = { "EDIFIC", "LANCIL", "MURO" };
        const double Tol = 0.05;

        public static void Garantir(Database db, Transaction tr, Action<string> log)
        {
            try { Garantir1(db, tr, log); }
            catch (System.Exception ex) { log($"AVISO: planta base nao anexada ({ex.Message})."); }
        }

        static void Garantir1(Database db, Transaction tr, Action<string> log)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
                if (tr.GetObject(id, OpenMode.ForRead) is BlockReference br && !br.BlockTableRecord.IsNull
                    && tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) is BlockTableRecord b && b.IsFromExternalReference)
                { log($"Planta base: XREF '{b.Name}' ja anexado ao desenho."); return; }

            string arq = Procurar(db.Filename);
            if (arq == null)
            {
                log("AVISO: planta base (referencial de arquitetura) nao encontrada - as folhas mostram so o que esta no desenho. "
                    + "Indica o ficheiro em Documentos\\C3DTools\\C3DTools_folhas.json, campo \"PlantaBase\" (ex.: ...\\05_PRJ\\PL\\XREF\\NCH24-136-ARQ.dwg).");
                return;
            }
            if (Path.GetFullPath(arq).Equals(Path.GetFullPath(db.Filename ?? ""), StringComparison.OrdinalIgnoreCase)) return;

            // vértices das layers comuns na arquitetura e no desenho
            Dictionary<string, List<Point2d>> va; Extents2d? ea;
            using (var side = new Database(false, true))
            {
                side.ReadDwgFile(arq, FileOpenMode.OpenForReadAndAllShare, true, "");
                side.CloseInput(true);
                using var trA = side.TransactionManager.StartTransaction();
                (va, ea) = Vertices(side, trA);
                trA.Commit();
            }
            var (vd, ed) = Vertices(db, tr);
            var off = Alinhar(va, vd, ea, ed, Path.GetFileName(arq), log);
            if (off == null) return;

            // anexa (overlay) com caminho relativo ao desenho, como no gabinete
            string nome = Path.GetFileNameWithoutExtension(arq);
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            for (int k = 2; bt.Has(nome); k++) nome = Path.GetFileNameWithoutExtension(arq) + "_" + k;
            string caminho = arq;
            try
            {
                var pasta = Path.GetDirectoryName(Path.GetFullPath(db.Filename ?? ""));
                if (!string.IsNullOrEmpty(pasta) && string.Equals(Path.GetPathRoot(pasta), Path.GetPathRoot(arq), StringComparison.OrdinalIgnoreCase))
                    caminho = Path.GetRelativePath(pasta, arq);
            }
            catch { }
            var xid = db.OverlayXref(arq, nome);
            try { var xb = (BlockTableRecord)tr.GetObject(xid, OpenMode.ForWrite); xb.PathName = caminho; } catch { }
            Folhas.GarantirLayer(db, tr, Layer, 7, true);
            var msW = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var r = new BlockReference(new Point3d(off.Value.X, off.Value.Y, 0), xid) { Layer = Layer };
            msW.AppendEntity(r); tr.AddNewlyCreatedDBObject(r, true);
            log($"Planta base: {caminho} anexado como XREF (overlay) na layer {Layer}"
                + (off.Value.Length < 1e-6 ? " na origem." : $", deslocado de ({off.Value.X:F3}; {off.Value.Y:F3}) m para coincidir com o levantamento."));
        }

        /// PlantaBase da configuração; senão, o *ARQ*.dwg mais recente numa pasta XREF junto do desenho.
        public static string Procurar(string desenho)
        {
            var cfg = ModeloFolhas.PlantaBaseConfig();
            if (!string.IsNullOrWhiteSpace(cfg))
            {
                if (!Path.IsPathRooted(cfg) && !string.IsNullOrEmpty(desenho)) cfg = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(desenho), cfg));
                if (File.Exists(cfg)) return cfg;
            }
            if (string.IsNullOrEmpty(desenho)) return null;
            var d = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(desenho)));
            for (int n = 0; d != null && n <= 4; n++, d = d.Parent)
                foreach (var pasta in new[] { d.FullName, Path.Combine(d.FullName, "XREF") })
                {
                    if (!Directory.Exists(pasta)) continue;
                    var f = Directory.GetFiles(pasta, "*ARQ*.dwg").Where(x => !x.Contains("_C3DTools", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                    if (f != null) return f;
                }
            return null;
        }

        static string Chave(string layer)
        {
            var u = layer.ToUpperInvariant(); int b = u.LastIndexOf('|'); if (b >= 0) u = u[(b + 1)..];
            return Comuns.FirstOrDefault(u.Contains);
        }

        static (Dictionary<string, List<Point2d>>, Extents2d?) Vertices(Database db, Transaction tr)
        {
            var r = new Dictionary<string, List<Point2d>>();
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            void Ext(Point2d p) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); }
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not AcEntity e) continue;
                var pts = new List<Point2d>();
                if (e is Polyline pl) for (int i = 0; i < pl.NumberOfVertices; i++) pts.Add(pl.GetPoint2dAt(i));
                else if (e is Line ln) { pts.Add(new Point2d(ln.StartPoint.X, ln.StartPoint.Y)); pts.Add(new Point2d(ln.EndPoint.X, ln.EndPoint.Y)); }
                else if (e is not BlockReference)
                    try { var g = e.GeometricExtents; pts.Add(new Point2d(g.MinPoint.X, g.MinPoint.Y)); pts.Add(new Point2d(g.MaxPoint.X, g.MaxPoint.Y)); } catch { }
                pts = pts.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && Math.Abs(p.X) < 1e7 && Math.Abs(p.Y) < 1e7).ToList();
                if (pts.Count == 0) continue;
                var k = Chave(e.Layer);
                if (k != null && (e is Polyline || e is Line)) { if (!r.TryGetValue(k, out var l)) r[k] = l = new(); l.AddRange(pts); }
                if (!Fundo.EPluginNome(e.Layer)) pts.ForEach(Ext);
            }
            return (r, x0 <= x1 ? new Extents2d(x0, y0, x1, y1) : null);
        }

        /// Translação arquitetura -> desenho (null = não anexar).
        static Vector2d? Alinhar(Dictionary<string, List<Point2d>> va, Dictionary<string, List<Point2d>> vd, Extents2d? ea, Extents2d? ed, string arq, Action<string> log)
        {
            // layers comuns (edifícios, lancis, muros...): conta o conjunto - num levantamento rural pode haver poucos
            // elementos em cada layer (um edifício, dois lancis de uma estrada nacional, um muro)
            var comuns = va.Keys.Intersect(vd.Keys).Where(k => va[k].Count >= 2 && vd[k].Count >= 2).ToList();
            if (comuns.Sum(k => va[k].Count) < 8 || comuns.Sum(k => vd[k].Count) < 8) comuns.Clear();
            if (comuns.Count == 0)
            {
                // desenho só com o traçado: convenção do gabinete (arquitetura na origem), verificada pela sobreposição
                bool sobrepoe = ea != null && ed != null && ed.Value.MinPoint.X < ea.Value.MaxPoint.X + 200 && ed.Value.MaxPoint.X > ea.Value.MinPoint.X - 200
                                && ed.Value.MinPoint.Y < ea.Value.MaxPoint.Y + 200 && ed.Value.MaxPoint.Y > ea.Value.MinPoint.Y - 200;
                if (!sobrepoe && ed != null)
                {
                    log($"AVISO: {arq} nao se sobrepoe ao desenho e nao ha layers comuns (edificios, lancis, muros) para o alinhar - planta base nao anexada. "
                        + "Anexa-a com XATTACH no ponto certo (ou poe o levantamento no desenho) e volta a correr.");
                    return null;
                }
                log($"Planta base: sem layers comuns para verificar a posicao; {arq} anexado na origem (convencao do gabinete).");
                return new Vector2d(0, 0);
            }
            var grelha = new Dictionary<(long, long), List<Point2d>>();
            foreach (var p in comuns.SelectMany(k => vd[k]))
            {
                var c = ((long)Math.Floor(p.X / 0.5), (long)Math.Floor(p.Y / 0.5));
                if (!grelha.TryGetValue(c, out var l)) grelha[c] = l = new(); l.Add(p);
            }
            var amostra = comuns.SelectMany(k => va[k]).ToList();
            if (amostra.Count > 1500) { int s = amostra.Count / 1500 + 1; amostra = amostra.Where((p, i) => i % s == 0).ToList(); }
            double Score(Vector2d o)
            {
                int ok = 0;
                foreach (var a in amostra)
                {
                    var p = a + o; long cx = (long)Math.Floor(p.X / 0.5), cy = (long)Math.Floor(p.Y / 0.5); bool achou = false;
                    for (long i = cx - 1; i <= cx + 1 && !achou; i++)
                        for (long j = cy - 1; j <= cy + 1 && !achou; j++)
                            if (grelha.TryGetValue((i, j), out var l)) achou = l.Any(q => q.GetDistanceTo(p) < Tol);
                    if (achou) ok++;
                }
                return (double)ok / amostra.Count;
            }
            double s0 = Score(new Vector2d(0, 0));
            if (s0 >= 0.5) { log($"Planta base: {arq} coincide com o levantamento na origem ({s0:P0} dos vertices comuns a menos de {Tol * 100:F0} cm)."); return new Vector2d(0, 0); }

            // votação das translações entre vértices da mesma layer (células de 0,2 m), seguida de afinação
            var votos = new Dictionary<(long, long), List<Vector2d>>();
            foreach (var k in comuns)
            {
                var A = va[k]; var D = vd[k];
                var sa = A.Where((p, i) => i % Math.Max(1, A.Count / 150) == 0).ToList();
                var sd = D.Where((p, i) => i % Math.Max(1, D.Count / 4000) == 0).ToList();
                foreach (var a in sa)
                    foreach (var d in sd)
                    {
                        var v = d - a; var c = ((long)Math.Round(v.X / 0.2), (long)Math.Round(v.Y / 0.2));
                        if (!votos.TryGetValue(c, out var l)) votos[c] = l = new(); l.Add(v);
                    }
            }
            Vector2d? melhor = null; double sm = 0;
            foreach (var kv in votos.OrderByDescending(kv => kv.Value.Count).Take(8))
            {
                var o = new Vector2d(kv.Value.Average(v => v.X), kv.Value.Average(v => v.Y));
                double sc = Score(o);
                if (sc > sm) { sm = sc; melhor = o; }
            }
            if (melhor == null || sm < 0.5)
            {
                log($"AVISO: {arq} nao coincide com o levantamento do desenho (melhor translacao: {sm:P0} dos vertices comuns) - planta base nao anexada. "
                    + "Verifica o referencial (pode haver rotacao ou escala) e anexa-a com XATTACH.");
                return null;
            }
            log($"Planta base: {arq} esta noutro referencial; translacao ({melhor.Value.X:F3}; {melhor.Value.Y:F3}) m verificada em {sm:P0} dos vertices comuns (tolerancia {Tol * 100:F0} cm).");
            return melhor;
        }
    }
}
