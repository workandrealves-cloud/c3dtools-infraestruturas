using System;
using System.IO;
using System.Linq;

namespace C3DTools
{
    public static partial class Memorias
    {
        // =====================================================================================================
        // ITUR
        // =====================================================================================================
        static Docx IturMem(Ctx x)
        {
            var f = Path.Combine(x.Pasta, Itur.Csv);
            var k = TabelaCsv.Ler(f, 0); var lg = TabelaCsv.Ler(f, 1); var tr = TabelaCsv.Ler(f, 2);
            if (k == null || k.Linhas.Count == 0) return null;
            var c = CriteriosItur.Carregar(x.Pasta, out _, out _);
            var d = Novo(x, "Infraestruturas de telecomunicações (ITUR)");
            var K = k.Linhas; var G = lg?.Linhas ?? new(); var T = tr?.Linhas ?? new();
            double Lp = T.Sum(l => tr.D(l, "L (")), Ll = G.Sum(l => lg.D(l, "L ("));
            int nl = G.Count;

            d.Parte("I – MEMÓRIA DESCRITIVA");
            d.Titulo1("Introdução e enquadramento");
            Enquadramento(d, x, "o projeto das infraestruturas de telecomunicações em loteamentos, urbanizações e conjuntos de edifícios (ITUR) da operação, compreendendo a rede de tubagens, as câmaras de visita e as ligações aos lotes, que permitirão aos operadores de comunicações eletrónicas instalar as suas redes de cabos até às infraestruturas de telecomunicações dos edifícios (ITED)");
            d.Par($"Trata-se de uma {c.Tipo}, uma vez que as infraestruturas se implantam em espaço a integrar no domínio público municipal; após a receção das obras de urbanização, a ITUR integra o domínio municipal e fica disponível, em condições de igualdade e não discriminação, para todos os operadores. O projeto limita-se à rede de tubagens e câmaras (infraestrutura passiva de suporte); os cabos de pares de cobre, coaxiais e de fibra ótica serão instalados pelos operadores.");
            d.Titulo1("Enquadramento legal e normativo");
            d.Marcadores(
                "Decreto-Lei n.º 123/2009, de 21 de maio, na redação em vigor – regime jurídico da construção, do acesso e da instalação de redes e infraestruturas de comunicações eletrónicas (ITUR e ITED);",
                "Manual ITUR – Prescrições e Especificações Técnicas das Infraestruturas de Telecomunicações em Loteamentos, Urbanizações e Conjuntos de Edifícios, 3.ª edição (ANACOM);",
                "Manual ITED, 4.ª edição (ANACOM), na fronteira com as infraestruturas dos edifícios;",
                "Lei n.º 16/2022, de 16 de agosto (Lei das Comunicações Eletrónicas);",
                "Decreto-Lei n.º 555/99, de 16 de dezembro (RJUE), na redação em vigor;",
                "EN 61386-24 – Sistemas de condutas enterradas para cabos;",
                "EN 50174-3 – Planeamento e práticas de instalação de cablagem no exterior de edifícios;",
                "EN 124 – Dispositivos de fecho para zonas de circulação de veículos e peões (tampas das câmaras).");
            d.Titulo1("Descrição da solução");
            d.Titulo2("Conceção geral");
            d.Par($"A rede de tubagens desenvolve-se sob os passeios, ao longo dos arruamentos, num total de {N(Lp, 1)} m, com origem numa câmara de visita de ligação às redes dos operadores ({c.Ligacao}). A rede principal é constituída por {Itur.TextoPrincipal(c)} em {c.Material}, que asseguram a passagem de cabos de vários operadores e uma reserva para utilizações futuras.");
            d.Par($"Ao longo da rede serão construídas {K.Count} ({Extenso(K.Count)}) câmaras de visita multioperador, localizadas na ligação aos operadores, nas derivações, nas mudanças de direção acentuadas (mais de {N(c.AnguloCamara, 0)}°), em frente dos lotes e de forma a que a distância entre câmaras consecutivas não exceda {N(c.DistMaxCamaras, 0)} m, de modo a facilitar a instalação dos cabos por tração ou sopragem. Cada um dos {nl} ({Extenso(nl)}) lotes será ligado à câmara mais próxima da rede por {Itur.TextoLote(c)}, num total de {N(Ll, 1)} m, até à câmara/caixa de entrada do lote, onde se faz a fronteira com a ITED do edifício.");
            d.Quadro("Câmaras de visita", new[] { "Câmara", "Tipo", "Dimensões interiores (m)", "Função" },
                K.Select(l => new[] { k.S(l, "Camara"), k.S(l, "Tipo"), $"{N(k.D(l, "Comprimento"), 2)} × {N(k.D(l, "Largura"), 2)} × {N(k.D(l, "Profundidade"), 2)}", k.S(l, "Motivo") }), new[] { 0.8, 0.8, 1.6, 2.6 });
            d.Titulo2("Materiais");
            d.Par($"Os tubos serão de {c.Material}, lisos no interior, conformes à EN 61386-24, com resistência à compressão adequada à profundidade e às cargas de tráfego, fornecidos com guia de enfiamento e tampões nas extremidades. As câmaras serão em betão (pré-fabricadas ou betonadas no local), com fundo drenante, tampa em ferro fundido dúctil das classes B125 (passeios) ou D400 (zonas de circulação de veículos) conforme a EN 124, com a identificação \"Telecomunicações\" e fecho que impeça a abertura não autorizada.");
            d.Titulo1("Condições de instalação");
            d.Par($"As tubagens serão assentes em vala, com recobrimento mínimo de {N(c.Recobrimento, 2)} m nos passeios e de {N(c.RecobrimentoTravessia, 2)} m nas travessias dos arruamentos, sobre almofada de areia e com envolvimento em areia ou betão pobre nas travessias, e sinalizadas por fita plástica com a inscrição \"Telecomunicações\" a cerca de 0,30 m acima dos tubos. Os tubos entrarão nas câmaras pelas paredes, com as extremidades seladas e afastadas pelo menos 0,10 m do fundo, e manterão afastamentos mínimos de 0,20 m às redes elétricas, com cruzamentos preferencialmente perpendiculares.");
            d.Par("Em toda a extensão os tubos serão instalados com uma pendente mínima para as câmaras, de forma a evitar a acumulação de água, e ficarão com guia de enfiamento. Os tubos não utilizados serão tamponados nas duas extremidades.");
            d.Titulo1("Ensaios e cadastro");
            d.Par("Antes do fecho das valas será verificada a continuidade e a desobstrução de todos os tubos (passagem de mandril calibrado), registados os resultados e elaborado o cadastro georreferenciado da ITUR, com a identificação dos tubos e câmaras, a incluir nas telas finais e no termo de responsabilidade do instalador, a entregar ao município e a disponibilizar no Sistema de Informação de Infraestruturas Aptas (SIIA), quando aplicável.");
            Obra(d, "rede de telecomunicações (ITUR)");
            d.Parte("II – MEMÓRIA JUSTIFICATIVA");
            d.Titulo1("Dimensionamento da rede de tubagens");
            d.Par($"O dimensionamento das tubagens resulta das prescrições do Manual ITUR para urbanizações, considerando a coexistência de pelo menos três operadores (pares de cobre, cabo coaxial e fibra ótica) e a reserva para expansão. Para {nl} lotes de {x.M.Uso}, a solução adotada ({Itur.TextoPrincipal(c)} na rede principal e {Itur.TextoLote(c)} por lote) assegura uma via dedicada por operador e uma reserva de, pelo menos, uma via na rede principal.");
            d.Nota("Nota: as quantidades mínimas de tubos, os diâmetros e os tipos de câmaras adotados devem ser confirmados com o Manual ITUR em vigor e com eventuais requisitos técnicos do município.");
            d.Quadro("Troços da rede principal", new[] { "Troço", "De", "Para", "L (m)", "Tubagem" }, T.Select(l => new[] { tr.S(l, "Troco"), tr.S(l, "De"), tr.S(l, "Para"), N(tr.D(l, "L ("), 1), tr.S(l, "Tubos") }), new[] { 0.7, 0.7, 0.7, 0.8, 2.6 });
            d.Quadro("Ligações aos lotes", new[] { "Lote", "Câmara", "Tubagem", "L (m)" }, G.Select(l => new[] { lg.S(l, "Ligacao"), lg.S(l, "Camara"), lg.S(l, "Tubos"), N(lg.D(l, "L ("), 1) }));
            d.Titulo1("Quantidades principais");
            int nTub = c.TubosPrincipal, nTri = c.Tritubos;
            d.Quadro("Quantidades principais", new[] { "Designação", "Unidade", "Quantidade" },
                new[] { new[] { $"Tubo PEAD Ø{c.DiamPrincipal} mm (rede principal)", "m", N(Lp * nTub * 1.03, 1) } }
                .Concat(nTri > 0 ? new[] { new[] { "Tritubo PEAD Ø40 mm", "m", N(Lp * nTri * 1.03, 1) } } : Array.Empty<string[]>())
                .Append(new[] { $"Tubo PEAD Ø{c.DiamLote} mm (ligações aos lotes)", "m", N(Ll * c.TubosLote * 1.05, 1) })
                .Concat(K.GroupBy(l => k.S(l, "Tipo")).Select(g => new[] { $"Câmara de visita {g.Key}", "un", g.Count().ToString() }))
                .Append(new[] { "Câmara/caixa de entrada de lote", "un", nl.ToString() })
                .Append(new[] { "Abertura e fecho de vala, com sinalização", "m", N(Lp + Ll, 1) }));
            d.Titulo1("Disposições finais");
            Omissos(d);
            Fecho(d, x, "ITUR");
            return d;
        }

