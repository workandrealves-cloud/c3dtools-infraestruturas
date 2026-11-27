using System;
using System.IO;
using System.Linq;

namespace C3DTools
{
    public static partial class Memorias
    {
        /// Memória da rede de distribuição de gás em média pressão (Gas_calculo.csv + C3DTools_gas.json).
        static Docx Gas(Ctx x)
        {
            var f = Path.Combine(x.Pasta, "Gas_calculo.csv");
            var t = TabelaCsv.Ler(f, 0); var r = TabelaCsv.Ler(f, 1);
            if (t == null || t.Linhas.Count == 0) return null;
            var c = CriteriosGas.Carregar(x.Pasta, out _, out _);
            var d = Novo(x, "Rede de distribuição de gás");

            var L = t.Linhas;
            double Ltot = L.Sum(l => t.D(l, "L (")); var porDN = L.GroupBy(l => (int)t.D(l, "DN")).OrderBy(g => g.Key).ToList();
            var ramais = r?.Linhas ?? new();
            int nRam = ramais.Count;
            int nf = r != null && r.Cab.Contains("Fogos servidos") ? (int)Math.Round(ramais.Sum(l => r.D(l, "Fogos servidos"))) : nRam;
            double Lram = ramais.Sum(l => r.D(l, "Comprimento"));
            double S(int n) => n <= 0 ? 0 : (19.0 + n) / (10.0 * (n + 1));
            double qTot = nf * c.ConsumoFogo_m3h * S(nf);
            double vMax = L.Max(l => t.D(l, "V (")), pMin = L.Min(l => t.D(l, "Pressao no fim"));
            // ramal mais desfavorável (o mais comprido), calculado com 1 fogo e coeficiente 1
            double dRam = (c.Tubos.FirstOrDefault(q => q.DN == c.DNRamal)?.DInt ?? 0.0262) * 1000;
            double lRamMax = ramais.Count > 0 ? ramais.Max(l => r.D(l, "Comprimento")) : 0;
            double pa = pMin + 1.013, dp2 = 48600 * c.DensidadeRelativa * (1.2 * lRamMax / 1000) * Math.Pow(c.ConsumoFogo_m3h, 1.82) * Math.Pow(dRam, -4.82);
            double pFogo = Math.Sqrt(Math.Max(1e-6, pa * pa - dp2)) - 1.013;
            double vRam = 354 * c.ConsumoFogo_m3h / (dRam * dRam * (pFogo + 1.013));
            double potFogo = c.ConsumoFogo_m3h * 10.53;   // kW, PCI ≈ 9 054 kcal/m3(n) ≈ 10,53 kWh/m3(n)

            // =====================================================================================
            d.Parte("I – MEMÓRIA DESCRITIVA");
            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "a definição do traçado, o dimensionamento e as condições de instalação e de ensaio da rede de distribuição de gás natural, em média pressão, que servirá os lotes, incluindo os ramais de ligação até ao limite de cada propriedade");
            d.Par($"A rede projetada será integrada, após receção, na rede de distribuição explorada pelo {x.M.DistribuidoraGas}, a quem compete a definição final do ponto e das condições de ligação, a aprovação do projeto e o acompanhamento dos ensaios. As instalações de gás no interior dos edifícios (a jusante das válvulas de corte dos ramais) estão excluídas do âmbito do presente projeto e serão objeto de projetos próprios.");
            d.Par("O documento organiza-se em memória descritiva (enquadramento, solução, materiais, condições de montagem, sinalização e ensaios) e memória justificativa (características do gás, bases de cálculo, formulação de Renouard, resultados e verificações).");

