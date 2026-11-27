using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using CivSurface = Autodesk.Civil.DatabaseServices.Surface;

namespace C3DTools
{
    /// <summary>
    /// C3DVIARIA: rasante do arruamento (automática ou com os vértices do ficheiro C3DTools_viaria.json),
    /// perfil de projeto no Civil 3D ("&lt;eixo&gt; - Rasante") e folhas do perfil longitudinal.
    /// </summary>
    public class Viaria
    {
        [CommandMethod("C3DVIARIA")]
        public void PerfilLongitudinal()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database; var ed = doc.Editor; var civ = CivilApplication.ActiveDocument;
            void Log(string m) => ed.WriteMessage("\n" + m);
            try
            {
                var c = CriteriosViaria.Carregar(Esgotos.PastaDoDesenho(doc), out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de criterios da viaria: {cfg}" : $"Criterios lidos de: {cfg}");

                using var tr = db.TransactionManager.StartTransaction();
                // um eixo "Estrada" ou vários "Estrada 1", "Estrada 2"... (uma polilinha por arruamento na layer EIXO_ESTRADA)
                var als = Esgotos.ProcurarColetores(civ, tr, c.Alinhamento);
                if (als.Count == 0) { Log($"AVISO: sem arruamentos novos (layer EIXO_ESTRADA vazia) - rede viaria nao calculada."); return; }
                CivSurface sup = null;
                foreach (ObjectId id in civ.GetSurfaceIds())
                {
                    var s = (CivSurface)tr.GetObject(id, OpenMode.ForRead);
                    if (s.Name == c.Superficie) sup = s;
                }
                if (sup == null) { Log($"ERRO: superficie '{c.Superficie}' nao existe."); return; }

                bool varias = als.Count > 1;
                if (varias)
                {
                    bool novo = false;
                    for (int k = 0; k < als.Count; k++)
                        if (!c.Vias.Any(v => v.Eixo.Equals(als[k].Name, StringComparison.OrdinalIgnoreCase)))
                        { c.Vias.Add(new ViaEixo { Eixo = als[k].Name, NomeVia = $"{c.NomeVia} {k + 1}" }); novo = true; }
                    if (novo) { c.Gravar(cfg); Log($"{als.Count} arruamentos: nome, cotas extremas e rasante de cada um em \"Vias\" no ficheiro de criterios."); }
                    // apaga de uma vez as folhas de todas as vias (cada via recria as suas)
                    Folhas.ApagarLayouts(tr, db, "PL_Viaria"); Folhas.ApagarLayouts(tr, db, "PT_Viaria");
                }
                var estilo = Apresentacao.GarantirEstiloTexto(db, tr);
                var g = sup.GetGeneralProperties();
                var caminhos = new List<List<Point2d>>();
                var pavimento = new List<(Alignment al, CriteriosViaria c, Rasante ras, double L)>();
                var resumo = new List<ResumoVia>();
                bool gravar = false;

                for (int k = 0; k < als.Count; k++)
                {
                    var al = als[k];
                    var via = varias ? c.Vias.First(v => v.Eixo.Equals(al.Name, StringComparison.OrdinalIgnoreCase)) : null;
                    var ci = varias ? c.Para(via) : c;
                    if (varias) Log($"--- {al.Name}: {ci.NomeVia} ---");

                    // 1. terreno ao longo do eixo, de metro a metro
                    double L = al.EndingStation - al.StartingStation;
                    var terreno = new List<(double s, double z)>();
                    for (double s = 0; s <= L + 1e-6; s = Math.Min(L, s + 1.0))
                    {
                        double x = 0, y = 0;
                        try { al.PointLocation(Math.Min(al.StartingStation + s, al.EndingStation - 1e-4), 0, ref x, ref y); } catch { if (s >= L) break; continue; }
                        try { terreno.Add((s, sup.FindElevationAtXY(x, y))); } catch { }
                        if (s >= L) break;
                    }
                    if (terreno.Count < 2) { Log($"ERRO: o eixo '{al.Name}' nao esta sobre a superficie."); continue; }

                    // 2. rasante. Entroncamentos: um arruamento que começa (ou acaba) sobre outro já calculado
                    //    parte da rasante desse arruamento nesse ponto (sem degrau no cruzamento).
                    var entronc = new List<(bool fim, double z, string outro, double km)>();
                    foreach (var (alj, _, rasj, _) in pavimento)
                        foreach (bool fim in new[] { false, true })
                        {
                            var pe = Esgotos.PontoEm(al, fim ? al.EndingStation : al.StartingStation);
                            var st = Esgotos.EstacaoSobre(alj, pe);
                            if (st == null || entronc.Any(e => e.fim == fim)) continue;
                            entronc.Add((fim, rasj.Cota(st.Value - alj.StartingStation), alj.Name, st.Value - alj.StartingStation));
                        }
                    foreach (var e in entronc)
                    {
                        if ((e.fim ? ci.CotaFim : ci.CotaInicio) != null) continue;
                        if (e.fim) ci.CotaFim = e.z; else ci.CotaInicio = e.z;
                        Log($"Entroncamento: {(e.fim ? "fim" : "inicio")} de '{al.Name}' a cota {e.z:F2} da rasante de '{e.outro}' (km {e.km:F2}).");
                    }
                    Rasante ras;
                    if (ci.Vertices != null && ci.Vertices.Count >= 2)
                    {
                        ras = Rasante.DeVertices(ci.Vertices, ci);
                        Log($"Rasante definida pelo projetista: {ras.V.Count} vertices (ficheiro de criterios).");
                    }
                    else
                    {
                        ras = Rasante.Automatica(terreno.Select(t => t.s).ToArray(), terreno.Select(t => t.z).ToArray(), ci);
                        Log($"Rasante automatica ajustada ao terreno: {ras.V.Count} vertices.");
                        // grava os vértices calculados para o projetista os poder afinar e voltar a correr
                        var vs = ras.V.Select(v => new VerticeRasante { Km = Math.Round(v.S, 2), Cota = Math.Round(v.Z, 2) }).ToList();
                        if (varias) via.Vertices = vs; else c.Vertices = vs;
                        gravar = true;
                    }
                    Log("Vertice   km        cota     i antes   i depois  L curva   raio");
                    foreach (var v in ras.V)
                        Log($"          {v.S,8:F2}  {v.Z,8:F2}  {v.I1 * 100,7:F2}%  {v.I2 * 100,7:F2}%  {v.L,7:F2}  {(v.R > 0 ? v.R.ToString("F0") : "-"),6}");
                    foreach (var a in ras.Avisos) Log("AVISO: " + a);
                    foreach (var e in entronc)
                    {
                        double zr = ras.Cota(e.fim ? ras.V[^1].S : ras.V[0].S);
                        if (Math.Abs(zr - e.z) > 0.05)
                            Log($"AVISO: no entroncamento com '{e.outro}' (km {e.km:F2}) a rasante de '{al.Name}' fica a {zr:F2} e a de '{e.outro}' a {e.z:F2} (degrau de {Math.Abs(zr - e.z):F2} m) - acertar os vertices.");
                    }

                    // 3. perfil de projeto no Civil 3D (substitui o anterior com o mesmo nome)
#if !LT
                    CriarPerfilCivil(civ, tr, al, ras, ed);
#endif

                    // 4. geometria em planta
                    var planta = new List<ElementoPlanta>();
                    for (int i = 0; i < al.Entities.Count; i++)
                    {
                        var e = al.Entities.GetEntityByOrder(i);
                        if (e is AlignmentArc arc)
                            planta.Add(new ElementoPlanta { S0 = arc.StartStation - al.StartingStation, S1 = arc.EndStation - al.StartingStation, Curva = true, Raio = arc.Radius, Delta = arc.Delta });
                        else if (e is AlignmentCurve cv)
                            planta.Add(new ElementoPlanta { S0 = cv.StartStation - al.StartingStation, S1 = cv.EndStation - al.StartingStation });
                    }

                    // 5. folhas: à direita de tudo o que já existe (incluindo as vias anteriores)
                    double xMax = g.MaximumCoordinateX;
                    foreach (ObjectId aid in civ.GetAlignmentIds())
                        foreach (ObjectId pvId in ((Alignment)tr.GetObject(aid, OpenMode.ForRead)).GetProfileViewIds())
                            try { xMax = Math.Max(xMax, ((Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(pvId, OpenMode.ForRead)).GeometricExtents.MaxPoint.X); } catch { }
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                    var camadas = k == 0 ? new[] { TipoRede.Domestica.LayerPerfil, TipoRede.Pluvial.LayerPerfil } : new[] { TipoRede.Domestica.LayerPerfil, TipoRede.Pluvial.LayerPerfil, PerfilViaria.Layer, DesenhoTransversais.Layer };
                    foreach (ObjectId id in ms)
                    {
                        if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Autodesk.AutoCAD.DatabaseServices.Entity)))) continue;
                        var e = (Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(id, OpenMode.ForRead);
                        if (camadas.Contains(e.Layer)) try { xMax = Math.Max(xMax, e.GeometricExtents.MaxPoint.X); } catch { }
                    }
                    var origem = new Point3d(xMax + 80, g.MinimumCoordinateY - 300, 0);
                    string suf = varias ? $"_E{k + 1}" : "";
                    new PerfilViaria(ci, ras, terreno, planta, L) { Prefixo = "PL_Viaria" + suf, Limpar = k == 0 }.Desenhar(db, tr, origem, estilo, Log);

                    // 6. perfis transversais: de IntervaloPerfis em IntervaloPerfis, extremos e pontos notáveis
                    double Ter(double s, double off)
                    {
                        double x = 0, y = 0;
                        al.PointLocation(Math.Min(Math.Max(al.StartingStation + s, al.StartingStation), al.EndingStation - 1e-4), off, ref x, ref y);
                        return sup.FindElevationAtXY(x, y);
                    }
                    Func<double, double?> TerrenoEm(double s) => off => { try { return Ter(s, off); } catch { return null; } };
                    var pks = new List<double>();
                    for (double s = 0; s < L - 1e-6; s += ci.IntervaloPerfis) pks.Add(s);
                    pks.Add(L);
                    foreach (var e in planta) { pks.Add(e.S0); pks.Add(e.S1); }
                    foreach (var v in ras.V) pks.Add(v.S);
                    pks = pks.Select(s => Math.Round(Math.Min(Math.Max(s, 0), L), 2)).Distinct().OrderBy(s => s).ToList();
                    // pontos notáveis a menos de 3 m de outro perfil não dão perfil próprio (os múltiplos do intervalo ficam)
                    var lista = new List<double>();
                    foreach (var s in pks)
                    {
                        bool redondo = Math.Abs(s / ci.IntervaloPerfis - Math.Round(s / ci.IntervaloPerfis)) < 1e-6 || Math.Abs(s - L) < 1e-6;
                        if (lista.Count > 0 && s - lista[^1] < 3)
                        {
                            if (redondo) lista[^1] = s;
                            continue;
                        }
                        lista.Add(s);
                    }
                    var secs = new List<Seccao>();
                    string pre = varias ? $"E{k + 1}." : "";
                    for (int q = 0; q < lista.Count; q++)
                        secs.Add(Transversais.Calcular($"{pre}P{q + 1}", lista[q], ras.Cota(lista[q]), TerrenoEm(lista[q]), ci.PerfilTipo));
                    var vols = Transversais.Volumes(secs);
                    Log($"Perfis transversais: {secs.Count}; escavacao {vols.Sum(v => v.ve):F1} m3, aterro {vols.Sum(v => v.va):F1} m3.");
                    resumo.Add(new ResumoVia
                    {
                        Eixo = al.Name, Nome = ci.NomeVia, Comprimento = L, NumPerfis = secs.Count,
                        Escavacao = vols.Sum(v => v.ve), Aterro = vols.Sum(v => v.va),
                        TerrenoMin = terreno.Min(t => t.z), TerrenoMax = terreno.Max(t => t.z),
                        Vertices = ras.V.Select(v => new ResumoVertice { Km = v.S, Cota = v.Z, IAntes = v.I1, IDepois = v.I2, LCurva = v.L, Raio = v.R }).ToList(),
                        Curvas = planta.Where(e => e.Curva).Select(e => new ResumoCurva { Km0 = e.S0, Km1 = e.S1, Raio = e.Raio, Delta = e.Delta * 180 / Math.PI }).ToList(),
                        Perfis = secs.Select(s => new ResumoPerfil { Nome = s.Nome, Km = s.S, CotaProjeto = s.CP, CotaTerreno = s.CT, AreaEscavacao = s.AE, AreaAterro = s.AA }).ToList(),
                        Avisos = ras.Avisos.ToList(),
                    });
                    new DesenhoTransversais(ci, secs) { Prefixo = "PT_Viaria" + suf, Limpar = k == 0 }.Desenhar(db, tr, new Point3d(origem.X, origem.Y - 260, 0), estilo, Log);
                    caminhos.Add(PlantaViaria.Desenhar(db, tr, al, ci, secs, planta, estilo, 200, Log, k == 0));
                    pavimento.Add((al, ci, ras, L));
                }
                if (gravar)
                {
                    c.Gravar(cfg);
                    Log("Vertices gravados no ficheiro de criterios: altera Km/Cota/Raio e volta a correr o C3DVIARIA para afinar.");
                    Log("(para voltar a rasante automatica, apaga a lista \"Vertices\" do ficheiro)");
                }
                if (pavimento.Count == 0) return;

