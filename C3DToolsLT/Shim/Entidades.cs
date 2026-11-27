using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.Geometry;
using Cad = ACadSharp;
using CSMath;

namespace Autodesk.AutoCAD.Colors
{
    public enum ColorMethod { ByBlock = 193, ByLayer = 192, ByColor = 194, ByAci = 195, ByPen = 196, Foreground = 197, None = 200 }

    public class Color
    {
        public ColorMethod ColorMethod { get; private set; }
        public short ColorIndex { get; private set; }
        public bool IsByLayer => ColorMethod == ColorMethod.ByLayer;
        public bool IsByBlock => ColorMethod == ColorMethod.ByBlock;
        public bool IsByAci => ColorMethod == ColorMethod.ByAci;
        public static Color FromColorIndex(ColorMethod m, short i) => new() { ColorMethod = m, ColorIndex = m == ColorMethod.ByLayer ? (short)256 : m == ColorMethod.ByBlock ? (short)0 : i };
        public static Color FromRgb(byte r, byte g, byte b) => FromColorIndex(ColorMethod.ByAci, Cad.Color.ApproxIndex(r, g, b));

        internal Cad.Color ParaCad() => ColorMethod switch
        {
            ColorMethod.ByLayer => Cad.Color.ByLayer,
            ColorMethod.ByBlock => Cad.Color.ByBlock,
            _ => new Cad.Color(ColorIndex),
        };
        internal static Color DeCad(Cad.Color c) =>
            c.IsByLayer ? FromColorIndex(ColorMethod.ByLayer, 256) : c.IsByBlock ? FromColorIndex(ColorMethod.ByBlock, 0)
            : FromColorIndex(ColorMethod.ByAci, c.IsTrueColor ? c.GetApproxIndex() : c.Index);
    }
}

namespace Autodesk.AutoCAD.DatabaseServices
{
    public enum LineWeight
    {
        ByLayer = -1, ByBlock = -2, ByLineWeightDefault = -3,
        LineWeight000 = 0, LineWeight005 = 5, LineWeight009 = 9, LineWeight013 = 13, LineWeight015 = 15, LineWeight018 = 18,
        LineWeight020 = 20, LineWeight025 = 25, LineWeight030 = 30, LineWeight035 = 35, LineWeight040 = 40, LineWeight050 = 50,
        LineWeight053 = 53, LineWeight060 = 60, LineWeight070 = 70, LineWeight080 = 80, LineWeight090 = 90, LineWeight100 = 100,
        LineWeight106 = 106, LineWeight120 = 120, LineWeight140 = 140, LineWeight158 = 158, LineWeight200 = 200, LineWeight211 = 211,
    }

    public enum AttachmentPoint
    {
        TopLeft = 1, TopCenter = 2, TopRight = 3, MiddleLeft = 4, MiddleCenter = 5, MiddleRight = 6,
        BottomLeft = 7, BottomCenter = 8, BottomRight = 9, BaseLeft = 10, BaseCenter = 11, BaseRight = 12,
        BaseAlign = 13, BottomAlign = 14, MiddleAlign = 15, TopAlign = 16, BaseFit = 17, BottomFit = 18, MiddleFit = 19, TopFit = 20, BaseMid = 21,
    }

    public enum TextHorizontalMode { TextLeft = 0, TextCenter = 1, TextRight = 2, TextAlign = 3, TextMid = 4, TextFit = 5 }
    public enum TextVerticalMode { TextBase = 0, TextBottom = 1, TextVerticalMid = 2, TextTop = 3 }
    public enum HatchPatternType { UserDefined = 0, PreDefined = 1, CustomDefined = 2 }
    [Flags] public enum HatchLoopTypes { Default = 0, External = 1, Polyline = 2, Derived = 4, Textbox = 8, Outermost = 16 }

    internal static class Conv
    {
        public static XYZ P(Point3d p) => new(p.X, p.Y, p.Z);
        public static Point3d P(XYZ p) => new(p.X, p.Y, p.Z);
        public static XY P2(Point2d p) => new(p.X, p.Y);
        public static Point2d P2(XY p) => new(p.X, p.Y);
        public static XYZ V(Vector3d v) => new(v.X, v.Y, v.Z);
        public static Vector3d V(XYZ v) => new(v.X, v.Y, v.Z);

