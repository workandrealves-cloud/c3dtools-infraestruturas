using System;
using System.IO;
using System.Linq;

namespace C3DTools
{
    public static partial class Memorias
    {
        // =====================================================================================================
        // REDE DE DISTRIBUIÇÃO DE ENERGIA ELÉTRICA EM BAIXA TENSÃO
        // =====================================================================================================
        static Docx EletricidadeMem(Ctx x)
        {
            var f = Path.Combine(x.Pasta, Eletricidade.Csv);
            var t = TabelaCsv.Ler(f, 0); var p = TabelaCsv.Ler(f, 1); var a = TabelaCsv.Ler(f, 2);
            if (t == null || t.Linhas.Count == 0) return null;
            var c = CriteriosEletricidade.Carregar(x.Pasta, out _, out _);
            var d = Novo(x, "Rede de distribuição de energia elétrica em baixa tensão");
            var L = t.Linhas; var P = p?.Linhas ?? new(); var A = a?.Linhas ?? new();
            int nl = P.Count;
            double Ltot = L.Sum(l => t.D(l, "L (")), Lram = P.Sum(l => p.D(l, "L ("));
            var porCabo = L.GroupBy(l => t.S(l, "Cabo")).OrderBy(g => g.Key).ToList();
            int nF = t.Cab.Contains("Fogos") ? (int)Math.Round(L.Where(l => t.S(l, "De") == "PT").Sum(l => t.D(l, "Fogos"))) : nl;
            if (nF <= 0) nF = nl;
            double cs = Eletricidade.Simultaneidade(c, nF), Stot = nF * c.PotenciaLote_kVA * cs, Ib = Stot * 1000 / (Math.Sqrt(3) * c.Tensao);
            double qMax = P.Count > 0 ? P.Max(l => p.D(l, "Queda total")) : L.Max(l => t.D(l, "Queda acumulada"));
            var ramal = c.Cabos.FirstOrDefault(q => q.Designacao == c.CaboRamal);

            d.Parte("I – MEMÓRIA DESCRITIVA");
            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "a definição, o dimensionamento e as condições de execução da rede subterrânea de distribuição de energia elétrica em baixa tensão (400/230 V) que servirá os lotes, incluindo os armários de distribuição, as portinholas de entrada dos lotes e os respetivos ramais");
            d.Par("A rede projetada destina-se a ser integrada, após receção, na rede elétrica de serviço público (RESP) explorada pelo operador da rede de distribuição (ORD) na área de concessão, a quem compete a indicação do ponto de ligação, a aprovação do projeto, a fiscalização da obra e a ligação definitiva. As instalações de utilização dos edifícios (a jusante das portinholas) são objeto de projetos próprios e excluem-se do âmbito da presente memória. A rede de iluminação pública, alimentada a partir da mesma infraestrutura, é tratada em memória autónoma.");
            d.Par("A memória organiza-se em duas partes: a memória descritiva, que caracteriza a solução, os materiais e as condições de execução e de ensaio, e a memória justificativa, que apresenta as bases de cálculo, a formulação adotada e os resultados do dimensionamento elétrico da rede.");

            d.Titulo1("Enquadramento legal, regulamentar e normativo");
            d.Par("O projeto foi elaborado de acordo com a legislação e a regulamentação em vigor, designadamente:");
            d.Marcadores(
                "Regulamento de Segurança de Redes de Distribuição de Energia Elétrica em Baixa Tensão (RSRDEEBT), aprovado pelo Decreto Regulamentar n.º 90/84, de 26 de dezembro;",
                "Regras Técnicas das Instalações Elétricas de Baixa Tensão (RTIEBT), aprovadas pela Portaria n.º 949-A/2006, de 11 de setembro, ao abrigo do Decreto-Lei n.º 226/2005, de 28 de dezembro – aplicadas, por analogia, na determinação das potências e dos coeficientes de simultaneidade das instalações de habitação (secção 803);",
                "Decreto-Lei n.º 96/2017, de 10 de agosto, na redação em vigor – regime das instalações elétricas particulares, na fronteira com as instalações de utilização dos lotes;",
                "Decreto-Lei n.º 15/2022, de 14 de janeiro – organização e funcionamento do Sistema Elétrico Nacional, e regulamentação da ERSE aplicável (Regulamento de Relações Comerciais e Regulamento da Qualidade de Serviço);",
                "Decreto-Lei n.º 555/99, de 16 de dezembro (Regime Jurídico da Urbanização e da Edificação), na redação em vigor;",
                "Decreto-Lei n.º 273/2003, de 29 de outubro – condições de segurança e saúde no trabalho em estaleiros temporários ou móveis.");
            d.Par("E as normas e documentos técnicos:");
            d.Marcadores(
                "NP EN 50160 – Características da tensão fornecida pelas redes de distribuição pública de energia elétrica;",
                "HD 603 – Cabos de distribuição de tensão estipulada 0,6/1 kV;",
                "NP EN 60228 – Condutores das almas dos cabos isolados;",
                "IEC 60287 – Cálculo da intensidade de corrente admissível nos cabos (regime permanente);",
                "EN 60269-1 e EN 60269-2 – Fusíveis de baixa tensão (tipo gG);",
                "EN 61439-5 – Conjuntos de aparelhagem de baixa tensão para redes de distribuição pública (armários de distribuição e portinholas);",
                "EN 61386-24 – Sistemas de condutas enterradas para cabos;",
                "Documentos normativos, especificações de materiais e manual de ligações à rede do operador da rede de distribuição.");

