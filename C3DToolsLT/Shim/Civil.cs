using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.DatabaseServices;

// Os objetos do Civil 3D que o plugin usa, reimplementados: superfície TIN (triangulação de Delaunay dos
// pontos cotados) e eixos (alignments) a partir de polilinhas com arcos. Só existem em memória.
namespace Autodesk.Civil
{
    public enum SurfaceBoundaryType { Outer = 0, Hide = 1, Show = 2, DataClip = 3 }
    public class PointNotOnEntityException : System.Exception { public PointNotOnEntityException(string m = "ponto fora do eixo") : base(m) { } }
}

namespace Autodesk.Civil.DatabaseServices.Styles { internal static class _Vazio { } }

namespace Autodesk.Civil.ApplicationServices
{
    public static class CivilApplication
    {
        public static CivilDocument ActiveDocument => new(Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument.Database);
    }

    public class CivilDocument
    {
        readonly Database db;
        internal CivilDocument(Database d) { db = d; }
        internal Database Db => db;
        public ObjectIdCollection GetSurfaceIds() => new(db.Civil.OfType<Surface>().Where(s => !s.IsErased).Select(s => s.ObjectId));
        public ObjectIdCollection GetAlignmentIds() => new(db.Civil.OfType<Alignment>().Where(a => !a.IsErased).Select(a => a.ObjectId));
        public ObjectIdCollection GetPipeNetworkIds() => new();
        public ObjectIdCollection GetSitelessAlignmentIds() => GetAlignmentIds();
    }
}

namespace Autodesk.Civil.DatabaseServices
{
    using Autodesk.Civil.ApplicationServices;

    // ------------------------------------------------------------------ superfícies

    public class GeneralSurfaceProperties
    {
        public double MinimumCoordinateX { get; internal set; }
        public double MaximumCoordinateX { get; internal set; }
        public double MinimumCoordinateY { get; internal set; }
        public double MaximumCoordinateY { get; internal set; }
        public double MinimumElevation { get; internal set; }
        public double MaximumElevation { get; internal set; }
        public int NumberOfPoints { get; internal set; }
    }

    public abstract class Surface : DBObject
    {
        public string Name { get; set; }
        public string Layer { get; set; } = "0";
        public abstract double FindElevationAtXY(double x, double y);
        public abstract GeneralSurfaceProperties GetGeneralProperties();
    }

    public class SurfaceDefinitionDrawingObjects
    {
        readonly TinSurface s;
        internal SurfaceDefinitionDrawingObjects(TinSurface x) { s = x; }
        public void AddFromPoints(ObjectIdCollection ids, string descricao)
        {
            var pts = new Point3dCollection();
            foreach (var id in ids)
                if (id.Obj is DBPoint p) pts.Add(p.Position);
            s.AddVertices(pts);
        }
    }

    public class SurfaceBuildOptions
    {
        public bool UseMaximumTriangleLength { get; set; }
        public double MaximumTriangleLength { get; set; }
    }


    public class SurfaceDefinitionBoundaries
    {
        readonly TinSurface s;
        internal SurfaceDefinitionBoundaries(TinSurface x) { s = x; }
        /// Só o limite exterior (Outer) é tratado: ficam os triângulos com o centro dentro de um dos contornos.
        public void AddBoundaries(ObjectIdCollection ids, double midOrdinate, Autodesk.Civil.SurfaceBoundaryType tipo, bool naoDestrutivo)
        {
            if (tipo != Autodesk.Civil.SurfaceBoundaryType.Outer) return;
            foreach (var id in ids)
                if (id.Obj is Polyline pl && pl.NumberOfVertices >= 3)
                    s.Limites.Add(Enumerable.Range(0, pl.NumberOfVertices).Select(i => pl.GetPoint2dAt(i)).ToList());
            s.Sujar();
        }
    }

    /// Superfície TIN: triangulação de Delaunay (Bowyer-Watson) e interpolação linear em cada triângulo.
    public class TinSurface : Surface
    {
        public SurfaceBuildOptions BuildOptions { get; } = new();
        public SurfaceDefinitionBoundaries BoundariesDefinition => new(this);
        internal readonly List<List<Point2d>> Limites = new();
        internal void Sujar() => sujo = true;
        static bool Dentro(List<Point2d> pol, double px, double py)
        {
            bool d = false;
            for (int i = 0, j = pol.Count - 1; i < pol.Count; j = i++)
                if ((pol[i].Y > py) != (pol[j].Y > py) && px < (pol[j].X - pol[i].X) * (py - pol[i].Y) / (pol[j].Y - pol[i].Y) + pol[i].X) d = !d;
            return d;
        }
        readonly List<Point3d> pts = new();
        readonly HashSet<(long, long)> chaves = new();
        List<(int a, int b, int c)> tri = new();
        // índice em grelha dos triângulos, para encontrar depressa o triângulo de um ponto
        Dictionary<(int, int), List<int>> grelha; double gx0, gy0, celula;
        bool sujo = true;

