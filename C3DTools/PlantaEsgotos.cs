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
    /// Planta da rede de esgotos para a escala de impressão (1/200 por defeito): coletores com sentido de
    /// escoamento e etiqueta (DN, comprimento, inclinação) e caixas com nome, cota de tampa, cota de soleira
    /// e profundidade. Tudo na layer C-PLANTA-ESGOTOS, refeita em cada C3DESGOTOS.
    /// </summary>
    public static class PlantaEsgotos
    {
        public static string Layer => TipoRede.Atual.LayerPlanta;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        const short CorTexto = 7, CorAviso = 1;
        static short CorColetor => TipoRede.Atual.Cor;

        public static void Desenhar(Database db, Transaction tr, List<Coletor> cols, CriteriosEsgotos c, ObjectId estilo)
        {
            double P = c.EscalaPlanta / 1000.0;     // m de desenho por mm de papel
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var layerId = GarantirLayer(db, tr, Layer, CorColetor);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Entity)))) continue;
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead);
                if (e.LayerId == layerId) { e.UpgradeOpen(); e.Erase(); }
            }

            void Add(Entity e, short cor, LineWeight lw = LineWeight.ByLayer)
            {
                e.Layer = Layer; e.Color = Color.FromColorIndex(ColorMethod.ByAci, cor);
                if (lw != LineWeight.ByLayer) e.LineWeight = lw;
                ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true);
            }
            DBText Texto(string s, Point3d p, double h, double rot, AttachmentPoint at, short cor = CorTexto)
            {
                var t = new DBText { TextString = s, Height = h, Rotation = rot, TextStyleId = estilo, Position = p };
                t.Justify = at; t.AlignmentPoint = p;
                Add(t, cor); t.AdjustAlignment(db);
                return t;
            }
            // ângulo legível (texto nunca de pernas para o ar)
            double Legivel(double a) { while (a > Math.PI / 2) a -= Math.PI; while (a <= -Math.PI / 2) a += Math.PI; return a; }

            double r = c.DiametroCaixa / 2;
            // zonas ocupadas (quadriláteros em planta): coletores, caixas e etiquetas já postas
            var ocupadas = new List<Point2d[]>();
            var etiqTrocos = new List<(Point3d a, Vector3d u, double L, string s)>();

            // ---- coletores
            foreach (var col in cols)
                foreach (var t in col.Trocos)
                {
                    var a = new Point3d(t.De.X, t.De.Y, 0); var b = new Point3d(t.Para.X, t.Para.Y, 0);
                    var v = b - a; double L = v.Length; if (L < 2 * r + 0.01) continue;
                    var u = v / L;
                    Add(new Line(a + u * r, b - u * r), CorColetor, LineWeight.LineWeight050);
                    ocupadas.Add(Segmento(a + u * r, b - u * r, 0.4 * P));

                    // seta do sentido de escoamento
                    var n = new Vector3d(-u.Y, u.X, 0);
                    var pS = a + u * (L * 0.22);
                    double cs = 3.0 * P, ls = 0.9 * P;
                    var tip = pS + u * cs / 2; var tras = pS - u * cs / 2;
                    var seta = new Solid(tip, tras + n * ls, tras - n * ls);
                    Add(seta, CorColetor);

                    etiqTrocos.Add((a, u, L, $"{(TipoRede.Atual.EPluvial ? "PP" : "PVC")} DN{t.Diam.DN} - L={t.L.ToString("F2", C)} m - i={(t.Inc * 100).ToString("F2", C)}%"));
                }

            // ---- caixas (uma vez por nome)
            var caixas = new Dictionary<string, (No no, Vector3d dir, double soleira)>();
            foreach (var col in cols)
                for (int i = 0; i < col.Nos.Count; i++)
                {
                    var no = col.Nos[i];
                    var t = i < col.Trocos.Count ? col.Trocos[i] : col.Trocos[i - 1];
                    var d = new Vector3d(t.Para.X - t.De.X, t.Para.Y - t.De.Y, 0);
                    d = d.Length > 1e-6 ? d.GetNormal() : Vector3d.XAxis;
                    double sol = double.PositiveInfinity;
                    if (i > 0) sol = Math.Min(sol, col.Trocos[i - 1].SolFim);
                    if (i < col.Trocos.Count) sol = Math.Min(sol, col.Trocos[i].SolIni);
                    if (caixas.TryGetValue(no.Nome, out var ja))
                        caixas[no.Nome] = (ja.no, ja.dir, Math.Min(ja.soleira, sol));
                    else caixas[no.Nome] = (no, d, sol);
                }

            foreach (var (nome, (no, dir, sol)) in caixas)
            {
                var cpt = new Point3d(no.X, no.Y, 0);
                Add(new Circle(cpt, Vector3d.ZAxis, r), CorTexto, LineWeight.LineWeight035);
                Add(new Circle(cpt, Vector3d.ZAxis, r * 0.6), CorTexto, LineWeight.LineWeight018);
                ocupadas.Add(Retangulo(cpt.X - r - 0.3 * P, cpt.Y - r - 0.3 * P, cpt.X + r + 0.3 * P, cpt.Y + r + 0.3 * P));
            }

            int Colisoes(IEnumerable<Point2d[]> qs) => qs.Sum(q => ocupadas.Count(o => Sobrepoe(q, o)));

            // etiqueta de um coletor: paralela, a meio e de um dos lados; se não couber, afasta-se do tubo
            void EtiquetaTroco((Point3d a, Vector3d u, double L, string s) e)
            {
                double ang = Legivel(Math.Atan2(e.u.Y, e.u.X));
                var ut = new Vector3d(Math.Cos(ang), Math.Sin(ang), 0);
                var nl = new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
                double w = Folhas.LarguraTexto(e.s, 1.8 * P) * 0.85, h = 1.8 * P;
                var cands = new List<(Point3d p, AttachmentPoint at, Point2d[] q)>();
                // ao longo do tubo; num troço curto o texto pode deslizar para lá das caixas
                var desl = new List<double> { 0.58, 0.45, 0.70, 0.30, 0.85 }.Select(f => e.L * f).ToList();
                if (w > e.L - 2 * r) desl.AddRange(new[] { 0.5 * e.L + w / 2 + r, 0.5 * e.L - w / 2 - r, e.L + w / 2 + r, -w / 2 - r });
                foreach (var dist in new[] { 1.2, 3.5, 6.0, 9.0 })
                    foreach (var s in desl)
                        foreach (var lado in new[] { 1, -1 })
                        {
                            var p = e.a + e.u * s + nl * (lado * dist * P);
                            var q = Caixa(p, ut, nl, -w / 2, w / 2, lado > 0 ? 0 : -h, lado > 0 ? h : 0);
                            cands.Add((p, lado > 0 ? AttachmentPoint.BottomCenter : AttachmentPoint.TopCenter, q));
                        }
                var m = cands.Select((k, i) => (k, n: Colisoes(new[] { k.q }), i)).OrderBy(z => z.n).ThenBy(z => z.i).First().k;
                Texto(e.s, m.p, 1.8 * P, ang, m.at);
                ocupadas.Add(m.q);
            }

            // primeiro os coletores em que o texto cabe ao longo do tubo, depois as caixas, por fim os troços curtos
            var curtos = etiqTrocos.Where(e => Folhas.LarguraTexto(e.s, 1.8 * P) * 0.85 > e.L - 2 * r).ToList();
            foreach (var e in etiqTrocos.Except(curtos)) EtiquetaTroco(e);

            foreach (var (nome, (no, dir, sol)) in caixas)
            {
                var cpt = new Point3d(no.X, no.Y, 0);
                string[] lin = { $"CT {no.Rasante.ToString("F2", C)}", $"CS {sol.ToString("F2", C)}", $"h = {(no.Rasante - sol).ToString("F2", C)}" };
                double wt = Math.Max(Folhas.LarguraTexto(nome, 2.5 * P), lin.Max(s => Folhas.LarguraTexto(s, 1.8 * P))) * 0.85;

                // direção preferida: à direita do sentido de escoamento (o texto do coletor fica do outro lado);
                // depois rodando de 45° em 45° e com chamadas mais compridas
                var nr = new Vector3d(dir.Y, -dir.X, 0);
                (Point3d p1, Point3d p2, Point3d p3, Point3d tx, bool esq, Point2d[][] qs) Cand(Vector3d w, double len, bool esq)
                {
                    var p1 = cpt + w * r; var p2 = cpt + w * (r + len * P);
                    var p3 = p2 + new Vector3d(esq ? -2 * P : 2 * P, 0, 0);
                    var tx = p3 + new Vector3d(esq ? -0.8 * P : 0.8 * P, 0, 0);
                    double x0 = esq ? tx.X - wt : tx.X, x1 = esq ? tx.X : tx.X + wt;
                    var caixa = Retangulo(x0 - 0.4 * P, tx.Y - 8.6 * P, x1 + 0.4 * P, tx.Y + 3.7 * P);
                    return (p1, p2, p3, tx, esq, new[] { caixa, Segmento(cpt + w * (r + 0.6 * P), p2, 0.2 * P), Segmento(p2, p3, 0.2 * P) });
                }
                var cands = new List<(Point3d p1, Point3d p2, Point3d p3, Point3d tx, bool esq, Point2d[][] qs)>();
                foreach (var len in new[] { 7.0, 11.0, 16.0 })
                    foreach (var rot in new[] { 0, -45, 45, -90, 90, -135, 135, 180 })
                    {
                        var w = nr.RotateBy(rot * Math.PI / 180, Vector3d.ZAxis);
                        bool esqPref = w.X < -0.2;
                        cands.Add(Cand(w, len, esqPref));
                        if (Math.Abs(w.X) <= 0.2) cands.Add(Cand(w, len, !esqPref));   // chamada quase vertical: os dois lados
                    }
                var m = cands.Select((k, i) => (k, n: Colisoes(k.qs), i)).OrderBy(z => z.n).ThenBy(z => z.i).First().k;
                ocupadas.AddRange(m.qs);

                Add(new Line(m.p1, m.p2), CorTexto, LineWeight.LineWeight013);
                Add(new Line(m.p2, m.p3), CorTexto, LineWeight.LineWeight013);
                var at = m.esq ? AttachmentPoint.BottomRight : AttachmentPoint.BottomLeft;
                var atL = m.esq ? AttachmentPoint.TopRight : AttachmentPoint.TopLeft;
                Texto(nome, m.tx + new Vector3d(0, 0.8 * P, 0), 2.5 * P, 0, at);
                for (int i = 0; i < lin.Length; i++)
                    Texto(lin[i], m.tx - new Vector3d(0, (0.8 + 2.8 * i) * P, 0), 1.8 * P, 0, atL);
            }

            foreach (var e in curtos) EtiquetaTroco(e);

            // ---- ligação à rede pública
            var princ = cols.FirstOrDefault(k => k.Recetor == null && k.CotaLigacao != null);
            if (princ != null)
            {
                var no = princ.Nos.Last();
                var cpt = new Point3d(no.X, no.Y, 0);
                var t = princ.Trocos.Last();
                var u = new Vector3d(t.Para.X - t.De.X, t.Para.Y - t.De.Y, 0).GetNormal();
                var p2 = cpt + u * (r + 10 * P);
                Add(new Line(cpt + u * r, p2), CorAviso, LineWeight.LineWeight035);
                Add(new Solid(p2 + u * 1.5 * P, p2 + new Vector3d(-u.Y, u.X, 0) * 0.9 * P, p2 - new Vector3d(-u.Y, u.X, 0) * 0.9 * P), CorAviso);
                var pt = p2 + u * 3 * P;
                bool esq = u.X < 0;
                var at = esq ? AttachmentPoint.BottomRight : AttachmentPoint.BottomLeft;
                Texto(TipoRede.Atual.TextoLigacao, pt, 2.2 * P, 0, at, CorAviso);
                Texto((princ.LigacaoImposta ? $"cota de soleira imposta ({c.EntidadeLigacao}): " : "cota de soleira proposta: ") + princ.CotaLigacao.Value.ToString("F2", C),
                      pt - new Vector3d(0, 1.2 * P, 0), 1.8 * P, 0, esq ? AttachmentPoint.TopRight : AttachmentPoint.TopLeft, CorAviso);
            }
        }

        static Point2d[] Retangulo(double x0, double y0, double x1, double y1) =>
            new[] { new Point2d(x0, y0), new Point2d(x1, y0), new Point2d(x1, y1), new Point2d(x0, y1) };

        /// Retângulo no referencial (origem, eixo u, eixo n), entre x0..x1 ao longo de u e y0..y1 ao longo de n.
        static Point2d[] Caixa(Point3d o, Vector3d u, Vector3d n, double x0, double x1, double y0, double y1)
        {
            Point2d P(double x, double y) => new Point2d(o.X + u.X * x + n.X * y, o.Y + u.Y * x + n.Y * y);
            return new[] { P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1) };
        }

        /// Segmento engrossado (meia espessura e) como quadrilátero.
        static Point2d[] Segmento(Point3d a, Point3d b, double e)
        {
            var v = b - a; double L = v.Length; if (L < 1e-9) v = Vector3d.XAxis; else v /= L;
            return Caixa(a, v, new Vector3d(-v.Y, v.X, 0), 0, L, -e, e);
        }

        /// Sobreposição de dois quadriláteros convexos (eixos separadores).
        static bool Sobrepoe(Point2d[] a, Point2d[] b)
        {
            foreach (var q in new[] { a, b })
                for (int i = 0; i < q.Length; i++)
                {
                    var e = q[(i + 1) % q.Length] - q[i];
                    double nx = -e.Y, ny = e.X;
                    double amin = double.MaxValue, amax = double.MinValue, bmin = double.MaxValue, bmax = double.MinValue;
                    foreach (var p in a) { double d = p.X * nx + p.Y * ny; amin = Math.Min(amin, d); amax = Math.Max(amax, d); }
                    foreach (var p in b) { double d = p.X * nx + p.Y * ny; bmin = Math.Min(bmin, d); bmax = Math.Max(bmax, d); }
                    if (amax <= bmin || bmax <= amin) return false;
                }
            return true;
        }

        internal static ObjectId GarantirLayer(Database db, Transaction tr, string nome, short cor, bool desligada = false)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(nome))
            {
                var id0 = lt[nome];
                if (desligada) { var l = (LayerTableRecord)tr.GetObject(id0, OpenMode.ForWrite); l.IsOff = true; }
                return id0;
            }
            lt.UpgradeOpen();
            var ltr = new LayerTableRecord { Name = nome, Color = Color.FromColorIndex(ColorMethod.ByAci, cor), IsOff = desligada };
            var id = lt.Add(ltr);
            tr.AddNewlyCreatedDBObject(ltr, true);
            return id;
        }
    }
}