            d.Titulo1("Enquadramento legal, normativo e documentos de referência");
            d.Par("O projeto foi elaborado de acordo com a legislação em vigor, designadamente:");
            d.Marcadores(
                "Portaria n.º 386/94, de 16 de junho, alterada pela Portaria n.º 690/2001, de 10 de julho – Regulamento técnico relativo ao projeto, construção, exploração e manutenção de redes de distribuição de gases combustíveis;",
                "Decreto-Lei n.º 97/2017, de 10 de agosto, na redação em vigor – regime das instalações de gases combustíveis em edifícios (fronteira com as instalações prediais);",
                "Portaria n.º 361/98, de 26 de junho, alterada pela Portaria n.º 690/2001 – regulamento técnico das instalações de gás em edifícios, no que respeita aos ramais e às válvulas de corte de edifício;",
                "Decreto-Lei n.º 62/2020, de 28 de agosto – organização e funcionamento do Sistema Nacional de Gás;",
                "Decreto-Lei n.º 555/99, de 16 de dezembro (RJUE), na redação em vigor;",
                "Decreto n.º 41821, de 11 de agosto de 1958, e Decreto-Lei n.º 273/2003, de 29 de outubro (segurança em estaleiros e na abertura de valas).");
            d.Par("E as normas:");
            d.Marcadores(
                "NP EN 12007-1 e NP EN 12007-2 – Infraestruturas de gás: redes de distribuição com pressão máxima de operação até 16 bar (requisitos gerais e requisitos específicos para o polietileno);",
                "NP EN 1555 (partes 1 a 5) – Sistemas de tubagens em plástico para distribuição de combustíveis gasosos: polietileno (PE);",
                "ISO 4437 – Tubos de polietileno enterrados para distribuição de combustíveis gasosos;",
                "NP EN 12327 – Infraestruturas de gás: ensaios de pressão, procedimentos de colocação em serviço e de retirada de serviço;",
                "EN 10204 – Produtos metálicos: tipos de documentos de inspeção (certificação das válvulas e acessórios);",
                "DVS 2207-1 e DVS 2202-1 – soldadura de termoplásticos e critérios de aceitação das soldaduras.");

            d.Titulo1("Abastecimento e ligação à rede de distribuição");
            d.Par($"A rede será abastecida num único ponto, a partir da rede de distribuição existente ou a construir pelo operador, em média pressão, com uma pressão relativa de {N(c.PressaoLigacao_bar, 1)} bar considerada no cálculo. A ligação será executada por intermédio de válvula de macho esférico de ¼ de volta em polietileno, soldada à tubagem, que permanecerá tamponada até à ligação definitiva.");
            d.Par("A ligação à rede em serviço só poderá ser efetuada pelo operador da rede de distribuição, mediante pedido do promotor, após a realização com êxito dos ensaios de resistência mecânica e de estanquidade e a entrega dos respetivos registos.");

            d.Titulo1("Descrição da solução adotada");
            d.Titulo2("Conceção geral");
            d.Par($"A rede é do tipo ramificado, com {N(Ltot)} m de tubagem principal em polietileno {c.Material}, {string.Join(" e ", porDN.Select(g => $"DN {g.Key} ({N(g.Sum(l => t.D(l, "L (")))} m)"))}, desenvolvendo-se sob os passeios ao longo dos arruamentos. " +
                  $"Da conduta principal derivam {nRam} ({Extenso(nRam)}) ramais de ligação em {c.Material} DN {c.DNRamal}, num total de {N(Lram, 1)} m, terminando cada um numa válvula de corte de ramal acessível, instalada em caixa no limite do lote, de onde partirão as instalações prediais.");
            d.Par("A implantação sob os passeios corresponde à ordem de preferência estabelecida na regulamentação (passeios, bermas, zonas ajardinadas e, só em último caso, a faixa de rodagem) e facilita a manutenção. Os atravessamentos dos arruamentos serão feitos, sempre que possível, perpendicularmente ao eixo da via.");
            d.Titulo2("Válvulas e extremidades da rede");
            d.Par("Serão instaladas válvulas de seccionamento na ligação, nas derivações principais e nas extremidades com possibilidade de prolongamento futuro. As válvulas em linha e as purgas ficarão acessíveis por caixas de visita Ø200 mm; as válvulas de purga e de ramal, por caixas Ø100 mm. Todas as extremidades da rede serão dotadas de dispositivo de purga, para inertização e gasificação.");
            d.Titulo2("Caracterização dos consumidores");
            d.Par($"Para efeitos de dimensionamento, considerou-se para cada fogo um caudal de {N(c.ConsumoFogo_m3h, 2)} m³(n)/h, a que corresponde uma potência instalada da ordem de {N(potFogo, 0)} kW (fogão e aparelho de produção de água quente sanitária). " +
                  "O caudal de cálculo de cada troço resulta da aplicação, ao número de fogos servidos a jusante, do coeficiente de simultaneidade definido na memória justificativa.");

