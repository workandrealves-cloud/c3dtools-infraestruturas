using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;

namespace C3DTools
{
    /// <summary>
    /// Critérios de medição do mapa de quantidades (C3DTools_medicoes.json). Os valores por defeito seguem as
    /// folhas de medição de valas dos processos de concurso analisados (sobrelargura 0,50 m, almofada 0,10 m,
    /// envolvimento 0,30 m acima do tubo); cada entidade pode ter critérios próprios.
    /// </summary>
    public class CriteriosMedicoes
    {
        public const string NomeFicheiro = "C3DTools_medicoes.json";

        [Category("1. Valas"), DisplayName("Sobrelargura da vala (m)"), Description("Largura da vala = diâmetro exterior do tubo + sobrelargura.")]
        public double SobrelarguraVala { get; set; } = 0.50;
        [Category("1. Valas"), DisplayName("Largura mínima da vala (m)")]
        public double LarguraMinVala { get; set; } = 0.60;
        [Category("1. Valas"), DisplayName("Almofada de assentamento (m)"), Description("Espessura da camada de areia sob o tubo.")]
        public double Almofada { get; set; } = 0.10;
        [Category("1. Valas"), DisplayName("Envolvimento acima do tubo (m)"), Description("Altura do envolvimento em areia acima da geratriz superior do tubo.")]
        public double EnvolvimentoAcima { get; set; } = 0.30;
        [Category("1. Valas"), DisplayName("Descontar espessura do pavimento"), Description("Se sim, a profundidade da vala mede-se a partir do leito do pavimento (a escavação da caixa do pavimento já está na terraplenagem da viária).")]
        public bool DescontarPavimento { get; set; } = true;
        [Category("1. Valas"), DisplayName("Largura da vala de cabos (m)")]
        public double LarguraValaCabos { get; set; } = 0.40;
        [Category("1. Valas"), DisplayName("Profundidade da vala de cabos (m)")]
        public double ProfundidadeValaCabos { get; set; } = 0.80;
        [Category("1. Valas"), DisplayName("Largura da vala de gás e telecomunicações (m)")]
        public double LarguraValaTubos { get; set; } = 0.40;

        [Category("2. Câmaras de visita"), DisplayName("Profundidade limite para laje plana (m)")]
        public double ProfLajePlana { get; set; } = 1.60;
        [Category("2. Câmaras de visita"), DisplayName("Profundidade limite do primeiro escalão (m)")]
        public double ProfEscalao2 { get; set; } = 2.50;
        [Category("2. Câmaras de visita"), DisplayName("Diâmetro acima do primeiro escalão (m)"), Description("Diâmetro interior das câmaras mais profundas do que o limite do primeiro escalão.")]
        public double DiametroCaixaProfunda { get; set; } = 1.25;

        [Category("3. Notas"), DisplayName("Empolamento"), Description("Só informativo: as quantidades de movimento de terras são medidas sem empolamento.")]
        public string NotaEmpolamento { get; set; } = "Os volumes de movimento de terras estão medidos sem empolamento.";

        public void Gravar(string caminho) => Json<CriteriosMedicoes>.Gravar(this, caminho);
        public static CriteriosMedicoes Carregar(string pasta, out string caminho, out bool criado) => Json<CriteriosMedicoes>.Carregar(pasta, NomeFicheiro, out caminho, out criado);
    }

    /// <summary>
    /// Mapa de quantidades e medições (Excel), gerado a partir dos resultados que os comandos de cálculo gravam na
    /// pasta do projeto. Cada quantidade tem a sua medição (linha a linha, por troço, câmara ou via) e as regras de
    /// medição ficam escritas no cabeçalho. O que não é medido automaticamente aparece numa lista própria, nunca
    /// como estimativa escondida. Independente do AutoCAD (corre no Civil 3D e no LT).
    /// </summary>
    public static class MapaQuantidades
    {
        public const string NomeFicheiro = "Mapa_Quantidades.xlsx";
        static readonly CultureInfo PT = CultureInfo.GetCultureInfo("pt-PT");

        // ------------------------------------------------------------------ modelo
        public class Linha { public string Local; public double? N, C, L, A; public double? Valor; }   // Valor = parcial direto (sem N×C×L×A)
        public class Artigo
        {
            public string Num, Texto, Un; public List<Linha> Med = new(); public string Origem = "";
            public double Total => Med.Sum(m => m.Valor ?? ((m.N ?? 1) * (m.C ?? 1) * (m.L ?? 1) * (m.A ?? 1)));
        }
        public class Capitulo { public string Num, Titulo; public List<Artigo> Artigos = new(); public List<string> NaoMedidos = new(); public List<string> Notas = new(); }

        class Construtor
        {
            public readonly List<Capitulo> Caps = new();
            Capitulo cap; int nArt, nSub; string artPai;
            public Capitulo Cap(string titulo) { cap = new Capitulo { Num = (Caps.Count + 1).ToString(), Titulo = titulo }; Caps.Add(cap); nArt = 0; return cap; }
            /// Artigo simples (n.º capítulo.artigo).
            public Artigo Art(string texto, string un, string origem = "")
            {
                nArt++; nSub = 0; artPai = null;
                var a = new Artigo { Num = $"{cap.Num}.{nArt}", Texto = texto, Un = un, Origem = origem };
                cap.Artigos.Add(a); return a;
            }
            /// Grupo de subartigos (ex.: um por diâmetro): o grupo é um artigo sem quantidade.
            public void Grupo(string texto) { nArt++; nSub = 0; artPai = $"{cap.Num}.{nArt}"; cap.Artigos.Add(new Artigo { Num = artPai, Texto = texto, Un = "" }); }
            public Artigo Sub(string texto, string un, string origem = "")
            {
                nSub++;
                var a = new Artigo { Num = $"{artPai}.{nSub}", Texto = texto, Un = un, Origem = origem };
                cap.Artigos.Add(a); return a;
            }
        }

        static double Max0(double v) => double.IsNaN(v) ? 0 : Math.Max(0, v);
        static string N2(double v) => v.ToString("0.00", PT);
        static string Min(string s) => string.IsNullOrEmpty(s) ? s : char.ToLower(s[0], PT) + s.Substring(1);