            d.Titulo1("Caracterização das necessidades");
            d.Par($"A operação compreende {nl} ({Extenso(nl)}) lotes para {x.M.Uso}, {(nF == nl ? "um fogo por lote" : $"num total de {nF} ({Extenso(nF)}) fogos")}, a alimentar individualmente em baixa tensão. Considerou-se para cada fogo uma potência a requisitar de {N(c.PotenciaLote_kVA, 2)} kVA, em alimentação trifásica, valor que cobre as utilizações correntes de um fogo (iluminação, tomadas, cozinha elétrica, produção de água quente e climatização) e é compatível com a potência mínima a prever pelas RTIEBT para habitações.{(x.M.Uso.Contains("indústria") || x.M.Uso.Contains("comércio") || x.M.Uso.Contains("turístic") ? " Nos lotes de indústria, comércio, serviços ou turismo a potência a requisitar depende da atividade e deverá ser confirmada caso a caso com o operador da rede; o cálculo considera uma instalação de referência por lote." : "")}");
            d.Par($"Para o conjunto da operação, aplicando o coeficiente de simultaneidade correspondente a {nF} fogos ({N(cs, 2)}), resulta uma potência de cálculo de {N(Stot, 1)} kVA, a que corresponde uma corrente de serviço de {N(Ib, 1)} A na saída do posto de transformação. " +
                  (c.PotenciaPT_kVA > 0 ? $"O operador indicou uma potência disponível de {N(c.PotenciaPT_kVA, 0)} kVA no ponto de alimentação, {(Stot <= c.PotenciaPT_kVA ? "suficiente" : "insuficiente")} para a operação." : "A potência disponível no ponto de alimentação deverá ser confirmada pelo operador da rede no pedido de condições de ligação."));

            d.Titulo1("Descrição da solução adotada");
            d.Titulo2("Alimentação e conceção geral");
            d.Par($"A rede será alimentada a partir do {c.Origem}, por uma saída dedicada protegida por fusíveis gG, e desenvolve-se em esquema radial ao longo dos arruamentos, num total de {N(Ltot, 1)} m de cabo, sob os passeios do lado dos lotes. O traçado acompanha as restantes redes de cabos (iluminação pública e telecomunicações), mantendo-se as distâncias regulamentares às redes de água e de gás.");
            d.Par($"A distribuição aos lotes faz-se através de {A.Count} ({Extenso(A.Count)}) armários de distribuição (AD), em regime de entrada e saída do cabo da rede, de onde partem os ramais para as portinholas de cada lote, instaladas no muro de vedação, com acesso pela via pública. Cada armário serve até {c.LotesPorArmario} portinholas, agrupadas pela ordem da rede.");
            d.Quadro("Armários de distribuição e lotes servidos", new[] { "Armário", "N.º de saídas", "Lotes servidos" }, A.Select(l => new[] { a.S(l, "Armario"), a.S(l, "Saidas"), a.S(l, "Lotes") }), new[] { 1.0, 1.0, 3.0 });
            d.Titulo2("Cabos");
            d.Par($"A rede será constituída por cabos de alumínio, isolados a PVC, com bainha exterior em PVC e armadura, do tipo LSVAV (0,6/1 kV), {string.Join(" e ", porCabo.Select(g => $"{g.Key} mm² ({N(g.Sum(l => t.D(l, "L (")), 1)} m)"))}. " +
                  $"Os ramais de ligação às portinholas serão em cabo {c.CaboRamal} mm², num total de {N(Lram, 1)} m. Todos os cabos terão marcação indelével com o fabricante, o tipo, a secção, a tensão estipulada e o ano de fabrico, e serão de modelo aprovado pelo operador da rede.");
            d.Titulo2("Armários e portinholas");
            d.Par("Os armários de distribuição serão de material isolante (poliéster reforçado com fibra de vidro), com grau de proteção mínimo IP44 e IK10, equipados com barramento, bases e fusíveis gG para a saída de cada ramal e para a continuidade da rede, assentes em maciço de betão com tubos de passagem. As portinholas serão do tipo normalizado pelo operador (P100 para alimentação de um fogo), instaladas no muro de vedação de cada lote, a altura acessível, com fecho normalizado e porta voltada para a via pública. A partir da portinhola desenvolver-se-á a instalação de utilização do lote, com a caixa de contagem no limite da propriedade.");