            d.Titulo1("Tubagens, acessórios e válvulas");
            d.Titulo2("Tubos de polietileno");
            d.Par($"Os tubos serão de polietileno de alta densidade PE 100, série SDR 11, conformes à NP EN 1555-2 e à ISO 4437, produzidos exclusivamente a partir de composto virgem (não é admitida matéria reciclada, mistura de resinas ou aditivos que não sejam estritamente necessários ao fabrico). Os tubos serão de cor preta com riscas longitudinais amarelas, ou totalmente amarelos, com marcação indelével do fabricante, material, diâmetro, série, norma e lote de fabrico.");
            d.Par("A série SDR 11 em PE 100 confere à tubagem uma pressão máxima de operação muito superior aos 4 bar da rede, com coeficiente de segurança elevado, e respeita a espessura mínima de 3 mm para diâmetros até 32 mm.");
            d.Titulo2("Ligações e acessórios");
            d.Par("Não são admitidas ligações roscadas em troços enterrados. As uniões serão executadas por soldadura topo-a-topo com elemento de aquecimento (diâmetros iguais ou superiores a 90 mm) ou por acessórios eletrossoldáveis com resistência incorporada. As ligações flangeadas ou mecânicas serão limitadas ao mínimo indispensável (válvulas que devam ser desmontáveis), com flanges PN 10 e juntas de qualidade aprovada.");
            d.Titulo2("Válvulas");
            d.Par("As válvulas serão de polietileno SDR 11, conformes à NP EN 1555-4, próprias para montagem enterrada, de macho de ¼ de volta, de passagem integral, com extensão de manobra acessível por tampa da distribuidora, ligadas por eletrossoldadura. Serão fornecidas com certificado de inspeção do tipo 3.1 (EN 10204) e marcação do fabricante, diâmetro, sentido de escoamento, posição aberta/fechada e número de série.");

            d.Titulo1("Condições de montagem");
            d.Titulo2("Abertura de valas e assentamento");
            d.Par("A abertura das valas será precedida de sondagens manuais, espaçadas de 30 a 40 m, para localização das infraestruturas existentes. O fundo da vala será regularizado e isento de pedras ou saliências. O recobrimento mínimo da tubagem será de 0,60 m sob passeios e de 0,80 m sob a faixa de rodagem; em situações excecionais em que não possa ser respeitado, a tubagem será protegida por manga de proteção que garanta condições de segurança equivalentes.");
            d.Par("A tubagem será assente sobre almofada de areia doce com 0,10 m de espessura mínima e totalmente envolvida pelo mesmo material, com igual espessura em todas as direções. As mudanças de direção serão feitas a frio, por curvatura elástica, com raio não inferior a 30 vezes o diâmetro exterior (diâmetros inferiores a 160 mm), ou com acessórios soldados. Os troços colocados na vala serão obturados com tampões provisórios até à sua interligação.");
            d.Titulo2("Distâncias a outras infraestruturas");
            d.Par("Serão respeitadas as distâncias mínimas da Portaria n.º 386/94 às restantes redes enterradas, em paralelismo e em cruzamento, conforme o pormenor de vala. Sempre que não possam ser cumpridas, a tubagem de gás será protegida por manga: em betão ou outro material incombustível junto de cabos elétricos e de telecomunicações; em PVC, polietileno ou betão junto de redes de água e de esgotos. O espaço anelar será preenchido com areia ou ventilado para as extremidades da manga.");
            d.Titulo2("Sinalização");
            d.Par("A 0,30 m acima da geratriz superior da tubagem será colocada, ao longo de todo o traçado, fita avisadora contínua de cor amarela com a inscrição «ATENÇÃO – GÁS», repetida a intervalos não superiores a 1 m. As válvulas e acessórios relevantes para a exploração serão assinalados por placas identificadoras.");
            d.Titulo2("Soldaduras");
            d.Par("As soldaduras serão executadas por soldadores qualificados e com equipamentos certificados, com registo automático dos parâmetros. As extremidades dos tubos serão cortadas perpendicularmente, raspadas (eletrossoldadura) e desengorduradas; a ovalização será corrigida sempre que exceda 2 % do diâmetro nominal. Nas soldaduras topo-a-topo o rebordo de fusão será controlado visual e dimensionalmente, sendo inspecionadas por meios não destrutivos pelo menos 10 % das soldaduras em diâmetros iguais ou superiores a 90 mm.");

