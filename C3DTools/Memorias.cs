using System.ComponentModel;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;

namespace C3DTools
{
    /// <summary>
    /// Dados da operação urbanística para as memórias descritivas (C3DTools_memorias.json na pasta do DWG,
    /// criado na 1.ª execução a partir das legendas das folhas).
    /// </summary>
    public class DadosMemoria
    {
        [Category("3. Responsável"), DisplayName("Gabinete"), Description("Vazio = sem identificação.")]
        public string Gabinete { get; set; } = "";
        [Category("1. Obra"), DisplayName("Obra")]
        public string Obra { get; set; } = "Operação de loteamento com obras de urbanização";
        [Category("1. Obra"), DisplayName("Morada")]
        public string Morada { get; set; } = "";                    // ex.: "Av.ª Exemplo e Rua Exemplo"
        [Category("1. Obra"), DisplayName("Freguesia")]
        public string Freguesia { get; set; } = "";
        [Category("1. Obra"), DisplayName("Concelho")]
        public string Concelho { get; set; } = "";
        [Category("1. Obra"), DisplayName("Distrito")]
        public string Distrito { get; set; } = "";
        [Category("1. Obra"), DisplayName("Requerente")]
        public string Requerente { get; set; } = "";
        [Category("2. População"), DisplayName("N.º de lotes"), Description("0 = n.º de fogos do gás.")]
        public int NumLotes { get; set; } = 0;                       // 0 = n.º de fogos do C3DGAS
        [Category("2. População"), DisplayName("Quadro sinótico (xlsx)"), Description("Quadro urbanístico da operação de loteamento (Excel): áreas, cotas de soleira, pisos, alturas e usos dos lotes.")]
        [System.ComponentModel.Editor(typeof(System.Windows.Forms.Design.FileNameEditor), typeof(System.Drawing.Design.UITypeEditor))]
        public string QuadroSinotico { get; set; } = "";
        [Category("2. População"), DisplayName("Fogos por lote")]
        public int FogosPorLote { get; set; } = 1;
        [Category("2. População"), DisplayName("Uso")]
        public string Uso { get; set; } = "habitação unifamiliar";
        [Category("2. População"), DisplayName("Habitantes por fogo")]
        public double HabPorFogo { get; set; } = 3;
        [Category("2. População"), DisplayName("Pisos acima do solo")]
        public int PisosAcimaSolo { get; set; } = 2;
        [Category("1. Obra"), DisplayName("Fase")]
        public string Fase { get; set; } = "Projeto de Licenciamento";
        [Category("3. Responsável"), DisplayName("Técnico")]
        public string Tecnico { get; set; } = "";
        [Category("3. Responsável"), DisplayName("Inscrição"), Description("Ex.: Engenheiro Civil, OE n.º ...")]
        public string Inscricao { get; set; } = "";                 // ex.: "Engenheiro Civil, OE n.º ..."
        [Category("3. Responsável"), DisplayName("Local da assinatura")]
        public string LocalAssinatura { get; set; } = "";
        [Category("1. Obra"), DisplayName("Data"), Description("Vazio = data de hoje.")]
        public string Data { get; set; } = "";                      // vazio = data de hoje
        [Category("1. Obra"), DisplayName("Versão")]
        public string Versao { get; set; } = "0";
        [Category("4. Entidades"), DisplayName("Entidade gestora (água e saneamento)")]
        public string EntidadeGestora { get; set; } = "";           // água e saneamento (vazio = a dos critérios)
        [Category("4. Entidades"), DisplayName("Distribuidora de gás")]
        public string DistribuidoraGas { get; set; } = "operador da rede de distribuição de gás da área de concessão";
        [Category("4. Entidades"), DisplayName("Levantamento topográfico")]
        public string Levantamento { get; set; } = "levantamento topográfico georreferenciado no sistema PT-TM06/ETRS89, com altimetria referida ao marégrafo de Cascais";
        [Category("4. Entidades"), DisplayName("Notas finais"), Description("Texto livre no fim de cada memória.")]
        public Dictionary<string, string> NotasFinais { get; set; } = new();   // texto livre no fim de cada memória ("Drenagem", "Agua", "Gas", "Viaria")