        public static Cad.LineWeightType Lw(LineWeight lw) => lw switch
        {
            LineWeight.ByLayer => Cad.LineWeightType.ByLayer,
            LineWeight.ByBlock => Cad.LineWeightType.ByBlock,
            LineWeight.ByLineWeightDefault => Cad.LineWeightType.Default,
            _ => Enum.TryParse<Cad.LineWeightType>("W" + (int)lw, out var t) ? t : Cad.LineWeightType.Default,
        };
        public static LineWeight Lw(Cad.LineWeightType t) => t switch
        {
            Cad.LineWeightType.ByLayer => LineWeight.ByLayer,
            Cad.LineWeightType.ByBlock => LineWeight.ByBlock,
            Cad.LineWeightType.Default => LineWeight.ByLineWeightDefault,
            _ => int.TryParse(t.ToString().TrimStart('W'), out var n) && Enum.IsDefined(typeof(LineWeight), n) ? (LineWeight)n : LineWeight.ByLineWeightDefault,
        };
    }

    /// Entidade gráfica: layer, cor, espessura e tipo de linha guardados no objeto ACadSharp.
    public abstract class Entity : DBObject
    {
        internal abstract Cad.Entities.Entity E { get; }
        internal override Cad.CadObject CadObj => E;
        string layerPendente = "0", tipoPendente;

        protected Entity() { }

        internal override void Ligar(Database db)
        {
            base.Ligar(db);
            db.Registar(this, E);
            E.Layer = db.LayerPorNome(layerPendente);
            if (tipoPendente != null) { var t = db.TipoPorNome(tipoPendente); if (t != null) E.LineType = t; }
            DepoisDeLigar(db);
        }
        internal virtual void DepoisDeLigar(Database db) { }

        public string Layer
        {
            get => E.Layer?.Name ?? layerPendente;
            set { layerPendente = value; if (Database != null) E.Layer = Database.LayerPorNome(value); }
        }
        public ObjectId LayerId
        {
            get => Database == null ? ObjectId.Null : Database.Envolver(Database.LayerPorNome(Layer)).ObjectId;
            set { if (value.Obj is LayerTableRecord l) Layer = l.Name; }
        }
        public Color Color { get => Color.DeCad(E.Color); set => E.Color = value.ParaCad(); }
        public int ColorIndex { get => E.Color.Index; set => E.Color = new Cad.Color((short)value); }
        public LineWeight LineWeight { get => Conv.Lw(E.LineWeight); set => E.LineWeight = Conv.Lw(value); }
        public string Linetype
        {
            get => E.LineType?.Name ?? tipoPendente ?? "ByLayer";
            set { tipoPendente = value; if (Database != null) { var t = Database.TipoPorNome(value); if (t != null) E.LineType = t; } }
        }
        public ObjectId LinetypeId
        {
            get => Database == null || E.LineType == null ? ObjectId.Null : Database.Envolver(E.LineType).ObjectId;
            set { if (value.Obj is LinetypeTableRecord t) Linetype = t.Name; }
        }
        public double LinetypeScale { get => E.LineTypeScale; set => E.LineTypeScale = value; }
        public bool Visible { get => !E.IsInvisible; set => E.IsInvisible = !value; }
        public void SetDatabaseDefaults() { }
        public void SetDatabaseDefaults(Database db) { }

        public virtual Extents3d GeometricExtents
        {
            get
            {
                var b = E.GetBoundingBox();
                if (double.IsNaN(b.Min.X) || double.IsInfinity(b.Min.X)) throw new Autodesk.AutoCAD.Runtime.Exception(Autodesk.AutoCAD.Runtime.ErrorStatus.InvalidInput, "sem extensão");
                return new Extents3d(Conv.P(b.Min), Conv.P(b.Max));
            }
        }

        /// Só transformações de semelhança no plano (escala uniforme, rotação, translação).
        public virtual void TransformBy(Matrix3d m) => throw new NotSupportedException($"TransformBy em {GetType().Name}");
    }

    public class EntidadeGenerica : Entity
    {
        readonly Cad.Entities.Entity e;
        internal EntidadeGenerica(Cad.Entities.Entity x) { e = x; }
        internal override Cad.Entities.Entity E => e;
    }

    public abstract class Curve : Entity
    {
        public virtual Point3d StartPoint { get; set; }
        public virtual Point3d EndPoint { get; set; }
    }

