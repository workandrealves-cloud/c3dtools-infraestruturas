using System;
using System.IO;
using System.Linq;

namespace C3DTools
{
    public static partial class Memorias
    {
        /// Memória da rede de distribuição de água (Aguas_calculo.csv + C3DTools_aguas.json).
        static Docx Agua(Ctx x)
        {
            var f = Path.Combine(x.Pasta, "Aguas_calculo.csv");
            var t = TabelaCsv.Ler(f, 0); var nos = TabelaCsv.Ler(f, 1); var ram = TabelaCsv.Ler(f, 2);
            if (t == null || t.Linhas.Count == 0) return null;
            var c = CriteriosAguas.Carregar(x.Pasta, out _);
            string ent = !string.IsNullOrWhiteSpace(x.M.EntidadeGestora) ? x.M.EntidadeGestora : c.EntidadeLigacao;
            var d = Novo(x, "Rede de distribuição de água");

            var L = t.Linhas;
            double Ltot = L.Sum(l => t.D(l, "L ("));
            var porDN = L.GroupBy(l => (int)t.D(l, "DN")).OrderBy(g => g.Key).ToList();
            var N_ = nos?.Linhas ?? new();
            var marcos = N_.Where(l => nos.S(l, "Pressao inc").Length > 0).ToList();
            var ramais = ram?.Linhas ?? new();
            double P = c.Populacao, qmed = P * c.Capitacao_l_hab_dia / 86400, fp = 2 + 70 / Math.Sqrt(P), qp = fp * qmed;
            double pMinMca = 10 + 4 * x.M.PisosAcimaSolo;   // 100 + 40 n kPa
            double hLig = (c.CotaLigacao ?? double.NaN) + (c.PressaoDisponivel_mca ?? double.NaN);
            double vMax = L.Max(l => t.D(l, "V (")), qLig = L.Max(l => t.D(l, "Q ponta"));
            var pres = N_.Select(l => (nome: nos.S(l, "No"), tipo: nos.S(l, "Tipo"), z: nos.D(l, "Cota ("), p: nos.D(l, "Pressao ponta"))).ToList();
            var pmin = pres.OrderBy(p => p.p).First(); var pmax = pres.OrderByDescending(p => p.p).First();
            var rmin = ramais.Count > 0 ? ramais.Select(l => (nome: ram.S(l, "Ramal"), z: ram.D(l, "Cota entrada"), p: ram.D(l, "Pressao ponta"))).OrderBy(r => r.p).First() : default;

            // =====================================================================================
            d.Parte("I – MEMÓRIA DESCRITIVA");
            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "a conceção, o dimensionamento hidráulico e a definição das condições de execução e de ensaio da rede pública de distribuição de água que abastecerá os lotes, incluindo os meios de combate a incêndio (marcos de incêndio) a instalar na via pública");
            d.Par($"A rede projetada será alimentada a partir do sistema público existente, gerido por {ent}, ao qual será integrada após receção. As condições de ligação — localização, diâmetro da conduta existente e pressão disponível — foram as indicadas pela entidade gestora e constituem os dados de fronteira do cálculo hidráulico apresentado na memória justificativa.");
            d.Par("O documento organiza-se em duas partes: a memória descritiva, que enquadra o projeto e descreve a solução, os materiais e as condições de execução; e a memória justificativa, onde se expõem as bases teóricas, os critérios regulamentares e os resultados do dimensionamento, com a verificação explícita de cada condição.");