        public const string NomeFicheiro = "C3DTools_memorias.json";
        static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public void Gravar(string caminho) => File.WriteAllText(caminho, JsonSerializer.Serialize(this, Opts));

        public static DadosMemoria Carregar(string pasta, Legenda leg, out string caminho, out bool criado)
        {
            caminho = Path.Combine(pasta, NomeFicheiro); criado = false;
            if (File.Exists(caminho)) return JsonSerializer.Deserialize<DadosMemoria>(File.ReadAllText(caminho), Opts) ?? new DadosMemoria();
            var d = new DadosMemoria();
            if (leg != null)
            {
                d.Requerente = leg.Requerente; d.Concelho = leg.Concelho; d.Tecnico = leg.Tecnico; d.Versao = leg.Versao;
                var l = (leg.Local ?? "").Split(new[] { " - ", " – " }, StringSplitOptions.None);
                d.Morada = l[0].Trim(); if (l.Length > 1) d.Freguesia = l[1].Trim();
            }
            File.WriteAllText(caminho, JsonSerializer.Serialize(d, Opts)); criado = true;
            return d;
        }
    }

    /// <summary>Leitura de tabelas CSV (separador ';', decimais com vírgula) gravadas pelos comandos de cálculo.</summary>
    public class TabelaCsv
    {
        public List<string> Cab = new();
        public List<string[]> Linhas = new();
        public static readonly CultureInfo PT = CultureInfo.GetCultureInfo("pt-PT");

        /// Lê o bloco n.º 'bloco' (blocos separados por linhas em branco).
        public static TabelaCsv Ler(string f, int bloco = 0)
        {
            if (!File.Exists(f)) return null;
            var t = new TabelaCsv(); int k = 0; bool cab = true;
            foreach (var l0 in File.ReadAllLines(f, Encoding.UTF8))
            {
                var l = l0.TrimEnd();
                if (l.Length == 0) { if (k == bloco && !cab) break; k++; cab = true; continue; }
                if (k != bloco) continue;
                if (cab) { t.Cab = l.Split(';').ToList(); cab = false; } else t.Linhas.Add(l.Split(';'));
            }
            return t;
        }

        public int Col(string nome) => Cab.FindIndex(c => c.StartsWith(nome, StringComparison.OrdinalIgnoreCase));
        public string S(string[] l, string col) { int i = Col(col); return i >= 0 && i < l.Length ? l[i] : ""; }
        public double D(string[] l, string col) => double.TryParse(S(l, col), NumberStyles.Float, PT, out var v) ? v : double.NaN;
    }

    public static partial class Memorias
    {
        public static readonly CultureInfo PT = CultureInfo.GetCultureInfo("pt-PT");
        public static string N(double v, int d = 2) => double.IsNaN(v) ? "–" : v.ToString("N" + d, PT);
        public static string Pct(double v, int d = 2) => N(v, d) + " %";
        public static string Extenso(int n) => n switch
        {
            1 => "um", 2 => "dois", 3 => "três", 4 => "quatro", 5 => "cinco", 6 => "seis", 7 => "sete", 8 => "oito", 9 => "nove",
            10 => "dez", 11 => "onze", 12 => "doze", _ => n.ToString(),
        };

        /// Contexto comum a todas as memórias.
        public class Ctx
        {
            public DadosMemoria M; public string Pasta;
            public int Fogos;                 // n.º de fogos/lotes servidos
            public string Entidade;           // entidade gestora (água e saneamento)
            public string DataTexto;
            public string Local => string.Join(", ", new[] { M.Morada, M.Freguesia, M.Concelho }.Where(s => !string.IsNullOrWhiteSpace(s)));
            public string LocalCurto => string.Join(" – ", new[] { M.Freguesia, M.Concelho }.Where(s => !string.IsNullOrWhiteSpace(s)));
        }

