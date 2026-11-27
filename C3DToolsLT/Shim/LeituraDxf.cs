using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ACadSharp.IO;

namespace Autodesk.AutoCAD.DatabaseServices
{
    /// Leitura de DXF tolerante a donos errados: alguns programas (scripts de conversão, exportações de SIG) gravam
    /// entidades da secção ENTITIES com o código 330 a apontar para outra entidade em vez do registo de bloco do
    /// espaço do modelo. O AutoCAD corrige-as ao abrir; o ACadSharp descarta-as sem aviso (num caso real testado,
    /// os lotes, o eixo e as implantações). Aqui reescreve-se esse dono para o *Model_Space antes de ler.
    public static class LeituraDxf
    {
        /// Número de entidades corrigidas na última leitura (para o relatório).
        public static int Corrigidas { get; private set; }

        public static ACadSharp.CadDocument Ler(string caminho)
        {
            Corrigidas = 0;
            if (!Path.GetExtension(caminho).Equals(".dxf", StringComparison.OrdinalIgnoreCase)) return DwgReader.Read(caminho);
            string? tmp = null;
            try { tmp = Corrigir(caminho); } catch { tmp = null; }
            if (tmp == null) return DxfReader.Read(caminho);
            try { return DxfReader.Read(tmp); }
            finally { try { File.Delete(tmp); } catch { } }
        }

        static readonly HashSet<string> Subentidades = new(StringComparer.OrdinalIgnoreCase) { "VERTEX", "SEQEND", "ATTRIB" };

        /// Devolve um ficheiro temporário corrigido, ou null se não havia nada a corrigir (ou não é DXF ASCII).
        static string? Corrigir(string caminho)
        {
            var enc = Encoding.Latin1;                       // preserva os bytes (DXF em ANSI ou UTF-8)
            string[] linhas;
            using (var sr = new StreamReader(caminho, enc, false))   // sem deteção de BOM: os bytes passam intactos
                linhas = sr.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
            if (linhas.Length < 4 || linhas[0].Trim() == "AutoCAD Binary DXF") return null;
            int n = linhas.Length / 2;
            string C(int i) => linhas[2 * i].Trim();
            string V(int i) => linhas[2 * i + 1].Trim();

            // registos de bloco e o do espaço do modelo
            var registos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? modelo = null;
            for (int i = 0; i < n; i++)
            {
                if (C(i) != "0" || V(i) != "BLOCK_RECORD") continue;
                string h = "", nome = "";
                for (int j = i + 1; j < n && C(j) != "0"; j++)
                {
                    if (C(j) == "5" && h == "") h = V(j);
                    else if (C(j) == "2" && nome == "") nome = V(j);
                }
                if (h != "") registos.Add(h);
                if (nome.Equals("*Model_Space", StringComparison.OrdinalIgnoreCase)) modelo = h;
            }
            if (modelo == null || registos.Count == 0) return null;

            // secção ENTITIES: entidades de topo cujo dono não é um registo de bloco
            bool emEnt = false; int corr = 0;
            for (int i = 0; i < n; i++)
            {
                if (C(i) != "0") continue;
                string t = V(i);
                if (t == "SECTION") { emEnt = i + 1 < n && C(i + 1) == "2" && V(i + 1) == "ENTITIES"; continue; }
                if (t == "ENDSEC") { if (emEnt) break; continue; }
                if (!emEnt || Subentidades.Contains(t)) continue;
                // o dono é o 330 antes do primeiro 100 (AcDbEntity), fora dos grupos {...}; entidades do papel (67 = 1) ficam
                int dono = -1; bool papel = false;
                for (int j = i + 1; j < n && C(j) != "0"; j++)
                {
                    if (C(j) == "102") { while (j + 1 < n && C(j + 1) != "0" && !(C(j) == "102" && V(j) == "}")) j++; continue; }
                    if (C(j) == "67" && V(j) == "1") papel = true;
                    if (C(j) == "100") break;
                    if (C(j) == "330" && dono < 0) dono = j;
                }
                if (papel || dono < 0 || registos.Contains(V(dono))) continue;
                linhas[2 * dono + 1] = modelo; corr++;
            }
            if (corr == 0) return null;
            string tmp = Path.Combine(Path.GetTempPath(), "C3DToolsLT_" + Guid.NewGuid().ToString("N") + ".dxf");
            File.WriteAllLines(tmp, linhas, enc);
            Corrigidas = corr;
            return tmp;
        }
    }
}
