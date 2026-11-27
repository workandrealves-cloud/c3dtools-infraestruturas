using System.Collections.Generic;
using System.ComponentModel;

namespace C3DTools
{
    // =====================================================================================================
    // PAISAGISMO (espaços verdes e arborização) E REGA
    // =====================================================================================================

    public class Especie
    {
        public override string ToString() => $"{Codigo} – {Nome}";
        [DisplayName("Código")] public string Codigo { get; set; } = "";
        [DisplayName("Nome científico (nome comum)")] public string Nome { get; set; } = "";
        [DisplayName("Tipo"), Description("Arvore arruamento, Arvore, Arbusto ou Prado.")] public string Tipo { get; set; } = "";
        [DisplayName("Dimensão de plantação")] public string Dimensao { get; set; } = "";
        [DisplayName("Diâmetro da copa adulta (m)")] public double Copa { get; set; } = 0;
        [DisplayName("Fator de espécie ks (WUCOLS)"), Description("Necessidade hídrica: 0,1–0,3 baixa, 0,4–0,6 moderada, 0,7–0,9 elevada.")] public double Ks { get; set; } = 0.3;
        [DisplayName("Densidade (plantas/m²)"), Description("Arbustos e herbáceas.")] public double Densidade { get; set; } = 0;
        [DisplayName("Proporção no maciço (%)")] public double Proporcao { get; set; } = 0;
    }

    public class ArruamentoArborizado
    {
        public override string ToString() => $"{Eixo}: passeio {LarguraPasseio:0.00} m";
        [DisplayName("Eixo (alinhamento)")] public string Eixo { get; set; } = "";
        [DisplayName("Largura do passeio (m)")] public double LarguraPasseio { get; set; } = 1.6;
        [DisplayName("Lado"), Description("Oposto aos lotes (sem redes enterradas) ou Lotes.")] public string Lado { get; set; } = "Oposto aos lotes";
        [DisplayName("Espécie (código)")] public string Especie { get; set; } = "A1";
    }

    public class CriteriosPaisagismo
    {
        [Category("1. Espaços verdes"), DisplayName("Layer dos espaços verdes"), Description("Polilinhas fechadas dos espaços verdes de cedência.")]
        public string LayerEspacos { get; set; } = "ESPACOS_VERDES";
        [Category("1. Espaços verdes"), DisplayName("Largura da orla arbustiva (m)")] public double FaixaArbustos { get; set; } = 2.0;
        [Category("1. Espaços verdes"), DisplayName("Afastamento das árvores ao limite (m)")] public double RecuoArvores { get; set; } = 3.5;
        [Category("1. Espaços verdes"), DisplayName("Compasso das árvores (m)")] public double CompassoParque { get; set; } = 8.0;
        [Category("1. Espaços verdes"), DisplayName("Área mínima regulamentar por fogo (m²)"), Description("Espaços verdes e de utilização coletiva (Portaria n.º 216-B/2008, habitação em moradia unifamiliar).")]
        public double AreaPorFogo { get; set; } = 28;

        [Category("2. Arborização dos arruamentos"), DisplayName("Arruamentos")]
        public List<ArruamentoArborizado> Arruamentos { get; set; } = new()
        {
            new() { Eixo = "Estrada 1", LarguraPasseio = 2.75, Lado = "Oposto aos lotes", Especie = "A1" },
            new() { Eixo = "Estrada 2", LarguraPasseio = 1.60, Lado = "Oposto aos lotes", Especie = "A1" },
        };
        [Category("2. Arborização dos arruamentos"), DisplayName("Largura livre mínima do passeio (m)"), Description("Percurso acessível (Decreto-Lei n.º 163/2006).")]
        public double LarguraLivre { get; set; } = 1.50;
        [Category("2. Arborização dos arruamentos"), DisplayName("Lado da caldeira (m)")] public double Caldeira { get; set; } = 1.00;
        [Category("2. Arborização dos arruamentos"), DisplayName("Compasso (m)")] public double Compasso { get; set; } = 8.0;
        [Category("2. Arborização dos arruamentos"), DisplayName("Afastamento a colunas de iluminação (m)")] public double AfastColunas { get; set; } = 3.0;
        [Category("2. Arborização dos arruamentos"), DisplayName("Afastamento aos extremos e entroncamentos (m)")] public double AfastExtremos { get; set; } = 10.0;

