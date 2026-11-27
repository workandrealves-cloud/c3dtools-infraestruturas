using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Civil.DatabaseServices.Styles;

namespace C3DTools
{
    /// <summary>
    /// Apresentação dos perfis longitudinais: escala de anotação, estilo em português,
    /// empilhamento e guitarra (tabela de dados por baixo de cada perfil).
    /// </summary>
    public class Apresentacao
    {
        const string NomeEstilo = "C3DTools PL";
        const string EstiloTexto = "C3D_ARIAL";
        const double Exagero = 10.0;      // exagero vertical
        const int EscalaH = 1000;         // escala horizontal 1:1000
        const double AltLinha = 10.0;     // altura de cada linha da guitarra (m no desenho = 10 mm a 1:1000)
        const double AltTexto = 2.0;      // texto dos valores
        const double AltTitulo = 2.5;     // texto dos títulos das linhas
        const double LargCabecalho = 55.0;
        const double IntervaloTerreno = 20.0;
        static readonly CultureInfo PT = CultureInfo.GetCultureInfo("pt-PT");

        [CommandMethod("C3DPERFIS")]
        public void ComandoPerfis()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            try { AtualizarPerfis(doc, doc.Editor); }
            catch (System.Exception ex) { doc.Editor.WriteMessage($"\nERRO C3DPERFIS: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
        }

        public static void AtualizarPerfis(Document doc, Editor ed)
        {
            var db = doc.Database;
            var civ = CivilApplication.ActiveDocument;

            // 1. escala de anotação, estilo de texto e estilo dos perfis
            using (var tr = db.TransactionManager.StartTransaction())
            {
                // desenhos que não vêm do template métrico podem estar em pés -> textos 1000x maiores
                var uz = civ.Settings.DrawingSettings.UnitZoneSettings;
                ed.WriteMessage($"\nUnidades Civil 3D: {uz.DrawingUnits}, escala {uz.DrawingScale}, CANNOSCALE {db.Cannoscale.Name}");
                if (uz.DrawingUnits != Autodesk.Civil.Settings.DrawingUnitType.Meters)
                {
                    uz.DrawingUnits = Autodesk.Civil.Settings.DrawingUnitType.Meters;
                    ed.WriteMessage(" -> unidades alteradas para METROS");
                }
                DefinirEscalaAnotacao(db, ed);
                var txtId = GarantirEstiloTexto(db, tr);
                var estiloId = GarantirEstiloPerfil(civ, tr, ed);
                foreach (var pv in TodosPerfis(civ, tr, OpenMode.ForWrite)) pv.StyleId = estiloId;
                tr.Commit();
            }

            // 2. empilhar perfis (cada um com espaço para a sua guitarra) e desenhar guitarras
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var txtId = GarantirEstiloTexto(db, tr);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var perfis = TodosPerfis(civ, tr, OpenMode.ForWrite).OrderByDescending(p => p.Location.Y).ToList();
                if (perfis.Count == 0) { ed.WriteMessage("\nSem perfis longitudinais no desenho."); return; }

                double? yTopoSeguinte = null;
                double x0 = perfis[0].Location.X;
                foreach (var pv in perfis)
                {
                    var al = (Alignment)tr.GetObject(pv.AlignmentId, OpenMode.ForRead);
                    var dados = RecolherDados(civ, tr, al);
                    int linhas = dados.TemRede ? 7 : 2;
                    double altGuitarra = 12 + linhas * AltLinha;

                    // posição: cantos do quadro do perfil
                    Canto(pv, pv.StationStart, pv.ElevationMin, out var xMin, out var yMin);
                    Canto(pv, pv.StationStart, pv.ElevationMax, out _, out var yMax);
                    double altQuadro = yMax - yMin;
                    if (yTopoSeguinte.HasValue)
                    {
                        // topo do quadro (com título) fica abaixo da guitarra do anterior
                        double yMinDesejado = yTopoSeguinte.Value - 25 - altQuadro;
                        var desloc = new Vector3d(x0 - xMin, yMinDesejado - yMin, 0);
                        pv.Location = pv.Location + desloc;
                        Canto(pv, pv.StationStart, pv.ElevationMin, out xMin, out yMin);
                    }
                    yTopoSeguinte = yMin - altGuitarra - 30;

                    DesenharGuitarra(db, tr, ms, txtId, pv, al, dados, yMin);
                }
                tr.Commit();
            }
            ed.WriteMessage($"\nPerfis atualizados: escala 1:{EscalaH} (H) / 1:{EscalaH / Exagero:F0} (V), estilo '{NomeEstilo}', guitarras desenhadas.");
            ed.Regen();
        }

        // ---------------- dados ----------------

        class DadosPerfil
        {
            public Profile Terreno;
            public bool TemRede;
            public List<(double km, string nome, double terreno, double soleira)> Caixas = new();
            public List<(double kmIni, double kmFim, double inc, double dInt, string nome)> Tubos = new();
        }