        // ------------------------------------------------------------------ geração
        /// Gera o mapa a partir dos ficheiros de resultados existentes na pasta. Devolve o caminho, ou null se não havia nada para medir.
        public static string Gerar(string pasta, Action<string> log, Memorias.Ctx ctx = null)
        {
            var cm = CriteriosMedicoes.Carregar(pasta, out _, out _);
            var b = new Construtor();
            double espPav = 0;
            try
            {
                var via = CriteriosViaria.Carregar(pasta, out _, out _);
                if (cm.DescontarPavimento && File.Exists(Path.Combine(pasta, "Viaria_calculo.json"))) espPav = via.PerfilTipo.EspFaixa;
                Viaria(b, pasta, via, cm);
            }
            catch (Exception ex) { log?.Invoke($"AVISO mapa de quantidades (viária): {ex.Message}"); }

            void Seguro(string nome, Action a) { try { a(); } catch (Exception ex) { log?.Invoke($"AVISO mapa de quantidades ({nome}): {ex.Message}"); } }
            Seguro("esgotos", () => Drenagem(b, pasta, cm, espPav, false, ctx));
            Seguro("pluvial", () => Drenagem(b, pasta, cm, espPav, true, ctx));
            Seguro("água", () => Agua(b, pasta, cm, espPav, ctx));
            Seguro("gás", () => Gas(b, pasta, cm));
            Seguro("eletricidade", () => Eletricidade(b, pasta, cm));
            Seguro("iluminação", () => Iluminacao(b, pasta, cm));
            Seguro("ITUR", () => Itur(b, pasta, cm));
            Seguro("RSU", () => Rsu(b, pasta));
            Seguro("paisagismo", () => Paisagismo(b, pasta));

            // artigos sem quantidade (ex.: espécies sem plantação) saem do mapa; grupos que ficam vazios também
            foreach (var cp in b.Caps)
            {
                cp.Artigos.RemoveAll(a => a.Un != "" && (a.Med.Count == 0 || Math.Abs(a.Total) < 1e-9));
                cp.Artigos.RemoveAll(a => a.Un == "" && !cp.Artigos.Any(s => s.Un != "" && s.Num.StartsWith(a.Num + ".")));
            }
            b.Caps.RemoveAll(c => c.Artigos.Count == 0 && c.NaoMedidos.Count == 0);
            if (b.Caps.Count == 0) { log?.Invoke("Mapa de quantidades: não há resultados de cálculo na pasta."); return null; }
            var fich = Path.Combine(pasta, NomeFicheiro);
            try
            {
                var m = DadosMemoria.Carregar(pasta, null, out _, out _);
                Xlsx.Gravar(fich, b.Caps, m, cm);
            }
            catch (IOException ex) { log?.Invoke($"AVISO: mapa de quantidades não gravado ({ex.Message}) - o ficheiro está aberto no Excel?"); return null; }
            log?.Invoke($"Mapa de quantidades gravado: {fich}");
            return fich;
        }

        // ------------------------------------------------------------------ viária
        static void Viaria(Construtor b, string pasta, CriteriosViaria c, CriteriosMedicoes cm)
        {
            var f = Path.Combine(pasta, "Viaria_calculo.json");
            if (!File.Exists(f)) return;
            using var j = JsonDocument.Parse(File.ReadAllText(f));
            var vias = j.RootElement.EnumerateArray().Select(v => (
                nome: v.TryGetProperty("Nome", out var n) && n.GetString() is string s && s.Length > 0 ? s : v.GetProperty("Eixo").GetString(),
                comp: v.GetProperty("Comprimento").GetDouble(),
                esc: v.GetProperty("Escavacao").GetDouble(),
                ate: v.GetProperty("Aterro").GetDouble())).ToList();
            if (vias.Count == 0) return;
            var pt = c.PerfilTipo;
            var cap = b.Cap("Arruamentos – terraplenagem e pavimentação");
            cap.Notas.Add("Áreas de pavimento medidas em projeção horizontal, ao longo do eixo (comprimento do eixo × largura do perfil transversal tipo).");
            cap.Notas.Add("Volumes de escavação e aterro pelo método das áreas médias entre perfis transversais, até ao leito do pavimento.");

            var a = b.Art("Escavação em terreno de qualquer natureza para abertura da caixa dos arruamentos, até à cota do leito do pavimento, incluindo carga e transporte dos produtos sobrantes a vazadouro licenciado.", "m3", "calculado (perfis transversais)");
            foreach (var v in vias) a.Med.Add(new Linha { Local = v.nome, Valor = v.esc });
            a = b.Art("Aterro com solos selecionados provenientes da escavação ou de empréstimo, espalhado e compactado em camadas de 0,20 m a 95 % do Proctor modificado.", "m3", "calculado (perfis transversais)");
            foreach (var v in vias) a.Med.Add(new Linha { Local = v.nome, Valor = v.ate });

            b.Grupo("Pavimento da faixa de rodagem, por camada:");
            foreach (var cam in pt.CamadasFaixa)
            {
                a = b.Sub($"Fornecimento e aplicação de {Min(cam.Nome)}, com {N2(cam.Espessura)} m de espessura.", "m2", "calculado (eixo × largura da faixa)");
                foreach (var v in vias) a.Med.Add(new Linha { Local = v.nome, C = v.comp, L = pt.LarguraFaixa });
            }
            double lPas = pt.PasseioEsquerdo + pt.PasseioDireito;
            if (lPas > 0)
            {
                b.Grupo("Pavimento dos passeios, por camada:");
                foreach (var cam in pt.CamadasPasseio)
                {
                    a = b.Sub($"Fornecimento e aplicação de {Min(cam.Nome)}, com {N2(cam.Espessura)} m de espessura.", "m2", "calculado (eixo × largura dos passeios)");
                    foreach (var v in vias) a.Med.Add(new Linha { Local = v.nome, C = v.comp, L = lPas });
                }
                int nLados = (pt.PasseioEsquerdo > 0 ? 1 : 0) + (pt.PasseioDireito > 0 ? 1 : 0);
                a = b.Art($"Fornecimento e assentamento de lancil em betão pré-fabricado, com {N2(pt.LancilLargura)} m de largura e espelho de {N2(pt.LancilAltura)} m, sobre fundação em betão.", "m", "calculado (eixo × n.º de lados com passeio)");
                foreach (var v in vias) a.Med.Add(new Linha { Local = v.nome, N = nLados, C = v.comp });
            }
            cap.NaoMedidos.Add("Sobrelarguras, interseções, raquetes de inversão e baías de estacionamento (as áreas acima seguem só o perfil tipo ao longo do eixo).");
            cap.NaoMedidos.Add("Rebaixamentos de lancil, passadeiras e pavimento tátil.");
            cap.NaoMedidos.Add("Sinalização vertical e marcas rodoviárias.");
            cap.NaoMedidos.Add("Demolições, decapagem de terra vegetal e saneamento de solos.");
        }