            d.Titulo1("Execução, ensaios e colocação em serviço");
            d.Par("A rede será executada por entidade instaladora credenciada pela Direção-Geral de Energia e Geologia (DGEG), sob a responsabilidade de técnico de gás habilitado. Os ensaios serão realizados com a tubagem à vista (salvo troços em manga), na presença do técnico responsável e de representante do operador da rede.");
            d.Par($"Ensaio de resistência mecânica: realizado com ar ou gás inerte, a uma pressão não inferior a 1,5 vezes a pressão máxima de operação ({N(1.5 * c.PressaoLigacao_bar, 1)} bar para MOP = {N(c.PressaoLigacao_bar, 1)} bar), nos termos da Portaria n.º 386/94 e da NP EN 12327, com estabilização térmica prévia e manutenção da pressão durante o período regulamentar.");
            d.Par("Ensaio de estanquidade: realizado após o de resistência, durante pelo menos 24 horas, com registo contínuo de pressão e temperatura, não devendo verificar-se variação de pressão que não seja explicável pela variação de temperatura. Todas as uniões serão ainda verificadas com produto espumante.");
            d.Par("Concluídos os ensaios, a rede será inertizada e gasificada pelo operador, de acordo com a NP EN 12327, e serão entregues as telas finais georreferenciadas e os registos de soldadura e de ensaio.");
            Obra(d, "rede de distribuição de gás");
            d.Titulo1("Exploração e manutenção");
            d.Par("A rede será explorada pelo operador da rede de distribuição, que a integrará nos seus planos de vigilância e de pesquisa sistemática de fugas. As válvulas de seccionamento permitem isolar a rede nova da rede de alimentação e as válvulas de ramal permitem cortar o abastecimento a cada lote sem afetar os restantes.");
            d.Par("Qualquer intervenção futura na proximidade da tubagem, por terceiros, deverá ser precedida de consulta ao operador e de sondagens manuais, respeitando a fita de sinalização; a abertura de valas com meios mecânicos a menos de 0,50 m da tubagem é desaconselhada.");
            Omissos(d);

