using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text.Json;

namespace C3DTools
{
    /// Leitura/gravação dos ficheiros C3DTools_*.json (criados com os valores por defeito na 1.ª execução).
    public static class Json<T> where T : new()
    {
        static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        public static void Gravar(T o, string caminho) => File.WriteAllText(caminho, JsonSerializer.Serialize(o, Opts));
        public static T Carregar(string pasta, string nome, out string caminho, out bool criado)
        {
            caminho = Path.Combine(pasta, nome); criado = false;
            if (File.Exists(caminho)) return JsonSerializer.Deserialize<T>(File.ReadAllText(caminho), Opts) ?? new T();
            var c = new T(); Gravar(c, caminho); criado = true; return c;
        }
    }

    // =====================================================================================================
    // ELETRICIDADE (rede de distribuição em baixa tensão)
    // =====================================================================================================

    /// Cabo de BT (características elétricas por km, a 70 °C, isolamento PVC).
    public class Cabo
    {
        public override string ToString() => Designacao;
        [DisplayName("Designação")] public string Designacao { get; set; } = "";
        [DisplayName("Secção de fase (mm²)")] public double Seccao { get; set; }
        [DisplayName("R a 70 °C (Ω/km)")] public double R { get; set; }
        [DisplayName("X (Ω/km)")] public double X { get; set; } = 0.08;
        [DisplayName("Intensidade admissível enterrado (A)"), Description("Valor de catálogo para cabo enterrado a 0,70 m, solo a 20 °C, resistividade térmica 1 K·m/W.")]
        public double Iz { get; set; }
    }

    public class CriteriosEletricidade
    {
        [Category("9. Avançado"), DisplayName("Nome do eixo")] public string Alinhamento { get; set; } = "Eletricidade";
        [Category("9. Avançado"), DisplayName("Layer das portinholas"), Description("Pontos de entrega de cada lote. Vazio ou sem pontos = pontos da layer RAMAIS_GAS ou RAMAIS_AGUA.")]
        public string LayerPortinholas { get; set; } = "RAMAIS_ELETRICIDADE";
        [Category("1. Ligação à rede"), DisplayName("Ligação no fim do eixo")] public bool LigacaoNoFim { get; set; } = false;
        [Category("1. Ligação à rede"), DisplayName("Origem da alimentação"), Description("Texto da planta e da memória.")]
        public string Origem { get; set; } = "posto de transformação existente (a confirmar pelo operador da rede de distribuição)";
        [Category("1. Ligação à rede"), DisplayName("Potência disponível no PT (kVA)"), Description("0 = não indicada pelo operador da rede.")]
        public double PotenciaPT_kVA { get; set; } = 0;
        [Category("1. Ligação à rede"), DisplayName("PT no centro de cargas se a queda de tensão exceder o limite"),
         Description("Com a alimentação no início do eixo a queda de tensão excede o limite: propõe-se o posto de transformação no centro de cargas da rede.")]
        public bool PTNoCentroCargas { get; set; } = true;
        [Category("1. Ligação à rede"), DisplayName("Tensão composta (V)")] public double Tensao { get; set; } = 400;

        [Category("2. Cargas"), DisplayName("Potência por lote (kVA)"), Description("Potência a requisitar por fogo/lote (ex.: 10,35 kVA trifásico = 3 × 15 A).")]
        public double PotenciaLote_kVA { get; set; } = 10.35;
        [Category("2. Cargas"), DisplayName("Fator de potência")] public double CosPhi { get; set; } = 0.95;
        [Category("2. Cargas"), DisplayName("Coeficientes de simultaneidade"), Description("N.º mínimo de fogos → coeficiente (RTIEBT, secção 803, edifícios de habitação).")]
        public List<double[]> Simultaneidade { get; set; } = new()
        {
            new[] { 1, 1.0 }, new[] { 5, 0.78 }, new[] { 10, 0.63 }, new[] { 15, 0.53 }, new[] { 20, 0.49 }, new[] { 25, 0.46 },
            new[] { 30, 0.44 }, new[] { 35, 0.42 }, new[] { 40, 0.41 }, new[] { 50, 0.40 },
        };

