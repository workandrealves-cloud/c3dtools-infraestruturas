using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;

namespace C3DTools
{
    /// Corre os comandos do plugin sobre um DWG/DXF do AutoCAD LT e grava o resultado.
    public static class Motor
    {
        /// Comandos pela ordem do fluxo de trabalho (cada um usa os resultados dos anteriores).
        public static readonly (string cmd, string titulo)[] Comandos =
        {
            ("C3DBASE", "Terreno e eixos"),
            ("C3DVIARIA", "Rede viária"),
            ("C3DESGOTOS", "Drenagem doméstica"),
            ("C3DPLUVIAL", "Drenagem pluvial"),
            ("C3DAGUAS", "Abastecimento de água"),
            ("C3DGAS", "Gás"),
            ("C3DELETRICIDADE", "Eletricidade (BT)"),
            ("C3DILUMINACAO", "Iluminação pública"),
            ("C3DITUR", "Telecomunicações (ITUR)"),
            ("C3DRUIDO", "Mapa de ruído"),
            ("C3DRSU", "Resíduos urbanos (RSU)"),
            ("C3DPAISAGISMO", "Paisagismo e rega"),
            ("C3DMEMORIAS", "Memórias descritivas"),
        };

        static MethodInfo Metodo(string cmd) =>
            typeof(Motor).Assembly.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                .FirstOrDefault(m => m.GetCustomAttribute<CommandMethodAttribute>()?.GlobalName == cmd);

        /// Abre 'entrada', corre os comandos escolhidos e grava em 'saida'. Devolve false se algum comando deu erro.
        public static bool Correr(string entrada, string saida, IEnumerable<string> comandos, Action<string> log)
        {
            log($"A abrir {entrada}...");
            var db = Exportar.Abrir(entrada);
            if (LeituraDxf.Corrigidas > 0) log($"AVISO: DXF com {LeituraDxf.Corrigidas} entidades com dono inválido (não pertenciam ao espaço do modelo) - lidas como do espaço do modelo. Convém correr AUDIT no AutoCAD e gravar de novo.");
            // o desenho "ativo" tem o nome do ficheiro de saída: os critérios (JSON) e os resultados ficam nessa pasta
            var doc = new Document { Name = saida, Database = db };
            bool erro = false;
            var linha = new System.Text.StringBuilder();
            doc.Editor.Mensagem += m =>
            {
                foreach (var c in m)
                {
                    if (c == '\n') { if (linha.Length > 0) log(linha.ToString()); linha.Clear(); }
                    else linha.Append(c);
                }
                if (m.Contains("ERRO")) erro = true;
            };
            Application.DocumentManager.MdiActiveDocument = doc;
            foreach (var cmd in comandos)
            {
                var mi = Metodo(cmd);
                if (mi == null) { log($"(comando {cmd} nao existe)"); continue; }
                log($"--- {cmd} ---");
                try { mi.Invoke(mi.IsStatic ? null : Activator.CreateInstance(mi.DeclaringType), null); }
                catch (TargetInvocationException ex) { log($"ERRO {cmd}: {ex.InnerException?.Message}\n{ex.InnerException?.StackTrace}"); erro = true; }
                if (linha.Length > 0) { log(linha.ToString()); linha.Clear(); }
            }
            log($"A gravar {saida}...");
            Exportar.Gravar(db, saida);
            log("Concluido.");
            return !erro;
        }
    }
}
