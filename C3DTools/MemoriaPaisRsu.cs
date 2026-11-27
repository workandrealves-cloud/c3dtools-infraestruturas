using System;
using System.IO;
using System.Linq;

namespace C3DTools
{
    public static partial class Memorias
    {
        // =====================================================================================================
        // PAISAGISMO
        // =====================================================================================================
        static Docx PaisagismoMem(Ctx x)
        {
            var f = Path.Combine(x.Pasta, Paisagismo.Csv);
            var q = TabelaCsv.Ler(f, 0); var z = TabelaCsv.Ler(f, 1); var s = TabelaCsv.Ler(f, 2); var ar = TabelaCsv.Ler(f, 3); var pr = TabelaCsv.Ler(f, 4);
            if (q == null || q.Linhas.Count == 0) return null;
            var c = CriteriosPaisagismo.Carregar(x.Pasta, out _, out _);
            string P(string n) => pr?.Linhas.FirstOrDefault(l => pr.S(l, "Parametro").StartsWith(n)) is string[] l ? pr.S(l, "Valor") : "–";
            double D(string n) => double.TryParse(P(n), System.Globalization.NumberStyles.Float, PT, out var v) ? v : double.NaN;
            var d = Novo(x, "Arquitetura paisagista – espaços verdes, arborização e rega");
            var Q = q.Linhas; var Z = z?.Linhas ?? new(); var S = s?.Linhas ?? new(); var AR = ar?.Linhas ?? new();
            double aEsp = D("Area de espacos verdes"), aMin = D("Area minima"), cons = D("Consumo anual");
            int nArv = Q.Where(l => q.S(l, "Tipo").StartsWith("Arvore")).Sum(l => (int)q.D(l, "Quantidade"));
            int nArr = Q.Where(l => q.S(l, "Local").StartsWith("Arruamento")).Sum(l => (int)q.D(l, "Quantidade"));

            d.Parte("I – MEMÓRIA DESCRITIVA");
            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "o projeto dos espaços verdes de utilização coletiva e da arborização dos arruamentos da operação, incluindo o plano de plantação, a preparação do terreno, a rede de rega e as condições de manutenção");
            string sitio = !string.IsNullOrWhiteSpace(x.M.Freguesia) && !x.M.Freguesia.StartsWith("(") ? $"da freguesia de {x.M.Freguesia}" : !string.IsNullOrWhiteSpace(x.M.Concelho) ? $"do concelho de {x.M.Concelho}" : "do local";
            d.Par($"O projeto de arquitetura paisagista procura integrar a operação na paisagem envolvente {sitio}, valorizando a estrutura ecológica local, a permeabilidade do solo e o conforto dos espaços públicos, com uma paleta vegetal autóctone ou mediterrânica de baixa exigência hídrica e de manutenção reduzida.");
            d.Titulo1("Enquadramento legal e normativo");
            d.Marcadores(
                "Decreto-Lei n.º 555/99, de 16 de dezembro (RJUE), na redação em vigor – cedências para espaços verdes e de utilização coletiva;",
                "Portaria n.º 216-B/2008, de 3 de março – parâmetros de dimensionamento das áreas destinadas a espaços verdes e de utilização coletiva, infraestruturas viárias e equipamentos;",
                "Lei n.º 59/2021, de 18 de agosto – regime jurídico de gestão do arvoredo urbano (seleção de espécies, plantação, condução e manutenção);",
                "Decreto-Lei n.º 92/2019, de 10 de julho – controlo, detenção, introdução e repovoamento de espécies exóticas, incluindo a lista nacional de espécies invasoras, nenhuma das quais é utilizada no projeto;",
                "Decreto-Lei n.º 163/2006, de 8 de agosto – acessibilidade dos espaços públicos (largura livre dos percursos pedonais);",
                "Plano Diretor Municipal e regulamentos municipais de espaços verdes e de arvoredo aplicáveis;",
                "Decreto Regulamentar n.º 23/95, de 23 de agosto – ligação da rede de rega à rede pública de distribuição de água, com dispositivos de proteção contra o retorno.");
            Regulamentos(d, x, "Paisagismo");
            d.Titulo1("Programa e áreas");
            string baseMin = P("Base da area minima") is string bm && bm != "–" ? bm : $"{N(c.AreaPorFogo, 0)} m² por fogo";
            d.Par(aEsp >= aMin
                ? $"A operação prevê {N(aEsp, 1)} m² de espaços verdes de utilização coletiva cedidos ao domínio municipal, valor superior ao mínimo de {N(aMin, 1)} m² resultante da aplicação da Portaria n.º 216-B/2008 ({baseMin}). Os espaços verdes concentram-se em parcelas contínuas, adjacentes aos arruamentos, o que favorece a sua utilização e a eficiência da manutenção."
                : $"A operação prevê {N(aEsp, 1)} m² de espaços verdes de utilização coletiva, abaixo do mínimo de {N(aMin, 1)} m² resultante da aplicação da Portaria n.º 216-B/2008 ({baseMin}). A diferença de {N(aMin - aEsp, 1)} m² terá de ser cedida noutro local ou compensada nos termos do regulamento municipal de taxas e compensações (artigo 44.º do RJUE).");
            d.Titulo1("Conceito e solução");
            d.Titulo2("Espaço verde de cedência");
            d.Par($"O espaço verde estrutura-se em três estratos: uma orla arbustiva com {N(c.FaixaArbustos, 1)} m de largura ao longo do limite, que define o espaço e o protege da via; um prado de sequeiro no interior, de gramíneas e leguminosas autóctones, sem rega e com corte apenas duas a três vezes por ano; e árvores dispostas segundo o eixo maior do espaço, em fila ou em quincôncio conforme a largura disponível, com compasso de {N(c.CompassoParque, 0)} m e afastadas pelo menos {N(c.RecuoArvores, 1)} m do limite, alternando espécies de folha persistente e caduca para garantir sombra no verão e insolação no inverno.");
            d.Titulo2("Arborização dos arruamentos");
            d.Par($"A arborização dos arruamentos foi prevista nos passeios em que, descontada a caldeira ({N(c.Caldeira, 2)} × {N(c.Caldeira, 2)} m), se mantém a largura livre mínima de {N(c.LarguraLivre, 2)} m do percurso pedonal acessível. As árvores implantam-se no lado oposto aos lotes, livre das redes enterradas de água, gás, eletricidade e telecomunicações, com compasso de {N(c.Compasso, 0)} m, afastadas pelo menos {N(c.AfastColunas, 0)} m das colunas de iluminação e {N(c.AfastExtremos, 0)} m dos entroncamentos, para não prejudicar a visibilidade.");
            if (AR.Count > 0) d.Quadro("Arborização por arruamento", new[] { "Arruamento", "Passeio (m)", "Solução", "Árvores" }, AR.Select(l => new[] { ar.S(l, "Arruamento"), ar.S(l, "Passeio"), ar.S(l, "Solucao"), ar.S(l, "Arvores") }), new[] { 1.0, 0.9, 3.4, 0.7 });
            d.Titulo2("Paleta vegetal");
            d.Par("As espécies foram escolhidas pela adaptação ao clima mediterrânico de influência atlântica e aos solos locais, pela baixa necessidade hídrica, pelo valor ecológico (alimento e abrigo para a fauna, polinizadores) e pela ausência de problemas de alergenicidade elevada ou de raízes agressivas nos pavimentos. Não é utilizada nenhuma espécie da lista nacional de espécies invasoras.");
            d.Quadro("Plano de plantação – espécies e quantidades", new[] { "Código", "Espécie", "Dimensão", "Quantidade", "Local" }, Q.Select(l => new[] { q.S(l, "Codigo"), q.S(l, "Especie"), q.S(l, "Dimensao"), $"{q.S(l, "Quantidade")} {q.S(l, "Unidade").Replace("m2", "m²")}", q.S(l, "Local") }), new[] { 0.6, 2.6, 1.6, 0.9, 1.3 });
            d.Titulo1("Execução");
            d.Titulo2("Preparação do terreno");
            d.Par("Antes de qualquer movimento de terras será decapada e armazenada em pargas a terra vegetal existente, para reutilização. Nas zonas a plantar, o terreno será descompactado até 0,40 m de profundidade e regularizado, aplicando-se uma camada de terra vegetal de 0,20 m no prado e de 0,30 m nos maciços arbustivos, com incorporação de corretivo orgânico (3 kg/m²) e adubação de fundo de acordo com a análise do solo.");
            d.Titulo2("Plantação e sementeira");
            d.Par("As árvores serão plantadas em covas de 1,0 × 1,0 × 1,0 m, cheias com terra vegetal fertilizada, com tutoragem tripla e rega de instalação, em exemplares bem conformados, com flecha intacta e sistema radicular equilibrado; nas caldeiras dos passeios será aplicada grelha ou pavimento permeável e barreira anti-raiz. Os arbustos serão plantados em covas de 0,40 × 0,40 × 0,40 m, nas densidades indicadas, com cobertura do solo por casca de pinheiro (0,05 m). A sementeira do prado será feita no outono, com 30 g/m² de mistura de sementes, seguida de rolagem. A plantação decorrerá entre novembro e março, fora dos períodos de geada e de solo encharcado.");
            d.Titulo2("Manutenção");
            d.Par("Durante o período de garantia (dois anos) o empreiteiro assegura a rega, as retanchas, a manutenção das tutorias, as mondas e a poda de formação, de acordo com as boas práticas da Lei n.º 59/2021 (proibição de rolagens e de podas drásticas). A partir da receção, os espaços verdes integram a gestão municipal.");
            Obra(d, "rede de rega dos espaços verdes");