        public static ObjectId Create(Database db, string nome)
        {
            var s = new TinSurface { Name = nome, Database = db };
            db.Civil.Add(s);
            return s.ObjectId;
        }

        public SurfaceDefinitionDrawingObjects DrawingObjectsDefinition => new(this);

        public void AddVertices(Point3dCollection novos)
        {
            foreach (var p in novos)
                if (chaves.Add(((long)Math.Round(p.X * 1000), (long)Math.Round(p.Y * 1000)))) pts.Add(p);
            sujo = true;
        }
        public void AddVertex(Point3d p) => AddVertices(new Point3dCollection { p });
        public void Rebuild() => Triangular();
        public int NumeroTriangulos { get { if (sujo) Triangular(); return tri.Count; } }

        void Triangular()
        {
            sujo = false; tri = new(); grelha = new();
            int n = pts.Count;
            if (n < 3) return;
            double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
            double d = Math.Max(maxX - minX, maxY - minY) * 20, cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
            // coordenadas locais (precisão) com o super-triângulo no fim
            var x = new double[n + 3]; var y = new double[n + 3];
            for (int i = 0; i < n; i++) { x[i] = pts[i].X - cx; y[i] = pts[i].Y - cy; }
            x[n] = -d; y[n] = -d; x[n + 1] = d; y[n + 1] = -d; x[n + 2] = 0; y[n + 2] = d;

            var t = new List<(int a, int b, int c, double ccx, double ccy, double r2)>();
            (int, int, int, double, double, double) T(int a, int b, int c)
            {
                double ax = x[a], ay = y[a], bx = x[b], by = y[b], cx2 = x[c], cy2 = y[c];
                double dd = 2 * (ax * (by - cy2) + bx * (cy2 - ay) + cx2 * (ay - by));
                if (Math.Abs(dd) < 1e-12) dd = 1e-12;
                double ux = ((ax * ax + ay * ay) * (by - cy2) + (bx * bx + by * by) * (cy2 - ay) + (cx2 * cx2 + cy2 * cy2) * (ay - by)) / dd;
                double uy = ((ax * ax + ay * ay) * (cx2 - bx) + (bx * bx + by * by) * (ax - cx2) + (cx2 * cx2 + cy2 * cy2) * (bx - ax)) / dd;
                return (a, b, c, ux, uy, (ax - ux) * (ax - ux) + (ay - uy) * (ay - uy));
            }
            t.Add(T(n, n + 1, n + 2));
            // inserção por ordem espacial (menos triângulos afetados de cada vez)
            var ordem = Enumerable.Range(0, n).OrderBy(i => ((int)((x[i] + d) / (d / 50))) * 100000 + (int)((y[i] + d) / (d / 50))).ToList();
            foreach (int i in ordem)
            {
                var arestas = new Dictionary<(int, int), int>();
                for (int k = t.Count - 1; k >= 0; k--)
                {
                    var q = t[k];
                    double dx = x[i] - q.ccx, dy = y[i] - q.ccy;
                    if (dx * dx + dy * dy > q.r2 * (1 + 1e-12)) continue;
                    foreach (var (u, v) in new[] { (q.a, q.b), (q.b, q.c), (q.c, q.a) })
                    {
                        var e = u < v ? (u, v) : (v, u);
                        arestas[e] = arestas.TryGetValue(e, out var m) ? m + 1 : 1;
                    }
                    t[k] = t[^1]; t.RemoveAt(t.Count - 1);
                }
                foreach (var kv in arestas.Where(kv => kv.Value == 1)) t.Add(T(kv.Key.Item1, kv.Key.Item2, i));
            }
            tri = t.Where(q => q.a < n && q.b < n && q.c < n).Select(q => (q.a, q.b, q.c)).ToList();
            // como no Civil 3D: saem os triângulos fora do limite exterior e, a partir do bordo (sem abrir buracos no
            // interior), os que têm no bordo um lado maior do que o máximo; repete-se até não haver nenhum
            double D(int a, int b) => Math.Sqrt((pts[a].X - pts[b].X) * (pts[a].X - pts[b].X) + (pts[a].Y - pts[b].Y) * (pts[a].Y - pts[b].Y));
            if (BuildOptions.UseMaximumTriangleLength && BuildOptions.MaximumTriangleLength > 0)
            {
                double lm = BuildOptions.MaximumTriangleLength;
                var vivo = Enumerable.Repeat(true, tri.Count).ToArray();
                var porAresta = new Dictionary<(int, int), List<int>>();
                (int, int) Ar(int u, int v) => u < v ? (u, v) : (v, u);
                for (int k = 0; k < tri.Count; k++)
                    foreach (var e in new[] { Ar(tri[k].a, tri[k].b), Ar(tri[k].b, tri[k].c), Ar(tri[k].c, tri[k].a) })
                    { if (!porAresta.TryGetValue(e, out var l)) porAresta[e] = l = new(); l.Add(k); }
                bool Bordo((int, int) e) => porAresta[e].Count(k => vivo[k]) == 1;
                var fila = new Queue<int>(Enumerable.Range(0, tri.Count));
                while (fila.Count > 0)
                {
                    int k = fila.Dequeue(); if (!vivo[k]) continue;
                    var es = new[] { Ar(tri[k].a, tri[k].b), Ar(tri[k].b, tri[k].c), Ar(tri[k].c, tri[k].a) };
                    if (!es.Any(e => Bordo(e) && D(e.Item1, e.Item2) > lm)) continue;
                    vivo[k] = false;
                    foreach (var e in es) foreach (int j in porAresta[e]) if (vivo[j]) fila.Enqueue(j);   // vizinhos passam a bordo
                }
                tri = tri.Where((q, k) => vivo[k]).ToList();
            }
            if (Limites.Count > 0)
                tri = tri.Where(q => { double gx = (pts[q.a].X + pts[q.b].X + pts[q.c].X) / 3, gy = (pts[q.a].Y + pts[q.b].Y + pts[q.c].Y) / 3; return Limites.Any(l => Dentro(l, gx, gy)); }).ToList();
            if (tri.Count == 0) return;

            // grelha
            celula = Math.Max(maxX - minX, maxY - minY) / Math.Max(10, Math.Sqrt(tri.Count)); gx0 = minX; gy0 = minY;
            for (int k = 0; k < tri.Count; k++)
            {
                var (a, b, c) = tri[k];
                int i0 = (int)((Math.Min(pts[a].X, Math.Min(pts[b].X, pts[c].X)) - gx0) / celula), i1 = (int)((Math.Max(pts[a].X, Math.Max(pts[b].X, pts[c].X)) - gx0) / celula);
                int j0 = (int)((Math.Min(pts[a].Y, Math.Min(pts[b].Y, pts[c].Y)) - gy0) / celula), j1 = (int)((Math.Max(pts[a].Y, Math.Max(pts[b].Y, pts[c].Y)) - gy0) / celula);
                for (int ii = i0; ii <= i1; ii++) for (int jj = j0; jj <= j1; jj++)
                    { if (!grelha.TryGetValue((ii, jj), out var l)) grelha[(ii, jj)] = l = new(); l.Add(k); }
            }
        }

