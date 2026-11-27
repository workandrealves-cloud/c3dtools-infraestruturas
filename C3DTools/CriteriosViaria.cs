using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace C3DTools
{
    public class VerticeRasante
    {
        public override string ToString() => $"km {Km:0.##}: cota {Cota:0.00}";
        [Category("Vértice"), DisplayName("Distância à origem (m)")]
        public double Km { get; set; }           // distância à origem do eixo (m)
        [Category("Vértice"), DisplayName("Cota (m)")]
        public double Cota { get; set; }
        [Category("Vértice"), DisplayName("Raio da concordância (m)"), Description("Vazio = raio mínimo dos critérios.")]
        public double? Raio { get; set; }        // raio da concordância vertical; vazio = mínimo dos critérios
    }

    /// <summary>Dados próprios de cada arruamento quando há vários eixos (Alignments "Estrada 1", "Estrada 2"...).</summary>
    public class ViaEixo
    {
        public override string ToString() => string.IsNullOrWhiteSpace(NomeVia) ? Eixo : $"{Eixo}: {NomeVia}";
        [Category("Arruamento"), DisplayName("Eixo"), Description("Nome do eixo (Estrada 1, Estrada 2...).")]
        public string Eixo { get; set; } = "";                 // nome do Alignment
        [Category("Arruamento"), DisplayName("Nome do arruamento")]
        public string NomeVia { get; set; } = "";
        [Category("Arruamento"), DisplayName("Cota no início (m)"), Description("Ligação a arruamento existente. Vazio = terreno.")]
        public double? CotaInicio { get; set; } = null;
        [Category("Arruamento"), DisplayName("Cota no fim (m)")]
        public double? CotaFim { get; set; } = null;
        [Category("Arruamento"), DisplayName("Vértices da rasante"), Description("Vazio = rasante automática.")]
        public List<VerticeRasante> Vertices { get; set; } = new();
    }

    /// <summary>
    /// Critérios do projeto viário, em C3DTools_viaria.json na pasta do DWG (criado com estes valores na 1.ª execução).
    /// Valores por defeito para arruamentos urbanos de baixa velocidade - confirmar no projeto.
    /// </summary>
    public class CriteriosViaria
    {
        [Category("9. Avançado"), DisplayName("Nome dos eixos")]
        public string Alinhamento { get; set; } = "Estrada";
        [Category("9. Avançado"), DisplayName("Superfície do terreno")]
        public string Superficie { get; set; } = "TN";
        [Category("1. Rasante"), DisplayName("Nome do arruamento"), Description("Só com um eixo.")]
        public string NomeVia { get; set; } = "Arruamento";        // título da folha (ex.: "Rua Exemplo")

        // --- rasante automática ---
        [Category("1. Rasante"), DisplayName("Inclinação máxima (m/m)"), Description("Ex.: 0,12 = 12 %.")]
        public double InclinacaoMax { get; set; } = 0.12;          // 12 %
        [Category("1. Rasante"), DisplayName("Inclinação mínima (m/m)")]
        public double InclinacaoMin { get; set; } = 0.005;         // 0,5 % (escoamento longitudinal)
        [Category("1. Rasante"), DisplayName("Raio convexo mínimo (m)")]
        public double RaioConvexoMin { get; set; } = 300;          // m (lombas)
        [Category("1. Rasante"), DisplayName("Raio côncavo mínimo (m)")]
        public double RaioConcavoMin { get; set; } = 200;          // m (côncavas)
        [Category("1. Rasante"), DisplayName("Tolerância da rasante automática (m)")]
        public double Tolerancia { get; set; } = 0.30;             // m: afastamento máximo da rasante ao terreno na simplificação
        [Category("1. Rasante"), DisplayName("Distância mínima entre vértices (m)")]
        public double DistMinVertices { get; set; } = 20;          // m entre vértices
        [Category("1. Rasante"), DisplayName("Cota no início (m)"), Description("Só com um eixo.")]
        public double? CotaInicio { get; set; } = null;            // ligação a arruamento existente; vazio = terreno
        [Category("1. Rasante"), DisplayName("Cota no fim (m)"), Description("Só com um eixo.")]
        public double? CotaFim { get; set; } = null;

        // rasante definida pelo projetista: se tiver vértices, substitui a automática
        [Category("1. Rasante"), DisplayName("Vértices da rasante"), Description("Só com um eixo. Vazio = rasante automática.")]
        public List<VerticeRasante> Vertices { get; set; } = new();

        // vários arruamentos: um registo por eixo (criado na 1.ª execução); os campos acima são o valor comum
        [Category("1. Rasante"), DisplayName("Arruamentos"), Description("Nome, cotas extremas e vértices da rasante de cada arruamento.")]
        public List<ViaEixo> Vias { get; set; } = new();

        // --- perfis transversais ---
        [Category("2. Perfil transversal"), DisplayName("Perfil transversal tipo"), Description("Larguras, inclinações, lancis, passeios, taludes e pavimentos.")]
        public PerfilTipo PerfilTipo { get; set; } = new();
        [Category("2. Perfil transversal"), DisplayName("Intervalo dos perfis transversais (m)")]
        public double IntervaloPerfis { get; set; } = 25;          // m (mais os pontos notáveis do traçado)
        [Category("9. Avançado"), DisplayName("Superfície do pavimento")]
        public string SuperficiePavimento { get; set; } = "Pavimento";   // superfície criada com o pavimento acabado

        // --- apresentação ---
        [Category("5. Folhas"), DisplayName("Intervalo das cotas na guitarra (m)")]
        public double IntervaloCotas { get; set; } = 25;           // m entre cotas na guitarra
        [Category("5. Folhas"), DisplayName("Formato das folhas")]
        public string Formato { get; set; } = "A1";
        [Category("5. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new()
        {
            Projeto = "Rede viária",
            Desenho = "Perfil longitudinal",
        };

        public const string NomeFicheiro = "C3DTools_viaria.json";

        static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static CriteriosViaria Carregar(string pasta, out string caminho, out bool criado)
        {
            caminho = Path.Combine(pasta, NomeFicheiro);
            criado = false;
            if (File.Exists(caminho))
                return JsonSerializer.Deserialize<CriteriosViaria>(File.ReadAllText(caminho), Opts) ?? new CriteriosViaria();
            var c = new CriteriosViaria();
            c.Gravar(caminho);
            criado = true;
            return c;
        }

        /// Cópia com os dados de um arruamento (nome, cotas extremas e vértices da rasante).
        public CriteriosViaria Para(ViaEixo v)
        {
            var k = JsonSerializer.Deserialize<CriteriosViaria>(JsonSerializer.Serialize(this, Opts), Opts);
            k.Alinhamento = v.Eixo; k.NomeVia = v.NomeVia; k.CotaInicio = v.CotaInicio; k.CotaFim = v.CotaFim;
            k.Vertices = v.Vertices ?? new(); k.Vias = new();
            return k;
        }

        public void Gravar(string caminho) => File.WriteAllText(caminho, JsonSerializer.Serialize(this, Opts));
    }
}
