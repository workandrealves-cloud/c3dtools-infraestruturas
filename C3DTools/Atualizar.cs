using System;
using System.Diagnostics;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Windows;



namespace C3DTools
{
    /// <summary>
    /// "Atualizar tudo": refaz, pela ordem certa, terreno e eixos, viária, esgotos, pluvial, águas, gás e memórias,
    /// a partir dos eixos e dos dados do projeto. Basta mexer num eixo (ou num dado) e carregar no botão.
    /// </summary>
    public class Atualizar
    {
        [CommandMethod("C3DATUALIZAR")]
        public static void Tudo()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var rel = Stopwatch.StartNew();
            ed.WriteMessage("\n=== C3DTools: atualizar tudo ===");

            // 1. terreno e eixos (refaz os eixos cujas polilinhas mudaram)
            Base.Executar(true);

            // 2. especialidades com eixo desenhado (as outras ficam como estão)
            bool Tem(string prefixo)
            {
                using var tr = doc.Database.TransactionManager.StartTransaction();
                return Esgotos.ProcurarColetores(CivilApplication.ActiveDocument, tr, prefixo).Count > 0;
            }
            var feitos = new System.Collections.Generic.List<string>();
            void Passo(string nome, string prefixo, Action a)
            {
                if (!Tem(prefixo)) { ed.WriteMessage($"\n--- {nome}: sem eixo '{prefixo}' - nao atualizado."); return; }
                ed.WriteMessage($"\n--- {nome} ---");
                a(); feitos.Add(nome);
            }
            Passo("Viaria", new CriteriosViaria().Alinhamento, () => new Viaria().PerfilLongitudinal());
            Passo("Esgotos", new CriteriosEsgotos().Alinhamento, () => new Esgotos().CriarRede());
            Passo("Pluvial", new CriteriosPluvial().Alinhamento, () => new Esgotos().CriarRedePluvial());
            Passo("Aguas", new CriteriosAguas().Alinhamento, () => new Aguas().Rede());
            Passo("Gas", new CriteriosGas().Alinhamento, () => new Gas().Rede());
            Passo("Eletricidade", new CriteriosEletricidade().Alinhamento, () => new Eletricidade().Rede());
            Passo("Iluminacao publica", new CriteriosViaria().Alinhamento, () => new Iluminacao().Rede());
            Passo("ITUR", new CriteriosItur().Alinhamento, () => new Itur().Rede());
            Passo("Ruido", new CriteriosViaria().Alinhamento, () => new Ruido().Mapa());
            Passo("RSU", new CriteriosViaria().Alinhamento, () => new Rsu().Projeto());
            Passo("Paisagismo", new CriteriosViaria().Alinhamento, () => new Paisagismo().Projeto());

            // 3. memórias com os resultados acabados de calcular
            ed.WriteMessage("\n--- Memorias ---");
            Memorias.Comando();

            try { ed.Regen(); } catch { }
            ed.WriteMessage($"\n=== Atualizado em {rel.Elapsed.TotalSeconds:F0} s: {string.Join(", ", feitos)} + memorias. ===\n");
        }

    }
}
