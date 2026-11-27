using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using AcEntity = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace C3DTools
{
    /// <summary>
    /// Fundo das plantas de especialidade: o levantamento e as outras peças ficam neutros (cinzentos, traço fino)
    /// e só a rede da especialidade fica a cor viva. Aplicado por viewport (sobreposições de layer), sem mudar
    /// as cores das layers no model space.
    ///   Ocultar  - ruído para a leitura da rede (quadrícula e moldura do levantamento, linhas de quebra, hachuras...)
    ///   Contexto - o que situa a obra: lancis, muros, edifícios, limites, topónimos (cinzento escuro, 0,18)
    ///   Neutro   - restante levantamento: curvas mestras, árvores, postes, textos (cinzento, 0,13)
    ///   Suave    - curvas secundárias e cotas dos pontos (cinzento claro, 0,09)
    /// </summary>
    public static class Fundo
    {
        public enum Classe { Ocultar, Contexto, Neutro, Suave }

        // nomes exatos e partes de nomes (maiúsculas); a parte depois de '|' nas layers de xrefs
        static readonly string[] OcultarExato = { "QUADRICULA", "MOLDURA", "MLD", "V-NODE", "DEFPOINTS", "TRAMA", "C-TINN-BNDY" };
        static readonly string[] OcultarParte = { "BOUNDARY", "LINHA_QUEBRA", "BREAKLINE", "CARIMBO", "GRELHA", "VIEWPORT", "VPORT", "ARQ-FOLHA" };
        static readonly string[] ContextoParte = { "LANCIL", "MURO", "EDIFIC", "LIMITE", "PARCELA", "LOTE", "PASSEIO", "REF_VIARIA", "VEDACAO",
                                                   "TOPONIMIA", "CAIXA_ESGOTO", "SUMIDOURO", "ALINHAMENTO", "CONSTRU", "MURETE", "PASSADICO", "ARQ-" };
        static readonly string[] SuaveParte = { "MINR", "MINOR", "SECUND", "NODE-TEXT", "COTA", "PONTO" };

        public static readonly short CorContexto = 8, CorNeutro = 252, CorSuave = 253;
        public static readonly LineWeight LwContexto = LineWeight.LineWeight018, LwNeutro = LineWeight.LineWeight013, LwSuave = LineWeight.LineWeight009;

        public static Classe De(string layer)
        {
            var u = layer.ToUpperInvariant(); int b = u.LastIndexOf('|'); if (b >= 0) u = u[(b + 1)..];
            if (OcultarExato.Contains(u) || OcultarParte.Any(u.Contains)) return Classe.Ocultar;
            if (ContextoParte.Any(u.Contains)) return Classe.Contexto;
            if (SuaveParte.Any(u.Contains)) return Classe.Suave;
            return Classe.Neutro;
        }

        /// Layers do plugin (redes, perfis, folhas) - nunca são fundo.
        static HashSet<string> LayersPlugin()
        {
            var s = new HashSet<string>(PlantaFaixas.OcultasExceto(), StringComparer.OrdinalIgnoreCase)
                { Folhas.LayerFolha, Folhas.LayerViewport, "C-PL-ESGOTOS", "C-PL-PLUVIAL", "C-PL-VIARIA", "C-PT-VIARIA", "C-PTT-VIARIA", "C-QC-AGUAS" };
            return s;
        }

        public static bool EPluginNome(string nome) => EPlugin(nome ?? "", LayersPlugin());

        static bool EPlugin(string nome, HashSet<string> plugin) =>
            plugin.Contains(nome) || nome.StartsWith("C-PLANTA", StringComparison.OrdinalIgnoreCase) || nome.StartsWith("C-DIAG", StringComparison.OrdinalIgnoreCase)
            || nome.StartsWith("C-PL-", StringComparison.OrdinalIgnoreCase) || nome.StartsWith("C-PT", StringComparison.OrdinalIgnoreCase)
            || nome.StartsWith("C-QC", StringComparison.OrdinalIgnoreCase);

        /// Põe as entidades do fundo a obedecer à layer (cor e espessura ByLayer, polilinhas sem largura), para as
        /// sobreposições por viewport terem efeito. Só mexe no model space e nos blocos aí inseridos; nunca nas redes.
        public static void Normalizar(Database db, Transaction tr, Action<string> log)
        {
            PlantaBase.Garantir(db, tr, log);   // referencial de arquitetura (XREF) por baixo das redes
            var plugin = LayersPlugin();
            int n = 0; var falhas = new Dictionary<string, int>();
            var blocos = new HashSet<ObjectId>();
            void Tratar(AcEntity e, bool dentroBloco)
            {
                try { Tratar1(e, dentroBloco); }
                catch { var t = e.GetType().Name; falhas[t] = falhas.TryGetValue(t, out var k) ? k + 1 : 1; }
            }
            void Tratar1(AcEntity e, bool dentroBloco)
            {
                if (e.GetType().Namespace?.StartsWith("Autodesk.Civil") == true) return;   // objetos do Civil 3D: têm estilos próprios
                bool mudou = false;
                if (!e.Color.IsByLayer && !(dentroBloco && e.Layer == "0" && e.Color.IsByBlock))
                { if (!mudou) e.UpgradeOpen(); e.Color = dentroBloco && e.Layer == "0" ? Color.FromColorIndex(ColorMethod.ByBlock, 0) : Color.FromColorIndex(ColorMethod.ByLayer, 256); mudou = true; }
                if (e.LineWeight != LineWeight.ByLayer && e.LineWeight != LineWeight.ByBlock)
                { if (!mudou) e.UpgradeOpen(); e.LineWeight = LineWeight.ByLayer; mudou = true; }
                if (e is Polyline pl)
                {
                    bool larg = false;
                    for (int i = 0; i < pl.NumberOfVertices && !larg; i++) larg = pl.GetStartWidthAt(i) > 0 || pl.GetEndWidthAt(i) > 0;
                    if (larg)
                    {
                        if (!mudou) e.UpgradeOpen();
                        pl.ConstantWidth = 0;      // repõe todas as larguras (inicial e final de cada vértice)
                        mudou = true;
                    }
                }
                if (e is BlockReference br && !br.BlockTableRecord.IsNull) blocos.Add(br.BlockTableRecord);
                if (mudou) n++;
            }
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not AcEntity e || EPlugin(e.Layer, plugin)) continue;
                Tratar(e, false);
            }
            // blocos inseridos no fundo (e os blocos dentro deles)
            var feitos = new HashSet<ObjectId>();
            while (blocos.Count > 0)
            {
                var id = blocos.First(); blocos.Remove(id);
                if (!feitos.Add(id)) continue;
                var btr = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (btr.IsFromExternalReference || btr.IsLayout || btr.IsDependent) continue;
                foreach (ObjectId eid in btr)
                    if (tr.GetObject(eid, OpenMode.ForRead) is AcEntity e && !EPlugin(e.Layer, plugin)) Tratar(e, true);
            }
            if (falhas.Count > 0) log($"Fundo: entidades mantidas como estavam: {string.Join(", ", falhas.Select(kv => $"{kv.Value} {kv.Key}"))}.");
            if (n > 0) log($"Fundo: {n} entidades do levantamento/fundo passaram a obedecer a layer (cor, espessura, largura).");
        }

        /// Cinzentos e espessuras do fundo nesta viewport; devolve as layers a congelar (classe Ocultar).
        public static List<ObjectId> Aplicar(Database db, Transaction tr, Viewport vp, IEnumerable<ObjectId> jaOcultas)
        {
            var plugin = LayersPlugin();
            var oc = new HashSet<ObjectId>(jaOcultas ?? Enumerable.Empty<ObjectId>());
            var congelar = new List<ObjectId>();
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            foreach (ObjectId id in lt)
            {
                if (oc.Contains(id)) continue;
                var ltr = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (EPlugin(ltr.Name, plugin)) continue;
                var cl = De(ltr.Name);
                if (cl == Classe.Ocultar) { congelar.Add(id); continue; }
                var (cor, lw) = cl switch
                {
                    Classe.Contexto => (CorContexto, LwContexto),
                    Classe.Suave => (CorSuave, LwSuave),
                    _ => (CorNeutro, LwNeutro),
                };
                try
                {
                    ltr.UpgradeOpen();
                    var o = ltr.GetViewportOverrides(vp.ObjectId);
                    o.Color = Color.FromColorIndex(ColorMethod.ByAci, cor);
                    o.LineWeight = lw;
                }
                catch { }
            }
            return congelar;
        }
    }
}