        public override double FindElevationAtXY(double px, double py)
        {
            if (sujo) Triangular();
            if (grelha == null || tri.Count == 0) throw new ArgumentException("superficie vazia");
            if (grelha.TryGetValue(((int)((px - gx0) / celula), (int)((py - gy0) / celula)), out var cand))
                foreach (int k in cand)
                {
                    var (a, b, c) = tri[k]; var A = pts[a]; var B = pts[b]; var C = pts[c];
                    double det = (B.Y - C.Y) * (A.X - C.X) + (C.X - B.X) * (A.Y - C.Y);
                    if (Math.Abs(det) < 1e-12) continue;
                    double l1 = ((B.Y - C.Y) * (px - C.X) + (C.X - B.X) * (py - C.Y)) / det;
                    double l2 = ((C.Y - A.Y) * (px - C.X) + (A.X - C.X) * (py - C.Y)) / det;
                    double l3 = 1 - l1 - l2;
                    if (l1 >= -1e-9 && l2 >= -1e-9 && l3 >= -1e-9) return l1 * A.Z + l2 * B.Z + l3 * C.Z;
                }
            throw new ArgumentException("ponto fora da superficie");
        }

        public override GeneralSurfaceProperties GetGeneralProperties() => pts.Count == 0 ? new() : new()
        {
            MinimumCoordinateX = pts.Min(p => p.X), MaximumCoordinateX = pts.Max(p => p.X),
            MinimumCoordinateY = pts.Min(p => p.Y), MaximumCoordinateY = pts.Max(p => p.Y),
            MinimumElevation = pts.Min(p => p.Z), MaximumElevation = pts.Max(p => p.Z), NumberOfPoints = pts.Count,
        };
    }