        // ------------------------------------------------------------------ drenagem (doméstica e pluvial)
        static void Drenagem(Construtor b, string pasta, CriteriosMedicoes cm, double espPav, bool pluvial, Memorias.Ctx ctx)
        {
            var t = TabelaCsv.Ler(Path.Combine(pasta, pluvial ? "Pluvial_verificacao.csv" : "Esgotos_verificacao.csv"));
            if (t == null || t.Linhas.Count == 0) return;
            CriteriosEsgotos c = pluvial ? CriteriosPluvial.CarregarPluvial(pasta, out _, out _) : CriteriosEsgotos.Carregar(pasta, out _, out _);
            string material = pluvial ? "PP corrugado SN 8" : "PVC-U SN 8";   // como nas memórias descritivas
            var L = t.Linhas;
            var cap = b.Cap(pluvial ? "Rede de drenagem de águas pluviais" : "Rede de drenagem de águas residuais domésticas");

            // câmara de ligação (fim do coletor principal): é a câmara existente da rede pública, não se mede como nova
            var terminais = Terminais(t);

            // ----- vala por troço
            cap.Notas.Add($"Valas: largura = diâmetro exterior + {N2(cm.SobrelarguraVala)} m (mínimo {N2(cm.LarguraMinVala)} m); profundidade média do troço = cota do terreno acabado − cota de soleira + almofada de {N2(cm.Almofada)} m" +
                          (espPav > 0 ? $", descontando {N2(espPav)} m de pavimento (a caixa do pavimento já está medida na terraplenagem)." : "."));
            double Larg(double dnMm) => Math.Max(cm.LarguraMinVala, dnMm / 1000.0 + cm.SobrelarguraVala);
            double Hmed(string[] l) => Max0(((t.D(l, "Rasante De") - t.D(l, "Soleira ini")) + (t.D(l, "Rasante Para") - t.D(l, "Soleira fim"))) / 2 + cm.Almofada - espPav);

            var a = b.Art("Abertura e fecho de vala em terreno de qualquer natureza, incluindo entivação, esgotamento de águas, regularização do fundo, aterro compactado com produtos da escavação e transporte dos sobrantes a vazadouro.", "m3", "calculado (troço a troço)");
            foreach (var l in L) a.Med.Add(new Linha { Local = $"{t.S(l, "Troco")} ({t.S(l, "De")}–{t.S(l, "Para")}) DN{t.S(l, "DN")}", C = t.D(l, "L ("), L = Larg(t.D(l, "DN")), A = Hmed(l) });
            a = b.Art($"Almofada e envolvimento do tubo em areia, com {N2(cm.Almofada)} m sob o tubo e {N2(cm.EnvolvimentoAcima)} m acima da geratriz superior, descontado o volume do tubo.", "m3", "calculado (troço a troço)");
            foreach (var l in L)
            {
                double dn = t.D(l, "DN") / 1000.0, Lt = t.D(l, "L (");
                a.Med.Add(new Linha { Local = $"{t.S(l, "Troco")} DN{t.S(l, "DN")}", Valor = Lt * (Larg(t.D(l, "DN")) * (cm.Almofada + dn + cm.EnvolvimentoAcima) - Math.PI * dn * dn / 4) });
            }

            // ----- coletores por DN
            b.Grupo($"Fornecimento e assentamento de coletores em {material}, com juntas elásticas, incluindo acessórios, ensaios de estanquidade e inspeção vídeo:");
            foreach (var g in L.GroupBy(l => (int)t.D(l, "DN")).OrderBy(g => g.Key))
            {
                a = b.Sub($"DN {g.Key}", "m", "calculado (troço a troço)");
                foreach (var l in g) a.Med.Add(new Linha { Local = $"{t.S(l, "Troco")} ({t.S(l, "De")}–{t.S(l, "Para")})", C = t.D(l, "L (") });
            }

            // ----- câmaras de visita por escalão de profundidade (cada nó uma só vez; profundidade = tampa − soleira mais baixa)
            var cx = new Dictionary<string, (double ct, double cs)>();
            void Cx(string n, double ct, double cs) => cx[n] = cx.TryGetValue(n, out var v) ? (v.ct, Math.Min(v.cs, cs)) : (ct, cs);
            foreach (var l in L) { Cx(t.S(l, "De"), t.D(l, "Rasante De"), t.D(l, "Soleira ini")); Cx(t.S(l, "Para"), t.D(l, "Rasante Para"), t.D(l, "Soleira fim")); }
            foreach (var n in terminais) cx.Remove(n);
            double d1 = c.DiametroCaixa, d2 = Math.Max(c.DiametroCaixa, cm.DiametroCaixaProfunda);
            var escaloes = new (string nome, Func<double, bool> f)[]
            {
                ($"Ø{N2(d1)} m, com laje plana, profundidade até {N2(cm.ProfLajePlana)} m", h => h <= cm.ProfLajePlana),
                ($"Ø{N2(d1)} m, com cone tronco-cónico, profundidade de {N2(cm.ProfLajePlana)} a {N2(cm.ProfEscalao2)} m", h => h > cm.ProfLajePlana && h <= cm.ProfEscalao2),
                ($"Ø{N2(d2)} m, com cone tronco-cónico, profundidade superior a {N2(cm.ProfEscalao2)} m", h => h > cm.ProfEscalao2),
            };
            b.Grupo("Construção de câmara de visita em elementos pré-fabricados de betão, com soleira em meia-cana, degraus, tampa em ferro fundido dúctil D400 e aro, incluindo escavação e aterro:");
            foreach (var (nome, f) in escaloes)
            {
                var nos = cx.Where(k => f(Math.Round(k.Value.ct - k.Value.cs, 2))).OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).ToList();
                if (nos.Count == 0) continue;
                a = b.Sub(nome, "un", "calculado (nós da rede, sem a câmara de ligação existente)");
                foreach (var k in nos) a.Med.Add(new Linha { Local = $"{k.Key} (h = {N2(k.Value.ct - k.Value.cs)} m)", N = 1 });
            }
            var quedas = L.Where(l => t.S(l, "Verifica").Contains("queda", StringComparison.OrdinalIgnoreCase)).ToList();   // como nas memórias
            if (quedas.Count > 0)
            {
                a = b.Art($"Execução de queda guiada em câmara de visita (desnível superior a {N2(c.QuedaGuiadaAcimaDe)} m), incluindo tubagem, acessórios e envolvimento em betão.", "un", "calculado (queda a jusante do troço)");
                foreach (var l in quedas) a.Med.Add(new Linha { Local = $"{t.S(l, "Troco")} ({t.S(l, "De")}–{t.S(l, "Para")}): {t.S(l, "Verifica")}", N = 1 });
            }
            a = b.Art("Ligação a câmara existente da rede pública, incluindo furação, junta de ligação, reconstrução da meia-cana e coordenação com a entidade gestora.", "un", "calculado (pontos de descarga da rede)");
            foreach (var n in terminais) a.Med.Add(new Linha { Local = n, N = 1 });

