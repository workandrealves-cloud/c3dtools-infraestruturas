using System;
using System.Linq;

namespace C3DTools
{
    public static partial class Memorias
    {
        /// Distância de visibilidade de paragem (m) para V (km/h), em patamar: tempo de reação 2 s e atrito longitudinal 0,35.
        static double Dvp(double v) => v * 2 / 3.6 + v * v / (254 * 0.35);

        /// Memória da rede viária (Viaria_calculo.json + C3DTools_viaria.json).
        static Docx Viaria(Ctx x)
        {
            var vias = ResumoVia.Ler(x.Pasta);
            if (vias == null || vias.Count == 0) return null;
            var c = CriteriosViaria.Carregar(x.Pasta, out _, out _);
            var pt = c.PerfilTipo;
            var d = Novo(x, "Rede viária e arranjos exteriores");
            double Ltot = vias.Sum(v => v.Comprimento);
            double esc = vias.Sum(v => v.Escavacao), ate = vias.Sum(v => v.Aterro);
            double iMax = vias.Max(v => v.Vertices.Count > 1 ? v.Vertices.Max(q => Math.Max(Math.Abs(q.IAntes), Math.Abs(q.IDepois))) : 0) * 100;
            var convexos = vias.SelectMany(v => v.Vertices.Where(q => q.LCurva > 0 && q.IDepois < q.IAntes)).ToList();
            var concavos = vias.SelectMany(v => v.Vertices.Where(q => q.LCurva > 0 && q.IDepois > q.IAntes)).ToList();
            double rConv = convexos.Count > 0 ? convexos.Min(q => q.Raio) : double.NaN, rConc = concavos.Count > 0 ? concavos.Min(q => q.Raio) : double.NaN;
            // velocidade compatível com o menor raio convexo (visibilidade de paragem, h1 = 1,05 m, h2 = 0,15 m)
            double k = 2 * Math.Pow(Math.Sqrt(1.05) + Math.Sqrt(0.15), 2);
            double vVis = double.NaN;
            if (!double.IsNaN(rConv)) { vVis = 20; while (vVis < 120 && Math.Pow(Dvp(vVis + 1), 2) / k <= rConv) vVis++; }
            double rPlanta = vias.SelectMany(v => v.Curvas).Select(q => q.Raio).DefaultIfEmpty(double.NaN).Min();
            double larguraTot = pt.LarguraFaixa + pt.PasseioEsquerdo + pt.PasseioDireito + 2 * pt.LancilLargura;

            // =====================================================================================
            d.Parte("I – MEMÓRIA DESCRITIVA");
            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "a definição geométrica (em planta, perfil longitudinal e perfis transversais), a terraplenagem, a pavimentação e as condições de execução dos arruamentos e passeios da operação");
            d.Par($"Integram o projeto {vias.Count} ({Extenso(vias.Count)}) arruamento(s), com uma extensão total de {N(Ltot)} m medida ao eixo: {string.Join("; ", vias.Select(v => $"{v.Nome} ({v.Eixo}), com {N(v.Comprimento)} m"))}. " +
                  "Os arruamentos destinam-se ao acesso local aos lotes, com tráfego essencialmente de residentes e de serviços (recolha de resíduos, emergência), e asseguram a ligação à malha viária existente.");
            d.Par("O projeto viário serve também de base geométrica às restantes infraestruturas: as superfícies de pavimento acabado resultantes do perfil longitudinal e dos perfis transversais tipo foram usadas como cotas de tampa das câmaras e de recobrimento das redes enterradas, garantindo a coerência altimétrica entre especialidades.");

