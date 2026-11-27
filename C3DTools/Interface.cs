using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(C3DTools.Arranque))]

namespace C3DTools
{
    /// <summary>
    /// Interface do plugin no Civil 3D: separador "C3DTools" na faixa de opções (grupos com ícones) e
    /// painel acoplado "Dados do projeto". Só existe no Civil 3D (o LT tem a sua própria janela).
    /// </summary>
    public class Arranque : IExtensionApplication
    {
        // a faixa usa a biblioteca da interface (AdWindows), que não existe no AutoCAD em consola: o código que a
        // usa fica em métodos à parte, para uma falha aí nunca impedir o carregamento dos comandos
        public void Initialize()
        {
            try { Ligar(); } catch { }
        }

        public void Terminate() { }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void Ligar()
        {
            if (ComponentManager.Ribbon != null) CriarFaixa();
            else ComponentManager.ItemInitialized += Iniciado;
            // a faixa é refeita quando se muda de espaço de trabalho
            Application.SystemVariableChanged += (s, e) => { if (e.Name.Equals("WSCURRENT", StringComparison.OrdinalIgnoreCase)) try { CriarFaixa(); } catch { } };
        }

        void Iniciado(object s, RibbonItemEventArgs e)
        {
            if (ComponentManager.Ribbon == null) return;
            ComponentManager.ItemInitialized -= Iniciado;
            CriarFaixa();
        }

        // cores por grupo (legíveis no tema escuro e no claro)
        static readonly Color CorProjeto = Color.FromRgb(0x2E, 0x7D, 0x32);
        static readonly Color CorViaria = Color.FromRgb(0x6D, 0x6D, 0x6D);
        static readonly Color CorHidraulica = Color.FromRgb(0x15, 0x65, 0xC0);
        static readonly Color CorEnergia = Color.FromRgb(0xE0, 0x8A, 0x00);
        static readonly Color CorAmbiente = Color.FromRgb(0x38, 0x8E, 0x3C);
        static readonly Color CorPecas = Color.FromRgb(0x6A, 0x4C, 0x93);

        static void CriarFaixa()
        {
            var rib = ComponentManager.Ribbon;
            if (rib == null || rib.FindTab("C3DTOOLS_TAB") != null) return;
            var tab = new RibbonTab { Title = "C3DTools", Id = "C3DTOOLS_TAB" };

            Grupo(tab, "Projeto",
                ("Dados do\nprojeto", "C3DDADOS", "DP", CorProjeto, "Abre o painel com todos os dados de entrada (cotas, pressões, materiais...)"),
                ("Atualizar\ntudo", "C3DATUALIZAR", "↻", CorProjeto, "Refaz terreno, eixos e todas as especialidades com eixo desenhado"),
                ("Ligação à\nrede pública", "C3DLIGACAO", "LG", CorProjeto, "Define o ponto e a cota de ligação às redes públicas (esgotos, água)"),
                ("Pré-\ntraçado", "C3DPRETRACADO", "PT", CorProjeto, "Propõe o traçado de todas as redes, as entradas dos lotes e os marcos a partir dos eixos das ruas, dos lotes e das cotas (relatório com as regras e as fontes)"));
            Grupo(tab, "Terreno e viária",
                ("Terreno\ne eixos", "C3DBASE", "TN", CorViaria, "Superfície do terreno e eixos a partir das polilinhas"),
                ("Viária", "C3DVIARIA", "VI", CorViaria, "Rasante, perfil longitudinal e perfis transversais"),
                ("Perfis", "C3DPERFIS", "PL", CorViaria, "Atualiza a apresentação dos perfis longitudinais"));
            Grupo(tab, "Redes hidráulicas",
                ("Esgotos", "C3DESGOTOS", "ES", CorHidraulica, "Rede de drenagem de águas residuais domésticas"),
                ("Pluvial", "C3DPLUVIAL", "PV", CorHidraulica, "Rede de drenagem de águas pluviais"),
                ("Águas", "C3DAGUAS", "AG", CorHidraulica, "Rede de distribuição de água e combate a incêndio"));
            Grupo(tab, "Energia e telecom",
                ("Gás", "C3DGAS", "GS", CorEnergia, "Rede de distribuição de gás"),
                ("Eletricidade", "C3DELETRICIDADE", "BT", CorEnergia, "Rede de baixa tensão e posto de transformação"),
                ("Iluminação", "C3DILUMINACAO", "IP", CorEnergia, "Iluminação pública"),
                ("ITUR", "C3DITUR", "IT", CorEnergia, "Infraestruturas de telecomunicações"));
            Grupo(tab, "Ambiente",
                ("Ruído", "C3DRUIDO", "dB", CorAmbiente, "Mapa de ruído (CNOSSOS-EU)"),
                ("RSU", "C3DRSU", "RS", CorAmbiente, "Pontos de recolha de resíduos"),
                ("Paisagismo", "C3DPAISAGISMO", "PA", CorAmbiente, "Espaços verdes, plantação e rega"));
            Grupo(tab, "Peças escritas",
                ("Memórias", "C3DMEMORIAS", "MD", CorPecas, "Memórias descritivas e justificativas de todas as especialidades (gera também o mapa de quantidades)"),
                ("Mapa de\nquantidades", "C3DMEDICOES", "MQ", CorPecas, "Mapa de quantidades e medições em Excel, a partir dos resultados de cálculo"));
            rib.Tabs.Add(tab);
        }

        static void Grupo(RibbonTab tab, string titulo, params (string texto, string comando, string sigla, Color cor, string dica)[] botoes)
        {
            var src = new RibbonPanelSource { Title = titulo };
            foreach (var b in botoes) src.Items.Add(Botao(b.texto, b.comando, b.sigla, b.cor, b.dica));
            tab.Panels.Add(new RibbonPanel { Source = src });
        }