        [Category("3. Espécies"), DisplayName("Paleta vegetal"), Description("Espécies autóctones ou mediterrânicas adaptadas, nenhuma das quais invasora (Decreto-Lei n.º 92/2019).")]
        public List<Especie> Especies { get; set; } = new()
        {
            new() { Codigo = "A1", Nome = "Celtis australis (lódão-bastardo)", Tipo = "Arvore arruamento", Dimensao = "PAP 14/16 cm, fuste 2,2 m", Copa = 6, Ks = 0.3 },
            new() { Codigo = "A2", Nome = "Quercus suber (sobreiro)", Tipo = "Arvore", Dimensao = "PAP 12/14 cm, em contentor", Copa = 8, Ks = 0.2 },
            new() { Codigo = "A3", Nome = "Olea europaea var. sylvestris (zambujeiro)", Tipo = "Arvore", Dimensao = "PAP 14/16 cm, em contentor", Copa = 6, Ks = 0.2 },
            new() { Codigo = "A4", Nome = "Fraxinus angustifolia (freixo)", Tipo = "Arvore", Dimensao = "PAP 14/16 cm, raiz nua", Copa = 7, Ks = 0.4 },
            new() { Codigo = "B1", Nome = "Pistacia lentiscus (aroeira)", Tipo = "Arbusto", Dimensao = "contentor 3 l", Densidade = 1.5, Proporcao = 25, Ks = 0.2 },
            new() { Codigo = "B2", Nome = "Viburnum tinus (folhado)", Tipo = "Arbusto", Dimensao = "contentor 3 l", Densidade = 1.5, Proporcao = 20, Ks = 0.4 },
            new() { Codigo = "B3", Nome = "Myrtus communis (murta)", Tipo = "Arbusto", Dimensao = "contentor 2 l", Densidade = 2.0, Proporcao = 20, Ks = 0.3 },
            new() { Codigo = "B4", Nome = "Rosmarinus officinalis (alecrim)", Tipo = "Arbusto", Dimensao = "contentor 1 l", Densidade = 4.0, Proporcao = 20, Ks = 0.2 },
            new() { Codigo = "B5", Nome = "Lavandula stoechas (rosmaninho)", Tipo = "Arbusto", Dimensao = "contentor 1 l", Densidade = 4.0, Proporcao = 15, Ks = 0.2 },
            new() { Codigo = "P1", Nome = "Prado de sequeiro (gramíneas e leguminosas autóctones)", Tipo = "Prado", Dimensao = "sementeira 30 g/m²", Ks = 0.1 },
        };

        [Category("4. Rega"), DisplayName("Evapotranspiração de referência ETo (mm/dia, jan–dez)"), Description("Valores médios mensais (FAO Penman-Monteith) – confirmar com a estação do IPMA mais próxima.")]
        public List<double> ETo { get; set; } = new() { 1.2, 1.8, 2.8, 3.6, 4.6, 5.5, 6.0, 5.5, 4.2, 2.7, 1.5, 1.1 };
        [Category("4. Rega"), DisplayName("Precipitação média (mm/mês, jan–dez)")]
        public List<double> Precipitacao { get; set; } = new() { 99, 86, 60, 64, 52, 14, 4, 6, 33, 98, 115, 126 };
        [Category("4. Rega"), DisplayName("Fração de precipitação efetiva")] public double FracaoEfetiva { get; set; } = 0.6;
        [Category("4. Rega"), DisplayName("Fator de densidade kd")] public double Kd { get; set; } = 1.0;
        [Category("4. Rega"), DisplayName("Fator de microclima kmc")] public double Kmc { get; set; } = 1.0;
        [Category("4. Rega"), DisplayName("Eficiência da rega gota-a-gota")] public double Eficiencia { get; set; } = 0.90;
        [Category("4. Rega"), DisplayName("Regar o prado"), Description("Falso = prado de sequeiro (sem rega).")] public bool RegarPrado { get; set; } = false;
        [Category("4. Rega"), DisplayName("Caudal do gotejador (l/h)")] public double CaudalGotejador { get; set; } = 2.2;
        [Category("4. Rega"), DisplayName("Espaçamento dos gotejadores (m)")] public double EspGotejadores { get; set; } = 0.33;
        [Category("4. Rega"), DisplayName("Espaçamento entre linhas gotejadoras (m)")] public double EspLinhas { get; set; } = 0.40;
        [Category("4. Rega"), DisplayName("Gotejadores por árvore")] public int GotejadoresArvore { get; set; } = 6;
        [Category("4. Rega"), DisplayName("Área regada por árvore jovem (m²)")] public double AreaArvore { get; set; } = 3.0;
        [Category("4. Rega"), DisplayName("Caudal disponível na ligação (l/s)")] public double CaudalDisponivel { get; set; } = 0.50;
        [Category("4. Rega"), DisplayName("Janela de rega noturna (h)")] public double JanelaRega { get; set; } = 6;

