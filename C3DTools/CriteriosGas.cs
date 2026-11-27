using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace C3DTools
{
    /// <summary>
    /// Rede de gás (polietileno, média pressão), em C3DTools_gas.json na pasta do DWG (criado na 1.ª execução).
    /// Valores por defeito habituais nas redes de distribuição - confirmar com a distribuidora (ex.: Floene).
    /// </summary>
    public class CriteriosGas
    {
        [Category("9. Avançado"), DisplayName("Nome do eixo")]
        public string Alinhamento { get; set; } = "Gas";
        [Category("1. Ligação à rede pública"), DisplayName("Ligação no fim do eixo")]
        public bool LigacaoNoFim { get; set; } = false;

        // --- consumos ---
        [Category("2. Caudais"), DisplayName("Consumo por fogo (m³(n)/h)")]
        public double ConsumoFogo_m3h { get; set; } = 1.8;         // m3(n)/h por fogo (fogão + esquentador/caldeira)
        [Category("2. Caudais"), DisplayName("Texto dos fogos")]
        public string TextoFogo { get; set; } = "1 FOGO HABITAÇÃO";

        // --- pressões (média pressão) e cálculo pela fórmula de Renouard ---
        [Category("1. Ligação à rede pública"), DisplayName("Pressão na ligação (bar)"), Description("Relativa.")]
        public double PressaoLigacao_bar { get; set; } = 4.0;      // relativa
        [Category("3. Hidráulica e geometria"), DisplayName("Pressão mínima (bar)"), Description("À entrada dos reguladores.")]
        public double PressaoMinima_bar { get; set; } = 1.5;       // relativa, à entrada dos reguladores
        [Category("3. Hidráulica e geometria"), DisplayName("Densidade corrigida")]
        public double DensidadeRelativa { get; set; } = 0.62;      // gás natural
        [Category("3. Hidráulica e geometria"), DisplayName("Velocidade máxima (m/s)")]
        public double VelocidadeMax { get; set; } = 20;            // m/s

        // --- tubagem (PE100 SDR11) ---
        [Category("3. Hidráulica e geometria"), DisplayName("Material")]
        public string Material { get; set; } = "PE100 SDR11";
        [Category("3. Hidráulica e geometria"), DisplayName("DN mínimo da rede")]
        public int DNMin { get; set; } = 63;
        [Category("3. Hidráulica e geometria"), DisplayName("DN dos ramais")]
        public int DNRamal { get; set; } = 32;
        [Category("3. Hidráulica e geometria"), DisplayName("Tubos comerciais")]
        public List<TuboComercial> Tubos { get; set; } = new()
        {
            new() { DN = 32, DInt = 0.0262 }, new() { DN = 40, DInt = 0.0326 }, new() { DN = 63, DInt = 0.0514 },
            new() { DN = 90, DInt = 0.0736 }, new() { DN = 110, DInt = 0.0900 }, new() { DN = 125, DInt = 0.1022 },
        };

        // --- folhas ---
        [Category("5. Folhas"), DisplayName("Formato das folhas")]
        public string Formato { get; set; } = "A1";
        [Category("5. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new()
        {
            Projeto = "Instalações de gás combustível",
            Desenho = "Implantação da rede de tubos",
        };

        public const string NomeFicheiro = "C3DTools_gas.json";

        static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public void Gravar(string caminho) => File.WriteAllText(caminho, JsonSerializer.Serialize(this, Opts));

        public static CriteriosGas Carregar(string pasta, out string caminho, out bool criado)
        {
            caminho = Path.Combine(pasta, NomeFicheiro);
            criado = false;
            if (File.Exists(caminho))
                return JsonSerializer.Deserialize<CriteriosGas>(File.ReadAllText(caminho), Opts) ?? new CriteriosGas();
            var c = new CriteriosGas();
            File.WriteAllText(caminho, JsonSerializer.Serialize(c, Opts));
            criado = true;
            return c;
        }
    }
}