        static RibbonButton Botao(string texto, string comando, string sigla, Color cor, string dica) => new()
        {
            Text = texto, ShowText = true, ShowImage = true,
            LargeImage = Icone(sigla, cor, 32), Image = Icone(sigla, cor, 16),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical,
            ToolTip = new RibbonToolTip { Title = texto.Replace("\n", " "), Content = dica, Command = comando },
            CommandParameter = comando + " ", CommandHandler = new Executor(),
        };

        /// Ícone desenhado em código (quadrado arredondado com a sigla), para não depender de ficheiros de imagem.
        static ImageSource Icone(string sigla, Color cor, int px)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var r = new Rect(0.5, 0.5, px - 1, px - 1);
                dc.DrawRoundedRectangle(new SolidColorBrush(cor), new Pen(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 1), r, px * 0.18, px * 0.18);
                var tam = sigla.Length > 1 ? px * 0.42 : px * 0.62;
                var ft = new FormattedText(sigla, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                           new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                                           tam, Brushes.White, 1.0);
                dc.DrawText(ft, new Point((px - ft.Width) / 2, (px - ft.Height) / 2));
            }
            var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv); bmp.Freeze();
            return bmp;
        }

        class Executor : System.Windows.Input.ICommand
        {
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object p) => true;
            public void Execute(object p)
            {
                if (p is RibbonButton b && b.CommandParameter is string c)
                    Application.DocumentManager.MdiActiveDocument?.SendStringToExecute(c, true, false, true);
            }
        }
    }

    /// <summary>Painel acoplado "C3DTools – Dados do projeto", que segue o desenho ativo.</summary>
    public static class Painel
    {
        static Autodesk.AutoCAD.Windows.PaletteSet ps;
        static System.Windows.Forms.Panel host;
        static string pastaAtual;

        /// Abre (ou traz para a frente) o painel com os dados do projeto do desenho ativo.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Mostrar()
        {
            if (ps == null)
            {
                ps = new Autodesk.AutoCAD.Windows.PaletteSet("C3DTools – Dados do projeto", new Guid("6B1C2E0F-3A47-4C8E-9D52-1F0A7C3B9E21"))
                {
                    Style = Autodesk.AutoCAD.Windows.PaletteSetStyles.ShowCloseButton | Autodesk.AutoCAD.Windows.PaletteSetStyles.ShowAutoHideButton |
                            Autodesk.AutoCAD.Windows.PaletteSetStyles.ShowPropertiesMenu,
                    MinimumSize = new System.Drawing.Size(380, 400),
                    DockEnabled = Autodesk.AutoCAD.Windows.DockSides.Left | Autodesk.AutoCAD.Windows.DockSides.Right,
                };
                host = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Fill };
                ps.Add("Dados do projeto", host);
                // o painel acompanha o desenho ativo: cada desenho tem a sua pasta de projeto
                Application.DocumentManager.DocumentActivated += (s, e) => { try { if (ps.Visible) Carregar(false); } catch { } };
                ps.Size = new System.Drawing.Size(520, 760);
                ps.Dock = Autodesk.AutoCAD.Windows.DockSides.Right;
            }
            Carregar(true);
            ps.Visible = true;
        }

        static void Carregar(bool forcar)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var pasta = Esgotos.PastaDoDesenho(doc);
            if (!forcar && string.Equals(pasta, pastaAtual, StringComparison.OrdinalIgnoreCase)) return;
            pastaAtual = pasta;

            foreach (System.Windows.Forms.Control c in host.Controls) c.Dispose();
            host.Controls.Clear();
            var f = new DadosProjeto(pasta, embebido: true, aoAtualizar: () =>
                Application.DocumentManager.MdiActiveDocument?.SendStringToExecute("C3DATUALIZAR ", true, false, true));
            f.Recarregar += () => host.BeginInvoke(new Action(() => Carregar(true)));
            host.Controls.Add(f);
            f.Show();
        }
    }

    public class ComandosInterface
    {
        /// Mapa de quantidades e medições (Excel) a partir dos resultados de cálculo da pasta do projeto.
        [CommandMethod("C3DMEDICOES")]
        public static void Medicoes()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            try
            {
                var pasta = Esgotos.PastaDoDesenho(doc);
                var m = DadosMemoria.Carregar(pasta, null, out _, out _);
                var ctx = new Memorias.Ctx { M = m, Pasta = pasta };
                var f = MapaQuantidades.Gerar(pasta, s => ed.WriteMessage("\n" + s), ctx);
                if (f != null) ed.WriteMessage("\nOs preços unitários ficam em branco; a folha \"Notas e não medido\" lista o que falta acrescentar.\n");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DMEDICOES: {ex.GetType().Name}: {ex.Message}\n"); }
        }

        /// Painel com todos os dados de entrada do projeto (no AutoCAD em consola, ou se o painel falhar, abre a janela).
        [CommandMethod("C3DDADOS")]
        public static void Dados()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            try { Painel.Mostrar(); return; }
            catch (System.Exception ex) { doc.Editor.WriteMessage($"\nPainel indisponível ({ex.Message}); a abrir a janela."); }
            using var f = new DadosProjeto(Esgotos.PastaDoDesenho(doc));
            if (Application.ShowModalDialog(f) == System.Windows.Forms.DialogResult.OK)
                doc.Editor.WriteMessage("\nDados do projeto guardados. Carrega em 'Atualizar tudo' (C3DATUALIZAR) para refazer o projeto.\n");
        }
    }
}