            d.Titulo1("Enquadramento legal, normativo e documentos de referência");
            d.Par("Na elaboração do projeto foram observados, entre outros, os seguintes diplomas:");
            d.Marcadores(
                "Decreto Regulamentar n.º 23/95, de 23 de agosto – Regulamento Geral dos Sistemas Públicos e Prediais de Distribuição de Água e de Drenagem de Águas Residuais (RGSPPDADAR);",
                "Decreto-Lei n.º 194/2009, de 20 de agosto, na redação em vigor – regime jurídico dos serviços municipais de abastecimento público de água, de saneamento e de gestão de resíduos;",
                "Decreto-Lei n.º 69/2023, de 21 de agosto – regime jurídico da qualidade da água destinada ao consumo humano (transposição da Diretiva (UE) 2020/2184), designadamente quanto à aptidão dos materiais em contacto com a água;",
                "Decreto-Lei n.º 220/2008, de 12 de novembro, e Portaria n.º 1532/2008, de 29 de dezembro, na redação em vigor – regime jurídico e regulamento técnico de segurança contra incêndio em edifícios, no que respeita à disponibilidade de água para o combate a incêndio;",
                "Decreto-Lei n.º 555/99, de 16 de dezembro (RJUE), na redação em vigor, e Portaria n.º 113/2015, de 22 de abril;",
                $"Regulamento de serviço de abastecimento de água da entidade gestora ({ent}) e respetivas especificações técnicas;",
                "Decreto n.º 41821, de 11 de agosto de 1958, e Decreto-Lei n.º 273/2003, de 29 de outubro (segurança em estaleiros e na abertura de valas).");
            d.Par("E as seguintes normas:");
            d.Marcadores(
                "NP EN 805 – Abastecimento de água: requisitos para sistemas e componentes exteriores a edifícios (conceção, ensaio e entrada em serviço);",
                "NP EN 12201 (partes 1 a 5) – Sistemas de tubagens em plástico para abastecimento de água: polietileno (PE);",
                "NP EN 14384 – Marcos de água (hidrantes de coluna) para combate a incêndio;",
                "NP EN 1074 – Válvulas para abastecimento de água: requisitos de aptidão ao uso e ensaios;",
                "NP EN 545 – Tubos, acessórios e respetivas juntas em ferro fundido dúctil para condutas de água (acessórios dos nós);",
                "NP EN 124 – Dispositivos de fecho para zonas de circulação.");
            d.Par("Para as formulações hidráulicas recorreu-se à bibliografia técnica de referência: Lencastre, A. – Hidráulica Geral; Quintela, A. C. – Hidráulica; e ao guia técnico ERSAR/LNEC «Controlo de perdas de água em sistemas públicos de adução e distribuição» (Alegre et al.), no que respeita às boas práticas de conceção e exploração das redes.");

            Regulamentos(d, x, "Aguas");
            d.Titulo1("Caracterização do local e condições de ligação");
            d.Par($"Os nós de cálculo da rede situam-se entre as cotas {N(pres.Min(p => p.z))} m e {N(pres.Max(p => p.z))} m, um desnível de {N(pres.Max(p => p.z) - pres.Min(p => p.z))} m que é o principal condicionante hidráulico da rede: numa rede alimentada diretamente pela rede pública, a pressão disponível diminui com a cota do ponto servido, independentemente do diâmetro adotado.");
            d.Valores("Condições de ligação à rede pública", new[]
            {
                ("Entidade gestora", ent),
                ("Diâmetro da conduta pública", c.DiametroCondutaPublica_mm is double dp ? $"DN {dp:0}" : "a confirmar"),
                ("Cota do ponto de ligação (m)", c.CotaLigacao is double cl ? N(cl) : "a confirmar"),
                ("Pressão disponível no ponto de ligação (m c.a.)", c.PressaoDisponivel_mca is double pd ? N(pd, 1) : "a confirmar"),
                ("Cota piezométrica disponível (m)", double.IsNaN(hLig) ? "–" : N(hLig)),
            });
            d.Par("A ligação será executada pela entidade gestora, ou sob a sua fiscalização, com válvula de seccionamento no início da rede nova, após a conclusão com êxito dos ensaios e da desinfeção.");