        [CommandMethod("C3DMEMORIAS")]
        public static void Comando()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            try { Gerar(Esgotos.PastaDoDesenho(doc), m => ed.WriteMessage("\n" + m)); }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DMEMORIAS: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n"); }
        }

        /// Gera as memórias de todas as especialidades com resultados na pasta (independente do AutoCAD).
        public static void Gerar(string pasta, Action<string> log)
        {
            Legenda leg = null;
            foreach (var f in new[] { CriteriosEsgotos.NomeFicheiro, CriteriosAguas.NomeFicheiro, CriteriosGas.NomeFicheiro, CriteriosViaria.NomeFicheiro })
                if (leg == null && File.Exists(Path.Combine(pasta, f)))
                    try { leg = JsonDocument.Parse(File.ReadAllText(Path.Combine(pasta, f))).RootElement.GetProperty("Legenda").Deserialize<Legenda>(); } catch { }
            var m = DadosMemoria.Carregar(pasta, leg, out var cfg, out var criado);
            log(criado ? $"Criado {cfg}: preenche requerente, morada, n. de lotes, tecnico... e volta a correr o C3DMEMORIAS." : $"Dados da operacao lidos de: {cfg}");

            var gas = TabelaCsv.Ler(Path.Combine(pasta, "Gas_calculo.csv"), 1);
            var c = new Ctx
            {
                M = m, Pasta = pasta,
                Fogos = FogosLotes.Total(pasta, gas?.Linhas.Count ?? 0),
                DataTexto = string.IsNullOrWhiteSpace(m.Data) ? DateTime.Today.ToString("MMMM 'de' yyyy", PT) : m.Data,
            };
            var feitas = new List<string>();
            void Uma(string nome, Func<Ctx, Docx> f)
            {
                try
                {
                    var d = f(c);
                    if (d == null) return;
                    var fich = Path.Combine(pasta, $"MDJ_{nome}.docx");
                    d.Gravar(fich); feitas.Add(fich);
                }
                catch (IOException ex) { log($"AVISO: memoria de {nome} nao gravada ({ex.Message}) - o ficheiro esta aberto no Word?"); }
            }
            Uma("Viaria", Viaria);
            Uma("Drenagem_Domestica", Drenagem);
            Uma("Drenagem_Pluvial", Pluvial);
            Uma("Abastecimento_Agua", Agua);
            Uma("Gas", Gas);
            Uma("Eletricidade", EletricidadeMem);
            Uma("Iluminacao_Publica", IluminacaoMem);
            Uma("ITUR", IturMem);
            Uma("Ruido", RuidoMem);
            Uma("RSU", RsuMem);
            Uma("Paisagismo", PaisagismoMem);
            if (feitas.Count == 0) log("Nenhuma memoria gerada: corre primeiro os comandos de calculo (C3DVIARIA, C3DESGOTOS, C3DPLUVIAL, C3DAGUAS, C3DGAS).");
            foreach (var f in feitas) log($"Memoria gravada: {f}");
            if (feitas.Count > 0) log("Ao abrir no Word, aceita atualizar os campos (indice e numeros de pagina).");

            // mapa de quantidades e medições, a partir dos mesmos resultados
            try { MapaQuantidades.Gerar(pasta, log, c); }
            catch (System.Exception ex) { log($"AVISO: mapa de quantidades não gerado ({ex.Message})"); }
        }

        /// Capa, cabeçalho, rodapé e índice comuns.
        static Docx Novo(Ctx c, string especialidade)
        {
            var d = new Docx
            {
                Cabecalho = $"{c.M.Obra} | {especialidade}",
                Rodape = $"{c.LocalCurto} | Memória descritiva e justificativa | {c.DataTexto}",
            };
            d.Capa(string.IsNullOrWhiteSpace(c.M.Gabinete) ? " " : c.M.Gabinete, c.M.Obra, c.Local, c.M.Requerente, especialidade, c.M.Fase, c.DataTexto, c.M.Versao);
            d.QuebraPagina();
            d.Indice();
            return d;
        }