            d.Titulo1("Enquadramento legal, normativo e documentos de referência");
            d.Marcadores(
                "Decreto-Lei n.º 555/99, de 16 de dezembro (RJUE), na redação em vigor, e Portaria n.º 113/2015, de 22 de abril;",
                "Decreto-Lei n.º 163/2006, de 8 de agosto, na redação em vigor – regime da acessibilidade aos edifícios e estabelecimentos que recebem público, via pública e edifícios habitacionais (normas técnicas de acessibilidade);",
                "Decreto Regulamentar n.º 22-A/98, de 1 de outubro, na redação em vigor – Regulamento de Sinalização do Trânsito;",
                "Decreto-Lei n.º 102-D/2020, de 10 de dezembro – regime geral da gestão de resíduos, incluindo resíduos de construção e demolição;",
                "Decreto n.º 41821, de 11 de agosto de 1958, e Decreto-Lei n.º 273/2003, de 29 de outubro (segurança e saúde em estaleiros);",
                $"Regulamentos municipais de urbanização e edificação e de obras na via pública do concelho de {(string.IsNullOrWhiteSpace(x.M.Concelho) ? "intervenção" : x.M.Concelho)};",
                "Norma de Traçado da ex-JAE (1994) e Manual de Conceção de Pavimentos para a Rede Rodoviária Nacional (MACOPAV, ex-JAE, 1995), como referências técnicas;",
                "Caderno de Encargos Tipo Obra da Infraestruturas de Portugal, quanto às características dos materiais e à execução de terraplenagens e pavimentos;",
                "NP EN 13108-1 (misturas betuminosas – betão betuminoso), NP EN 12591 (betumes de pavimentação), NP EN 13242 (agregados para materiais não ligados), NP EN 1340 (lancis de betão) e NP EN 1338 (blocos de betão para pavimentos);",
                "Especificação LNEC E 197 (ensaio de compactação de solos) e demais especificações LNEC aplicáveis ao controlo de qualidade de solos e agregados.");

            d.Titulo1("Caracterização do local");
            d.Par($"O terreno natural ao longo dos eixos varia entre as cotas {N(vias.Min(v => v.TerrenoMin))} m e {N(vias.Max(v => v.TerrenoMax))} m. A topografia, de declive acentuado, é o principal condicionante do traçado: a rasante foi ajustada ao terreno de forma a minimizar a terraplenagem e a garantir o acesso a cada lote a cotas compatíveis com a implantação das edificações e com a drenagem gravítica dos lotes.");

            d.Titulo1("Traçado em planta");
            d.Par("Os eixos em planta acompanham os arruamentos definidos no desenho urbano da operação e as vias existentes a que ligam, sendo constituídos por alinhamentos retos e curvas circulares." +
                  (double.IsNaN(rPlanta) ? "" : rPlanta >= 12
                    ? $" O menor raio em planta é de {N(rPlanta, 1)} m, compatível com a circulação a baixa velocidade de veículos ligeiros e pesados de serviço (recolha de resíduos, socorro)."
                    : $" O menor raio ao eixo é de {N(rPlanta, 1)} m, em mudanças de direção onde a circulação se faz a velocidade muito reduzida; sendo inferior ao raio de viragem dos veículos pesados de serviço (da ordem de 12 m), deverá ser verificada a giração destes veículos (recolha de resíduos e socorro) nessas curvas, alargando-se a faixa de rodagem ou ajustando os lancis onde necessário."));
            foreach (var v in vias.Where(v => v.Curvas.Count > 0))
                d.Quadro($"Curvas em planta – {v.Nome}", new[] { "Curva", "Km inicial", "Km final", "Desenvolvimento (m)", "Raio (m)", "Ângulo (°)" },
                    v.Curvas.Select((q, i) => new[] { $"C{i + 1}", N(q.Km0), N(q.Km1), N(q.Km1 - q.Km0), N(q.Raio, 1), N(q.Delta, 1) }), new[] { 0.7, 1, 1, 1.1, 1, 0.9 });

            d.Titulo1("Perfil longitudinal");
            d.Par($"A rasante é constituída por trainéis retos concordados por curvas parabólicas de 2.º grau, simétricas. Foram fixados os seguintes critérios: inclinação mínima de {Pct(c.InclinacaoMin * 100, 1)}, que garante o escoamento longitudinal das águas pluviais junto aos lancis; inclinação máxima de {Pct(c.InclinacaoMax * 100, 0)}; raios mínimos de {N(c.RaioConvexoMin, 0)} m nas concordâncias convexas e de {N(c.RaioConcavoMin, 0)} m nas côncavas; e afastamento mínimo entre vértices de {N(c.DistMinVertices, 0)} m.");
            if (iMax <= 7.0) d.Par($"A inclinação máxima adotada ({Pct(iMax, 1)}) está dentro dos valores correntes para arruamentos urbanos de acesso local, não exigindo medidas especiais de aderência.");
            else d.Par($"A inclinação máxima adotada ({Pct(iMax, 1)}) é superior aos valores recomendados para estradas pela Norma de Traçado, o que é inevitável e corrente em arruamentos urbanos de acesso local implantados em encosta: a rasante tem de acompanhar o terreno para permitir o acesso aos lotes e a ligação às vias existentes, sem taludes ou muros de grande altura. " +
                  "Nestes troços a velocidade praticada é necessariamente baixa e a superfície de desgaste deverá ter boa rugosidade; nos trainéis mais inclinados deverá ser avaliada, em fase de execução, a aplicação de revestimento antiderrapante.");
            foreach (var v in vias)
                d.Quadro($"Vértices da rasante – {v.Nome}", new[] { "Vértice", "Km", "Cota (m)", "i antes (%)", "i depois (%)", "L concord. (m)", "Raio (m)" },
                    v.Vertices.Select((q, i) => new[] { $"V{i}", N(q.Km), N(q.Cota), i == 0 ? "–" : N(q.IAntes * 100), i == v.Vertices.Count - 1 ? "–" : N(q.IDepois * 100), q.LCurva > 0 ? N(q.LCurva) : "–", q.Raio > 0 ? N(q.Raio, 0) : "–" }),
                    new[] { 0.7, 0.9, 0.9, 0.9, 0.9, 1, 0.8 });