            if (pluvial)
            {
                cap.NaoMedidos.Add("Sumidouros, sarjetas e respetivos ramais de ligação (a memória apresenta só uma estimativa; a posição definitiva sai das peças de pormenor).");
                cap.NaoMedidos.Add("Órgãos de descarga, dissipadores de energia e bacias de retenção, quando existam.");
            }
            else
            {
                var ramAgua = TabelaCsv.Ler(Path.Combine(pasta, "Aguas_calculo.csv"), 2);
                int entradas = ramAgua?.Linhas.Count ?? 0, lotes = ctx?.M?.NumLotes ?? 0;
                if (entradas > 0 || lotes > 0)
                {
                    a = b.Art("Execução de ramal de ligação domiciliária, incluindo câmara de ramal de ligação junto ao limite do lote, tubagem DN 125 e ligação ao coletor.", "un",
                              entradas > 0 ? "regra: um ramal por entrada (as entradas da rede de água)" : "regra: um ramal por lote (n.º de lotes dos dados da obra)");
                    a.Med.Add(new Linha { Local = entradas > 0 ? "Entradas dos lotes" : "Lotes da operação", N = entradas > 0 ? entradas : lotes });
                }
                else cap.NaoMedidos.Add("Ramais de ligação domiciliária (n.º de lotes não indicado nos dados da obra).");
                cap.NaoMedidos.Add("Comprimento dos ramais de ligação domiciliária (depende da implantação das câmaras de ramal).");
            }
            cap.NaoMedidos.Add("Levantamento e reposição de pavimentos existentes (em arruamentos novos o pavimento está no capítulo da viária).");
        }

        /// Câmaras terminais da rede (só recebem): são as câmaras existentes onde a rede liga ou descarrega.
        public static List<string> Terminais(TabelaCsv t)
        {
            var de = new HashSet<string>(t.Linhas.Select(l => t.S(l, "De")));
            return t.Linhas.Select(l => t.S(l, "Para")).Where(n => !de.Contains(n)).Distinct().ToList();
        }

        // ------------------------------------------------------------------ água
        static void Agua(Construtor b, string pasta, CriteriosMedicoes cm, double espPav, Memorias.Ctx ctx)
        {
            var f = Path.Combine(pasta, "Aguas_calculo.csv");
            var t = TabelaCsv.Ler(f, 0); var nos = TabelaCsv.Ler(f, 1); var ram = TabelaCsv.Ler(f, 2);
            if (t == null || t.Linhas.Count == 0) return;
            var c = CriteriosAguas.Carregar(pasta, out _, out _);
            var L = t.Linhas;
            var cap = b.Cap("Rede de distribuição de água");
            double H = Max0(c.Recobrimento + cm.Almofada);   // conduta no passeio
            double Larg(double dnMm) => Math.Max(cm.LarguraMinVala, dnMm / 1000.0 + cm.SobrelarguraVala);
            cap.Notas.Add($"Valas: largura = DN + {N2(cm.SobrelarguraVala)} m (mínimo {N2(cm.LarguraMinVala)} m); profundidade = recobrimento de {N2(c.Recobrimento)} m + DN + almofada de {N2(cm.Almofada)} m (conduta no passeio).");

            var a = b.Art("Abertura e fecho de vala em terreno de qualquer natureza, incluindo regularização do fundo, aterro compactado e transporte dos sobrantes a vazadouro.", "m3", "calculado (troço a troço)");
            foreach (var l in L) a.Med.Add(new Linha { Local = $"{t.S(l, "Troco")} ({t.S(l, "De")}–{t.S(l, "Para")}) DN{t.S(l, "DN")}", C = t.D(l, "L ("), L = Larg(t.D(l, "DN")), A = H + t.D(l, "DN") / 1000.0 });
            a = b.Art($"Almofada e envolvimento da conduta em areia ({N2(cm.Almofada)} m sob e {N2(cm.EnvolvimentoAcima)} m acima da conduta), com fita sinalizadora.", "m3", "calculado (troço a troço)");
            foreach (var l in L)
            {
                double dn = t.D(l, "DN") / 1000.0;
                a.Med.Add(new Linha { Local = $"{t.S(l, "Troco")} DN{t.S(l, "DN")}", Valor = t.D(l, "L (") * (Larg(t.D(l, "DN")) * (cm.Almofada + dn + cm.EnvolvimentoAcima) - Math.PI * dn * dn / 4) });
            }
            b.Grupo($"Fornecimento e assentamento de conduta em {c.Material}, incluindo acessórios de ligação, ensaio de pressão, lavagem e desinfeção:");
            foreach (var g in L.GroupBy(l => (int)t.D(l, "DN")).OrderBy(g => g.Key))
            {
                a = b.Sub($"DN {g.Key}", "m", "calculado (troço a troço)");
                foreach (var l in g) a.Med.Add(new Linha { Local = $"{t.S(l, "Troco")} ({t.S(l, "De")}–{t.S(l, "Para")})", C = t.D(l, "L (") });
            }

            // acessórios por nó, a partir da ligação dos troços (n.º de troços que chegam a cada nó)
            var grau = new Dictionary<string, int>();
            foreach (var l in L) foreach (var n in new[] { t.S(l, "De"), t.S(l, "Para") }) grau[n] = grau.GetValueOrDefault(n) + 1;
            var tes = grau.Where(k => k.Value == 3).Select(k => k.Key).OrderBy(k => k).ToList();
            var cruz = grau.Where(k => k.Value >= 4).Select(k => k.Key).OrderBy(k => k).ToList();
            if (tes.Count > 0) { a = b.Art("Fornecimento e montagem de tê em ferro fundido dúctil, com maciço de amarração.", "un", "calculado (nós com 3 troços)"); foreach (var n in tes) a.Med.Add(new Linha { Local = n, N = 1 }); }
            if (cruz.Count > 0) { a = b.Art("Fornecimento e montagem de cruzeta em ferro fundido dúctil, com maciço de amarração.", "un", "calculado (nós com 4 troços)"); foreach (var n in cruz) a.Med.Add(new Linha { Local = n, N = 1 }); }
            if (tes.Count + cruz.Count > 0)
            {
                a = b.Art("Fornecimento e montagem de válvula de seccionamento de cunha elástica, com caixa de manobra e cabeça móvel.", "un", "regra: uma válvula por troço em cada tê ou cruzeta (3 por tê, 4 por cruzeta)");
                foreach (var n in tes) a.Med.Add(new Linha { Local = $"{n} (tê)", N = 3 });
                foreach (var n in cruz) a.Med.Add(new Linha { Local = $"{n} (cruzeta)", N = 4 });
            }
            var marcos = nos?.Linhas.Where(l => nos.S(l, "Pressao inc").Length > 0).ToList() ?? new();
            if (marcos.Count > 0)
            {
                a = b.Art($"Fornecimento e instalação de marco de incêndio, incluindo ramal, válvula de seccionamento e maciço.", "un", "calculado (nós com marco)");
                foreach (var l in marcos) a.Med.Add(new Linha { Local = nos.S(l, "No"), N = 1 });
            }
            var ramais = ram?.Linhas ?? new();
            if (ramais.Count > 0)
            {
                a = b.Art($"Execução de ramal de ligação em {c.Ramal}, incluindo tomada em carga, válvula de corte e caixa de contador no limite do lote.", "un", "calculado (ramais da rede)");
                foreach (var l in ramais) a.Med.Add(new Linha { Local = $"{ram.S(l, "Ramal")} (troço {ram.S(l, "Troco")})", N = 1 });
            }
            else cap.NaoMedidos.Add("Ramais de ligação (não há ramais nos resultados do cálculo).");
            a = b.Art("Ligação à conduta pública existente, incluindo tomada, válvula e coordenação com a entidade gestora.", "un", "calculado");
            a.Med.Add(new Linha { Local = nos?.Linhas.FirstOrDefault(l => nos.S(l, "Tipo") == "ligacao") is string[] lg ? nos.S(lg, "No") : "ponto de ligação", N = 1 });
            cap.NaoMedidos.Add("Curvas, reduções, descargas de fundo e ventosas (dependem do perfil da conduta em obra).");
            cap.NaoMedidos.Add("Comprimento dos ramais de ligação.");
        }

