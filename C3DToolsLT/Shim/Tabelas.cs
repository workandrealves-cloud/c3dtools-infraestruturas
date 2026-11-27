using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.Geometry;
using Cad = ACadSharp;

namespace Autodesk.AutoCAD.DatabaseServices
{
    public abstract class SymbolTableRecord : DBObject
    {
        public abstract string Name { get; set; }
        public bool IsDependent => Name.Contains('|');
    }

    public abstract class SymbolTable : DBObject, IEnumerable<ObjectId>, IEnumerable
    {
        internal abstract IEnumerable<Cad.CadObject> Entradas { get; }
        internal abstract Cad.CadObject Procurar(string nome);
        internal abstract Cad.CadObject Criar(SymbolTableRecord r);
        public bool Has(string nome) => Procurar(nome) != null;
        public bool Has(ObjectId id) => id.Obj != null && Entradas.Contains(id.Obj.CadObj);
        public ObjectId this[string nome] => Procurar(nome) is { } o ? Database.Envolver(o).ObjectId : throw new Autodesk.AutoCAD.Runtime.Exception(Autodesk.AutoCAD.Runtime.ErrorStatus.KeyNotFound, nome);
        public ObjectId Add(SymbolTableRecord r)
        {
            var o = Criar(r);
            r.Database = Database; Database.Registar(r, o);
            return r.ObjectId;
        }
        public IEnumerator<ObjectId> GetEnumerator() => Entradas.ToList().Select(o => Database.Envolver(o).ObjectId).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // ---------------------------------------------------------------- layers

    public class LayerViewportProperties
    {
        readonly LayerTableRecord l;
        internal LayerViewportProperties(LayerTableRecord x) { l = x; }
        public Color Color { get => l.SobreporCor ?? l.Color; set => l.SobreporCor = value; }
        public LineWeight LineWeight { get => l.SobreporLw ?? l.LineWeight; set => l.SobreporLw = value; }
        public bool IsFrozen { get; set; }
    }

    public class LayerTableRecord : SymbolTableRecord
    {
        Cad.Tables.Layer la;
        internal override Cad.CadObject CadObj => la;
        internal Cad.Tables.Layer Cad_ => la;
        internal LayerTableRecord(Cad.Tables.Layer x) { la = x; }
        public LayerTableRecord() { la = new Cad.Tables.Layer("_novo"); }

        /// Sobreposições por viewport. As folhas do LT são geradas por este programa, por isso a cor e a
        /// espessura de fundo aplicam-se à própria layer ao gravar (ver Exportar).
        internal Color SobreporCor; internal LineWeight? SobreporLw;

        public override string Name { get => la.Name; set => la.Name = value; }
        public Color Color { get => Color.DeCad(la.Color); set => la.Color = value.ParaCad(); }
        public LineWeight LineWeight { get => Conv.Lw(la.LineWeight); set => la.LineWeight = Conv.Lw(value); }
        public bool IsOff { get => !la.IsOn; set => la.IsOn = !value; }
        public bool IsFrozen
        {
            get => la.Flags.HasFlag(Cad.Tables.LayerFlags.Frozen);
            set { if (value) la.Flags |= Cad.Tables.LayerFlags.Frozen; else la.Flags &= ~Cad.Tables.LayerFlags.Frozen; }
        }
        public bool IsLocked { get => la.Flags.HasFlag(Cad.Tables.LayerFlags.Locked); set { } }
        public bool IsPlottable { get => la.PlotFlag; set => la.PlotFlag = value; }
        public ObjectId LinetypeObjectId
        {
            get => la.LineType == null ? ObjectId.Null : Database.Envolver(la.LineType).ObjectId;
            set { if (value.Obj is LinetypeTableRecord t) la.LineType = t.Cad_; }
        }
        public LayerViewportProperties GetViewportOverrides(ObjectId vp) => new(this);
        public void RemoveViewportOverrides(ObjectId vp) { }
    }

    public class LayerTable : SymbolTable
    {
        internal override IEnumerable<Cad.CadObject> Entradas => Database.Doc.Layers;
        internal override Cad.CadObject Procurar(string nome) => Database.Doc.Layers.TryGetValue(nome, out var l) ? l : null;
        internal override Cad.CadObject Criar(SymbolTableRecord r)
        {
            var w = (LayerTableRecord)r;
            Database.Doc.Layers.Add(w.Cad_);
            return w.Cad_;
        }
    }

    // ---------------------------------------------------------------- estilos de texto e tipos de linha

