using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace C3DTools
{
    /// <summary>Resultados do C3DVIARIA por arruamento (Viaria_calculo.json), lidos pelo C3DMEMORIAS.</summary>
    public class ResumoVia
    {
        public string Eixo { get; set; } = "";
        public string Nome { get; set; } = "";
        public double Comprimento { get; set; }
        public int NumPerfis { get; set; }
        public double Escavacao { get; set; }
        public double Aterro { get; set; }
        public double TerrenoMin { get; set; }
        public double TerrenoMax { get; set; }
        public List<ResumoVertice> Vertices { get; set; } = new();
        public List<ResumoCurva> Curvas { get; set; } = new();
        public List<ResumoPerfil> Perfis { get; set; } = new();
        public List<string> Avisos { get; set; } = new();

        public const string NomeFicheiro = "Viaria_calculo.json";

        static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static void Gravar(string pasta, List<ResumoVia> vias, Action<string> log)
        {
            try { File.WriteAllText(Path.Combine(pasta, NomeFicheiro), JsonSerializer.Serialize(vias, Opts)); }
            catch (Exception ex) { log($"AVISO: {NomeFicheiro} nao gravado ({ex.Message})"); }
        }

        public static List<ResumoVia> Ler(string pasta)
        {
            var f = Path.Combine(pasta, NomeFicheiro);
            return File.Exists(f) ? JsonSerializer.Deserialize<List<ResumoVia>>(File.ReadAllText(f), Opts) : null;
        }
    }

    public class ResumoVertice { public double Km { get; set; } public double Cota { get; set; } public double IAntes { get; set; } public double IDepois { get; set; } public double LCurva { get; set; } public double Raio { get; set; } }
    public class ResumoCurva { public double Km0 { get; set; } public double Km1 { get; set; } public double Raio { get; set; } public double Delta { get; set; } }
    public class ResumoPerfil { public string Nome { get; set; } public double Km { get; set; } public double CotaProjeto { get; set; } public double CotaTerreno { get; set; } public double AreaEscavacao { get; set; } public double AreaAterro { get; set; } }
}