        [Category("3. Cabos e quedas de tensão"), DisplayName("Cabos da rede")]
        public List<Cabo> Cabos { get; set; } = new()
        {
            new() { Designacao = "LSVAV 4x16", Seccao = 16, R = 2.29, X = 0.09, Iz = 75 },
            new() { Designacao = "LSVAV 3x95+50", Seccao = 95, R = 0.386, X = 0.08, Iz = 215 },
            new() { Designacao = "LSVAV 3x185+95", Seccao = 185, R = 0.198, X = 0.08, Iz = 310 },
        };
        [Category("3. Cabos e quedas de tensão"), DisplayName("Secção mínima da rede (mm²)")] public double SeccaoMinRede { get; set; } = 95;
        [Category("3. Cabos e quedas de tensão"), DisplayName("Cabo dos ramais")] public string CaboRamal { get; set; } = "LSVAV 4x16";
        [Category("3. Cabos e quedas de tensão"), DisplayName("Queda de tensão máxima (%)"), Description("Do PT à portinhola mais desfavorável.")]
        public double QuedaMax_pct { get; set; } = 5.0;
        [Category("3. Cabos e quedas de tensão"), DisplayName("Fator de correção de Iz"), Description("Agrupamento de cabos, temperatura e resistividade do solo.")]
        public double FatorIz { get; set; } = 0.85;
        [Category("3. Cabos e quedas de tensão"), DisplayName("Fusíveis normalizados (A)")]
        public List<double> Fusiveis { get; set; } = new() { 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400 };

        [Category("4. Armários e valas"), DisplayName("Portinholas por armário")] public int LotesPorArmario { get; set; } = 4;
        [Category("4. Armários e valas"), DisplayName("Distância máxima no armário (m)"), Description("Lotes mais afastados do que isto (ao longo da rede) ficam noutro armário.")]
        public double DistArmario { get; set; } = 35;
        [Category("4. Armários e valas"), DisplayName("Profundidade dos cabos (m)")] public double Profundidade { get; set; } = 0.70;
        [Category("4. Armários e valas"), DisplayName("Profundidade nas travessias (m)")] public double ProfundidadeTravessia { get; set; } = 1.00;