        static void Fecho(Docx d, Ctx c, string chave)
        {
            if (c.M.NotasFinais != null && c.M.NotasFinais.TryGetValue(chave, out var n) && !string.IsNullOrWhiteSpace(n)) d.Par(n);
            var local = string.IsNullOrWhiteSpace(c.M.LocalAssinatura) ? c.M.Concelho : c.M.LocalAssinatura;
            d.Assinatura($"{local}, {c.DataTexto}", c.M.Tecnico, c.M.Inscricao);
        }

        /// Parágrafo de enquadramento comum (objeto, local, requerente, natureza da operação).
        static void Enquadramento(Docx d, Ctx c, string objeto)
        {
            string req = string.IsNullOrWhiteSpace(c.M.Requerente) ? "" : $", requerida por {c.M.Requerente}";
            d.Par($"A presente Memória Descritiva e Justificativa integra o {c.M.Fase.ToLowerInvariant()} relativo à {c.M.Obra.ToLowerInvariant()} " +
                  $"a levar a efeito em {c.Local}{req}, e tem por objeto {objeto}.");
            if (c.Fogos > 0)
                d.Par($"A operação urbanística consiste na constituição de {c.M.NumLotes switch { > 0 => $"{c.M.NumLotes} ({Extenso(c.M.NumLotes)}) lotes", _ => $"{c.Fogos} fogos" }} " +
                      $"destinados a {c.M.Uso}, num total de {c.Fogos} ({Extenso(c.Fogos)}) fogos, servidos pelos arruamentos e infraestruturas a construir no âmbito das obras de urbanização. " +
                      $"Para efeitos de dimensionamento, considerou-se uma taxa de ocupação de {N(c.M.HabPorFogo, 0)} habitantes por fogo, a que corresponde uma população residente de " +
                      $"{N(c.Fogos * c.M.HabPorFogo, 0)} habitantes, e edifícios com {c.M.PisosAcimaSolo} pisos acima do solo.");
            d.Par($"O projeto foi desenvolvido sobre o {c.M.Levantamento}, complementado pelo reconhecimento do local e pela informação cadastral e de " +
                  "condições de ligação disponibilizada pelas entidades gestoras das redes existentes. A modelação do terreno foi feita por um modelo digital " +
                  "triangulado (TIN) construído a partir dos pontos cotados do levantamento, sobre o qual foram traçados, em planta e em perfil, os eixos " +
                  "dos arruamentos e das redes, de forma coordenada entre especialidades.");
        }