    public class TextStyleTableRecord : SymbolTableRecord
    {
        readonly Cad.Tables.TextStyle ts;
        internal override Cad.CadObject CadObj => ts;
        internal Cad.Tables.TextStyle Cad_ => ts;
        internal TextStyleTableRecord(Cad.Tables.TextStyle x) { ts = x; }
        public TextStyleTableRecord() { ts = new Cad.Tables.TextStyle("_novo"); }
        public override string Name { get => ts.Name; set => ts.Name = value; }
        public string FileName { get => ts.Filename; set => ts.Filename = value; }
        public double XScale { get => ts.Width; set => ts.Width = value; }
        public double TextSize { get => ts.Height; set => ts.Height = value; }
        public double ObliquingAngle { get => ts.ObliqueAngle; set => ts.ObliqueAngle = value; }
    }

    public class TextStyleTable : SymbolTable
    {
        internal override IEnumerable<Cad.CadObject> Entradas => Database.Doc.TextStyles;
        internal override Cad.CadObject Procurar(string nome) => Database.Doc.TextStyles.TryGetValue(nome, out var t) ? t : null;
        internal override Cad.CadObject Criar(SymbolTableRecord r) { var w = (TextStyleTableRecord)r; Database.Doc.TextStyles.Add(w.Cad_); return w.Cad_; }
    }

    public class LinetypeTableRecord : SymbolTableRecord
    {
        readonly Cad.Tables.LineType lt;
        internal override Cad.CadObject CadObj => lt;
        internal Cad.Tables.LineType Cad_ => lt;
        internal LinetypeTableRecord(Cad.Tables.LineType x) { lt = x; }
        public override string Name { get => lt.Name; set => lt.Name = value; }
        public double PatternLength => lt.PatternLength;
    }

    public class LinetypeTable : SymbolTable
    {
        internal override IEnumerable<Cad.CadObject> Entradas => Database.Doc.LineTypes;
        internal override Cad.CadObject Procurar(string nome) => Database.Doc.LineTypes.TryGetValue(nome, out var t) ? t : null;
        internal override Cad.CadObject Criar(SymbolTableRecord r) { var w = (LinetypeTableRecord)r; Database.Doc.LineTypes.Add(w.Cad_); return w.Cad_; }
    }

    // ---------------------------------------------------------------- blocos

    public class BlockTableRecord : SymbolTableRecord, IEnumerable<ObjectId>, IEnumerable
    {
        public const string ModelSpace = "*Model_Space", PaperSpace = "*Paper_Space";
        readonly Cad.Tables.BlockRecord b;
        internal override Cad.CadObject CadObj => b;
        internal Cad.Tables.BlockRecord Cad_ => b;
        internal BlockTableRecord(Cad.Tables.BlockRecord x) { b = x; }
        public BlockTableRecord() { b = new Cad.Tables.BlockRecord("_novo"); }

        public override string Name { get => b.Name; set => b.Name = value; }
        public bool IsLayout => b.Layout != null || b.Name.StartsWith("*Model_Space", StringComparison.OrdinalIgnoreCase) || b.Name.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase);
        public bool IsFromExternalReference => b.BlockEntity != null && (b.BlockEntity.Flags.HasFlag(Cad.Blocks.BlockTypeFlags.XRef) || b.BlockEntity.Flags.HasFlag(Cad.Blocks.BlockTypeFlags.XRefOverlay));
        public string PathName { get => b.BlockEntity?.XRefPath ?? ""; set { if (b.BlockEntity != null) b.BlockEntity.XRefPath = value; } }
        public bool IsResolved => System.IO.Path.IsPathRooted(PathName) && System.IO.File.Exists(PathName);
        public bool IsAnonymous => b.IsAnonymous;
        public bool HasAttributeDefinitions => b.HasAttributes;
        public ObjectId LayoutId => b.Layout == null ? ObjectId.Null : Database.Envolver(b.Layout).ObjectId;
        public Point3d Origin { get; set; }
        public ObjectId DrawOrderTableId => Database.Envolver(b.SortEntitiesTable ?? b.CreateSortEntitiesTable()).ObjectId;

        public ObjectId AppendEntity(Entity e)
        {
            e.Ligar(Database);
            b.Entities.Add(e.E);
            e.OwnerId = ObjectId;
            return e.ObjectId;
        }
        public IEnumerator<ObjectId> GetEnumerator() => b.Entities.ToList().Select(x => { var w = Database.Envolver(x); w.OwnerId = ObjectId; return w.ObjectId; }).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class BlockTable : SymbolTable
    {
        internal override IEnumerable<Cad.CadObject> Entradas => Database.Doc.BlockRecords;
        internal override Cad.CadObject Procurar(string nome) => Database.Doc.BlockRecords.TryGetValue(nome, out var t) ? t : null;
        internal override Cad.CadObject Criar(SymbolTableRecord r) { var w = (BlockTableRecord)r; Database.Doc.BlockRecords.Add(w.Cad_); return w.Cad_; }
    }