            // =====================================================================================
            d.Parte("II – MEMÓRIA JUSTIFICATIVA");
            d.Titulo1("Características do gás");
            d.Valores("Características do gás natural consideradas", new[]
            {
                ("Poder calorífico superior (kcal/m³(n))", "10 032"),
                ("Poder calorífico inferior (kcal/m³(n))", "9 054"),
                ("Densidade relativa ao ar", "0,65"),
                ("Densidade corrigida, d (cálculo)", N(c.DensidadeRelativa)),
                ("Pressão de distribuição (média pressão, relativa)", $"{N(c.PressaoLigacao_bar, 1)} bar"),
            });
            d.Titulo1("Bases de cálculo");
            d.Titulo2("Pressões");
            d.Par($"Considerou-se à entrada da rede uma pressão relativa de {N(c.PressaoLigacao_bar, 1)} bar. A pressão à entrada dos reguladores dos edifícios não deverá ser inferior a {N(c.PressaoMinima_bar, 1)} bar, valor que garante o funcionamento dos reguladores de média para baixa pressão.");
            d.Titulo2("Coeficiente de simultaneidade");
            d.Par("O caudal de cálculo de um troço que serve n fogos obtém-se aplicando ao caudal total instalado o coeficiente de simultaneidade, que traduz a probabilidade de funcionamento simultâneo dos aparelhos:");
            d.Equacao("S(n) = (19 + n) / [10 · (n + 1)]", "1");
            d.Equacao("Q = n · q_{f} · S(n)", "2");
            d.Variaveis(("Q", "caudal de cálculo do troço (m³(n)/h);"), ("n", "número de fogos servidos a jusante;"), ("q_{f}", $"caudal por fogo ({N(c.ConsumoFogo_m3h, 2)} m³(n)/h);"), ("S(n)", "coeficiente de simultaneidade (S(1) = 1)."));
            d.Quadro("Coeficientes de simultaneidade", new[] { "N.º de fogos", "S(n)", "Caudal (m³(n)/h)" },
                new[] { 1, 2, 3, 4, 5, 6, 8, 10, 15, 20 }.Where(n => n <= Math.Max(nf, 10)).Select(n => new[] { n.ToString(), N(S(n), 3), N(n * c.ConsumoFogo_m3h * S(n)) }), new[] { 1.0, 1.0, 1.0 });
            d.Titulo2("Perdas de carga – fórmula de Renouard");
            d.Par("Em média pressão, as perdas de carga foram calculadas pela fórmula de Renouard simplificada, válida para pressões absolutas e para Q/D < 150, que relaciona os quadrados das pressões absolutas nos extremos do troço:");
            d.Equacao("P_{A}² − P_{B}² = 48 600 · d · L_{e} · Q^{1,82} · D^{−4,82}", "3");
            d.Variaveis(("P_{A}, P_{B}", "pressões absolutas a montante e a jusante (bar);"), ("d", "densidade corrigida do gás (–);"), ("L_{e}", "comprimento equivalente do troço (km);"), ("Q", "caudal (m³(n)/h);"), ("D", "diâmetro interior (mm)."));
            d.Par("As perdas de carga localizadas (curvas, tês, válvulas) foram contabilizadas considerando um comprimento equivalente 20 % superior ao comprimento real:");
            d.Equacao("L_{e} = 1,2 · L", "4");
            d.Par("As perdas de carga estáticas, devidas à diferença de cota entre os extremos de um troço, são dadas por Δp = 0,1293 · h · (1 − d) mbar (com h em metros). Sendo o gás natural mais leve do que o ar, a pressão aumenta com a cota, pelo que, do lado da segurança, este ganho foi desprezado.");
            d.Titulo2("Velocidade de escoamento");
            d.Par("A velocidade do gás em cada troço é calculada pela expressão seguinte, devendo manter-se inferior ao limite fixado, para limitar o ruído, as vibrações e o arrastamento de poeiras:");
            d.Equacao("V = 354 · Q / (D² · P_{m})", "5");
            d.Variaveis(("V", $"velocidade (m/s), máximo {N(c.VelocidadeMax, 0)} m/s;"), ("Q", "caudal (m³(n)/h);"), ("D", "diâmetro interior (mm);"), ("P_{m}", "pressão absoluta média no troço (bar)."));

            d.Titulo1("Resultados do dimensionamento");
            d.Par($"O caudal de cálculo na origem da rede, para {nf} fogos, é Q = {nf} × {N(c.ConsumoFogo_m3h, 2)} × {N(S(nf), 3)} = {N(qTot)} m³(n)/h. Adotou-se o diâmetro mínimo DN {c.DNMin} na conduta principal, que permite futuras extensões da rede; os resultados troço a troço apresentam-se no quadro seguinte.");
            d.Quadro("Cálculo da rede principal", new[] { "Troço", "L (m)", "DN", "Q (m³(n)/h)", "V (m/s)", "Perda (mbar)", "Pressão no fim (bar)" },
                L.Select((l, i) => new[] { $"T{i + 1}", N(t.D(l, "L (")), t.S(l, "DN"), N(t.D(l, "Q (")), N(t.D(l, "V (")), N(t.D(l, "Perda") * 1000, 3), N(t.D(l, "Pressao no fim"), 4) }),
                new[] { 0.7, 0.8, 0.6, 1.0, 0.8, 0.9, 1.1 });
            if (ramais.Count > 0)
                d.Quadro("Ramais de ligação", new[] { "Ramal", "DN", "Comprimento (m)", "Caudal (m³(n)/h)" },
                    ramais.Select(l => new[] { r.S(l, "Fogo"), r.S(l, "Ramal DN"), N(r.D(l, "Comprimento"), 1), N(c.ConsumoFogo_m3h) }), new[] { 1.0, 0.8, 1.0, 1.0 });