                ResumoVia.Gravar(Esgotos.PastaDoDesenho(doc), resumo, Log);
                PerfilTipoDesenho.Desenhar(db, tr, c, estilo, Log);
                string titulo = varias ? $"Planta de traçado - {string.Join(" e ", pavimento.Select(p => p.c.NomeVia))}" : $"Planta de traçado - {c.NomeVia}";
                PlantaFaixas.Gerar(db, tr, "PL_Tracado_Viaria", c.Formato, PlantaFaixas.Com(c.Legenda, titulo), 200,
                                   caminhos, PlantaViaria.Simbologia(c), PlantaFaixas.OcultasExceto(PlantaViaria.Layer), estilo, Log);

                // 7. superfície do pavimento acabado (de 5 em 5 m): é a rasante para os esgotos
                CriarSuperficiePavimento(db, tr, civ, pavimento, c.SuperficiePavimento, Log);
                tr.Commit();
                Log("C3DVIARIA concluido.\n");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nERRO C3DVIARIA: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n");
            }
            finally { ModeloFolhas.Fechar(); }
        }

        static void CriarSuperficiePavimento(Database db, Transaction tr, CivilDocument civ, List<(Alignment al, CriteriosViaria c, Rasante ras, double L)> vias,
                                             string nome, Action<string> log)
        {
            try
            {
                foreach (ObjectId id in civ.GetSurfaceIds())
                {
                    var s = (CivSurface)tr.GetObject(id, OpenMode.ForRead);
                    if (s.Name == nome) { s.UpgradeOpen(); s.Erase(); }
                }
                var pts = new Point3dCollection();
                foreach (var (al, c, ras, L) in vias)
                {
                    var t = c.PerfilTipo;
                    for (double s = 0; s <= L + 1e-6; s = s + 5 > L && s < L ? L : s + 5)
                    {
                        // secção só com a plataforma (o terreno não interessa aqui)
                        var sec = Transversais.Calcular("", s, ras.Cota(s), _ => null, t);
                        foreach (var (off, z) in sec.Superficie)
                        {
                            double x = 0, y = 0;
                            try { al.PointLocation(Math.Min(al.StartingStation + s, al.EndingStation - 1e-4), off, ref x, ref y); } catch { continue; }
                            pts.Add(new Point3d(x, y, z));
                        }
                        if (s >= L) break;
                    }
                }
                var sid = TinSurface.Create(db, nome);
                var tin = (TinSurface)tr.GetObject(sid, OpenMode.ForWrite);
                tin.Layer = Folhas.GarantirLayer(db, tr, "C-SUPERFICIE-PAV", 8, true) == ObjectId.Null ? "0" : "C-SUPERFICIE-PAV";
                tin.AddVertices(pts);
                log($"Superficie '{nome}' criada ({pts.Count} pontos): o C3DESGOTOS passa a usa-la como rasante.");
            }
            catch (System.Exception ex) { log($"AVISO: superficie do pavimento nao criada ({ex.Message})."); }
        }