        static DadosPerfil RecolherDados(CivilDocument civ, Transaction tr, Alignment al)
        {
            var d = new DadosPerfil();
            foreach (ObjectId id in al.GetProfileIds())
            {
                var p = (Profile)tr.GetObject(id, OpenMode.ForRead);
                if (p.ProfileType == ProfileType.EG) { d.Terreno = p; break; }
            }

            foreach (ObjectId nid in civ.GetPipeNetworkIds())
            {
                var rede = (Network)tr.GetObject(nid, OpenMode.ForRead);
                if (rede.ReferenceAlignmentId != al.ObjectId) continue;

                var invertPorCaixa = new Dictionary<ObjectId, double>();
                foreach (ObjectId pid in rede.GetPipeIds())
                {
                    var p = (Pipe)tr.GetObject(pid, OpenMode.ForRead);
                    double r = p.InnerDiameterOrWidth / 2;
                    double sIni = p.StartPoint.Z - r, sFim = p.EndPoint.Z - r;
                    void Min(ObjectId s, double v) { if (!s.IsNull) invertPorCaixa[s] = invertPorCaixa.TryGetValue(s, out var o) ? Math.Min(o, v) : v; }
                    Min(p.StartStructureId, sIni);
                    Min(p.EndStructureId, sFim);
                    double k1 = Km(al, p.StartPoint), k2 = Km(al, p.EndPoint);
                    d.Tubos.Add((Math.Min(k1, k2), Math.Max(k1, k2), Math.Abs(sIni - sFim) / p.Length2DCenterToCenter, p.InnerDiameterOrWidth, p.Name));
                }
                foreach (ObjectId sid in rede.GetStructureIds())
                {
                    var s = (Structure)tr.GetObject(sid, OpenMode.ForRead);
                    double sol = invertPorCaixa.TryGetValue(sid, out var v) ? v : s.SumpElevation;
                    d.Caixas.Add((Km(al, s.Location), s.Name, s.RimElevation, sol));
                }
                d.TemRede = d.Caixas.Count > 0;
                break;
            }
            d.Caixas.Sort((a, b) => a.km.CompareTo(b.km));
            d.Tubos.Sort((a, b) => a.kmIni.CompareTo(b.kmIni));
            return d;
        }

        static double Km(Alignment al, Point3d p)
        {
            double st = 0, off = 0;
            al.StationOffset(p.X, p.Y, ref st, ref off);
            return st;
        }

        // ---------------- guitarra ----------------