            d.Titulo1("Condições de instalação");
            d.Titulo2("Abertura de valas e assentamento");
            d.Par($"Os cabos serão enterrados diretamente em vala, sob os passeios, a uma profundidade mínima de {N(c.Profundidade, 2)} m medida à geratriz superior do cabo, assentes sobre uma camada de areia fina de 0,10 m e cobertos por outra de igual espessura, seguida de lajeta ou placa de proteção mecânica e de fita de sinalização plástica vermelha com a inscrição \"Atenção – cabos elétricos\", colocada a cerca de 0,20 m acima dos cabos. " +
                  $"Nas travessias de arruamentos e nas entradas de garagem os cabos serão instalados em tubo de PEAD de dupla parede (Ø160 mm para a rede e Ø110 mm para os ramais), a {N(c.ProfundidadeTravessia, 2)} m de profundidade, envolvidos em betão pobre, ficando um tubo de reserva por travessia.");
            d.Par("Os cabos manterão as seguintes distâncias mínimas às restantes infraestruturas, em planta e nos cruzamentos: 0,20 m a cabos de telecomunicações; 0,50 m às condutas de água e de gás (ou 0,20 m com separação por elemento isolante e resistente); e afastamento suficiente aos coletores de drenagem para não interferir com a sua manutenção. Nos cruzamentos, os cabos elétricos passarão sempre que possível por cima das condutas de água e de gás.");
            d.Titulo2("Ligações, terras e marcação");
            d.Par("As ligações e derivações serão executadas exclusivamente nos armários, não sendo admitidas junções enterradas salvo reparação com acessórios termorretrácteis de modelo aprovado. O condutor neutro será ligado à terra no posto de transformação e nos armários de extremidade da rede, com resistência de terra compatível com o regime TT das instalações de utilização, de acordo com o RSRDEEBT. A rede será marcada à superfície por marcos de sinalização nas mudanças de direção e nas travessias, quando exigido pelo operador.");

            d.Titulo1("Ensaios e receção");
            d.Par("Concluída a instalação, e antes do aterro final das valas, serão verificados o traçado, a profundidade e a proteção mecânica dos cabos, sendo elaborado o registo cadastral georreferenciado da rede. A rede será sujeita a ensaio de resistência de isolamento (com tensão contínua de 1 000 V entre condutores e entre condutores e terra), a verificação da continuidade e da ordem das fases, à medição das resistências de terra e a verificação do funcionamento das proteções, com registo dos resultados. A receção e a ligação à rede de serviço público serão efetuadas pelo operador da rede, após apresentação dos registos dos ensaios, das telas finais e da declaração de conformidade do técnico responsável pela execução.");

            Obra(d, "rede de distribuição de energia elétrica");

