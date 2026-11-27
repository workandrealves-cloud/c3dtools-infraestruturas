using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Anthropic;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;

namespace C3DTools
{
    /// Parâmetro de dimensionamento lido de um regulamento municipal.
    public class ParametroRegulamento
    {
        public string Chave { get; set; } = "";          // "Aguas.PressaoMin_mca"
        public double Valor { get; set; }
        public string ValorOriginal { get; set; } = "";
        public string Artigo { get; set; } = "";
        public int Pagina { get; set; }
        public string Citacao { get; set; } = "";
        public string Observacao { get; set; } = "";
    }

    /// Regulamento importado e parâmetros que o projetista aplicou (C3DTools_regulamentos.json na pasta do projeto).
    public class RegistoRegulamento
    {
        public string Titulo { get; set; } = "";
        public string Entidade { get; set; } = "";
        public string Municipio { get; set; } = "";
        public string Publicacao { get; set; } = "";
        public string Ficheiro { get; set; } = "";
        public string Data { get; set; } = "";
        public List<ParametroRegulamento> Aplicados { get; set; } = new();

        public const string NomeFicheiro = "C3DTools_regulamentos.json";
        static readonly JsonSerializerOptions Opts = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        public static List<RegistoRegulamento> Ler(string pasta)
        {
            var f = Path.Combine(pasta, NomeFicheiro);
            try { return File.Exists(f) ? JsonSerializer.Deserialize<List<RegistoRegulamento>>(File.ReadAllText(f), Opts) ?? new() : new(); } catch { return new(); }
        }
        public static void Gravar(string pasta, List<RegistoRegulamento> l) => File.WriteAllText(Path.Combine(pasta, NomeFicheiro), JsonSerializer.Serialize(l, Opts));
    }

    /// <summary>
    /// Leitura de regulamentos municipais (PDF) com o Claude: o PDF é enviado à API da Anthropic, que devolve, num JSON
    /// validado por esquema, os valores prescritos para os parâmetros de dimensionamento do catálogo, cada um com o
    /// artigo, a página e uma citação curta. Os valores só são aplicados depois de revistos pelo projetista.
    /// </summary>
    public static class RegulamentoIA
    {
        public const string Modelo = "claude-opus-5-5";