    // ---------------------------------------------------------------- layouts

    public class DBDictionaryEntry
    {
        public string Key { get; }
        public ObjectId Value { get; }
        internal DBDictionaryEntry(string k, ObjectId v) { Key = k; Value = v; }
        public string m_key => Key;
    }

    /// Dicionário de layouts.
    public class DBDictionary : DBObject, IEnumerable<DBDictionaryEntry>, IEnumerable
    {
        IEnumerable<Cad.Objects.Layout> Lays => Database.Doc.Layouts.Where(l => !l.Name.Equals("Model", StringComparison.OrdinalIgnoreCase) || true);
        public bool Contains(string nome) => Lays.Any(l => l.Name.Equals(nome, StringComparison.OrdinalIgnoreCase));
        public ObjectId GetAt(string nome) => Database.Envolver(Lays.First(l => l.Name.Equals(nome, StringComparison.OrdinalIgnoreCase))).ObjectId;
        public int Count => Lays.Count();
        public IEnumerator<DBDictionaryEntry> GetEnumerator() => Lays.ToList().Select(l => new DBDictionaryEntry(l.Name, Database.Envolver(l).ObjectId)).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public partial class Layout : DBObject
    {
        readonly Cad.Objects.Layout l;
        internal override Cad.CadObject CadObj => l;
        internal Cad.Objects.Layout Cad_ => l;
        internal Layout(Cad.Objects.Layout x) { l = x; }
        public string LayoutName { get => l.Name; set => l.Name = value; }
        public int TabOrder { get => l.TabOrder; set => l.TabOrder = value; }
        public bool ModelType => l.Name.Equals("Model", StringComparison.OrdinalIgnoreCase);
        public ObjectId BlockTableRecordId => Database.Envolver(l.AssociatedBlock).ObjectId;
        public ObjectIdCollection GetViewports() => new(l.Viewports.Select(v => Database.Envolver(v).ObjectId));
        public string CanonicalMediaName => l.PaperSize;
        public Point2d PlotPaperSize => new(l.PaperWidth, l.PaperHeight);
        public void Initialize() { }
    }

    public class LayoutManager
    {
        internal Database Db;
        public static LayoutManager Current => Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument.Database.Gestor;
        public string CurrentLayout { get; set; } = "Model";
        public ObjectId CreateLayout(string nome)
        {
            var l = new Cad.Objects.Layout(nome);
            Db.Doc.Layouts.Add(l);
            l.TabOrder = Db.Doc.Layouts.Count();
            return Db.Envolver(l).ObjectId;
        }
        public void DeleteLayout(string nome)
        {
            var l = Db.Doc.Layouts.FirstOrDefault(x => x.Name.Equals(nome, StringComparison.OrdinalIgnoreCase));
            if (l == null) throw new Autodesk.AutoCAD.Runtime.Exception(Autodesk.AutoCAD.Runtime.ErrorStatus.KeyNotFound, nome);
            // o bloco de espaço de papel do layout também sai: num DWG gravado pelo LT tem o nome do layout e, se ficasse,
            // recriar a folha com o mesmo nome dava "An item with the same key has already been added"
            var bloco = l.AssociatedBlock;
            Db.Doc.Layouts.Remove(l.Name);
            if (bloco != null && !bloco.Name.Equals("*Model_Space", StringComparison.OrdinalIgnoreCase) && !bloco.Name.Equals("*Paper_Space", StringComparison.OrdinalIgnoreCase))
                try { Db.Doc.BlockRecords.Remove(bloco.Name); } catch { }
        }
        public bool LayoutExists(string nome) => Db.Doc.Layouts.Any(x => x.Name.Equals(nome, StringComparison.OrdinalIgnoreCase));
        public ObjectId GetLayoutId(string nome) => Db.Envolver(Db.Doc.Layouts.First(x => x.Name.Equals(nome, StringComparison.OrdinalIgnoreCase))).ObjectId;
        public void RenameLayout(string a, string b) { var l = Db.Doc.Layouts.First(x => x.Name.Equals(a, StringComparison.OrdinalIgnoreCase)); l.Name = b; }
    }

