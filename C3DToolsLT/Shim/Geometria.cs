using System;
using System.Collections.Generic;

// Geometria com a mesma forma da API do AutoCAD (Autodesk.AutoCAD.Geometry), para o código do plugin
// compilar sem o AutoCAD. Só o que o plugin usa.
namespace Autodesk.AutoCAD.Geometry
{
    public struct Point2d
    {
        public double X, Y;
        public Point2d(double x, double y) { X = x; Y = y; }
        public static Point2d Origin => new(0, 0);
        public double GetDistanceTo(Point2d p) => Math.Sqrt((p.X - X) * (p.X - X) + (p.Y - Y) * (p.Y - Y));
        public static Vector2d operator -(Point2d a, Point2d b) => new(a.X - b.X, a.Y - b.Y);
        public static Point2d operator +(Point2d a, Vector2d v) => new(a.X + v.X, a.Y + v.Y);
        public static Point2d operator -(Point2d a, Vector2d v) => new(a.X - v.X, a.Y - v.Y);
        public Point3d Convert3d() => new(X, Y, 0);
        public Vector2d GetAsVector() => new(X, Y);
        public override string ToString() => $"({X},{Y})";
    }

    public struct Vector2d
    {
        public double X, Y;
        public Vector2d(double x, double y) { X = x; Y = y; }
        public double Length => Math.Sqrt(X * X + Y * Y);
        public double Angle { get { double a = Math.Atan2(Y, X); return a < 0 ? a + 2 * Math.PI : a; } }
        public Vector2d GetNormal() { double l = Length; return l < 1e-15 ? this : new(X / l, Y / l); }
        public double DotProduct(Vector2d v) => X * v.X + Y * v.Y;
        public static Vector2d operator *(Vector2d v, double k) => new(v.X * k, v.Y * k);
        public static Vector2d operator *(double k, Vector2d v) => new(v.X * k, v.Y * k);
        public static Vector2d operator /(Vector2d v, double k) => new(v.X / k, v.Y / k);
        public static Vector2d operator +(Vector2d a, Vector2d b) => new(a.X + b.X, a.Y + b.Y);
        public static Vector2d operator -(Vector2d a, Vector2d b) => new(a.X - b.X, a.Y - b.Y);
        public static Vector2d operator -(Vector2d a) => new(-a.X, -a.Y);
        public static Vector2d XAxis => new(1, 0);
        public static Vector2d YAxis => new(0, 1);
    }

