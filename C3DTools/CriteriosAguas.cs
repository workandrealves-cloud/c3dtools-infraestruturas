using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace C3DTools
{
    public class TuboComercial
    {
        public override string ToString() => $"DN {DN}";
        [Category("Tubo"), DisplayName("DN (mm)")]
        public int DN { get; set; }          // mm (diâmetro exterior PEAD)
        [Category("Tubo"), DisplayName("Diâmetro interior (m)")]
        public double DInt { get; set; }     // m
    }

    /// <summary>
    /// Rede de abastecimento de água, em C3DTools_aguas.json na pasta do DWG (criado com estes valores na 1.ª execução).
    /// Valores por defeito segundo o DR 23/95 - confirmar com a entidade gestora.
    /// </summary>
    public class CriteriosAguas
    {
        [Category("9. Avançado"), DisplayName("Nome dos eixos")]
        public string Alinhamento { get; set; } = "Aguas";
        [Category("9. Avançado"), DisplayName("Superfície do terreno")]
        public string Superficie { get; set; } = "TN";
        [Category("1. Ligação à rede pública"), DisplayName("Ligação no fim do eixo"), Description("Desligado = a ligação é no início do eixo principal.")]
        public bool LigacaoNoFim { get; set; } = false;            // false: a ligação à rede pública é no início do eixo principal

        // --- ligação à rede pública (dados da entidade gestora, C3DLIGACAO) ---
        [Category("1. Ligação à rede pública"), DisplayName("Pressão disponível (m c.a.)"), Description("Pressão na ligação, dada pela entidade gestora.")]
        public double? PressaoDisponivel_mca { get; set; } = null;
        [Category("1. Ligação à rede pública"), DisplayName("Diâmetro da conduta pública (mm)")]
        public double? DiametroCondutaPublica_mm { get; set; } = null;
        [Category("1. Ligação à rede pública"), DisplayName("Cota da ligação (m)")]
        public double? CotaLigacao { get; set; } = null;
        [Category("1. Ligação à rede pública"), DisplayName("Entidade gestora")]
        public string EntidadeLigacao { get; set; } = "SMAS";

        // --- consumos ---
        [Category("2. Caudais"), DisplayName("População (hab)")]
        public double Populacao { get; set; } = 500;               // habitantes no ano horizonte
        [Category("2. Caudais"), DisplayName("Capitação (l/hab.dia)")]
        public double Capitacao_l_hab_dia { get; set; } = 150;
        [Category("2. Caudais"), DisplayName("Caudal por marco de incêndio (l/s)"), Description("Grau de risco 1: 15 l/s.")]
        public double CaudalMarco_l_s { get; set; } = 15;          // marco de incêndio (grau de risco 1)

        // --- critérios hidráulicos ---
        [Category("3. Hidráulica e geometria"), DisplayName("Pressão mínima (m c.a.)"), Description("100 + 40 n kPa (n = pisos).")]
        public double PressaoMin_mca { get; set; } = 18;           // 100 + 40 n kPa, n = 2 pisos
        [Category("3. Hidráulica e geometria"), DisplayName("Pressão máxima (m c.a.)")]
        public double PressaoMax_mca { get; set; } = 60;
        [Category("3. Hidráulica e geometria"), DisplayName("Pressão mínima em incêndio (m c.a.)")]
        public double PressaoMinIncendio_mca { get; set; } = 10;
        [Category("3. Hidráulica e geometria"), DisplayName("Velocidade mínima (m/s)")]
        public double VelocidadeMin { get; set; } = 0.30;
        [Category("3. Hidráulica e geometria"), DisplayName("Rugosidade (mm)")]
        public double Rugosidade_mm { get; set; } = 0.01;          // PEAD
        [Category("3. Hidráulica e geometria"), DisplayName("Recobrimento (m)")]
        public double Recobrimento { get; set; } = 1.0;            // m (geratriz superior)
        [Category("3. Hidráulica e geometria"), DisplayName("DN mínimo")]
        public int DNMin { get; set; } = 90;                       // DN mínimo (exterior PEAD)
        [Category("3. Hidráulica e geometria"), DisplayName("DN mínimo com marcos")]
        public int DNMinMarco { get; set; } = 110;                 // condutas que alimentam marcos de incêndio
        [Category("3. Hidráulica e geometria"), DisplayName("Distância máxima entre nós (m)")]
        public double DistMaxNos { get; set; } = 40;               // m entre nós de cálculo
        [Category("3. Hidráulica e geometria"), DisplayName("Tubos comerciais")]
        public List<TuboComercial> Tubos { get; set; } = new()
        {
            new() { DN = 63, DInt = 0.0554 }, new() { DN = 75, DInt = 0.0660 }, new() { DN = 90, DInt = 0.0792 },
            new() { DN = 110, DInt = 0.0968 }, new() { DN = 125, DInt = 0.1102 }, new() { DN = 160, DInt = 0.1410 },
            new() { DN = 200, DInt = 0.1762 }, new() { DN = 250, DInt = 0.2204 }, new() { DN = 315, DInt = 0.2776 },
        };
        [Category("3. Hidráulica e geometria"), DisplayName("Material das condutas")]
        public string Material { get; set; } = "PEAD PE100 PN10";
        [Category("3. Hidráulica e geometria"), DisplayName("Ramais")]
        public string Ramal { get; set; } = "PEAD PE100 PN10 Ø32";

        // --- folhas ---
        [Category("5. Folhas"), DisplayName("Formato das folhas")]
        public string Formato { get; set; } = "A1";
        [Category("5. Folhas"), DisplayName("Escala da planta (1/n)")]
        public double EscalaPlanta { get; set; } = 200;
        [Category("5. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new()
        {
            Projeto = "Rede de distribuição de água",
            Desenho = "Planta de traçado - Rede de distribuição de água",
        };

        public const string NomeFicheiro = "C3DTools_aguas.json";

        static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static CriteriosAguas Carregar(string pasta, out string caminho) => Carregar(pasta, out caminho, out _);

        public static CriteriosAguas Carregar(string pasta, out string caminho, out bool criado)
        {
            caminho = Path.Combine(pasta, NomeFicheiro);
            criado = false;
            if (File.Exists(caminho))
                return JsonSerializer.Deserialize<CriteriosAguas>(File.ReadAllText(caminho), Opts) ?? new CriteriosAguas();
            var c = new CriteriosAguas();
            c.Gravar(caminho);
            criado = true;
            return c;
        }

        public void Gravar(string caminho) => File.WriteAllText(caminho, JsonSerializer.Serialize(this, Opts));
    }
}