            d.Titulo1("Perfil transversal tipo");
            d.Par($"O perfil transversal tipo tem {N(larguraTot)} m de largura total: faixa de rodagem com {N(pt.LarguraFaixa)} m, " +
                  (pt.DuasAguas ? $"com inclinação transversal de {Pct(pt.InclinacaoTransversal * 100, 1)} para cada lado a partir do eixo (perfil em duas águas)" : $"com inclinação transversal única de {Pct(pt.InclinacaoTransversal * 100, 1)}") +
                  $", delimitada por lancis de betão com {N(pt.LancilLargura)} m de largura e {N(pt.LancilAltura)} m de espelho, e passeios com {N(pt.PasseioEsquerdo)} m (lado esquerdo) e {N(pt.PasseioDireito)} m (lado direito), inclinados a {Pct(pt.InclinacaoPasseio * 100, 1)} para a faixa de rodagem.");
            d.Par($"A largura da faixa permite o cruzamento de dois veículos ligeiros e a passagem de veículos pesados de serviço. {(Math.Min(pt.PasseioEsquerdo, pt.PasseioDireito) >= 1.5 ? "Os passeios, com largura igual ou superior a 1,50 m, cumprem" : $"Os passeios têm {N(Math.Min(pt.PasseioEsquerdo, pt.PasseioDireito))} m no lado mais estreito, abaixo dos 1,50 m de referência; deverá ser garantido, pelo menos, o cumprimento d")}as normas técnicas de acessibilidade do Decreto-Lei n.º 163/2006 (largura livre de percurso acessível não inferior a 1,20 m, inclinação transversal não superior a 2 %), devendo os lancis ser rebaixados nas passadeiras e nos acessos aos lotes, com rampas de inclinação não superior a 8 %.");
            d.Par($"Fora da plataforma, a ligação ao terreno faz-se por taludes com inclinação de 1/{N(pt.TaludeEscavacao, 1)} (V/H) em escavação e de 1/{N(pt.TaludeAterro, 1)} em aterro, ou por muros, onde o espaço disponível o exija.");

            d.Titulo1("Pavimentação");
            d.Par("Não existindo estudo de tráfego, e tratando-se de arruamentos de acesso local com tráfego pesado muito reduzido (recolha de resíduos e serviços), dimensionou-se o pavimento para a classe de tráfego mais baixa do MACOPAV, adotando-se estruturas correntes, do lado da segurança, sobre uma fundação de capacidade de suporte média (leito do pavimento com CBR ≥ 10 %, a confirmar em obra):");
            d.Quadro("Estrutura do pavimento da faixa de rodagem", new[] { "Camada", "Espessura (m)" },
                pt.CamadasFaixa.Select(q => new[] { q.Nome, N(q.Espessura) }).Append(new[] { "**Total**", $"**{N(pt.CamadasFaixa.Sum(q => q.Espessura))}**" }), new[] { 3.2, 1.0 }, primeiraEsq: true);
            d.Quadro("Estrutura do pavimento dos passeios", new[] { "Camada", "Espessura (m)" },
                pt.CamadasPasseio.Select(q => new[] { q.Nome, N(q.Espessura) }).Append(new[] { "**Total**", $"**{N(pt.CamadasPasseio.Sum(q => q.Espessura))}**" }), new[] { 3.2, 1.0 }, primeiraEsq: true);
            d.Par("As misturas betuminosas obedecerão à NP EN 13108-1, com betume de pavimentação 35/50 (NP EN 12591). Entre camadas betuminosas e sobre a base granular serão aplicadas regas de colagem e de impregnação com emulsão betuminosa catiónica. As camadas granulares em agregado britado de granulometria extensa (ABGE) obedecerão à NP EN 13242 e serão compactadas a pelo menos 95 % da baridade seca máxima do ensaio de compactação pesada (Especificação LNEC E 197).");
            d.Par("Os lancis serão de betão (NP EN 1340), assentes sobre fundação e com escoramento em betão C16/20. Os passeios serão em blocos de betão (NP EN 1338) assentes sobre almofada de areia e base em ABGE, confinados pelos lancis.");

