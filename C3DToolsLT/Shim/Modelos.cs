using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ACadSharp.IO;
using Cad = ACadSharp;

// Cópia de entidades entre desenhos (layouts-modelo do gabinete com legenda e logótipos): layers, estilos,
// tipos de linha, blocos e imagens são procurados pelo nome no desenho de destino e criados se faltarem.
namespace Autodesk.AutoCAD.DatabaseServices
{
    public class IdPair
    {
        public ObjectId Key { get; }
        public ObjectId Value { get; }
        public bool IsCloned => true;
        public bool IsPrimary => true;
        public bool IsOwnerXlated => true;
        internal IdPair(ObjectId k, ObjectId v) { Key = k; Value = v; }
    }

    public class IdMapping : IEnumerable<IdPair>, IEnumerable
    {
        internal readonly List<IdPair> Pares = new();
        public IdPair this[ObjectId k] => Pares.First(p => p.Key == k);
        public bool Contains(ObjectId k) => Pares.Any(p => p.Key == k);
        public IEnumerator<IdPair> GetEnumerator() => Pares.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public partial class Database
    {
        public bool LineWeightDisplay { get; set; }

        public void ReadDwgFile(string caminho, FileOpenMode modo, bool b, string senha)
        {
            Doc = LeituraDxf.Ler(caminho);
            Filename = caminho;
        }
        public void CloseInput(bool b) { }
        public void ReloadXrefs(ObjectIdCollection ids) { }

        /// XREF em overlay (o AutoCAD carrega-o ao abrir o DWG gravado).
        public ObjectId OverlayXref(string caminho, string nome) => AnexarXref(caminho, nome, true);
        public ObjectId AttachXref(string caminho, string nome) => AnexarXref(caminho, nome, false);
        ObjectId AnexarXref(string caminho, string nome, bool overlay)
        {
            var b = new Cad.Tables.BlockRecord(nome, caminho, overlay);
            Doc.BlockRecords.Add(b);
            // layers dependentes do XREF ("nome|layer"), como o AutoCAD as cria ao carregá-lo: as cores e espessuras
            // de fundo e o congelamento por viewport aplicam-se-lhes e o AutoCAD mantém-nos ao abrir (VISRETAIN=1)
            try
            {
                var x = LeituraDxf.Ler(caminho);
                var dep = Cad.Tables.LayerFlags.XrefDependent | Cad.Tables.LayerFlags.XrefResolved;
                foreach (var s in x.Layers)
                {
                    if (s.Name == "0" || s.Name.Equals("Defpoints", StringComparison.OrdinalIgnoreCase)) continue;
                    string n = nome + "|" + s.Name;
                    if (Doc.Layers.Contains(n)) continue;
                    var l = new Cad.Tables.Layer(n) { Color = s.Color, LineWeight = s.LineWeight, IsOn = s.IsOn, PlotFlag = s.PlotFlag, Flags = (s.Flags & Cad.Tables.LayerFlags.Frozen) | dep };
                    var lt = s.LineType;
                    if (lt != null && Doc.LineTypes.TryGetValue(lt.Name, out var lth) && (lt.Name.Equals("Continuous", StringComparison.OrdinalIgnoreCase) || lt.Name.StartsWith("By", StringComparison.OrdinalIgnoreCase))) l.LineType = lth;
                    else if (lt != null)
                    {
                        string nt = nome + "|" + lt.Name;
                        if (!Doc.LineTypes.TryGetValue(nt, out var t))
                        {
                            t = new Cad.Tables.LineType(nt) { Description = lt.Description, Flags = Cad.Tables.StandardFlags.XrefDependent | Cad.Tables.StandardFlags.XrefResolved };
                            foreach (var seg in lt.Segments) if (!seg.IsShape && !seg.IsText) t.AddSegment(new Cad.Tables.LineType.Segment { Length = seg.Length });
                            Doc.LineTypes.Add(t);
                        }
                        l.LineType = t;
                    }
                    Doc.Layers.Add(l);
                }
            }
            catch { }
            return Envolver(b).ObjectId;
        }

        /// Copia as entidades 'ids' (deste desenho) para o bloco 'destino' (de outro desenho).
        public void WblockCloneObjects(ObjectIdCollection ids, ObjectId destino, IdMapping mapa, DuplicateRecordCloning dup, bool b)
        {
            var bloco = (BlockTableRecord)destino.Obj;
            var alvo = bloco.Database;
            var copia = new Copiador(alvo.Doc) { NomeFolha = bloco.Cad_.Layout?.Name };
            foreach (var id in ids)
            {
                if (id.Obj?.CadObj is not Cad.Entities.Entity e) continue;
                var c = copia.Entidade(e);
                if (c == null) continue;
                try { bloco.Cad_.Entities.Add(c); }
                catch (System.Exception ex) when (Environment.GetEnvironmentVariable("C3D_DIAG") == "1")
                {
                    Console.WriteLine($"COPIA: {c.GetType().Name} h={c.Handle} xdic={c.XDictionary?.Handle} layer={c.Layer?.Handle}/{c.Layer?.Document == alvo.Doc} {ex.Message}");
                    throw;
                }
                var w = alvo.Envolver(c); w.OwnerId = destino;
                mapa?.Pares.Add(new IdPair(id, w.ObjectId));
            }
        }
    }