        [Category("5. Folhas"), DisplayName("Formato das folhas")] public string Formato { get; set; } = "A1";
        [Category("5. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new() { Projeto = "Arquitetura paisagista – espaços verdes e arborização", Desenho = "Plano de plantação e rede de rega" };

        public const string NomeFicheiro = "C3DTools_paisagismo.json";
        public void Gravar(string caminho) => Json<CriteriosPaisagismo>.Gravar(this, caminho);
        public static CriteriosPaisagismo Carregar(string pasta, out string caminho, out bool criado) => Json<CriteriosPaisagismo>.Carregar(pasta, NomeFicheiro, out caminho, out criado);
    }

    // =====================================================================================================
    // RESÍDUOS URBANOS (RSU)
    // =====================================================================================================

    public class FracaoRsu
    {
        public override string ToString() => $"{Nome}: {Contentor}";
        [DisplayName("Fração")] public string Nome { get; set; } = "";
        [DisplayName("Peso na produção (%)"), Description("Vazio na fração de indiferenciados: é o restante.")] public double Percentagem { get; set; }
        [DisplayName("Massa volúmica no contentor (kg/m³)")] public double Densidade { get; set; }
        [DisplayName("Intervalo entre recolhas (dias)")] public double Intervalo { get; set; }
        [DisplayName("Contentor")] public string Contentor { get; set; } = "";
        [DisplayName("Capacidade do contentor (l)")] public double Capacidade { get; set; }
        [DisplayName("Cor")] public string Cor { get; set; } = "";
    }

    public class CriteriosRsu
    {
        [Category("1. Produção"), DisplayName("Capitação (kg/hab/dia)"), Description("Produção de resíduos urbanos por habitante.")] public double Capitacao { get; set; } = 1.40;
        [Category("1. Produção"), DisplayName("Frações e contentores")]
        public List<FracaoRsu> Fracoes { get; set; } = new()
        {
            new() { Nome = "Indiferenciados", Percentagem = 0, Densidade = 180, Intervalo = 2, Contentor = "contentor de 4 rodas em PEAD (EN 840)", Capacidade = 1100, Cor = "cinzento" },
            new() { Nome = "Papel e cartão", Percentagem = 12, Densidade = 60, Intervalo = 7, Contentor = "ecoponto de superfície (EN 13071)", Capacidade = 2500, Cor = "azul" },
            new() { Nome = "Embalagens de plástico e metal", Percentagem = 13, Densidade = 25, Intervalo = 7, Contentor = "ecoponto de superfície (EN 13071)", Capacidade = 2500, Cor = "amarelo" },
            new() { Nome = "Vidro", Percentagem = 7, Densidade = 300, Intervalo = 14, Contentor = "ecoponto de superfície (EN 13071)", Capacidade = 2500, Cor = "verde" },
        };
        [Category("1. Produção"), DisplayName("Taxa de enchimento admissível")] public double Enchimento { get; set; } = 0.85;
        [Category("1. Produção"), DisplayName("Biorresíduos por compostagem doméstica"), Description("Moradias com logradouro: compostor doméstico por lote (fração retirada dos indiferenciados).")]
        public bool CompostagemDomestica { get; set; } = true;
        [Category("1. Produção"), DisplayName("Biorresíduos (%)")] public double Biorresiduos_pct { get; set; } = 37;
        [Category("1. Produção"), DisplayName("Fração compostada (%)"), Description("Parte dos biorresíduos efetivamente desviada pela compostagem doméstica.")] public double Compostada_pct { get; set; } = 50;

        [Category("2. Localização"), DisplayName("Distância máxima às moradias (m)"), Description("Percurso pedonal desde a entrada de cada lote.")] public double DistMax { get; set; } = 100;
        [Category("2. Localização"), DisplayName("Inclinação longitudinal máxima da via (%)")] public double InclinacaoMax { get; set; } = 5;
        [Category("2. Localização"), DisplayName("Raio mínimo em planta (m)"), Description("Fora de curvas apertadas, por visibilidade e segurança na recolha.")] public double RaioMin { get; set; } = 150;
        [Category("2. Localização"), DisplayName("Afastamento a entroncamentos e extremos (m)")] public double AfastEntroncamento { get; set; } = 15;
        [Category("2. Localização"), DisplayName("Penalizar vias de maior tráfego"), Description("Evita o bloqueio de uma via de atravessamento durante a recolha (usa o TMDA dos dados do ruído).")] public bool EvitarTrafego { get; set; } = true;
        [Category("2. Localização"), DisplayName("Layer de localização imposta"), Description("Se tiver um ponto, é usado em vez da localização automática.")] public string LayerImposta { get; set; } = "RSU";
        [Category("2. Localização"), DisplayName("Comprimento da baia (m)")] public double BaiaComprimento { get; set; } = 8.5;
        [Category("2. Localização"), DisplayName("Largura da baia (m)")] public double BaiaLargura { get; set; } = 2.2;

        [Category("5. Folhas"), DisplayName("Formato das folhas")] public string Formato { get; set; } = "A1";
        [Category("5. Folhas"), DisplayName("Legenda das folhas")]
        public Legenda Legenda { get; set; } = new() { Projeto = "Resíduos sólidos urbanos", Desenho = "Planta de localização dos equipamentos de deposição de RSU" };

        public const string NomeFicheiro = "C3DTools_rsu.json";
        public void Gravar(string caminho) => Json<CriteriosRsu>.Gravar(this, caminho);
        public static CriteriosRsu Carregar(string pasta, out string caminho, out bool criado) => Json<CriteriosRsu>.Carregar(pasta, NomeFicheiro, out caminho, out criado);
    }
}
