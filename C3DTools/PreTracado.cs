using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using P = C3DTools.Geom2D.P;
using Ent = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace C3DTools
{
    /// <summary>Regras do pré-traçado (C3DTools_pretracado.json; separador "Pré-traçado" dos Dados do projeto).</summary>
    public class CriteriosPreTracado
    {
        public const string NomeFicheiro = "C3DTools_pretracado.json";

        [Category("0. Planta de arquitetura"), DisplayName("Layer dos lotes"), Description("Layer com os lotes em polilinhas fechadas. No Civil 3D o comando pergunta (seleciona um lote); no LT escolhe-se na janela.")]
        public string CamadaLotes { get; set; } = "LOTES";
        [Category("0. Planta de arquitetura"), DisplayName("Layers sem lotes (opcional)"), Description("Limite da operação, zonas verdes, cedências, separadas por vírgulas: o espaço entre elas e os lotes também pode ser rua (ruas com lotes de um só lado).")]
        public string CamadasObstaculos { get; set; } = "";
        [Category("0. Planta de arquitetura"), DisplayName("Deduzir os arruamentos dos lotes"), Description("Sem eixos em EIXO_ESTRADA (ou só com os de um pré-traçado anterior), traça os eixos a meio do espaço entre frentes de lotes.")]
        public bool DeduzirArruamentos { get; set; } = true;
        [Category("0. Planta de arquitetura"), DisplayName("Largura mínima entre frentes de lotes (m)"), Description("Abaixo disto é caminho pedonal ou logradouro, não arruamento.")]
        public double LarguraMinRua { get; set; } = 6.0;
        [Category("0. Planta de arquitetura"), DisplayName("Largura máxima entre frentes de lotes (m)"), Description("Acima disto é praça, zona verde ou estacionamento: não se traça eixo.")]
        public double LarguraMaxRua { get; set; } = 30.0;

        [Category("1. Posição das redes no passeio"), DisplayName("Água: distância ao lancil (m)"), Description("Convenção do C3DTools; a Póvoa de Varzim refere a conduta a 0,80 m dos limites de propriedade.")]
        public double AguaDoLancil { get; set; } = 0.50;
        [Category("1. Posição das redes no passeio"), DisplayName("BT: distância ao lancil (m)")] public double BtDoLancil { get; set; } = 0.30;
        [Category("1. Posição das redes no passeio"), DisplayName("Gás: distância ao limite de propriedade (m)")] public double GasDoLimite { get; set; } = 0.80;
        [Category("1. Posição das redes no passeio"), DisplayName("ITUR: distância ao limite de propriedade (m)")] public double IturDoLimite { get; set; } = 0.35;
        [Category("1. Posição das redes no passeio"), DisplayName("Pluvial: afastamento ao eixo (m)"), Description("Convenção do C3DTools (o coletor doméstico vai no eixo); limitado a meia faixa − 0,75 m.")]
        public double PluvialDoEixo { get; set; } = 1.80;

        [Category("2. Afastamentos mínimos a verificar"), DisplayName("Gás a água e cabos (m)"), Description("Portaria n.º 386/94 (art. 25.º, citado no projeto de Grândola) – a confirmar.")] public double AfastGasAguaCabos { get; set; } = 0.20;
        [Category("2. Afastamentos mínimos a verificar"), DisplayName("ITUR em paralelo com outras redes (m)"), Description("Caderno de encargos da Póvoa de Varzim.")] public double AfastItur { get; set; } = 0.40;

        [Category("1. Posição das redes no passeio"), DisplayName("Redes nos dois passeios só nas ruas de acesso"), Description("Sim: nas ruas que derivam de outras, uma só linha de cada rede, no lado com mais lotes, e os ramais atravessam a via (prática corrente em ruas estreitas). Não: redes em todos os lados com lotes.")]
        public bool DoisLadosSoNaRaiz { get; set; } = true;
        [Category("3. Equipamentos"), DisplayName("Marco de incêndio: distância máxima a cada entrada (m)"), Description("Póvoa de Varzim (≤ 30 m das entradas, com referência ao RT-SCIE). 0 = não aplicar.")]
        public double MarcoDistEntrada { get; set; } = 30;
        [Category("3. Equipamentos"), DisplayName("Marco de incêndio: espaçamento máximo (m)"), Description("Alcochete usa 60 m entre hidrantes. 0 = não aplicar.")]
        public double MarcoEspacamento { get; set; } = 0;
        [Category("3. Equipamentos"), DisplayName("Entrada: recuo para dentro do lote (m)")] public double RecuoEntrada { get; set; } = 0.50;

        [Category("4. Cotas"), DisplayName("Ramal: inclinação mínima (m/m)"), Description("Ramais domiciliários com pelo menos 1 % (Barcelos; 2 a 4 % recomendado).")] public double RamalInclinacao { get; set; } = 0.02;
        [Category("4. Cotas"), DisplayName("Ramal: profundidade à saída do lote (m)")] public double RamalProfSaida { get; set; } = 0.80;
        [Category("4. Cotas"), DisplayName("Tolerância da verificação de gravidade (m)")] public double ToleranciaGravidade { get; set; } = 0.10;
        [Category("4. Cotas"), DisplayName("Folga das redes no início dos eixos filhos (m)"), Description("Os comandos de cálculo ligam eixos com tolerância de 3 m: as redes começam a mais de 4 m.")]
        public double FolgaInicio { get; set; } = 4.0;

        public void Gravar(string caminho) => Json<CriteriosPreTracado>.Gravar(this, caminho);
        public static CriteriosPreTracado Carregar(string pasta, out string caminho, out bool criado) => Json<CriteriosPreTracado>.Carregar(pasta, NomeFicheiro, out caminho, out criado);
    }

    /// <summary>
    /// Pré-traçado: a partir dos eixos dos arruamentos novos (ou, sem eles, das vias existentes onde os lotes têm frente),
    /// dos lotes, dos edifícios, dos lancis e das cotas, propõe o traçado de todas as redes e as entradas e marcos, nas
    /// layers que os comandos de cálculo leem. A largura do passeio é medida (lancil e frente dos lotes) por rua e lado.
    /// Cada decisão fica no relatório com a regra e a fonte. Nunca altera trabalho do projetista: só escreve em layers
    /// vazias (ou com objetos de um pré-traçado anterior sem alterações); de resto escreve em PRE_&lt;layer&gt;.
    /// </summary>
    public static class PreTracado
    {
        public const string Relatorio = "PreTracado_relatorio.txt", Dxf = "PreTracado.dxf", Registo = "PreTracado_objetos.json";

        public class Resultado
        {
            public readonly Dictionary<string, List<List<P>>> Linhas = new();
            public readonly Dictionary<string, List<P>> Pontos = new();
            public readonly List<string> Regras = new(), Avisos = new(), Lido = new();
            public void L(string lay, List<P> pl) { if (pl.Count < 2) return; if (!Linhas.TryGetValue(lay, out var l)) Linhas[lay] = l = new(); l.Add(pl); }
            public void Pt(string lay, P p) { if (!Pontos.TryGetValue(lay, out var l)) Pontos[lay] = l = new(); l.Add(p); }
        }

        class Eixo
        {
            public List<P> Pl; public double Comp; public int Pai = -1; public bool FimSobreOutro, Existente; public string Nome;
            public readonly Dictionary<int, double> Lancil = new(), Limite = new();       // por lado (+1/−1): distância medida ao eixo
            public readonly HashSet<int> Lados = new();
            public double SMin = double.MaxValue, SMax = double.MinValue;                   // vias existentes: troço com frentes de lotes
        }
        class Lote
        {
            public string Nome; public List<P> Poli; public P Centro; public int Eixo = -1, Lado; public P FA, FB; public double Dist;   // frente (FA–FB)
        }

        static string N(double v, int d = 2) => v.ToString("N" + d, CultureInfo.GetCultureInfo("pt-PT"));
        static double Mediana(IEnumerable<double> v) { var l = v.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList(); return l.Count == 0 ? double.NaN : l[l.Count / 2]; }

        [CommandMethod("C3DPRETRACADO")]
        public static void Comando()
        {
            var doc = Application.DocumentManager.MdiActiveDocument; var ed = doc.Editor; var db = doc.Database;
            void Log(string m) => ed.WriteMessage("\n" + m);
            try
            {
                // no Civil 3D: desenho por gravar → as regras e o relatório iriam para outra pasta (ex.: Ambiente de trabalho)
                object titulado = Application.GetSystemVariable("DWGTITLED");
                bool interativo = titulado != null;                 // no LT (sem linha de comandos) devolve null: usa o que está gravado nas regras
                if (interativo && Convert.ToInt32(titulado) == 0)
                { Log("AVISO: grava primeiro o desenho na pasta do projeto - o pré-traçado guarda lá as regras, a layer dos lotes e o relatório."); return; }
                var pasta = Esgotos.PastaDoDesenho(doc);
                var c = CriteriosPreTracado.Carregar(pasta, out var cfg, out var criado);
                Log(criado ? $"Criado ficheiro de regras do pré-traçado: {cfg}" : $"Regras do pré-traçado: {cfg}");
                var pt = CriteriosViaria.Carregar(pasta, out _, out _).PerfilTipo;
                var ce = CriteriosEsgotos.Carregar(pasta, out _, out _);
                var mem = DadosMemoria.Carregar(pasta, null, out _, out _);
                Resultado r;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    // ---- lotes: a layer pergunta-se (Civil 3D) ou vem das regras (LT / Enter)
                    if (interativo)
                    {
                        var peo = new PromptEntityOptions($"\nSeleciona um lote da planta (polilinha fechada) <Enter = layer \"{c.CamadaLotes}\">: ") { AllowNone = true };
                        var res = ed.GetEntity(peo);
                        if (res.Status == PromptStatus.Cancel) { Log("Cancelado."); return; }
                        if (res.Status == PromptStatus.OK)
                        {
                            var sel = (Ent)tr.GetObject(res.ObjectId, OpenMode.ForRead);
                            if (sel is BlockReference) { Log("AVISO: selecionaste um bloco ou xref - os lotes têm de estar no desenho (explode o bloco ou faz BIND/EXPLODE do xref) em polilinhas fechadas."); return; }
                            c.CamadaLotes = sel.Layer;
                        }
                    }
                    var lotes = Lotes(db, tr, c.CamadaLotes, out var inventario, out int deLinhas);
                    Log($"Lotes: {lotes.Count} na layer \"{c.CamadaLotes}\"" + (deLinhas > 0 ? $" ({deLinhas} formados por linhas soltas: confirma-os no relatório e na proposta)." : "."));
                    if (lotes.Count < 2)
                    { Log($"AVISO: a layer \"{c.CamadaLotes}\" não tem lotes fechados ({inventario}). Os lotes podem estar em polilinhas ou em linhas soltas, mas os contornos têm de fechar (folgas até 0,5 m são fechadas automaticamente); senão escolhe outra layer."); return; }

                    var existentes = Polilinhas(db, tr, l => l.StartsWith("RUIDO_VIA", StringComparison.OrdinalIgnoreCase) || l.Equals("EIXO_VIA_EXISTENTE", StringComparison.OrdinalIgnoreCase));
                    var eixos = Polilinhas(db, tr, l => l.Equals("EIXO_ESTRADA", StringComparison.OrdinalIgnoreCase));
                    // eixos só de um pré-traçado anterior, sem alterações → voltam a deduzir-se; eixos do projetista → usam-se
                    var anteriores = new HashSet<string>();
                    try { var fr = Path.Combine(pasta, Registo); if (File.Exists(fr)) foreach (var a in JsonSerializer.Deserialize<List<Assinatura>>(File.ReadAllText(fr)) ?? new()) if (a.Layer == "EIXO_ESTRADA") anteriores.Add(a.Geo); } catch { }
                    bool soProposta = eixos.Count > 0 && eixos.All(p => anteriores.Contains(Geo(p)));
                    var eixosAnteriores = soProposta ? eixos.ToList() : new List<List<P>>();
                    Arruamentos.Saida ded = null;
                    if (c.DeduzirArruamentos && (eixos.Count == 0 || soProposta))
                    {
                        if (interativo)
                        {
                            var po = new PromptEntityOptions($"\nSeleciona o limite da operação ou uma zona sem lotes (zona verde, cedência) <Enter = {(string.IsNullOrWhiteSpace(c.CamadasObstaculos) ? "nenhuma" : c.CamadasObstaculos)}>: ") { AllowNone = true };
                            var ro = ed.GetEntity(po);
                            if (ro.Status == PromptStatus.Cancel) { Log("Cancelado."); return; }
                            if (ro.Status == PromptStatus.OK)
                            {
                                var lay = ((Ent)tr.GetObject(ro.ObjectId, OpenMode.ForRead)).Layer;
                                if (!lay.Equals(c.CamadaLotes, StringComparison.OrdinalIgnoreCase)) c.CamadasObstaculos = lay;
                            }
                        }
                        var nomesObst = c.CamadasObstaculos.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        var obst = nomesObst.Count == 0 ? new List<List<P>>() : Polilinhas(db, tr, l => nomesObst.Contains(l));
                        P? lig = null;
                        if (interativo && existentes.Count == 0)
                        {
                            var pp = new PromptPointOptions("\nClica no ponto onde a rede liga à via existente <Enter = escolher automaticamente>: ") { AllowNone = true };
                            var rp = ed.GetPoint(pp);
                            if (rp.Status == PromptStatus.Cancel) { Log("Cancelado."); return; }
                            if (rp.Status == PromptStatus.OK) { var w = rp.Value.TransformBy(ed.CurrentUserCoordinateSystem); lig = new P(w.X, w.Y); }
                        }
                        ded = Arruamentos.Deduzir(lotes.Select(l => l.Item2).ToList(), obst, existentes, lig, c.LarguraMinRua, c.LarguraMaxRua, pt.LarguraFaixa / 2 + Math.Max(pt.PasseioEsquerdo, pt.PasseioDireito));
                        foreach (var s in ded.Lido) Log(s);
                        eixos = ded.Eixos;
                        if (eixos.Count == 0 && existentes.Count == 0)
                        { foreach (var s in ded.Avisos) Log("AVISO: " + s); c.Gravar(cfg); return; }
                    }
                    else if (eixos.Count > 0) Log($"{eixos.Count} eixo(s) teus em EIXO_ESTRADA: usados tal como estão (para os deduzir dos lotes, apaga-os ou muda a layer).");
                    c.Gravar(cfg);
                    if (eixos.Count == 0 && existentes.Count == 0)
                    { Log("AVISO: sem eixos de arruamentos novos (EIXO_ESTRADA) nem eixos de vias existentes (RUIDO_VIA_* ou EIXO_VIA_EXISTENTE) - desenha-os e volta a correr."); return; }
                    var edificios = Polilinhas(db, tr, l => l.Equals("IMPLANTACAO", StringComparison.OrdinalIgnoreCase) || l.Equals("EDIFICIO", StringComparison.OrdinalIgnoreCase)).Where(p => p.Count >= 3).ToList();
                    var lancis = Polilinhas(db, tr, l => l.Equals("LANCIL", StringComparison.OrdinalIgnoreCase));
                    var civ = CivilApplication.ActiveDocument;
                    var tn = Esgotos.ProcurarSuperficie(civ, tr, "TN"); var pav = Esgotos.ProcurarSuperficie(civ, tr, "Pavimento");
                    if (tn == null) Log("AVISO: sem superfície 'TN' - corre primeiro o Terreno e eixos (C3DBASE); as verificações de cotas ficam por fazer.");
                    double Z(P p) { double z = Esgotos.Cota(pav, p.X, p.Y, double.NaN); if (double.IsNaN(z) || z == 0) z = Esgotos.Cota(tn, p.X, p.Y, double.NaN); return z == 0 ? double.NaN : z; }
                    List<LoteQuadro> manuais = null;
                    if (File.Exists(Path.Combine(pasta, CriteriosRuido.NomeFicheiro))) try { manuais = CriteriosRuido.Carregar(pasta, out _, out _).Lotes; } catch { }
                    var quadro = QuadroSinotico.DoProjeto(pasta, manuais, null);
                    r = Calcular(eixos, existentes, lotes, edificios, lancis, Z, pav != null, pt, ce, c, quadro, mem?.Uso ?? "");
                    if (ded != null)
                    {
                        r.Lido.InsertRange(0, ded.Lido); r.Regras.InsertRange(0, ded.Regras); r.Avisos.InsertRange(0, ded.Avisos);
                        foreach (var e in ded.Eixos) r.L("EIXO_ESTRADA", e);
                    }
                    var novas = Escrever(db, tr, r, Log, Path.Combine(pasta, Registo));
                    // proposta anterior que ficou no desenho (a nova dedução não deu eixos): continua a ser reconhecida como do pré-traçado
                    if (!r.Linhas.ContainsKey("EIXO_ESTRADA")) novas.AddRange(eixosAnteriores.Select(p => new Assinatura("EIXO_ESTRADA", Geo(p))));
                    tr.Commit();
                    File.WriteAllText(Path.Combine(pasta, Registo), JsonSerializer.Serialize(novas));
                }
                GravarDxf(Path.Combine(pasta, Dxf), r);
                var rel = new StringBuilder();
                rel.AppendLine("PRÉ-TRAÇADO C3DTools – " + DateTime.Now.ToString("dd-MM-yyyy HH:mm"));
                rel.AppendLine("\n== O que foi lido"); foreach (var s in r.Lido) rel.AppendLine("- " + s);
                rel.AppendLine("\n== Regras aplicadas (regra | fonte)"); foreach (var s in r.Regras) rel.AppendLine("- " + s);
                rel.AppendLine("\n== Verificações e avisos"); foreach (var s in r.Avisos.DefaultIfEmpty("Sem avisos.")) rel.AppendLine("- " + s);
                rel.AppendLine("\n== Próximos passos\n- Revê os eixos e os pontos propostos (podes movê-los ou apagá-los).\n- Corre Atualizar tudo: os comandos de cálculo colocam câmaras, válvulas, PT, armários, colunas e câmaras ITUR com as suas regras." +
                               "\n- No AutoCAD LT usa o desenho <nome>_PreTracado.dwg (o PreTracado.dxf tem só a proposta, em polilinhas R12).");
                File.WriteAllText(Path.Combine(pasta, Relatorio), rel.ToString(), new UTF8Encoding(true));
                foreach (var s in r.Avisos) Log("AVISO: " + s);
                Log($"Pré-traçado concluído: {r.Linhas.Sum(k => k.Value.Count)} eixos e {r.Pontos.Sum(k => k.Value.Count)} pontos. Relatório: {Path.Combine(pasta, Relatorio)}; proposta isolada: {Path.Combine(pasta, Dxf)}\n");
            }
            catch (System.Exception ex) { Log($"ERRO C3DPRETRACADO: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
        }

        // =============================================================== cálculo (independente do desenho)
        public static Resultado Calcular(List<List<P>> eixosPl, List<List<P>> existentesPl, List<(string nome, List<P> poli)> lotesIn, List<List<P>> edificios,
                                         List<List<P>> lancis, Func<P, double> Z, bool temRasante, PerfilTipo pt, CriteriosEsgotos ce, CriteriosPreTracado c,
                                         List<LoteQuadro> quadro, string usoGeral)
        {
            var r = new Resultado();
            double hf = pt.LarguraFaixa / 2, pasNom = Math.Max(pt.PasseioEsquerdo, pt.PasseioDireito);
            bool soExistentes = eixosPl.Count == 0;
            var E = new List<Eixo>();
            foreach (var pl in eixosPl) E.Add(new Eixo { Pl = Geom2D.Limpar(pl), Nome = $"Arruamento {E.Count + 1}" });
            if (soExistentes) foreach (var pl in existentesPl) E.Add(new Eixo { Pl = Geom2D.Limpar(pl), Existente = true, Nome = $"Via existente {E.Count + 1}" });
            foreach (var e in E) e.Comp = Geom2D.Comprimento(e.Pl);
            r.Lido.Add(soExistentes
                ? $"Sem arruamentos novos: {E.Count} via(s) existente(s) (RUIDO_VIA_*/EIXO_VIA_EXISTENTE) - redes no passeio do lado dos lotes, sem coletores novos (os ramais ligam aos coletores públicos)."
                : $"{E.Count} eixo(s) de arruamento novo (EIXO_ESTRADA), {N(E.Sum(e => e.Comp), 1)} m; perfil tipo nominal: faixa {N(pt.LarguraFaixa)} m, passeios {N(pt.PasseioEsquerdo)} + {N(pt.PasseioDireito)} m.");
            r.Lido.Add($"{lotesIn.Count} lote(s) (LOTES), {edificios.Count} edifício(s) (IMPLANTACAO/EDIFICIO), {lancis.Count} lancil(is) (LANCIL); quadro de lotes com {quadro.Count} lote(s).");
            r.Lido.Add(temRasante ? "Cotas: rasante (superfície Pavimento) nos arruamentos e terreno (TN) fora deles." : "Cotas: terreno (TN). Corre a Viária antes para as verificações usarem a rasante.");

            // ---------- topologia (arruamentos novos): filho = começa sobre outro eixo (tolerância 3 m, como no cálculo)
            for (int i = 0; i < E.Count; i++)
                for (int j = 0; j < E.Count; j++)
                {
                    if (i == j || E[i].Existente) continue;
                    if (E[i].Pai < 0 && E[j].Pai != i && Geom2D.Projetar(E[j].Pl, E[i].Pl[0]).d <= 3.0) E[i].Pai = j;
                    if (Geom2D.Projetar(E[j].Pl, E[i].Pl[^1]).d <= 3.0) E[i].FimSobreOutro = true;
                }
            foreach (var e in E.Where(e => !e.Existente && e.Pai < 0 && e.FimSobreOutro && E.Count(x => !x.Existente && x.Pai < 0) > 1))
                r.Avisos.Add($"{e.Nome} começa livre e termina sobre outro arruamento: tratado como acesso a partir da via existente. Se começa num impasse, desenha o eixo ao contrário (a partir do arruamento de que deriva).");
            foreach (var e in E)
                for (int k = 1; k < e.Pl.Count - 1; k++)
                {
                    var u1 = (e.Pl[k] - e.Pl[k - 1]).Unit; var u2 = (e.Pl[k + 1] - e.Pl[k]).Unit;
                    if (u1.X * u2.X + u1.Y * u2.Y < -0.5)
                    { r.Avisos.Add($"{e.Nome}: o eixo inverte o sentido no vértice ({N(e.Pl[k].X)}; {N(e.Pl[k].Y)}) - corrige o eixo (troços sobrepostos ou desenhados para trás) antes de usar o pré-traçado."); break; }
                }
            var raizes = E.Where(e => !e.Existente && e.Pai < 0).ToList();
            if (raizes.Count > 1) r.Avisos.Add($"{raizes.Count} arruamentos começam na via existente ({string.Join(", ", raizes.Select(e => e.Nome))}): confirma que é assim (acessos distintos).");
            if (!soExistentes) r.Regras.Add("Os eixos dos arruamentos começam na via existente (raiz) ou sobre o arruamento de que derivam (filhos) | convenção dos comandos de cálculo (ligação de eixos pelo início, tolerância 3 m)");

            // ---------- lotes: cada lote fica com a via com que confina pela frente (a mais próxima) e o lado; frente = aresta virada à via
            var lotes = new List<Lote>();
            foreach (var (nome, poli) in lotesIn)
            {
                var l = new Lote { Nome = nome, Poli = poli, Centro = Geom2D.Centroide(poli) };
                double best = double.MaxValue;
                for (int i = 0; i < E.Count; i++)
                    foreach (var v in Densificar(poli, 1.0))
                    {
                        var (s, q, d) = Geom2D.Projetar(E[i].Pl, v);
                        if (d < best && s > 0.3 && s < E[i].Comp - 0.3) { best = d; l.Eixo = i; }
                    }
                if (l.Eixo < 0) { lotes.Add(l); continue; }
                var ax = E[l.Eixo].Pl;
                // frente: aresta (≥ 1,5 m) mais próxima e aproximadamente paralela ao eixo
                var ar = Arestas(poli).Where(a => Geom2D.Dist(a.a, a.b) >= 1.5).Select(a =>
                {
                    var m = (a.a + a.b) * 0.5; var (s, _, d) = Geom2D.Projetar(ax, m);
                    var u = (a.b - a.a).Unit; var w = Geom2D.DirecaoA(ax, s); double par = Math.Abs(u.X * w.X + u.Y * w.Y);
                    return (a, d, par);
                }).ToList();
                // só contam as paralelas tão perto da via como a aresta mais próxima (+5 m): num lote de topo ou no canto onde a
                // rua vira (ex.: lote 13 de um caso de teste) a paralela pode estar do outro lado do lote, longe da via
                double dMin = ar.Min(x => x.d);
                var fr = ar.Where(x => x.par >= 0.8 && x.d <= dMin + 5).OrderBy(x => x.d).Select(x => ((P a, P b)?)x.a).FirstOrDefault() ?? ar.OrderBy(x => x.d).First().a;
                l.FA = fr.a; l.FB = fr.b;
                var mf = (l.FA + l.FB) * 0.5; l.Dist = new[] { l.FA, l.FB, mf }.Min(v => Geom2D.Projetar(ax, v).d); l.Lado = Geom2D.Lado(ax, l.Centro);
                if (l.Dist > hf + pasNom + 25) { l.Eixo = -1; lotes.Add(l); continue; }        // longe de qualquer via
                var e = E[l.Eixo]; e.Lados.Add(l.Lado);
                var sf = new[] { Geom2D.Projetar(ax, l.FA).s, Geom2D.Projetar(ax, l.FB).s };
                e.SMin = Math.Min(e.SMin, sf.Min()); e.SMax = Math.Max(e.SMax, sf.Max());
                lotes.Add(l);
            }
            foreach (var l in lotes.Where(l => l.Eixo < 0)) r.Avisos.Add($"{l.Nome}: sem frente para nenhuma via (a mais de {N(hf + pasNom + 25, 0)} m) - sem entrada nem ramais.");

            // ---------- largura real do passeio por via e lado: lancil (layer LANCIL) e frente dos lotes
            foreach (var e in E)
                foreach (int sg in new[] { 1, -1 })
                {
                    var lim0 = lotes.Where(l => l.Eixo == E.IndexOf(e) && l.Lado == sg).Select(l => l.Dist).ToList();
                    double med0 = Mediana(lim0);
                    var lim = lim0.Where(d => d >= 0.5 * med0).ToList();   // distâncias anómalas (lotes nas pontas da rua) não contam
                    if (lim.Count > 0) { var o = lim.OrderBy(x => x).ToList(); e.Limite[sg] = o[(int)Math.Floor(0.1 * (o.Count - 1))]; }   // lotes mais próximos (frentes irregulares)
                    var ds = new List<double>();
                    for (double s = 2; s < e.Comp - 2; s += 10)
                    {
                        var q = Geom2D.PontoA(e.Pl, s); var n = Geom2D.DirecaoA(e.Pl, s).Esq * sg;
                        double dl = double.NaN;
                        foreach (var lc in lancis)
                        {
                            var (_, qq, d) = Geom2D.Projetar(lc, q);
                            var v = qq - q; if (v.X * n.X + v.Y * n.Y <= 0.5) continue;            // do outro lado
                            if (e.Limite.TryGetValue(sg, out var lm) && d > lm + 0.2) continue;     // para lá da frente dos lotes
                            if (d < 1.5 || d > hf + pasNom + 6) continue;
                            if (double.IsNaN(dl) || d < dl) dl = d;
                        }
                        ds.Add(dl);
                    }
                    double k = Mediana(ds);
                    if (!double.IsNaN(k)) e.Lancil[sg] = k;
                }
            string Medido(Eixo e, int sg) => $"{e.Nome} lado {(sg > 0 ? "esquerdo" : "direito")}: lancil a {(e.Lancil.TryGetValue(sg, out var k) ? N(k) + " m (medido)" : N(hf) + " m (perfil tipo)")}, limite dos lotes a {(e.Limite.TryGetValue(sg, out var lm) ? N(lm) + " m (medido)" : "—")}";
            foreach (var e in E) foreach (int sg in e.Lados.OrderByDescending(x => x)) r.Lido.Add(Medido(e, sg));

            // ---------- cotas: arruamentos novos cujo terreno desce para o fim (afastando-se da via existente)
            foreach (var e in E.Where(e => !e.Existente))
            {
                double z0 = Z(e.Pl[0]), z1 = Z(e.Pl[^1]);
                if (double.IsNaN(z0) || double.IsNaN(z1)) { r.Avisos.Add($"{e.Nome}: uma das pontas fica fora do terreno (TIN) - cotas por confirmar; acrescenta pontos cotados nessa zona."); continue; }
                if (e.Pai < 0 && !e.FimSobreOutro && z0 > z1 + 0.5 && (z0 - z1) / e.Comp > 0.005)
                    r.Avisos.Add($"{e.Nome}: o terreno desce para o fim do arruamento ({N(z0)} → {N(z1)} m), afastando-se da via existente: a ligação dos esgotos por gravidade ao início pode exigir coletores profundos ou estação elevatória (o cálculo confirma).");
            }

            // ---------- coletores (só arruamentos novos): doméstico no eixo, pluvial paralelo; anéis partidos no ponto alto
            if (!soExistentes)
            {
                double OffPluv(Eixo e) => Math.Max(0.5, Math.Min(c.PluvialDoEixo, Math.Min(e.Lancil.TryGetValue(1, out var k) ? k : hf, e.Limite.TryGetValue(1, out var lm) ? lm : double.MaxValue) - 0.75));   // largura medida
                double offPluv = OffPluv(E[0]); int partidos = 0;
                foreach (var e in E)
                {
                    offPluv = OffPluv(e);
                    double s0 = e.Pai >= 0 ? 0 : 1.0, s1 = e.Comp - (e.FimSobreOutro ? 0 : 2.0);
                    var dom = Geom2D.Troco(e.Pl, s0, s1); double L = Geom2D.Comprimento(dom);
                    var pecas = new List<List<P>> { dom };
                    bool anel = e.FimSobreOutro;
                    if (anel)
                    {
                        // ponto alto do terreno ao longo do eixo: dois coletores, um para cada ponta (como o projetista desenha)
                        double sAlto = -1, zAlto = double.MinValue;
                        for (double s = 0; s <= L; s += 2) { double z = Z(Geom2D.PontoA(dom, s)); if (!double.IsNaN(z) && z > zAlto) { zAlto = z; sAlto = s; } }
                        if (sAlto > 5 && sAlto < L - 5) { pecas = new() { Geom2D.Troco(dom, 0, sAlto), Geom2D.Troco(dom, sAlto, L) }; partidos++; }
                    }
                    foreach (var pc in pecas)
                    {
                        r.L("EIXO_ESGOTOS", pc);
                        var plu = Geom2D.Paralela(pc, offPluv);
                        // ligação ao coletor pluvial da rua recetora: corta na interseção (sem bicos); se não se cruzarem, projeta
                        if (e.Pai >= 0 && Geom2D.Dist(pc[0], dom[0]) < 0.01) plu = LigarPonta(plu, Geom2D.Paralela(E[e.Pai].Pl, OffPluv(E[e.Pai])), inicio: true);
                        if (e.FimSobreOutro && Geom2D.Dist(pc[^1], dom[^1]) < 0.01)
                        {
                            var outro = E.Where(x => x != e).OrderBy(x => Geom2D.Projetar(x.Pl, e.Pl[^1]).d).First();
                            plu = LigarPonta(plu, Geom2D.Paralela(outro.Pl, OffPluv(outro)), inicio: false);
                        }
                        r.L("EIXO_PLUVIAL", plu);
                        double dentroP = 0;
                        foreach (var v in Densificar(plu, 1.0)) if (lotesIn.Any(l => Geom2D.Dentro(l.poli, v))) dentroP += 1.0;
                        if (dentroP > 2) r.Avisos.Add($"{e.Nome}: {N(dentroP, 0)} m do coletor pluvial ficam dentro de lotes - reduz o afastamento ao eixo (Dados do projeto) ou corrige o traçado.");
                    }
                }
                r.Regras.Add("Coletor doméstico no eixo da via | prática: Barcelos e Alcochete (coletor no eixo); o cálculo escolhe o sentido e as câmaras (≤ 60 m)");
                r.Regras.Add($"Coletor pluvial paralelo ao doméstico a {N(offPluv)} m | convenção do C3DTools");
                if (partidos > 0) r.Regras.Add($"Arruamentos em anel ({partidos}): coletores partidos no ponto alto do terreno, um para cada ponta | prática de projeto (evita coletores profundos em contra-pendente)");
            }
            else r.Regras.Add("Frente de via existente: sem coletores novos; os ramais ligam aos coletores públicos existentes | prática (lotes à face de via existente)");

            // ---------- entradas dos lotes: a meio da frente (ou em frente ao edifício), recuadas para dentro do lote
            var entradas = new List<(Lote lote, P p, double s)>();
            bool Industrial(Lote l)
            {
                var uso = quadro.FirstOrDefault(q => q.Lote.Equals(l.Nome, StringComparison.OrdinalIgnoreCase))?.Uso;
                if (string.IsNullOrWhiteSpace(uso)) uso = usoGeral ?? "";
                return uso.IndexOf("indústr", StringComparison.OrdinalIgnoreCase) >= 0 || uso.IndexOf("industr", StringComparison.OrdinalIgnoreCase) >= 0 || uso.IndexOf("armaz", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            foreach (var l in lotes.Where(l => l.Eixo >= 0))
            {
                var ax = E[l.Eixo].Pl; P q = (l.FA + l.FB) * 0.5;
                var ed = edificios.Where(b => Geom2D.Dentro(l.Poli, Geom2D.Centroide(b))).ToList();
                if (ed.Count > 0)
                {
                    var fach = ed.SelectMany(b => Densificar(b, 1.0)).OrderBy(v => Geom2D.Projetar(ax, v).d).First();
                    var frente = new List<P> { l.FA, l.FB }; double Lf = Geom2D.Dist(l.FA, l.FB);
                    double s = Math.Clamp(Geom2D.Projetar(frente, fach).s, 0.15 * Lf, 0.85 * Lf); q = Geom2D.PontoA(frente, s);
                }
                var nrm = (l.FB - l.FA).Unit.Esq; if (!Geom2D.Dentro(l.Poli, q + nrm * 0.05)) nrm = nrm * -1;
                var p = q + nrm * c.RecuoEntrada;
                entradas.Add((l, p, Geom2D.Projetar(ax, q).s));
                r.Pt("RAMAIS_AGUA", p);
                if (!Industrial(l)) r.Pt("RAMAIS_GAS", p);
            }
            if (entradas.Count > 0)
                r.Regras.Add($"Uma entrada por lote, a meio da frente do lote virada à via (ou em frente ao edifício), {N(c.RecuoEntrada)} m para dentro | prática: um ramal por entrada (Póvoa: CRL por entrada); gás só em lotes não industriais");
            bool haGas = r.Pontos.ContainsKey("RAMAIS_GAS");

            // ---------- redes em passeio, por via e lado com lotes (dois lados se não houver lotes), na largura medida
            double Lanc(Eixo e, int sg) => e.Lancil.TryGetValue(sg, out var k) ? k : hf;
            double PasNom(int sg) => sg > 0 ? pt.PasseioEsquerdo : pt.PasseioDireito;
            bool Larga(Eixo e, int sg) => !e.Lancil.ContainsKey(sg) && e.Limite.TryGetValue(sg, out var lm0) && lm0 - hf > PasNom(sg) + 3.0;
            // sem lancil medido e com mais de 3 m para lá do passeio nominal até aos lotes: as redes ficam no passeio nominal,
            // junto ao lancil, numa só faixa de valas (em vez de gás e ITUR junto aos lotes, longe das outras)
            double Lim(Eixo e, int sg) => Larga(e, sg) ? Lanc(e, sg) + PasNom(sg) : e.Limite.TryGetValue(sg, out var lm) ? lm : Lanc(e, sg) + PasNom(sg);
            // posições no passeio; se não houver largura (lotes junto ao lancil), as redes encostam ao limite dos lotes do lado
            // da faixa, com os afastamentos mínimos entre si (como nos casos sem passeio)
            (double bt, double ag, double gas, double it) Pos(Eixo e, int sg)
            {
                double K = Lanc(e, sg), lm = Lim(e, sg);
                double bt = K + c.BtDoLancil, ag = K + c.AguaDoLancil;
                double gas = Math.Max(Math.Max(bt, ag) + c.AfastGasAguaCabos, lm - c.GasDoLimite), it = Math.Max(gas + c.AfastItur, lm - c.IturDoLimite);
                if (it > lm - 0.15)
                {
                    it = lm - c.IturDoLimite; gas = it - c.AfastItur;
                    ag = Math.Min(ag, gas - c.AfastGasAguaCabos); bt = Math.Max(0.5, Math.Min(bt, ag - c.AfastGasAguaCabos));
                }
                return (bt, ag, gas, it);
            }
            bool SemPasseio(Eixo e, int sg) { var (bt, _, _, _) = Pos(e, sg); return bt < Lanc(e, sg); }
            double PBt(Eixo e, int sg) => Pos(e, sg).bt;
            double PAgua(Eixo e, int sg) => Pos(e, sg).ag;
            double PGas(Eixo e, int sg) => Pos(e, sg).gas;
            double PItur(Eixo e, int sg) => Pos(e, sg).it;
            var redes = new List<(string lay, Func<Eixo, int, double> pos, string fonte)>
            {
                ("EIXO_AGUAS", PAgua, $"Água no passeio a {N(c.AguaDoLancil)} m do lancil (medido na layer LANCIL ou, na falta dela, do perfil tipo) | convenção do C3DTools; Póvoa: conduta a 0,80 m dos limites de propriedade"),
                ("EIXO_ELETRICIDADE", PBt, $"BT no passeio a {N(c.BtDoLancil)} m do lancil | convenção do C3DTools"),
                ("EIXO_ITUR", PItur, $"ITUR a {N(c.IturDoLimite)} m do limite dos lotes (medido), ≥ {N(c.AfastItur)} m das outras redes | Póvoa: 0,40 m em paralelo"),
            };
            r.Regras.Add(c.DoisLadosSoNaRaiz ? "Redes em pressão nos dois passeios só nas ruas de acesso a partir da via existente; nas ruas derivadas, uma linha no lado com mais lotes, com ramais a atravessar a via | prática corrente (validada nos casos de teste)" : "Redes em pressão em todos os passeios com lotes | opção do projeto");
            if (haGas) redes.Insert(1, ("EIXO_GAS", PGas, $"Gás a {N(c.GasDoLimite)} m do limite dos lotes (medido), ≥ {N(c.AfastGasAguaCabos)} m da água e dos cabos | Portaria 386/94 art. 25.º, citado em Grândola (a confirmar)"));
            else r.Avisos.Add("Sem lotes com consumo de gás (sem lotes ou só lotes industriais): rede de gás não proposta.");
            var ordem = OrdemTopologica(E).ToList();
            foreach (var (lay, pos, fonte) in redes)
            {
                r.Regras.Add(fonte);
                var linhaDe = new Dictionary<int, List<P>>(); var base1 = new Dictionary<int, List<P>>();
                int primeiraRaiz = -1;
                foreach (int i in ordem)
                {
                    var e = E[i];
                    var lados = e.Lados.Count > 0 ? e.Lados.OrderByDescending(x => x).ToList() : (e.Existente ? new List<int>() : new List<int> { 1, -1 });
                    if (lados.Count == 2 && c.DoisLadosSoNaRaiz && e.Pai >= 0)
                    {
                        int ix = E.IndexOf(e);
                        int nE = lotes.Count(l => l.Eixo == ix && l.Lado == 1), nD = lotes.Count(l => l.Eixo == ix && l.Lado == -1);
                        lados = new List<int> { nE >= nD ? 1 : -1 };
                    }
                    double paiLim = e.Pai >= 0 ? Math.Max(Lim(E[e.Pai], 1), Lim(E[e.Pai], -1)) : 0;
                    double sIni = e.Existente ? Math.Max(0, e.SMin - 2) : e.Pai >= 0 ? paiLim + 0.5 : 0.0;
                    double sFim;
                    if (e.Existente) sFim = Math.Min(e.Comp, e.SMax + 2);
                    else if (e.FimSobreOutro) { var outro = E.Where(x => x != e).OrderBy(x => Geom2D.Projetar(x.Pl, e.Pl[^1]).d).First(); sFim = e.Comp - (Math.Max(Lim(outro, 1), Lim(outro, -1)) + 0.5); }
                    else sFim = e.Comp - 2.0;
                    foreach (int sg in lados)
                    {
                        if (sFim - sIni < 3) { if (sg == lados[0] && lay == redes[0].lay) r.Avisos.Add($"{e.Nome}: troço demasiado curto para as redes em passeio - liga-as à mão."); continue; }
                        double d = pos(e, sg) * sg;
                        var pl = Geom2D.Paralela(Geom2D.Troco(e.Pl, sIni, sFim), d);
                        if (!base1.ContainsKey(i))
                        {
                            base1[i] = new List<P>(pl);
                            if (e.Pai >= 0 && linhaDe.TryGetValue(e.Pai, out var paiPl))
                            {
                                var (sp, q, _) = Geom2D.Projetar(paiPl, pl[0]);
                                if (sp < c.FolgaInicio) q = Geom2D.PontoA(paiPl, c.FolgaInicio);
                                pl.Insert(0, q);
                            }
                            else if (e.Pai < 0 && primeiraRaiz >= 0 && base1.TryGetValue(primeiraRaiz, out var raiz1))
                            {
                                // outro acesso à via existente: liga-se à rede do primeiro acesso ao longo da via existente
                                var q0 = Geom2D.PontoA(raiz1, c.FolgaInicio + 1.0);
                                if (lay == "EIXO_AGUAS")
                                    r.Avisos.Add($"{e.Nome} é outro acesso à via existente: as redes em pressão ligam-se às do primeiro acesso por um troço de {N(Geom2D.Dist(q0, pl[0]), 1)} m ao longo da via existente (traçado em linha reta, a ajustar) - confirma com as entidades ou prevê ligação própria à rede pública.");
                                pl.Insert(0, q0);
                            }
                            if (e.Pai < 0 && primeiraRaiz < 0) primeiraRaiz = i;
                            linhaDe[i] = pl;
                        }
                        else
                        {
                            // segundo lado: travessia a partir da linha do primeiro lado (sem o troço de ligação), a FolgaInicio do seu início
                            pl = Geom2D.Paralela(Geom2D.Troco(e.Pl, sIni + c.FolgaInicio, sFim), d);
                            pl.Insert(0, Geom2D.PontoA(base1[i], c.FolgaInicio));
                        }
                        r.L(lay, pl);
                        // rede dentro de lotes? (passeio mais estreito do que o necessário)
                        double dentro = 0;
                        foreach (var v in Densificar(pl, 1.0)) if (lotes.Any(l => Geom2D.Dentro(l.Poli, v))) dentro += 1.0;
                        if (dentro > 2) r.Avisos.Add($"{e.Nome} ({(sg > 0 ? "esquerdo" : "direito")}): {N(dentro, 0)} m de {NomeRede(lay)} ficam dentro de lotes (frentes dos lotes irregulares ou passeio estreito; limite usado a {N(Lim(e, sg))} m do eixo) - ajusta o traçado nesses troços.");
                    }
                }
            }
            // passeios estreitos (medidos) para as quatro redes
            foreach (var e in E)
                foreach (int sg in e.Lados)
                {
                    double p = Lim(e, sg) - Lanc(e, sg);
                    if (Larga(e, sg))
                        r.Avisos.Add($"{e.Nome} ({(sg > 0 ? "esquerdo" : "direito")}): {N(e.Limite[sg] - hf)} m entre o lancil do perfil tipo (não há layer LANCIL) e os lotes (estacionamento, praça ou zona verde?): as redes ficam no passeio do perfil tipo ({N(PasNom(sg))} m) junto ao lancil - desenha os lancis (LANCIL) para usar a largura real.");
                    else if (p > 3.0 && !SemPasseio(e, sg))
                        r.Avisos.Add($"{e.Nome} ({(sg > 0 ? "esquerdo" : "direito")}): {N(p)} m entre o lancil e os lotes: o gás e o ITUR ficam junto aos lotes, a {N(PGas(e, sg) - Lanc(e, sg))} e {N(PItur(e, sg) - Lanc(e, sg))} m do lancil - confirmar a zona de passeio.");
                    if (SemPasseio(e, sg)) r.Avisos.Add($"{e.Nome} ({(sg > 0 ? "esquerdo" : "direito")}): passeio útil de {N(Math.Max(0, p))} m não chega para as redes - ficam sob a faixa de rodagem, encostadas ao limite dos lotes (água a {N(PAgua(e, sg))} m do eixo); confirmar com as entidades ou alargar o passeio.");
                }

            // ---------- verificação da drenagem por gravidade (só com coletores novos)
            if (!soExistentes)
            {
                double recob = Math.Max(ce.RecobrimentoMin, ce.ProfundidadeMin - 0.20);   // extradorso do coletor como no cálculo (profundidade mínima nas caixas)
                foreach (var (l, p, s) in entradas)
                {
                    var q = Geom2D.PontoA(E[l.Eixo].Pl, s);
                    double zEixo = Z(q), zLote = Z(p);
                    var lq = quadro.FirstOrDefault(x => x.Lote.Equals(l.Nome, StringComparison.OrdinalIgnoreCase));
                    bool temSoleira = lq != null && lq.CotaSoleira > 0;
                    double zSol = temSoleira ? lq.CotaSoleira : zLote;
                    if (double.IsNaN(zEixo) || double.IsNaN(zSol)) { r.Avisos.Add($"{l.Nome}: sem cota (fora do terreno) - drenagem por gravidade por verificar."); continue; }
                    double coroa = zEixo - recob, chegada = zSol - c.RamalProfSaida - c.RamalInclinacao * Geom2D.Dist(p, q);
                    if (chegada < coroa - c.ToleranciaGravidade)
                        r.Avisos.Add($"{l.Nome}: {(temSoleira ? "soleira" : "terreno na entrada")} a {N(zSol)} m e arruamento a {N(zEixo)} m: o ramal chega {N(coroa - chegada)} m abaixo do extradorso do coletor na profundidade mínima - confirmar a ligação por gravidade (coletor mais fundo nesse troço) ou prever bombagem predial.");
                }
                r.Regras.Add($"Drenagem por gravidade de cada lote: ramal a {N(c.RamalInclinacao * 100, 0)} % com {N(c.RamalProfSaida)} m à saída do lote, contra o extradorso do coletor a {N(recob)} m (tolerância {N(c.ToleranciaGravidade)} m) | DR 23/95 (recobrimento e profundidade mínimos, critérios do cálculo); Barcelos (ramais ≥ 1 %)");
            }

            // ---------- marcos de incêndio na conduta de água
            if (r.Linhas.TryGetValue("EIXO_AGUAS", out var agua) && agua.Count > 0 && (c.MarcoDistEntrada > 0 || c.MarcoEspacamento > 0))
            {
                var marcos = new List<P>();
                if (c.MarcoDistEntrada > 0)
                    foreach (var (_, p, _) in entradas.OrderBy(x => x.lote.Eixo).ThenBy(x => x.s))
                    {
                        if (marcos.Any(m => Geom2D.Dist(m, p) <= c.MarcoDistEntrada)) continue;
                        var cond = agua.OrderBy(a => Geom2D.Projetar(a, p).d).First();
                        // marco a meio caminho das entradas seguintes ainda por cobrir (até ao limite dos 30 m): menos marcos
                        var (sp, _, _) = Geom2D.Projetar(cond, p);
                        double sAlvo = sp;
                        foreach (var (_, p2, _) in entradas)
                        {
                            var (s2, _, d2) = Geom2D.Projetar(cond, p2);
                            if (s2 > sp && s2 - sp < c.MarcoDistEntrada * 1.6 && d2 < c.MarcoDistEntrada) sAlvo = Math.Max(sAlvo, (sp + s2) / 2);
                        }
                        var m0 = Geom2D.PontoA(cond, sAlvo);
                        if (Geom2D.Dist(m0, p) > c.MarcoDistEntrada) m0 = Geom2D.PontoA(cond, sp);
                        marcos.Add(m0);
                    }
                if (c.MarcoEspacamento > 0)
                    foreach (var cond in agua)
                        for (double s = 0; s <= Geom2D.Comprimento(cond); s += c.MarcoEspacamento / 2)
                        {
                            var q = Geom2D.PontoA(cond, s);
                            if (!marcos.Any(m => Geom2D.Dist(m, q) <= c.MarcoEspacamento / 2)) marcos.Add(q);
                        }
                foreach (var m in marcos) r.Pt("MARCOS_INCENDIO", m);
                r.Regras.Add($"Marcos de incêndio na conduta: {(c.MarcoDistEntrada > 0 ? $"cada entrada a ≤ {N(c.MarcoDistEntrada, 0)} m de um marco (Póvoa, com referência ao RT-SCIE)" : "")}{(c.MarcoDistEntrada > 0 && c.MarcoEspacamento > 0 ? "; " : "")}{(c.MarcoEspacamento > 0 ? $"espaçamento ≤ {N(c.MarcoEspacamento, 0)} m (Alcochete)" : "")} | configurável por entidade");
            }
            r.Regras.Add("Câmaras de visita, válvulas, PT, armários, colunas de iluminação, câmaras ITUR e ecopontos: colocados pelos comandos de cálculo, com as suas regras | ver memórias descritivas");
            return r;
        }

        /// Liga a ponta (início ou fim) de uma linha à linha recetora: se se cruzam perto dessa ponta, corta na interseção;
        /// senão, acrescenta a projeção da ponta sobre a recetora.
        static List<P> LigarPonta(List<P> pl, List<P> recetora, bool inicio)
        {
            var l = inicio ? pl.AsEnumerable().Reverse().ToList() : new List<P>(pl);     // trabalha sempre no fim
            double acum = 0;
            for (int i = l.Count - 2; i >= 0 && acum <= 25; acum += Geom2D.Dist(l[i], l[i + 1]), i--)
                for (int j = 0; j < recetora.Count - 1; j++)
                    if (Geom2D.Intersecao(l[i], l[i + 1], recetora[j], recetora[j + 1], out var x))
                    {
                        var r = l.Take(i + 1).ToList(); r.Add(x);
                        return inicio ? Enumerable.Reverse(r).ToList() : r;
                    }
            l.Add(Geom2D.Projetar(recetora, l[^1]).q);
            return inicio ? Enumerable.Reverse(l).ToList() : l;
        }

        static string NomeRede(string lay) => lay switch { "EIXO_AGUAS" => "conduta de água", "EIXO_GAS" => "rede de gás", "EIXO_ELETRICIDADE" => "rede BT", "EIXO_ITUR" => "tubagem ITUR", _ => lay };

        static IEnumerable<(P a, P b)> Arestas(List<P> poli)
        {
            var p = poli.Count > 2 && Geom2D.Dist(poli[0], poli[^1]) < 1e-6 ? poli.Take(poli.Count - 1).ToList() : poli;
            for (int i = 0; i < p.Count; i++) yield return (p[i], p[(i + 1) % p.Count]);
        }

        static IEnumerable<int> OrdemTopologica(List<Eixo> E)
        {
            var feitos = new HashSet<int>(); var fila = new Queue<int>(Enumerable.Range(0, E.Count).Where(i => E[i].Pai < 0));
            while (fila.Count > 0)
            {
                int i = fila.Dequeue(); if (!feitos.Add(i)) continue; yield return i;
                foreach (int k in Enumerable.Range(0, E.Count).Where(k => E[k].Pai == i)) fila.Enqueue(k);
            }
            foreach (int i in Enumerable.Range(0, E.Count).Where(i => !feitos.Contains(i))) yield return i;   // ciclos: no fim
        }

        static IEnumerable<P> Densificar(List<P> poli, double passo)
        {
            double L = Geom2D.Comprimento(poli);       // polilinhas fechadas já repetem o primeiro vértice (Pontos)
            for (double s = 0; s <= L; s += passo) yield return Geom2D.PontoA(poli, s);
        }

        // =============================================================== leitura do desenho
        static List<List<P>> Polilinhas(Database db, Transaction tr, Func<string, bool> layer)
        {
            var res = new List<List<P>>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass.DxfName != "LWPOLYLINE") continue;
                var pl = (Polyline)tr.GetObject(id, OpenMode.ForRead);
                if (!layer(pl.Layer)) continue;
                res.Add(Pontos(pl));
            }
            return res;
        }

        /// Vértices da polilinha, com os arcos (bulge) aproximados por segmentos de ~1 m; polilinhas fechadas repetem o primeiro vértice.
        static List<P> Pontos(Polyline pl)
        {
            var r = new List<P>(); int n = pl.NumberOfVertices;
            int segs = pl.Closed ? n : n - 1;
            for (int i = 0; i < n; i++)
            {
                var a2 = pl.GetPoint2dAt(i); var a = new P(a2.X, a2.Y); r.Add(a);
                if (i >= segs) continue;
                double b = pl.GetBulgeAt(i); if (Math.Abs(b) < 1e-9) continue;
                var c2 = pl.GetPoint2dAt((i + 1) % n); var c = new P(c2.X, c2.Y);
                double corda = Geom2D.Dist(a, c); if (corda < 1e-9) continue;
                // centro do arco: no meio da corda, deslocado na perpendicular à esquerda de (1 − b²)/(4b) × corda (vale para qualquer ângulo)
                var mid = (a + c) * 0.5; var esq = (c - a).Unit.Esq;
                var cen = mid + esq * (corda * (1 - b * b) / (4 * b));
                double raio = Geom2D.Dist(cen, a), th = 4 * Math.Atan(b), a0 = Math.Atan2(a.Y - cen.Y, a.X - cen.X);
                int k = Math.Max(2, (int)Math.Ceiling(Math.Abs(th) * raio / 1.0));
                for (int j = 1; j < k; j++) { double t = a0 + th * j / k; r.Add(new P(cen.X + raio * Math.Cos(t), cen.Y + raio * Math.Sin(t))); }
            }
            if (pl.Closed && r.Count > 2) r.Add(r[0]);
            return r;
        }

        static readonly System.Text.RegularExpressions.Regex ReLote = new(@"^\s*(lote|lt\.?)\s*n?[.º°]?\s*\d+\s*[A-Za-z]?\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static readonly System.Text.RegularExpressions.Regex ReNumero = new(@"^\s*\d{1,3}\s*[A-Za-z]?\s*$");

        /// Lotes = polilinhas fechadas da layer indicada (contornos dentro de outros, como edifícios na mesma layer, não contam).
        /// Nome: texto da layer dos lotes dentro do contorno; senão um texto "Lote N" de qualquer layer; senão um número; senão "Lote i".
        static List<(string, List<P>)> Lotes(Database db, Transaction tr, string camada, out string inventario, out int deLinhas)
        {
            // contornos: polilinhas fechadas, antigas, círculos e faces formadas por linhas soltas (Contornos)
            var lido = Contornos.Ler(db, tr, camada); var polis = lido.Contornos; inventario = lido.Inventario;
            var textos = new List<(string t, P p, int prio)>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                string dxf = id.ObjectClass.DxfName;
                if (dxf != "TEXT" && dxf != "MTEXT") continue;
                Ent e; try { e = tr.GetObject(id, OpenMode.ForRead) as Ent; } catch { continue; }
                if (e == null) continue;
                bool naCamada = e.Layer.Equals(camada, StringComparison.OrdinalIgnoreCase);
                if (dxf == "TEXT" || dxf == "MTEXT")
                {
                    string s = e is DBText t ? t.TextString.Trim() : e is MText m ? m.Text.Trim() : "";
                    var p = e is DBText t2 ? new P(t2.Position.X, t2.Position.Y) : e is MText m2 ? new P(m2.Location.X, m2.Location.Y) : default;
                    int prio = naCamada && s.Length > 0 ? 0 : ReLote.IsMatch(s) ? 1 : ReNumero.IsMatch(s) ? 2 : -1;
                    if (prio >= 0) textos.Add((s, p, prio));
                }
            }
            // edifícios dentro dos lotes, quarteirões / limites e faixas estreitas não são lotes (Contornos.Lotes)
            var fora = Contornos.Lotes(polis, out int ignorados);
            deLinhas = fora.Count(i => lido.DeLinhas.Contains(i));
            if (ignorados > 0) inventario += $"; {ignorados} contorno(s) ignorados (dentro de outros, a envolver outros, pequenos ou estreitos)";
            var res = new List<(string, List<P>)>(); var usados = new HashSet<int>();
            foreach (var i in fora)
            {
                var p = polis[i];
                var t = textos.Select((x, k) => (x, k)).Where(z => !usados.Contains(z.k) && Geom2D.Dentro(p, z.x.p)).OrderBy(z => z.x.prio).FirstOrDefault();
                string nome;
                if (t.x.t is string s && s.Length > 0) { usados.Add(t.k); nome = t.x.prio == 2 ? "Lote " + s.Trim() : s; }
                else nome = $"Lote {res.Count + 1}";
                res.Add((nome, p));
            }
            return res;
        }

        // =============================================================== escrita no desenho (sem apagar trabalho do projetista)
        record Assinatura(string Layer, string Geo);
        static string Geo(IEnumerable<P> pts) => string.Join(";", pts.Select(p => p.X.ToString("F2", CultureInfo.InvariantCulture) + "," + p.Y.ToString("F2", CultureInfo.InvariantCulture)));

        static List<Assinatura> Escrever(Database db, Transaction tr, Resultado r, Action<string> log, string fReg)
        {
            var anteriores = new HashSet<Assinatura>();
            try { if (File.Exists(fReg)) foreach (var a in JsonSerializer.Deserialize<List<Assinatura>>(File.ReadAllText(fReg)) ?? new()) anteriores.Add(a); } catch { }
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var layers = r.Linhas.Keys.Concat(r.Pontos.Keys).Distinct().ToList();
            var destino = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var lay in layers)
            {
                // objetos do projetista nesta layer? (os do pré-traçado anterior, sem alterações, apagam-se)
                bool doProjetista = false; var apagar = new List<Ent>();
                foreach (ObjectId id in ms)
                {
                    if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Ent)))) continue;
                    var e = (Ent)tr.GetObject(id, OpenMode.ForRead);
                    if (!e.Layer.Equals(lay, StringComparison.OrdinalIgnoreCase)) continue;
                    string g = e is Polyline pl && Enumerable.Range(0, pl.NumberOfVertices).All(k => Math.Abs(pl.GetBulgeAt(k)) < 1e-9)
                             ? Geo(Enumerable.Range(0, pl.NumberOfVertices).Select(k => { var v = pl.GetPoint2dAt(k); return new P(v.X, v.Y); }))
                             : e is DBPoint dp ? Geo(new[] { new P(dp.Position.X, dp.Position.Y) }) : null;
                    if (g != null && anteriores.Contains(new Assinatura(lay, g))) apagar.Add(e); else doProjetista = true;
                }
                if (!doProjetista) { foreach (var e in apagar) { e.UpgradeOpen(); e.Erase(); } destino[lay] = lay; }
                else { destino[lay] = "PRE_" + lay; log($"A layer {lay} já tem objetos teus: a proposta vai para {destino[lay]} (copia o que quiseres para {lay})."); r.Avisos.Add($"{lay} já tinha objetos do projetista: proposta escrita em {destino[lay]}."); }
            }
            var novas = new List<Assinatura>();
            foreach (var (lay, lst) in r.Linhas)
            {
                string d = destino[lay]; Folhas.GarantirLayer(db, tr, d, CorDe(lay), true);
                if (d.StartsWith("PRE_")) Folhas.LimparLayer(db, tr, d, CorDe(lay));
                foreach (var pts in lst)
                {
                    var pl = new Polyline { Layer = d };
                    for (int k = 0; k < pts.Count; k++) pl.AddVertexAt(k, new Point2d(pts[k].X, pts[k].Y), 0, 0, 0);
                    ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                    if (!d.StartsWith("PRE_")) novas.Add(new Assinatura(lay, Geo(pts)));
                }
            }
            foreach (var (lay, lst) in r.Pontos)
            {
                string d = destino[lay]; Folhas.GarantirLayer(db, tr, d, CorDe(lay), true);
                if (d.StartsWith("PRE_") && !r.Linhas.ContainsKey(lay)) Folhas.LimparLayer(db, tr, d, CorDe(lay));
                foreach (var p in lst)
                {
                    var pt = new DBPoint(new Point3d(p.X, p.Y, 0)) { Layer = d };
                    ms.AppendEntity(pt); tr.AddNewlyCreatedDBObject(pt, true);
                    if (!d.StartsWith("PRE_")) novas.Add(new Assinatura(lay, Geo(new[] { p })));
                }
            }
            return novas;
        }

        static short CorDe(string lay) => lay switch
        {
            "EIXO_ESGOTOS" => 32, "EIXO_PLUVIAL" => 5, "EIXO_AGUAS" => 4, "EIXO_GAS" => 40, "EIXO_ELETRICIDADE" => 1, "EIXO_ITUR" => 6,
            "RAMAIS_AGUA" => 5, "RAMAIS_GAS" => 30, "MARCOS_INCENDIO" => 1, _ => 7,
        };

        // =============================================================== DXF só com a proposta (R12)
        static void GravarDxf(string caminho, Resultado r)
        {
            var I = CultureInfo.InvariantCulture; var sb = new StringBuilder();
            void G(int c, string v) => sb.Append(c).Append('\n').Append(v).Append('\n');
            void D(int c, double v) => G(c, v.ToString("0.####", I));
            var lays = r.Linhas.Keys.Concat(r.Pontos.Keys).Distinct().ToList();
            G(0, "SECTION"); G(2, "HEADER"); G(9, "$ACADVER"); G(1, "AC1009"); G(0, "ENDSEC");
            G(0, "SECTION"); G(2, "TABLES"); G(0, "TABLE"); G(2, "LAYER"); G(70, lays.Count.ToString());
            foreach (var l in lays) { G(0, "LAYER"); G(2, l); G(70, "0"); G(62, CorDe(l).ToString()); G(6, "CONTINUOUS"); }
            G(0, "ENDTAB"); G(0, "ENDSEC");
            G(0, "SECTION"); G(2, "ENTITIES");
            foreach (var (lay, lst) in r.Linhas)
                foreach (var pts in lst)
                {
                    G(0, "POLYLINE"); G(8, lay); G(66, "1"); D(10, 0); D(20, 0); D(30, 0); G(70, "0");
                    foreach (var p in pts) { G(0, "VERTEX"); G(8, lay); D(10, p.X); D(20, p.Y); D(30, 0); }
                    G(0, "SEQEND"); G(8, lay);
                }
            foreach (var (lay, lst) in r.Pontos)
                foreach (var p in lst) { G(0, "POINT"); G(8, lay); D(10, p.X); D(20, p.Y); D(30, 0); }
            G(0, "ENDSEC"); G(0, "EOF");
            File.WriteAllText(caminho, sb.ToString(), Encoding.ASCII);
        }
    }
}