    public class Line : Curve
    {
        readonly Cad.Entities.Line l;
        internal override Cad.Entities.Entity E => l;
        internal Line(Cad.Entities.Line x) { l = x; }
        public Line() { l = new Cad.Entities.Line(); }
        public Line(Point3d a, Point3d b) { l = new Cad.Entities.Line(Conv.P(a), Conv.P(b)); }
        public override Point3d StartPoint { get => Conv.P(l.StartPoint); set => l.StartPoint = Conv.P(value); }
        public override Point3d EndPoint { get => Conv.P(l.EndPoint); set => l.EndPoint = Conv.P(value); }
        public double Length => StartPoint.DistanceTo(EndPoint);
        public double Angle { get { double a = Math.Atan2(EndPoint.Y - StartPoint.Y, EndPoint.X - StartPoint.X); return a < 0 ? a + 2 * Math.PI : a; } }
        public override void TransformBy(Matrix3d m) { StartPoint = m.Aplicar(StartPoint); EndPoint = m.Aplicar(EndPoint); }
    }

    public class Circle : Curve
    {
        readonly Cad.Entities.Circle c;
        internal override Cad.Entities.Entity E => c;
        internal Circle(Cad.Entities.Circle x) { c = x; }
        public Circle() { c = new Cad.Entities.Circle(); }
        public Circle(Point3d centro, Vector3d normal, double raio) { c = new Cad.Entities.Circle { Center = Conv.P(centro), Radius = raio }; }
        public Point3d Center { get => Conv.P(c.Center); set => c.Center = Conv.P(value); }
        public double Radius { get => c.Radius; set => c.Radius = value; }
        public double Diameter => 2 * c.Radius;
        public override void TransformBy(Matrix3d m) { Center = m.Aplicar(Center); Radius *= m.EscalaMedia; }
    }

    public class Arc : Curve
    {
        readonly Cad.Entities.Arc a;
        internal override Cad.Entities.Entity E => a;
        internal Arc(Cad.Entities.Arc x) { a = x; }
        public Arc() { a = new Cad.Entities.Arc(); }
        public Arc(Point3d centro, double raio, double ang0, double ang1) { a = new Cad.Entities.Arc { Center = Conv.P(centro), Radius = raio, StartAngle = ang0, EndAngle = ang1 }; }
        public Arc(Point3d centro, Vector3d normal, double raio, double ang0, double ang1) : this(centro, raio, ang0, ang1) { }
        public Point3d Center { get => Conv.P(a.Center); set => a.Center = Conv.P(value); }
        public double Radius { get => a.Radius; set => a.Radius = value; }
        public double StartAngle { get => a.StartAngle; set => a.StartAngle = value; }
        public double EndAngle { get => a.EndAngle; set => a.EndAngle = value; }
        public override Point3d StartPoint { get => Center + new Vector3d(Math.Cos(StartAngle), Math.Sin(StartAngle), 0) * Radius; set { } }
        public override Point3d EndPoint { get => Center + new Vector3d(Math.Cos(EndAngle), Math.Sin(EndAngle), 0) * Radius; set { } }
        public override void TransformBy(Matrix3d m) { double r = m.Rotacao; Center = m.Aplicar(Center); Radius *= m.EscalaMedia; StartAngle += r; EndAngle += r; }
    }

    public class Polyline : Curve
    {
        readonly Cad.Entities.LwPolyline p;
        internal override Cad.Entities.Entity E => p;
        internal Polyline(Cad.Entities.LwPolyline x) { p = x; }
        public Polyline() { p = new Cad.Entities.LwPolyline(); }
        public Polyline(int n) : this() { }
        internal Cad.Entities.LwPolyline Cad_ => p;

        public int NumberOfVertices => p.Vertices.Count;
        public bool Closed { get => p.IsClosed; set => p.IsClosed = value; }
        public bool Plinegen { get; set; }
        public double Elevation { get => p.Elevation; set => p.Elevation = value; }
        public double ConstantWidth
        {
            get => p.ConstantWidth;
            set { p.ConstantWidth = value; foreach (var v in p.Vertices) { v.StartWidth = value; v.EndWidth = value; } }
        }
        public void AddVertexAt(int i, Point2d pt, double bulge, double sw, double ew)
            => p.Vertices.Insert(Math.Min(i, p.Vertices.Count), new Cad.Entities.LwPolyline.Vertex(Conv.P2(pt)) { Bulge = bulge, StartWidth = sw, EndWidth = ew });
        public void RemoveVertexAt(int i) => p.Vertices.RemoveAt(i);
        public Point2d GetPoint2dAt(int i) => Conv.P2(p.Vertices[i].Location);
        public Point3d GetPoint3dAt(int i) { var l = p.Vertices[i].Location; return new(l.X, l.Y, p.Elevation); }
        public void SetPointAt(int i, Point2d pt) => p.Vertices[i].Location = Conv.P2(pt);
        public double GetBulgeAt(int i) => p.Vertices[i].Bulge;
        public void SetBulgeAt(int i, double b) => p.Vertices[i].Bulge = b;
        // como no AutoCAD: numa polilinha de largura constante, cada vértice devolve essa largura
        public double GetStartWidthAt(int i) => p.Vertices[i].StartWidth > 0 ? p.Vertices[i].StartWidth : p.ConstantWidth;
        public double GetEndWidthAt(int i) => p.Vertices[i].EndWidth > 0 ? p.Vertices[i].EndWidth : p.ConstantWidth;
        public void SetStartWidthAt(int i, double w) => p.Vertices[i].StartWidth = w;
        public void SetEndWidthAt(int i, double w) => p.Vertices[i].EndWidth = w;
        public override Point3d StartPoint { get => GetPoint3dAt(0); set { } }
        public override Point3d EndPoint { get => GetPoint3dAt(NumberOfVertices - 1); set { } }