            d.Titulo1("Terraplenagem");
            d.Par($"Os volumes de terraplenagem foram calculados pelo método das áreas médias entre perfis transversais consecutivos, espaçados de {N(c.IntervaloPerfis, 0)} m e acrescidos de perfis nos pontos notáveis do traçado (inícios e fins de curva e vértices da rasante). As áreas de escavação e de aterro de cada perfil são medidas entre o terreno natural e a linha de terraplenagem (fundo da caixa do pavimento e taludes):");
            d.Equacao("V = Σ d_{i} · (A_{i} + A_{i+1}) / 2", "1");
            d.Quadro("Volumes de terraplenagem", new[] { "Arruamento", "Comprimento (m)", "N.º de perfis", "Escavação (m³)", "Aterro (m³)" },
                vias.Select(v => new[] { v.Nome, N(v.Comprimento), v.NumPerfis.ToString(), N(v.Escavacao, 1), N(v.Aterro, 1) })
                    .Append(new[] { "**Total**", $"**{N(Ltot)}**", $"**{vias.Sum(v => v.NumPerfis)}**", $"**{N(esc, 1)}**", $"**{N(ate, 1)}**" }), new[] { 1.8, 1, 0.8, 1, 1 }, primeiraEsq: true);
            d.Par(esc > ate
                ? $"O balanço é excedentário em cerca de {N(esc - ate, 0)} m³ (sem considerar empolamento). Os solos de boa qualidade serão reutilizados nos aterros e nos arranjos exteriores; os excedentes serão conduzidos a destino final adequado, nos termos do regime de gestão de resíduos de construção e demolição."
                : $"O balanço é deficitário em cerca de {N(ate - esc, 0)} m³, que serão obtidos de mancha de empréstimo com solos de qualidade aprovada pela fiscalização.");
            d.Par("Os aterros serão executados por camadas de espessura não superior a 0,30 m, compactadas à humidade ótima até 95 % da baridade seca máxima (Especificação LNEC E 197). O leito do pavimento (0,30 m superiores da terraplenagem) será constituído por solos selecionados, compactados a 98 %.");

            d.Titulo1("Drenagem superficial, sinalização e equipamento");
            d.Par("As águas pluviais da plataforma escoam transversalmente para os lancis e longitudinalmente ao longo destes até aos sumidouros, a definir no projeto da rede pluvial. A inclinação longitudinal mínima garante a autolimpeza das valetas formadas pelos lancis.");
            d.Par("A sinalização vertical e horizontal será executada de acordo com o Regulamento de Sinalização do Trânsito e as normas de marcas rodoviárias e de sinalização da ex-JAE, em particular nas interseções com as vias existentes (sinalização de cedência de passagem ou de paragem obrigatória) e nas passadeiras.");
            Obra(d, "rede viária");
            d.Titulo1("Manutenção dos pavimentos");
            d.Par("Recomenda-se a inspeção anual dos pavimentos e a selagem atempada de fendas, de forma a impedir a entrada de água nas camadas granulares, principal causa de degradação estrutural dos pavimentos flexíveis. As tampas de câmaras e as grelhas de sumidouros deverão ficar perfeitamente niveladas com o pavimento acabado, para evitar ruído e degradação localizada.");
            d.Par("As intervenções futuras nas redes enterradas deverão ser feitas com reposição integral das camadas do pavimento, com as mesmas espessuras e materiais, e com corte prévio do pavimento betuminoso em linha reta, de forma a garantir a continuidade estrutural e a regularidade da superfície.");
            Omissos(d);

