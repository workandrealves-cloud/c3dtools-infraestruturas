using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.Runtime;
using Cad = ACadSharp;

// Base de dados com a forma da API do AutoCAD, por cima de um documento ACadSharp (CadDocument).
// Cada objeto embrulha o objeto ACadSharp correspondente; os objetos do Civil 3D (superfícies, eixos)
// existem só aqui, para o cálculo, e não são gravados.
namespace Autodesk.AutoCAD.DatabaseServices
{
    public enum OpenMode { ForRead, ForWrite, ForNotify }

    public struct ObjectId : IEquatable<ObjectId>
    {
        internal DBObject Obj;
        internal ObjectId(DBObject o) { Obj = o; }
        public static ObjectId Null => default;
        public bool IsNull => Obj == null;
        public bool IsErased => Obj?.IsErased ?? true;
        public bool IsValid => Obj != null && !Obj.IsErased;
        public RXClass ObjectClass => Obj == null ? null : RXClass.De(Obj.GetType());
        public Database Database => Obj?.Database;
        public bool Equals(ObjectId o) => ReferenceEquals(Obj, o.Obj);
        public override bool Equals(object o) => o is ObjectId i && Equals(i);
        public override int GetHashCode() => Obj == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Obj);
        public static bool operator ==(ObjectId a, ObjectId b) => a.Equals(b);
        public static bool operator !=(ObjectId a, ObjectId b) => !a.Equals(b);
        public DBObject GetObject(OpenMode m) => Obj;
        public override string ToString() => Obj == null ? "(null)" : Obj.GetType().Name;
    }

    public class ObjectIdCollection : List<ObjectId>
    {
        public ObjectIdCollection() { }
        public ObjectIdCollection(IEnumerable<ObjectId> ids) : base(ids) { }
        public ObjectIdCollection(ObjectId[] ids) : base(ids) { }
    }

    public class DBObject : IDisposable
    {
        public Database Database { get; internal set; }
        public ObjectId ObjectId => new(this);
        public ObjectId Id => ObjectId;
        public bool IsErased { get; internal set; }
        public ObjectId OwnerId { get; internal set; }
        public bool IsWriteEnabled => true;
        internal virtual Cad.CadObject CadObj => null;
        public void UpgradeOpen() { }
        public void DowngradeOpen() { }
        public virtual void Erase() { IsErased = true; Database?.Apagar(this); }
        public void Erase(bool apagar) { if (apagar) Erase(); }
        public void Dispose() { }
        /// Chamado quando o objeto entra na base de dados (resolve layers, estilos, tipos de linha).
        internal virtual void Ligar(Database db) { Database = db; }
    }

    public class Transaction : IDisposable
    {
        readonly Database db;
        internal Transaction(Database d) { db = d; }
        public DBObject GetObject(ObjectId id, OpenMode m) => id.Obj ?? throw new Autodesk.AutoCAD.Runtime.Exception(ErrorStatus.NullObjectId, "ObjectId nulo");
        public DBObject GetObject(ObjectId id, OpenMode m, bool apagados) => GetObject(id, m);
        public DBObject GetObject(ObjectId id, OpenMode m, bool apagados, bool bloqueadas) => GetObject(id, m);
        public void AddNewlyCreatedDBObject(DBObject o, bool add) { if (o.Database == null) o.Ligar(db); }
        public void Commit() { }
        public void Abort() { }
        public void Dispose() { }
        public TransactionManager TransactionManager => db.TransactionManager;
    }

    public class TransactionManager
    {
        readonly Database db;
        internal TransactionManager(Database d) { db = d; }
        public Transaction StartTransaction() => new(db);
        public Transaction StartOpenCloseTransaction() => new(db);
        public Transaction TopTransaction => new(db);
        public DBObject GetObject(ObjectId id, OpenMode m, bool a, bool b) => id.Obj;
    }

    public partial class Database : IDisposable
    {
        public Cad.CadDocument Doc { get; private set; }
        public string Filename { get; internal set; } = "";
        public TransactionManager TransactionManager { get; }
        readonly Dictionary<Cad.CadObject, DBObject> mapa = new(ReferenceEqualityComparer.Instance);

        internal BlockTable tabelaBlocos; internal LayerTable tabelaLayers; internal TextStyleTable tabelaEstilos;
        internal LinetypeTable tabelaTipos; internal DBDictionary dicLayouts;

        /// Objetos do Civil 3D (superfícies e eixos) criados nesta sessão.
        public readonly List<DBObject> Civil = new();

        public Database(bool construirDefeito, bool semDocumento) : this(new Cad.CadDocument()) { }

        public Database(Cad.CadDocument doc)
        {
            Doc = doc;
            TransactionManager = new TransactionManager(this);
            tabelaBlocos = new BlockTable { Database = this };
            tabelaLayers = new LayerTable { Database = this };
            tabelaEstilos = new TextStyleTable { Database = this };
            tabelaTipos = new LinetypeTable { Database = this };
            dicLayouts = new DBDictionary { Database = this };
        }

        public ObjectId BlockTableId => tabelaBlocos.ObjectId;
        public ObjectId LayerTableId => tabelaLayers.ObjectId;
        public ObjectId TextStyleTableId => tabelaEstilos.ObjectId;
        public ObjectId LinetypeTableId => tabelaTipos.ObjectId;
        public ObjectId LayoutDictionaryId => dicLayouts.ObjectId;
        public ObjectId CurrentSpaceId => SymbolUtilityServices.GetBlockModelSpaceId(this);
        public ObjectId Clayer { get => Envolver(Doc.Layers["0"]).ObjectId; set { } }
        public double Ltscale { get; set; } = 1;
        public double Insunits { get; set; }

        /// Embrulho (único) de um objeto ACadSharp.
        public DBObject Envolver(Cad.CadObject o)
        {
            if (o == null) return null;
            if (mapa.TryGetValue(o, out var w)) return w;
            w = o switch
            {
                Cad.Entities.Line l => new Line(l),
                Cad.Entities.Arc a => new Arc(a),
                Cad.Entities.Circle c => new Circle(c),
                Cad.Entities.LwPolyline p => new Polyline(p),
                Cad.Entities.TextEntity t => new DBText(t),
                Cad.Entities.MText m => new MText(m),
                Cad.Entities.Point p => new DBPoint(p),
                Cad.Entities.Insert i => new BlockReference(i),
                Cad.Entities.Viewport v => new Viewport(v),
                Cad.Entities.Hatch h => new Hatch(h),
                Cad.Entities.Solid s => new Solid(s),
                Cad.Entities.Polyline2D p2 => new Polyline2d(p2),
                Cad.Entities.Polyline3D p3 => new Polyline3d(p3),
                Cad.Entities.RasterImage ri => new RasterImage(ri),
                Cad.Entities.Entity e => new EntidadeGenerica(e),
                Cad.Tables.Layer la => new LayerTableRecord(la),
                Cad.Tables.BlockRecord b => new BlockTableRecord(b),
                Cad.Tables.TextStyle ts => new TextStyleTableRecord(ts),
                Cad.Tables.LineType lt => new LinetypeTableRecord(lt),
                Cad.Objects.Layout lay => new Layout(lay),
                Cad.Objects.ImageDefinition idf => new RasterImageDef(idf),
                Cad.Objects.SortEntitiesTable st => new DrawOrderTable(st),
                _ => new DBObjectGenerico(o),
            };
            w.Database = this;
            mapa[o] = w;
            return w;
        }

        internal void Registar(DBObject w, Cad.CadObject o) { if (o != null) mapa[o] = w; }

        internal void Apagar(DBObject o)
        {
            switch (o.CadObj)
            {
                case Cad.Entities.Entity e when e.Owner is Cad.Tables.BlockRecord br: br.Entities.Remove(e); break;
                case Cad.Objects.Layout l: try { Doc.Layouts.Remove(l.Name); } catch { } break;
            }
            Civil.Remove(o);
        }

        // ---------- tabelas: entradas por nome, criadas quando faltam ----------

        internal Cad.Tables.Layer LayerPorNome(string nome)
        {
            if (string.IsNullOrEmpty(nome)) nome = "0";
            if (Doc.Layers.TryGetValue(nome, out var l)) return l;
            l = new Cad.Tables.Layer(nome);
            Doc.Layers.Add(l);
            return l;
        }

        internal Cad.Tables.LineType TipoPorNome(string nome)
        {
            if (string.IsNullOrEmpty(nome)) return null;
            return Doc.LineTypes.TryGetValue(nome, out var t) ? t : null;
        }

        public void LoadLineTypeFile(string nome, string ficheiro)
        {
            if (Doc.LineTypes.Contains(nome)) return;
            // definições do acadiso.lin (mm) para os tipos usados pelo plugin
            var t = new Cad.Tables.LineType(nome) { Description = nome };
            var seg = nome.ToUpperInvariant() switch
            {
                "DASHED" => new[] { 12.7, -6.35 },
                "HIDDEN" => new[] { 6.35, -3.175 },
                "CENTER" => new[] { 31.75, -6.35, 6.35, -6.35 },
                "DASHDOT" => new[] { 12.7, -6.35, 0, -6.35 },
                _ => new[] { 12.7, -6.35 },
            };
            foreach (var s in seg) t.AddSegment(new Cad.Tables.LineType.Segment { Length = s });
            Doc.LineTypes.Add(t);
        }

        public void SaveAs(string caminho, DwgVersion v) => Exportar.Gravar(this, caminho);
        public void Dispose() { }
    }

    public enum DwgVersion { Current, AC1032, AC1027, AC1024 }
    public enum FileOpenMode { OpenForReadAndAllShare, OpenForReadAndWriteNoShare, OpenForReadAndReadShare }
    public enum DuplicateRecordCloning { Ignore, Replace, MangleName }

    public class DBObjectGenerico : DBObject
    {
        readonly Cad.CadObject o;
        internal DBObjectGenerico(Cad.CadObject c) { o = c; }
        internal override Cad.CadObject CadObj => o;
    }

    public static class SymbolUtilityServices
    {
        public static ObjectId GetBlockModelSpaceId(Database db) => db.Envolver(db.Doc.ModelSpace).ObjectId;
        public static ObjectId GetBlockPaperSpaceId(Database db) => db.Envolver(db.Doc.PaperSpace).ObjectId;
        public static string RepairSymbolName(string s, bool v) => s;
        public static bool IsBlockModelSpaceName(string s) => s.Equals("*Model_Space", StringComparison.OrdinalIgnoreCase);
    }
}