#if !LT
        static void CriarPerfilCivil(CivilDocument civ, Transaction tr, Alignment al, Rasante ras, Editor ed)
        {
            string nome = $"{al.Name} - Rasante";
            string passo = "inicio";
            try
            {
                passo = "apagar anterior";
                foreach (ObjectId id in al.GetProfileIds())
                {
                    var p = (Profile)tr.GetObject(id, OpenMode.ForRead);
                    if (p.Name == nome) { p.UpgradeOpen(); p.Erase(); }
                }
                passo = "layer";
                var layer = Folhas.GarantirLayer(al.Database, tr, "C-PERFIS", 1, true);
                passo = "criar perfil";
                var pid = Profile.CreateByLayout(nome, al.ObjectId, layer, civ.Styles.ProfileStyles[0], civ.Styles.LabelSetStyles.ProfileLabelSetStyles[0]);
                var prof = (Profile)tr.GetObject(pid, OpenMode.ForWrite);
                // os vértices entram primeiro todos sem concordância; as parábolas são acrescentadas depois
                double s0 = al.StartingStation, s1 = al.EndingStation;
                for (int k = 0; k < ras.V.Count; k++)
                {
                    passo = $"vertice {k}";
                    prof.PVIs.AddPVI(Math.Min(Math.Max(s0 + ras.V[k].S, s0), s1), ras.V[k].Z);
                }
                int curvas = 0;
                for (int k = 1; k < ras.V.Count - 1; k++)
                {
                    var v = ras.V[k];
                    if (v.L < 0.01) continue;
                    passo = $"concordancia {k}";
                    try
                    {
                        var pvi = prof.PVIs.GetPVIAt(s0 + v.S, v.Z);
                        prof.Entities.AddFreeSymmetricParabolaByPVIAndCurveLength(pvi, v.L);
                        curvas++;
                    }
                    catch (System.Exception ex) { ed.WriteMessage($"\nAVISO: concordancia no km {v.S:F2} nao criada no Civil 3D ({ex.Message})."); }
                }
                ed.WriteMessage($"\nPerfil Civil 3D '{nome}' criado ({ras.V.Count} vertices, {curvas} concordancias).");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nAVISO: perfil Civil 3D da rasante nao criado em '{passo}' ({ex.Message})."); }
        }
#endif
    }
}