    public partial class Database { LayoutManager gestor; internal LayoutManager Gestor => gestor ??= new LayoutManager { Db = this }; }

    // ---------------------------------------------------------------- impressão: papel e escala no próprio layout

    public enum PlotPaperUnit { Inches = 0, Millimeters = 1, Pixels = 2 }
    public enum PlotRotation { Degrees000 = 0, Degrees090 = 1, Degrees180 = 2, Degrees270 = 3 }
    public enum PlotType { Display = 0, Extents = 1, Limits = 2, View = 3, Window = 4, Layout = 5 }
    public enum StdScaleType { ScaleToFit = 0, StdScale1To1 = 16 }

    public class PlotSettingsValidator
    {
        public static PlotSettingsValidator Current { get; } = new();
        static Cad.Objects.Layout L(Layout lay) => lay.Cad_;
        public void RefreshLists(Layout lay) { }
        public void SetPlotConfigurationName(Layout lay, string dispositivo, string papel)
        {
            L(lay).SystemPrinterName = dispositivo;
            if (papel != null) SetCanonicalMediaName(lay, papel);
        }
        public IEnumerable GetCanonicalMediaNameList(Layout lay) => new[]
        {
            "ISO_full_bleed_A0_(1189.00_x_841.00_MM)", "ISO_full_bleed_A1_(841.00_x_594.00_MM)",
            "ISO_full_bleed_A2_(594.00_x_420.00_MM)", "ISO_full_bleed_A3_(420.00_x_297.00_MM)",
        };
        public void SetCanonicalMediaName(Layout lay, string papel)
        {
            var l = L(lay); l.PaperSize = papel;
            // "(841.00_x_594.00_MM)": o papel em mm, deitado
            var i = papel.LastIndexOf('('); var f = papel.LastIndexOf('_');
            if (i >= 0 && f > i)
            {
                var d = papel.Substring(i + 1, f - i - 1).Split("_x_");
                if (d.Length == 2 && double.TryParse(d[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && double.TryParse(d[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var h))
                { l.PaperWidth = Math.Min(w, h); l.PaperHeight = Math.Max(w, h); l.PaperRotation = Cad.Objects.PlotRotation.Degrees90; }
            }
            l.UnprintableMargin = new Cad.Objects.PaperMargin(0, 0, 0, 0);
        }
        public void SetPlotPaperUnits(Layout lay, PlotPaperUnit u) => L(lay).PaperUnits = u == PlotPaperUnit.Millimeters ? Cad.Objects.PlotPaperUnits.Millimeters : Cad.Objects.PlotPaperUnits.Inches;
        public void SetPlotRotation(Layout lay, PlotRotation r) { }
        public void SetPlotType(Layout lay, PlotType t) => L(lay).PlotType = Cad.Objects.PlotType.LayoutInformation;
        public void SetUseStandardScale(Layout lay, bool b) { if (b) L(lay).Flags |= Cad.Objects.PlotFlags.UseStandardScale; }
        public void SetStdScaleType(Layout lay, StdScaleType s) { var l = L(lay); l.NumeratorScale = 1; l.DenominatorScale = 1; l.StandardScale = 1; l.ScaledFit = (Cad.Objects.ScaledType)16; }
        public void SetCurrentStyleSheet(Layout lay, string ctb) => L(lay).StyleSheet = ctb;
        public void SetPlotCentered(Layout lay, bool b) { }
        public void SetPlotOrigin(Layout lay, Point2d p) { L(lay).PlotOriginX = p.X; L(lay).PlotOriginY = p.Y; }
        public void SetCustomPrintScale(Layout lay, object s) { }
        public void SetZoomToPaperOnUpdate(Layout lay, bool b) { }
    }
}

namespace Autodesk.AutoCAD.DatabaseServices
{
    /// Ordem de desenho (SORTENTS) de um bloco.
    public class DrawOrderTable : DBObject
    {
        readonly ACadSharp.Objects.SortEntitiesTable t;
        internal override ACadSharp.CadObject CadObj => t;
        internal DrawOrderTable(ACadSharp.Objects.SortEntitiesTable x) { t = x; }
        public void MoveToBottom(ObjectIdCollection ids)
        {
            for (int i = ids.Count - 1; i >= 0; i--) if (ids[i].Obj?.CadObj is ACadSharp.Entities.Entity e) t.MoveToBottom(e);
        }
        public void MoveToTop(ObjectIdCollection ids)
        {
            foreach (var id in ids) if (id.Obj?.CadObj is ACadSharp.Entities.Entity e) t.MoveToTop(e);
        }
    }
}