        // ------------------------------------------------------------------ gás
        static void Gas(Construtor b, string pasta, CriteriosMedicoes cm)
        {
            var f = Path.Combine(pasta, "Gas_calculo.csv");
            var t = TabelaCsv.Ler(f, 0); var r = TabelaCsv.Ler(f, 1);
            if (t == null || t.Linhas.Count == 0) return;
            var c = CriteriosGas.Carregar(pasta, out _, out _);
            var cap = b.Cap("Rede de distribuição de gás");
            cap.Notas.Add($"Vala de gás: largura de {N2(cm.LarguraValaTubos)} m e profundidade de 0,80 m (recobrimento mínimo 0,60 m).");
            var L = t.Linhas; var R = r?.Linhas ?? new();
            int i = 0;
            var a = b.Art("Abertura e fecho de vala para a rede de gás, com almofada e envolvimento em areia e fita sinalizadora amarela.", "m3", "calculado (troço a troço)");
            foreach (var l in L) { i++; a.Med.Add(new Linha { Local = $"Troço {i} DN{t.S(l, "DN")}", C = t.D(l, "L ("), L = cm.LarguraValaTubos, A = 0.80 }); }
            b.Grupo($"Fornecimento e montagem de tubagem em {c.Material}, soldada, incluindo acessórios e ensaios:");
            foreach (var g in L.Select((l, k) => (l, k)).GroupBy(x => (int)t.D(x.l, "DN")).OrderBy(g => g.Key))
            {
                a = b.Sub($"DN {g.Key}", "m", "calculado (troço a troço)");
                foreach (var (l, k) in g) a.Med.Add(new Linha { Local = $"Troço {k + 1}", C = t.D(l, "L (") });
            }
            if (R.Count > 0)
            {
                b.Grupo($"Ramais de ligação em {c.Material}:");
                foreach (var g in R.GroupBy(l => r.S(l, "Ramal DN")).OrderBy(g => g.Key))
                {
                    a = b.Sub($"DN {g.Key}", "m", "calculado (ramal a ramal)");
                    foreach (var l in g) a.Med.Add(new Linha { Local = r.S(l, "Fogo"), C = r.D(l, "Comprimento") });
                }
                a = b.Art("Fornecimento e montagem de válvula de corte de ramal em caixa Ø100, no limite do lote.", "un", "calculado (um por ramal)");
                foreach (var l in R) a.Med.Add(new Linha { Local = r.S(l, "Fogo"), N = 1 });
            }
            cap.NaoMedidos.Add("Válvulas de seccionamento da rede e extremidades (fim de linha), conforme exigências da distribuidora.");
        }

        // ------------------------------------------------------------------ eletricidade
        static void Eletricidade(Construtor b, string pasta, CriteriosMedicoes cm)
        {
            var f = Path.Combine(pasta, "Eletricidade_calculo.csv");
            var t = TabelaCsv.Ler(f, 0); var p = TabelaCsv.Ler(f, 1); var ar = TabelaCsv.Ler(f, 2);
            if (t == null || t.Linhas.Count == 0) return;
            var cap = b.Cap("Rede de distribuição de energia elétrica em baixa tensão");
            cap.Notas.Add("Cabos com acréscimo de 3 % (rede) e 5 % (ramais) para folgas de ligação e subida aos armários, como na memória descritiva.");
            var L = t.Linhas; var P = p?.Linhas ?? new(); var A = ar?.Linhas ?? new();
            var a = b.Art($"Abertura e fecho de vala para cabos ({N2(cm.LarguraValaCabos)} × {N2(cm.ProfundidadeValaCabos)} m), com areia, proteção mecânica e fita sinalizadora.", "m", "calculado (troço a troço)");
            foreach (var l in L) a.Med.Add(new Linha { Local = $"{t.S(l, "Troco")} ({t.S(l, "De")}–{t.S(l, "Para")})", C = t.D(l, "L (") });
            b.Grupo("Fornecimento e enfiamento de cabo de baixa tensão, enterrado em vala:");
            foreach (var g in L.GroupBy(l => t.S(l, "Cabo")).OrderBy(g => g.Key))
            {
                a = b.Sub($"Cabo {g.Key}", "m", "calculado (troço a troço, + 3 %)");
                foreach (var l in g) a.Med.Add(new Linha { Local = t.S(l, "Troco"), C = t.D(l, "L ("), N = 1.03 });
            }
            if (P.Count > 0)
            {
                foreach (var g in P.GroupBy(l => p.S(l, "Cabo")).OrderBy(g => g.Key))
                {
                    a = b.Art($"Fornecimento e enfiamento de cabo {g.Key} nos ramais de ligação às portinholas.", "m", "calculado (ramal a ramal, + 5 %)");
                    foreach (var l in g) a.Med.Add(new Linha { Local = p.S(l, "Portinhola"), C = p.D(l, "L ("), N = 1.05 });
                }
                a = b.Art("Fornecimento e montagem de portinhola P100 no muro de vedação, com fusíveis.", "un", "calculado (uma por lote)");
                foreach (var l in P) a.Med.Add(new Linha { Local = p.S(l, "Portinhola"), N = 1 });
            }
            if (A.Count > 0)
            {
                a = b.Art("Fornecimento e montagem de armário de distribuição, incluindo maciço, aparelhagem e ligações.", "un", "calculado");
                foreach (var l in A) a.Med.Add(new Linha { Local = ar.S(l, "Armario"), N = 1 });
            }
            cap.NaoMedidos.Add("Posto de transformação e rede de média tensão (projeto próprio, com o operador da rede de distribuição).");
            cap.NaoMedidos.Add("Travessias em tubo sob arruamentos.");
        }