        /// Comprimento com arcos (bulge = tan(θ/4)).
        public double Length
        {
            get
            {
                double s = 0; int n = NumberOfVertices, m = Closed ? n : n - 1;
                for (int i = 0; i < m; i++)
                {
                    var a = GetPoint2dAt(i); var b = GetPoint2dAt((i + 1) % n); double c = a.GetDistanceTo(b), bu = GetBulgeAt(i);
                    if (Math.Abs(bu) < 1e-12) s += c;
                    else { double th = 4 * Math.Atan(Math.Abs(bu)); s += c / 2 / Math.Sin(th / 2) * th; }
                }
                return s;
            }
        }
        public override void TransformBy(Matrix3d m)
        {
            foreach (var v in p.Vertices) { var q = m.Aplicar(new Point3d(v.Location.X, v.Location.Y, 0)); v.Location = new XY(q.X, q.Y); v.StartWidth *= m.EscalaMedia; v.EndWidth *= m.EscalaMedia; }
            p.ConstantWidth *= m.EscalaMedia;
        }
    }

    public class Polyline2d : Curve
    {
        readonly Cad.Entities.Polyline2D p; internal override Cad.Entities.Entity E => p;
        internal Polyline2d(Cad.Entities.Polyline2D x) { p = x; }
        public bool Closed => p.IsClosed;
        /// Vértices (sem os de controlo das splines) com o bulge.
        internal IEnumerable<(Point2d p, double b)> Vertices => p.Vertices
            .Where(v => !v.Flags.HasFlag(Cad.Entities.VertexFlags.SplineFrameControlPoint))
            .Select(v => (new Point2d(v.Location.X, v.Location.Y), v.Bulge));
    }

    public class Polyline3d : Curve
    {
        readonly Cad.Entities.Polyline3D p; internal override Cad.Entities.Entity E => p;
        internal Polyline3d(Cad.Entities.Polyline3D x) { p = x; }
        public bool Closed => p.IsClosed;
        internal IEnumerable<(Point2d p, double b)> Vertices => p.Vertices
            .Where(v => !v.Flags.HasFlag(Cad.Entities.VertexFlags.SplineFrameControlPoint))
            .Select(v => (new Point2d(v.Location.X, v.Location.Y), 0.0));
    }

    public class DBPoint : Entity
    {
        readonly Cad.Entities.Point p;
        internal override Cad.Entities.Entity E => p;
        internal DBPoint(Cad.Entities.Point x) { p = x; }
        public DBPoint() { p = new Cad.Entities.Point(); }
        public DBPoint(Point3d pt) { p = new Cad.Entities.Point(Conv.P(pt)); }
        public Point3d Position { get => Conv.P(p.Location); set => p.Location = Conv.P(value); }
        public override void TransformBy(Matrix3d m) => Position = m.Aplicar(Position);
    }

    public class Solid : Entity
    {
        readonly Cad.Entities.Solid s;
        internal override Cad.Entities.Entity E => s;
        internal Solid(Cad.Entities.Solid x) { s = x; }
        public Solid(Point3d a, Point3d b, Point3d c) { s = new Cad.Entities.Solid(Conv.P(a), Conv.P(b), Conv.P(c), Conv.P(c)); }
        public Solid(Point3d a, Point3d b, Point3d c, Point3d d) { s = new Cad.Entities.Solid(Conv.P(a), Conv.P(b), Conv.P(c), Conv.P(d)); }
        public override void TransformBy(Matrix3d m)
        {
            s.FirstCorner = Conv.P(m.Aplicar(Conv.P(s.FirstCorner))); s.SecondCorner = Conv.P(m.Aplicar(Conv.P(s.SecondCorner)));
            s.ThirdCorner = Conv.P(m.Aplicar(Conv.P(s.ThirdCorner))); s.FourthCorner = Conv.P(m.Aplicar(Conv.P(s.FourthCorner)));
        }
    }