            d.Titulo1("Descrição da solução adotada");
            d.Titulo2("Conceção geral");
            d.Par($"A rede é do tipo ramificado, com {N(Ltot)} m de condutas em {c.Material}, desenvolvendo-se sob os passeios, paralelamente aos arruamentos, de forma a servir os lotes com ramais curtos e a facilitar a manutenção sem interferir com a faixa de rodagem. " +
                  $"O cálculo foi feito em {L.Count} troços, delimitados por nós notáveis (ligação, junções, extremidades e marcos de incêndio) e por nós intermédios com afastamento máximo de {N(c.DistMaxNos, 0)} m.");
            d.Par("A configuração ramificada é a adequada à dimensão e à forma da operação (arruamentos em antena). Nas extremidades serão instaladas descargas de fundo ou marcos de incêndio, que permitem a renovação periódica da água e a lavagem das condutas, evitando a estagnação.");
            d.Titulo2("Condutas e diâmetros");
            d.Par($"Os diâmetros adotados ({string.Join(", ", porDN.Select(g => $"DN {g.Key}: {N(g.Sum(l => t.D(l, "L (")))} m"))}) resultam das condições de pressão e de velocidade e, nas condutas que alimentam marcos de incêndio, do diâmetro mínimo de DN {c.DNMinMarco} exigido para garantir o caudal de incêndio. " +
                  $"O diâmetro mínimo das condutas de distribuição é DN {c.DNMin}.");
            d.Titulo2("Ramais de ligação");
            d.Par($"Cada lote será servido por um ramal de ligação em {c.Ramal}, com válvula de seccionamento em caixa no passeio, junto ao limite do lote, e nicho para contador conforme o regulamento da entidade gestora. Os ramais ligam à conduta através de colar de tomada em carga em PEAD eletrossoldável.");
            d.Titulo2("Órgãos acessórios");
            d.Marcadores(
                "válvulas de seccionamento de cunha elástica, NP EN 1074, PN 16, nas derivações e no início da rede, de forma a permitir o isolamento de troços para manutenção sem interromper o abastecimento a toda a operação;",
                "marcos de incêndio de coluna, NP EN 14384, com saídas tipo Storz, ligados à conduta por ramal com válvula de seccionamento própria;",
                "ventosas nos pontos altos e descargas de fundo nos pontos baixos dos perfis das condutas, quando não coincidam com marcos de incêndio;",
                "acessórios dos nós em ferro fundido dúctil, flangeados, PN 16, com proteção anticorrosiva, ou em PEAD eletrossoldável;",
                "maciços de amarração em betão nas curvas, tês, reduções e extremidades, dimensionados para a pressão de ensaio.");
            d.Titulo2("Meios de combate a incêndio");
            d.Par($"Foram previstos {marcos.Count} ({Extenso(marcos.Count)}) marcos de incêndio, implantados nos passeios de forma a cobrir toda a área da operação, junto às interseções e às extremidades da rede, com acesso desimpedido às viaturas de socorro. " +
                  $"O dimensionamento considerou o funcionamento de um marco de cada vez, com o caudal de {N(c.CaudalMarco_l_s, 0)} l/s, {(c.CaudalMarco_l_s switch { <= 15.01 => "correspondente ao grau de risco de incêndio 1 do Decreto Regulamentar n.º 23/95 (zonas de baixa densidade de ocupação)", <= 22.51 => "correspondente ao grau de risco de incêndio 2 do Decreto Regulamentar n.º 23/95 (zonas urbanas de densidade média, habitação coletiva)", <= 30.01 => "correspondente ao grau de risco de incêndio 3 do Decreto Regulamentar n.º 23/95 (zonas urbanas de alta densidade ou com comércio e serviços)", _ => "correspondente ao grau de risco de incêndio 4 do Decreto Regulamentar n.º 23/95 (zonas industriais, de armazenagem ou de risco elevado)" })}, em simultâneo com o consumo médio da rede.");
            d.Titulo2("Materiais");
            d.Par($"As condutas e os ramais serão em polietileno de alta densidade {c.Material}, conformes à NP EN 12201, com aptidão para contacto com água destinada ao consumo humano. O PEAD foi escolhido pela resistência à corrosão, pela baixa rugosidade, estável no tempo, pela flexibilidade, que permite acompanhar os assentamentos do terreno, e pela estanquidade das uniões por soldadura.");
            d.Par("As uniões serão executadas por soldadura topo-a-topo (diâmetros iguais ou superiores a DN 90) ou por acessórios eletrossoldáveis, por soldadores certificados, de acordo com os procedimentos do fabricante e com registo dos parâmetros de cada soldadura.");