        /// "D1.10" -> "D0001.0010" (ordenação natural de nomes com números).
        static string ChaveNatural(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\d+", m => m.Value.PadLeft(6, '0'));

        /// Capítulos comuns de obra: coordenação entre redes, gestão ambiental e segurança.
        static void Obra(Docx d, string rede)
        {
            d.Titulo1("Coordenação com as restantes infraestruturas");
            d.Par($"A {rede} foi traçada em conjunto com as restantes infraestruturas da operação (arruamentos, drenagem de águas residuais e pluviais, abastecimento de água, gás, eletricidade, iluminação pública e telecomunicações), sobre a mesma base topográfica e o mesmo modelo de pavimento acabado, o que permite verificar desde o projeto as posições relativas em planta e em altimetria. " +
                  "Adotou-se a distribuição usual no perfil transversal: coletores de drenagem sob a faixa de rodagem, ao eixo ou próximo dele, e redes em pressão e cabos sob os passeios, com a rede de água a cota superior à dos coletores e afastada das redes elétricas e de gás.");
            d.Par("Nos cruzamentos entre redes deverão ser respeitados os afastamentos mínimos regulamentares e as indicações das respetivas entidades gestoras; quando tal não seja possível, a tubagem mais vulnerável será protegida por manga ou envolvimento adequado. A sequência de construção recomendada é a das redes mais profundas para as mais superficiais (drenagem, água e gás, cabos), seguida da execução das camadas do pavimento, de forma a não ser necessário reabrir valas em pavimento acabado.");
            d.Titulo1("Gestão ambiental e segurança em obra");
            d.Par("Os resíduos de construção e demolição (RCD) serão geridos nos termos do Decreto-Lei n.º 102-D/2020, de 10 de dezembro, com triagem em obra, privilegiando a reutilização dos solos e rochas não contaminados na própria obra e o encaminhamento dos restantes para operadores licenciados, com registo das guias eletrónicas de acompanhamento. " +
                  "Serão adotadas medidas de minimização do ruído (Regulamento Geral do Ruído, Decreto-Lei n.º 9/2007, de 17 de janeiro, respeitando os horários de obra), das poeiras (rega dos caminhos de obra e cobertura das cargas) e de proteção das linhas de água e da vegetação a preservar.");
            d.Par("A obra será executada no cumprimento do Decreto-Lei n.º 273/2003, de 29 de outubro, com plano de segurança e saúde desenvolvido para a fase de obra, que deverá contemplar em particular os riscos de soterramento em valas (entivação a partir de 1,20 m de profundidade ou sempre que a natureza do terreno o exija), de queda em altura nas valas e câmaras, de atropelamento e de interferência com redes em serviço. " +
                  "A circulação de peões e veículos junto da obra será mantida em segurança, com sinalização temporária conforme o Regulamento de Sinalização do Trânsito, vedação das valas abertas e passadiços com guarda-corpos nos acessos às habitações.");
        }

        /// Regulamentos municipais importados (Dados do projeto → Importar regulamento) com parâmetros desta especialidade.
        static void Regulamentos(Docx d, Ctx x, params string[] especialidades)
        {
            foreach (var r in RegistoRegulamento.Ler(x.Pasta))
            {
                var ps = r.Aplicados.Where(p => especialidades.Contains(p.Chave.Split('.')[0])).ToList();
                if (ps.Count == 0) continue;
                string pub = string.IsNullOrWhiteSpace(r.Publicacao) ? "" : $", publicado em {r.Publicacao}";
                d.Par($"Foram ainda observadas as disposições do {r.Titulo}{(string.IsNullOrWhiteSpace(r.Entidade) ? "" : $" ({r.Entidade})")}{pub}, de que resultam os parâmetros de dimensionamento seguintes, adotados no presente projeto:");
                d.Quadro($"Parâmetros adotados do {r.Titulo}", new[] { "Parâmetro", "Valor adotado", "Disposição" },
                    ps.Select(p => new[] { RegulamentoIA.Catalogo.FirstOrDefault(c => c.chave == p.Chave).descricao ?? p.Chave, $"{N(p.Valor, p.Valor % 1 == 0 ? 0 : 3)} {RegulamentoIA.Catalogo.FirstOrDefault(c => c.chave == p.Chave).unidade}".Replace(" adimensional", "").Replace(" adimensional (0 a 1)", ""), $"{p.Artigo} (p. {p.Pagina})" }), new[] { 3.0, 1.2, 1.6 }, primeiraEsq: true);
            }
        }

        /// Notas finais comuns sobre execução em obra.
        static void Omissos(Docx d)
        {
            d.Par("Em tudo o que for omisso na presente memória e nas peças desenhadas observar-se-ão a legislação, as normas e as especificações técnicas " +
                  "aplicáveis, as boas regras da arte e as instruções da fiscalização e da entidade gestora. Os materiais e equipamentos a aplicar " +
                  "deverão ter marcação CE ao abrigo do Regulamento (UE) n.º 305/2011 (Regulamento dos Produtos de Construção) e, quando aplicável, " +
                  "estar homologados ou aprovados pela entidade gestora; a sua aplicação depende de aprovação prévia da fiscalização, mediante apresentação das " +
                  "fichas técnicas e certificados de conformidade.");
            d.Par("Os traçados representados poderão ser ajustados em obra em função de condicionamentos locais não detetáveis nesta fase (infraestruturas " +
                  "existentes não cadastradas, natureza do terreno, interferências com outras redes), mantendo-se os princípios de dimensionamento aqui " +
                  "expostos; qualquer alteração deverá ser registada e refletida nas telas finais a entregar no termo da obra.");
        }
    }
}