    /// Texto de uma linha. A posição de inserção dos textos justificados é estimada (o AutoCAD/LT recalcula-a ao abrir).
    public class DBText : Entity
    {
        readonly Cad.Entities.TextEntity t;
        internal override Cad.Entities.Entity E => t;
        internal DBText(Cad.Entities.TextEntity x) { t = x; }
        public DBText() { t = new Cad.Entities.TextEntity(""); }
        ObjectId estilo;

        public string TextString { get => t.Value; set => t.Value = value ?? ""; }
        public double Height { get => t.Height; set => t.Height = value; }
        public double Rotation { get => t.Rotation; set => t.Rotation = value; }
        public double Oblique { get => t.ObliqueAngle; set => t.ObliqueAngle = value; }
        public double WidthFactor { get => t.WidthFactor; set => t.WidthFactor = value; }
        public Point3d Position { get => Conv.P(t.InsertPoint); set => t.InsertPoint = Conv.P(value); }
        public Point3d AlignmentPoint { get => Conv.P(t.AlignmentPoint); set => t.AlignmentPoint = Conv.P(value); }
        public ObjectId TextStyleId
        {
            get => estilo;
            set { estilo = value; if (value.Obj is TextStyleTableRecord r) { t.Style = r.Cad_; if (r.XScale > 0) t.WidthFactor = r.XScale; } }
        }
        public TextHorizontalMode HorizontalMode
        {
            get => (TextHorizontalMode)(int)t.HorizontalAlignment;
            set => t.HorizontalAlignment = (Cad.Entities.TextHorizontalAlignment)(int)value;
        }
        public TextVerticalMode VerticalMode
        {
            get => (TextVerticalMode)(int)t.VerticalAlignment;
            set => t.VerticalAlignment = (Cad.Entities.TextVerticalAlignmentType)(int)value;
        }
        public AttachmentPoint Justify
        {
            get => AttachmentPoint.BaseLeft;
            set
            {
                var (h, v) = value switch
                {
                    AttachmentPoint.TopLeft => (0, 3), AttachmentPoint.TopCenter => (1, 3), AttachmentPoint.TopRight => (2, 3),
                    AttachmentPoint.MiddleLeft => (0, 2), AttachmentPoint.MiddleCenter => (1, 2), AttachmentPoint.MiddleRight => (2, 2),
                    AttachmentPoint.BottomLeft => (0, 1), AttachmentPoint.BottomCenter => (1, 1), AttachmentPoint.BottomRight => (2, 1),
                    AttachmentPoint.BaseCenter => (1, 0), AttachmentPoint.BaseRight => (2, 0), AttachmentPoint.BaseMid => (4, 0),
                    _ => (0, 0),
                };
                t.HorizontalAlignment = (Cad.Entities.TextHorizontalAlignment)h;
                t.VerticalAlignment = (Cad.Entities.TextVerticalAlignmentType)v;
            }
        }

        internal double LarguraEstimada => (TextString?.Length ?? 0) * Height * 0.62 * (t.WidthFactor > 0 ? t.WidthFactor : 1);

        /// Calcula o ponto de inserção (canto inferior esquerdo da linha de base) a partir do de alinhamento.
        public void AdjustAlignment(Database db)
        {
            int h = (int)t.HorizontalAlignment, v = (int)t.VerticalAlignment;
            if (h == 0 && v == 0) return;
            double w = LarguraEstimada, dx = h switch { 1 or 4 => -w / 2, 2 => -w, _ => 0 };
            double dy = v switch { 1 => 0.2 * Height, 2 => -Height / 2, 3 => -Height, _ => 0 };
            if (h == 4 && v == 0) dy = -Height / 2;
            double c = Math.Cos(Rotation), s = Math.Sin(Rotation);
            var a = AlignmentPoint;
            Position = new Point3d(a.X + dx * c - dy * s, a.Y + dx * s + dy * c, a.Z);
        }