        // ------------------------------------------------------------------ iluminação pública
        static void Iluminacao(Construtor b, string pasta, CriteriosMedicoes cm)
        {
            var f = Path.Combine(pasta, "Iluminacao_calculo.csv");
            var v = TabelaCsv.Ler(f, 0); var cir = TabelaCsv.Ler(f, 1); var par = TabelaCsv.Ler(f, 2);
            if (v == null || v.Linhas.Count == 0) return;
            var cap = b.Cap("Iluminação pública");
            string cabo = par?.Linhas.FirstOrDefault(l => par.S(l, "Parametro") == "Cabo") is string[] cl ? par.S(cl, "Valor") : "de iluminação pública";
            foreach (var g in v.Linhas.GroupBy(l => (v.D(l, "Altura"), v.D(l, "Potencia"))).OrderBy(g => g.Key))
            {
                var a = b.Art($"Fornecimento e montagem de coluna metálica de {N2(g.Key.Item1)} m com luminária LED de {g.Key.Item2:0} W, incluindo maciço de fundação, portinhola e ligações.", "un", "calculado (colunas por via)");
                foreach (var l in g) a.Med.Add(new Linha { Local = v.S(l, "Via"), N = v.D(l, "Colunas") });
            }
            if (cir != null && cir.Linhas.Count > 0)
            {
                var a = b.Art($"Fornecimento e enfiamento de cabo {cabo} em tubo PEAD Ø90, na vala da rede de baixa tensão.", "m", "calculado (troço a troço)");
                foreach (var l in cir.Linhas) a.Med.Add(new Linha { Local = $"{cir.S(l, "Troco")} (até {cir.S(l, "Ate")})", C = cir.D(l, "L (") });
            }
            var qip = b.Art("Fornecimento e montagem de quadro de iluminação pública (QIP), com contagem, proteções e relógio astronómico.", "un", "calculado (um por rede, como na memória)");
            qip.Med.Add(new Linha { Local = "Ponto de alimentação", N = 1 });
            cap.NaoMedidos.Add("Sistema de telegestão, quando exigido pelo município.");
        }

        // ------------------------------------------------------------------ ITUR
        static void Itur(Construtor b, string pasta, CriteriosMedicoes cm)
        {
            var f = Path.Combine(pasta, "ITUR_calculo.csv");
            var k = TabelaCsv.Ler(f, 0); var lg = TabelaCsv.Ler(f, 1); var tr = TabelaCsv.Ler(f, 2);
            if (k == null || k.Linhas.Count == 0) return;
            var cap = b.Cap("Infraestruturas de telecomunicações (ITUR)");
            Artigo a;
            if (tr != null && tr.Linhas.Count > 0)
            {
                a = b.Art($"Abertura e fecho de vala para tubagem de telecomunicações, com largura de {N2(cm.LarguraValaTubos)} m, almofada de areia e fita sinalizadora.", "m", "calculado (troço a troço)");
                foreach (var l in tr.Linhas) a.Med.Add(new Linha { Local = $"{tr.S(l, "Troco")} ({tr.S(l, "De")}–{tr.S(l, "Para")})", C = tr.D(l, "L (") });
                if (lg != null) foreach (var l in lg.Linhas) a.Med.Add(new Linha { Local = $"Ligação {lg.S(l, "Ligacao")}", C = lg.D(l, "L (") });
                a.Origem = "calculado (troços e ligações aos lotes)";
                b.Grupo("Fornecimento e assentamento de tubagem, por formação:");
                foreach (var g in tr.Linhas.GroupBy(l => tr.S(l, "Tubos")).OrderBy(g => g.Key))
                {
                    a = b.Sub(g.Key, "m", "calculado (troço a troço)");
                    foreach (var l in g) a.Med.Add(new Linha { Local = tr.S(l, "Troco"), C = tr.D(l, "L (") });
                }
            }
            b.Grupo("Construção de câmara de visita de telecomunicações, de acordo com o Manual ITUR:");
            foreach (var g in k.Linhas.GroupBy(l => k.S(l, "Tipo")).OrderBy(g => g.Key))
            {
                var l0 = g.First();
                a = b.Sub($"{g.Key} ({N2(k.D(l0, "Comprimento"))} × {N2(k.D(l0, "Largura"))} × {N2(k.D(l0, "Profundidade"))} m)", "un", "calculado");
                foreach (var l in g) a.Med.Add(new Linha { Local = k.S(l, "Camara"), N = 1 });
            }
            if (lg != null && lg.Linhas.Count > 0)
            {
                b.Grupo("Tubagem de ligação dos lotes, até ao limite do lote:");
                foreach (var g in lg.Linhas.GroupBy(l => lg.S(l, "Tubos")).OrderBy(g => g.Key))
                {
                    a = b.Sub(g.Key, "m", "calculado (ligação a ligação)");
                    foreach (var l in g) a.Med.Add(new Linha { Local = lg.S(l, "Ligacao"), C = lg.D(l, "L (") });
                }
            }
        }

        // ------------------------------------------------------------------ RSU e paisagismo
        static void Rsu(Construtor b, string pasta)
        {
            var t = TabelaCsv.Ler(Path.Combine(pasta, "RSU_calculo.csv"), 0);
            if (t == null || t.Linhas.Count == 0) return;
            b.Cap("Resíduos urbanos – equipamentos de deposição");
            foreach (var l in t.Linhas.Where(l => t.D(l, "Numero") > 0))
            {
                var a = b.Art($"Fornecimento e colocação de {t.S(l, "Contentor")} de {t.S(l, "Capacidade")} l para {t.S(l, "Fracao").ToLowerInvariant()}.", "un", "calculado (dimensionamento por fração)");
                a.Med.Add(new Linha { Local = t.S(l, "Fracao"), N = t.D(l, "Numero") });
            }
        }

        static void Paisagismo(Construtor b, string pasta)
        {
            var f = Path.Combine(pasta, "Paisagismo_calculo.csv");
            var q = TabelaCsv.Ler(f, 0);
            if (q == null || q.Linhas.Count == 0) return;
            var cap = b.Cap("Espaços verdes e rega");
            bool Area(string[] l) => q.S(l, "Unidade").StartsWith("m2", StringComparison.OrdinalIgnoreCase) || q.S(l, "Unidade").StartsWith("m²");
            var areas = q.Linhas.Where(Area).ToList();
            b.Grupo("Fornecimento e plantação, incluindo abertura de cova, terra vegetal, fertilização, tutoragem (árvores) e rega de instalação:");
            foreach (var l in q.Linhas.Where(l => !Area(l)))
            {
                var a = b.Sub($"{q.S(l, "Especie")} – {q.S(l, "Dimensao")} ({q.S(l, "Codigo")})", q.S(l, "Unidade"), "calculado (plano de plantação)");
                a.Med.Add(new Linha { Local = q.S(l, "Local"), N = q.D(l, "Quantidade") });
            }
            foreach (var l in areas)
            {
                var ap = b.Art($"Preparação do terreno e sementeira de {q.S(l, "Especie")} ({q.S(l, "Dimensao")}), incluindo mobilização, terra vegetal, fertilização e primeiro corte.", "m2", "calculado (plano de plantação)");
                ap.Med.Add(new Linha { Local = q.S(l, "Local"), Valor = q.D(l, "Quantidade") });
            }
            var zonas = TabelaCsv.Ler(f, 1);
            if (zonas != null && zonas.Linhas.Count > 0)
            {
                var a = b.Art("Fornecimento e instalação de tubo gotejador em PE, com emissores autocompensantes, incluindo ligações.", "m", "calculado (hidrozonas)");
                foreach (var l in zonas.Linhas.Where(l => zonas.D(l, "Linhas") > 0)) a.Med.Add(new Linha { Local = zonas.S(l, "Hidrozona"), C = zonas.D(l, "Linhas") });
                if (a.Med.Count == 0) cap.Artigos.Remove(a);
            }
            cap.NaoMedidos.Add("Rede de rega principal (tubagem PEAD, electroválvulas, caixa de rega e programador).");
            if (areas.Count == 0) cap.NaoMedidos.Add("Mobilização do solo, terra vegetal e sementeira de prados.");
        }