            d.Parte("II – MEMÓRIA JUSTIFICATIVA – REDE DE REGA");
            d.Titulo1("Necessidades hídricas");
            d.Par("As necessidades de água foram estimadas pelo método WUCOLS (Water Use Classification of Landscape Species), a partir da evapotranspiração de referência mensal e de um coeficiente de jardim que traduz a espécie, a densidade de plantação e o microclima:");
            d.Equacao("K_{L} = k_{s} · k_{d} · k_{mc}", "1");
            d.Equacao("ET_{L} = K_{L} · ET_{o}", "2");
            d.Equacao("N = max(0; ET_{L} · n_{dias} − f · P) · A / η", "3");
            d.Variaveis(("k_{s}", "fator de espécie (média ponderada de cada hidrozona);"), ("k_{d}, k_{mc}", $"fatores de densidade ({N(c.Kd, 1)}) e de microclima ({N(c.Kmc, 1)});"), ("ET_{o}", "evapotranspiração de referência (mm/dia);"),
                        ("P, f", $"precipitação mensal (mm) e fração efetiva ({N(c.FracaoEfetiva, 2)});"), ("A", "área regada (m²);"), ("η", $"eficiência da rega gota-a-gota ({N(c.Eficiencia, 2)})."));
            d.Quadro("Dados climáticos de referência", new[] { "Mês", "J", "F", "M", "A", "M", "J", "J", "A", "S", "O", "N", "D" },
                new[] { new[] { "ETo (mm/dia)" }.Concat(c.ETo.Select(v => N(v, 1))).ToArray(), new[] { "P (mm)" }.Concat(c.Precipitacao.Select(v => N(v, 0))).ToArray() });
            if (Z.Count > 0)
            {
                d.Quadro("Hidrozonas e necessidades no mês de ponta", new[] { "Hidrozona", "Área (m²)", "KL", "Água (l/dia)", "Emissores", "Q (l/h)", "Tempo (min)" },
                    Z.Select(l => new[] { z.S(l, "Hidrozona"), N(z.D(l, "Area"), 1), N(z.D(l, "KL"), 2), N(z.D(l, "Necessidade"), 0), z.S(l, "Emissores"), N(z.D(l, "Caudal"), 0), N(z.D(l, "Tempo"), 0) }));
                d.Quadro("Consumo mensal de água de rega (m³)", new[] { "Hidrozona", "J", "F", "M", "A", "M", "J", "J", "A", "S", "O", "N", "D", "Ano" },
                    Z.Select(l => new[] { z.S(l, "Hidrozona") }.Concat(new[] { "Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez" }.Select(m => N(z.D(l, m), 1))).Append(N(z.D(l, "Anual"), 1)).ToArray()));
            }
            d.Titulo1("Rede de rega");
            d.Par($"A rede será alimentada a partir da rede pública de abastecimento, numa caixa de rega com contador, válvula de seccionamento, válvula anti-retorno (proteção contra a contaminação da rede pública), filtro de malha e redutor de pressão, e um programador alimentado a bateria com sensor de chuva. A distribuição faz-se em PEAD {P("Conduta principal").Replace("PEAD ", "Ø")} mm (PN 10) e por linhas gotejadoras de PEAD Ø16 mm com gotejadores autocompensantes de {N(c.CaudalGotejador, 1)} l/h, espaçados {N(c.EspGotejadores, 2)} m, enterradas sob a cobertura de casca nos maciços e em anel em torno de cada árvore ({c.GotejadoresArvore} gotejadores por árvore). O prado de sequeiro não é regado.");
            if (S.Count > 0) d.Quadro("Setores de rega", new[] { "Setor", "Hidrozona", "Caudal (l/s)", "Tempo no mês de ponta (min)" }, S.Select(l => new[] { s.S(l, "Setor"), s.S(l, "Hidrozona"), N(s.D(l, "Caudal"), 3), N(s.D(l, "Tempo"), 0) }));
            d.Par($"O consumo anual estimado é de {N(cons, 0)} m³, concentrado entre maio e setembro, o que corresponde a uma solução de baixa exigência hídrica. Após o período de instalação (dois a três anos) a rega das árvores e dos arbustos poderá ser progressivamente reduzida, mantendo-se apenas como rega de apoio nos períodos de seca.");
            d.Titulo1("Disposições finais");
            Omissos(d);
            Fecho(d, x, "Paisagismo");
            return d;
        }