            d.Parte("II – MEMÓRIA JUSTIFICATIVA");
            d.Titulo1("Bases de cálculo");
            d.Valores("Parâmetros de cálculo adotados", new[]
            {
                ("Tensão composta / simples", $"{N(c.Tensao, 0)} V / {N(c.Tensao / Math.Sqrt(3), 0)} V"),
                ("Potência por lote", $"{N(c.PotenciaLote_kVA, 2)} kVA"),
                ("Fator de potência", N(c.CosPhi, 2)),
                ("Queda de tensão máxima admissível (PT – portinhola)", Pct(c.QuedaMax_pct, 1)),
                ("Fator de correção das intensidades admissíveis", N(c.FatorIz, 2)),
                ("Secção mínima da rede", $"{N(c.SeccaoMinRede, 0)} mm²"),
                ("Cabo dos ramais", $"{c.CaboRamal} mm²"),
            });
            d.Titulo2("Potência de cálculo e coeficientes de simultaneidade");
            d.Par("A potência de cálculo de cada troço resulta do número de lotes alimentados a jusante, afetado do coeficiente de simultaneidade das instalações de habitação definido nas RTIEBT:");
            d.Equacao("S = n · S_{f} · C_{s}(n)", "1");
            d.Variaveis(("S", "potência de cálculo do troço (kVA);"), ("n", "número de lotes (fogos) a jusante;"), ("S_{f}", $"potência por lote ({N(c.PotenciaLote_kVA, 2)} kVA);"), ("C_{s}(n)", "coeficiente de simultaneidade."));
            d.Quadro("Coeficientes de simultaneidade (RTIEBT, secção 803)", new[] { "N.º de fogos", "Cs" },
                c.Simultaneidade.Where(q => q.Length >= 2).OrderBy(q => q[0]).Select(q => new[] { $"≥ {q[0]:0}", N(q[1], 2) }));
            d.Titulo2("Corrente de serviço e intensidade admissível");
            d.Equacao("I_{B} = S / (√3 · U)", "2");
            d.Variaveis(("I_{B}", "corrente de serviço (A);"), ("U", $"tensão composta ({N(c.Tensao, 0)} V)."));
            d.Par($"Cada troço foi verificado à intensidade admissível do cabo enterrado, corrigida por um fator global de {N(c.FatorIz, 2)} que traduz o agrupamento de cabos na vala, a temperatura e a resistividade térmica do solo (IEC 60287), e à proteção contra sobrecargas pelos fusíveis gG, de acordo com as RTIEBT (secção 433):");
            d.Equacao("I_{B} ≤ I_{n} ≤ I'_{z}   e   I_{2} = 1,6 · I_{n} ≤ 1,45 · I'_{z}", "3");
            d.Variaveis(("I_{n}", "corrente estipulada do fusível (A);"), ("I'_{z}", "intensidade admissível corrigida do cabo (A);"), ("I_{2}", "corrente convencional de funcionamento do fusível gG (A)."));
            d.Quadro("Características dos cabos considerados", new[] { "Cabo", "Secção (mm²)", "R a 70 °C (Ω/km)", "X (Ω/km)", "Iz (A)", "I'z (A)" },
                c.Cabos.OrderBy(q => q.Seccao).Select(q => new[] { q.Designacao, N(q.Seccao, 0), N(q.R, 3), N(q.X, 2), N(q.Iz, 0), N(q.Iz * c.FatorIz, 0) }));
            d.Titulo2("Queda de tensão");
            d.Par("A queda de tensão em cada troço, em regime trifásico equilibrado, foi calculada por:");
            d.Equacao("ΔU (%) = 100 · √3 · I_{B} · L · (R · cos φ + X · sen φ) / U", "4");
            d.Variaveis(("L", "comprimento do troço (km);"), ("R, X", "resistência (a 70 °C) e reactância lineares do cabo (Ω/km);"), ("cos φ", $"fator de potência ({N(c.CosPhi, 2)})."));
            d.Par($"A queda de tensão acumulada desde o posto de transformação até à portinhola mais desfavorável não deverá exceder {Pct(c.QuedaMax_pct, 1)}, de forma a garantir, com a regulação do transformador, a tensão de alimentação dentro dos limites de ±10 % da tensão nominal previstos na NP EN 50160. As secções foram aumentadas, a partir da secção mínima, nos troços com maior contribuição para a queda de tensão até ser cumprido o limite.");

