using System.ComponentModel;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace C3DTools
{
    public class DiametroComercial
    {
        public override string ToString() => $"DN {DN}";
        [Category("Tubo"), DisplayName("DN (mm)")]
        public int DN { get; set; }          // mm (diâmetro exterior, PVC)
        [Category("Tubo"), DisplayName("Diâmetro interior (m)")]
        public double DInt { get; set; }     // m
    }

    /// <summary>Campos da legenda das folhas de perfis.</summary>
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public class Legenda
    {
        public override string ToString() => string.IsNullOrWhiteSpace(Desenho) ? "(legenda)" : Desenho;
        [Category("Legenda"), DisplayName("Requerente")]
        public string Requerente { get; set; } = "";
        [Category("Legenda"), DisplayName("Local da obra")]
        public string Local { get; set; } = "";
        [Category("Legenda"), DisplayName("Concelho")]
        public string Concelho { get; set; } = "";
        [Category("Legenda"), DisplayName("Projeto")]
        public string Projeto { get; set; } = "Rede de drenagem de águas residuais domésticas";
        [Category("Legenda"), DisplayName("Desenho")]
        public string Desenho { get; set; } = "Perfis longitudinais - Rede de drenagem doméstica";
        [Category("Legenda"), DisplayName("Técnico")]
        public string Tecnico { get; set; } = "";
        [Category("Legenda"), DisplayName("Data"), Description("Vazio = mês e ano atuais.")]
        public string Data { get; set; } = "";                     // vazio = mês e ano atuais
        [Category("Legenda"), DisplayName("Número da peça")]
        public string Numero { get; set; } = "";                   // n.º da peça desenhada (ex.: "05")
        [Category("Legenda"), DisplayName("Versão")]
        public string Versao { get; set; } = "0";
    }

    /// <summary>
    /// Critérios de projeto da rede de esgotos. Lidos de C3DTools_esgotos.json na pasta do DWG
    /// (criado com estes valores por defeito na primeira execução), para se poderem alterar sem recompilar.
    /// Valores por defeito usuais segundo o DR 23/95 - confirmar no projeto.
    /// </summary>
    public class CriteriosEsgotos
    {
        // todos os Alignments cujo nome é este ou começa por este seguido de espaço ("Esgotos 1", "Esgotos 2"...)
        [Category("9. Avançado"), DisplayName("Nome dos eixos"), Description("Eixos com este nome ou \"nome N\".")]
        public string Alinhamento { get; set; } = "Esgotos";
        [Category("9. Avançado"), DisplayName("Superfície do terreno")]
        public string Superficie { get; set; } = "TN";
        // superfície do pavimento acabado (ex.: superfície do corredor); vazio = rasante igual ao terreno
        [Category("9. Avançado"), DisplayName("Superfície da rasante"), Description("Vazio = pavimento da viária, se existir.")]
        public string SuperficieRasante { get; set; } = "";

        // --- ligação à rede pública (última caixa do coletor principal) ---
        // cota de soleira imposta pela entidade gestora (C.M./SMAS); null = definida pelo cálculo (proposta)
        [Category("1. Ligação à rede pública"), DisplayName("Cota de soleira imposta (m)"), Description("Cota de soleira na ligação, indicada pela entidade gestora. Vazio = definida pelo cálculo.")]
        public double? CotaLigacao { get; set; } = null;
        [Category("1. Ligação à rede pública"), DisplayName("Entidade gestora"), Description("Ex.: SIMAR, SMAS, Águas do...")]
        public string EntidadeLigacao { get; set; } = "SMAS";

        // --- folhas (layouts) ---
        [Category("5. Folhas"), DisplayName("Formato das folhas"), Description("A0, A1, A2 ou A3.")]
        public string Formato { get; set; } = "A1";                // A0, A1, A2, A3
        [Category("5. Folhas"), DisplayName("Escala da planta (1/n)")]
        public double EscalaPlanta { get; set; } = 200;            // 1/200: tamanho dos textos da planta
        [Category("5. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new();

        // --- apresentação ---
        [Category("4. Caixas e desenho"), DisplayName("Título dos perfis")]
        public string TituloColetor { get; set; } = "Colector doméstico";
        [Category("4. Caixas e desenho"), DisplayName("Prefixo das caixas"), Description("D1.1, D1.2... (P nas pluviais).")]
        public string PrefixoCaixa { get; set; } = "D";            // D1.6, D1.5 ... (numeradas de jusante para montante)
        [Category("4. Caixas e desenho"), DisplayName("Diâmetro das caixas (m)")]
        public double DiametroCaixa { get; set; } = 1.0;           // m, só para desenho
        [Category("4. Caixas e desenho"), DisplayName("Leito de assentamento (m)"), Description("Espessura da almofada (profundidade de escavação).")]
        public double EspessuraLeito { get; set; } = 0.10;         // m, almofada de assentamento (profundidade de escavação)

        // --- caudais ---
        [Category("2. Caudais"), DisplayName("População no início (hab)"), Description("Habitantes servidos no início da exploração (verificação da autolimpeza).")]
        public double PopulacaoInicio { get; set; } = 300;        // hab servidos no início de exploração
        [Category("2. Caudais"), DisplayName("População no horizonte (hab)"), Description("Habitantes servidos no ano horizonte (dimensionamento).")]
        public double PopulacaoHorizonte { get; set; } = 500;     // hab servidos no ano horizonte
        [Category("2. Caudais"), DisplayName("Capitação (l/hab.dia)"), Description("Capitação de água de abastecimento.")]
        public double Capitacao_l_hab_dia { get; set; } = 150;
        [Category("2. Caudais"), DisplayName("Fator de afluência"), Description("Fração da água consumida que chega à rede (ex.: 0,80).")]
        public double FatorAfluencia { get; set; } = 0.8;
        [Category("2. Caudais"), DisplayName("Fator de infiltração"), Description("Caudal de infiltração = fator x caudal médio.")]
        public double FatorInfiltracao { get; set; } = 1.0;       // Q infiltração = fator x Q médio doméstico
        [Category("2. Caudais"), DisplayName("Caudal de montante (l/s)"), Description("Caudal que entra na primeira caixa, vindo de outras redes.")]
        public double CaudalMontante_l_s { get; set; } = 0;       // caudal que entra na 1.ª caixa (outras redes)

        // --- geometria e hidráulica ---
        [Category("3. Hidráulica e geometria"), DisplayName("Rugosidade Ks (m^1/3/s)"), Description("Coeficiente de Manning-Strickler.")]
        public double Ks { get; set; } = 120;                     // Manning-Strickler (PVC)
        [Category("3. Hidráulica e geometria"), DisplayName("Recobrimento mínimo (m)"), Description("Do pavimento ao extradorso do coletor.")]
        public double RecobrimentoMin { get; set; } = 1.0;        // m até ao extradorso
        [Category("3. Hidráulica e geometria"), DisplayName("Profundidade mínima nas caixas (m)"), Description("Da rasante à soleira.")]
        public double ProfundidadeMin { get; set; } = 1.5;        // m da rasante à soleira, nas caixas
        [Category("3. Hidráulica e geometria"), DisplayName("Inclinação mínima (m/m)"), Description("Ex.: 0,003 = 0,3 %.")]
        public double InclinacaoMin { get; set; } = 0.003;
        [Category("3. Hidráulica e geometria"), DisplayName("Inclinação máxima (m/m)"), Description("Ex.: 0,15 = 15 %.")]
        public double InclinacaoMax { get; set; } = 0.15;
        [Category("3. Hidráulica e geometria"), DisplayName("Distância máxima entre caixas (m)")]
        public double DistMaxCaixas { get; set; } = 60;
        [Category("3. Hidráulica e geometria"), DisplayName("Velocidade máxima (m/s)")]
        public double VMax { get; set; } = 3.0;                   // m/s, caudal de ponta no horizonte
        [Category("3. Hidráulica e geometria"), DisplayName("Velocidade mínima (m/s)"), Description("Autolimpeza, para o caudal no início de exploração.")]
        public double VMinAutolimpeza { get; set; } = 0.6;        // m/s, caudal de ponta no início
        [Category("3. Hidráulica e geometria"), DisplayName("Altura relativa máxima h/D")]
        public double AlturaMaxRelativa { get; set; } = 0.5;      // h/D máx. (D <= 500 mm)
        [Category("3. Hidráulica e geometria"), DisplayName("Aviso de profundidade (m)"), Description("Avisa quando a escavação ultrapassa este valor.")]
        public double ProfundidadeAviso { get; set; } = 4.5;      // m
        [Category("3. Hidráulica e geometria"), DisplayName("Queda guiada a partir de (m)"), Description("Desníveis maiores nas caixas são executados com queda guiada.")]
        public double QuedaGuiadaAcimaDe { get; set; } = 0.5;     // m

        [Category("3. Hidráulica e geometria"), DisplayName("Diâmetros comerciais"), Description("DN (exterior, mm) e diâmetro interior (m).")]

        public List<DiametroComercial> Diametros { get; set; } = new()
        {
            new() { DN = 200, DInt = 0.1882 },
            new() { DN = 250, DInt = 0.2354 },
            new() { DN = 315, DInt = 0.2966 },
            new() { DN = 400, DInt = 0.3766 },
        };

        public const string NomeFicheiro = "C3DTools_esgotos.json";

        // acentos escritos tal e qual (o ficheiro é para ser editado à mão)
        static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public void Gravar(string caminho) => File.WriteAllText(caminho, JsonSerializer.Serialize(this, Opts));

        /// Lê o ficheiro de critérios; se não existir, cria-o com os valores por defeito.
        public static CriteriosEsgotos Carregar(string pasta, out string caminho, out bool criado)
        {
            caminho = Path.Combine(pasta, NomeFicheiro);
            criado = false;
            if (File.Exists(caminho))
                return JsonSerializer.Deserialize<CriteriosEsgotos>(File.ReadAllText(caminho), Opts) ?? new CriteriosEsgotos();
            var c = new CriteriosEsgotos();
            File.WriteAllText(caminho, JsonSerializer.Serialize(c, Opts));
            criado = true;
            return c;
        }
    }
}