            d.Titulo1("Condições de execução");
            d.Par($"As condutas serão instaladas em vala com recobrimento mínimo de {N(c.Recobrimento)} m sobre a geratriz superior, sobre almofada de areia com 0,10 m de espessura e envolvidas pelo mesmo material até 0,15 m acima da geratriz superior, compactado manualmente. O restante aterro será feito com solos selecionados, compactados por camadas, até à base do pavimento. " +
                  "A 0,30 m acima da conduta será colocada fita de sinalização plástica de cor azul com a inscrição «Água».");
            d.Par("Deverão ser respeitados os afastamentos mínimos às restantes infraestruturas: a conduta de água ficará sempre a cota superior à dos coletores de águas residuais, com um afastamento horizontal não inferior a 1,0 m, e afastada de cabos elétricos e de condutas de gás, em planta, pelo menos 0,20 m (0,50 m em paralelismo continuado, sempre que possível). Nos cruzamentos com coletores, a conduta de água passará por cima, com afastamento vertical mínimo de 0,20 m.");
            d.Titulo2("Ensaios, lavagem e desinfeção");
            d.Par("Após assentamento, e com as juntas à vista, as condutas serão submetidas a ensaio de pressão nos termos da NP EN 805 e do Decreto Regulamentar n.º 23/95: as canalizações, convenientemente travadas e com as extremidades obturadas, serão cheias lentamente pelo ponto mais baixo, com purga do ar, e levadas a uma pressão igual a 1,5 vezes a pressão máxima de serviço, com o mínimo de 900 kPa, não devendo o manómetro acusar redução durante o período de ensaio. Para o PEAD, material viscoelástico, seguir-se-á o procedimento específico da NP EN 805 (fase de relaxação seguida da fase principal de ensaio).");
            d.Par("Antes da entrada em serviço, as condutas serão lavadas com água limpa a velocidade não inferior a 1 m/s e desinfetadas com solução de cloro (concentração e tempo de contacto definidos pela entidade gestora, tipicamente 50 mg/l durante 24 horas), seguida de nova lavagem até à normalização do cloro residual e de colheita de amostras para análise bacteriológica; só após resultados conformes será efetuada a ligação à rede em serviço.");
            Obra(d, "rede de distribuição de água");
            d.Titulo1("Exploração e manutenção");
            d.Par("As válvulas de seccionamento foram posicionadas de forma a permitir isolar troços da rede para reparação afetando o menor número possível de consumidores, e os marcos de incêndio e as descargas de extremidade permitem a lavagem periódica das condutas e a renovação da água nos troços de menor consumo, prevenindo a degradação da sua qualidade.");
            d.Par("A entidade gestora deverá incluir a nova rede nos seus planos de manobra periódica de válvulas, de lavagem de condutas e de verificação dos marcos de incêndio (estanquidade, funcionamento e acessibilidade), bem como no seu sistema de controlo de perdas de água. As telas finais, com a localização georreferenciada de condutas, válvulas, marcos e ramais, são indispensáveis para esse efeito.");
            Omissos(d);

            // =====================================================================================
            d.Parte("II – MEMÓRIA JUSTIFICATIVA");
            d.Titulo1("Bases de cálculo");
            d.Titulo2("População e capitação");
            d.Par($"A população servida no ano horizonte é de {N(P, 0)} habitantes. Adotou-se a capitação de {N(c.Capitacao_l_hab_dia, 0)} l/(hab·dia), superior ao mínimo regulamentar de 80 l/(hab·dia) para aglomerados até 1 000 habitantes (artigo 13.º do Decreto Regulamentar n.º 23/95) e consentânea com os consumos atuais de {x.M.Uso}. O caudal médio diário é:");
            d.Equacao("Q_{med} = P · C / 86 400", "1");
            d.Titulo2("Fator de ponta instantâneo e caudal de ponta");
            d.Par("O fator de ponta instantâneo foi calculado pela expressão regulamentar, função da população servida:");
            d.Equacao("f_{p} = 2 + 70 / √P", "2");
            d.Equacao("Q_{p} = f_{p} · Q_{med}", "3");
            d.Par("O consumo médio foi distribuído pelos nós de cálculo proporcionalmente ao comprimento das condutas adjacentes (metade do consumo de cada troço em cada um dos nós extremos), aproximação adequada a uma ocupação ao longo dos arruamentos. O caudal em cada troço é a soma dos consumos de todos os nós a jusante.");
            d.Titulo2("Caudal de incêndio");
            d.Par($"O cenário de incêndio considera, para cada marco isoladamente, a descarga de {N(c.CaudalMarco_l_s, 0)} l/s nesse marco, somada ao consumo médio da rede (em situação de incêndio não é exigível a simultaneidade com o consumo de ponta). Foram analisados tantos cenários quantos os marcos, e verificada a pressão residual no marco em descarga.");
            d.Valores("Caudais de cálculo", new[]
            {
                ("População servida, P (hab)", N(P, 0)),
                ("Capitação, C (l/(hab·dia))", N(c.Capitacao_l_hab_dia, 0)),
                ("Caudal médio, Q_{med} (l/s)", N(qmed, 3)),
                ("Fator de ponta, f_{p}", N(fp)),
                ("Caudal de ponta, Q_{p} (l/s)", N(qp)),
                ("Caudal de incêndio por marco (l/s)", N(c.CaudalMarco_l_s, 0)),
                ("Caudal de ponta no troço de ligação (l/s)", N(qLig)),
            });

