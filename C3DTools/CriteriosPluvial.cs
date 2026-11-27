using System.ComponentModel;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace C3DTools
{
    /// <summary>
    /// Tipo de rede gravítica desenhada pelo C3DESGOTOS / C3DPLUVIAL: nomes de layers, folhas, cores e textos.
    /// O cálculo e o desenho são os mesmos; muda o caudal (população ou método racional) e a apresentação.
    /// </summary>
    public class TipoRede
    {
        public string Nome, Comando, LayerPlanta, LayerPerfil, LayoutPlanta, LayoutPerfil, LayerCaixas, LayerC3D, LayerEixos, Csv;
        public string TituloPlanta, TextoColetor, ColunaCarga, TextoLigacao, Fita;
        public short Cor;
        public bool EPluvial;

        public static readonly TipoRede Domestica = new()
        {
            Nome = "Esgotos", Comando = "C3DESGOTOS", LayerPlanta = "C-PLANTA-ESGOTOS", LayerPerfil = "C-PL-ESGOTOS",
            LayoutPlanta = "PL_Tracado_Esgotos", LayoutPerfil = "PL_Esgotos", LayerCaixas = "CAIXAS_ESGOTOS",
            LayerC3D = "C-ESGOTOS-C3D", LayerEixos = "C-EIXOS-ESGOTOS", Csv = "Esgotos_verificacao.csv",
            TituloPlanta = "Planta de traçado - Rede de drenagem doméstica",
            TextoColetor = "Coletor doméstico em PVC (diâmetro, comprimento e inclinação indicados)",
            ColunaCarga = "Pop.", TextoLigacao = "LIGAÇÃO À REDE PÚBLICA", Fita = "castanha", Cor = 30,
        };

        public static readonly TipoRede Pluvial = new()
        {
            Nome = "Pluvial", Comando = "C3DPLUVIAL", LayerPlanta = "C-PLANTA-PLUVIAL", LayerPerfil = "C-PL-PLUVIAL",
            LayoutPlanta = "PL_Tracado_Pluvial", LayoutPerfil = "PL_Pluvial", LayerCaixas = "CAIXAS_PLUVIAL",
            LayerC3D = "C-PLUVIAL-C3D", LayerEixos = "C-EIXOS-PLUVIAL", Csv = "Pluvial_verificacao.csv",
            TituloPlanta = "Planta de traçado - Rede de drenagem pluvial",
            TextoColetor = "Coletor pluvial em PP corrugado (diâmetro, comprimento e inclinação indicados)",
            ColunaCarga = "Area (m2)", TextoLigacao = "DESCARGA NA REDE PLUVIAL EXISTENTE", Fita = "azul", Cor = 150, EPluvial = true,
        };

        /// Tipo em uso pelo comando que está a correr (o desenho lê daqui layers e cores).
        public static TipoRede Atual = Domestica;
    }

    /// <summary>
    /// Critérios da rede de drenagem de águas pluviais (C3DTools_pluvial.json na pasta do DWG). Os parâmetros
    /// geométricos e hidráulicos são os da rede doméstica; o caudal é calculado pelo método racional com as
    /// curvas intensidade-duração-frequência do Anexo IX do Decreto Regulamentar n.º 23/95.
    /// </summary>
    public class CriteriosPluvial : CriteriosEsgotos
    {
        // --- precipitação (DR 23/95, Anexo IX) ---
        [Category("2. Precipitação e bacia"), DisplayName("Região pluviométrica"), Description("A, B ou C (DR 23/95, Anexo IX).")]
        public string RegiaoPluviometrica { get; set; } = "A";     // A, B ou C
        [Category("2. Precipitação e bacia"), DisplayName("Período de retorno (anos)"), Description("2, 5, 10, 20, 50 ou 100.")]
        public int PeriodoRetorno { get; set; } = 10;               // anos: 2, 5, 10, 20, 50, 100
        [Category("2. Precipitação e bacia"), DisplayName("Tempo de entrada (min)"), Description("Escoamento superficial até ao sumidouro; tempo de concentração mínimo.")]
        public double TempoEntrada_min { get; set; } = 5;          // tempo de entrada na rede (escoamento superficial)
        [Category("2. Precipitação e bacia"), DisplayName("Somar o tempo de percurso"), Description("tc = tempo de entrada + Σ L/V nos coletores a montante (DR 23/95). Desligado: tc = tempo de entrada em toda a rede (caudais por excesso).")]
        public bool SomarTempoPercurso { get; set; } = true;

        // --- bacia drenante ---
        [Category("2. Precipitação e bacia"), DisplayName("Coeficiente de escoamento C"), Description("Média ponderada das superfícies.")]
        public double CoefEscoamento { get; set; } = 0.70;         // C do método racional (média ponderada)
        [Category("2. Precipitação e bacia"), DisplayName("Área drenante por metro (m²/m)"), Description("Faixa, passeios e frente dos lotes.")]
        public double LarguraContribuicao { get; set; } = 25;      // m2 de bacia por metro de coletor (faixa + passeios + frente dos lotes)
        [Category("2. Precipitação e bacia"), DisplayName("Bacia exterior a montante (m²)")]
        public double AreaMontante_m2 { get; set; } = 0;           // bacia exterior que entra na 1.ª caixa

        public new const string NomeFicheiro = "C3DTools_pluvial.json";

        public CriteriosPluvial()
        {
            Alinhamento = "Pluvial"; PrefixoCaixa = "P"; TituloColetor = "Colector pluvial";
            EntidadeLigacao = "SMAS";
            PopulacaoInicio = 0; PopulacaoHorizonte = 0; Capitacao_l_hab_dia = 0; FatorAfluencia = 0; FatorInfiltracao = 0;
            Ks = 90;                       // PP corrugado de parede interior lisa (n ≈ 0,011), com envelhecimento
            RecobrimentoMin = 1.0; ProfundidadeMin = 1.30;
            InclinacaoMin = 0.003; InclinacaoMax = 0.15; DistMaxCaixas = 60;
            VMax = 5.0;                    // m/s (coletores pluviais)
            VMinAutolimpeza = 0.9;         // m/s para o caudal de cálculo
            AlturaMaxRelativa = 0.94;      // dimensionamento à secção cheia (capacidade máxima a h/D ≈ 0,94)
            Diametros = new()
            {
                new() { DN = 315, DInt = 0.274 }, new() { DN = 400, DInt = 0.348 }, new() { DN = 500, DInt = 0.442 },
                new() { DN = 630, DInt = 0.555 }, new() { DN = 800, DInt = 0.695 },
            };
            Legenda = new() { Projeto = "Rede de drenagem de águas pluviais", Desenho = "Perfis longitudinais - Rede de drenagem pluvial" };
        }

        // a, b de I = a·t^b (I em mm/h, t em min), região A; B = 0,8 × A e C = 1,2 × A
        static readonly Dictionary<int, (double a, double b)> IdfA = new()
        {
            [2] = (202.72, -0.577), [5] = (259.26, -0.562), [10] = (290.68, -0.549),
            [20] = (317.74, -0.538), [50] = (349.54, -0.524), [100] = (365.62, -0.508),
        };

        public (double a, double b) Idf()
        {
            var (a, b) = IdfA.TryGetValue(PeriodoRetorno, out var v) ? v : IdfA[10];
            double f = (RegiaoPluviometrica ?? "A").Trim().ToUpperInvariant() switch { "B" => 0.8, "C" => 1.2, _ => 1.0 };
            return (a * f, b);
        }

        /// Intensidade média de precipitação (mm/h) para a duração t (min).
        public double Intensidade(double tMin) { var (a, b) = Idf(); return a * Math.Pow(Math.Max(tMin, 1), b); }

        /// Caudal de ponta (l/s) pelo método racional para uma área (m2): Q = C·I·A.
        public double Caudal(double area_m2) => CoefEscoamento * Intensidade(TempoEntrada_min) * area_m2 / 3600.0;

        /// Caudal de ponta (l/s) para uma área (m2) com o tempo de concentração tc (min); NaN = tempo de entrada.
        public double Caudal(double area_m2, double tcMin) =>
            CoefEscoamento * Intensidade(double.IsNaN(tcMin) ? TempoEntrada_min : Math.Max(tcMin, TempoEntrada_min)) * area_m2 / 3600.0;

        static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public new void Gravar(string caminho) => File.WriteAllText(caminho, JsonSerializer.Serialize(this, Opts));

        public static CriteriosPluvial CarregarPluvial(string pasta, out string caminho, out bool criado)
        {
            caminho = Path.Combine(pasta, NomeFicheiro);
            criado = false;
            if (File.Exists(caminho))
                return JsonSerializer.Deserialize<CriteriosPluvial>(File.ReadAllText(caminho), Opts) ?? new CriteriosPluvial();
            var c = new CriteriosPluvial();
            c.Gravar(caminho);
            criado = true;
            return c;
        }
    }
}