        [Category("5. Folhas"), DisplayName("Formato das folhas")] public string Formato { get; set; } = "A1";
        [Category("5. Folhas"), DisplayName("Escala da planta (1/n)")] public double EscalaPlanta { get; set; } = 200;
        [Category("5. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new() { Projeto = "Infraestruturas elétricas – rede de distribuição em BT", Desenho = "Planta da rede de distribuição de energia elétrica em BT" };

        public const string NomeFicheiro = "C3DTools_eletricidade.json";
        public void Gravar(string caminho) => Json<CriteriosEletricidade>.Gravar(this, caminho);
        public static CriteriosEletricidade Carregar(string pasta, out string caminho, out bool criado) => Json<CriteriosEletricidade>.Carregar(pasta, NomeFicheiro, out caminho, out criado);
    }

    // =====================================================================================================
    // ILUMINAÇÃO PÚBLICA (EN 13201)
    // =====================================================================================================

    public class Luminaria
    {
        public override string ToString() => $"{Fluxo_lm:0} lm / {Potencia_W:0} W";
        [DisplayName("Fluxo luminoso (lm)")] public double Fluxo_lm { get; set; }
        [DisplayName("Potência do sistema (W)")] public double Potencia_W { get; set; }
    }

    /// Classe de iluminação por arruamento (EN 13201-2) e geometria da instalação.
    public class ViaIluminacao
    {
        public override string ToString() => $"{Eixo}: {Classe}";
        [DisplayName("Eixo (nome do alinhamento)")] public string Eixo { get; set; } = "";
        [DisplayName("Classe EN 13201-2"), Description("P1…P6 (peões e velocidade reduzida) ou C0…C5 (iluminância na faixa; C4 ≈ M4, C5 ≈ M5).")]
        public string Classe { get; set; } = "P3";
        [DisplayName("Altura de montagem (m)")] public double Altura { get; set; } = 6;
        [DisplayName("Disposição"), Description("Unilateral (lado dos lotes) ou Bilateral alternada.")]
        public string Disposicao { get; set; } = "Unilateral";
    }

    public class CriteriosIluminacao
    {
        [Category("1. Classes e geometria"), DisplayName("Classes por arruamento"), Description("Arruamentos não listados usam a classe por defeito.")]
        public List<ViaIluminacao> Vias { get; set; } = new()
        {
            new() { Eixo = "Estrada 1", Classe = "C5", Altura = 8 },
            new() { Eixo = "Estrada 2", Classe = "P3", Altura = 6 },
        };
        [Category("1. Classes e geometria"), DisplayName("Classe por defeito")] public string ClassePorDefeito { get; set; } = "P3";
        [Category("1. Classes e geometria"), DisplayName("Altura por defeito (m)")] public double AlturaPorDefeito { get; set; } = 6;
        [Category("1. Classes e geometria"), DisplayName("Avanço da luminária (m)"), Description("Do eixo da coluna para o lado da faixa.")]
        public double Avanco { get; set; } = 0.5;
        [Category("1. Classes e geometria"), DisplayName("Afastamento da coluna ao lancil (m)")] public double AfastLancil { get; set; } = 0.50;
        [Category("1. Classes e geometria"), DisplayName("Espaçamento mínimo (m)")] public double EspMin { get; set; } = 15;
        [Category("1. Classes e geometria"), DisplayName("Espaçamento máximo (m)")] public double EspMax { get; set; } = 40;
        [Category("1. Classes e geometria"), DisplayName("Relação máxima espaçamento/altura"), Description("Limita o espaçamento a k·H para garantir a uniformidade longitudinal.")]
        public double RelacaoEspAltura { get; set; } = 5.0;
        [Category("1. Classes e geometria"), DisplayName("Layer das colunas existentes/impostas"), Description("Se tiver pontos, são usados em vez da implantação automática.")]
        public string LayerColunas { get; set; } = "COLUNAS_IP";

        [Category("2. Luminárias"), DisplayName("Luminárias disponíveis"), Description("LED, ULOR = 0 %. Escolhe-se a de menor potência por km que cumpra a classe.")]
        public List<Luminaria> Luminarias { get; set; } = new()
        {
            new() { Fluxo_lm = 2000, Potencia_W = 15 }, new() { Fluxo_lm = 3000, Potencia_W = 22 }, new() { Fluxo_lm = 4500, Potencia_W = 32 },
            new() { Fluxo_lm = 6000, Potencia_W = 42 }, new() { Fluxo_lm = 8000, Potencia_W = 56 },
        };
        [Category("2. Luminárias"), DisplayName("Fator de manutenção")] public double FatorManutencao { get; set; } = 0.85;
        [Category("2. Luminárias"), DisplayName("Temperatura de cor (K)")] public double TemperaturaCor { get; set; } = 3000;
        [Category("2. Luminárias"), DisplayName("Abertura longitudinal da distribuição"), Description("Fator de alongamento da distribuição fotométrica ao longo da via (modelo genérico de luminária viária).")]
        public double Alongamento { get; set; } = 1.4;
        [Category("2. Luminárias"), DisplayName("Horas de funcionamento por ano (h)")] public double HorasAno { get; set; } = 4100;
        [Category("2. Luminárias"), DisplayName("Redução de fluxo noturna (%)"), Description("Regulação entre as 00h e as 06h (0 = sem regulação).")]
        public double Regulacao_pct { get; set; } = 30;

        [Category("3. Alimentação"), DisplayName("Cabo dos circuitos")] public string Cabo { get; set; } = "LSVAV 4x16";
        [Category("3. Alimentação"), DisplayName("Queda de tensão máxima (%)")] public double QuedaMax_pct { get; set; } = 3.0;

        [Category("5. Folhas"), DisplayName("Formato das folhas")] public string Formato { get; set; } = "A1";
        [Category("5. Folhas"), DisplayName("Escala da planta (1/n)")] public double EscalaPlanta { get; set; } = 200;
        [Category("5. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new() { Projeto = "Infraestruturas elétricas – iluminação pública", Desenho = "Planta da rede de iluminação pública" };

        public const string NomeFicheiro = "C3DTools_iluminacao.json";
        public void Gravar(string caminho) => Json<CriteriosIluminacao>.Gravar(this, caminho);
        public static CriteriosIluminacao Carregar(string pasta, out string caminho, out bool criado) => Json<CriteriosIluminacao>.Carregar(pasta, NomeFicheiro, out caminho, out criado);
    }

    // =====================================================================================================
    // ITUR (infraestruturas de telecomunicações em loteamentos, urbanizações e conjuntos de edifícios)
    // =====================================================================================================

    public class CamaraItur
    {
        public override string ToString() => $"{Tipo} ({Comprimento:0.00}×{Largura:0.00}×{Altura:0.00} m)";
        [DisplayName("Tipo")] public string Tipo { get; set; } = "";
        [DisplayName("Comprimento interior (m)")] public double Comprimento { get; set; }
        [DisplayName("Largura interior (m)")] public double Largura { get; set; }
        [DisplayName("Profundidade interior (m)")] public double Altura { get; set; }
        [DisplayName("Uso"), Description("Principal, Derivação ou Lote.")] public string Uso { get; set; } = "";
    }

    public class CriteriosItur
    {
        [Category("9. Avançado"), DisplayName("Nome do eixo")] public string Alinhamento { get; set; } = "ITUR";
        [Category("9. Avançado"), DisplayName("Layer das entradas dos lotes"), Description("Vazio ou sem pontos = pontos da layer RAMAIS_GAS ou RAMAIS_AGUA.")]
        public string LayerEntradas { get; set; } = "RAMAIS_ITUR";
        [Category("1. Ligação aos operadores"), DisplayName("Ligação no fim do eixo")] public bool LigacaoNoFim { get; set; } = false;
        [Category("1. Ligação aos operadores"), DisplayName("Ponto de ligação"), Description("Texto da planta e da memória.")]
        public string Ligacao { get; set; } = "câmara de visita das redes públicas dos operadores (a confirmar)";
        [Category("1. Ligação aos operadores"), DisplayName("Tipo de ITUR")] public string Tipo { get; set; } = "ITUR pública";

        [Category("2. Tubagem"), DisplayName("Tubos da rede principal"), Description("Texto e n.º de tubos (ex.: 3 tubos PEAD Ø110 + 1 tritubo Ø40). Confirmar com o Manual ITUR em vigor.")]
        public int TubosPrincipal { get; set; } = 3;
        [Category("2. Tubagem"), DisplayName("Diâmetro dos tubos principais (mm)")] public int DiamPrincipal { get; set; } = 110;
        [Category("2. Tubagem"), DisplayName("Tritubos Ø40 na rede principal")] public int Tritubos { get; set; } = 1;
        [Category("2. Tubagem"), DisplayName("Tubos por ligação de lote")] public int TubosLote { get; set; } = 2;
        [Category("2. Tubagem"), DisplayName("Diâmetro dos tubos de lote (mm)")] public int DiamLote { get; set; } = 40;
        [Category("2. Tubagem"), DisplayName("Material")] public string Material { get; set; } = "PEAD corrugado de dupla parede";
        [Category("2. Tubagem"), DisplayName("Recobrimento mínimo (m)")] public double Recobrimento { get; set; } = 0.60;
        [Category("2. Tubagem"), DisplayName("Recobrimento nas travessias (m)")] public double RecobrimentoTravessia { get; set; } = 0.80;

        [Category("3. Câmaras de visita"), DisplayName("Distância máxima entre câmaras (m)")] public double DistMaxCamaras { get; set; } = 60;
        [Category("3. Câmaras de visita"), DisplayName("Ângulo de mudança de direção com câmara (°)")] public double AnguloCamara { get; set; } = 30;
        [Category("3. Câmaras de visita"), DisplayName("Tipos de câmara")]
        public List<CamaraItur> Camaras { get; set; } = new()
        {
            new() { Tipo = "CVR2", Comprimento = 0.80, Largura = 0.60, Altura = 0.80, Uso = "Principal" },
            new() { Tipo = "CVR3", Comprimento = 1.20, Largura = 0.80, Altura = 0.90, Uso = "Derivação" },
            new() { Tipo = "CVR1", Comprimento = 0.60, Largura = 0.40, Altura = 0.60, Uso = "Lote" },
        };

        [Category("5. Folhas"), DisplayName("Formato das folhas")] public string Formato { get; set; } = "A1";
        [Category("5. Folhas"), DisplayName("Escala da planta (1/n)")] public double EscalaPlanta { get; set; } = 200;
        [Category("5. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new() { Projeto = "Infraestruturas de telecomunicações (ITUR)", Desenho = "Planta da rede de tubagens e câmaras de visita" };

        public const string NomeFicheiro = "C3DTools_itur.json";
        public void Gravar(string caminho) => Json<CriteriosItur>.Gravar(this, caminho);
        public static CriteriosItur Carregar(string pasta, out string caminho, out bool criado) => Json<CriteriosItur>.Carregar(pasta, NomeFicheiro, out caminho, out criado);
    }

    // =====================================================================================================
    // RUÍDO (mapa de ruído, CNOSSOS-EU / RGR)
    // =====================================================================================================

    /// Via com tráfego rodoviário (fonte de ruído).
    public class FonteRuido
    {
        public override string ToString() => $"{Nome} ({TMDA:0} veíc./dia)";
        [DisplayName("Eixo (alinhamento) ou layer")] public string Eixo { get; set; } = "";
        [DisplayName("Nome da via")] public string Nome { get; set; } = "";
        [DisplayName("TMDA (veículos/dia)")] public double TMDA { get; set; } = 1000;
        [DisplayName("Pesados médios (%)"), Description("Categoria 2 da CNOSSOS-EU.")] public double PesadosMedios_pct { get; set; } = 2;
        [DisplayName("Pesados (%)"), Description("Categoria 3 da CNOSSOS-EU.")] public double Pesados_pct { get; set; } = 1;
        [DisplayName("Velocidade (km/h)")] public double Velocidade { get; set; } = 50;
        [DisplayName("Correção do pavimento (dB)"), Description("0 = pavimento de referência (betão betuminoso denso).")]
        public double CorrecaoPavimento { get; set; } = 0;
        [DisplayName("Largura da faixa (m)"), Description("Faixa de rodagem (solo refletor, G = 0); as duas filas de tráfego ficam a ±1/4 da largura.")]
        public double Largura { get; set; } = 6.5;
        [DisplayName("Tráfego diurno (veíc./h)"), Description("Média horária 7h–20h. 0 = a partir do TMDA.")] public double QDia { get; set; } = 0;
        [DisplayName("Tráfego no entardecer (veíc./h)"), Description("Média horária 20h–23h. 0 = a partir do TMDA.")] public double QEntardecer { get; set; } = 0;
        [DisplayName("Tráfego noturno (veíc./h)"), Description("Média horária 23h–7h. 0 = a partir do TMDA.")] public double QNoite { get; set; } = 0;
        [DisplayName("Via existente"), Description("Faz parte da situação de referência (sem o loteamento).")] public bool Existente { get; set; } = true;
        [DisplayName("Incluída no mapa municipal"), Description("Não: a via não foi modelada no mapa de ruído municipal (sem faixa de ruído ao longo dela); o seu tráfego existente é calculado pela CNOSSOS-EU e somado ao mapa na situação de referência e na futura.")] public bool IncluidaNoMapa { get; set; } = true;
        [DisplayName("Origem do TMDA"), Description("Contagem, dados municipais ou estimativa (com a justificação); aparece no quadro de tráfego da memória.")] public string OrigemTMDA { get; set; } = "Estimativa";
        [DisplayName("Recebe tráfego do loteamento"), Description("Via de acesso aos lotes: o tráfego gerado reparte-se pelas vias assinaladas.")] public bool Acesso { get; set; } = true;
    }

    /// Fonte industrial (área desenhada numa layer), com potência sonora por unidade de área.
    public class FonteIndustrial
    {
        public override string ToString() => $"{Nome} ({Layer})";
        [DisplayName("Layer")] public string Layer { get; set; } = "RUIDO_INDUSTRIA";
        [DisplayName("Designação")] public string Nome { get; set; } = "Indústria";
        [DisplayName("Potência sonora por m² (dB(A))"), Description("Valores de referência para planeamento: 60 dB(A)/m² (indústria ligeira), 65 dB(A)/m² (indústria pesada).")] public double LwA_m2 { get; set; } = 60;
        [DisplayName("Altura da fonte (m)")] public double Altura { get; set; } = 4;
        [DisplayName("Funciona no período diurno")] public bool Dia { get; set; } = true;
        [DisplayName("Funciona no entardecer")] public bool Entardecer { get; set; } = false;
        [DisplayName("Funciona no período noturno")] public bool Noite { get; set; } = false;
    }

    /// Zona habitacional existente: gera tráfego local na via indicada.
    public class ZonaHabitacional
    {
        public override string ToString() => $"{Layer}: {Fogos} fogos";
        [DisplayName("Layer")] public string Layer { get; set; } = "RUIDO_HABITACAO";
        [DisplayName("N.º de fogos"), Description("0 = um fogo por polígono da layer.")] public int Fogos { get; set; } = 0;
        [DisplayName("Carros por habitação")] public double CarrosPorFogo { get; set; } = 1.5;
        [DisplayName("Viagens por carro e por dia")] public double Viagens { get; set; } = 2.5;
        [DisplayName("Via servida (eixo ou layer)")] public string Via { get; set; } = "";
    }

    /// Cor da legenda de um mapa de ruído e o intervalo de níveis correspondente.
    public class ClasseCor
    {
        public override string ToString() => $"{Min:0}–{Max:0} dB(A): RGB({R},{G},{B})";
        public int R { get; set; }
        public int G { get; set; }
        public int B { get; set; }
        [DisplayName("Mínimo (dB(A))")] public double Min { get; set; }
        [DisplayName("Máximo (dB(A))")] public double Max { get; set; }
    }

    /// Fonte de informação consultada (mapa municipal, estudo, contagem de tráfego).
    public class ReferenciaRuido
    {
        public override string ToString() => Titulo;
        public string Titulo { get; set; } = "";
        public string Entidade { get; set; } = "";
        public string Ano { get; set; } = "";
        public string Url { get; set; } = "";
        public string Tipo { get; set; } = "";
        public string Nota { get; set; } = "";
    }

    /// Dados urbanísticos de um lote (quadro sinótico da operação de loteamento).
    public class LoteQuadro
    {
        public override string ToString() => Lote;
        [DisplayName("Lote")] public string Lote { get; set; } = "";
        [DisplayName("Área do lote (m²)")] public double Area { get; set; }
        [DisplayName("Área de implantação (m²)")] public double Implantacao { get; set; }
        [DisplayName("Superfície de pavimento (m²)")] public double SP { get; set; }
        [DisplayName("Cota de soleira (m)")] public double CotaSoleira { get; set; }
        [DisplayName("Pisos acima da soleira")] public int Pisos { get; set; } = 2;
        [DisplayName("Pisos abaixo da soleira")] public int PisosAbaixo { get; set; }
        [DisplayName("Altura da fachada (m)")] public double AlturaFachada { get; set; } = 7;
        [DisplayName("Altura da edificação (m)")] public double AlturaEdificacao { get; set; } = 8.5;
        [DisplayName("Uso")] public string Uso { get; set; } = "Habitação";
        [DisplayName("N.º de fogos"), Description("0 = os \"fogos por lote\" dos dados da obra (habitação) ou nenhum (outros usos).")]
        public int Fogos { get; set; }
    }

    public class CriteriosRuido
    {
        [Category("1. Classificação acústica"), DisplayName("Classificação da zona"), Description("Mista, Sensível, Sensível junto a GIT existente, ou Não classificada (art.º 11.º do RGR). Confirmar no PDM.")]
        public string Zona { get; set; } = "Mista";
        [Category("1. Classificação acústica"), DisplayName("Concelho / PDM")] public string Pdm { get; set; } = "PDM do concelho (classificação acústica a confirmar na planta de ordenamento)";

        // por defeito só o arruamento do loteamento, com o tráfego que o próprio loteamento gera; as vias existentes
        // (nome, TMDA) são dados de cada projeto e acrescentam-se nos Dados do projeto
        [Category("2. Tráfego"), DisplayName("Vias (fontes de ruído)"), Description("Eixo = nome do alinhamento (ex.: Estrada 1) ou layer com polilinhas de outras vias.")]
        public List<FonteRuido> Fontes { get; set; } = new()
        {
            new() { Eixo = "Estrada 1", Nome = "Arruamento do loteamento (proposto)", TMDA = 0, PesadosMedios_pct = 1, Pesados_pct = 0, Velocidade = 30,
                    Existente = false, IncluidaNoMapa = false, OrigemTMDA = "Só tráfego gerado pelo loteamento" },
        };
        [Category("0. Situação de referência"), DisplayName("Origem do ruído existente"), Description("Automático: mapas municipais se estiverem inseridos no desenho (layers RUIDO_MAPA_LDEN e RUIDO_MAPA_LN); senão, modelo das vias, indústrias e habitação existentes.")]
        public string Referencia { get; set; } = "Automático";
        [Category("0. Situação de referência"), DisplayName("Layer do mapa Lden existente")] public string LayerMapaLden { get; set; } = "RUIDO_MAPA_LDEN";
        [Category("0. Situação de referência"), DisplayName("Layer do mapa Ln existente")] public string LayerMapaLn { get; set; } = "RUIDO_MAPA_LN";
        [Category("0. Situação de referência"), DisplayName("Cores da legenda do mapa Lden")] public List<ClasseCor> PaletaLden { get; set; } = PaletaPadrao(45);
        [Category("0. Situação de referência"), DisplayName("Cores da legenda do mapa Ln")] public List<ClasseCor> PaletaLn { get; set; } = PaletaPadrao(45);
        [Category("0. Situação de referência"), DisplayName("Raio de calibração das lacunas (m)"), Description("Zonas do mapa sem cor legível (marcadores, legendas, textos): preenchidas pelo modelo CNOSSOS-EU das vias existentes, corrigido pelo desvio mapa–modelo dos pontos legíveis até esta distância.")] public double RaioLacunas { get; set; } = 60;
        [Category("0. Situação de referência"), DisplayName("Mapa municipal (designação)"), Description("Título, entidade e data do mapa de ruído usado.")] public string MapaFonte { get; set; } = "";
        [Category("0. Situação de referência"), DisplayName("Fontes consultadas")] public List<ReferenciaRuido> Referencias { get; set; } = new();
        [Category("0. Situação de referência"), DisplayName("Indústrias existentes")] public List<FonteIndustrial> Industrias { get; set; } = new() { new() };
        [Category("0. Situação de referência"), DisplayName("Zonas habitacionais existentes")] public List<ZonaHabitacional> Habitacao { get; set; } = new() { new() };
        [Category("0. Situação de referência"), DisplayName("Carros por fogo do loteamento")] public double CarrosPorFogo { get; set; } = 1.5;
        [Category("0. Situação de referência"), DisplayName("Viagens por carro e por dia")] public double ViagensPorCarro { get; set; } = 2.5;

        [Category("2. Tráfego"), DisplayName("Tráfego no período diurno (%)"), Description("Parte do TMDA entre as 7h e as 20h.")] public double PctDia { get; set; } = 80;
        [Category("2. Tráfego"), DisplayName("Tráfego no entardecer (%)"), Description("20h–23h.")] public double PctEntardecer { get; set; } = 12;
        [Category("2. Tráfego"), DisplayName("Tráfego noturno (%)"), Description("23h–7h.")] public double PctNoite { get; set; } = 8;
        [Category("2. Tráfego"), DisplayName("Temperatura média do ar (°C)")] public double Temperatura { get; set; } = 16;

        [Category("3. Propagação"), DisplayName("Probabilidade de condições favoráveis – dia")] public double PFavDia { get; set; } = 0.50;
        [Category("3. Propagação"), DisplayName("Probabilidade de condições favoráveis – entardecer")] public double PFavEntardecer { get; set; } = 0.75;
        [Category("3. Propagação"), DisplayName("Probabilidade de condições favoráveis – noite")] public double PFavNoite { get; set; } = 1.00;
        [Category("3. Propagação"), DisplayName("Fator de solo G (zonas não pavimentadas)")] public double GSolo { get; set; } = 1.0;
        [Category("3. Propagação"), DisplayName("Altura dos edifícios existentes (m)"), Description("Edifícios da layer EDIFICIO do levantamento.")]
        public double AlturaExistentes { get; set; } = 6;
        [Category("3. Propagação"), DisplayName("Distância máxima de propagação (m)")] public double DistMax { get; set; } = 500;

        [Category("4. Mapa"), DisplayName("Malha de cálculo (m)")] public double Malha { get; set; } = 4;
        [Category("4. Mapa"), DisplayName("Altura dos recetores (m)"), Description("4 m acima do solo (Decreto-Lei n.º 146/2006 e diretrizes da APA).")]
        public double AlturaRecetor { get; set; } = 4;
        [Category("4. Mapa"), DisplayName("Margem à volta do loteamento (m)")] public double Margem { get; set; } = 40;
        [Category("4. Mapa"), DisplayName("Pé-direito por piso (m)")] public double PeDireito { get; set; } = 3.0;

        [Category("5. Quadro sinótico"), DisplayName("Lotes"), Description("Lidos do quadro sinótico (ficheiro indicado em Obra) ou preenchidos aqui.")]
        public List<LoteQuadro> Lotes { get; set; } = new();

        [Category("6. Folhas"), DisplayName("Formato das folhas")] public string Formato { get; set; } = "A1";
        [Category("6. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new() { Projeto = "Acústica – mapa de ruído do loteamento", Desenho = "Mapa de ruído – indicador Lden" };

        public const string NomeFicheiro = "C3DTools_ruido.json";
        public void Gravar(string caminho) => Json<CriteriosRuido>.Gravar(this, caminho);
        public static CriteriosRuido Carregar(string pasta, out string caminho, out bool criado) => Json<CriteriosRuido>.Carregar(pasta, NomeFicheiro, out caminho, out criado);

        /// Paleta de 5 dB (cores da escala NF S31-130 / NoiseModelling), a partir de 'inicio' dB(A); confirmar com a legenda do mapa.
        /// Escala de cores das Diretrizes da APA para mapas de ruído (classes de 5 dB(A): &lt;45, 45–50, …, 70–75, ≥75),
        /// usada nos mapas municipais portugueses. Outras escalas: ler a legenda (IA) ou editar as cores.
        public static List<ClasseCor> PaletaPadrao(double inicio = 45)
        {
            int[][] rgb = { new[] { 69, 167, 17 }, new[] { 252, 255, 121 }, new[] { 250, 212, 130 }, new[] { 247, 173, 32 },
                            new[] { 244, 39, 23 }, new[] { 188, 36, 42 }, new[] { 247, 34, 206 }, new[] { 34, 74, 166 } };
            var l = new List<ClasseCor>();
            for (int i = 0; i < rgb.Length; i++) l.Add(new ClasseCor { R = rgb[i][0], G = rgb[i][1], B = rgb[i][2], Min = i == 0 ? 0 : inicio - 5 + 5 * i, Max = i == rgb.Length - 1 ? 99 : inicio + 5 * i });
            return l;
        }

        /// Valores limite do art.º 11.º do RGR (Lden, Ln) para a classificação indicada.
        public (double lden, double ln) Limites() => (Zona ?? "").ToLowerInvariant() switch
        {
            var z when z.Contains("git") || z.Contains("grande") => (65, 55),
            var z when z.StartsWith("sens") => (55, 45),
            var z when z.StartsWith("n") => (63, 53),
            _ => (65, 55),
        };
    }
}