    public struct Point3d
    {
        public double X, Y, Z;
        public Point3d(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Point3d Origin => new(0, 0, 0);
        public double DistanceTo(Point3d p) => Math.Sqrt((p.X - X) * (p.X - X) + (p.Y - Y) * (p.Y - Y) + (p.Z - Z) * (p.Z - Z));
        public static Vector3d operator -(Point3d a, Point3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Point3d operator +(Point3d a, Vector3d v) => new(a.X + v.X, a.Y + v.Y, a.Z + v.Z);
        public static Point3d operator -(Point3d a, Vector3d v) => new(a.X - v.X, a.Y - v.Y, a.Z - v.Z);
        public Point2d Convert2d(object plano = null) => new(X, Y);
        public Point3d TransformBy(Matrix3d m) => m.Aplicar(this);
        public Vector3d GetAsVector() => new(X, Y, Z);
        public override string ToString() => $"({X},{Y},{Z})";
    }

    /// Referencial (origem e eixos com o comprimento da entidade), como RasterImage.Orientation do AutoCAD.
    public struct CoordinateSystem3d
    {
        public Point3d Origin { get; }
        public Vector3d Xaxis { get; }
        public Vector3d Yaxis { get; }
        public CoordinateSystem3d(Point3d o, Vector3d x, Vector3d y) { Origin = o; Xaxis = x; Yaxis = y; }
    }

    public struct Vector3d
    {
        public double X, Y, Z;
        public Vector3d(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Vector3d XAxis => new(1, 0, 0);
        public static Vector3d YAxis => new(0, 1, 0);
        public static Vector3d ZAxis => new(0, 0, 1);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public Vector3d GetNormal() { double l = Length; return l < 1e-15 ? this : new(X / l, Y / l, Z / l); }
        public double DotProduct(Vector3d v) => X * v.X + Y * v.Y + Z * v.Z;
        public Vector3d CrossProduct(Vector3d v) => new(Y * v.Z - Z * v.Y, Z * v.X - X * v.Z, X * v.Y - Y * v.X);
        public Vector3d GetPerpendicularVector() => new(-Y, X, 0);
        public double GetAngleTo(Vector3d v) { double c = DotProduct(v) / Math.Max(1e-15, Length * v.Length); return Math.Acos(Math.Max(-1, Math.Min(1, c))); }
        /// Rotação em torno de um eixo (o plugin só roda em torno de Z).
        public Vector3d RotateBy(double ang, Vector3d eixo)
        {
            double c = Math.Cos(ang), s = Math.Sin(ang);
            if (eixo.Z < 0) s = -s;
            return new(X * c - Y * s, X * s + Y * c, Z);
        }
        public Vector2d Convert2d(object plano = null) => new(X, Y);
        public static Vector3d operator *(Vector3d v, double k) => new(v.X * k, v.Y * k, v.Z * k);
        public static Vector3d operator *(double k, Vector3d v) => new(v.X * k, v.Y * k, v.Z * k);
        public static Vector3d operator /(Vector3d v, double k) => new(v.X / k, v.Y / k, v.Z / k);
        public static Vector3d operator +(Vector3d a, Vector3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3d operator -(Vector3d a, Vector3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3d operator -(Vector3d a) => new(-a.X, -a.Y, -a.Z);
    }

    /// Matriz afim 2D (com Z conservado): o plugin só usa escalas, translações e rotações no plano.
    public struct Matrix3d
    {
        // x' = A x + B y + C ; y' = D x + E y + F ; z' = S z + G
        internal double A, B, C, D, E, F, S, G;
        public static Matrix3d Identity => new() { A = 1, E = 1, S = 1 };
        public static Matrix3d Scaling(double k, Point3d c) => new() { A = k, E = k, S = k, C = c.X * (1 - k), F = c.Y * (1 - k), G = c.Z * (1 - k) };
        public static Matrix3d Displacement(Vector3d v) => new() { A = 1, E = 1, S = 1, C = v.X, F = v.Y, G = v.Z };
        public static Matrix3d Rotation(double ang, Vector3d eixo, Point3d c)
        {
            double co = Math.Cos(ang), si = Math.Sin(ang) * (eixo.Z < 0 ? -1 : 1);
            return new() { A = co, B = -si, D = si, E = co, S = 1, C = c.X - co * c.X + si * c.Y, F = c.Y - si * c.X - co * c.Y };
        }
        public static Matrix3d operator *(Matrix3d m, Matrix3d n) => new()
        {
            A = m.A * n.A + m.B * n.D, B = m.A * n.B + m.B * n.E, C = m.A * n.C + m.B * n.F + m.C,
            D = m.D * n.A + m.E * n.D, E = m.D * n.B + m.E * n.E, F = m.D * n.C + m.E * n.F + m.F,
            S = m.S * n.S, G = m.S * n.G + m.G,
        };
        internal Point3d Aplicar(Point3d p) => new(A * p.X + B * p.Y + C, D * p.X + E * p.Y + F, S * p.Z + G);
        internal Vector3d AplicarV(Vector3d v) => new(A * v.X + B * v.Y, D * v.X + E * v.Y, S * v.Z);
        internal double EscalaMedia => Math.Sqrt(Math.Abs(A * E - B * D));
        internal double Rotacao => Math.Atan2(D, A);
    }

    public class Point2dCollection : List<Point2d> { public Point2dCollection() { } public Point2dCollection(IEnumerable<Point2d> p) : base(p) { } }
    public class Point3dCollection : List<Point3d> { public Point3dCollection() { } public Point3dCollection(IEnumerable<Point3d> p) : base(p) { } }
    public class DoubleCollection : List<double> { }

    public class LineSegment3d
    {
        public Point3d StartPoint, EndPoint;
        public LineSegment3d(Point3d a, Point3d b) { StartPoint = a; EndPoint = b; }
    }

    /// Arco por três pontos.
    public class CircularArc2d
    {
        public Point2d Center { get; }
        public double Radius { get; }
        public CircularArc2d(Point2d a, Point2d m, Point2d b)
        {
            double d = 2 * (a.X * (m.Y - b.Y) + m.X * (b.Y - a.Y) + b.X * (a.Y - m.Y));
            double a2 = a.X * a.X + a.Y * a.Y, m2 = m.X * m.X + m.Y * m.Y, b2 = b.X * b.X + b.Y * b.Y;
            double ux = (a2 * (m.Y - b.Y) + m2 * (b.Y - a.Y) + b2 * (a.Y - m.Y)) / d;
            double uy = (a2 * (b.X - m.X) + m2 * (a.X - b.X) + b2 * (m.X - a.X)) / d;
            Center = new Point2d(ux, uy); Radius = Center.GetDistanceTo(a);
        }
    }

    public class Tolerance { public static Tolerance Global => new(); }
}

namespace Autodesk.AutoCAD.DatabaseServices
{
    using Autodesk.AutoCAD.Geometry;

    public struct Extents3d
    {
        public Point3d MinPoint { get; private set; }
        public Point3d MaxPoint { get; private set; }
        public Extents3d(Point3d min, Point3d max) { MinPoint = min; MaxPoint = max; }
        public void AddPoint(Point3d p)
        {
            MinPoint = new(Math.Min(MinPoint.X, p.X), Math.Min(MinPoint.Y, p.Y), Math.Min(MinPoint.Z, p.Z));
            MaxPoint = new(Math.Max(MaxPoint.X, p.X), Math.Max(MaxPoint.Y, p.Y), Math.Max(MaxPoint.Z, p.Z));
        }
        public void AddExtents(Extents3d e) { AddPoint(e.MinPoint); AddPoint(e.MaxPoint); }
    }

    public struct Extents2d
    {
        public Point2d MinPoint { get; }
        public Point2d MaxPoint { get; }
        public Extents2d(Point2d min, Point2d max) { MinPoint = min; MaxPoint = max; }
        public Extents2d(double x0, double y0, double x1, double y1) { MinPoint = new(x0, y0); MaxPoint = new(x1, y1); }
    }
}