        /// Catálogo dos parâmetros que podem vir de um regulamento: chave (Especialidade.Propriedade), descrição e unidade.
        public static readonly (string chave, string descricao, string unidade)[] Catalogo =
        {
            ("Aguas.Capitacao_l_hab_dia", "capitação de água para consumo doméstico", "l/hab/dia"),
            ("Aguas.PressaoMin_mca", "pressão mínima de serviço na rede (ou no ramal) para habitação com o número de pisos do projeto", "m c.a."),
            ("Aguas.PressaoMax_mca", "pressão máxima de serviço admissível na rede", "m c.a."),
            ("Aguas.PressaoMinIncendio_mca", "pressão mínima nos marcos/bocas de incêndio em situação de incêndio", "m c.a."),
            ("Aguas.CaudalMarco_l_s", "caudal de incêndio por marco ou boca de incêndio", "l/s"),
            ("Aguas.VelocidadeMin", "velocidade mínima de escoamento nas condutas", "m/s"),
            ("Aguas.Recobrimento", "recobrimento mínimo das condutas de distribuição", "m"),
            ("Aguas.DNMin", "diâmetro nominal mínimo das condutas de distribuição", "mm"),
            ("Aguas.DNMinMarco", "diâmetro nominal mínimo das condutas que alimentam marcos de incêndio", "mm"),
            ("Esgotos.Capitacao_l_hab_dia", "capitação de águas residuais (ou de água, se o regulamento a usar para as residuais)", "l/hab/dia"),
            ("Esgotos.FatorAfluencia", "fator de afluência à rede de águas residuais", "adimensional"),
            ("Esgotos.RecobrimentoMin", "recobrimento mínimo dos coletores de águas residuais", "m"),
            ("Esgotos.ProfundidadeMin", "profundidade mínima de assentamento dos coletores / das soleiras nas caixas", "m"),
            ("Esgotos.InclinacaoMin", "inclinação mínima dos coletores de águas residuais", "m/m"),
            ("Esgotos.InclinacaoMax", "inclinação máxima dos coletores de águas residuais", "m/m"),
            ("Esgotos.DistMaxCaixas", "distância máxima entre câmaras de visita (águas residuais)", "m"),
            ("Esgotos.VMax", "velocidade máxima de escoamento nos coletores de águas residuais", "m/s"),
            ("Esgotos.VMinAutolimpeza", "velocidade mínima de autolimpeza nos coletores de águas residuais", "m/s"),
            ("Esgotos.AlturaMaxRelativa", "altura máxima da lâmina líquida relativa ao diâmetro (h/D) nos coletores domésticos", "adimensional"),
            ("Esgotos.DiametroCaixa", "diâmetro (ou dimensão interior mínima) das câmaras de visita", "m"),
            ("Pluvial.PeriodoRetorno", "período de retorno para o dimensionamento da rede pluvial", "anos"),
            ("Pluvial.TempoEntrada_min", "tempo de entrada / tempo de concentração mínimo", "min"),
            ("Pluvial.CoefEscoamento", "coeficiente de escoamento a adotar em zonas residenciais", "adimensional"),
            ("Pluvial.RecobrimentoMin", "recobrimento mínimo dos coletores pluviais", "m"),
            ("Pluvial.InclinacaoMin", "inclinação mínima dos coletores pluviais", "m/m"),
            ("Pluvial.InclinacaoMax", "inclinação máxima dos coletores pluviais", "m/m"),
            ("Pluvial.DistMaxCaixas", "distância máxima entre câmaras de visita (águas pluviais)", "m"),
            ("Pluvial.VMax", "velocidade máxima nos coletores pluviais", "m/s"),
            ("Pluvial.VMinAutolimpeza", "velocidade mínima de autolimpeza nos coletores pluviais", "m/s"),
            ("Pluvial.AlturaMaxRelativa", "altura máxima da lâmina líquida relativa (h/D) nos coletores pluviais", "adimensional"),
            ("RSU.Capitacao", "capitação de resíduos urbanos", "kg/hab/dia"),
            ("RSU.DistMax", "distância máxima de cada habitação ao ponto de deposição", "m"),
            ("RSU.InclinacaoMax", "inclinação máxima do local de deposição / da via junto aos contentores", "%"),
            ("RSU.Enchimento", "taxa de enchimento admissível dos contentores", "adimensional (0 a 1)"),
            ("Paisagismo.AreaPorFogo", "área mínima de espaços verdes e de utilização coletiva por fogo (habitação unifamiliar)", "m²/fogo"),
            ("Paisagismo.LarguraLivre", "largura livre mínima dos passeios", "m"),
            ("Paisagismo.Caldeira", "dimensão mínima das caldeiras das árvores de arruamento", "m"),
            ("Paisagismo.Compasso", "compasso (espaçamento) das árvores de alinhamento", "m"),
        };

        // ---------------- chave da API (guardada cifrada por utilizador) ----------------

        static string FicheiroChave => Path.Combine(ModeloFolhas.Pasta, "C3DTools_ia.dat");

        public static string ChaveGuardada()
        {
            var env = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
            if (!string.IsNullOrWhiteSpace(env)) return env;
            try
            {
                if (!File.Exists(FicheiroChave)) return null;
                var b = System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(FicheiroChave), null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(b);
            }
            catch { return null; }
        }

        public static void GuardarChave(string chave)
        {
            Directory.CreateDirectory(ModeloFolhas.Pasta);
            File.WriteAllBytes(FicheiroChave, System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(chave), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }

        // ---------------- pedido ao Claude ----------------

        static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);

        static Dictionary<string, JsonElement> Esquema() => new()
        {
            ["type"] = J("object"),
            ["additionalProperties"] = J(false),
            ["required"] = J(new[] { "regulamento", "parametros" }),
            ["properties"] = J(new Dictionary<string, object>
            {
                ["regulamento"] = new Dictionary<string, object>
                {
                    ["type"] = "object", ["additionalProperties"] = false,
                    ["required"] = new[] { "titulo", "entidade", "municipio", "publicacao" },
                    ["properties"] = new Dictionary<string, object>
                    {
                        ["titulo"] = new { type = "string" }, ["entidade"] = new { type = "string" },
                        ["municipio"] = new { type = "string" }, ["publicacao"] = new { type = "string" },
                    },
                },
                ["parametros"] = new Dictionary<string, object>
                {
                    ["type"] = "array",
                    ["items"] = new Dictionary<string, object>
                    {
                        ["type"] = "object", ["additionalProperties"] = false,
                        ["required"] = new[] { "chave", "valor", "valor_original", "artigo", "pagina", "citacao", "observacao" },
                        ["properties"] = new Dictionary<string, object>
                        {
                            ["chave"] = new Dictionary<string, object> { ["type"] = "string", ["enum"] = Catalogo.Select(c => c.chave).ToArray() },
                            ["valor"] = new { type = "number" },
                            ["valor_original"] = new { type = "string" },
                            ["artigo"] = new { type = "string" },
                            ["pagina"] = new { type = "integer" },
                            ["citacao"] = new { type = "string" },
                            ["observacao"] = new { type = "string" },
                        },
                    },
                },
            }),
        };