        public override Extents3d GeometricExtents
        {
            get
            {
                var p = Position; double w = LarguraEstimada, c = Math.Cos(Rotation), s = Math.Sin(Rotation);
                var ext = new Extents3d(p, p);
                foreach (var (x, y) in new[] { (w, 0.0), (w, Height), (0.0, Height), (0.0, -0.2 * Height) }) ext.AddPoint(new Point3d(p.X + x * c - y * s, p.Y + x * s + y * c, p.Z));
                return ext;
            }
        }
        public override void TransformBy(Matrix3d m)
        {
            Position = m.Aplicar(Position); AlignmentPoint = m.Aplicar(AlignmentPoint);
            Height *= m.EscalaMedia; Rotation += m.Rotacao;
        }
    }

    /// Texto de várias linhas.
    public class MText : Entity
    {
        readonly Cad.Entities.MText t;
        internal override Cad.Entities.Entity E => t;
        internal MText(Cad.Entities.MText x) { t = x; }
        public MText() { t = new Cad.Entities.MText(""); }
        ObjectId estilo; double rot;

        public string Contents { get => t.Value; set => t.Value = value ?? ""; }
        public string Text => t.PlainText;
        public double TextHeight { get => t.Height; set => t.Height = value; }
        public double Height { get => t.RectangleHeight; set => t.RectangleHeight = value; }
        public double Width { get => t.RectangleWidth; set => t.RectangleWidth = value; }
        public Point3d Location { get => Conv.P(t.InsertPoint); set => t.InsertPoint = Conv.P(value); }
        public double Rotation { get => rot; set { rot = value; t.AlignmentPoint = new XYZ(Math.Cos(value), Math.Sin(value), 0); } }
        public double LineSpacingFactor { get => t.LineSpacing; set => t.LineSpacing = value; }
        public AttachmentPoint Attachment
        {
            get => (AttachmentPoint)((int)t.AttachmentPoint + 1);
            set { int k = (int)value - 1; if (k >= 0 && k <= 8) t.AttachmentPoint = (Cad.Entities.AttachmentPointType)k; }
        }
        public ObjectId TextStyleId { get => estilo; set { estilo = value; if (value.Obj is TextStyleTableRecord r) t.Style = r.Cad_; } }

        /// Número de linhas estimado (quebras explícitas e quebra automática pela largura).
        int Linhas()
        {
            var partes = (Contents ?? "").Replace("\\P", "\n").Split('\n');
            if (Width <= 0) return Math.Max(1, partes.Length);
            int porLinha = Math.Max(1, (int)(Width / (TextHeight * 0.62)));
            return partes.Sum(p => Math.Max(1, (int)Math.Ceiling(p.Length / (double)porLinha)));
        }
        public double ActualHeight => TextHeight * (1 + (Linhas() - 1) * 1.667);
        public double ActualWidth => Width > 0 ? Width : (Contents?.Length ?? 0) * TextHeight * 0.62;

        public override Extents3d GeometricExtents
        {
            get
            {
                double w = ActualWidth, h = ActualHeight; var p = Location;
                int k = (int)Attachment - 1; int col = k % 3, lin = k / 3;
                double x0 = p.X - col * w / 2, yTopo = p.Y + lin * h / 2;
                return new Extents3d(new Point3d(x0, yTopo - h, 0), new Point3d(x0 + w, yTopo, 0));
            }
        }
        public override void TransformBy(Matrix3d m)
        {
            Location = m.Aplicar(Location); TextHeight *= m.EscalaMedia; Width *= m.EscalaMedia; Rotation += m.Rotacao;
        }
    }

    public class Hatch : Entity
    {
        readonly Cad.Entities.Hatch h;
        internal override Cad.Entities.Entity E => h;
        internal Hatch(Cad.Entities.Hatch x) { h = x; }
        public Hatch() { h = new Cad.Entities.Hatch(); }
        string padrao = "SOLID";