        static void DesenharGuitarra(Database db, Transaction tr, BlockTableRecord ms, ObjectId txtId,
                                     ProfileView pv, Alignment al, DadosPerfil d, double yQuadro)
        {
            string layer = ("C-GUITARRA-" + pv.Name).Replace(":", "").Replace("/", "-");
            var layerId = GarantirLayer(db, tr, layer, 7);
            // apagar guitarra anterior deste perfil
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Autodesk.AutoCAD.DatabaseServices.Entity)))) continue;
                var e = (Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(id, OpenMode.ForRead);
                if (e.LayerId == layerId) { e.UpgradeOpen(); e.Erase(); }
            }

            Canto(pv, pv.StationStart, pv.ElevationMin, out var xIni, out _);
            Canto(pv, pv.StationEnd, pv.ElevationMin, out var xFim, out _);
            double X(double km) { Canto(pv, km, pv.ElevationMin, out var x, out _); return x; }

            double yTopo = yQuadro - 12;
            var titulos = d.TemRede
                ? new[] { "CAIXAS DE VISITA", "COTAS DO TERRENO (m)", "COTAS DE SOLEIRA (m)", "PROFUNDIDADES (m)",
                          "DISTÂNCIAS PARCIAIS (m)", "DISTÂNCIAS À ORIGEM (m)", "COLETOR: i (%) / DN" }
                : new[] { "COTAS DO TERRENO (m)", "DISTÂNCIAS À ORIGEM (m)" };
            int n = titulos.Length;
            double yBase = yTopo - n * AltLinha;
            double xCab = xIni - LargCabecalho;
            double Ymeio(int linha) => yTopo - (linha + 0.5) * AltLinha;

            // quadro e linhas
            for (int i = 0; i <= n; i++)
                Linha(tr, ms, layer, new Point3d(xCab, yTopo - i * AltLinha, 0), new Point3d(xFim, yTopo - i * AltLinha, 0), (short)(i == 0 || i == n ? 7 : 8));
            Linha(tr, ms, layer, new Point3d(xCab, yTopo, 0), new Point3d(xCab, yBase, 0), 7);
            Linha(tr, ms, layer, new Point3d(xIni, yTopo, 0), new Point3d(xIni, yBase, 0), 7);
            Linha(tr, ms, layer, new Point3d(xFim, yTopo, 0), new Point3d(xFim, yBase, 0), 7);
            for (int i = 0; i < n; i++)
                Texto(tr, ms, layer, txtId, titulos[i], new Point3d(xCab + 2, Ymeio(i), 0), AltTitulo, 0, AttachmentPoint.MiddleLeft);

            if (d.TemRede)
            {
                foreach (var c in d.Caixas)
                {
                    double x = X(c.km);
                    Linha(tr, ms, layer, new Point3d(x, yTopo, 0), new Point3d(x, yTopo - 6 * AltLinha, 0), 8);
                    // linha de chamada do quadro do perfil até à guitarra
                    Linha(tr, ms, layer, new Point3d(x, yQuadro, 0), new Point3d(x, yTopo, 0), 8);
                    Texto(tr, ms, layer, txtId, c.nome, new Point3d(x, Ymeio(0), 0), AltTexto, 0, AttachmentPoint.MiddleCenter);
                    TextoV(tr, ms, layer, txtId, c.terreno.ToString("F2", PT), x, Ymeio(1));
                    TextoV(tr, ms, layer, txtId, c.soleira.ToString("F2", PT), x, Ymeio(2));
                    TextoV(tr, ms, layer, txtId, (c.terreno - c.soleira).ToString("F2", PT), x, Ymeio(3));
                    TextoV(tr, ms, layer, txtId, (c.km - al.StartingStation).ToString("F2", PT), x, Ymeio(5));
                }
                foreach (var t in d.Tubos)
                {
                    double xm = (X(t.kmIni) + X(t.kmFim)) / 2;
                    Texto(tr, ms, layer, txtId, (t.kmFim - t.kmIni).ToString("F2", PT), new Point3d(xm, Ymeio(4), 0), AltTexto, 0, AttachmentPoint.MiddleCenter);
                    int dn = (int)Math.Round(DnComercial(t.dInt));
                    Texto(tr, ms, layer, txtId, $"i={(t.inc * 100).ToString("F2", PT)}%  PVC DN{dn}", new Point3d(xm, Ymeio(6), 0), AltTexto, 0, AttachmentPoint.MiddleCenter);
                    // seta do sentido de escoamento não é necessária: a inclinação já o indica
                }
            }
            else if (d.Terreno != null)
            {
                var kms = new List<double>();
                for (double k = Math.Ceiling(pv.StationStart / IntervaloTerreno) * IntervaloTerreno; k < pv.StationEnd - 1; k += IntervaloTerreno)
                    if (k >= al.StartingStation && k <= al.EndingStation) kms.Add(k);
                kms.Add(al.EndingStation);
                foreach (var k in kms.Where(k => k >= al.StartingStation))
                {
                    double x = X(k);
                    Linha(tr, ms, layer, new Point3d(x, yTopo, 0), new Point3d(x, yTopo - 0.25 * AltLinha, 0), 8);
                    double z;
                    try { z = d.Terreno.ElevationAt(k); } catch { continue; }
                    TextoV(tr, ms, layer, txtId, z.ToString("F2", PT), x, Ymeio(0));
                    TextoV(tr, ms, layer, txtId, (k - al.StartingStation).ToString("F2", PT), x, Ymeio(1));
                }
            }
        }

        /// Diâmetro exterior comercial (PVC) a partir do diâmetro interior.
        static double DnComercial(double dInt)
        {
            var tab = new CriteriosEsgotos().Diametros;
            return tab.OrderBy(t => Math.Abs(t.DInt - dInt)).First().DN;
        }

        // ---------------- estilos ----------------

        static void DefinirEscalaAnotacao(Database db, Editor ed)
        {
            string nome = $"1:{EscalaH}";
            var occ = db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");
            AnnotationScale escala = null;
            // Desenho em metros e papel em mm: 1:1000 corresponde a 1 mm de papel = 1 m de desenho
            // (PaperUnits = DrawingUnits). Procurar pelo nome - procurar pela razão 1000 apanhava a 1:1000000.
            foreach (ObjectContext ctx in occ)
                if (ctx is AnnotationScale a && a.Name == nome) { escala = a; break; }
            if (escala == null)
            {
                escala = new AnnotationScale { Name = nome, PaperUnits = 1, DrawingUnits = 1 };
                occ.AddContext(escala);
            }
            db.Cannoscale = escala;
            ed.WriteMessage($"\nEscala de anotacao: {escala.Name} ({escala.PaperUnits} papel : {escala.DrawingUnits} desenho)");
        }

        internal static ObjectId GarantirEstiloTexto(Database db, Transaction tr)
        {
            var tt = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            if (tt.Has(EstiloTexto)) return tt[EstiloTexto];
            tt.UpgradeOpen();
            var ts = new TextStyleTableRecord { Name = EstiloTexto, FileName = "arial.ttf", XScale = 0.9 };
            var id = tt.Add(ts);
            tr.AddNewlyCreatedDBObject(ts, true);
            return id;
        }

        static ObjectId GarantirEstiloPerfil(CivilDocument civ, Transaction tr, Editor ed)
        {
            var col = civ.Styles.ProfileViewStyles;
            ObjectId id;
            string baseNome = "(existente)";
            if (col.Contains(NomeEstilo)) id = col[NomeEstilo];
            else
            {
                // estilo base do template métrico com grelha; senão o primeiro disponível
                var baseId = new[] { "Major Grids", "Full Grid", "Profile View" }.Where(col.Contains).Select(n => col[n]).FirstOrDefault();
                if (baseId.IsNull) baseId = col[0];
                var baseStyle = (ProfileViewStyle)tr.GetObject(baseId, OpenMode.ForRead);
                baseNome = baseStyle.Name;
                id = baseStyle.CopyAsSibling(NomeEstilo);
            }
            var st = (ProfileViewStyle)tr.GetObject(id, OpenMode.ForWrite);

            // as alturas de texto vêm do estilo base (template métrico); aqui só se traduz e uniformiza a fonte
            double atual = st.BottomAxis.MajorTickStyle.TextHeight;
            st.GraphStyle.VerticalExaggeration = Exagero;
            st.GraphStyle.TitleStyle.Text = "PERFIL LONGITUDINAL - <[Parent Alignment(CP)]>";
            TentarSet(() => st.GraphStyle.TitleStyle.TextStyle = EstiloTexto);

            foreach (var (ax, titulo) in new[] { (st.BottomAxis, "Distância (m)"), (st.TopAxis, ""), (st.LeftAxis, "Cotas (m)"), (st.RightAxis, "Cotas (m)") })
            {
                TentarSet(() => ax.TitleStyle.Text = titulo);
                TentarSet(() => ax.TitleStyle.TextStyle = EstiloTexto);
                TentarSet(() => ax.MajorTickStyle.TextStyle = EstiloTexto);
                TentarSet(() => ax.MinorTickStyle.TextStyle = EstiloTexto);
            }
            // eixo superior sem etiquetas (a guitarra já tem as distâncias)
            TentarSet(() => st.TopAxis.ShowTickAndLabel = false);
            ed.WriteMessage($"\nEstilo '{NomeEstilo}' (base: {baseNome}), altura texto eixos = {atual}");
            return id;
        }

        // ---------------- utilitários ----------------

        static List<ProfileView> TodosPerfis(CivilDocument civ, Transaction tr, OpenMode modo)
        {
            var lista = new List<ProfileView>();
            foreach (ObjectId aid in civ.GetAlignmentIds())
            {
                var al = (Alignment)tr.GetObject(aid, OpenMode.ForRead);
                foreach (ObjectId pid in al.GetProfileViewIds())
                    lista.Add((ProfileView)tr.GetObject(pid, modo));
            }
            return lista;
        }

        static void Canto(ProfileView pv, double km, double cota, out double x, out double y)
        {
            x = 0; y = 0;
            pv.FindXYAtStationAndElevation(km, cota, ref x, ref y);
        }

        static void Linha(Transaction tr, BlockTableRecord ms, string layer, Point3d a, Point3d b, short cor)
        {
            var l = new Line(a, b) { Layer = layer, Color = Color.FromColorIndex(ColorMethod.ByAci, cor) };
            ms.AppendEntity(l); tr.AddNewlyCreatedDBObject(l, true);
        }

        static void Texto(Transaction tr, BlockTableRecord ms, string layer, ObjectId estilo, string s, Point3d p, double h, double rot, AttachmentPoint just)
        {
            var t = new DBText { TextString = s, Height = h, Rotation = rot, Layer = layer, TextStyleId = estilo };
            t.Justify = just;
            t.AlignmentPoint = p;
            t.Position = p;
            ms.AppendEntity(t); tr.AddNewlyCreatedDBObject(t, true);
        }

        static void TextoV(Transaction tr, BlockTableRecord ms, string layer, ObjectId estilo, string s, double x, double y) =>
            Texto(tr, ms, layer, estilo, s, new Point3d(x - 0.4, y, 0), AltTexto, Math.PI / 2, AttachmentPoint.MiddleCenter);

        static ObjectId GarantirLayer(Database db, Transaction tr, string nome, short cor)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(nome)) return lt[nome];
            lt.UpgradeOpen();
            var ltr = new LayerTableRecord { Name = nome, Color = Color.FromColorIndex(ColorMethod.ByAci, cor) };
            var id = lt.Add(ltr);
            tr.AddNewlyCreatedDBObject(ltr, true);
            return id;
        }

        static void TentarSet(Action a) { try { a(); } catch { } }
    }
}