namespace Autodesk.AutoCAD.Runtime
{
    public enum ErrorStatus { OK, NullObjectId, InvalidInput, NotApplicable, KeyNotFound, DuplicateKey, WasErased }

    public class Exception : System.Exception
    {
        public ErrorStatus ErrorStatus { get; }
        public Exception(ErrorStatus s, string m = null) : base(m ?? s.ToString()) { ErrorStatus = s; }
    }

    /// Classe de execução (equivalente simplificado ao RXClass do AutoCAD).
    public class RXClass
    {
        public Type Tipo { get; }
        public string Name => Tipo.Name;
        public string DxfName { get; }
        RXClass(Type t, string dxf) { Tipo = t; DxfName = dxf; }
        static readonly Dictionary<Type, RXClass> cache = new();
        internal static RXClass De(Type t)
        {
            if (cache.TryGetValue(t, out var c)) return c;
            string dxf = t.Name switch
            {
                "Line" => "LINE", "Arc" => "ARC", "Circle" => "CIRCLE", "Polyline" => "LWPOLYLINE", "DBText" => "TEXT", "MText" => "MTEXT",
                "DBPoint" => "POINT", "BlockReference" => "INSERT", "Viewport" => "VIEWPORT", "Hatch" => "HATCH", "Solid" => "SOLID",
                "Polyline2d" => "POLYLINE", "Polyline3d" => "POLYLINE", "RasterImage" => "IMAGE", _ => t.Name.ToUpperInvariant(),
            };
            return cache[t] = new RXClass(t, dxf);
        }
        public bool IsDerivedFrom(RXClass o) => o != null && o.Tipo.IsAssignableFrom(Tipo);
    }

    public static class RXObject
    {
        public static RXClass GetClass(Type t) => RXClass.De(t);
    }

    [AttributeUsage(AttributeTargets.Method)]
    public class CommandMethodAttribute : Attribute
    {
        public string GlobalName { get; }
        public CommandMethodAttribute(string nome) { GlobalName = nome; }
        public CommandMethodAttribute(string nome, CommandFlags f) { GlobalName = nome; }
    }

    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public class CommandClassAttribute : Attribute { public CommandClassAttribute(Type t) { } }

    [Flags] public enum CommandFlags { Modal = 0, Session = 1, UsePickSet = 2 }
}
