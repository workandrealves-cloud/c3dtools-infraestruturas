using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace C3DTools
{
    public static partial class Memorias
    {
        /// Memória da rede de drenagem de águas residuais domésticas (Esgotos_verificacao.csv + C3DTools_esgotos.json).
        static Docx Drenagem(Ctx x)
        {
            var t = TabelaCsv.Ler(Path.Combine(x.Pasta, "Esgotos_verificacao.csv"));
            if (t == null || t.Linhas.Count == 0) return null;
            var c = CriteriosEsgotos.Carregar(x.Pasta, out _, out _);
            string ent = !string.IsNullOrWhiteSpace(x.M.EntidadeGestora) ? x.M.EntidadeGestora : c.EntidadeLigacao;
            var d = Novo(x, "Rede de drenagem de águas residuais domésticas");

            // ---------------- dados da rede
            var L = t.Linhas;
            int nCol = L.Select(l => t.S(l, "Coletor")).Distinct().Count();
            double Ltot = L.Sum(l => t.D(l, "L ("));
            var porDN = L.GroupBy(l => (int)t.D(l, "DN")).OrderBy(g => g.Key).ToList();
            // caixas: cota de tampa (rasante) e soleira mínima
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
            double vHmax = L.Max(l => t.D(l, "V hor")), vImin = L.Min(l => t.D(l, "V ini")), hdMax = L.Max(l => t.D(l, "h/D"));
            double recMin = L.Min(l => Math.Min(t.D(l, "Recobr. ini"), t.D(l, "Recobr. fim")));
            double cotaMin = cx.Min(k => k.Value.ct), cotaMax = cx.Max(k => k.Value.ct);
            var final = L.Last(l => t.S(l, "Coletor") == "1");
            var princ = L.Where(l => t.S(l, "Coletor") == "1").ToList();
            var quedas = L.Where(l => t.S(l, "Verifica").Contains("queda")).ToList();
            var baixas = L.Where(l => t.D(l, "V ini") < c.VMinAutolimpeza - 1e-6).ToList();
            double P = c.PopulacaoHorizonte, P0 = c.PopulacaoInicio;
            double qmed = P * c.Capitacao_l_hab_dia * c.FatorAfluencia / 86400, fp = 1.5 + 60 / Math.Sqrt(P);
            double qinf = c.FatorInfiltracao * qmed, qp = fp * qmed + qinf;
            double qmed0 = P0 * c.Capitacao_l_hab_dia * c.FatorAfluencia / 86400, fp0 = 1.5 + 60 / Math.Sqrt(P0);
            string ligNome = t.S(final, "Para");
            double solLig = t.D(final, "Soleira fim");

            // =====================================================================================
            d.Parte("I – MEMÓRIA DESCRITIVA");

            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "a conceção, o dimensionamento hidráulico e a definição das condições de execução da rede pública de drenagem de águas residuais domésticas que servirá os lotes e arruamentos da operação");
            d.Par($"A rede projetada destina-se exclusivamente à recolha e transporte das águas residuais domésticas produzidas nos lotes, e será integrada, após receção, no sistema público gerido pela entidade gestora ({ent}), à qual compete a aprovação do projeto e a fiscalização da ligação à rede existente. " +
                  "A drenagem de águas pluviais é objeto de memória própria: adota-se um sistema separativo, pelo que as águas pluviais dos arruamentos e dos lotes não poderão, em caso algum, ser encaminhadas para a rede doméstica, " +
                  "em cumprimento do princípio de separação de efluentes consagrado no Regulamento Geral dos Sistemas Públicos e Prediais de Distribuição de Água e de Drenagem de Águas Residuais.");
            d.Par("O presente documento está organizado em duas partes. Na primeira (memória descritiva) caracteriza-se o local, enuncia-se o enquadramento legal e normativo e descreve-se a solução adotada, os materiais e as condições de execução e de ensaio. " +
                  "Na segunda (memória justificativa) apresentam-se as bases teóricas e os critérios de dimensionamento, o método de cálculo, os resultados troço a troço e a verificação explícita de cada condição regulamentar.");

            d.Titulo1("Enquadramento legal, normativo e documentos de referência");
            d.Par("O projeto foi elaborado no respeito pela legislação e regulamentação em vigor, das quais se destacam:");
            d.Marcadores(
                "Decreto Regulamentar n.º 23/95, de 23 de agosto – Regulamento Geral dos Sistemas Públicos e Prediais de Distribuição de Água e de Drenagem de Águas Residuais (RGSPPDADAR), referência principal para os critérios de dimensionamento e de conceção;",
                "Decreto-Lei n.º 194/2009, de 20 de agosto, na redação em vigor – regime jurídico dos serviços municipais de abastecimento público de água, de saneamento de águas residuais e de gestão de resíduos urbanos;",
                "Decreto-Lei n.º 152/97, de 19 de junho, na redação em vigor – recolha, tratamento e descarga de águas residuais urbanas (transposição da Diretiva 91/271/CEE);",
                "Lei n.º 58/2005, de 29 de dezembro (Lei da Água), na redação em vigor;",
                "Decreto-Lei n.º 555/99, de 16 de dezembro (Regime Jurídico da Urbanização e da Edificação), na redação em vigor, e Portaria n.º 113/2015, de 22 de abril, relativa aos elementos instrutórios dos procedimentos;",
                $"Regulamento de serviço de drenagem de águas residuais da entidade gestora ({ent}) e respetivas especificações técnicas e pormenores-tipo;",
                "Decreto n.º 41821, de 11 de agosto de 1958 (Regulamento de Segurança no Trabalho da Construção Civil) e Decreto-Lei n.º 273/2003, de 29 de outubro (condições de segurança e saúde em estaleiros temporários ou móveis), no que respeita à abertura e entivação de valas.");
            d.Par("No plano normativo, consideraram-se em particular:");
            d.Marcadores(
                "NP EN 752 – Sistemas de drenagem e de saneamento no exterior de edifícios: gestão de sistemas de drenagem;",
                "NP EN 1610 – Construção e ensaio de coletores de águas residuais;",
                "EN 1401-1 – Sistemas de tubagens em plástico para saneamento enterrado sem pressão: policloreto de vinilo não plastificado (PVC-U);",
                "EN 476 – Requisitos gerais para componentes utilizados em coletores de águas residuais;",
                "NP EN 1917 – Câmaras de visita e câmaras de inspeção de betão simples, betão reforçado com fibras de aço e betão armado;",
                "NP EN 124 – Dispositivos de fecho para zonas de circulação utilizadas por peões e veículos;",
                "NP EN 206 – Betão: especificação, desempenho, produção e conformidade.");
            d.Par("Como referências técnicas de base para as formulações hidráulicas adotadas recorreu-se à bibliografia de referência da especialidade, nomeadamente: Lencastre, A. – Hidráulica Geral; Quintela, A. C. – Hidráulica (Fundação Calouste Gulbenkian); " +
                  "Matos, J. S. – Ambiente e Saneamento: Sistemas de Drenagem Urbana (IST Press); e Chow, V. T. – Open-Channel Hydraulics. As exigências de qualidade dos materiais e de execução seguem as especificações e recomendações do LNEC aplicáveis e as normas portuguesas e europeias harmonizadas acima indicadas.");

            Regulamentos(d, x, "Esgotos");
            d.Titulo1("Caracterização do local e condicionantes");
            bool comQuedas = L.Any(l => t.D(l, "Queda") > 0.005);
            double iMedia = Ltot > 0 ? (cotaMax - cotaMin) / Ltot : 0;
            d.Par($"A área de intervenção desenvolve-se entre as cotas {N(cotaMin)} m e {N(cotaMax)} m ao longo dos eixos das redes, o que corresponde a um desnível de {N(cotaMax - cotaMin)} m. " +
                  (comQuedas
                    ? "A topografia é marcadamente inclinada, condicionando o traçado altimétrico dos coletores: nos troços em que o terreno excede a inclinação admissível, os coletores são assentes com a inclinação máxima compatível com os limites de velocidade e o desnível remanescente é vencido em quedas guiadas nas câmaras de visita."
                    : iMedia < 0.01
                      ? "A topografia é praticamente plana, pelo que a inclinação dos coletores é imposta pelos mínimos regulamentares e pelas condições de autolimpeza, com o consequente aumento da profundidade para jusante."
                      : "A topografia permite assentar os coletores com inclinações próximas das do terreno, sem necessidade de quedas nas câmaras de visita."));
            bool elevatoria = c.CotaLigacao != null && solLig < c.CotaLigacao.Value - 0.01;
            d.Par($"A ligação ao sistema público existente será efetuada na câmara {ligNome}. " +
                  (c.CotaLigacao != null
                    ? elevatoria
                      ? $"A entidade gestora ({ent}) indicou para a ligação a cota de soleira de {N(c.CotaLigacao.Value)} m. Com o recobrimento mínimo regulamentar, a rede chega ao ponto de ligação à cota {N(solLig)} m, {N(c.CotaLigacao.Value - solLig)} m abaixo da indicada, pelo que a ligação gravítica não é possível: prevê-se uma estação elevatória junto da câmara {ligNome}, a dimensionar em projeto próprio e a acordar com a entidade gestora, ou outro ponto de ligação."
                      : $"A entidade gestora ({ent}) indicou para a ligação a cota de soleira de {N(c.CotaLigacao.Value)} m, valor que foi imposto no cálculo como condição de fronteira de jusante: toda a rede foi verificada de forma a chegar ao ponto de ligação a cota igual ou superior à indicada, garantindo-se o escoamento gravítico sem necessidade de elevação."
                    : "Na ausência de indicação da cota de soleira pela entidade gestora, a cota de ligação resulta do próprio cálculo e deverá ser confirmada em obra por sondagem prévia à câmara existente, antes do início da construção da rede."));
            d.Par("Antes do início dos trabalhos deverá proceder-se à localização exata, por sondagens manuais, de todas as infraestruturas existentes que possam interferir com as valas (águas, gás, eletricidade, telecomunicações e drenagem pluvial), confirmando as cotas e posições cadastrais.");

            d.Titulo1("Descrição da solução adotada");
            d.Titulo2("Conceção geral");
            d.Par($"A rede projetada é do tipo separativo e funciona integralmente em regime gravítico, em superfície livre. É constituída por {nCol} ({Extenso(nCol)}) coletor(es), com uma extensão total de {N(Ltot)} m, " +
                  $"e por {nCxNovas} câmaras de visita, numeradas de jusante para montante com o prefixo {c.PrefixoCaixa} seguido do número do coletor e da ordem da câmara (a {c.PrefixoCaixa}1.1, no fim do coletor 1, é a câmara existente da rede pública onde se faz a ligação). " +
                  "Os coletores desenvolvem-se sob a faixa de rodagem, sensivelmente ao eixo dos arruamentos, o que permite servir com ramais de comprimento reduzido os lotes de ambos os lados e manter afastamentos adequados às restantes redes enterradas.");
            if (nCol > 1)
                d.Par("O coletor 1 é o coletor principal, que conduz os efluentes até ao ponto de ligação à rede pública; os restantes coletores são afluentes, entregando o seu caudal numa câmara do coletor recetor. " +
                      "Nessas câmaras de ligação a soleira de chegada do afluente nunca fica abaixo da soleira de saída do recetor, de forma a evitar o refluxo e a deposição de sólidos.");
            d.Par($"Os ramais de ligação dos lotes serão executados em tubagem de PVC-U, com diâmetro mínimo DN 125 e inclinação não inferior a 1 %, ligando às câmaras de ramal a instalar no limite de cada lote, no domínio público, e destas ao coletor através de câmara de visita ou de forquilha a 45° no sentido do escoamento, conforme pormenor-tipo da entidade gestora.");
            d.Titulo2("Traçado em planta e em perfil");
            d.Par($"O traçado em planta acompanha os eixos dos arruamentos. As câmaras de visita foram implantadas em todos os pontos de mudança de direção, de inclinação e de diâmetro, nas confluências de coletores e, nos alinhamentos retos, com afastamentos não superiores a {N(c.DistMaxCaixas, 0)} m, de forma a permitir a inspeção e a limpeza da rede com os meios usuais.");
            d.Par($"O traçado altimétrico, sempre descendente no sentido do escoamento, foi definido de forma a cumprir simultaneamente o recobrimento mínimo de {N(c.RecobrimentoMin)} m sobre o extradorso das tubagens, a profundidade mínima de {N(c.ProfundidadeMin)} m da soleira nas câmaras (que garante a ligação gravítica dos ramais prediais) e as inclinações regulamentares, minimizando o volume de escavação. " +
                  $"As inclinações adotadas variam entre {Pct(iMin)} e {Pct(iMax)}, e as profundidades das câmaras entre {N(prof.Min())} m e {N(prof.Max())} m.");
            if (quedas.Count > 0)
                d.Par($"Em {quedas.Count} câmara(s) o desnível entre a chegada e a saída excede {N(c.QuedaGuiadaAcimaDe)} m, pelo que se preveem quedas guiadas (tubo de queda exterior ou interior com curva de pé), evitando a queda livre do efluente sobre a soleira, a erosão da banqueta e a libertação de gases.");
            d.Titulo2("Câmaras de visita");
            d.Par($"As câmaras de visita serão circulares, com diâmetro interior de {N(c.DiametroCaixa * 1000, 0)} mm, constituídas por base pré-fabricada ou betonada in situ, anéis pré-fabricados de betão conformes à NP EN 1917, com juntas estanques por anel de elastómero, cone excêntrico de redução e laje de cobertura. " +
                  "A soleira será executada em meia-cana com a forma da secção dos coletores e as banquetas terão inclinação mínima de 10 % para o canal. Serão dotadas de degraus em aço revestido a polipropileno, com espaçamento regular de 0,30 m.");
            d.Par("Os dispositivos de fecho serão em ferro fundido dúctil, classe D400 segundo a NP EN 124 sob a faixa de rodagem (C250 nas bermas e passeios), com abertura útil mínima de 600 mm, aro circular, junta de amortecimento e inscrição identificativa da rede doméstica e da entidade gestora.");
            d.Titulo2("Materiais");
            d.Par($"Os coletores serão em PVC-U compacto de parede lisa, conforme a EN 1401-1, de rigidez anelar SN 8 (8 kN/m²), com junta autoblocante por anel de estanquidade, nos diâmetros {string.Join(", ", porDN.Select(g => "DN " + g.Key))}. " +
                  "A escolha do PVC-U justifica-se pela reduzida rugosidade e elevada durabilidade face a efluentes domésticos e à agressividade do gás sulfídrico, pela estanquidade das juntas e pela facilidade de manuseamento em valas de pequena largura; a rigidez SN 8 é adequada a recobrimentos entre 1,0 m e cerca de 6 m sob tráfego rodoviário, nas condições de assentamento definidas.");
            d.Par("Nas ligações às câmaras serão utilizadas peças de ligação com junta elástica (manguito de passagem com areia aderente ou junta de vedação de borracha), de forma a absorver assentamentos diferenciais e garantir a estanquidade.");

            d.Titulo1("Condições de execução");
            d.Titulo2("Abertura de valas e entivação");
            d.Par("As valas serão abertas com paredes verticais e largura mínima, ao nível do extradorso, igual ao diâmetro exterior do coletor acrescido de 0,40 m (NP EN 1610), não inferior a 0,60 m. A escavação deverá ser conduzida de jusante para montante, permitindo o escoamento natural de águas de infiltração e a imediata entrada em serviço dos troços concluídos.");
            d.Par("Para profundidades superiores a 1,20 m, ou sempre que a natureza do terreno o exija, as paredes das valas serão entivadas, nos termos do Regulamento de Segurança no Trabalho da Construção Civil; os produtos da escavação serão depositados a distância do bordo da vala não inferior a metade da sua profundidade, com o mínimo de 0,60 m. Deverão ser mantidas as condições de drenagem do fundo das valas, recorrendo a esgoto a montante ou a bombagem se necessário.");
            d.Titulo2("Assentamento e aterro");
            d.Par("O fundo da vala será regularizado e compactado, sendo os coletores assentes sobre uma almofada de areia ou pó de pedra com 0,10 m de espessura mínima, garantindo apoio contínuo em todo o comprimento (os abocardamentos serão alojados em nichos abertos na almofada). " +
                  "O envolvimento será executado com o mesmo material, compactado manualmente por camadas de 0,10 m de ambos os lados do tubo, até 0,15 m acima do extradorso. O restante aterro será executado com solos selecionados dos produtos de escavação, isentos de pedras de dimensão superior a 0,10 m e de matéria orgânica, compactados por camadas de 0,20 m a 95 % do ensaio Proctor modificado, até à base do pavimento.");
            d.Par("A 0,25–0,30 m acima do extradorso dos coletores será colocada uma fita de sinalização plástica de cor castanha com a inscrição «Rede de Esgotos», destinada a assinalar a presença da tubagem em futuras intervenções.");
            d.Par($"Onde, por condicionamentos locais, não seja possível garantir o recobrimento mínimo de {N(c.RecobrimentoMin)} m sob a faixa de rodagem, os coletores serão protegidos por envolvimento em betão C16/20 com 0,10 m de espessura mínima, ou por laje de distribuição de cargas.");
            d.Titulo2("Ensaios e receção");
            d.Par("Todos os troços de coletor, incluindo as câmaras de visita e os ramais, serão ensaiados à estanquidade antes do aterro definitivo, de acordo com a NP EN 1610, por um dos métodos aí previstos: ensaio com ar (método L) ou ensaio com água (método W). " +
                  "No ensaio com água, a tubagem é cheia até à cota do terreno da câmara de montante, com pressão de ensaio entre 10 kPa e 50 kPa medida na geratriz superior, durante 30 minutos, não devendo o volume de água acrescentado para manter a pressão exceder 0,15 l/m² de superfície interior molhada.");
            d.Par("Concluída a obra, a rede será inspecionada por câmara de vídeo (CCTV) para verificação do alinhamento, das juntas e da ausência de deformações e contra-inclinações, sendo entregues à entidade gestora as telas finais com as cotas de tampa e de soleira levantadas em obra, georreferenciadas no mesmo sistema de coordenadas do projeto.");
            Obra(d, "rede de drenagem de águas residuais domésticas");
            d.Titulo1("Exploração e manutenção");
            d.Par("A rede foi concebida para ser explorada com os meios correntes da entidade gestora: todas as câmaras de visita são acessíveis a partir da via pública, com afastamentos que permitem a limpeza por hidropressão e a inspeção vídeo entre câmaras consecutivas, e os ramais terminam em câmaras de ramal no limite dos lotes, que delimitam a fronteira entre a rede pública e as redes prediais.");
            d.Par("Recomenda-se uma inspeção visual das câmaras no primeiro ano de exploração e, a partir daí, com a periodicidade definida pela entidade gestora, com especial atenção às câmaras de cabeceira (onde os caudais são menores e a deposição de sólidos é mais provável) e às câmaras com queda. É interdita a ligação de águas pluviais, de águas de piscinas e de drenagens de caves à rede doméstica, bem como a descarga de óleos, gorduras e resíduos sólidos, devendo os proprietários ser informados destas regras no ato da ligação.");
            Omissos(d);

            // =====================================================================================
            d.Parte("II – MEMÓRIA JUSTIFICATIVA");

            d.Titulo1("Bases de cálculo");
            d.Titulo2("População servida");
            d.Par($"O dimensionamento é feito para a população no ano horizonte de projeto, {N(P, 0)} habitantes, verificando-se as condições de autolimpeza para a população no início da exploração, {N(P0, 0)} habitantes. " +
                  "Tratando-se de uma operação de loteamento com número de fogos definido, a população de horizonte corresponde à ocupação plena dos lotes. A população foi distribuída ao longo da rede proporcionalmente ao comprimento dos coletores, sendo os caudais acumulados de montante para jusante e somados nas câmaras de confluência.");
            d.Titulo2("Capitações e caudal médio");
            d.Par($"Adotou-se uma capitação de água de abastecimento de {N(c.Capitacao_l_hab_dia, 0)} l/(hab·dia), superior ao mínimo regulamentar (80 l/(hab·dia) para aglomerados até 1 000 habitantes, artigo 13.º do Decreto Regulamentar n.º 23/95) e consentânea com os consumos atuais de {x.M.Uso}. " +
                  $"O caudal médio de águas residuais resulta da aplicação de um fator de afluência à rede de {N(c.FatorAfluencia)}, que traduz a fração da água consumida que é efetivamente devolvida ao sistema de drenagem:");
            d.Equacao("Q_{med} = P · C · f_{a} / 86 400", "1");
            d.Variaveis(("Q_{med}", "caudal médio diário de águas residuais (l/s);"), ("P", "população servida (hab);"), ("C", "capitação de água de abastecimento (l/(hab·dia));"), ("f_{a}", "fator de afluência à rede (–)."));
            d.Titulo2("Fator de ponta e caudal de ponta");
            d.Par("O fator de ponta instantâneo, que traduz a variação horária do caudal afluente, foi calculado pela expressão do n.º 2 do artigo 125.º do Decreto Regulamentar n.º 23/95:");
            d.Equacao("f_{p} = 1,5 + 60 / √P", "2");
            d.Par($"A esta parcela soma-se o caudal de infiltração, que representa as afluências indevidas de águas freáticas através de juntas e câmaras. O regulamento faz depender este caudal da natureza do terreno, da posição do nível freático e da qualidade de execução; na ausência de dados de exploração adotou-se, do lado da segurança, um caudal de infiltração {(Math.Abs(c.FatorInfiltracao - 1) < 1e-9 ? "igual ao caudal médio" : $"igual a {N(c.FatorInfiltracao)} vezes o caudal médio")}" +
                  (c.CaudalMontante_l_s > 0 ? $"; considerou-se ainda um caudal de montante de {N(c.CaudalMontante_l_s)} l/s, proveniente de outras redes." : "."));
            d.Equacao("Q_{p} = f_{p} · Q_{med} + Q_{inf}", "3");
            d.Valores("Caudais de cálculo na secção de jusante", new[]
            {
                ("População no ano horizonte, P (hab)", N(P, 0)),
                ("População no início de exploração, P_{0} (hab)", N(P0, 0)),
                ("Capitação, C (l/(hab·dia))", N(c.Capitacao_l_hab_dia, 0)),
                ("Fator de afluência, f_{a}", N(c.FatorAfluencia)),
                ("Caudal médio no horizonte, Q_{med} (l/s)", N(qmed, 3)),
                ("Fator de ponta no horizonte, f_{p}", N(fp)),
                ("Caudal de infiltração, Q_{inf} (l/s)", N(qinf, 3)),
                ("Caudal de ponta no horizonte, Q_{p} (l/s)", N(qp, 2)),
                ("Fator de ponta no início, f_{p0}", N(fp0)),
                ("Caudal de ponta no início, Q_{p0} (l/s)", N(fp0 * qmed0 + c.FatorInfiltracao * qmed0, 2)),
            });
            d.Nota("Nota: para populações muito reduzidas o fator de ponta regulamentar assume valores elevados, o que conduz a caudais de ponta conservativos; ainda assim, os caudais de dimensionamento são muito inferiores à capacidade do diâmetro mínimo regulamentar, sendo a autolimpeza a condição determinante, tratada adiante.");

            d.Titulo1("Bases teóricas do escoamento");
            d.Titulo2("Regime de escoamento e fórmula de Manning-Strickler");
            d.Par("Os coletores funcionam em superfície livre, em regime uniforme por troço (inclinação constante entre câmaras). A relação entre caudal, secção molhada e inclinação é dada pela fórmula de Manning-Strickler, que resulta da lei de resistência de Chézy com o coeficiente de Manning e é a formulação usual em hidráulica de coletores:");
            d.Equacao("Q = K_{s} · A · R^{2/3} · i^{1/2}", "4");
            d.Equacao("V = K_{s} · R^{2/3} · i^{1/2}", "5");
            d.Variaveis(("Q", "caudal (m³/s);"), ("V", "velocidade média do escoamento (m/s);"), ("K_{s}", $"coeficiente de rugosidade de Manning-Strickler (m^{{1/3}}/s), igual a {N(c.Ks, 0)} para PVC-U;"),
                        ("A", "área da secção molhada (m²);"), ("R", "raio hidráulico, R = A / P_{m} (m), sendo P_{m} o perímetro molhado;"), ("i", "inclinação do coletor (m/m)."));
            d.Par($"O valor K_{{s}} = {N(c.Ks, 0)} m^{{1/3}}/s, correspondente a n = {N(1 / c.Ks, 4)} s/m^{{1/3}}, é conservativo para PVC-U novo (cujo valor intrínseco é superior), contemplando o envelhecimento da tubagem, a formação de película biológica e as perdas de carga localizadas nas câmaras.");
            d.Titulo2("Geometria da secção circular parcialmente cheia");
            d.Par("Para um coletor de diâmetro interior D com altura de escoamento h, sendo θ o ângulo ao centro subtendido pela superfície livre (em radianos):");
            d.Equacao("θ = 2 · arccos(1 − 2 · h/D)", "6");
            d.Equacao("A = D² / 8 · (θ − sen θ)        P_{m} = D · θ / 2        R = A / P_{m}", "7");
            d.Par("A altura de escoamento correspondente a cada caudal é obtida pela resolução iterativa (método da bisseção) da equação (4) em ordem a h/D, no intervalo entre 0 e 0,938, valor para o qual a capacidade de vazão de uma secção circular é máxima. A velocidade resulta de V = Q / A para a altura assim determinada.");
            d.Par("A velocidade em secção cheia, usada como referência de autolimpeza, é dada por:");
            d.Equacao("V_{c} = K_{s} · (D/4)^{2/3} · i^{1/2}", "8");

            d.Titulo1("Critérios de dimensionamento e verificação regulamentar");
            d.Par("O dimensionamento respeita os critérios do Decreto Regulamentar n.º 23/95 (em particular o artigo 133.º, regras de dimensionamento) e da NP EN 752, que se resumem no quadro seguinte, onde se indica também o valor extremo obtido no cálculo:");
            d.Quadro("Critérios de dimensionamento e resultados", new[] { "Critério", "Limite", "Valor obtido", "Verificação" }, new[]
            {
                new[] { "Diâmetro mínimo dos coletores", "DN 200", "DN " + porDN.First().Key, porDN.First().Key >= 200 ? "Cumpre" : "Não cumpre" },
                new[] { "Inclinação mínima", Pct(c.InclinacaoMin * 100), Pct(iMin), iMin >= c.InclinacaoMin * 100 - 1e-6 ? "Cumpre" : "Não cumpre" },
                new[] { "Inclinação máxima", Pct(c.InclinacaoMax * 100), Pct(iMax), iMax <= c.InclinacaoMax * 100 + 1e-6 ? "Cumpre" : "Não cumpre" },
                new[] { "Altura relativa máxima (horizonte), h/D", N(c.AlturaMaxRelativa), N(hdMax), hdMax <= c.AlturaMaxRelativa + 0.005 ? "Cumpre" : "Não cumpre" },
                new[] { "Velocidade máxima (horizonte)", N(c.VMax) + " m/s", N(vHmax) + " m/s", vHmax <= c.VMax + 0.005 ? "Cumpre" : "Não cumpre" },
                new[] { "Velocidade mínima (início de exploração)", N(c.VMinAutolimpeza) + " m/s", N(vImin) + " m/s", baixas.Count == 0 ? "Cumpre" : "Justificado (a)" },
                new[] { "Recobrimento mínimo do extradorso", N(c.RecobrimentoMin) + " m", N(recMin) + " m", recMin >= c.RecobrimentoMin - 0.005 ? "Cumpre" : "Com proteção (b)" },
                new[] { "Afastamento máximo entre câmaras", N(c.DistMaxCaixas, 0) + " m", N(L.Max(l => t.D(l, "L ("))) + " m", L.Max(l => t.D(l, "L (")) <= c.DistMaxCaixas + 0.01 ? "Cumpre" : "Não cumpre" },
            }, new[] { 2.6, 1.0, 1.0, 0.9 }, primeiraEsq: true);
            if (baixas.Count > 0) d.Nota("(a) Ver o ponto relativo às condições de autolimpeza.");
            if (recMin < c.RecobrimentoMin - 0.005) d.Nota("(b) Nos troços com recobrimento inferior ao mínimo, os coletores são protegidos por envolvimento em betão, conforme descrito nas condições de execução.");
            d.Titulo2("Método de dimensionamento");
            d.Par("Para cada coletor, de montante para jusante, adota-se o menor diâmetro comercial que escoa o caudal de ponta do horizonte com altura relativa não superior ao limite, à inclinação mínima regulamentar; o diâmetro nunca diminui para jusante. " +
                  "As cotas de soleira são então fixadas: à saída de cada câmara, a soleira fica à menor das cotas que garantem a profundidade mínima e o recobrimento mínimo; à chegada à câmara seguinte, o coletor acompanha o terreno com a inclinação mínima, salvo se tal conduzir a velocidades superiores ao máximo, caso em que a inclinação é limitada ao valor que conduz à velocidade máxima e o excesso de desnível é vencido por queda na câmara de montante. " +
                  "Quando o diâmetro aumenta, a concordância entre troços faz-se pela geratriz superior. Por fim, a rede é verificada em relação à cota de ligação: se a chegada ao ponto de ligação ficar abaixo da cota imposta, todo o coletor é elevado, de jusante para montante, mantendo as inclinações mínimas.");
            d.Titulo2("Condições de autolimpeza");
            if (baixas.Count == 0)
                d.Par($"Em todos os troços a velocidade para o caudal de ponta no início de exploração é igual ou superior a {N(c.VMinAutolimpeza)} m/s, pelo que as condições de autolimpeza estão asseguradas.");
            else
            {
                var vc = baixas.Select(l => (l, vc: c.Ks * Math.Pow(c.Diametros.First(q => q.DN == (int)t.D(l, "DN")).DInt / 4, 2.0 / 3) * Math.Sqrt(t.D(l, "i (") / 100))).ToList();
                d.Par($"Em {baixas.Count} troço(s), localizados nas cabeceiras da rede onde o caudal acumulado é muito reduzido, a velocidade para o caudal de ponta no início de exploração é inferior a {N(c.VMinAutolimpeza)} m/s. " +
                      "Trata-se de uma situação inerente às redes de pequena dimensão: com o diâmetro mínimo regulamentar e caudais da ordem de décimas de litro por segundo, nenhuma inclinação compatível com o terreno permite atingir aquela velocidade com escoamento parcial. " +
                      $"Nestas condições o regulamento admite que se estabeleçam inclinações que assegurem a velocidade mínima para o escoamento a secção cheia. Verifica-se que a velocidade em secção cheia, equação (8), varia nesses troços entre {N(vc.Min(v => v.vc))} m/s e {N(vc.Max(v => v.vc))} m/s, " +
                      (vc.All(v => v.vc >= c.VMinAutolimpeza) ? "superior ao mínimo em todos eles, pelo que a autolimpeza fica garantida pelas pontas de caudal e pelas descargas de autoclismos e de esvaziamento de equipamentos." :
                       "recomendando-se, nos troços em que não atinge o mínimo, a previsão de descargas periódicas de limpeza (câmara de cabeceira com reservatório de descarga ou limpeza programada pela entidade gestora)."));
            }
            d.Titulo2("Exemplo de cálculo");
            {
                var l = final;
                int dn = (int)t.D(l, "DN"); double di = c.Diametros.First(q => q.DN == dn).DInt;
                double ii = t.D(l, "i (") / 100, Pf = t.D(l, "Pop. hor"), Q = t.D(l, "Qp hor") / 1000;
                double fpf = 1.5 + 60 / Math.Sqrt(Math.Max(Pf, 1)), qmf = Pf * c.Capitacao_l_hab_dia * c.FatorAfluencia / 86400;
                d.Par($"Apresenta-se o cálculo do troço de jusante do coletor principal, {t.S(l, "Troco")} ({t.S(l, "De")} → {t.S(l, "Para")}), com comprimento {N(t.D(l, "L ("))} m e DN {dn} (diâmetro interior {N(di * 1000, 1)} mm):");
                d.Marcadores(
                    $"população acumulada no horizonte: P = {N(Pf, 0)} hab;",
                    $"caudal médio: Q_{{med}} = {N(Pf, 0)} × {N(c.Capitacao_l_hab_dia, 0)} × {N(c.FatorAfluencia)} / 86 400 = {N(qmf, 3)} l/s;",
                    $"fator de ponta: f_{{p}} = 1,5 + 60 / √{N(Pf, 0)} = {N(fpf)};",
                    $"caudal de ponta: Q_{{p}} = {N(fpf)} × {N(qmf, 3)} + {N(c.FatorInfiltracao * qmf, 3)} = {N(Q * 1000)} l/s;",
                    $"inclinação: i = ({N(t.D(l, "Soleira ini"))} − {N(t.D(l, "Soleira fim"))}) / {N(t.D(l, "L ("))} = {Pct(ii * 100)};",
                    $"capacidade em secção cheia: Q_{{c}} = {N(c.Ks, 0)} × π·{N(di, 4)}²/4 × ({N(di, 4)}/4)^{{2/3}} × {N(ii, 4)}^{{1/2}} = {N(c.Ks * Math.PI * di * di / 4 * Math.Pow(di / 4, 2.0 / 3) * Math.Sqrt(ii) * 1000, 1)} l/s;",
                    $"resolvendo a equação (4) obtém-se h/D = {N(t.D(l, "h/D"))} e V = {N(t.D(l, "V hor"))} m/s, valores dentro dos limites regulamentares.");
            }

            d.Titulo1("Resultados do dimensionamento");
            d.Par("No quadro seguinte apresentam-se os resultados do cálculo hidráulico troço a troço: comprimento, diâmetro, cotas de soleira, inclinação, recobrimentos, população e caudais de ponta no início e no horizonte, altura relativa e velocidades. As cotas estão referidas ao datum altimétrico do levantamento.");
            d.Quadro("Cálculo hidráulico dos coletores", new[] { "Troço", "De → Para", "L (m)", "DN", "CS mont. (m)", "CS jus. (m)", "i (%)", "Rec. mín. (m)", "Q_{p0} (l/s)", "Q_{p} (l/s)", "h/D", "V_{0} (m/s)", "V (m/s)" },
                L.Select(l => new[]
                {
                    t.S(l, "Troco"), $"{t.S(l, "De")} → {t.S(l, "Para")}", N(t.D(l, "L (")), t.S(l, "DN"), N(t.D(l, "Soleira ini")), N(t.D(l, "Soleira fim")), N(t.D(l, "i (")),
                    N(Math.Min(t.D(l, "Recobr. ini"), t.D(l, "Recobr. fim"))), N(t.D(l, "Qp ini")), N(t.D(l, "Qp hor")), N(t.D(l, "h/D")), N(t.D(l, "V ini")), N(t.D(l, "V hor")),
                }), new[] { 0.8, 1.7, 0.75, 0.55, 0.9, 0.9, 0.65, 0.7, 0.75, 0.75, 0.6, 0.7, 0.65 });
            d.Quadro("Câmaras de visita", new[] { "Câmara", "Cota de tampa (m)", "Cota de soleira (m)", "Profundidade (m)" },
                cx.OrderBy(k => ChaveNatural(k.Key), StringComparer.Ordinal).Select(k => new[] { k.Key, N(k.Value.ct), N(k.Value.cs), N(k.Value.ct - k.Value.cs) }), new[] { 1.0, 1.2, 1.2, 1.0 });
            if (quedas.Count > 0)
                d.Quadro("Quedas guiadas", new[] { "Troço", "Observação" }, quedas.Select(l => new[] { t.S(l, "Troco"), t.S(l, "Verifica") }), new[] { 1.0, 3.0 });

            d.Titulo1("Ligação à rede pública");
            d.Par($"O coletor principal chega à câmara de ligação {ligNome} com a cota de soleira de {N(solLig)} m. " +
                  (c.CotaLigacao != null
                    ? (solLig - c.CotaLigacao.Value > 0.005
                        ? $"Sendo a cota imposta pela entidade gestora de {N(c.CotaLigacao.Value)} m, a ligação faz-se com uma queda de {N(solLig - c.CotaLigacao.Value)} m na câmara existente, " + (solLig - c.CotaLigacao.Value > c.QuedaGuiadaAcimaDe ? "a executar como queda guiada." : "inferior ao limite a partir do qual se exige queda guiada.")
                        : solLig < c.CotaLigacao.Value - 0.005
                          ? $"{N(c.CotaLigacao.Value - solLig)} m abaixo da cota imposta pela entidade gestora ({N(c.CotaLigacao.Value)} m): a ligação gravítica não é possível e prevê-se uma estação elevatória, a dimensionar em projeto próprio."
                          : $"igual à cota imposta pela entidade gestora ({N(c.CotaLigacao.Value)} m), ligando em concordância de soleiras.")
                    : "Esta cota deverá ser compatibilizada com a da câmara existente, por levantamento em obra, antes do início dos trabalhos."));
            d.Par("A ligação será executada exclusivamente pela entidade gestora ou sob a sua fiscalização direta, após a realização com êxito dos ensaios de estanquidade e da inspeção vídeo da rede nova, por forma a impedir a entrada de terras e de águas de obra no sistema existente.");

            d.Titulo1("Quantidades principais");
            d.Quadro("Quantidades principais da rede", new[] { "Designação", "Unidade", "Quantidade" },
                porDN.Select(g => new[] { $"Coletor em PVC-U SN 8, DN {g.Key}", "m", N(g.Sum(l => t.D(l, "L ("))) })
                     .Append(new[] { $"Câmaras de visita Ø{N(c.DiametroCaixa * 1000, 0)} mm", "un", nCxNovas.ToString() })
                     .Append(new[] { "Câmaras com queda guiada", "un", quedas.Count.ToString() })
                     .Append(new[] { "Profundidade média das câmaras", "m", N(prof.Average()) }),
                new[] { 3.0, 0.8, 1.0 }, primeiraEsq: true);

            d.Titulo1("Conclusão");
            d.Par($"A rede de drenagem de águas residuais domésticas projetada, com {N(Ltot)} m de coletores e {nCxNovas} câmaras de visita, assegura o escoamento gravítico dos efluentes de todos os lotes até ao sistema público, cumprindo os critérios do Decreto Regulamentar n.º 23/95 e das normas aplicáveis, " +
                  $"com folga hidráulica significativa (altura relativa máxima de {N(hdMax)} e velocidade máxima de {N(vHmax)} m/s no horizonte de projeto). As peças desenhadas (planta de traçado, perfis longitudinais e pormenores) complementam e fazem parte integrante da presente memória.");
            Fecho(d, x, "Drenagem");
            return d;
        }
    }
}