            d.Titulo1("Verificações");
            d.Quadro("Verificação das condições de cálculo", new[] { "Condição", "Limite", "Valor obtido", "Verificação" }, new[]
            {
                new[] { "Pressão mínima na rede principal", $"≥ {N(c.PressaoMinima_bar, 1)} bar", $"{N(pMin, 3)} bar", pMin >= c.PressaoMinima_bar ? "Cumpre" : "Não cumpre" },
                new[] { "Pressão à entrada do fogo mais desfavorável", $"≥ {N(c.PressaoMinima_bar, 1)} bar", $"{N(pFogo, 3)} bar", pFogo >= c.PressaoMinima_bar ? "Cumpre" : "Não cumpre" },
                new[] { "Velocidade máxima na rede principal", $"≤ {N(c.VelocidadeMax, 0)} m/s", $"{N(vMax)} m/s", vMax <= c.VelocidadeMax ? "Cumpre" : "Não cumpre" },
                new[] { "Velocidade no ramal mais desfavorável", $"≤ {N(c.VelocidadeMax, 0)} m/s", $"{N(vRam)} m/s", vRam <= c.VelocidadeMax ? "Cumpre" : "Não cumpre" },
                new[] { "Diâmetro mínimo da rede principal", $"DN {c.DNMin}", $"DN {porDN.First().Key}", porDN.First().Key >= c.DNMin ? "Cumpre" : "Não cumpre" },
            }, new[] { 2.4, 1.0, 1.0, 0.9 }, primeiraEsq: true);
            d.Par($"O ramal mais desfavorável (o mais comprido, com {N(lRamMax, 1)} m) foi verificado com o caudal de um fogo, a partir da pressão mínima da rede principal, obtendo-se à entrada do lote {N(pFogo, 3)} bar. " +
                  "As perdas de carga na rede são muito reduzidas face à pressão disponível, o que confirma a adequação dos diâmetros adotados e garante folga para futuras ligações.");

            d.Titulo1("Quantidades principais");
            d.Quadro("Quantidades principais da rede", new[] { "Designação", "Unidade", "Quantidade" },
                porDN.Select(g => new[] { $"Tubagem PE 100 SDR 11 DN {g.Key}", "m", N(g.Sum(l => t.D(l, "L ("))) })
                     .Append(new[] { $"Ramais PE 100 SDR 11 DN {c.DNRamal}", "m", N(Lram, 1) })
                     .Append(new[] { "Válvulas de corte de ramal (em caixa Ø100)", "un", nRam.ToString() }),
                new[] { 3.0, 0.8, 1.0 }, primeiraEsq: true);

            d.Titulo1("Conclusão");
            d.Par($"A rede de distribuição de gás natural projetada, em média pressão, com {N(Ltot)} m de conduta principal e {nRam} ramais de ligação, para {nf} fogos, {(pMin >= c.PressaoMinima_bar && pFogo >= c.PressaoMinima_bar && vMax <= c.VelocidadeMax ? (pMin >= c.PressaoMinima_bar * 1.25 ? "cumpre as exigências regulamentares de pressão e de velocidade com ampla margem" : "cumpre as exigências regulamentares de pressão e de velocidade") : "não cumpre todas as exigências de pressão e de velocidade (ver o quadro de verificação), devendo o ponto de ligação e a pressão disponível ser revistos com a distribuidora")} e foi concebida de acordo com a Portaria n.º 386/94 e as normas aplicáveis. As peças desenhadas complementam e fazem parte integrante da presente memória.");
            Fecho(d, x, "Gas");
            return d;
        }
    }
}