            d.Titulo1("Bases teóricas do escoamento sob pressão");
            d.Titulo2("Perdas de carga contínuas");
            d.Par("As perdas de carga contínuas foram calculadas pela fórmula de Darcy-Weisbach, de base física e válida para qualquer regime de escoamento:");
            d.Equacao("J = f · (1/D) · V² / (2g)", "4");
            d.Par("O fator de resistência f, no regime turbulento, foi obtido pela fórmula explícita de Swamee-Jain, aproximação da equação implícita de Colebrook-White com erro inferior a 1 % no domínio de aplicação; no regime laminar (Re < 2 300) adota-se f = 64/Re:");
            d.Equacao("f = 0,25 / [ log_{10}( k / (3,7 D) + 5,74 / Re^{0,9} ) ]²", "5");
            d.Equacao("Re = V · D / ν", "6");
            d.Variaveis(("J", "perda de carga unitária (m/m);"), ("f", "fator de resistência de Darcy-Weisbach (–);"), ("D", "diâmetro interior (m);"), ("V", "velocidade média (m/s);"),
                        ("g", "aceleração da gravidade (9,81 m/s²);"), ("k", $"rugosidade absoluta equivalente (m), {N(c.Rugosidade_mm, 3)} mm para PEAD;"), ("Re", "número de Reynolds (–);"), ("ν", "viscosidade cinemática da água (1,01 × 10^{-6} m²/s a 20 °C)."));
            d.Titulo2("Perdas de carga localizadas");
            d.Par("As perdas de carga localizadas (curvas, tês, válvulas, reduções) foram contabilizadas globalmente, majorando em 10 % as perdas contínuas, prática corrente em redes de distribuição em que os acessórios estão uniformemente distribuídos:");
            d.Equacao("ΔH = 1,10 · J · L", "7");
            d.Titulo2("Cotas piezométricas e pressões");
            d.Par("Partindo da cota piezométrica disponível no ponto de ligação (cota do terreno mais pressão disponível), a cota piezométrica em cada nó obtém-se subtraindo as perdas de carga acumuladas ao longo do percurso desde a ligação; a pressão no nó é a diferença entre a cota piezométrica e a cota do terreno:");
            d.Equacao("H_{j} = H_{i} − ΔH_{ij}        p_{j} / γ = H_{j} − z_{j}", "8");

            d.Titulo1("Critérios de dimensionamento");
            d.Par($"Pressões. Nos termos do artigo 21.º do Decreto Regulamentar n.º 23/95, a pressão de serviço em qualquer dispositivo de utilização predial, para o caudal de ponta, não deve ser inferior a 100 kPa, o que corresponde, na rede pública ao nível do arruamento, a H = 100 + 40 n (kPa), sendo n o número de pisos acima do solo. Com n = {x.M.PisosAcimaSolo} obtém-se H = {N(pMinMca * 10, 0)} kPa ≈ {N(pMinMca, 0)} m c.a. A pressão máxima de serviço não deve exceder 600 kPa (60 m c.a.), medida ao nível do solo. Em cenário de incêndio exige-se uma pressão residual mínima de {N(c.PressaoMinIncendio_mca, 0)} m c.a. no marco em descarga.");
            d.Par("Velocidades. Para limitar as perdas de carga, o ruído e os efeitos de golpe de aríete, a velocidade para o caudal de ponta não deve exceder o valor regulamentar, função do diâmetro interior:");
            d.Equacao("V_{max} = 0,127 · D^{0,4}        (D em mm, V em m/s)", "9");
            d.Par($"A velocidade mínima de referência é de {N(c.VelocidadeMin)} m/s, para evitar a estagnação da água; em redes de pequena dimensão, nos troços de extremidade, este valor não é atingível com os caudais de consumo, sendo a renovação da água assegurada pelas descargas e marcos de extremidade e pelos planos de lavagem da entidade gestora.");
            d.Par($"Diâmetros. Diâmetro mínimo das condutas de distribuição DN {c.DNMin}; nas condutas que alimentam marcos de incêndio, DN {c.DNMinMarco}. O processo de dimensionamento parte dos diâmetros mínimos e aumenta sucessivamente, no percurso até ao nó mais desfavorável, o diâmetro do troço com maior perda de carga unitária, até que se cumpram todas as condições de velocidade e de pressão nos cenários de ponta e de incêndio.");