        public double PatternScale { get => h.PatternScale; set => h.PatternScale = value; }
        public double PatternAngle { get => h.PatternAngle; set => h.PatternAngle = value; }
        public bool Associative { get => h.IsAssociative; set => h.IsAssociative = value; }
        public string PatternName => padrao;
        public void SetHatchPattern(HatchPatternType tipo, string nome)
        {
            padrao = (nome ?? "SOLID").ToUpperInvariant();
            if (padrao == "SOLID") { h.IsSolid = true; h.Pattern = new Cad.Entities.HatchPattern("SOLID"); return; }
            h.IsSolid = false;
            h.PatternType = Cad.Entities.HatchPatternType.PatternFill;
            h.Pattern = Padroes.Obter(padrao);
            h.Pattern.Update(new XY(0, 0), h.PatternAngle, h.PatternScale <= 0 ? 1 : h.PatternScale);
        }
        public void AppendLoop(HatchLoopTypes tipo, Point2dCollection pts, DoubleCollection bulges)
        {
            var vs = new List<XYZ>();
            for (int i = 0; i < pts.Count; i++) vs.Add(new XYZ(pts[i].X, pts[i].Y, bulges != null && i < bulges.Count ? bulges[i] : 0));
            if (vs.Count > 1 && Math.Abs(vs[0].X - vs[^1].X) < 1e-9 && Math.Abs(vs[0].Y - vs[^1].Y) < 1e-9) vs.RemoveAt(vs.Count - 1);
            var path = new Cad.Entities.Hatch.BoundaryPath();
            path.Flags = Cad.Entities.BoundaryPathFlags.External | Cad.Entities.BoundaryPathFlags.Polyline;
            path.Edges.Add(new Cad.Entities.Hatch.BoundaryPath.Polyline(vs, true));
            h.Paths.Add(path);
        }
        public void EvaluateHatch(bool b) { }
        public int NumberOfLoops => h.Paths.Count;
    }

    public class BlockReference : Entity
    {
        readonly Cad.Entities.Insert i;
        internal override Cad.Entities.Entity E => i;
        internal BlockReference(Cad.Entities.Insert x) { i = x; }
        public BlockReference(Point3d p, ObjectId bloco)
        {
            i = new Cad.Entities.Insert(((BlockTableRecord)bloco.Obj).Cad_) { InsertPoint = Conv.P(p) };
        }
        public Point3d Position { get => Conv.P(i.InsertPoint); set => i.InsertPoint = Conv.P(value); }
        public double Rotation { get => i.Rotation; set => i.Rotation = value; }
        public string Name => i.Block?.Name ?? "";
        public ObjectId BlockTableRecord => Database == null || i.Block == null ? ObjectId.Null : Database.Envolver(i.Block).ObjectId;
        public ObjectId DynamicBlockTableRecord => BlockTableRecord;
        public bool IsDynamicBlock => false;
        public override void TransformBy(Matrix3d m)
        {
            Position = m.Aplicar(Position); Rotation += m.Rotacao;
            double k = m.EscalaMedia; i.XScale *= k; i.YScale *= k; i.ZScale *= k;
        }
    }

    public class Viewport : Entity
    {
        readonly Cad.Entities.Viewport v;
        internal override Cad.Entities.Entity E => v;
        internal Viewport(Cad.Entities.Viewport x) { v = x; }
        public Viewport() { v = new Cad.Entities.Viewport(); v.ViewDirection = new XYZ(0, 0, 1); }
        internal Cad.Entities.Viewport Cad_ => v;
        internal int numero;

        public Point3d CenterPoint { get => Conv.P(v.Center); set => v.Center = Conv.P(value); }
        public double Width { get => v.Width; set { v.Width = value; } }
        public double Height { get => v.Height; set { double k = CustomScale; v.Height = value; if (k > 0) v.ViewHeight = value / k; } }
        public Point2d ViewCenter { get => Conv.P2(v.ViewCenter); set => v.ViewCenter = Conv.P2(value); }
        public Point3d ViewTarget { get => Conv.P(v.ViewTarget); set => v.ViewTarget = Conv.P(value); }
        public Vector3d ViewDirection { get => Conv.V(v.ViewDirection); set => v.ViewDirection = Conv.V(value); }
        public double TwistAngle { get => v.TwistAngle; set => v.TwistAngle = value; }
        public double ViewHeight { get => v.ViewHeight; set => v.ViewHeight = value; }
        public double CustomScale
        {
            get => v.ViewHeight > 0 ? v.Height / v.ViewHeight : 0;
            set { if (value > 0) v.ViewHeight = v.Height / value; }
        }
        public StandardScaleType StandardScale { get; set; }
        public bool On
        {
            get => !v.Status.HasFlag(Cad.Entities.ViewportStatusFlags.ViewportOff);
            set { if (value) v.Status &= ~Cad.Entities.ViewportStatusFlags.ViewportOff; else v.Status |= Cad.Entities.ViewportStatusFlags.ViewportOff; }
        }
        public bool Locked { get; set; }
        public int Number => numero > 0 ? numero : (v.Id > 0 ? v.Id : 2);
        public void UpdateDisplay() { }

