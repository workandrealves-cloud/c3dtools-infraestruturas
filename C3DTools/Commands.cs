using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;

// Com atributos CommandClass, o AutoCAD só procura comandos nas classes listadas aqui.
[assembly: CommandClass(typeof(C3DTools.Commands))]
[assembly: CommandClass(typeof(C3DTools.Base))]
[assembly: CommandClass(typeof(C3DTools.Esgotos))]
[assembly: CommandClass(typeof(C3DTools.Apresentacao))]
[assembly: CommandClass(typeof(C3DTools.Ligacao))]
[assembly: CommandClass(typeof(C3DTools.Viaria))]
[assembly: CommandClass(typeof(C3DTools.Aguas))]
[assembly: CommandClass(typeof(C3DTools.Gas))]
[assembly: CommandClass(typeof(C3DTools.Eletricidade))]
[assembly: CommandClass(typeof(C3DTools.Iluminacao))]
[assembly: CommandClass(typeof(C3DTools.Itur))]
[assembly: CommandClass(typeof(C3DTools.Ruido))]
[assembly: CommandClass(typeof(C3DTools.Rsu))]
[assembly: CommandClass(typeof(C3DTools.Paisagismo))]
[assembly: CommandClass(typeof(C3DTools.Memorias))]
[assembly: CommandClass(typeof(C3DTools.Atualizar))]
[assembly: CommandClass(typeof(C3DTools.ComandosInterface))]
[assembly: CommandClass(typeof(C3DTools.PreTracado))]

namespace C3DTools
{
    public class Commands
    {
        // Teste: confirma que o plugin carrega e lista o conteúdo Civil 3D do desenho.
        [CommandMethod("C3DTESTE")]
        public void Teste()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var civ = CivilApplication.ActiveDocument;

            ed.WriteMessage("\n=== C3DTools carregado com sucesso ===");
            ed.WriteMessage($"\nDesenho: {doc.Name}");
            ed.WriteMessage($"\nSuperficies: {civ.GetSurfaceIds().Count}");
            ed.WriteMessage($"\nEixos (Alignments): {civ.GetAlignmentIds().Count}");
            ed.WriteMessage($"\nRedes (Pipe Networks): {civ.GetPipeNetworkIds().Count}");
            ed.WriteMessage($"\nCorredores: {civ.CorridorCollection.Count}");

            // Resumo das layers e polilinhas, para preparar o traçado dos eixos
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(
                    SymbolUtilityServices.GetBlockModelSpaceId(doc.Database), OpenMode.ForRead);
                int pts = 0, plines = 0, plines3d = 0, cogo = 0;
                foreach (ObjectId id in ms)
                {
                    var cls = id.ObjectClass.DxfName;
                    if (cls == "POINT") pts++;
                    else if (cls == "LWPOLYLINE") plines++;
                    else if (cls == "POLYLINE") plines3d++;
                    else if (cls == "AECC_COGO_POINT") cogo++;
                }
                ed.WriteMessage($"\nPontos AutoCAD: {pts} | Pontos COGO: {cogo} | Polilinhas 2D: {plines} | Polilinhas 3D/antigas: {plines3d}");
                tr.Commit();
            }
            ed.WriteMessage("\n======================================\n");
        }
    }
}