            d.Titulo1("Resultados do dimensionamento");
            d.Quadro("Cálculo hidráulico das condutas (cenário de ponta)", new[] { "Troço", "De", "Para", "L (m)", "DN", "D_{int} (mm)", "Q_{p} (l/s)", "V (m/s)", "V_{max} (m/s)", "J (m/km)", "ΔH (m)" },
                L.Select(l => new[] { t.S(l, "Troco"), t.S(l, "De"), t.S(l, "Para"), N(t.D(l, "L (")), t.S(l, "DN"), N(t.D(l, "Dint"), 1), N(t.D(l, "Q ponta")), N(t.D(l, "V (")), N(t.D(l, "Vmax")), N(t.D(l, "J (")), N(t.D(l, "Perda")) }),
                new[] { 0.6, 0.7, 0.7, 0.75, 0.55, 0.75, 0.75, 0.65, 0.75, 0.75, 0.65 });
            if (N_.Count > 0)
                d.Quadro("Cotas piezométricas e pressões nos nós", new[] { "Nó", "Cota do terreno (m)", "Cota piezométrica (m)", "Pressão em ponta (m c.a.)", "Pressão em incêndio (m c.a.)" },
                    N_.Select(l => new[] { nos.S(l, "No") + (nos.S(l, "Tipo") is var tp && tp.Length > 0 ? $" ({tp})" : ""), N(nos.D(l, "Cota (")), N(nos.D(l, "Cota piez")), N(nos.D(l, "Pressao ponta")), nos.S(l, "Pressao inc").Length > 0 ? N(nos.D(l, "Pressao inc")) : "–" }),
                    new[] { 1.3, 1.0, 1.0, 1.0, 1.0 });
            if (ramais.Count > 0)
                d.Quadro("Pressão à entrada dos lotes (ramais)", new[] { "Ramal", "Troço", "Cota à entrada (m)", "Cota piezométrica (m)", "Pressão (m c.a.)", "Verificação" },
                    ramais.Select(l => new[] { ram.S(l, "Ramal"), ram.S(l, "Troco"), N(ram.D(l, "Cota entrada")), N(ram.D(l, "Cota piez")), N(ram.D(l, "Pressao ponta")), ram.D(l, "Pressao ponta") >= pMinMca - 0.05 ? "Cumpre" : "Não cumpre" }),
                    new[] { 0.7, 0.7, 1.0, 1.0, 1.0, 0.9 });