    // ------------------------------------------------------------------ eixos

    public enum StationTypes { GeometryPoint = 1, Major = 2, Minor = 4, All = 255 }
    public enum AlignmentGeometryPointStationType { AlignmentBeginning, AlignmentEnd, TangentTangentIntersect, TangentCurveIntersect, CurveTangentIntersect, CurveCurveIntersect, CurveMidpoint }

    public class Station
    {
        public double RawStation { get; internal set; }
        public AlignmentGeometryPointStationType GeometryStationType { get; internal set; }
        public Point3d Location { get; internal set; }
    }

    public class PolylineOptions
    {
        public ObjectId PlineId { get; set; }
        public bool AddCurvesBetweenTangents { get; set; }
        public bool EraseExistingEntities { get; set; }
    }

    public abstract class AlignmentEntity
    {
        public double StartStation { get; internal set; }
        public double EndStation { get; internal set; }
        public double Length => EndStation - StartStation;
        public Point2d StartPoint { get; internal set; }
        public Point2d EndPoint { get; internal set; }
    }
    public abstract class AlignmentCurve : AlignmentEntity { }
    public class AlignmentLine : AlignmentCurve { }
    public class AlignmentArc : AlignmentCurve
    {
        public double Radius { get; internal set; }
        public double Delta { get; internal set; }          // ângulo ao centro (rad)
        public bool Clockwise { get; internal set; }
        public Point2d CenterPoint { get; internal set; }
        internal double Ang0;                                // ângulo do raio no início
    }

    public class AlignmentEntityCollection : List<AlignmentEntity>
    {
        public AlignmentEntity GetEntityByOrder(int i) => this[i];
        public AlignmentEntity EntityAtStation(double s) => this.FirstOrDefault(e => s >= e.StartStation - 1e-9 && s <= e.EndStation + 1e-9);
    }

    /// Eixo: retas e arcos de uma polilinha, com distâncias à origem a partir de 0.
    /// Desvios (offsets) positivos à direita do sentido do eixo, como no Civil 3D.
    public class Alignment : DBObject
    {
        public string Name { get; set; }
        public string Layer { get; set; } = "0";
        public AlignmentEntityCollection Entities { get; } = new();
        public double StartingStation => 0;
        public double EndingStation => Entities.Count == 0 ? 0 : Entities[^1].EndStation;
        public double Length => EndingStation;

        public static ObjectId Create(CivilDocument civ, PolylineOptions op, string nome, ObjectId site, ObjectId layer, ObjectId estilo, ObjectId etiquetas)
        {
            var pl = op.PlineId.Obj as Polyline ?? throw new ArgumentException("o eixo tem de ser uma polilinha");
            var al = new Alignment { Name = nome, Database = civ.Db };
            if (layer.Obj is LayerTableRecord l) al.Layer = l.Name;
            int n = pl.NumberOfVertices, m = pl.Closed ? n : n - 1; double s = 0;
            for (int i = 0; i < m; i++)
            {
                var a = pl.GetPoint2dAt(i); var b = pl.GetPoint2dAt((i + 1) % n); double bu = pl.GetBulgeAt(i), c = a.GetDistanceTo(b);
                if (c < 1e-9) continue;
                if (Math.Abs(bu) < 1e-9) { al.Entities.Add(new AlignmentLine { StartStation = s, EndStation = s + c, StartPoint = a, EndPoint = b }); s += c; continue; }
                double th = 4 * Math.Atan(Math.Abs(bu)), r = c / 2 / Math.Sin(th / 2), h = r * Math.Cos(th / 2);
                // centro à esquerda da corda para bulge positivo (arco no sentido anti-horário)
                var u = (b - a) / c; var nEsq = new Vector2d(-u.Y, u.X) * (bu > 0 ? 1 : -1);
                // h < 0 nos arcos maiores que meia volta: o centro passa para o outro lado da corda
                var mid = new Point2d((a.X + b.X) / 2, (a.Y + b.Y) / 2); var cen = mid + nEsq * h;
                double len = r * th;
                al.Entities.Add(new AlignmentArc
                {
                    StartStation = s, EndStation = s + len, StartPoint = a, EndPoint = b, Radius = r, Delta = th, Clockwise = bu < 0,
                    CenterPoint = cen, Ang0 = Math.Atan2(a.Y - cen.Y, a.X - cen.X),
                });
                s += len;
            }
            civ.Db.Civil.Add(al);
            return al.ObjectId;
        }

