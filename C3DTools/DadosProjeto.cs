using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace C3DTools
{
    /// <summary>
    /// Janela "Dados do projeto": todos os dados de entrada (cotas, pressões, população, materiais, legendas...)
    /// num só sítio, um separador por especialidade. Grava os ficheiros C3DTools_*.json da pasta do projeto,
    /// que são os que os comandos leem (no Civil 3D e no C3DTools LT).
    /// </summary>
    public class DadosProjeto : Form
    {
        readonly string pasta;
        readonly List<Action> gravar = new();
        readonly TabControl tabs = new() { Dock = DockStyle.Fill };
        readonly List<PropertyGrid> grelhas = new();
        readonly Dictionary<string, object> criterios = new();
        readonly List<RegistoRegulamento> regulamentos;

        /// <summary>Pedido do painel acoplado para voltar a ler os ficheiros (botão "Repor").</summary>
        public event Action Recarregar;

        /// <param name="embebido">true quando a janela vive dentro do painel acoplado do Civil 3D: não fecha ao guardar.</param>
        /// <param name="aoAtualizar">ação do botão "Guardar e atualizar tudo" (só no painel).</param>
        public DadosProjeto(string pastaProjeto, bool embebido = false, Action aoAtualizar = null)
        {
            pasta = pastaProjeto;
            Text = $"Dados do projeto – {pasta}";
            Font = new Font("Segoe UI", 9.5f);
            Size = new Size(1000, 780); MinimumSize = new Size(600, 500);
            StartPosition = FormStartPosition.CenterParent;

            var mem = DadosMemoria.Carregar(pasta, null, out var fMem, out _);
            var via = CriteriosViaria.Carregar(pasta, out var fVia, out _);
            var esg = CriteriosEsgotos.Carregar(pasta, out var fEsg, out _);
            var plu = CriteriosPluvial.CarregarPluvial(pasta, out var fPlu, out _);
            var agu = CriteriosAguas.Carregar(pasta, out var fAgu, out _);
            var gas = CriteriosGas.Carregar(pasta, out var fGas, out _);
            var ele = CriteriosEletricidade.Carregar(pasta, out var fEle, out _);
            var ilu = CriteriosIluminacao.Carregar(pasta, out var fIlu, out _);
            var itu = CriteriosItur.Carregar(pasta, out var fItu, out _);
            var rui = CriteriosRuido.Carregar(pasta, out var fRui, out _);
            var rsu = CriteriosRsu.Carregar(pasta, out var fRsu, out _);
            var pai = CriteriosPaisagismo.Carregar(pasta, out var fPai, out _);
            var med = CriteriosMedicoes.Carregar(pasta, out var fMed, out _);
            var pre = CriteriosPreTracado.Carregar(pasta, out var fPre, out _);

            criterios["Aguas"] = agu; criterios["Esgotos"] = esg; criterios["Pluvial"] = plu; criterios["RSU"] = rsu; criterios["Paisagismo"] = pai;
            regulamentos = RegistoRegulamento.Ler(pasta);
            Separador("Obra", mem, () => mem.Gravar(fMem));
            Separador("Viária", via, () => via.Gravar(fVia));
            Separador("Drenagem doméstica", esg, () => esg.Gravar(fEsg));
            // a rede pluvial usa os mesmos critérios geométricos; os de população não se aplicam
            Separador("Drenagem pluvial", plu, () => plu.Gravar(fPlu), "PopulacaoInicio", "PopulacaoHorizonte", "Capitacao_l_hab_dia", "FatorAfluencia", "FatorInfiltracao", "CaudalMontante_l_s");
            Separador("Água", agu, () => agu.Gravar(fAgu));
            Separador("Gás", gas, () => gas.Gravar(fGas));
            Separador("Eletricidade", ele, () => ele.Gravar(fEle));
            Separador("Iluminação", ilu, () => ilu.Gravar(fIlu));
            Separador("ITUR", itu, () => itu.Gravar(fItu));
            Separador("Ruído", rui, () => rui.Gravar(fRui));
            Separador("RSU", rsu, () => rsu.Gravar(fRsu));
            Separador("Paisagismo", pai, () => pai.Gravar(fPai));
            Separador("Medições", med, () => med.Gravar(fMed));
            Separador("Pré-traçado", pre, () => pre.Gravar(fPre));

            var baixo = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 48, Padding = new Padding(8) };
            var ok = new Button { Text = "Guardar", Width = 110, Height = 30 };
            var cancelar = new Button { Text = "Cancelar", Width = 110, Height = 30, DialogResult = DialogResult.Cancel };
            ok.Click += (s, e) =>
            {
                try { foreach (var g in gravar) g(); RegistoRegulamento.Gravar(pasta, regulamentos); DialogResult = DialogResult.OK; Close(); }
                catch (Exception ex) { MessageBox.Show(this, $"Não foi possível guardar: {ex.Message}", "Dados do projeto"); }
            };
            var importar = new Button { Text = "Importar regulamento (IA)…", Width = 210, Height = 30 };
            importar.Click += async (s, e) => await Importar(mem, importar);
            var ruido = new Button { Text = "Ruído existente ▾", Width = 160, Height = 30 };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Converter mapa de ruído em PDF numa imagem…", null, async (s, e) => await ConverterPdf());
            menu.Items.Add("Ler a legenda do mapa Lden (IA)…", null, async (s, e) => await Legenda(rui, true));
            menu.Items.Add("Ler a legenda do mapa Ln (IA)…", null, async (s, e) => await Legenda(rui, false));
            menu.Items.Add("Procurar mapas, estudos e tráfego na Internet (IA)…", null, async (s, e) => await Pesquisar(rui, mem, ruido));
            ruido.Click += (s, e) => menu.Show(ruido, new Point(0, ruido.Height));
            var nota = new Label
            {
                Dock = DockStyle.Top, Height = 34, Padding = new Padding(8, 8, 8, 0), ForeColor = Color.DimGray,
                Text = "Inclinações em m/m (0,12 = 12 %). Os valores ficam guardados na pasta do projeto e valem no Civil 3D e no C3DTools LT.",
            };
            if (!embebido)
            {
                baixo.Controls.Add(cancelar); baixo.Controls.Add(ok); baixo.Controls.Add(importar); baixo.Controls.Add(ruido);
                AcceptButton = ok; CancelButton = cancelar;
            }
            else
            {
                // no painel: guardar não fecha; "Repor" volta a ler os ficheiros; os botões passam de linha se o painel for estreito
                TopLevel = false; FormBorderStyle = FormBorderStyle.None; Dock = DockStyle.Fill;
                MinimumSize = new Size(0, 0); Text = "";
                nota.Text = $"Projeto: {pasta}\nInclinações em m/m (0,12 = 12 %). Valem no Civil 3D e no C3DTools LT.";
                nota.Height = 44; nota.AutoEllipsis = true;
                baixo.FlowDirection = FlowDirection.LeftToRight; baixo.WrapContents = true;
                baixo.AutoSize = true; baixo.AutoSizeMode = AutoSizeMode.GrowAndShrink; baixo.Height = 0;
                var estado = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(6, 8, 6, 0) };
                bool Guardar()
                {
                    try { foreach (var g in gravar) g(); RegistoRegulamento.Gravar(pasta, regulamentos); estado.Text = $"Guardado às {DateTime.Now:HH:mm}"; return true; }
                    catch (Exception ex) { MessageBox.Show(this, $"Não foi possível guardar: {ex.Message}", "Dados do projeto"); return false; }
                }
                var guardar = new Button { Text = "Guardar", Width = 110, Height = 30 };
                guardar.Click += (s, e) => Guardar();
                var repor = new Button { Text = "Repor", Width = 90, Height = 30 };
                repor.Click += (s, e) => Recarregar?.Invoke();
                baixo.Controls.Add(guardar);
                if (aoAtualizar != null)
                {
                    var atualizar = new Button { Text = "Guardar e atualizar tudo", Width = 190, Height = 30 };
                    atualizar.Click += (s, e) => { if (Guardar()) aoAtualizar(); };
                    baixo.Controls.Add(atualizar);
                }
                baixo.Controls.Add(repor); baixo.Controls.Add(importar); baixo.Controls.Add(ruido); baixo.Controls.Add(estado);
            }
            Controls.Add(tabs); Controls.Add(nota); Controls.Add(baixo);
        }

        void Separador(string titulo, object dados, Action guardar, params string[] ocultar)
        {
            var g = new PropertyGrid
            {
                Dock = DockStyle.Fill, PropertySort = PropertySort.Categorized, ToolbarVisible = false, HelpVisible = true,
                SelectedObject = ocultar.Length > 0 ? new SemCampos(dados, ocultar) : dados,
            };
            grelhas.Add(g);
            var p = new TabPage(titulo) { Padding = new Padding(4) };
            p.Controls.Add(g); tabs.TabPages.Add(p);
            gravar.Add(guardar);
        }

        string Chave()
        {
            var chave = RegulamentoIA.ChaveGuardada();
            return string.IsNullOrWhiteSpace(chave) ? PedirChave() : chave;
        }

        async System.Threading.Tasks.Task ConverterPdf()
        {
            using var dlg = new OpenFileDialog { Filter = "Mapa de ruído (PDF)|*.pdf", Title = "Mapa de ruído municipal em PDF" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                UseWaitCursor = true;
                var png = await MapaImagem.PdfParaPng(dlg.FileName);
                UseWaitCursor = false;
                MessageBox.Show(this, $"Imagem criada:\n{png}\n\nNo AutoCAD: insere-a com IMAGEATTACH na layer RUIDO_MAPA_LDEN (ou RUIDO_MAPA_LN) e alinha-a com o levantamento com ALIGN (dois pontos conhecidos). Depois lê a legenda (IA) ou confirma as cores no separador Ruído.", "Mapa de ruído");
            }
            catch (Exception ex) { UseWaitCursor = false; MessageBox.Show(this, $"Não foi possível converter o PDF: {ex.Message}", "Mapa de ruído"); }
        }

        async System.Threading.Tasks.Task Legenda(CriteriosRuido rui, bool lden)
        {
            using var dlg = new OpenFileDialog { Filter = "Imagem do mapa|*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp", Title = $"Mapa de ruído {(lden ? "Lden" : "Ln")} (imagem)" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            var chave = Chave(); if (string.IsNullOrWhiteSpace(chave)) return;
            try
            {
                UseWaitCursor = true;
                var (pal, ind, fonte) = await MapaImagem.LerLegenda(dlg.FileName, chave);
                UseWaitCursor = false;
                if (pal.Count < 3) { MessageBox.Show(this, "Não foi possível identificar a legenda do mapa. Indica as cores das classes no separador Ruído.", "Mapa de ruído"); return; }
                var txt = string.Join("\n", pal.Select(p => $"{(p.Min <= 0 ? "≤ " + p.Max : p.Max >= 99 ? "> " + p.Min : p.Min + " – " + p.Max)} dB(A): RGB({p.R}, {p.G}, {p.B})"));
                if (MessageBox.Show(this, $"Indicador: {ind}\n{fonte}\n\n{txt}\n\nAplicar esta legenda ao mapa {(lden ? "Lden" : "Ln")}?", "Legenda do mapa", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                if (lden) rui.PaletaLden = pal; else rui.PaletaLn = pal;
                if (!string.IsNullOrWhiteSpace(fonte) && string.IsNullOrWhiteSpace(rui.MapaFonte)) rui.MapaFonte = fonte;
                foreach (var g in grelhas) g.Refresh();
            }
            catch (Exception ex) { UseWaitCursor = false; MessageBox.Show(this, $"Não foi possível ler a legenda: {ex.Message}", "Mapa de ruído"); }
        }

        async System.Threading.Tasks.Task Pesquisar(CriteriosRuido rui, DadosMemoria mem, Button botao)
        {
            var chave = Chave(); if (string.IsNullOrWhiteSpace(chave)) return;
            var texto = botao.Text; botao.Enabled = false; botao.Text = "A pesquisar… (1–4 min)"; UseWaitCursor = true;
            try
            {
                var (refs, vias, resumo) = await PesquisaRuido.Procurar(chave, mem.Concelho, mem.Freguesia, rui.Fontes.Select(f => f.Nome));
                UseWaitCursor = false;
                using var f = new Form { Text = "Ruído existente – resultados da pesquisa", Size = new Size(1100, 620), StartPosition = FormStartPosition.CenterParent, Font = Font };
                var topo = new TextBox { Dock = DockStyle.Top, Height = 150, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                    Text = resumo + "\r\n\r\nFontes:\r\n" + string.Join("\r\n", refs.Select(r => $"• {r.Titulo} ({r.Entidade}, {r.Ano}) – {r.Tipo}: {r.Url}" + (string.IsNullOrWhiteSpace(r.Nota) ? "" : $" – {r.Nota}"))) };
                var gr = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, RowHeadersVisible = false, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells };
                gr.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Aplicar", Width = 55 });
                gr.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Via do projeto", Width = 200, DataSource = rui.Fontes.Select(x => x.Nome).ToList() });
                foreach (var (h, w) in new[] { ("Via encontrada", 180), ("TMDA", 70), ("Pesados (%)", 75), ("Velocidade", 75), ("Fonte", 230), ("Observação", 220) })
                    gr.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, Width = w, ReadOnly = true, DefaultCellStyle = { WrapMode = DataGridViewTriState.True } });
                foreach (var v in vias)
                {
                    var alvo = rui.Fontes.Select(x => x.Nome).OrderByDescending(n => n.Split(' ').Count(p => p.Length > 3 && v.Nome.Contains(p, StringComparison.OrdinalIgnoreCase))).First();
                    int i = gr.Rows.Add(v.TMDA > 0, alvo, v.Nome, v.TMDA, v.Pesados, v.Velocidade, v.Fonte, v.Observacao); gr.Rows[i].Tag = v;
                }
                var baixo = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 44, Padding = new Padding(6) };
                var ok = new Button { Text = "Aplicar e guardar as fontes", Width = 200, Height = 30, DialogResult = DialogResult.OK };
                var cancelar = new Button { Text = "Cancelar", Width = 100, Height = 30, DialogResult = DialogResult.Cancel };
                baixo.Controls.Add(cancelar); baixo.Controls.Add(ok);
                f.Controls.Add(gr); f.Controls.Add(topo); f.Controls.Add(baixo); f.AcceptButton = ok; f.CancelButton = cancelar;
                if (f.ShowDialog(this) != DialogResult.OK) return;
                foreach (DataGridViewRow r in gr.Rows)
                {
                    if (r.Cells[0].Value is not true || r.Tag is not PesquisaRuido.Via v) continue;
                    var fr = rui.Fontes.FirstOrDefault(x => x.Nome == (string)r.Cells[1].Value); if (fr == null) continue;
                    if (v.TMDA > 0) fr.TMDA = v.TMDA;
                    if (v.Pesados > 0) { fr.Pesados_pct = v.Pesados * 0.5; fr.PesadosMedios_pct = v.Pesados * 0.5; }
                    if (v.Velocidade > 0) fr.Velocidade = v.Velocidade;
                }
                foreach (var r in refs) if (!rui.Referencias.Any(x => x.Url == r.Url)) rui.Referencias.Add(r);
                foreach (var g in grelhas) g.Refresh();
                MessageBox.Show(this, "Dados aplicados. Carrega em Guardar; a memória acústica passa a citar as fontes consultadas.", "Ruído existente");
            }
            catch (Exception ex) { UseWaitCursor = false; MessageBox.Show(this, $"Não foi possível pesquisar: {ex.Message}", "Ruído existente"); }
            finally { botao.Enabled = true; botao.Text = texto; UseWaitCursor = false; }
        }

        /// Lê um regulamento municipal em PDF com o Claude, mostra os valores para revisão e aplica os escolhidos.
        async System.Threading.Tasks.Task Importar(DadosMemoria mem, Button botao)
        {
            using var dlg = new OpenFileDialog { Filter = "Regulamento (PDF)|*.pdf", Title = "Regulamento municipal (águas, esgotos, pluviais, resíduos, espaços verdes)" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            var chave = RegulamentoIA.ChaveGuardada();
            if (string.IsNullOrWhiteSpace(chave))
            {
                chave = PedirChave();
                if (string.IsNullOrWhiteSpace(chave)) return;
            }
            var texto = botao.Text; botao.Enabled = false; botao.Text = "A ler o regulamento… (1–3 min)"; UseWaitCursor = true;
            try
            {
                var (reg, pars) = await RegulamentoIA.Ler(dlg.FileName, chave, mem);
                UseWaitCursor = false;
                if (pars.Count == 0) { MessageBox.Show(this, $"{reg.Titulo}\n\nNão foram encontrados valores para os parâmetros do programa.", "Importar regulamento"); return; }
                using var rev = new RevisaoRegulamento(reg, pars, criterios);
                if (rev.ShowDialog(this) != DialogResult.OK || rev.Escolhidos.Count == 0) return;
                foreach (var p in rev.Escolhidos) if (criterios.TryGetValue(p.Chave.Split('.')[0], out var o)) RegulamentoIA.Aplicar(o, p);
                reg.Aplicados = rev.Escolhidos;
                regulamentos.RemoveAll(r => r.Titulo == reg.Titulo);
                regulamentos.Add(reg);
                foreach (var g in grelhas) g.Refresh();
                MessageBox.Show(this, $"{rev.Escolhidos.Count} valores aplicados. Carrega em Guardar para os gravar no projeto; as memórias passam a citar o regulamento.", "Importar regulamento");
            }
            catch (Anthropic.Exceptions.AnthropicApiException ex) when (ex.Message.Contains("401") || ex.Message.Contains("authentication", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "A chave da API não é válida. Volta a importar para indicares outra.", "Importar regulamento");
                try { File.Delete(Path.Combine(ModeloFolhas.Pasta, "C3DTools_ia.dat")); } catch { }
            }
            catch (Exception ex) { MessageBox.Show(this, $"Não foi possível ler o regulamento: {ex.Message}", "Importar regulamento"); }
            finally { botao.Enabled = true; botao.Text = texto; UseWaitCursor = false; }
        }

        string PedirChave()
        {
            using var f = new Form { Text = "Chave da API da Anthropic", Size = new Size(560, 200), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, Font = Font };
            var l = new Label { Text = "A leitura dos regulamentos usa o Claude (Anthropic). Indica a tua chave da API (console.anthropic.com).\nFica guardada cifrada neste computador, só para o teu utilizador.", Dock = DockStyle.Top, Height = 54, Padding = new Padding(8) };
            var t = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true, Margin = new Padding(8) };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 32 };
            f.Controls.Add(t); f.Controls.Add(l); f.Controls.Add(ok); f.AcceptButton = ok;
            if (f.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(t.Text)) return null;
            RegulamentoIA.GuardarChave(t.Text.Trim());
            return t.Text.Trim();
        }

        /// Mostra o objeto sem alguns campos (ex.: população na rede pluvial).
        class SemCampos : CustomTypeDescriptor
        {
            readonly object o; readonly HashSet<string> fora;
            public SemCampos(object obj, string[] ocultar) : base(TypeDescriptor.GetProvider(obj).GetTypeDescriptor(obj)) { o = obj; fora = new(ocultar); }
            public override PropertyDescriptorCollection GetProperties(Attribute[] a) => Filtrar(base.GetProperties(a));
            public override PropertyDescriptorCollection GetProperties() => Filtrar(base.GetProperties());
            PropertyDescriptorCollection Filtrar(PropertyDescriptorCollection c) => new(c.Cast<PropertyDescriptor>().Where(p => !fora.Contains(p.Name)).ToArray());
            public override object GetPropertyOwner(PropertyDescriptor pd) => o;
        }
    }
}