        // ================================================================== Excel (OpenXML mínimo, sem dependências)
        static class Xlsx
        {
            static string X(string s) => SecurityElement.Escape(s ?? "");
            static string Num(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "0" : v.ToString("0.######", CultureInfo.InvariantCulture);
            static string Col(int c) { var s = ""; while (c > 0) { int m = (c - 1) % 26; s = (char)('A' + m) + s; c = (c - 1) / 26; } return s; }

            class Folha
            {
                public string Nome; public readonly StringBuilder Linhas = new(); public int R; public double[] Larguras; public List<string> Uniao = new();
                public void Linha(params (object v, int estilo)[] cel)
                {
                    R++;
                    Linhas.Append($"<row r=\"{R}\">");
                    for (int i = 0; i < cel.Length; i++)
                    {
                        var (v, st) = cel[i]; string r = $"{Col(i + 1)}{R}";
                        switch (v)
                        {
                            case null: if (st > 0) Linhas.Append($"<c r=\"{r}\" s=\"{st}\"/>"); break;
                            case double d: Linhas.Append($"<c r=\"{r}\" s=\"{st}\"><v>{Num(d)}</v></c>"); break;
                            case int n: Linhas.Append($"<c r=\"{r}\" s=\"{st}\"><v>{n}</v></c>"); break;
                            case Formula fo: Linhas.Append($"<c r=\"{r}\" s=\"{st}\"><f>{X(fo.F)}</f></c>"); break;
                            default: Linhas.Append($"<c r=\"{r}\" s=\"{st}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{X(v.ToString())}</t></is></c>"); break;
                        }
                    }
                    Linhas.Append("</row>");
                }
                public void Vazia() { R++; }
            }
            record Formula(string F);
            static (object, int) C(object v, int s = 0) => (v, s);
            static (object, int) F(string f, int s) => (new Formula(f), s);

            // estilos: 0 normal, 1 negrito, 2 número 0,00, 3 título, 4 cabeçalho de quadro, 5 texto com quebra, 6 número 0,00 negrito, 7 moeda, 8 moeda negrito, 9 cinzento itálico, 10 capítulo
            const string Estilos = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                "<numFmts count=\"2\"><numFmt numFmtId=\"164\" formatCode=\"#,##0.00\"/><numFmt numFmtId=\"165\" formatCode=\"#,##0.00 &quot;€&quot;\"/></numFmts>" +
                "<fonts count=\"5\"><font><sz val=\"10\"/><name val=\"Arial\"/></font><font><b/><sz val=\"10\"/><name val=\"Arial\"/></font>" +
                "<font><b/><sz val=\"13\"/><name val=\"Arial\"/></font><font><i/><sz val=\"9\"/><color rgb=\"FF666666\"/><name val=\"Arial\"/></font>" +
                "<font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Arial\"/></font></fonts>" +
                "<fills count=\"4\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
                "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF1F4E79\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
                "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDDEBF7\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
                "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border>" +
                "<border><left style=\"thin\"><color rgb=\"FFBFBFBF\"/></left><right style=\"thin\"><color rgb=\"FFBFBFBF\"/></right><top style=\"thin\"><color rgb=\"FFBFBFBF\"/></top><bottom style=\"thin\"><color rgb=\"FFBFBFBF\"/></bottom><diagonal/></border></borders>" +
                "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                "<cellXfs count=\"11\">" +
                "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
                "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyBorder=\"1\"/>" +
                "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
                "<xf numFmtId=\"0\" fontId=\"4\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\" wrapText=\"1\"/></xf>" +
                "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" +
                "<xf numFmtId=\"164\" fontId=\"1\" fillId=\"3\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"/>" +
                "<xf numFmtId=\"165\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyBorder=\"1\"/>" +
                "<xf numFmtId=\"165\" fontId=\"1\" fillId=\"3\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"/>" +
                "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" +
                "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"3\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" +
                "</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

            public static void Gravar(string caminho, List<Capitulo> caps, DadosMemoria m, CriteriosMedicoes cm)
            {
                var med = new Folha { Nome = "Medições", Larguras = new[] { 12.0, 58, 8, 11, 11, 11, 13, 22 } };
                var mapa = new Folha { Nome = "Mapa de quantidades", Larguras = new[] { 10.0, 70, 7, 13, 13, 15 } };
                var res = new Folha { Nome = "Resumo", Larguras = new[] { 8.0, 60, 18 } };
                var notas = new Folha { Nome = "Notas e não medido", Larguras = new[] { 110.0 } };
                string obra = string.Join(" – ", new[] { m?.Obra, m?.Morada, m?.Concelho }.Where(s => !string.IsNullOrWhiteSpace(s)));

                // ---------- Medições (fonte das quantidades)
                med.Linha(C("MEDIÇÕES", 3)); med.Linha(C(obra, 9)); med.Vazia();
                med.Linha(C("Art.", 4), C("Designação / local", 4), C("N.º", 4), C("Comp. (m)", 4), C("Larg. (m)", 4), C("Alt. (m)", 4), C("Parcial", 4), C("Origem", 4));
                var celTotal = new Dictionary<Artigo, string>();
                foreach (var cap in caps)
                {
                    med.Linha(C(cap.Num, 10), C(cap.Titulo.ToUpperInvariant(), 10), C(null, 10), C(null, 10), C(null, 10), C(null, 10), C(null, 10), C(null, 10));
                    foreach (var a in cap.Artigos.Where(a => a.Un != ""))
                    {
                        med.Linha(C(a.Num, 1), C(a.Texto, 5), C(null), C(null), C(null), C(null), C(null), C(a.Origem, 9));
                        int r0 = med.R + 1;
                        foreach (var l in a.Med)
                            if (l.Valor is double v) med.Linha(C(""), C(l.Local, 5), C(null, 2), C(null, 2), C(null, 2), C(null, 2), C(v, 2));
                            else med.Linha(C(""), C(l.Local, 5), C(l.N ?? (object)null, 2), C(l.C ?? (object)null, 2), C(l.L ?? (object)null, 2), C(l.A ?? (object)null, 2),
                                           F($"PRODUCT(C{med.R + 1}:F{med.R + 1})", 2));
                        int r1 = med.R;
                        med.Linha(C(""), C($"Total do artigo {a.Num} ({a.Un})", 1), C(null), C(null), C(null), C(null), F(r1 >= r0 ? $"SUM(G{r0}:G{r1})" : "0", 6));
                        celTotal[a] = $"'{med.Nome}'!G{med.R}";
                        med.Vazia();
                    }
                }

                // ---------- Mapa de quantidades (quantidades = totais das medições; preços em branco)
                mapa.Linha(C("MAPA DE QUANTIDADES DE TRABALHOS", 3)); mapa.Linha(C(obra, 9)); mapa.Vazia();
                mapa.Linha(C("Art.", 4), C("Designação dos trabalhos", 4), C("Un.", 4), C("Quantidade", 4), C("Preço unitário", 4), C("Total", 4));
                var celCap = new List<(Capitulo cap, string cel)>();
                foreach (var cap in caps)
                {
                    mapa.Linha(C(cap.Num, 10), C(cap.Titulo.ToUpperInvariant(), 10), C(null, 10), C(null, 10), C(null, 10), C(null, 10));
                    int r0 = mapa.R + 1;
                    foreach (var a in cap.Artigos)
                    {
                        if (a.Un == "") { mapa.Linha(C(a.Num, 1), C(a.Texto, 5)); continue; }
                        int r = mapa.R + 1;
                        mapa.Linha(C(a.Num), C(a.Texto, 5), C(a.Un), F($"ROUND({celTotal[a]},2)", 2), C(null, 7), F($"IF(E{r}=\"\",\"\",ROUND(D{r}*E{r},2))", 7));
                    }
                    int r1 = mapa.R;
                    mapa.Linha(C(""), C($"Total do capítulo {cap.Num}", 1), C(null), C(null), C(null), F(r1 >= r0 ? $"SUM(F{r0}:F{r1})" : "0", 8));
                    celCap.Add((cap, $"'{mapa.Nome}'!F{mapa.R}"));
                    mapa.Vazia();
                }

                // ---------- Resumo
                res.Linha(C("RESUMO DO MAPA DE QUANTIDADES", 3)); res.Linha(C(obra, 9)); res.Vazia();
                res.Linha(C("Cap.", 4), C("Capítulo", 4), C("Total", 4));
                int q0 = res.R + 1;
                foreach (var (cap, cel) in celCap) res.Linha(C(cap.Num), C(cap.Titulo, 5), F(cel, 7));
                res.Linha(C(""), C("TOTAL (sem IVA)", 1), F($"SUM(C{q0}:C{res.R})", 8));
                res.Vazia();
                res.Linha(C("Os preços unitários ficam em branco: preenche-os na folha \"Mapa de quantidades\" e os totais calculam-se sozinhos.", 9));

                // ---------- Notas e não medido
                notas.Linha(C("CRITÉRIOS DE MEDIÇÃO", 3));
                foreach (var s in new[]
                {
                    "As quantidades foram geradas automaticamente pelo C3DTools a partir dos resultados de cálculo de cada especialidade; cada uma tem a sua medição linha a linha na folha \"Medições\".",
                    "As medições foram efetuadas em projeção horizontal.",
                    cm.NotaEmpolamento,
                    "As eventuais referências a marcas ou modelos entendem-se associadas ao termo \"ou equivalente\".",
                    "As valas das redes de gás, energia elétrica, iluminação pública e telecomunicações estão medidas em separado, por especialidade; se o caderno de encargos previr vala comum, deve deduzir-se a sobreposição.",
                    "Os artigos incluem o fornecimento, transporte, colocação e ensaios dos materiais, e todos os trabalhos acessórios necessários à sua boa execução, de acordo com as peças desenhadas e as condições técnicas.",
                }) notas.Linha(C("• " + s, 5));
                foreach (var cap in caps.Where(c => c.Notas.Count > 0))
                {
                    notas.Vazia(); notas.Linha(C($"{cap.Num}. {cap.Titulo}", 1));
                    foreach (var s in cap.Notas) notas.Linha(C("• " + s, 5));
                }
                notas.Vazia(); notas.Linha(C("TRABALHOS NÃO MEDIDOS AUTOMATICAMENTE (a acrescentar pelo projetista)", 3));
                foreach (var cap in caps.Where(c => c.NaoMedidos.Count > 0))
                {
                    notas.Vazia(); notas.Linha(C($"{cap.Num}. {cap.Titulo}", 1));
                    foreach (var s in cap.NaoMedidos) notas.Linha(C("• " + s, 5));
                }
                notas.Vazia(); notas.Linha(C("Também não incluídos: estaleiro, plano de segurança e saúde, plano de prevenção e gestão de resíduos, telas finais e ensaios de receção global.", 5));

                Escrever(caminho, new[] { res, mapa, med, notas });
            }

            static void Escrever(string caminho, Folha[] folhas)
            {
                var tmp = caminho + ".tmp";
                if (File.Exists(tmp)) File.Delete(tmp);
                using (var z = ZipFile.Open(tmp, ZipArchiveMode.Create))
                {
                    void E(string nome, string txt) { using var w = new StreamWriter(z.CreateEntry(nome, CompressionLevel.Optimal).Open(), new UTF8Encoding(false)); w.Write(txt); }
                    const string H = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
                    E("[Content_Types].xml", H + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                      "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                      "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                      "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                      string.Concat(folhas.Select((f, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) +
                      "</Types>");
                    E("_rels/.rels", H + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                    E("xl/workbook.xml", H + "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>" +
                      string.Concat(folhas.Select((f, i) => $"<sheet name=\"{X(f.Nome)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets><calcPr calcId=\"191029\" fullCalcOnLoad=\"1\"/></workbook>");
                    E("xl/_rels/workbook.xml.rels", H + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                      string.Concat(folhas.Select((f, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>")) +
                      $"<Relationship Id=\"rId{folhas.Length + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
                    E("xl/styles.xml", Estilos);
                    for (int i = 0; i < folhas.Length; i++)
                    {
                        var f = folhas[i];
                        var cols = string.Concat(f.Larguras.Select((w, k) => $"<col min=\"{k + 1}\" max=\"{k + 1}\" width=\"{Num(w)}\" customWidth=\"1\"/>"));
                        E($"xl/worksheets/sheet{i + 1}.xml", H + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                          "<sheetPr><pageSetUpPr fitToPage=\"1\"/></sheetPr><sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"4\" topLeftCell=\"A5\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>" +
                          $"<cols>{cols}</cols><sheetData>{f.Linhas}</sheetData>" +
                          "<pageMargins left=\"0.6\" right=\"0.4\" top=\"0.6\" bottom=\"0.6\" header=\"0.3\" footer=\"0.3\"/><pageSetup paperSize=\"9\" orientation=\"portrait\" fitToWidth=\"1\" fitToHeight=\"0\"/></worksheet>");
                    }
                }
                if (File.Exists(caminho)) File.Delete(caminho);
                File.Move(tmp, caminho);
            }
        }
    }
}