        /// Ponto e direção (unitária) na distância à origem 'st'.
        (Point2d p, Vector2d t) Em(double st)
        {
            if (Entities.Count == 0 || st < -1e-6 || st > EndingStation + 1e-6) throw new PointNotOnEntityException();
            var e = Entities.EntityAtStation(Math.Min(Math.Max(st, 0), EndingStation)) ?? Entities[^1];
            double ds = st - e.StartStation;
            if (e is AlignmentArc ar)
            {
                double sg = ar.Clockwise ? -1 : 1, ang = ar.Ang0 + sg * ds / ar.Radius;
                var p = new Point2d(ar.CenterPoint.X + ar.Radius * Math.Cos(ang), ar.CenterPoint.Y + ar.Radius * Math.Sin(ang));
                return (p, new Vector2d(-Math.Sin(ang), Math.Cos(ang)) * sg);
            }
            var u = (e.EndPoint - e.StartPoint).GetNormal();
            return (e.StartPoint + u * ds, u);
        }

        public void PointLocation(double st, double off, ref double x, ref double y)
        {
            var (p, t) = Em(st);
            x = p.X + t.Y * off; y = p.Y - t.X * off;     // direita = (t.Y, -t.X)
        }
        public void PointLocation(double st, double off, double tol, ref double x, ref double y, ref double z) { PointLocation(st, off, ref x, ref y); z = 0; }

        public void StationOffset(double x, double y, ref double st, ref double off)
        {
            double melhor = double.MaxValue; var q = new Point2d(x, y);
            foreach (var e in Entities)
            {
                double s, dist; Point2d p; Vector2d t;
                if (e is AlignmentArc ar)
                {
                    double sg = ar.Clockwise ? -1 : 1, ang = Math.Atan2(y - ar.CenterPoint.Y, x - ar.CenterPoint.X);
                    double da = (ang - ar.Ang0) * sg; while (da < 0) da += 2 * Math.PI; while (da > 2 * Math.PI) da -= 2 * Math.PI;
                    if (da > ar.Delta) da = (da - ar.Delta) < (2 * Math.PI - da) ? ar.Delta : 0;
                    s = e.StartStation + da * ar.Radius;
                }
                else
                {
                    var u = (e.EndPoint - e.StartPoint); double L = u.Length; u = u / L;
                    s = e.StartStation + Math.Max(0, Math.Min(L, (q - e.StartPoint).DotProduct(u)));
                }
                (p, t) = Em(s); dist = p.GetDistanceTo(q);
                if (dist < melhor)
                {
                    melhor = dist; st = s;
                    double lado = t.X * (y - p.Y) - t.Y * (x - p.X);       // > 0 à esquerda
                    off = lado > 0 ? -dist : dist;
                }
            }
            if (melhor == double.MaxValue) throw new PointNotOnEntityException();
        }

        public Station[] GetStationSet(StationTypes tipo)
        {
            var l = new List<Station>();
            for (int i = 0; i < Entities.Count; i++)
            {
                var e = Entities[i];
                var tp = i == 0 ? AlignmentGeometryPointStationType.AlignmentBeginning
                       : (Entities[i - 1] is AlignmentArc ? (e is AlignmentArc ? AlignmentGeometryPointStationType.CurveCurveIntersect : AlignmentGeometryPointStationType.CurveTangentIntersect)
                       : (e is AlignmentArc ? AlignmentGeometryPointStationType.TangentCurveIntersect : AlignmentGeometryPointStationType.TangentTangentIntersect));
                l.Add(new Station { RawStation = e.StartStation, GeometryStationType = tp, Location = new Point3d(e.StartPoint.X, e.StartPoint.Y, 0) });
                // como no Civil 3D: o ponto médio de cada curva também é um ponto geométrico
                if (e is AlignmentArc) { double sm = (e.StartStation + e.EndStation) / 2, x = 0, y = 0; PointLocation(sm, 0, ref x, ref y); l.Add(new Station { RawStation = sm, GeometryStationType = AlignmentGeometryPointStationType.CurveMidpoint, Location = new Point3d(x, y, 0) }); }
            }
            if (Entities.Count > 0) l.Add(new Station { RawStation = EndingStation, GeometryStationType = AlignmentGeometryPointStationType.AlignmentEnd, Location = new Point3d(Entities[^1].EndPoint.X, Entities[^1].EndPoint.Y, 0) });
            return l.ToArray();
        }
        public Station[] GetStationSet(StationTypes tipo, double maior, double menor) => GetStationSet(tipo);

        public ObjectIdCollection GetProfileViewIds() => new();
        public ObjectIdCollection GetProfileIds() => new();
    }
}