            d.Titulo1("Resultados do cálculo");
            d.Quadro("Cálculo da rede de distribuição", new[] { "Troço", "L (m)", "Fogos", "Cs", "S (kVA)", "IB (A)", "Cabo", "I'z (A)", "In (A)", "ΔU (%)", "ΔU acum. (%)" },
                L.Select(l => new[] { t.S(l, "Troco"), N(t.D(l, "L ("), 1), t.S(l, "Fogos") is var fg && fg != "" ? fg : t.S(l, "Lotes"), N(t.D(l, "Coef"), 2), N(t.D(l, "S ("), 1), N(t.D(l, "Ib"), 1), t.S(l, "Cabo"), N(t.D(l, "Iz"), 0), N(t.D(l, "Fusivel"), 0), N(t.D(l, "Queda ("), 3), N(t.D(l, "Queda acumulada"), 3) }));
            if (P.Count > 0)
                d.Quadro("Ramais e quedas de tensão nas portinholas", new[] { "Portinhola", "Armário", "Cabo", "L (m)", "S (kVA)", "ΔU total (%)" },
                    P.Select(l => new[] { p.S(l, "Portinhola"), p.S(l, "Armario"), p.S(l, "Cabo"), N(p.D(l, "L ("), 1), N(p.D(l, "S ("), 2), N(p.D(l, "Queda total"), 3) }));
            bool okQ = qMax <= c.QuedaMax_pct, okI = L.All(l => t.D(l, "Ib") <= t.D(l, "Iz") + 1e-6);
            d.Quadro("Verificação das condições regulamentares", new[] { "Condição", "Limite", "Valor obtido", "Verificação" }, new[]
            {
                new[] { "Queda de tensão máxima (PT – portinhola)", Pct(c.QuedaMax_pct, 1), Pct(qMax, 2), okQ ? "Verifica" : "Não verifica" },
                new[] { "Corrente de serviço ≤ intensidade admissível", "IB ≤ I'z", $"{N(L.Max(l => t.D(l, "Ib") / Math.Max(1, t.D(l, "Iz"))) * 100, 0)} % de I'z (máx.)", okI ? "Verifica" : "Não verifica" },
                new[] { "Potência de cálculo da operação", c.PotenciaPT_kVA > 0 ? $"{N(c.PotenciaPT_kVA, 0)} kVA" : "a confirmar", $"{N(Stot, 1)} kVA", c.PotenciaPT_kVA > 0 ? (Stot <= c.PotenciaPT_kVA ? "Verifica" : "Não verifica") : "–" },
            });
            d.Par("A proteção contra curtos-circuitos e contra contactos indiretos na rede de distribuição é assegurada pelos fusíveis de saída do posto de transformação e pelos fusíveis dos armários, cujos calibres finais deverão ser confirmados pelo operador da rede em função da impedância da rede a montante e da corrente de curto-circuito mínima no extremo de cada saída.");
            d.Titulo1("Quantidades principais");
            d.Quadro("Quantidades principais da rede", new[] { "Designação", "Unidade", "Quantidade" },
                porCabo.Select(g => new[] { $"Cabo {g.Key} mm², enterrado em vala", "m", N(g.Sum(l => t.D(l, "L (")) * 1.03, 1) })
                .Append(new[] { $"Cabo {c.CaboRamal} mm² (ramais)", "m", N(Lram * 1.05, 1) })
                .Append(new[] { "Armário de distribuição, incluindo maciço e equipamento", "un", A.Count.ToString() })
                .Append(new[] { "Portinhola P100, no muro de vedação", "un", nl.ToString() })
                .Append(new[] { "Abertura e fecho de vala em passeio, com areia, proteção e fita", "m", N(Ltot, 1) }));
            d.Nota("Quantidades com acréscimo de 3 % (rede) e 5 % (ramais) para folgas de ligação e subida aos armários.");
            d.Titulo1("Disposições finais");
            Omissos(d);
            Fecho(d, x, "Eletricidade");
            return d;
        }

        // =====================================================================================================
        // ILUMINAÇÃO PÚBLICA
        // =====================================================================================================
        static Docx IluminacaoMem(Ctx x)
        {
            var f = Path.Combine(x.Pasta, Iluminacao.Csv);
            var v = TabelaCsv.Ler(f, 0); var cir = TabelaCsv.Ler(f, 1);
            if (v == null || v.Linhas.Count == 0) return null;
            var c = CriteriosIluminacao.Carregar(x.Pasta, out _, out _);
            var cvia = CriteriosViaria.Carregar(x.Pasta, out _, out _);
            var d = Novo(x, "Rede de iluminação pública");
            var V = v.Linhas; var C = cir?.Linhas ?? new();
            int ncol = V.Sum(l => (int)v.D(l, "Colunas"));
            double Ptot = V.Sum(l => v.D(l, "Colunas") * v.D(l, "Potencia")), Lcir = C.Sum(l => cir.D(l, "L ("));
            double qMax = C.Count > 0 ? C.Max(l => cir.D(l, "Queda acumulada")) : 0;
            string NomeVia(string eixo) => cvia.Vias?.FirstOrDefault(q => q.Eixo == eixo)?.NomeVia is string s && s != "" ? $"{s} ({eixo})" : eixo;

            d.Parte("I – MEMÓRIA DESCRITIVA");
            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "a definição da instalação de iluminação pública dos arruamentos da operação: classes de iluminação, luminárias, colunas, implantação, circuito de alimentação, comando e verificação luminotécnica e energética");
            d.Par("A instalação destina-se a ser integrada na rede de iluminação pública do município, cuja exploração e manutenção estão concessionadas ao operador da rede de distribuição, a quem compete a aprovação dos equipamentos e a ligação. A solução privilegia a segurança e o conforto visual de condutores e peões, a eficiência energética e a limitação da poluição luminosa, em equipamento LED de baixo consumo, regulável, com emissão nula para o hemisfério superior.");

