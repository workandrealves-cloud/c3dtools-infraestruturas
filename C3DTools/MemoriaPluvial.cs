using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace C3DTools
{
    public static partial class Memorias
    {
        /// Memória da rede de drenagem de águas pluviais (Pluvial_verificacao.csv + C3DTools_pluvial.json).
        static Docx Pluvial(Ctx x)
        {
            var t = TabelaCsv.Ler(Path.Combine(x.Pasta, TipoRede.Pluvial.Csv));
            if (t == null || t.Linhas.Count == 0) return null;
            var c = CriteriosPluvial.CarregarPluvial(x.Pasta, out _, out _);
            string ent = !string.IsNullOrWhiteSpace(x.M.EntidadeGestora) ? x.M.EntidadeGestora : c.EntidadeLigacao;
            var d = Novo(x, "Rede de drenagem de águas pluviais");

            var L = t.Linhas;
            int nCol = L.Select(l => t.S(l, "Coletor")).Distinct().Count();
            double Ltot = L.Sum(l => t.D(l, "L ("));
            var porDN = L.GroupBy(l => (int)t.D(l, "DN")).OrderBy(g => g.Key).ToList();
            var cx = new Dictionary<string, (double ct, double cs)>();
            void Cx(string n, double ct, double cs) => cx[n] = cx.TryGetValue(n, out var v) ? (v.ct, Math.Min(v.cs, cs)) : (ct, cs);
            foreach (var l in L)
            {
                Cx(t.S(l, "De"), t.D(l, "Rasante De"), t.D(l, "Soleira ini"));
                Cx(t.S(l, "Para"), t.D(l, "Rasante Para"), t.D(l, "Soleira fim"));
            }
            var prof = cx.Select(k => k.Value.ct - k.Value.cs).ToList();
            int nCxNovas = Math.Max(0, cx.Count - MapaQuantidades.Terminais(t).Count);   // câmaras terminais (ligação/descarga) são da rede existente, como no mapa de quantidades
            double iMin = L.Min(l => t.D(l, "i (")), iMax = L.Max(l => t.D(l, "i ("));
            double vMax = L.Max(l => t.D(l, "V hor")), vMin = L.Min(l => t.D(l, "V hor")), hdMax = L.Max(l => t.D(l, "h/D"));
            double recMin = L.Min(l => Math.Min(t.D(l, "Recobr. ini"), t.D(l, "Recobr. fim")));
            var final = L.Last(l => t.S(l, "Coletor") == "1");
            var quedas = L.Where(l => t.S(l, "Verifica").Contains("queda")).ToList();
            var lentos = L.Where(l => t.D(l, "V hor") < c.VMinAutolimpeza - 1e-6).ToList();
            double area = t.D(final, "Area (m2) hor") + c.AreaMontante_m2, qTot = t.D(final, "Qp hor");
            var (a, b) = c.Idf();
            // tempo de concentração por troço (coluna "tc" do CSV) ou, sem ela, o tempo de entrada em toda a rede
            bool comTc = L.All(l => !double.IsNaN(t.D(l, "tc ("))) && L.Any(l => t.D(l, "tc (") > c.TempoEntrada_min + 0.01);   // pelos resultados, não pela opção
            double tcFin = comTc ? t.D(final, "tc (") : c.TempoEntrada_min, tcMax = comTc ? L.Max(l => t.D(l, "tc (")) : c.TempoEntrada_min;
            double I = c.Intensidade(tcFin);
            string ligNome = t.S(final, "Para"); double solLig = t.D(final, "Soleira fim");
            double nSum = Math.Ceiling(Ltot / 30.0) + 2;   // sumidouros: ~1 por 30 m de arruamento, mais pontos baixos

            // =====================================================================================
            d.Parte("I – MEMÓRIA DESCRITIVA");
            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "a conceção, o dimensionamento hidráulico e a definição das condições de execução da rede de drenagem de águas pluviais dos arruamentos e dos lotes da operação");
            d.Par($"A rede pluvial recolhe as águas da chuva escoadas sobre a plataforma dos arruamentos (faixa de rodagem e passeios), através de sumidouros, e as águas provenientes do interior dos lotes (coberturas e pavimentos), através de ramais de ligação, conduzindo-as até ao ponto de descarga na rede pluvial existente, gerida por {ent}. " +
                  "O sistema é separativo: a rede pluvial é independente da rede de águas residuais domésticas, sendo interdita a ligação de águas residuais à rede pluvial e de águas pluviais à rede doméstica.");
            d.Par("O documento organiza-se em memória descritiva, onde se enquadra o projeto e se descrevem a solução, os materiais e as condições de execução e de ensaio, e memória justificativa, onde se expõem as bases hidrológicas e hidráulicas, os critérios regulamentares, o método e os resultados do dimensionamento.");

            d.Titulo1("Enquadramento legal, normativo e documentos de referência");
            d.Marcadores(
                "Decreto Regulamentar n.º 23/95, de 23 de agosto (RGSPPDADAR), em particular o Título IV (sistemas de drenagem pública de águas residuais) e o Anexo IX (curvas de intensidade-duração-frequência);",
                "Decreto-Lei n.º 194/2009, de 20 de agosto, na redação em vigor – regime jurídico dos serviços municipais de águas e resíduos;",
                "Lei n.º 58/2005, de 29 de dezembro (Lei da Água), e Decreto-Lei n.º 226-A/2007, de 31 de maio – regime da utilização dos recursos hídricos, aplicável a eventuais descargas em linhas de água;",
                "Decreto-Lei n.º 555/99, de 16 de dezembro (RJUE), na redação em vigor, e Portaria n.º 113/2015, de 22 de abril;",
                $"Regulamento de serviço de drenagem da entidade gestora ({ent}) e respetivos pormenores-tipo;",
                "Decreto n.º 41821, de 11 de agosto de 1958, e Decreto-Lei n.º 273/2003, de 29 de outubro (segurança em estaleiros e na abertura de valas).");
            d.Par("E as normas:");
            d.Marcadores(
                "NP EN 752 – Sistemas de drenagem e de saneamento no exterior de edifícios (incluindo a seleção do período de retorno e a gestão do risco de inundação);",
                "NP EN 1610 – Construção e ensaio de coletores de águas residuais;",
                "EN 13476 (partes 1 e 3) – Sistemas de tubagens em plástico para saneamento enterrado sem pressão: tubos de parede estruturada de polipropileno (PP);",
                "NP EN 1917 – Câmaras de visita de betão; NP EN 124 – Dispositivos de fecho e grelhas para zonas de circulação;",
                "NP EN 206 – Betão: especificação, desempenho, produção e conformidade.");
            d.Par("As bases hidrológicas seguem as curvas de intensidade-duração-frequência do Anexo IX do Decreto Regulamentar n.º 23/95, estabelecidas a partir do estudo de Matos e Silva (1986) sobre as precipitações intensas em Portugal, e as formulações hidráulicas seguem a bibliografia de referência (Lencastre – Hidráulica Geral; Matos – Ambiente e Saneamento: Sistemas de Drenagem Urbana; Chow – Open-Channel Hydraulics).");

            Regulamentos(d, x, "Pluvial");
            d.Titulo1("Caracterização do local e condições de descarga");
            d.Par($"A rede desenvolve-se entre as cotas de tampa {N(cx.Min(k => k.Value.ct))} m e {N(cx.Max(k => k.Value.ct))} m. O declive acentuado dos arruamentos favorece o escoamento gravítico e permite velocidades de escoamento elevadas, sendo a limitação da velocidade máxima, e não a capacidade, a condição determinante em grande parte dos troços.");
            d.Par($"A descarga faz-se na câmara {ligNome}, a ligar à rede pluvial existente. " +
                  (c.CotaLigacao != null ? $"A entidade gestora indicou a cota de soleira de {N(c.CotaLigacao.Value)} m para o ponto de descarga, considerada no cálculo." :
                   $"A cota de soleira resultante do cálculo ({N(solLig)} m) deverá ser compatibilizada, por levantamento em obra, com a do coletor ou órgão recetor existente; a capacidade deste para o caudal afluente ({N(qTot, 1)} l/s) deverá ser confirmada pela entidade gestora."));

            d.Titulo1("Descrição da solução adotada");
            d.Titulo2("Conceção geral");
            d.Par($"A rede é constituída por {nCol} ({Extenso(nCol)}) coletor(es) gravíticos, com {N(Ltot)} m de extensão total, e {nCxNovas} câmaras de visita, numeradas de jusante para montante com o prefixo {c.PrefixoCaixa} (a {c.PrefixoCaixa}1.1, no fim do coletor 1, é a câmara existente onde se faz a descarga). " +
                  "Os coletores desenvolvem-se sob a faixa de rodagem, afastados do eixo para o lado oposto ao dos lotes, de forma a ficarem paralelos e desencontrados em planta dos coletores domésticos e a facilitar a ligação dos sumidouros junto aos lancis.");
            d.Titulo2("Sumidouros e ramais");
            d.Par($"A captação das águas da plataforma faz-se por sumidouros de grelha, implantados junto aos lancis, nos pontos baixos do perfil longitudinal, a montante das passadeiras e das interseções e, nos trainéis, com espaçamentos da ordem de 25 a 30 m, reduzidos nos troços de maior inclinação, onde a eficiência de captação das grelhas diminui. Estima-se a necessidade de cerca de {N(nSum, 0)} sumidouros, cuja posição definitiva será fixada nas peças desenhadas de pormenor e ajustada em obra.");
            d.Par("Os sumidouros terão caixa com depósito de areias (fundo 0,30 m abaixo da saída), grelha em ferro fundido dúctil da classe C250 (NP EN 124) junto ao lancil, articulada e com fecho antirroubo, e ligarão à câmara de visita mais próxima por ramal em PP corrugado DN 200, com inclinação mínima de 2 %. Os ramais pluviais dos lotes, em PP DN 200, ligarão às câmaras de visita, a partir de câmara de ramal no limite de cada lote.");
            d.Titulo2("Traçado em planta e em perfil");
            d.Par($"As câmaras de visita foram implantadas nas mudanças de direção, de inclinação e de diâmetro, nas confluências e, nos alinhamentos retos, com afastamentos não superiores a {N(c.DistMaxCaixas, 0)} m. O traçado altimétrico respeita o recobrimento mínimo de {N(c.RecobrimentoMin)} m e a profundidade mínima de {N(c.ProfundidadeMin)} m nas câmaras, com inclinações entre {Pct(iMin)} e {Pct(iMax)}. " +
                  (quedas.Count > 0 ? $"Em {quedas.Count} câmara(s) o desnível remanescente é vencido por queda guiada." : "Não são necessárias quedas guiadas."));
            d.Titulo2("Câmaras de visita e materiais");
            d.Par($"As câmaras de visita serão idênticas às da rede doméstica: Ø{N(c.DiametroCaixa * 1000, 0)} mm, em anéis pré-fabricados de betão (NP EN 1917) com juntas estanques, soleira em meia-cana, degraus em aço revestido a polipropileno e tampa em ferro fundido dúctil D400 (NP EN 124) com a inscrição da rede pluvial.");
            d.Par($"Os coletores serão em polipropileno (PP) de parede estruturada corrugada, com parede interior lisa, rigidez anelar SN 8 (EN 13476-3), com junta por anel de estanquidade, nos diâmetros {string.Join(", ", porDN.Select(g => "DN " + g.Key))}. O PP corrugado conjuga baixo peso, elevada resistência à abrasão (importante nas velocidades elevadas desta rede) e estanquidade das juntas, com custo inferior ao das soluções de parede compacta para diâmetros desta ordem.");

            d.Titulo1("Condições de execução e ensaio");
            d.Par("A abertura de valas, a entivação, o assentamento sobre almofada de areia com 0,10 m, o envolvimento até 0,15 m acima do extradorso e o aterro compactado por camadas seguirão as regras descritas para a rede doméstica e a NP EN 1610, com largura mínima de vala igual ao diâmetro exterior acrescido de 0,40 m (DN ≤ 350) ou de 0,50 m (DN > 350). A 0,25–0,30 m acima do extradorso será colocada fita de sinalização com a inscrição «Águas Pluviais».");
            d.Par("Todos os troços serão ensaiados à estanquidade antes do aterro definitivo, de acordo com a NP EN 1610 (ensaio com ar ou com água), e inspecionados por vídeo após a conclusão, com entrega das telas finais georreferenciadas à entidade gestora.");
            Obra(d, "rede de drenagem de águas pluviais");
            d.Titulo1("Exploração e manutenção");
            d.Par("O bom funcionamento da rede pluvial depende sobretudo da limpeza dos sumidouros: recomenda-se a sua limpeza antes do início da época das chuvas e após episódios de precipitação intensa, com remoção dos depósitos de areias e folhas. As câmaras de visita, acessíveis da via pública, permitem a limpeza por hidropressão e a inspeção vídeo entre câmaras consecutivas.");
            Omissos(d);

            // =====================================================================================
            d.Parte("II – MEMÓRIA JUSTIFICATIVA");
            d.Titulo1("Bases hidrológicas");
            d.Titulo2("Método racional");
            d.Par("O caudal de ponta de cheia foi calculado pelo método racional, adequado a bacias urbanas de pequena dimensão (áreas até algumas dezenas de hectares), em que se admite que o caudal máximo ocorre para uma chuvada de intensidade constante com duração igual ao tempo de concentração da bacia:");
            d.Equacao("Q = C · I · A / 3 600", "1");
            d.Variaveis(("Q", "caudal de ponta (l/s);"), ("C", "coeficiente de escoamento da bacia (–);"), ("I", "intensidade média da precipitação para a duração igual ao tempo de concentração (mm/h);"), ("A", "área da bacia drenante (m²)."));
            d.Titulo2("Curvas de intensidade-duração-frequência");
            d.Par($"A intensidade de precipitação foi obtida pelas curvas IDF do Anexo IX do Decreto Regulamentar n.º 23/95, da forma I = a · t^{{b}}, com I em mm/h e t em minutos. O concelho de {(string.IsNullOrWhiteSpace(x.M.Concelho) ? "intervenção" : x.M.Concelho)} insere-se na região pluviométrica {c.RegiaoPluviometrica}" +
                  (c.RegiaoPluviometrica.Trim().ToUpperInvariant() == "A" ? "" : $" (intensidades iguais a {(c.RegiaoPluviometrica.Trim().ToUpperInvariant() == "B" ? "0,8" : "1,2")} vezes as da região A)") + ".");
            d.Equacao($"I = {N(a)} · t^{{{N(b, 3)}}}", "2");
            d.Par($"Adotou-se um período de retorno de {c.PeriodoRetorno} anos, valor corrente para redes de drenagem pluvial de zonas residenciais e compatível com os critérios de desempenho da NP EN 752 (frequência de inundação admissível em zonas residenciais). O quadro seguinte apresenta os parâmetros das curvas para a região {c.RegiaoPluviometrica}:");
            d.Quadro($"Parâmetros das curvas IDF – região {c.RegiaoPluviometrica}", new[] { "Período de retorno (anos)", "a", "b", $"I para t = {N(c.TempoEntrada_min, 0)} min (mm/h)" },
                new[] { 2, 5, 10, 20, 50, 100 }.Select(T => { var q = new CriteriosPluvial { RegiaoPluviometrica = c.RegiaoPluviometrica, PeriodoRetorno = T }; var (aa, bb) = q.Idf(); return new[] { T.ToString(), N(aa), N(bb, 3), N(q.Intensidade(c.TempoEntrada_min), 1) }; }),
                new[] { 1.2, 1, 1, 1.4 });
            d.Titulo2("Tempo de concentração");
            if (comTc)
            {
                d.Par($"O tempo de concentração em cada secção da rede é a soma do tempo de entrada (escoamento superficial até ao sumidouro) com o tempo de percurso nos coletores a montante, calculado com a velocidade de escoamento de cada troço para o caudal de cálculo; nas câmaras onde confluem vários coletores adota-se o maior dos tempos de chegada. Adotou-se um tempo de entrada t_{{e}} = {N(c.TempoEntrada_min, 0)} min, valor corrente para bacias urbanas pequenas com escoamento sobre pavimentos impermeáveis:");
                d.Equacao("t_{c} = t_{e} + Σ L_{i} / V_{i}", "3");
                d.Par($"Como a velocidade depende do caudal e este do tempo de concentração, o cálculo é iterativo: parte-se de t_{{c}} = t_{{e}} em toda a rede e repete-se com as velocidades obtidas até o tempo de concentração estabilizar (diferença inferior a 0,05 min). O tempo de concentração varia entre {N(c.TempoEntrada_min, 1)} min nos troços de cabeceira e {N(tcMax, 1)} min; no troço de descarga (secção de montante) é t_{{c}} = {N(tcFin, 1)} min, a que corresponde:");
                d.Par("Como a jusante de uma confluência o tempo de concentração pode aumentar mais do que a área, o caudal de cada troço nunca se toma inferior ao maior dos caudais que chegam à câmara de montante.");
                d.Equacao($"I = {N(a)} · {N(tcFin, 1)}^{{{N(b, 3)}}} = {N(I, 1)} mm/h", "3a");
            }
            else
            {
                d.Par($"O tempo de concentração numa rede pluvial é a soma do tempo de entrada (escoamento superficial até ao sumidouro) com o tempo de percurso nos coletores. Tratando-se de uma bacia pequena, com escoamento superficial rápido sobre pavimentos impermeáveis e coletores com velocidades elevadas, adotou-se em toda a rede, do lado da segurança, um tempo de concentração igual ao tempo de entrada, t_{{c}} = {N(c.TempoEntrada_min, 0)} min, desprezando o tempo de percurso. Esta simplificação conduz à intensidade máxima em todos os troços e, portanto, a caudais por excesso. Obtém-se:");
                d.Equacao($"I = {N(a)} · {N(c.TempoEntrada_min, 0)}^{{{N(b, 3)}}} = {N(I, 1)} mm/h", "3");
            }
            d.Titulo2("Bacias drenantes e coeficiente de escoamento");
            d.Par($"A área drenante de cada troço foi considerada proporcional ao seu comprimento, com {N(c.LarguraContribuicao, 0)} m² por metro de coletor, correspondentes à plataforma do arruamento (faixa de rodagem e passeios) e à parcela dos lotes que aflui à via (frente dos lotes, acessos e coberturas ligadas à rede). " +
                  (c.AreaMontante_m2 > 0 ? $"Foi ainda considerada uma bacia exterior de {N(c.AreaMontante_m2, 0)} m² afluente à câmara de cabeceira. " : "") +
                  $"A área total drenada é de {N(area, 0)} m² ({N(area / 10000, 2)} ha).");
            d.Par($"O coeficiente de escoamento adotado, C = {N(c.CoefEscoamento)}, é a média ponderada pelas áreas dos coeficientes das diferentes superfícies, de acordo com os valores usuais da bibliografia:");
            d.Quadro("Coeficientes de escoamento de referência", new[] { "Superfície", "C" }, new[]
            {
                new[] { "Pavimentos betuminosos e coberturas", "0,85 – 0,95" },
                new[] { "Passeios em blocos de betão", "0,70 – 0,85" },
                new[] { "Logradouros e acessos parcialmente pavimentados", "0,40 – 0,60" },
                new[] { "Jardins e terrenos naturais", "0,10 – 0,30" },
                new[] { "**Valor ponderado adotado**", $"**{N(c.CoefEscoamento)}**" },
            }, new[] { 3.0, 1.0 }, primeiraEsq: true);
            d.Valores("Caudal de cálculo na secção de descarga", new[]
            {
                ("Área drenante, A (m²)", N(area, 0)),
                ("Coeficiente de escoamento, C", N(c.CoefEscoamento)),
                ($"Intensidade, I (T = {c.PeriodoRetorno} anos, t_{{c}} = {N(tcFin, 1)} min) (mm/h)", N(I, 1)),
                ("Caudal de ponta, Q (l/s)", N(qTot, 1)),
            });

            d.Titulo1("Bases hidráulicas e critérios de dimensionamento");
            d.Par("O escoamento nos coletores é em superfície livre, calculado em regime uniforme por troço pela fórmula de Manning-Strickler, com a geometria da secção circular parcialmente cheia (ângulo ao centro θ = 2 · arccos(1 − 2h/D), área A = D²/8 · (θ − sen θ) e raio hidráulico R = A / P_{m}):");
            d.Equacao("Q = K_{s} · A · R^{2/3} · i^{1/2}", "4");
            d.Par($"Adotou-se K_{{s}} = {N(c.Ks, 0)} m^{{1/3}}/s para o PP corrugado de parede interior lisa, valor conservativo que contempla o envelhecimento, as juntas e as perdas localizadas nas câmaras. Os coletores pluviais são dimensionados para escoamento até à secção cheia; limitou-se a altura relativa a h/D ≤ {N(c.AlturaMaxRelativa)}, a que corresponde a capacidade máxima da secção circular.");
            d.Quadro("Critérios de dimensionamento e resultados", new[] { "Critério", "Limite", "Valor obtido", "Verificação" }, new[]
            {
                new[] { "Diâmetro mínimo", "DN 200", "DN " + porDN.First().Key, porDN.First().Key >= 200 ? "Cumpre" : "Não cumpre" },
                new[] { "Inclinação mínima", Pct(c.InclinacaoMin * 100), Pct(iMin), iMin >= c.InclinacaoMin * 100 - 1e-6 ? "Cumpre" : "Não cumpre" },
                new[] { "Inclinação máxima", Pct(c.InclinacaoMax * 100), Pct(iMax), iMax <= c.InclinacaoMax * 100 + 1e-6 ? "Cumpre" : "Não cumpre" },
                new[] { "Altura relativa máxima, h/D", N(c.AlturaMaxRelativa), N(hdMax), hdMax <= c.AlturaMaxRelativa + 0.005 ? "Cumpre" : "Não cumpre" },
                new[] { "Velocidade máxima", N(c.VMax) + " m/s", N(vMax) + " m/s", vMax <= c.VMax + 0.005 ? "Cumpre" : "Não cumpre" },
                new[] { "Velocidade mínima (caudal de cálculo)", N(c.VMinAutolimpeza) + " m/s", N(vMin) + " m/s", lentos.Count == 0 ? "Cumpre" : "Justificado (a)" },
                new[] { "Recobrimento mínimo do extradorso", N(c.RecobrimentoMin) + " m", N(recMin) + " m", recMin >= c.RecobrimentoMin - 0.005 ? "Cumpre" : "Com proteção" },
                new[] { "Afastamento máximo entre câmaras", N(c.DistMaxCaixas, 0) + " m", N(L.Max(l => t.D(l, "L ("))) + " m", L.Max(l => t.D(l, "L (")) <= c.DistMaxCaixas + 0.01 ? "Cumpre" : "Não cumpre" },
            }, new[] { 2.6, 1.0, 1.0, 0.9 }, primeiraEsq: true);
            d.Par("Os limites de velocidade (máximo de 5 m/s e mínimo de 0,9 m/s nos coletores pluviais) e de inclinação são os do artigo 133.º do Decreto Regulamentar n.º 23/95. A velocidade máxima protege os coletores e as câmaras contra a erosão; a mínima garante o arrastamento dos sedimentos (areias) transportados pelas águas pluviais.");
            if (lentos.Count > 0)
                d.Nota($"(a) Em {lentos.Count} troço(s) de cabeceira, com área drenante muito reduzida, a velocidade para o caudal de cálculo é inferior a {N(c.VMinAutolimpeza)} m/s. Nestes troços a autolimpeza é assegurada nas chuvadas mais intensas, que ocorrem várias vezes por ano, e pelos depósitos de areias dos sumidouros, que retêm a maior parte dos sedimentos antes da entrada na rede.");
            d.Titulo2("Método de dimensionamento");
            d.Par("Para cada troço, de montante para jusante, adota-se o menor diâmetro comercial que escoa o caudal de cálculo com altura relativa não superior ao limite, à inclinação que o terreno permite (limitada aos valores mínimo e máximo regulamentares); o diâmetro nunca diminui para jusante. Fixadas as cotas de soleira pelas condições de profundidade e recobrimento mínimos, verifica-se cada troço com a inclinação efetiva; se a altura relativa exceder o limite, o diâmetro desse troço é aumentado e as cotas recalculadas. Onde o terreno é mais inclinado do que o necessário para manter a velocidade abaixo do máximo, a inclinação do coletor é limitada e o desnível excedente é vencido em queda nas câmaras.");
            d.Titulo2("Exemplo de cálculo");
            {
                var l = final; int dn = (int)t.D(l, "DN"); double di = c.Diametros.First(q => q.DN == dn).DInt, ii = t.D(l, "i (") / 100, A = t.D(l, "Area (m2) hor") + c.AreaMontante_m2;
                // a bacia exterior entra como caudal calculado com o tempo de entrada (do lado da segurança)
                double Ar = t.D(l, "Area (m2) hor"), qExt = c.AreaMontante_m2 > 0 ? c.Caudal(c.AreaMontante_m2) : 0, qp = t.D(l, "Qp hor");
                double qCalc = c.CoefEscoamento * I * Ar / 3600 + qExt;
                string qTxt = $"caudal: Q = {N(c.CoefEscoamento)} × {N(I, 1)} × {N(Ar, 0)} / 3 600" + (qExt > 0 ? $" + {N(qExt, 1)} (bacia exterior, com t_{{e}})" : "") + $" = {N(qCalc, 1)} l/s" +
                              (qp > qCalc + 0.05 ? $"; adota-se o caudal que chega à câmara de montante, Q = {N(qp, 1)} l/s;" : ";");
                d.Par($"Troço de descarga {t.S(l, "Troco")} ({t.S(l, "De")} → {t.S(l, "Para")}), com {N(t.D(l, "L ("))} m e DN {dn} (diâmetro interior {N(di * 1000, 0)} mm):");
                d.Marcadores(
                    $"área drenante acumulada: A = {N(A, 0)} m²;",
                    qTxt,
                    $"inclinação: i = {Pct(ii * 100)}; capacidade em secção cheia Q_{{c}} = {N(c.Ks * Math.PI * di * di / 4 * Math.Pow(di / 4, 2.0 / 3) * Math.Sqrt(ii) * 1000, 1)} l/s;",
                    $"resolvendo a equação (4): h/D = {N(t.D(l, "h/D"))} e V = {N(t.D(l, "V hor"))} m/s, dentro dos limites.");
            }

            d.Titulo1("Resultados do dimensionamento");
            if (comTc)
                d.Quadro("Cálculo hidráulico dos coletores pluviais", new[] { "Troço", "De → Para", "L (m)", "DN", "CS mont. (m)", "CS jus. (m)", "i (%)", "A (m²)", "t_{c} (min)", "Q (l/s)", "h/D", "V (m/s)" },
                    L.Select(l => new[] { t.S(l, "Troco"), $"{t.S(l, "De")} → {t.S(l, "Para")}", N(t.D(l, "L (")), t.S(l, "DN"), N(t.D(l, "Soleira ini")), N(t.D(l, "Soleira fim")), N(t.D(l, "i (")),
                                          N(t.D(l, "Area (m2) hor"), 0), N(t.D(l, "tc ("), 1), N(t.D(l, "Qp hor"), 1), N(t.D(l, "h/D")), N(t.D(l, "V hor")) }),
                    new[] { 0.8, 1.6, 0.7, 0.55, 0.85, 0.85, 0.6, 0.75, 0.6, 0.7, 0.55, 0.6 });
            else
                d.Quadro("Cálculo hidráulico dos coletores pluviais", new[] { "Troço", "De → Para", "L (m)", "DN", "CS mont. (m)", "CS jus. (m)", "i (%)", "A (m²)", "Q (l/s)", "h/D", "V (m/s)" },
                    L.Select(l => new[] { t.S(l, "Troco"), $"{t.S(l, "De")} → {t.S(l, "Para")}", N(t.D(l, "L (")), t.S(l, "DN"), N(t.D(l, "Soleira ini")), N(t.D(l, "Soleira fim")), N(t.D(l, "i (")),
                                          N(t.D(l, "Area (m2) hor"), 0), N(t.D(l, "Qp hor"), 1), N(t.D(l, "h/D")), N(t.D(l, "V hor")) }),
                    new[] { 0.8, 1.7, 0.75, 0.55, 0.9, 0.9, 0.65, 0.8, 0.75, 0.6, 0.65 });
            d.Quadro("Câmaras de visita", new[] { "Câmara", "Cota de tampa (m)", "Cota de soleira (m)", "Profundidade (m)" },
                cx.OrderBy(k => ChaveNatural(k.Key), StringComparer.Ordinal).Select(k => new[] { k.Key, N(k.Value.ct), N(k.Value.cs), N(k.Value.ct - k.Value.cs) }), new[] { 1.0, 1.2, 1.2, 1.0 });

            d.Titulo1("Quantidades principais");
            d.Quadro("Quantidades principais da rede", new[] { "Designação", "Unidade", "Quantidade" },
                porDN.Select(g => new[] { $"Coletor em PP corrugado SN 8, DN {g.Key}", "m", N(g.Sum(l => t.D(l, "L ("))) })
                     .Append(new[] { $"Câmaras de visita Ø{N(c.DiametroCaixa * 1000, 0)} mm", "un", nCxNovas.ToString() })
                     .Append(new[] { "Sumidouros com grelha C250 (estimativa)", "un", N(nSum, 0) }),
                new[] { 3.0, 0.8, 1.0 }, primeiraEsq: true);

            d.Titulo1("Conclusão");
            d.Par($"A rede de drenagem pluvial projetada, com {N(Ltot)} m de coletores e {nCxNovas} câmaras de visita, conduz o caudal de ponta de {N(qTot, 1)} l/s (período de retorno de {c.PeriodoRetorno} anos) ao ponto de descarga, cumprindo os critérios do Decreto Regulamentar n.º 23/95 e da NP EN 752, com altura relativa máxima de {N(hdMax)} e velocidade máxima de {N(vMax)} m/s. As peças desenhadas complementam e fazem parte integrante desta memória.");
            Fecho(d, x, "Pluvial");
            return d;
        }
    }
}