        /// Layers congeladas nesta viewport.
        public void FreezeLayersInViewport(IEnumerator ids)
        {
            while (ids.MoveNext())
                if (ids.Current is ObjectId id && id.Obj is LayerTableRecord l && !v.FrozenLayers.Contains(l.Cad_)) v.FrozenLayers.Add(l.Cad_);
        }
        public void ThawLayersInViewport(IEnumerator ids)
        {
            while (ids.MoveNext())
                if (ids.Current is ObjectId id && id.Obj is LayerTableRecord l) v.FrozenLayers.Remove(l.Cad_);
        }
        public bool IsLayerFrozenInViewport(ObjectId id) => id.Obj is LayerTableRecord l && v.FrozenLayers.Contains(l.Cad_);
        public ObjectIdCollection GetFrozenLayers() => new(v.FrozenLayers.Select(l => Database.Envolver(l).ObjectId));
        public override Extents3d GeometricExtents =>
            new(new Point3d(v.Center.X - v.Width / 2, v.Center.Y - v.Height / 2, 0), new Point3d(v.Center.X + v.Width / 2, v.Center.Y + v.Height / 2, 0));
    }

    public enum StandardScaleType { CustomScale = 0, ScaleToFit = 1 }

    public class RasterImage : Entity
    {
        readonly Cad.Entities.RasterImage r;
        internal override Cad.Entities.Entity E => r;
        internal RasterImage(Cad.Entities.RasterImage x) { r = x; }
        public ObjectId ImageDefId => r.Definition == null || Database == null ? ObjectId.Null : Database.Envolver(r.Definition).ObjectId;
        /// Canto inferior esquerdo e vetores da largura e da altura da imagem (U e V de um pixel × tamanho em pixels).
        public CoordinateSystem3d Orientation => new(Conv.P(r.InsertPoint),
            new Vector3d(r.UVector.X * r.Size.X, r.UVector.Y * r.Size.X, 0), new Vector3d(r.VVector.X * r.Size.Y, r.VVector.Y * r.Size.Y, 0));
        public string Ficheiro => r.Definition?.FileName;
    }

    /// Definição de imagem (logótipos das folhas): o caminho do ficheiro é guardado no DWG.
    public class RasterImageDef : DBObject
    {
        readonly Cad.Objects.ImageDefinition d;
        internal override Cad.CadObject CadObj => d;
        internal RasterImageDef(Cad.Objects.ImageDefinition x) { d = x; }
        public string SourceFileName { get => d.FileName; set => d.FileName = value; }
        public string ActiveFileName { get => d.FileName; set => d.FileName = value; }
        public bool IsLoaded => System.IO.File.Exists(d.FileName);
        public void Load() { d.IsLoaded = true; }
    }

    /// Padrões de tracejado mais usados (definições do acadiso.pat).
    internal static class Padroes
    {
        public static Cad.Entities.HatchPattern Obter(string nome)
        {
            var p = new Cad.Entities.HatchPattern(nome);
            void L(double ang, double ox, double oy, double dx, double dy, params double[] traco)
            {
                var l = new Cad.Entities.HatchPattern.Line { Angle = ang * Math.PI / 180, BasePoint = new XY(ox, oy), Offset = new XY(dx, dy) };
                foreach (var t in traco) l.DashLengths.Add(t);
                p.Lines.Add(l);
            }
            switch (nome)
            {
                case "ANSI37": L(45, 0, 0, -2.2450640303, 2.2450640303); L(135, 0, 0, -2.2450640303, -2.2450640303); break;
                case "ANSI32": L(45, 0, 0, -6.7351920908, 6.7351920908); L(45, 4.490128, 0, -6.7351920908, 6.7351920908); break;
                case "DOTS": L(0, 0, 0, 0.79375, 1.5875, 0, -1.5875); break;
                case "AR-SAND": L(37.5, 0, 0, 1.123, 1.567, 0, -1.6, 0, -2.4, 0, -1.6); L(7.5, 0, 0, 2.2, 1.6, 0, -1.6, 0, -2.6); break;
                case "EARTH": L(0, 0, 0, 6.35, 6.35, 6.35, -6.35); L(0, 0, 2.38125, 6.35, 6.35, 6.35, -6.35); L(90, 0.79375, 5.55625, -6.35, 6.35, 6.35, -6.35); break;
                case "GRAVEL": L(228.0128, 18.288, 25.4, 305.80, -1.6, 12.8, -1218.4); L(184.9697, 16.256, 23.368, 251.4, 3.6, 10.2, -1006); break;
                default: L(45, 0, 0, -2.2450640303, 2.2450640303); break;   // ANSI31
            }
            return p;
        }
    }
}