            d.Titulo1("Enquadramento legal e normativo");
            d.Marcadores(
                "EN 13201-2:2015 – Iluminação pública: requisitos de desempenho (classes de iluminação);",
                "EN 13201-3:2015 – Iluminação pública: cálculo do desempenho (malhas de cálculo e grandezas);",
                "EN 13201-4:2015 – Iluminação pública: métodos de medição do desempenho fotométrico;",
                "EN 13201-5:2015 – Iluminação pública: indicadores de desempenho energético (PDI e AECI);",
                "CEN/TR 13201-1:2014 – Iluminação pública: orientações para a seleção das classes de iluminação;",
                "Documento de Referência para a Eficiência Energética na Iluminação Pública (CPI/ADENE);",
                "NP EN 60598-1 e NP EN 60598-2-3 – Luminárias: requisitos gerais e luminárias para iluminação pública;",
                "Série EN 40 – Colunas de iluminação (dimensões, verificação estrutural, proteção contra a corrosão);",
                "Regulamento de Segurança de Redes de Distribuição de Energia Elétrica em Baixa Tensão (Decreto Regulamentar n.º 90/84) e RTIEBT (Portaria n.º 949-A/2006), no que respeita aos circuitos, proteções e terras;",
                "Regulamento (UE) 2019/2020 – conceção ecológica das fontes de luz e dispositivos de comando separados, quando aplicável.");

            d.Titulo1("Descrição da solução");
            d.Titulo2("Classes de iluminação");
            d.Par("As classes de iluminação foram atribuídas de acordo com o CEN/TR 13201-1, em função da função de cada arruamento, da velocidade, da intensidade de tráfego motorizado e pedonal e da envolvente residencial. Nos arruamentos de tráfego motorizado adotaram-se classes C (iluminância na faixa de rodagem, comparáveis às classes M de luminância para pavimentos de referência), e nos arruamentos de carácter local, de velocidade reduzida e com circulação pedonal relevante, classes P (iluminância na faixa e nos passeios).");
            d.Quadro("Classes de iluminação e requisitos (EN 13201-2)", new[] { "Arruamento", "Classe", "Ē mín. (lx)", "Emin (lx)", "Uo mín." },
                V.Select(l => new[] { NomeVia(v.S(l, "Via")), v.S(l, "Classe"), N(v.D(l, "Em req"), 1), v.D(l, "Emin req") > 0 ? N(v.D(l, "Emin req"), 1) : "–", v.D(l, "Uo req") > 0 ? N(v.D(l, "Uo req"), 2) : "–" }), new[] { 2.6, 0.8, 1, 1, 1 });
            d.Titulo2("Luminárias, colunas e implantação");
            d.Par($"Serão instaladas {ncol} ({Extenso(ncol)}) colunas, com luminárias LED de distribuição viária assimétrica, temperatura de cor de {N(c.TemperaturaCor, 0)} K, índice de restituição de cor Ra ≥ 70, grau de proteção IP66 e IK08, classe de isolamento II, emissão para o hemisfério superior nula (ULOR = 0 %) e driver regulável com perfil de redução automática do fluxo durante a madrugada. " +
                  "As colunas serão metálicas, em aço galvanizado por imersão a quente e pintadas, cónicas ou cilíndricas, com porta de visita e caixa de fusíveis e derivação de classe II, fixadas por chumbadouros a maciço de betão dimensionado de acordo com a EN 40.");
            d.Par($"As colunas implantam-se no passeio do lado dos lotes, a {N(c.AfastLancil, 2)} m do lancil, com avanço da luminária de {N(c.Avanco, 2)} m sobre a faixa, em disposição unilateral, com o espaçamento resultante do dimensionamento (quadro seguinte), evitando os acessos aos lotes e as zonas de arborização. Junto aos entroncamentos foi garantida a iluminação da zona de conflito pela colocação de colunas próximas.");
            d.Quadro("Solução por arruamento", new[] { "Arruamento", "Altura (m)", "Luminária", "Espaçamento (m)", "Colunas" },
                V.Select(l => new[] { NomeVia(v.S(l, "Via")), N(v.D(l, "Altura"), 1), $"{N(v.D(l, "Fluxo"), 0)} lm / {N(v.D(l, "Potencia"), 0)} W", N(v.D(l, "Espacamento"), 1), v.S(l, "Colunas") }), new[] { 2.6, 0.9, 1.5, 1.1, 0.8 });
            d.Titulo2("Alimentação e comando");
            d.Par($"A instalação será alimentada a partir de um quadro de iluminação pública (QIP), junto ao ponto de alimentação da rede de baixa tensão, com contagem de energia, proteção diferencial e magnetotérmica dos circuitos e comando por relógio astronómico. O circuito, trifásico com neutro, em cabo {c.Cabo} mm², com {N(Lcir, 0)} m, será instalado em tubo PEAD Ø90 mm na vala da rede de baixa tensão, com as luminárias repartidas equilibradamente pelas três fases. A ligação de cada luminária far-se-á a partir da caixa de derivação da coluna, por cabo de 3 × 2,5 mm² e fusível de proteção.");
            d.Par("Todas as colunas serão ligadas à terra por condutor de cobre nu de 25 mm² que acompanha o circuito, com elétrodos de terra nas extremidades e, no mínimo, a cada cinco colunas, de forma a obter uma resistência de terra inferior a 20 Ω.");
            d.Titulo1("Execução, ensaios e receção");
            d.Par("A execução obedecerá às condições definidas para a rede de baixa tensão quanto a valas, proteção mecânica, sinalização e afastamentos a outras infraestruturas. No final, serão realizados os ensaios de isolamento, de continuidade dos condutores de proteção e de medição das resistências de terra, a verificação do funcionamento do comando e da regulação de fluxo e, em amostra representativa, a medição dos níveis de iluminância de acordo com a EN 13201-4, para confirmação das classes de projeto.");
            Obra(d, "rede de iluminação pública");

