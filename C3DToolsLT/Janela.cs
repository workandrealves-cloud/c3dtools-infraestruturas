using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace C3DTools
{
    /// Janela do C3DTools LT: escolhe o desenho, as especialidades e atualiza o resultado.
    public class Janela : Form
    {
        public static string SaidaPorDefeito(string entrada) =>
            Path.Combine(Path.GetDirectoryName(entrada), Path.GetFileNameWithoutExtension(entrada).Replace("_C3DTools", "") + "_C3DTools.dwg");

        readonly TextBox txtEntrada = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
        readonly TextBox txtSaida = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
        readonly CheckedListBox lstCmds = new() { CheckOnClick = true, BorderStyle = BorderStyle.None, IntegralHeight = false };
        readonly Button btnAtualizar = new() { Text = "Atualizar dados", Height = 44, Font = new Font("Segoe UI", 11f, FontStyle.Bold) };
        readonly CheckBox chkAuto = new() { Text = "Atualizar sozinho sempre que o desenho for gravado no LT", AutoSize = true };
        readonly TextBox txtLog = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9f), BackColor = Color.White };
        readonly Label lblEstado = new() { AutoSize = true, ForeColor = Color.DimGray };
        FileSystemWatcher vigia;
        System.Windows.Forms.Timer atraso;
        bool aCorrer;
        DateTime ultimaEscrita;   // gravação feita pelo próprio programa (não conta como alteração do desenho)

        static string FichConfig => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "C3DToolsLT", "config.json");
        class Config { public string Entrada { get; set; } public string Saida { get; set; } public List<string> Comandos { get; set; } public bool Auto { get; set; } }

        public Janela()
        {
            Text = "C3DTools LT – projeto de infraestruturas para AutoCAD LT";
            Font = new Font("Segoe UI", 9.5f);
            Size = new Size(900, 680); MinimumSize = new Size(700, 520);
            StartPosition = FormStartPosition.CenterScreen;

            var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 3, RowCount = 7 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            for (int i = 0; i < 4; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label L(string s) => new() { Text = s, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 0, 0) };
            Button B(string s, EventHandler h) { var b = new Button { Text = s, Dock = DockStyle.Fill, Height = 30 }; b.Click += h; return b; }

            t.Controls.Add(L("Desenho (DWG/DXF):"), 0, 0); t.Controls.Add(txtEntrada, 1, 0); t.Controls.Add(B("Procurar...", (s, e) => Procurar()), 2, 0);
            t.Controls.Add(L("Resultado (DWG):"), 0, 1); t.Controls.Add(txtSaida, 1, 1); t.Controls.Add(B("Guardar como...", (s, e) => EscolherSaida()), 2, 1);

            t.Controls.Add(L("Especialidades:"), 0, 2);
            foreach (var (cmd, tit) in Motor.Comandos) lstCmds.Items.Add($"{tit}  ({cmd})", true);
            lstCmds.Height = 22 * Motor.Comandos.Length; lstCmds.Dock = DockStyle.Fill;
            t.Controls.Add(lstCmds, 1, 2);
            var botoes = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0) };
            foreach (var b in new[] { B("Dados do projeto", async (s, e) => await AbrirDados()), B("Pré-traçado", async (s, e) => await PreTracar()), B("Pasta", (s, e) => AbrirPasta()), B("Abrir resultado", (s, e) => AbrirResultado()) })
            { b.Width = 104; b.Dock = DockStyle.None; botoes.Controls.Add(b); }
            botoes.Controls[0].Height = 46; botoes.Controls[0].Font = new Font(Font, FontStyle.Bold);
            t.Controls.Add(botoes, 2, 2);

            btnAtualizar.Dock = DockStyle.Fill; btnAtualizar.Click += async (s, e) => await Atualizar();
            t.Controls.Add(btnAtualizar, 1, 3); t.SetColumnSpan(btnAtualizar, 2);
            t.Controls.Add(chkAuto, 1, 4); t.SetColumnSpan(chkAuto, 2);
            chkAuto.CheckedChanged += (s, e) => Vigiar();

            txtLog.Dock = DockStyle.Fill;
            t.Controls.Add(txtLog, 0, 5); t.SetColumnSpan(txtLog, 3);
            t.Controls.Add(lblEstado, 0, 6); t.SetColumnSpan(lblEstado, 3);
            Controls.Add(t);

            txtEntrada.TextChanged += (s, e) => { if (File.Exists(txtEntrada.Text) && string.IsNullOrWhiteSpace(txtSaida.Text)) txtSaida.Text = SaidaPorDefeito(txtEntrada.Text); Vigiar(); };
            atraso = new System.Windows.Forms.Timer { Interval = 2500 };
            atraso.Tick += async (s, e) => { atraso.Stop(); if (!aCorrer) { Log("Desenho gravado no LT: a atualizar..."); await Atualizar(); } };

            LerConfig();
            Estado(File.Exists(txtEntrada.Text) ? "Pronto. Carrega em \"Atualizar dados\"." : "Escolhe o desenho com o levantamento e os eixos (layers EIXO_*).");
            FormClosing += (s, e) => GravarConfig();
        }

        /// Imagem da janela (verificação do aspeto, sem a mostrar).
        public static void Capturar(string png)
        {
            using var j = new Janela();
            j.txtLog.Text = string.Join(Environment.NewLine, "A abrir CampoTiro.dwg...", "--- C3DBASE ---", "Pontos cotados do levantamento: 1060", "...");
            j.StartPosition = FormStartPosition.Manual; j.Location = new Point(-3000, -3000); j.ShowInTaskbar = false; j.Show(); Application.DoEvents();
            using var b = new Bitmap(j.Width, j.Height); j.DrawToBitmap(b, new Rectangle(0, 0, j.Width, j.Height)); b.Save(png);
        }

        void Log(string m)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Log), m); return; }
            txtLog.AppendText(m + Environment.NewLine);
        }
        void Estado(string m) { if (InvokeRequired) BeginInvoke(new Action<string>(Estado), m); else lblEstado.Text = m; }

        void Procurar()
        {
            using var d = new OpenFileDialog { Filter = "Desenhos AutoCAD (*.dwg;*.dxf)|*.dwg;*.dxf", Title = "Desenho com o levantamento e os eixos" };
            if (File.Exists(txtEntrada.Text)) d.InitialDirectory = Path.GetDirectoryName(txtEntrada.Text);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            txtEntrada.Text = d.FileName; txtSaida.Text = SaidaPorDefeito(d.FileName);
        }

        void EscolherSaida()
        {
            using var d = new SaveFileDialog { Filter = "Desenho AutoCAD (*.dwg)|*.dwg|DXF (*.dxf)|*.dxf", FileName = Path.GetFileName(txtSaida.Text) };
            if (!string.IsNullOrWhiteSpace(txtSaida.Text)) d.InitialDirectory = Path.GetDirectoryName(txtSaida.Text);
            if (d.ShowDialog(this) == DialogResult.OK) txtSaida.Text = d.FileName;
        }

        string Pasta => string.IsNullOrWhiteSpace(txtSaida.Text) ? null : Path.GetDirectoryName(txtSaida.Text);
        void AbrirPasta() { if (Pasta != null && Directory.Exists(Pasta)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Pasta}\"")); }
        void AbrirResultado() { if (File.Exists(txtSaida.Text)) Process.Start(new ProcessStartInfo(txtSaida.Text) { UseShellExecute = true }); }

        /// Todos os dados de entrada (cotas, pressões, população, materiais, legendas) numa janela; ao guardar, atualiza tudo.
        async Task AbrirDados()
        {
            if (Pasta == null) { MessageBox.Show(this, "Escolhe primeiro o desenho (os dados ficam na pasta do resultado).", "Dados do projeto"); return; }
            Directory.CreateDirectory(Pasta);
            using var f = new DadosProjeto(Pasta);
            if (f.ShowDialog(this) != DialogResult.OK) return;
            Log("Dados do projeto guardados.");
            if (File.Exists(txtEntrada.Text)) await Atualizar();
        }

        static bool Bloqueado(string f)
        {
            if (!File.Exists(f)) return false;
            try { using var s = File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; } catch { return true; }
        }

        async Task Atualizar()
        {
            if (aCorrer) return;
            string ent = txtEntrada.Text.Trim(), sai = txtSaida.Text.Trim();
            if (!File.Exists(ent)) { MessageBox.Show(this, "Escolhe o desenho de entrada.", "C3DTools LT"); return; }
            if (string.IsNullOrWhiteSpace(sai)) sai = txtSaida.Text = SaidaPorDefeito(ent);
            if (Bloqueado(sai))
            {
                Estado($"O resultado está aberto no LT: fecha {Path.GetFileName(sai)} e volta a atualizar.");
                if (!chkAuto.Checked) MessageBox.Show(this, $"O ficheiro {Path.GetFileName(sai)} está aberto no AutoCAD LT.\nFecha-o (ou grava o resultado com outro nome) e volta a carregar em \"Atualizar dados\".", "C3DTools LT");
                return;
            }
            // "Terreno e eixos" é sempre o primeiro: os restantes partem dele
            var cmds = Motor.Comandos.Where((c, i) => i == 0 || lstCmds.GetItemChecked(i)).Select(c => c.cmd).ToList();
            aCorrer = true; btnAtualizar.Enabled = false; txtLog.Clear();
            Estado("A calcular...");
            var rel = Stopwatch.StartNew();
            bool ok = false; string erro = null;
            await Task.Run(() =>
            {
                try { ok = Motor.Correr(ent, sai, cmds, Log); }
                catch (Exception ex) { erro = ex.Message; Log("ERRO: " + ex); }
            });
            ultimaEscrita = DateTime.Now;
            aCorrer = false; btnAtualizar.Enabled = true;
            Estado(erro != null ? $"Erro: {erro}" : ok
                ? $"Atualizado às {DateTime.Now:HH:mm:ss} ({rel.Elapsed.TotalSeconds:F0} s): abre (ou reabre) {Path.GetFileName(sai)} no LT."
                : "Atualizado com avisos: vê as mensagens acima.");
            GravarConfig();
        }

        /// Pré-traçado: terreno + proposta de traçado das redes, entradas e marcos. Não toca no desenho do projetista nem no
        /// resultado: grava &lt;nome&gt;_PreTracado.dwg (desenho com a proposta), PreTracado.dxf (só a proposta) e o relatório.
        async Task PreTracar()
        {
            string ent = txtEntrada.Text.Trim();
            if (!File.Exists(ent)) { MessageBox.Show(this, "Escolhe o desenho de entrada.", "C3DTools LT"); return; }
            if (aCorrer) return;
            string pasta = Path.GetDirectoryName(ent), sai = Path.Combine(pasta, Path.GetFileNameWithoutExtension(ent).Replace("_C3DTools", "") + "_PreTracado.dwg");
            if (Bloqueado(sai)) { MessageBox.Show(this, $"Fecha {Path.GetFileName(sai)} no AutoCAD LT e volta a tentar.", "C3DTools LT"); return; }
            // layer dos lotes (e, opcional, do limite / zonas sem lotes): gravadas nas regras do pré-traçado, que o comando lê
            var crit = CriteriosPreTracado.Carregar(pasta, out var fCrit, out _);
            Dictionary<string, int> camadas;
            try { camadas = CamadasComContornos(ent); }
            catch (Exception ex) { MessageBox.Show(this, "Não consegui ler as layers do desenho: " + ex.Message, "C3DTools LT"); return; }
            if (!EscolherCamadas(camadas, crit)) return;
            crit.Gravar(fCrit);
            aCorrer = true; btnAtualizar.Enabled = false; txtLog.Clear(); Estado("Pré-traçado: a calcular...");
            bool ok = false;
            await Task.Run(() => { try { ok = Motor.Correr(ent, sai, new[] { "C3DBASE", "C3DVIARIA", "C3DPRETRACADO" }, Log); } catch (Exception ex) { Log("ERRO: " + ex); } });
            aCorrer = false; btnAtualizar.Enabled = true;
            Estado(ok ? $"Pré-traçado pronto: abre {Path.GetFileName(sai)} no LT, revê a proposta e copia as layers que quiseres para o teu desenho; o relatório está em PreTracado_relatorio.txt."
                      : "Pré-traçado com avisos: vê as mensagens acima.");
        }

        /// Layers do desenho e o número de polilinhas fechadas (leves ou antigas) em cada uma; as linhas soltas, arcos e
        /// polilinhas abertas ficam em LinhasPorCamada (lotes desenhados em linhas: os contornos só se formam no cálculo).
        static Dictionary<string, int> LinhasPorCamada = new(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, int> CamadasComContornos(string caminho)
        {
            var doc = Autodesk.AutoCAD.DatabaseServices.LeituraDxf.Ler(caminho);
            var r = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in doc.Layers) r[l.Name] = 0;
            var linhas = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in doc.Entities)
            {
                if (e is ACadSharp.Entities.LwPolyline pl && pl.Vertices.Count > 2)
                {
                    var a = pl.Vertices[0].Location; var b = pl.Vertices[^1].Location;
                    if (pl.IsClosed || Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 0.01) r[e.Layer.Name] = r.GetValueOrDefault(e.Layer.Name) + 1;
                    else linhas[e.Layer.Name] = linhas.GetValueOrDefault(e.Layer.Name) + 1;
                }
                else if (e is ACadSharp.Entities.Polyline2D p2 && p2.IsClosed) r[e.Layer.Name] = r.GetValueOrDefault(e.Layer.Name) + 1;
                else if (e is ACadSharp.Entities.Line or ACadSharp.Entities.Arc) linhas[e.Layer.Name] = linhas.GetValueOrDefault(e.Layer.Name) + 1;
            }
            LinhasPorCamada = linhas;
            return r;
        }

        class Item
        {
            public string Nome; public int N, M;   // polilinhas fechadas, linhas soltas
            public override string ToString() => Nome.Length == 0 ? "(nenhuma)" : $"{Nome}   ({N} contornos fechados" + (M > 0 ? $", {M} linhas soltas)" : ")");
        }

        /// Pergunta a layer dos lotes e a do limite da operação / zonas sem lotes (opcional).
        bool EscolherCamadas(Dictionary<string, int> camadas, CriteriosPreTracado c)
        {
            // primeiro as layers com contornos fechados; depois as que só têm linhas soltas (podem formar lotes)
            var itens = camadas.Select(kv => new Item { Nome = kv.Key, N = kv.Value, M = LinhasPorCamada.GetValueOrDefault(kv.Key) })
                .OrderByDescending(i => i.N).ThenByDescending(i => i.M).ThenBy(i => i.Nome).ToList();
            using var f = new Form { Text = "Pré-traçado – planta de arquitetura", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(560, 250), Font = Font };
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 6 };
            var cbLotes = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            var cbObst = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            cbLotes.Items.AddRange(itens.ToArray());
            cbObst.Items.Add(new Item { Nome = "" }); cbObst.Items.AddRange(itens.ToArray());
            cbLotes.SelectedItem = itens.FirstOrDefault(i => i.Nome.Equals(c.CamadaLotes, StringComparison.OrdinalIgnoreCase) && i.N + i.M > 0) ?? itens.FirstOrDefault();
            var obst0 = c.CamadasObstaculos.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
            cbObst.SelectedItem = cbObst.Items.Cast<Item>().FirstOrDefault(i => i.Nome.Equals(obst0, StringComparison.OrdinalIgnoreCase)) ?? cbObst.Items[0];
            Label L(string s) => new() { Text = s, AutoSize = true, Margin = new Padding(0, 8, 0, 2) };
            t.Controls.Add(L("Layer dos lotes (polilinhas fechadas):"));
            t.Controls.Add(cbLotes);
            t.Controls.Add(L("Limite da operação ou zonas sem lotes – opcional (ruas com lotes de um só lado):"));
            t.Controls.Add(cbObst);
            t.Controls.Add(new Label { Text = "Sem eixos em EIXO_ESTRADA, os arruamentos são traçados a meio do espaço entre frentes de lotes.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 10, 0, 0) });
            var bt = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
            var ok = new Button { Text = "Continuar", DialogResult = DialogResult.OK, Width = 110 }; var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Width = 110 };
            bt.Controls.Add(ok); bt.Controls.Add(cancel); t.Controls.Add(bt);
            f.Controls.Add(t); f.AcceptButton = ok; f.CancelButton = cancel;
            if (f.ShowDialog(this) != DialogResult.OK || cbLotes.SelectedItem is not Item lo) return false;
            if (lo.N < 2 && lo.M < 6 && MessageBox.Show(this, $"A layer {lo.Nome} tem {lo.N} contornos fechados e {lo.M} linhas soltas: o pré-traçado precisa dos lotes fechados (polilinhas ou linhas que fechem os contornos). Continuar mesmo assim?", "C3DTools LT", MessageBoxButtons.YesNo) != DialogResult.Yes) return false;
            c.CamadaLotes = lo.Nome;
            c.CamadasObstaculos = cbObst.SelectedItem is Item ob ? ob.Nome : "";
            return true;
        }

        /// "Atualizar sozinho": vigia o desenho de entrada e atualiza depois de cada gravação no LT.
        void Vigiar()
        {
            vigia?.Dispose(); vigia = null;
            if (!chkAuto.Checked || !File.Exists(txtEntrada.Text)) return;
            vigia = new FileSystemWatcher(Path.GetDirectoryName(txtEntrada.Text), Path.GetFileName(txtEntrada.Text))
            { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName, EnableRaisingEvents = true };
            void Mudou(object s, FileSystemEventArgs e) => BeginInvoke(new Action(() =>
            {
                if (aCorrer || (DateTime.Now - ultimaEscrita).TotalSeconds < 5) return;
                atraso.Stop(); atraso.Start();
            }));
            vigia.Changed += Mudou; vigia.Created += Mudou; vigia.Renamed += (s, e) => Mudou(s, e);
            Estado("A vigiar o desenho: cada vez que o gravares no LT, o resultado é atualizado.");
        }

        void LerConfig()
        {
            try
            {
                if (!File.Exists(FichConfig)) return;
                var c = JsonSerializer.Deserialize<Config>(File.ReadAllText(FichConfig));
                txtEntrada.Text = c.Entrada ?? ""; txtSaida.Text = c.Saida ?? "";
                if (c.Comandos != null)
                    for (int i = 1; i < Motor.Comandos.Length; i++) lstCmds.SetItemChecked(i, c.Comandos.Contains(Motor.Comandos[i].cmd));
                chkAuto.Checked = c.Auto;
            }
            catch { }
        }

        void GravarConfig()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FichConfig));
                var c = new Config
                {
                    Entrada = txtEntrada.Text, Saida = txtSaida.Text, Auto = chkAuto.Checked,
                    Comandos = Motor.Comandos.Where((x, i) => lstCmds.GetItemChecked(i)).Select(x => x.cmd).ToList(),
                };
                File.WriteAllText(FichConfig, JsonSerializer.Serialize(c));
            }
            catch { }
        }
    }
}