        // =====================================================================================================
        // RESÍDUOS URBANOS
        // =====================================================================================================
        static Docx RsuMem(Ctx x)
        {
            var f = Path.Combine(x.Pasta, Rsu.Csv);
            var t = TabelaCsv.Ler(f, 0); var dl = TabelaCsv.Ler(f, 1); var cr = TabelaCsv.Ler(f, 2); var pt = TabelaCsv.Ler(f, 3);
            if (t == null || t.Linhas.Count == 0) return null;
            var c = CriteriosRsu.Carregar(x.Pasta, out _, out _);
            var cv = CriteriosViaria.Carregar(x.Pasta, out _, out _);
            var d = Novo(x, "Resíduos sólidos urbanos");
            var T = t.Linhas; var DL = dl?.Linhas ?? new(); var CR = cr?.Linhas ?? new(); var p = pt?.Linhas.FirstOrDefault();
            string via = p == null ? "–" : pt.S(p, "Via"); string nomeVia = cv.Vias?.FirstOrDefault(v => v.Eixo == via)?.NomeVia is string nv && nv != "" ? nv : via;
            double hab = pt == null ? 0 : pt.Linhas.Sum(l => pt.D(l, "Habitantes")), kg = pt == null ? 0 : pt.Linhas.Sum(l => pt.D(l, "Producao")), comp = pt == null ? 0 : pt.Linhas.Sum(l => pt.D(l, "Compostagem"));
            bool tudo = CR.All(l => cr.S(l, "Verificacao") != "Não verifica");

            d.Parte("I – MEMÓRIA DESCRITIVA E JUSTIFICATIVA");
            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "a definição do sistema de deposição dos resíduos urbanos produzidos nos lotes: estimativa da produção, dimensionamento dos equipamentos de deposição indiferenciada e seletiva e localização do ponto de recolha, a submeter a parecer da entidade gestora do serviço de recolha");
            d.Titulo1("Enquadramento legal e normativo");
            d.Marcadores(
                "Decreto-Lei n.º 102-D/2020, de 10 de dezembro – regime geral da gestão de resíduos (RGGR), incluindo a recolha seletiva de biorresíduos e a hierarquia de gestão de resíduos;",
                "Plano Estratégico para os Resíduos Urbanos (PERSU 2030);",
                "Regulamento de serviço de gestão de resíduos urbanos da entidade gestora do município e respetivas normas técnicas para equipamentos de deposição em operações urbanísticas;",
                "EN 840 – contentores móveis para resíduos; EN 13071 – contentores de superfície e enterrados para recolha seletiva;",
                "Decreto-Lei n.º 163/2006, de 8 de agosto – acessibilidade do percurso até aos equipamentos de deposição.");
            Regulamentos(d, x, "RSU");
            d.Titulo1("Estimativa da produção de resíduos");
            d.Par($"A operação prevê {x.Fogos} ({Extenso(x.Fogos)}) fogos de {x.M.Uso}, a que corresponde uma população de {N(hab, 0)} habitantes. Adotando uma capitação de {N(c.Capitacao, 2)} kg/hab/dia, a produção diária estimada é de {N(kg, 1)} kg de resíduos urbanos, repartida pelas frações de acordo com a composição média dos resíduos urbanos em Portugal.");
            if (c.CompostagemDomestica && comp > 0)
                d.Par($"Tratando-se de moradias com logradouro, prevê-se a compostagem doméstica dos biorresíduos (restos de cozinha e resíduos verdes) em compostor próprio em cada lote, em linha com a obrigação de recolha seletiva ou de separação e reciclagem na origem dos biorresíduos do RGGR; admitindo que metade desta fração é efetivamente compostada, desviam-se cerca de {N(comp, 1)} kg/dia da deposição indiferenciada.");
            d.Equacao("V = P · p_{i} / ρ_{i} · T_{i}", "1");
            d.Equacao("N = ⌈ V / (C · f_{e}) ⌉", "2");
            d.Variaveis(("V", "volume a armazenar entre recolhas (m³);"), ("P", "produção diária (kg/dia);"), ("p_{i}, ρ_{i}", "peso da fração (%) e massa volúmica no contentor (kg/m³);"), ("T_{i}", "intervalo entre recolhas (dias);"), ("C, f_{e}", $"capacidade do contentor (m³) e taxa de enchimento admissível ({N(c.Enchimento, 2)})."));
            d.Quadro("Produção e dimensionamento dos equipamentos", new[] { "Fração", "%", "kg/dia", "ρ (kg/m³)", "Recolha (dias)", "V (m³)", "Contentor", "N.º" },
                T.Select(l => new[] { t.S(l, "Fracao"), t.S(l, "Percentagem"), N(t.D(l, "Producao"), 1), t.S(l, "Massa"), t.S(l, "Intervalo"), N(t.D(l, "Volume por"), 2), $"{t.S(l, "Capacidade")} l", t.S(l, "Numero") }), new[] { 2.0, 0.5, 0.7, 0.8, 0.8, 0.7, 0.8, 0.5 });
            int nPts = pt?.Linhas.Count ?? 1;
            if (nPts <= 1) d.Par("O equipamento resultante – um contentor de indiferenciados e um ecoponto com os três contentores da recolha seletiva multimaterial (papel e cartão, embalagens e vidro) – corresponde ao conjunto mínimo de um ponto de recolha, com folga para a evolução da produção e das taxas de separação.");
            else d.Par($"Para que nenhum lote fique a mais de {N(c.DistMax, 0)} m de um ponto de recolha, o equipamento reparte-se por {nPts} ({Extenso(nPts)}) pontos de recolha, cada um com um contentor de indiferenciados e um ecoponto dimensionados para a população que serve; o quadro indica o total de equipamentos.");
            d.Titulo1(nPts > 1 ? "Localização dos pontos de recolha" : "Localização do ponto de recolha");
            if (nPts > 1) d.Quadro("Pontos de recolha", new[] { "Ponto", "Arruamento", "Km", "Habitantes servidos" },
                pt.Linhas.Select(l => new[] { pt.S(l, "Ponto"), cv.Vias?.FirstOrDefault(v => v.Eixo == pt.S(l, "Via"))?.NomeVia is string nv2 && nv2 != "" ? nv2 : pt.S(l, "Via"), pt.S(l, "Km"), N(pt.D(l, "Habitantes"), 0) }));
            d.Par($"A localização foi determinada pela análise de todas as posições possíveis ao longo dos arruamentos (de 2 em 2 m), avaliando para cada uma a distância pedonal a cada um dos lotes, a inclinação longitudinal da via, o raio em planta, o afastamento aos entroncamentos e a intensidade de tráfego da via, de forma a garantir a comodidade dos utilizadores e a segurança das operações de recolha. {(nPts > 1 ? $"Os pontos escolhidos situam-se nos arruamentos indicados no quadro anterior, cada um" : $"O ponto escolhido situa-se em {nomeVia},")} numa baia própria de {N(c.BaiaComprimento, 1)} × {N(c.BaiaLargura, 1)} m, contígua à faixa de rodagem e acessível pelo passeio, que permite a recolha sem ocupação da via de circulação.");
            d.Quadro("Verificação dos critérios de localização", new[] { "Critério", "Limite", "Valor", "Verificação" }, CR.Select(l => new[] { cr.S(l, "Criterio"), cr.S(l, "Limite"), cr.S(l, "Valor"), cr.S(l, "Verificacao") }), new[] { 2.6, 1.1, 1.1, 1.1 });
            if (nPts > 1) d.Quadro("Distância pedonal de cada lote ao ponto de recolha que o serve", new[] { "Lote", "Ponto", "Distância (m)", "Verificação" }, DL.Select(l => new[] { dl.S(l, "Lote"), dl.S(l, "Ponto"), N(dl.D(l, "Distancia"), 0), dl.S(l, "Verifica") == "Sim" ? "Verifica" : "Não verifica" }));
            else d.Quadro("Distância pedonal de cada lote ao ponto de recolha", new[] { "Lote", "Distância (m)", "Verificação" }, DL.Select(l => new[] { dl.S(l, "Lote"), N(dl.D(l, "Distancia"), 0), dl.S(l, "Verifica") == "Sim" ? "Verifica" : "Não verifica" }));
            d.Par(tudo
                ? "A localização proposta cumpre todos os critérios considerados."
                : "Não existindo, na área da operação, nenhuma posição que cumpra simultaneamente todos os critérios, foi adotada a localização menos desfavorável, que privilegia a segurança da recolha e a acessibilidade; os desvios identificados no quadro deverão ser apreciados pela entidade gestora.");
            d.Titulo1("Características dos equipamentos e da baia");
            d.Par("O contentor de indiferenciados será de quatro rodas, em polietileno de alta densidade, com tampa e pedal, conforme a EN 840; o ecoponto será de superfície, do modelo adotado pela entidade gestora, conforme a EN 13071, com as cores normalizadas (azul, amarelo e verde). A baia terá pavimento em betão com acabamento antiderrapante e pendente de 1 a 2 % para a drenagem, lancil rampeado para o acesso dos contentores e batentes que impeçam a sua deslocação, e ficará iluminada pela rede de iluminação pública.");
            d.Titulo1("Disposições finais");
            Omissos(d);
            Fecho(d, x, "RSU");
            return d;
        }
    }
}