            d.Parte("II – MEMÓRIA JUSTIFICATIVA");
            d.Titulo1("Metodologia de cálculo luminotécnico");
            d.Par("O desempenho de cada arruamento foi calculado de acordo com a EN 13201-3, no campo entre duas luminárias consecutivas, com uma malha de pontos espaçados no máximo 3 m no sentido longitudinal e com, pelo menos, três pontos no sentido transversal, a meio de cada intervalo. Em cada ponto somam-se os contributos de todas as luminárias até uma distância de cinco vezes a altura de montagem. A iluminância horizontal num ponto é dada por:");
            d.Equacao("E = Σ I(C, γ) · cos³γ / H² · f_{m}", "1");
            d.Variaveis(("E", "iluminância horizontal mantida (lx);"), ("I(C, γ)", "intensidade luminosa da luminária na direção do ponto (cd);"), ("γ", "ângulo com a vertical;"), ("H", "altura de montagem (m);"), ("f_{m}", $"fator de manutenção ({N(c.FatorManutencao, 2)})."));
            d.Par($"Nesta fase de projeto, a distribuição de intensidades foi representada por um modelo fotométrico genérico de luminária viária LED, de emissão assimétrica, com alcance longitudinal de cerca de {N(2.14 * c.Alongamento, 1)} vezes a altura de montagem, alcance transversal ajustado à largura a iluminar (faixa de rodagem e, nas classes P, passeios) e corte total a 78°, normalizado de forma a que todo o fluxo emitido atinja o plano de cálculo (ULOR = 0 %). Os resultados deverão ser confirmados, na fase de execução, com o ficheiro fotométrico (EULUMDAT ou IES) da luminária efetivamente aprovada, mantendo-se os níveis e as uniformidades mínimas da classe.");
            d.Par($"A escolha da solução de cada arruamento resultou da comparação, para todas as luminárias disponíveis, do maior espaçamento que cumpre a classe (limitado a {N(c.RelacaoEspAltura, 1)} vezes a altura de montagem, para garantir a uniformidade longitudinal), adotando-se a combinação com menor potência instalada por quilómetro. Para evitar a sobre-iluminação, a iluminância média foi ainda limitada a 1,5 vezes o valor da classe, conforme recomendado na EN 13201-2.");
            d.Titulo1("Resultados luminotécnicos");
            d.Quadro("Resultados do cálculo (valores mantidos)", new[] { "Arruamento", "Classe", "Ē (lx)", "Emin (lx)", "Emax (lx)", "Uo", "Verificação" },
                V.Select(l => new[] { NomeVia(v.S(l, "Via")), v.S(l, "Classe"), N(v.D(l, "Emed"), 2), N(v.D(l, "Emin ("), 2), N(v.D(l, "Emax"), 2), N(v.D(l, "Uo obtido"), 2), v.S(l, "Cumpre") == "Sim" ? "Verifica" : "Não verifica" }), new[] { 2.4, 0.8, 0.9, 0.9, 0.9, 0.8, 1.1 });
            d.Titulo1("Desempenho energético");
            d.Par("O desempenho energético foi avaliado pelos indicadores da EN 13201-5: o indicador de densidade de potência (PDI), que relaciona a potência do sistema com a iluminância média e a área iluminada, e o indicador anual de consumo de energia (AECI):");
            d.Equacao("D_{P} = P / Σ(Ē_{i} · A_{i})", "2");
            d.Equacao("D_{E} = Σ(P_{j} · t_{j}) / A", "3");
            d.Variaveis(("D_{P}", "PDI (W/(lx·m²));"), ("D_{E}", "AECI (kWh/(m²·ano));"), ("P", "potência do sistema (W);"), ("Ē, A", "iluminância média mantida (lx) e área da zona (m²);"),
                        ("t", $"horas de funcionamento ({N(c.HorasAno, 0)} h/ano, com redução de {N(c.Regulacao_pct, 0)} % do fluxo durante 6 h por noite)."));
            d.Quadro("Indicadores de desempenho energético", new[] { "Arruamento", "P (W)", "Área de cálculo (m²/vão)", "PDI (W/(lx·m²))", "AECI (kWh/(m²·ano))" },
                V.Select(l => new[] { NomeVia(v.S(l, "Via")), N(v.D(l, "Potencia"), 0), N(v.D(l, "Largura") * v.D(l, "Espacamento"), 1), N(v.D(l, "PDI"), 3), N(v.D(l, "AECI"), 2) }));
            d.Par($"A potência total instalada é de {N(Ptot / 1000, 2)} kW, com um consumo anual estimado de {N(Ptot * c.HorasAno * (1 - c.Regulacao_pct / 100 * 6 / 11.2) / 1000, 0)} kWh/ano. Os valores de PDI obtidos situam-se na gama dos sistemas LED eficientes para este tipo de arruamentos.");
            d.Titulo1("Circuito de alimentação");
            d.Par("A queda de tensão no circuito foi calculada com a expressão (4) da memória da rede de baixa tensão, admitindo as cargas equilibradas pelas três fases e o fator de potência dos drivers LED (0,95), não devendo exceder 3 % entre o QIP e a luminária mais afastada (RTIEBT, secção 525).");
            if (C.Count > 0)
                d.Quadro("Cálculo do circuito de iluminação pública", new[] { "Troço", "Até", "L (m)", "Colunas", "P (W)", "I (A)", "ΔU acum. (%)" },
                    C.Select(l => new[] { cir.S(l, "Troco"), cir.S(l, "Ate"), N(cir.D(l, "L ("), 1), cir.S(l, "Colunas"), N(cir.D(l, "P ("), 0), N(cir.D(l, "I ("), 2), N(cir.D(l, "Queda acumulada"), 3) }));
            d.Quadro("Verificação do circuito", new[] { "Condição", "Limite", "Valor obtido", "Verificação" }, new[]
            { new[] { "Queda de tensão máxima", Pct(c.QuedaMax_pct, 1), Pct(qMax, 2), qMax <= c.QuedaMax_pct ? "Verifica" : "Não verifica" } });
            d.Titulo1("Quantidades principais");
            d.Quadro("Quantidades principais", new[] { "Designação", "Unidade", "Quantidade" }, V.GroupBy(l => (v.D(l, "Altura"), v.D(l, "Potencia"))).Select(g => new[] { $"Coluna de {N(g.Key.Item1, 0)} m com luminária LED de {N(g.Key.Item2, 0)} W", "un", g.Sum(l => (int)v.D(l, "Colunas")).ToString() })
                .Append(new[] { $"Cabo {c.Cabo} mm² em tubo PEAD Ø90", "m", N(Lcir, 1) }).Append(new[] { "Quadro de iluminação pública (QIP)", "un", "1" }));
            d.Titulo1("Disposições finais");
            Omissos(d);
            Fecho(d, x, "Iluminacao");
            return d;
        }
    }
}