            // =====================================================================================
            d.Parte("II – MEMÓRIA JUSTIFICATIVA");
            d.Titulo1("Bases teóricas do traçado em perfil");
            d.Titulo2("Concordâncias verticais parabólicas");
            d.Par("Nas concordâncias de 2.º grau entre trainéis de inclinações i_{1} e i_{2}, o comprimento da concordância L e o raio no vértice R relacionam-se por:");
            d.Equacao("L = R · |i_{2} − i_{1}|", "2");
            d.Equacao("z(x) = z_{0} + i_{1} · x + (i_{2} − i_{1}) · x² / (2L)", "3");
            d.Par("em que x é a distância ao início da concordância e z_{0} a cota nesse ponto (sobre o prolongamento do trainel de entrada).");
            d.Titulo2("Raio mínimo convexo – visibilidade de paragem");
            d.Par("Nas concordâncias convexas o raio deve garantir a distância de visibilidade de paragem D_{p}, que soma o percurso durante o tempo de perceção-reação e a distância de travagem:");
            d.Equacao("D_{p} = V · t_{r} / 3,6 + V² / [254 · (f_{l} ± i)]", "4");
            d.Equacao("R_{min} = D_{p}² / [2 · (√h_{1} + √h_{2})²]        (D_{p} < L)", "5");
            d.Variaveis(("V", "velocidade (km/h);"), ("t_{r}", "tempo de perceção-reação (2 s);"), ("f_{l}", "coeficiente de atrito longitudinal (0,35 a baixa velocidade);"),
                        ("h_{1}", "altura dos olhos do condutor (1,05 m);"), ("h_{2}", "altura do obstáculo (0,15 m)."));
            if (!double.IsNaN(rConv))
                d.Par($"O menor raio convexo adotado, R = {N(rConv, 0)} m, garante a distância de visibilidade de paragem para velocidades até cerca de {N(vVis, 0)} km/h (D_{{p}} = {N(Dvp(vVis), 1)} m), compatível com a velocidade praticável em arruamentos residenciais de acesso local com estas inclinações, a moderar pelo próprio desenho urbano e pela sinalização (zona de coexistência ou limite de 30 km/h).");
            d.Titulo2("Raio mínimo côncavo – conforto");
            d.Par("Nas concordâncias côncavas o raio é condicionado pelo conforto dos ocupantes, limitando a aceleração vertical a um valor a:");
            d.Equacao("R_{min} = V² / (12,96 · a)", "6");
            if (!double.IsNaN(rConc))
            {
                double vConf = Math.Sqrt(rConc * 12.96 * 0.5);
                d.Par($"Com a = 0,5 m/s², valor admissível em meio urbano a baixa velocidade, o menor raio côncavo adotado (R = {N(rConc, 0)} m) é adequado a velocidades até {N(vConf, 0)} km/h.");
            }
            d.Titulo2("Escoamento superficial");
            d.Par($"A inclinação longitudinal mínima de {Pct(c.InclinacaoMin * 100, 1)} e a inclinação transversal de {Pct(pt.InclinacaoTransversal * 100, 1)} garantem uma linha de maior declive da plataforma suficiente para evitar a acumulação de água e a formação de lâminas de água na faixa de rodagem, que comprometeriam a aderência.");

            d.Titulo1("Perfis transversais e cálculo de volumes");
            d.Par("Em cada perfil transversal calcula-se a cota de projeto no eixo pela rasante, desenha-se o perfil tipo (faixa, lancis, passeios e caixa do pavimento) e determinam-se os pontos de entrada dos taludes no terreno natural, obtendo-se as áreas de escavação e de aterro. No quadro seguinte resumem-se, por perfil, as cotas do terreno e de projeto no eixo e as áreas calculadas.");
            foreach (var v in vias)
                d.Quadro($"Perfis transversais – {v.Nome}", new[] { "Perfil", "Km", "Cota terreno (m)", "Cota projeto (m)", "Diferença (m)", "Área escav. (m²)", "Área aterro (m²)" },
                    v.Perfis.Select(p => new[] { p.Nome, N(p.Km), N(p.CotaTerreno), N(p.CotaProjeto), N(p.CotaProjeto - p.CotaTerreno), N(p.AreaEscavacao), N(p.AreaAterro) }),
                    new[] { 0.8, 0.8, 1, 1, 0.9, 1, 1 });

            d.Titulo1("Conclusão");
            d.Par($"Os arruamentos projetados, com {N(Ltot)} m de extensão, garantem o acesso a todos os lotes e a ligação à rede viária existente, com uma geometria ajustada à topografia, perfis transversais que cumprem as normas de acessibilidade e pavimentos adequados ao tráfego previsto. As peças desenhadas (planta de traçado, perfis longitudinais, perfis transversais e perfil transversal tipo) complementam e fazem parte integrante da presente memória.");
            foreach (var v in vias.Where(v => v.Avisos.Count > 0))
                d.Nota($"Notas do cálculo ({v.Nome}): " + string.Join("; ", v.Avisos) + ".");
            Fecho(d, x, "Viaria");
            return d;
        }
    }
}