    public partial class Layout
    {
        /// Configuração de impressão do layout-modelo.
        public void CopyFrom(Layout o)
        {
            var a = Cad_; var s = o.Cad_;
            a.PaperSize = s.PaperSize; a.PaperWidth = s.PaperWidth; a.PaperHeight = s.PaperHeight; a.PaperUnits = s.PaperUnits;
            a.PaperRotation = s.PaperRotation; a.PlotType = s.PlotType; a.StyleSheet = s.StyleSheet; a.SystemPrinterName = s.SystemPrinterName;
            a.NumeratorScale = s.NumeratorScale; a.DenominatorScale = s.DenominatorScale; a.StandardScale = s.StandardScale; a.ScaledFit = s.ScaledFit;
            a.UnprintableMargin = s.UnprintableMargin; a.PlotOriginX = s.PlotOriginX; a.PlotOriginY = s.PlotOriginY; a.Flags = s.Flags;
            a.PaperImageOrigin = s.PaperImageOrigin; a.PlotViewName = s.PlotViewName;
            a.WindowLowerLeftX = s.WindowLowerLeftX; a.WindowLowerLeftY = s.WindowLowerLeftY; a.WindowUpperLeftX = s.WindowUpperLeftX; a.WindowUpperLeftY = s.WindowUpperLeftY;
            a.PageName = s.PageName; a.ShadePlotMode = s.ShadePlotMode; a.ShadePlotResolutionMode = s.ShadePlotResolutionMode; a.ShadePlotDPI = s.ShadePlotDPI;
        }
    }

    internal class Copiador
    {
        readonly Cad.CadDocument d;
        readonly Dictionary<string, Cad.Tables.BlockRecord> blocos = new(StringComparer.OrdinalIgnoreCase);
        internal string NomeFolha;
        internal Copiador(Cad.CadDocument destino) { d = destino; }

        Cad.Tables.Layer Layer(Cad.Tables.Layer s)
        {
            if (s == null) return d.Layers["0"];
            if (d.Layers.TryGetValue(s.Name, out var l)) return l;
            l = new Cad.Tables.Layer(s.Name) { Color = s.Color, LineWeight = s.LineWeight, IsOn = s.IsOn, PlotFlag = s.PlotFlag, Flags = s.Flags };
            if (s.LineType != null) l.LineType = Tipo(s.LineType);
            d.Layers.Add(l);
            return l;
        }

        Cad.Tables.LineType Tipo(Cad.Tables.LineType s)
        {
            if (s == null) return null;
            if (d.LineTypes.TryGetValue(s.Name, out var t)) return t;
            t = new Cad.Tables.LineType(s.Name) { Description = s.Description };
            foreach (var seg in s.Segments) if (!seg.IsShape && !seg.IsText) t.AddSegment(new Cad.Tables.LineType.Segment { Length = seg.Length });
            d.LineTypes.Add(t);
            return t;
        }

        Cad.Tables.TextStyle Estilo(Cad.Tables.TextStyle s)
        {
            if (s == null) return null;
            if (d.TextStyles.TryGetValue(s.Name, out var t)) return t;
            t = new Cad.Tables.TextStyle(s.Name) { Filename = s.Filename, BigFontFilename = s.BigFontFilename, Width = s.Width, Height = s.Height, ObliqueAngle = s.ObliqueAngle, TrueType = s.TrueType };
            d.TextStyles.Add(t);
            return t;
        }

        Cad.Tables.BlockRecord Bloco(Cad.Tables.BlockRecord s)
        {
            if (s == null) return null;
            if (blocos.TryGetValue(s.Name, out var b)) return b;
            // blocos anónimos (*U..., blocos dinâmicos) têm nomes que se repetem entre desenhos: cópia sempre nova
            bool anonimo = s.IsAnonymous || s.Name.StartsWith("*");
            if (!anonimo && d.BlockRecords.TryGetValue(s.Name, out b)) return b;
            string nome = s.Name;
            if (anonimo) { int k = 1; do nome = $"*U{k++}"; while (d.BlockRecords.Contains(nome)); }
            bool xref = s.BlockEntity != null && (s.BlockEntity.Flags.HasFlag(Cad.Blocks.BlockTypeFlags.XRef) || s.BlockEntity.Flags.HasFlag(Cad.Blocks.BlockTypeFlags.XRefOverlay));
            b = xref ? new Cad.Tables.BlockRecord(nome, s.BlockEntity.XRefPath, s.BlockEntity.Flags.HasFlag(Cad.Blocks.BlockTypeFlags.XRefOverlay)) : new Cad.Tables.BlockRecord(nome);
            if (s.BlockEntity != null && b.BlockEntity != null) { b.BlockEntity.BasePoint = s.BlockEntity.BasePoint; if (!xref) b.BlockEntity.Flags = s.BlockEntity.Flags; }
            b.IsAnonymous = s.IsAnonymous; b.IsExplodable = s.IsExplodable; b.CanScale = s.CanScale; b.Units = s.Units;
            blocos[s.Name] = b;
            d.BlockRecords.Add(b);
            if (!xref)
                foreach (var e in s.Entities.ToList())
                {
                    var c = Entidade(e);
                    if (c != null) b.Entities.Add(c);
                }
            return b;
        }