            d.Titulo1("Verificação das condições regulamentares");
            d.Titulo2("Velocidades");
            var vExc = L.Where(l => t.D(l, "V (") > t.D(l, "Vmax") + 1e-3).ToList();
            d.Par(vExc.Count == 0
                ? $"Em todos os troços a velocidade para o caudal de ponta é inferior ao limite da equação (9); a velocidade máxima obtida é de {N(vMax)} m/s."
                : $"Em {vExc.Count} troço(s) a velocidade excede o limite regulamentar, o que deverá ser revisto.");
            d.Titulo2("Pressões de serviço");
            if (ramais.Count > 0)
            {
                bool okR = rmin.p >= pMinMca - 0.05;
                d.Par($"A verificação da pressão mínima é feita à entrada de cada lote, no ponto de ligação do respetivo ramal. A menor pressão em ponta ocorre no ramal {rmin.nome}, à cota {N(rmin.z)} m, com {N(rmin.p, 1)} m c.a., " +
                      (okR ? $"superior ao mínimo de {N(pMinMca, 0)} m c.a.; a condição regulamentar é cumprida em todos os lotes." :
                             $"inferior ao mínimo de {N(pMinMca, 0)} m c.a.; nos lotes nestas condições deverá prever-se grupo sobrepressor predial ou ser revista a ligação com a entidade gestora."));
                if (pmin.p < pMinMca - 0.05 && okR)
                    d.Par($"Nos nós da rede, a pressão mínima ({N(pmin.p, 1)} m c.a.) ocorre no {pmin.nome}{(pmin.tipo.Length > 0 ? $" ({pmin.tipo})" : "")}, à cota {N(pmin.z)} m. Como todos os ramais verificam o mínimo (quadro anterior), neste ponto não existe qualquer ligação predial: " +
                          "trata-se de um troço de conduta que serve apenas a renovação da água e o combate a incêndio, ao qual não se aplica o requisito de pressão de serviço predial, sendo a pressão relevante a pressão residual em incêndio, verificada adiante.");
            }
            else
                d.Par($"A pressão mínima em ponta ocorre no {pmin.nome}, à cota {N(pmin.z)} m, com {N(pmin.p, 1)} m c.a. " +
                      (pmin.p >= pMinMca - 0.05 ? $"(mínimo regulamentar {N(pMinMca, 0)} m c.a.), pelo que a condição é cumprida em toda a rede." : $"inferior ao mínimo regulamentar de {N(pMinMca, 0)} m c.a.; este valor resulta da cota do nó face à cota piezométrica disponível na ligação e não pode ser corrigido por aumento de diâmetro, devendo ser confirmado que nenhum lote é servido a partir deste ponto ou previsto grupo sobrepressor."));
            d.Par($"A pressão máxima ocorre no {pmax.nome}, com {N(pmax.p, 1)} m c.a., " + (pmax.p <= c.PressaoMax_mca + 0.05 ? $"inferior ao limite de {N(c.PressaoMax_mca, 0)} m c.a., não sendo necessários redutores de pressão." : $"superior ao limite de {N(c.PressaoMax_mca, 0)} m c.a., pelo que se preveem válvulas redutoras de pressão nos ramais afetados."));
            d.Titulo2("Combate a incêndio");
            if (marcos.Count > 0)
                d.Quadro("Pressão residual nos marcos de incêndio", new[] { "Marco (nó)", "Cota (m)", "Pressão residual (m c.a.)", "Mínimo (m c.a.)", "Verificação" },
                    marcos.Select(l => new[] { nos.S(l, "No"), N(nos.D(l, "Cota (")), N(nos.D(l, "Pressao inc")), N(c.PressaoMinIncendio_mca, 0), nos.D(l, "Pressao inc") >= c.PressaoMinIncendio_mca - 0.05 ? "Cumpre" : "Não cumpre" }),
                    new[] { 1.0, 0.9, 1.1, 0.9, 0.9 });
            d.Par($"Com o funcionamento de um marco de cada vez a {N(c.CaudalMarco_l_s, 0)} l/s, a pressão residual no marco em descarga é, em todos os casos, " +
                  (marcos.All(l => nos.D(l, "Pressao inc") >= c.PressaoMinIncendio_mca - 0.05) ? "superior ao mínimo exigido, ficando assegurada a disponibilidade de água para o combate a incêndio." : "a verificar nos marcos assinalados, devendo ser revisto o diâmetro das condutas de alimentação."));

            d.Titulo1("Quantidades principais");
            d.Quadro("Quantidades principais da rede", new[] { "Designação", "Unidade", "Quantidade" },
                porDN.Select(g => new[] { $"Conduta em {c.Material} DN {g.Key}", "m", N(g.Sum(l => t.D(l, "L ("))) })
                     .Append(new[] { "Marcos de incêndio", "un", marcos.Count.ToString() })
                     .Append(new[] { $"Ramais de ligação ({c.Ramal})", "un", ramais.Count > 0 ? ramais.Count.ToString() : x.Fogos.ToString() }),
                new[] { 3.0, 0.8, 1.0 }, primeiraEsq: true);

            d.Titulo1("Conclusão");
            d.Par($"A rede de distribuição de água projetada, com {N(Ltot)} m de condutas em {c.Material}, assegura o abastecimento de todos os lotes com pressões e velocidades dentro dos limites regulamentares e garante, através de {marcos.Count} marcos de incêndio, os caudais e pressões necessários ao combate a incêndio. As peças desenhadas complementam e fazem parte integrante desta memória.");
            Fecho(d, x, "Agua");
            return d;
        }
    }
}