        static string Instrucoes(DadosMemoria m)
        {
            var sb = new StringBuilder();
            sb.AppendLine("O documento anexo é um regulamento municipal (ou de uma entidade gestora) com regras técnicas para redes de infraestruturas, espaços públicos ou resíduos.");
            sb.AppendLine($"Vai ser usado no projeto das obras de urbanização de uma operação de loteamento: {Math.Max(1, m.NumLotes)} lotes de {m.Uso}, {m.PisosAcimaSolo} pisos acima do solo, em {m.Concelho}.");
            sb.AppendLine();
            sb.AppendLine("Extrai do regulamento os valores que ele fixa para os parâmetros do catálogo abaixo e devolve-os no formato pedido.");
            sb.AppendLine("Regras:");
            sb.AppendLine("- Só incluas um parâmetro se o regulamento o fixar de forma explícita (valor mínimo, máximo ou a adotar). Não deduzas valores de normas nacionais que o regulamento não transcreva, e não incluas parâmetros que o regulamento não trate.");
            sb.AppendLine("- Converte o valor para a unidade indicada no catálogo (por exemplo kPa para m c.a. dividindo por 9,81, percentagem para m/m dividindo por 100, cm para m) e escreve em valor_original o valor tal como aparece no texto, com a unidade original.");
            sb.AppendLine("- Se o regulamento der valores diferentes para situações diferentes (tipo de zona, diâmetro, número de pisos), escolhe o que se aplica a esta operação e explica a escolha em observacao; se não for possível escolher, usa o mais exigente e di-lo em observacao.");
            sb.AppendLine("- artigo: o artigo, número e alínea (ex.: \"art.º 21.º, n.º 2, alínea b)\"); pagina: o número da página do PDF onde o valor aparece (a primeira página do ficheiro é 1); citacao: o excerto literal que fixa o valor, com no máximo 30 palavras.");
            sb.AppendLine("- Em regulamento indica o título completo, a entidade que o aprovou, o município e a publicação (Diário da República, edital ou data), tal como constam do documento; usa uma cadeia vazia para o que não constar.");
            sb.AppendLine();
            sb.AppendLine("Catálogo (chave | parâmetro | unidade):");
            foreach (var c in Catalogo) sb.AppendLine($"{c.chave} | {c.descricao} | {c.unidade}");
            return sb.ToString();
        }

        /// Envia o PDF e devolve o regulamento identificado e os parâmetros encontrados.
        public static async Task<(RegistoRegulamento reg, List<ParametroRegulamento> pars)> Ler(string pdf, string chave, DadosMemoria m)
        {
            var bytes = File.ReadAllBytes(pdf);
            if (bytes.Length > 24 * 1024 * 1024) throw new InvalidOperationException("O PDF tem mais de 24 MB (o limite do pedido é 32 MB depois de codificado). Divide o regulamento ou envia só os capítulos técnicos.");
            var client = new AnthropicClient { ApiKey = chave, Timeout = TimeSpan.FromMinutes(10) };
            var p = new MessageCreateParams
            {
                Model = Modelo,
                MaxTokens = 16000,
                Betas = [AnthropicBeta.ServerSideFallback2026_07_01],
                Fallbacks = new Default(),
                Thinking = new BetaThinkingConfigAdaptive(),
                OutputConfig = new BetaOutputConfig { Effort = Effort.High, Format = new BetaJsonOutputFormat { Schema = Esquema() } },
                Messages =
                [
                    new BetaUserMessageParam
                    {
                        Content = new List<BetaContentBlockParam>
                        {
                            new BetaRequestDocumentBlock { Source = new BetaBase64PdfSource { Data = Convert.ToBase64String(bytes) } },
                            new BetaTextBlockParam { Text = Instrucoes(m) },
                        },
                    },
                ],
            };
            BetaMessage r = await client.Beta.Messages.Create(p);
            if (r.StopReason == "refusal") throw new InvalidOperationException("O modelo recusou o pedido para este documento.");
            if (r.StopReason == "max_tokens") throw new InvalidOperationException("A resposta foi cortada (documento com demasiados parâmetros). Tenta enviar só os capítulos técnicos.");
            var txt = string.Concat(r.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
            using var doc = JsonDocument.Parse(txt);
            var g = doc.RootElement.GetProperty("regulamento");
            var reg = new RegistoRegulamento
            {
                Titulo = g.GetProperty("titulo").GetString(), Entidade = g.GetProperty("entidade").GetString(),
                Municipio = g.GetProperty("municipio").GetString(), Publicacao = g.GetProperty("publicacao").GetString(),
                Ficheiro = Path.GetFileName(pdf), Data = DateTime.Today.ToString("yyyy-MM-dd"),
            };
            var pars = doc.RootElement.GetProperty("parametros").EnumerateArray().Select(e => new ParametroRegulamento
            {
                Chave = e.GetProperty("chave").GetString(), Valor = e.GetProperty("valor").GetDouble(), ValorOriginal = e.GetProperty("valor_original").GetString(),
                Artigo = e.GetProperty("artigo").GetString(), Pagina = e.GetProperty("pagina").GetInt32(), Citacao = e.GetProperty("citacao").GetString(),
                Observacao = e.GetProperty("observacao").GetString(),
            }).ToList();
            return (reg, pars);
        }

        // ---------------- aplicação aos critérios ----------------

        public static PropertyInfo Propriedade(object o, string chave) => o?.GetType().GetProperty(chave.Split('.')[1]);

        public static string ValorAtual(object o, string chave) => Propriedade(o, chave)?.GetValue(o) is object v ? Convert.ToString(v, CultureInfo.GetCultureInfo("pt-PT")) : "–";

        public static void Aplicar(object o, ParametroRegulamento p)
        {
            var pi = Propriedade(o, p.Chave); if (pi == null) return;
            var t = Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType;
            object v = t == typeof(int) ? (object)(int)Math.Round(p.Valor) : t == typeof(double) ? p.Valor : null;
            if (v != null) pi.SetValue(o, v);
        }
    }