        Cad.Objects.ImageDefinition Imagem(Cad.Objects.ImageDefinition s)
        {
            if (s == null) return null;
            var ja = d.ImageDefinitions.FirstOrDefault(i => i.Name == s.Name);
            if (ja != null) return ja;
            var n = new Cad.Objects.ImageDefinition(s.Name) { FileName = s.FileName, Size = s.Size, DefaultSize = s.DefaultSize, Units = s.Units, IsLoaded = s.IsLoaded };
            d.ImageDefinitions.Add(n);
            return n;
        }

        internal Cad.Entities.Entity Entidade(Cad.Entities.Entity s)
        {
            if (s is Cad.Entities.Viewport) return null;
            Cad.Entities.Entity c;
            // textos: entidade nova (os dicionários dos textos do modelo apontam para objetos do desenho-modelo,
            // como escalas anotativas e campos, que não podem passar para outro desenho)
            if (s is Cad.Entities.MText sm)
                c = new Cad.Entities.MText(sm.Value)
                {
                    Height = sm.Height, InsertPoint = sm.InsertPoint, RectangleWidth = sm.RectangleWidth, RectangleHeight = sm.RectangleHeight,
                    AttachmentPoint = sm.AttachmentPoint, AlignmentPoint = sm.AlignmentPoint, LineSpacing = sm.LineSpacing, LineSpacingStyle = sm.LineSpacingStyle,
                    DrawingDirection = sm.DrawingDirection, Normal = sm.Normal,
                };
            else if (s is Cad.Entities.TextEntity st)
                c = new Cad.Entities.TextEntity(st.Value)
                {
                    Height = st.Height, InsertPoint = st.InsertPoint, AlignmentPoint = st.AlignmentPoint, Rotation = st.Rotation, WidthFactor = st.WidthFactor,
                    ObliqueAngle = st.ObliqueAngle, HorizontalAlignment = st.HorizontalAlignment, VerticalAlignment = st.VerticalAlignment, Mirror = st.Mirror, Normal = st.Normal,
                };
            else
                try { c = (Cad.Entities.Entity)s.Clone(); } catch { return null; }
            if (s is Cad.Entities.MText || s is Cad.Entities.TextEntity)
            {
                c.Color = s.Color; c.LineWeight = s.LineWeight; c.Transparency = s.Transparency; c.IsInvisible = s.IsInvisible;
                // campo com o nome da folha (CTAB): o valor guardado no modelo é o do layout de origem
                if (NomeFolha != null && s.XDictionary != null && s.XDictionary.EntryNames.Contains("ACAD_FIELD") && c is Cad.Entities.MText cm && cm.Value.Trim() == "Model")
                    cm.Value = NomeFolha;
            }
            c.Layer = Layer(s.Layer);
            if (s.LineType != null && !s.LineType.Name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) && !s.LineType.Name.Equals("ByBlock", StringComparison.OrdinalIgnoreCase))
                c.LineType = Tipo(s.LineType);
            else if (s.LineType != null && d.LineTypes.TryGetValue(s.LineType.Name, out var lt)) c.LineType = lt;
            switch (c)
            {
                case Cad.Entities.TextEntity t: t.Style = Estilo(((Cad.Entities.TextEntity)s).Style) ?? t.Style; break;
                case Cad.Entities.MText m: m.Style = Estilo(((Cad.Entities.MText)s).Style) ?? m.Style; break;
                case Cad.Entities.Insert i:
                    // o bloco de uma inserção não se troca: cria-se outra inserção do bloco copiado
                    var si = (Cad.Entities.Insert)s;
                    var ni = new Cad.Entities.Insert(Bloco(si.Block))
                    {
                        InsertPoint = si.InsertPoint, Rotation = si.Rotation, XScale = si.XScale, YScale = si.YScale, ZScale = si.ZScale, Normal = si.Normal,
                        Layer = c.Layer, Color = si.Color, LineWeight = si.LineWeight, LineTypeScale = si.LineTypeScale,
                    };
                    foreach (var a in si.Attributes)
                    {
                        var na = (Cad.Entities.AttributeEntity)a.Clone();
                        na.Layer = Layer(a.Layer); na.Style = Estilo(a.Style) ?? na.Style;
                        ni.Attributes.Add(na);
                    }
                    return ni;
                case Cad.Entities.RasterImage r: r.Definition = Imagem(((Cad.Entities.RasterImage)s).Definition); break;
            }
            return c;
        }
    }
}