        // =====================================================================================================
        // RUÍDO – MAPA DE RUÍDO E VERIFICAÇÃO DO REGULAMENTO GERAL DO RUÍDO
        // =====================================================================================================
        static Docx RuidoMem(Ctx x)
        {
            var f = Path.Combine(x.Pasta, Ruido.Csv);
            var lt = TabelaCsv.Ler(f, 0); var em = TabelaCsv.Ler(f, 1); var cl = TabelaCsv.Ler(f, 2); var pr = TabelaCsv.Ler(f, 3);
            if (lt == null || lt.Linhas.Count == 0) return null;
            var c = CriteriosRuido.Carregar(x.Pasta, out _, out _);
            var quadro = QuadroSinotico.DoProjeto(x.Pasta, c.Lotes, null);
            var (limD, limN) = c.Limites();
            var d = Novo(x, "Mapa de ruído e enquadramento acústico");
            var L = lt.Linhas; var E = em?.Linhas ?? new(); var CL = cl?.Linhas ?? new(); var PR = pr?.Linhas ?? new();
            string Par(string n) => PR.FirstOrDefault(l => pr.S(l, "Parametro").StartsWith(n))?.Let(l => pr.S(l, "Valor")) ?? "–";
            bool todos = L.All(l => lt.S(l, "Verifica") == "Sim");
            double maxD = L.Max(l => lt.D(l, "Lden")), maxN = L.Max(l => lt.D(l, "Ln ("));
            bool sens = (c.Zona ?? "").StartsWith("sens", StringComparison.OrdinalIgnoreCase);

            d.Parte("I – MEMÓRIA DESCRITIVA");
            d.Titulo1("Introdução e objeto");
            Enquadramento(d, x, "a caracterização do ambiente sonoro da área da operação de loteamento, através de um mapa de ruído elaborado pelo método comum de avaliação CNOSSOS-EU, e a verificação da compatibilidade dos usos propostos com a classificação acústica da zona e com os valores limite de exposição do Regulamento Geral do Ruído");
            d.Par("O estudo constitui o extrato do mapa de ruído a apresentar no procedimento de controlo prévio da operação de loteamento, nos termos do artigo 12.º do Regulamento Geral do Ruído e dos elementos instrutórios definidos pela Portaria n.º 113/2015, de 22 de abril, e fornece ainda os níveis sonoros nas fachadas dos edifícios propostos, que servirão de base aos projetos de condicionamento acústico dos edifícios (RRAE).");
            d.Par("O mapa foi calculado com o tráfego rodoviário das vias que servem e confinam com a operação, que constituem as fontes de ruído relevantes na área de estudo. Não se identificaram, na envolvente próxima, outras fontes significativas (ferrovias, aeroportos ou atividades industriais) que devam ser consideradas.");

            d.Titulo1("Enquadramento legal e normativo");
            d.Marcadores(
                "Regulamento Geral do Ruído (RGR), aprovado pelo Decreto-Lei n.º 9/2007, de 17 de janeiro, retificado pela Declaração de Retificação n.º 18/2007 e alterado pelo Decreto-Lei n.º 278/2007, de 1 de agosto;",
                "Decreto-Lei n.º 146/2006, de 31 de julho, que transpõe a Diretiva n.º 2002/49/CE (avaliação e gestão do ruído ambiente), na redação do Decreto-Lei n.º 136-A/2019, de 6 de setembro, que adota os métodos comuns de avaliação da Diretiva (UE) 2015/996 (CNOSSOS-EU);",
                "Diretiva (UE) 2015/996 da Comissão, de 19 de maio de 2015, que estabelece métodos comuns de avaliação do ruído, e Diretiva Delegada (UE) 2021/1226 da Comissão, de 21 de dezembro de 2020, que adapta o seu anexo II ao progresso científico e técnico;",
                "Regulamento dos Requisitos Acústicos dos Edifícios (RRAE), aprovado pelo Decreto-Lei n.º 129/2002, de 11 de maio, na redação do Decreto-Lei n.º 96/2008, de 9 de junho;",
                "Portaria n.º 113/2015, de 22 de abril – elementos instrutórios dos procedimentos do RJUE;",
                "NP ISO 1996-1 e NP ISO 1996-2 – Acústica: descrição, medição e avaliação do ruído ambiente;",
                "ISO 9613-1 – Atenuação do som na propagação ao ar livre: absorção atmosférica;",
                "Agência Portuguesa do Ambiente – Diretrizes para Elaboração de Mapas de Ruído (versão 3, 2011) e Guia Prático para Medições de Ruído Ambiente no contexto do RGR.");

            d.Titulo1("Caracterização da operação de loteamento");
            d.Par($"A operação compreende {L.Count} ({Extenso(L.Count)}) lotes destinados a {x.M.Uso}, cujos parâmetros urbanísticos constam do quadro sinótico da operação, reproduzido no quadro seguinte nos elementos relevantes para o estudo acústico: as cotas de soleira e o número de pisos definem as alturas dos recetores nas fachadas, e as alturas das fachadas e as implantações definem o efeito de barreira dos próprios edifícios.");
            if (quadro.Count > 0)
                d.Quadro("Quadro sinótico – parâmetros dos lotes", new[] { "Lote", "Área (m²)", "Implantação (m²)", "SP (m²)", "Cota soleira (m)", "Pisos", "Alt. fachada (m)", "Uso" },
                    quadro.Select(q => new[] { q.Lote, N(q.Area, 1), N(q.Implantacao, 0), N(q.SP, 0), N(q.CotaSoleira, 2), $"{q.Pisos}+{q.PisosAbaixo}", N(q.AlturaFachada, 1), q.Uso }));
            d.Titulo1("Classificação acústica e valores limite");
            d.Par($"A classificação acústica das zonas compete ao município, no âmbito do plano municipal de ordenamento do território ({c.Pdm}). Para efeitos do presente estudo considerou-se a área classificada como zona {c.Zona.ToLowerInvariant()}, a que correspondem os seguintes valores limite de exposição ao ruído ambiente exterior (artigo 11.º do RGR):");
            d.Quadro("Valores limite de exposição (artigo 11.º do RGR)", new[] { "Classificação", "Lden (dB(A))", "Ln (dB(A))" }, new[]
            {
                new[] { "Zona mista", "65", "55" }, new[] { "Zona sensível", "55", "45" },
                new[] { "Zona sensível na proximidade de grande infraestrutura de transporte existente", "65", "55" },
                new[] { "Zona não classificada (enquanto não for classificada)", "63", "53" },
            }, new[] { 3.4, 1.0, 1.0 }, primeiraEsq: true);
            d.Par("Os indicadores são calculados para os períodos de referência definidos no RGR – diurno (7h–20h), entardecer (20h–23h) e noturno (23h–7h) – e o indicador diurno-entardecer-noturno é obtido por:");
            d.Equacao("L_{den} = 10 · lg{ (1/24) · [13 · 10^{L_{d}/10} + 3 · 10^{(L_{e}+5)/10} + 8 · 10^{(L_{n}+10)/10}] }", "1");
            d.Variaveis(("L_{d}, L_{e}, L_{n}", "níveis sonoros contínuos equivalentes de longa duração, ponderados A, nos períodos diurno, do entardecer e noturno (dB(A))."));

            d.Titulo1("Fontes de ruído e dados de tráfego");
            d.Par("As fontes consideradas são as vias rodoviárias indicadas no quadro seguinte, representadas pelos seus eixos de projeto e modeladas, de acordo com a CNOSSOS-EU, por duas filas de tráfego (uma por sentido) a 0,05 m acima do pavimento. O tráfego foi caracterizado pelo tráfego médio diário anual (TMDA), pela composição (ligeiros, pesados médios e pesados) e pela velocidade de circulação, e repartido pelos três períodos de referência.");
            d.Quadro("Dados de tráfego das vias", new[] { "Via", "TMDA (veíc./dia)", "Pesados médios (%)", "Pesados (%)", "Velocidade (km/h)", "Origem do TMDA" },
                c.Fontes.Select(q => new[] { q.Nome, N(q.TMDA, 0), N(q.PesadosMedios_pct, 1), N(q.Pesados_pct, 1), N(q.Velocidade, 0), string.IsNullOrWhiteSpace(q.OrigemTMDA) ? "Estimativa" : q.OrigemTMDA }), new[] { 2.0, 0.9, 0.9, 0.8, 0.9, 2.0 });
            d.Par($"Repartição do TMDA pelos períodos: {N(c.PctDia, 0)} % no período diurno, {N(c.PctEntardecer, 0)} % no entardecer e {N(c.PctNoite, 0)} % no período noturno. Os dados de tráfego devem ser confirmados por contagens ou pelos dados do mapa municipal de ruído; na sua ausência, os valores adotados correspondem a estimativas prudentes para a hierarquia de cada via.");
            if (E.Count > 0)
                d.Quadro("Fluxos horários e emissão sonora por período", new[] { "Via", "Período", "Ligeiros (v/h)", "Pesados médios (v/h)", "Pesados (v/h)", "LW' (dB(A)/m)" },
                    E.Select(l => new[] { em.S(l, "Via"), em.S(l, "Periodo"), em.S(l, "Ligeiros"), em.S(l, "Pesados medios"), em.S(l, "Pesados ("), em.S(l, "LW") }));

            // ---- situação de referência e tráfego gerado
            bool porMapa = Par("Origem da referencia") == "Mapa municipal";
            double tmdaGer = double.TryParse(Par("Trafego gerado"), System.Globalization.NumberStyles.Float, PT, out var tg) ? tg : 0;
            double tmdaAct = double.TryParse(Par("Trafego das atividades"), System.Globalization.NumberStyles.Float, PT, out var ta) ? ta : 0;
            d.Titulo1("Situação de referência");
            if (porMapa)
            {
                d.Par($"A situação de referência – o ambiente sonoro existente, sem a operação – foi caracterizada a partir do mapa de ruído municipal{(string.IsNullOrWhiteSpace(c.MapaFonte) ? "" : $" ({c.MapaFonte})")}, para os indicadores Lden e Ln. As imagens dos mapas ({Par("Mapa Lden")} e {Par("Mapa Ln")}) foram georreferenciadas sobre o levantamento topográfico e os níveis em cada ponto foram obtidos pela classe de cor da legenda, adotando-se o valor central de cada classe de 5 dB(A) (incerteza associada de ±2,5 dB(A)).");
                d.Par("Os mapas municipais representam a situação à data da sua elaboração, a 4 m do solo, e incluem todas as fontes então existentes (tráfego rodoviário, ferroviário, aéreo e industrial). A situação futura resulta da soma energética destes níveis com o ruído do tráfego gerado pela operação, calculado pelo método CNOSSOS-EU; o efeito de barreira dos edifícios propostos sobre o ruído existente não é contabilizado, o que coloca o resultado do lado da segurança.");
                double Num(string k) => double.TryParse(Par(k), System.Globalization.NumberStyles.Float, PT, out var v) ? v : double.NaN;
                var fora = Par("Vias fora do mapa municipal");
                if (fora != "–" && fora.Trim().Length > 0)
                    d.Par($"O mapa municipal não modela todas as vias existentes: não apresenta faixa de ruído ao longo de {fora}. O tráfego atual dessa(s) via(s) foi calculado pelo método CNOSSOS-EU, com o edificado existente, e somado energeticamente aos níveis do mapa, tanto na situação de referência como na futura; de outro modo, o tráfego gerado pela operação nessas vias seria comparado com uma referência que não as inclui, sobrestimando o acréscimo ΔL.");
                d.Par("A classe inferior da legenda é aberta (\"inferior a 45 dB(A)\"); adotou-se o valor convencional de 42,5 dB(A). Nessas zonas o nível real pode ser inferior, pelo que o acréscimo ΔL calculado pode estar subestimado, mas o nível absoluto da situação futura, que é o comparado com os valores limite, fica do lado da segurança. Os pontos destas classes abertas não foram usados na calibração do modelo.");
                double pD = Num("Lacunas Lden preenchidas"), pN = Num("Lacunas Ln preenchidas");
                if (!double.IsNaN(pD) || !double.IsNaN(pN))
                {
                    d.Par($"Parte da área de estudo não tem nível legível nos mapas (marcadores de localização, legendas ou textos sobrepostos ao mapa): {N(double.IsNaN(pD) ? 0 : pD, 0)} % da malha no Lden e {N(double.IsNaN(pN) ? 0 : pN, 0)} % no Ln. Nessas zonas, o nível de referência foi obtido pelo modelo CNOSSOS-EU das vias existentes, corrigido pelo desvio entre o mapa e o modelo nos pontos legíveis vizinhos (interpolação pelo inverso do quadrado da distância, até {N(c.RaioLacunas, 0)} m). O modelo fica assim calibrado pelo próprio mapa municipal, que mantém a prevalência onde é legível.");
                    var lin = new System.Collections.Generic.List<string[]>();
                    foreach (var ind in new[] { "Lden", "Ln" })
                        if (!double.IsNaN(Num($"Lacunas {ind} preenchidas")))
                            lin.Add(new[] { ind, Par($"Pontos de calibracao {ind}"), N(Num($"Desvio mapa-modelo {ind}"), 1), N(Num($"Desvio padrao mapa-modelo {ind}"), 1), N(Num($"Lacunas {ind} preenchidas"), 0) });
                    d.Quadro("Calibração do modelo pelo mapa municipal", new[] { "Indicador", "Pontos de calibração", "Desvio médio mapa − modelo (dB)", "Desvio-padrão (dB)", "Malha preenchida (%)" }, lin);
                    d.Par("Um desvio-padrão da ordem da semiamplitude das classes do mapa (±2,5 dB, isto é, cerca de 1,5 dB para uma distribuição uniforme) indica que o modelo reproduz a distribuição espacial do mapa; o desvio médio absorve as diferenças de tráfego, de pavimento e de método entre o mapa municipal e o presente cálculo.");
                }
            }
            else
            {
                d.Par("Não estando disponível um mapa de ruído municipal utilizável para a área, a situação de referência foi calculada pelo método CNOSSOS-EU a partir das fontes existentes: as vias rodoviárias com o seu tráfego atual, o tráfego local gerado pelas zonas habitacionais existentes (número de fogos, carros por fogo e viagens por dia) e as atividades industriais existentes (potência sonora por unidade de área e horário de funcionamento), sobre o modelo do terreno e o edificado existente.");
                var ind = (c.Industrias ?? new()).Where(f => f.LwA_m2 > 0).ToList();
                var hab = (c.Habitacao ?? new()).Where(h => !string.IsNullOrWhiteSpace(h.Via)).ToList();
                if (hab.Count > 0) d.Quadro("Zonas habitacionais existentes (tráfego gerado)", new[] { "Layer", "Fogos", "Carros/fogo", "Viagens/carro/dia", "Via servida" }, hab.Select(h => new[] { h.Layer, h.Fogos > 0 ? h.Fogos.ToString() : "1 por polígono", N(h.CarrosPorFogo, 1), N(h.Viagens, 1), h.Via }));
                if (ind.Count > 0) d.Quadro("Fontes industriais consideradas", new[] { "Designação", "LwA (dB(A)/m²)", "Altura (m)", "Diurno", "Entardecer", "Noturno" }, ind.Select(f => new[] { f.Nome, N(f.LwA_m2, 0), N(f.Altura, 1), f.Dia ? "sim" : "não", f.Entardecer ? "sim" : "não", f.Noite ? "sim" : "não" }));
            }
            if (c.Referencias != null && c.Referencias.Count > 0)
            {
                d.Par("Foram consultadas as seguintes fontes de informação sobre o ruído ambiente e o tráfego na zona:");
                d.Quadro("Fontes de informação consultadas", new[] { "Documento", "Entidade", "Ano", "Tipo" }, c.Referencias.Select(r => new[] { r.Titulo, r.Entidade, r.Ano, r.Tipo }), new[] { 3.0, 1.6, 0.6, 1.2 });
                foreach (var r in c.Referencias.Where(r => !string.IsNullOrWhiteSpace(r.Url))) d.Nota($"{r.Titulo}: {r.Url}");
            }
            d.Titulo1("Tráfego gerado pela operação");
            d.Par($"O tráfego gerado pela operação foi estimado a partir do número de fogos, da taxa de motorização e do número médio de viagens por veículo e por dia: {Par("Fogos")} fogos × {N(c.CarrosPorFogo, 1)} carros por fogo × {N(c.ViagensPorCarro, 1)} viagens por carro e por dia = {N(tmdaGer - tmdaAct, 0)} veículos por dia" +
                  (tmdaAct > 0 ? $", a que se somam {N(tmdaAct, 0)} veículos por dia gerados pelas atividades (indústria e armazéns 1,5; comércio e serviços 8; turismo 3; equipamentos 4 viagens por dia por 100 m² de superfície de pavimento), num total de {N(tmdaGer, 0)} veículos por dia" : "") +
                  ", repartidos pelas vias de acesso aos lotes e distribuídos pelos períodos de referência na mesma proporção do tráfego das vias.");

            d.Parte("II – METODOLOGIA E RESULTADOS");
            d.Titulo1("Método de cálculo CNOSSOS-EU");
            d.Titulo2("Emissão sonora do tráfego rodoviário");
            d.Par("A potência sonora de cada veículo da categoria m, em cada banda de oitava i (63 Hz a 8 kHz), resulta da soma energética do ruído de rolamento e do ruído de propulsão, dependentes da velocidade v:");
            d.Equacao("L_{WR,i,m} = A_{R,i,m} + B_{R,i,m} · lg(v/v_{ref}) + ΔL_{WR,i,m}", "2");
            d.Equacao("L_{WP,i,m} = A_{P,i,m} + B_{P,i,m} · (v − v_{ref})/v_{ref} + ΔL_{WP,i,m}", "3");
            d.Variaveis(("A, B", "coeficientes de emissão da Diretiva (UE) 2015/996, na redação da Diretiva Delegada (UE) 2021/1226 (quadro seguinte);"), ("v_{ref}", "velocidade de referência (70 km/h);"),
                        ("ΔL_{WR}", $"correções do ruído de rolamento: pavimento ({string.Join("; ", c.Fontes.Select(q => $"{q.Nome}: {N(q.CorrecaoPavimento, 1)} dB"))}) e temperatura do ar, K · (20 − τ), com τ = {N(c.Temperatura, 0)} °C e K = 0,08 (ligeiros) e 0,04 (pesados)."));
            d.Par("A potência sonora por metro de cada fila de tráfego, para um fluxo Q_m de veículos por hora da categoria m, é dada por:");
            d.Equacao("L_{W',eq,line,i,m} = L_{W,i,m} + 10 · lg[Q_{m} / (1000 · v_{m})]", "4");
            d.Par("As filas de tráfego foram discretizadas em segmentos de 2 m, cada um representado por uma fonte pontual com a potência L_W' + 10 · lg(ℓ).");
            d.Quadro("Coeficientes de emissão (categorias 1 – ligeiros, 2 – pesados médios, 3 – pesados)", new[] { "Coef.", "63", "125", "250", "500", "1000", "2000", "4000", "8000" },
                new[] { ("AR", Cnossos.AR), ("BR", Cnossos.BR), ("AP", Cnossos.AP), ("BP", Cnossos.BP) }.SelectMany(q => Enumerable.Range(0, 3).Select(m => new[] { $"{q.Item1} cat. {m + 1}" }.Concat(q.Item2[m].Select(z => N(z, 1))).ToArray())));
            d.Titulo2("Propagação");
            d.Par("A atenuação entre cada fonte e cada recetor foi calculada em bandas de oitava, para condições de propagação homogéneas (H) e favoráveis (F), pela soma das atenuações por divergência geométrica, absorção atmosférica, efeito do solo e difração:");
            d.Equacao("A_{H,F} = A_{div} + A_{atm} + A_{solo,H,F}   (percurso direto)", "5");
            d.Equacao("A_{H,F} = A_{div} + A_{atm} + A_{dif,H,F}   (percurso com obstáculos)", "6");
            d.Equacao("A_{div} = 20 · lg(d) + 11", "7");
            d.Equacao("A_{atm} = α_{atm} · d / 1000", "8");
            d.Variaveis(("d", "distância tridimensional fonte–recetor (m);"), ("α_{atm}", "coeficiente de absorção atmosférica (dB/km) da ISO 9613-1, a 15 °C e 70 % de humidade relativa: 0,1; 0,4; 1,0; 1,9; 3,7; 9,7; 32,8 e 117 dB/km (63 Hz a 8 kHz)."));
            d.Par($"O efeito do solo é função das alturas da fonte e do recetor acima do plano médio do terreno (ajustado por mínimos quadrados ao perfil do percurso), da distância e do fator de solo médio do percurso G_path, que resulta da fração de solo absorvente (G = {N(c.GSolo, 1)}, terrenos naturais e logradouros) e refletor (G = 0, faixas de rodagem e edificado). Em condições favoráveis, as alturas são corrigidas pela curvatura dos raios sonoros. O modelo do terreno foi obtido do modelo digital triangulado do levantamento topográfico.");
            d.Par("Quando a linha de vista entre a fonte e o recetor é intercetada pelo terreno ou por edifícios, a atenuação é calculada pela formulação de difração da CNOSSOS-EU, sobre o percurso que contorna a envolvente convexa dos obstáculos, com a diferença de caminho δ (raios retos em condições homogéneas e curvos, de raio Γ = máx(1000; 8d), em condições favoráveis):");
            d.Equacao("Δ_{dif} = 10 · C_{h} · lg(3 + 40/λ · C'' · δ)   se 40/λ · C'' · δ ≥ −2", "9");
            d.Equacao("A_{dif} = Δ_{dif(S,R)} + Δ_{solo(S,O)} + Δ_{solo(O,R)}", "10");
            d.Variaveis(("λ", "comprimento de onda à frequência central da banda (m);"), ("C_{h}", "1;"), ("C''", "1 para difração simples; (1 + (5λ/e)²)/(1/3 + (5λ/e)²) para difração múltipla, sendo e a distância entre as arestas extremas;"),
                        ("Δ_{solo}", "efeito do solo nos lados da fonte e do recetor, obtido com as fontes e recetores imagem no plano médio do terreno."));
            d.Par("O nível sonoro de longa duração em cada período combina as duas condições de propagação com a probabilidade de ocorrência de condições favoráveis p:");
            d.Equacao("L_{LT} = 10 · lg[ p · 10^{L_{F}/10} + (1 − p) · 10^{L_{H}/10} ]", "11");
            d.Valores("Parâmetros de cálculo do mapa", new[]
            {
                ("Altura dos recetores do mapa", $"{N(c.AlturaRecetor, 1)} m acima do solo"),
                ("Malha de cálculo", $"{N(c.Malha, 0)} × {N(c.Malha, 0)} m"),
                ("Probabilidade de condições favoráveis (dia / entardecer / noite)", $"{N(c.PFavDia * 100, 0)} % / {N(c.PFavEntardecer * 100, 0)} % / {N(c.PFavNoite * 100, 0)} %"),
                ("Fator de solo das zonas não pavimentadas", N(c.GSolo, 1)),
                ("Distância máxima de propagação", $"{N(c.DistMax, 0)} m"),
                ("Altura dos edifícios existentes", $"{N(c.AlturaExistentes, 1)} m"),
                ("Recetores de fachada", $"0,5 m à frente das fachadas, a 1,5 m acima de cada piso (pé-direito {N(c.PeDireito, 1)} m)"),
                ("Recetores na malha / de fachada / segmentos de fonte", $"{Par("Recetores na malha")} / {Par("Recetores de fachada")} / {Par("Segmentos de fonte")}"),
            });
            d.Par("Os níveis nas fachadas correspondem ao som incidente, sem a contribuição da reflexão na própria fachada, como estabelecido para os mapas de ruído. Não foram consideradas reflexões em fachadas de outros edifícios nem difração lateral, o que, nesta escala e com edificado disperso, tem efeito reduzido nos resultados.");
            d.Nota("Os coeficientes de emissão das categorias de veículos pesados (2 e 3) devem ser conferidos com o texto da Diretiva Delegada (UE) 2021/1226 publicado no Jornal Oficial antes da emissão final do estudo; os valores são editáveis no software.");

            d.Titulo1("Resultados");
            d.Titulo2("Mapas de ruído");
            d.Par($"Os mapas de ruído dos indicadores Lden e Ln, a {N(c.AlturaRecetor, 0)} m do solo, constam das peças desenhadas, em classes de 5 dB(A) e com a escala de cores da NP ISO 1996-2. Na área de estudo os valores de Lden variam entre {Par("Lden minimo")} e {Par("Lden maximo")} dB(A), com os níveis mais elevados junto às vias com maior tráfego.");
            if (CL.Count > 0)
                d.Quadro("Áreas da malha de cálculo por classe de nível sonoro", new[] { "Classe (dB(A))", "Área Lden (m²)", "Área Ln (m²)" }, CL.Select(l => new[] { cl.S(l, "Classe"), cl.S(l, "Area Lden"), cl.S(l, "Area Ln") }));
            d.Par($"Área da malha acima do valor limite: {Par("Area acima do limite Lden")} m² para Lden e {Par("Area acima do limite Ln")} m² para Ln.");
            d.Titulo2("Níveis nas fachadas dos edifícios propostos");
            d.Par("Para a comparação com os valores limite, os indicadores calculados foram arredondados às unidades, de acordo com a prática estabelecida na NP ISO 1996 e no Guia Prático da APA.");
            d.Quadro("Níveis sonoros na fachada mais exposta de cada lote", new[] { "Lote", "Fachada", "Ld", "Le", "Ln", "Lden", "Limites (Lden/Ln)", "Verificação" },
                L.Select(l => new[] { lt.S(l, "Lote"), lt.S(l, "Fachada"), N(lt.D(l, "Ld ("), 1), N(lt.D(l, "Le ("), 1), N(lt.D(l, "Ln ("), 1), N(lt.D(l, "Lden ("), 1), $"{N(limD, 0)} / {N(limN, 0)}", lt.S(l, "Verifica") == "Sim" ? "Verifica" : "Não verifica" }));
            d.Titulo2("Comparação entre a situação de referência e a situação futura");
            d.Quadro("Níveis na fachada mais exposta: situação de referência, situação futura e acréscimo", new[] { "Lote", "Lden ref.", "Lden fut.", "ΔLden", "Ln ref.", "Ln fut.", "ΔLn", "Verificação" },
                L.Select(l => new[] { lt.S(l, "Lote"), N(lt.D(l, "Lden referencia"), 1), N(lt.D(l, "Lden ("), 1), N(lt.D(l, "Delta Lden"), 1), N(lt.D(l, "Ln referencia"), 1), N(lt.D(l, "Ln ("), 1), N(lt.D(l, "Delta Ln"), 1), lt.S(l, "Verifica") == "Sim" ? "Verifica" : "Não verifica" }));
            double dMax = L.Select(l => Math.Max(lt.D(l, "Delta Lden"), lt.D(l, "Delta Ln"))).Where(v => !double.IsNaN(v)).DefaultIfEmpty(0).Max();
            d.Par($"O acréscimo máximo nas fachadas dos lotes é de {N(dMax, 1)} dB(A), e de {Par("Delta Lden maximo")} dB(A) em Lden na malha de cálculo. " +
                  (dMax < 1 ? "Acréscimos inferiores a 1 dB(A) não são percetíveis e não alteram a classificação do ambiente sonoro." :
                   dMax < 3 ? "Acréscimos entre 1 e 3 dB(A) são pouco significativos, no limiar da perceção." :
                   dMax < 5 ? "Acréscimos entre 3 e 5 dB(A) são claramente percetíveis e devem ser ponderados na apreciação da operação." :
                   "Acréscimos iguais ou superiores a 5 dB(A) correspondem a uma alteração significativa do ambiente sonoro, que justifica medidas de minimização."));
            if (L.Any(l => lt.D(l, "Delta Lden") < -0.5))
                d.Par("Os acréscimos negativos resultam da comparação no mesmo ponto: na situação de referência o local está desimpedido e recebe o ruído de todas as direções, enquanto na situação futura o próprio edifício protege a fachada do ruído das vias situadas do lado oposto.");
            d.Par($"Área da malha acima do valor limite na situação de referência: {Par("Area acima do limite Lden referencia")} m² (Lden) e {Par("Area acima do limite Ln referencia")} m² (Ln); na situação futura: {Par("Area acima do limite Lden (")} m² (Lden) e {Par("Area acima do limite Ln (")} m² (Ln).");

            d.Titulo1("Análise e conformidade com o RGR");
            if (todos)
                d.Par($"Em todos os lotes os níveis sonoros na fachada mais exposta são inferiores aos valores limite de uma zona {c.Zona.ToLowerInvariant()} (Lden ≤ {N(limD, 0)} dB(A) e Ln ≤ {N(limN, 0)} dB(A)), com máximos de Lden = {N(maxD, 1)} dB(A) e Ln = {N(maxN, 1)} dB(A). O uso habitacional proposto é, assim, compatível com o ambiente sonoro previsto, não se verificando o impedimento ao licenciamento de novos edifícios habitacionais previsto no artigo 12.º do RGR.");
            else
                d.Par($"Nos lotes assinalados no quadro anterior os níveis na fachada mais exposta excedem os valores limite de uma zona {c.Zona.ToLowerInvariant()} (máximos de Lden = {N(maxD, 1)} dB(A) e Ln = {N(maxN, 1)} dB(A)). Nos termos do artigo 12.º do RGR, a viabilização do uso habitacional nesses lotes depende da adoção de medidas de redução do ruído na fonte ou no percurso que reponham o cumprimento dos valores limite, ou do enquadramento nas exceções previstas, designadamente em plano municipal de redução de ruído.");
            d.Par("As medidas de redução disponíveis, por ordem de preferência, são: a moderação da velocidade de circulação nas vias internas e de acesso (cada redução de 10 km/h na gama urbana corresponde a cerca de 1 a 2 dB(A)); a aplicação de pavimentos de baixo ruído (misturas betuminosas abertas ou com borracha, com reduções típicas de 2 a 4 dB(A)); a implantação dos edifícios com as fachadas de quartos afastadas das vias; e, quando necessário, barreiras acústicas ou muros de vedação maciços com altura suficiente para interromper a linha de vista às filas de tráfego.");
            d.Titulo1("Requisitos acústicos dos edifícios");
            d.Par($"Nos termos do RRAE, o isolamento sonoro das fachadas dos edifícios habitacionais a sons de condução aérea, D2m,nT,w, deverá ser, no mínimo, de {(sens ? "28" : "33")} dB, por se tratar de uma zona {(sens ? "sensível" : "mista")}. Os níveis de fachada agora calculados deverão ser utilizados nos projetos de condicionamento acústico dos edifícios para o dimensionamento das fachadas mais expostas (envidraçados, caixas de estore e entradas de ar), em especial nas fachadas viradas para {(c.Fontes.OrderByDescending(q => q.TMDA).FirstOrDefault()?.Nome ?? "as vias de maior tráfego")}, de forma a garantir o conforto acústico no interior dos compartimentos.");
            d.Titulo1("Incerteza e validação");
            d.Par("A incerteza dos resultados depende sobretudo dos dados de tráfego (uma variação de 25 % no fluxo corresponde a cerca de 1 dB(A)) e da composição do tráfego pesado. Recomenda-se a validação do modelo por medições de curta duração em dois ou três pontos representativos, de acordo com a NP ISO 1996-2 e o Guia Prático da APA, com contagem simultânea de tráfego, e a atualização do estudo caso os dados de tráfego confirmados difiram significativamente dos adotados.");
            d.Titulo1("Conclusões");
            d.Par(todos
                ? $"O mapa de ruído elaborado pelo método CNOSSOS-EU demonstra que, para os dados de tráfego adotados, os {L.Count} lotes da operação ficam expostos a níveis sonoros inferiores aos valores limite de uma zona {c.Zona.ToLowerInvariant()}, sendo a operação de loteamento compatível com o Regulamento Geral do Ruído. Os níveis de fachada calculados constituem a base para o dimensionamento acústico dos edifícios, a desenvolver nos respetivos projetos."
                : $"O mapa de ruído evidencia a necessidade de medidas de redução de ruído para os lotes em que os valores limite de uma zona {c.Zona.ToLowerInvariant()} são excedidos, a definir e verificar antes do licenciamento das edificações, nos termos do artigo 12.º do RGR.");
            Fecho(d, x, "Ruido");
            return d;
        }

        static TR Let<T, TR>(this T o, Func<T, TR> f) => f(o);
    }
}