    /// <summary>Janela de revisão dos parâmetros lidos do regulamento.</summary>
    public class RevisaoRegulamento : Form
    {
        readonly DataGridView grelha = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, RowHeadersVisible = false, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells };
        public List<ParametroRegulamento> Escolhidos { get; } = new();

        public RevisaoRegulamento(RegistoRegulamento reg, List<ParametroRegulamento> pars, Dictionary<string, object> criterios)
        {
            Text = $"Regulamento: {reg.Titulo}";
            Font = new Font("Segoe UI", 9f); Size = new Size(1250, 640); StartPosition = FormStartPosition.CenterParent;
            var topo = new Label { Dock = DockStyle.Top, Height = 54, Padding = new Padding(8), Text = $"{reg.Titulo}\n{reg.Entidade} · {reg.Municipio} · {reg.Publicacao}\nConfirma cada valor no artigo indicado antes de o aplicar." };
            grelha.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Aplicar", Width = 55 });
            foreach (var (h, w) in new[] { ("Parâmetro", 230), ("Atual", 70), ("Regulamento", 80), ("Unidade", 75), ("Texto original", 120), ("Artigo", 120), ("Pág.", 45), ("Citação", 300), ("Observação", 200) })
                grelha.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, Width = w, ReadOnly = true, DefaultCellStyle = { WrapMode = DataGridViewTriState.True } });
            foreach (var p in pars)
            {
                var cat = RegulamentoIA.Catalogo.FirstOrDefault(c => c.chave == p.Chave);
                criterios.TryGetValue(p.Chave.Split('.')[0], out var o);
                int i = grelha.Rows.Add(o != null, $"{p.Chave.Split('.')[0]} – {cat.descricao}", RegulamentoIA.ValorAtual(o, p.Chave), p.Valor.ToString("0.###", CultureInfo.GetCultureInfo("pt-PT")), cat.unidade, p.ValorOriginal, p.Artigo, p.Pagina, p.Citacao, p.Observacao);
                grelha.Rows[i].Tag = p;
            }
            var baixo = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 46, Padding = new Padding(6) };
            var ok = new Button { Text = "Aplicar selecionados", Width = 160, Height = 30 };
            var cancelar = new Button { Text = "Cancelar", Width = 100, Height = 30, DialogResult = DialogResult.Cancel };
            ok.Click += (s, e) =>
            {
                foreach (DataGridViewRow r in grelha.Rows) if (r.Cells[0].Value is true && r.Tag is ParametroRegulamento p) Escolhidos.Add(p);
                DialogResult = DialogResult.OK; Close();
            };
            baixo.Controls.Add(cancelar); baixo.Controls.Add(ok);
            Controls.Add(grelha); Controls.Add(topo); Controls.Add(baixo);
            CancelButton = cancelar;
        }
    }
}
