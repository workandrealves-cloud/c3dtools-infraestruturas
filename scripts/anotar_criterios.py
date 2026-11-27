# Acrescenta [Category], [DisplayName] e [Description] (PT) às propriedades dos critérios, para a janela
# "Dados do projeto" (PropertyGrid). Não muda o JSON nem o comportamento do plugin.
import re, io

A = {}
def a(ficheiro, classe, props):
    A.setdefault(ficheiro, []).append((classe, props))

LIG, CAU, HID, CX, FOL, AV = "1. Ligação à rede pública", "2. Caudais", "3. Hidráulica e geometria", "4. Caixas e desenho", "5. Folhas", "9. Avançado"
a('CriteriosEsgotos.cs', 'CriteriosEsgotos', [
 ('CotaLigacao', LIG, 'Cota de soleira imposta (m)', 'Cota de soleira na ligação, indicada pela entidade gestora. Vazio = definida pelo cálculo.'),
 ('EntidadeLigacao', LIG, 'Entidade gestora', 'Ex.: SIMAR, SMAS, Águas do...'),
 ('PopulacaoInicio', CAU, 'População no início (hab)', 'Habitantes servidos no início da exploração (verificação da autolimpeza).'),
 ('PopulacaoHorizonte', CAU, 'População no horizonte (hab)', 'Habitantes servidos no ano horizonte (dimensionamento).'),
 ('Capitacao_l_hab_dia', CAU, 'Capitação (l/hab.dia)', 'Capitação de água de abastecimento.'),
 ('FatorAfluencia', CAU, 'Fator de afluência', 'Fração da água consumida que chega à rede (ex.: 0,80).'),
 ('FatorInfiltracao', CAU, 'Fator de infiltração', 'Caudal de infiltração = fator x caudal médio.'),
 ('CaudalMontante_l_s', CAU, 'Caudal de montante (l/s)', 'Caudal que entra na primeira caixa, vindo de outras redes.'),
 ('Ks', HID, 'Rugosidade Ks (m^1/3/s)', 'Coeficiente de Manning-Strickler.'),
 ('RecobrimentoMin', HID, 'Recobrimento mínimo (m)', 'Do pavimento ao extradorso do coletor.'),
 ('ProfundidadeMin', HID, 'Profundidade mínima nas caixas (m)', 'Da rasante à soleira.'),
 ('InclinacaoMin', HID, 'Inclinação mínima (m/m)', 'Ex.: 0,003 = 0,3 %.'),
 ('InclinacaoMax', HID, 'Inclinação máxima (m/m)', 'Ex.: 0,15 = 15 %.'),
 ('DistMaxCaixas', HID, 'Distância máxima entre caixas (m)', ''),
 ('VMax', HID, 'Velocidade máxima (m/s)', ''),
 ('VMinAutolimpeza', HID, 'Velocidade mínima (m/s)', 'Autolimpeza, para o caudal no início de exploração.'),
 ('AlturaMaxRelativa', HID, 'Altura relativa máxima h/D', ''),
 ('QuedaGuiadaAcimaDe', HID, 'Queda guiada a partir de (m)', 'Desníveis maiores nas caixas são executados com queda guiada.'),
 ('ProfundidadeAviso', HID, 'Aviso de profundidade (m)', 'Avisa quando a escavação ultrapassa este valor.'),
 ('Diametros', HID, 'Diâmetros comerciais', 'DN (exterior, mm) e diâmetro interior (m).'),
 ('DiametroCaixa', CX, 'Diâmetro das caixas (m)', ''),
 ('EspessuraLeito', CX, 'Leito de assentamento (m)', 'Espessura da almofada (profundidade de escavação).'),
 ('PrefixoCaixa', CX, 'Prefixo das caixas', 'D1.1, D1.2... (P nas pluviais).'),
 ('TituloColetor', CX, 'Título dos perfis', ''),
 ('EscalaPlanta', FOL, 'Escala da planta (1/n)', ''),
 ('Formato', FOL, 'Formato das folhas', 'A0, A1, A2 ou A3.'),
 ('Legenda', FOL, 'Legenda das folhas', ''),
 ('Alinhamento', AV, 'Nome dos eixos', 'Eixos com este nome ou "nome N".'),
 ('Superficie', AV, 'Superfície do terreno', ''),
 ('SuperficieRasante', AV, 'Superfície da rasante', 'Vazio = pavimento da viária, se existir.'),
])
a('CriteriosEsgotos.cs', 'Legenda', [
 ('Requerente', 'Legenda', 'Requerente', ''), ('Local', 'Legenda', 'Local da obra', ''), ('Concelho', 'Legenda', 'Concelho', ''),
 ('Projeto', 'Legenda', 'Projeto', ''), ('Desenho', 'Legenda', 'Desenho', ''), ('Tecnico', 'Legenda', 'Técnico', ''),
 ('Data', 'Legenda', 'Data', 'Vazio = mês e ano atuais.'), ('Numero', 'Legenda', 'Número da peça', ''), ('Versao', 'Legenda', 'Versão', ''),
])
a('CriteriosEsgotos.cs', 'DiametroComercial', [('DN', 'Tubo', 'DN (mm)', ''), ('DInt', 'Tubo', 'Diâmetro interior (m)', '')])

PREC = "2. Precipitação e bacia"
a('CriteriosPluvial.cs', 'CriteriosPluvial', [
 ('RegiaoPluviometrica', PREC, 'Região pluviométrica', 'A, B ou C (DR 23/95, Anexo IX).'),
 ('PeriodoRetorno', PREC, 'Período de retorno (anos)', '2, 5, 10, 20, 50 ou 100.'),
 ('TempoEntrada_min', PREC, 'Tempo de entrada (min)', ''),
 ('CoefEscoamento', PREC, 'Coeficiente de escoamento C', 'Média ponderada das superfícies.'),
 ('LarguraContribuicao', PREC, 'Área drenante por metro (m²/m)', 'Faixa, passeios e frente dos lotes.'),
 ('AreaMontante_m2', PREC, 'Bacia exterior a montante (m²)', ''),
])

a('CriteriosAguas.cs', 'CriteriosAguas', [
 ('PressaoDisponivel_mca', LIG, 'Pressão disponível (m c.a.)', 'Pressão na ligação, dada pela entidade gestora.'),
 ('CotaLigacao', LIG, 'Cota da ligação (m)', ''),
 ('DiametroCondutaPublica_mm', LIG, 'Diâmetro da conduta pública (mm)', ''),
 ('EntidadeLigacao', LIG, 'Entidade gestora', ''),
 ('LigacaoNoFim', LIG, 'Ligação no fim do eixo', 'Desligado = a ligação é no início do eixo principal.'),
 ('Populacao', CAU, 'População (hab)', ''),
 ('Capitacao_l_hab_dia', CAU, 'Capitação (l/hab.dia)', ''),
 ('CaudalMarco_l_s', CAU, 'Caudal por marco de incêndio (l/s)', 'Grau de risco 1: 15 l/s.'),
 ('PressaoMin_mca', HID, 'Pressão mínima (m c.a.)', '100 + 40 n kPa (n = pisos).'),
 ('PressaoMax_mca', HID, 'Pressão máxima (m c.a.)', ''),
 ('PressaoMinIncendio_mca', HID, 'Pressão mínima em incêndio (m c.a.)', ''),
 ('VelocidadeMin', HID, 'Velocidade mínima (m/s)', ''),
 ('Rugosidade_mm', HID, 'Rugosidade (mm)', ''),
 ('Recobrimento', HID, 'Recobrimento (m)', ''),
 ('DNMin', HID, 'DN mínimo', ''),
 ('DNMinMarco', HID, 'DN mínimo com marcos', ''),
 ('DistMaxNos', HID, 'Distância máxima entre nós (m)', ''),
 ('Tubos', HID, 'Tubos comerciais', ''),
 ('Material', HID, 'Material das condutas', ''),
 ('Ramal', HID, 'Ramais', ''),
 ('EscalaPlanta', FOL, 'Escala da planta (1/n)', ''),
 ('Formato', FOL, 'Formato das folhas', ''),
 ('Legenda', FOL, 'Legenda das folhas', ''),
 ('Alinhamento', AV, 'Nome dos eixos', ''),
 ('Superficie', AV, 'Superfície do terreno', ''),
])
a('CriteriosAguas.cs', 'TuboComercial', [('DN', 'Tubo', 'DN (mm)', ''), ('DInt', 'Tubo', 'Diâmetro interior (m)', '')])

a('CriteriosGas.cs', 'CriteriosGas', [
 ('PressaoLigacao_bar', LIG, 'Pressão na ligação (bar)', 'Relativa.'),
 ('LigacaoNoFim', LIG, 'Ligação no fim do eixo', ''),
 ('ConsumoFogo_m3h', CAU, 'Consumo por fogo (m³(n)/h)', ''),
 ('TextoFogo', CAU, 'Texto dos fogos', ''),
 ('PressaoMinima_bar', HID, 'Pressão mínima (bar)', 'À entrada dos reguladores.'),
 ('DensidadeRelativa', HID, 'Densidade corrigida', ''),
 ('VelocidadeMax', HID, 'Velocidade máxima (m/s)', ''),
 ('Material', HID, 'Material', ''),
 ('DNMin', HID, 'DN mínimo da rede', ''),
 ('DNRamal', HID, 'DN dos ramais', ''),
 ('Tubos', HID, 'Tubos comerciais', ''),
 ('Formato', FOL, 'Formato das folhas', ''),
 ('Legenda', FOL, 'Legenda das folhas', ''),
 ('Alinhamento', AV, 'Nome do eixo', ''),
])

RAS, TRV = "1. Rasante", "2. Perfil transversal"
a('CriteriosViaria.cs', 'VerticeRasante', [('Km', 'Vértice', 'Distância à origem (m)', ''), ('Cota', 'Vértice', 'Cota (m)', ''), ('Raio', 'Vértice', 'Raio da concordância (m)', 'Vazio = raio mínimo dos critérios.')])
a('CriteriosViaria.cs', 'ViaEixo', [
 ('Eixo', 'Arruamento', 'Eixo', 'Nome do eixo (Estrada 1, Estrada 2...).'), ('NomeVia', 'Arruamento', 'Nome do arruamento', ''),
 ('CotaInicio', 'Arruamento', 'Cota no início (m)', 'Ligação a arruamento existente. Vazio = terreno.'), ('CotaFim', 'Arruamento', 'Cota no fim (m)', ''),
 ('Vertices', 'Arruamento', 'Vértices da rasante', 'Vazio = rasante automática.'),
])
a('CriteriosViaria.cs', 'CriteriosViaria', [
 ('Vias', RAS, 'Arruamentos', 'Nome, cotas extremas e vértices da rasante de cada arruamento.'),
 ('NomeVia', RAS, 'Nome do arruamento', 'Só com um eixo.'),
 ('CotaInicio', RAS, 'Cota no início (m)', 'Só com um eixo.'), ('CotaFim', RAS, 'Cota no fim (m)', 'Só com um eixo.'),
 ('Vertices', RAS, 'Vértices da rasante', 'Só com um eixo. Vazio = rasante automática.'),
 ('InclinacaoMax', RAS, 'Inclinação máxima (m/m)', 'Ex.: 0,12 = 12 %.'),
 ('InclinacaoMin', RAS, 'Inclinação mínima (m/m)', ''),
 ('RaioConvexoMin', RAS, 'Raio convexo mínimo (m)', ''),
 ('RaioConcavoMin', RAS, 'Raio côncavo mínimo (m)', ''),
 ('Tolerancia', RAS, 'Tolerância da rasante automática (m)', ''),
 ('DistMinVertices', RAS, 'Distância mínima entre vértices (m)', ''),
 ('PerfilTipo', TRV, 'Perfil transversal tipo', 'Larguras, inclinações, lancis, passeios, taludes e pavimentos.'),
 ('IntervaloPerfis', TRV, 'Intervalo dos perfis transversais (m)', ''),
 ('IntervaloCotas', FOL, 'Intervalo das cotas na guitarra (m)', ''),
 ('Formato', FOL, 'Formato das folhas', ''),
 ('Legenda', FOL, 'Legenda das folhas', ''),
 ('Alinhamento', AV, 'Nome dos eixos', ''), ('Superficie', AV, 'Superfície do terreno', ''), ('SuperficiePavimento', AV, 'Superfície do pavimento', ''),
])
PT = "Perfil tipo"
a('Transversais.cs', 'PerfilTipo', [
 ('LarguraFaixa', PT, 'Largura da faixa (m)', ''), ('InclinacaoTransversal', PT, 'Inclinação transversal (m/m)', ''),
 ('DuasAguas', PT, 'Duas águas', 'Desligado = inclinação única.'), ('LancilAltura', PT, 'Altura do lancil (m)', ''), ('LancilLargura', PT, 'Largura do lancil (m)', ''),
 ('PasseioEsquerdo', PT, 'Passeio esquerdo (m)', ''), ('PasseioDireito', PT, 'Passeio direito (m)', ''), ('InclinacaoPasseio', PT, 'Inclinação dos passeios (m/m)', ''),
 ('TaludeEscavacao', PT, 'Talude de escavação (H/V)', ''), ('TaludeAterro', PT, 'Talude de aterro (H/V)', ''),
 ('CamadasFaixa', PT, 'Pavimento da faixa', ''), ('CamadasPasseio', PT, 'Pavimento dos passeios', ''),
])
a('Transversais.cs', 'Camada', [('Nome', 'Camada', 'Camada', ''), ('Espessura', 'Camada', 'Espessura (m)', '')])

OB, PO, RE, EN = "1. Obra", "2. População", "3. Responsável", "4. Entidades"
a('Memorias.cs', 'DadosMemoria', [
 ('Obra', OB, 'Obra', ''), ('Morada', OB, 'Morada', ''), ('Freguesia', OB, 'Freguesia', ''), ('Concelho', OB, 'Concelho', ''), ('Distrito', OB, 'Distrito', ''),
 ('Requerente', OB, 'Requerente', ''), ('Fase', OB, 'Fase', ''), ('Data', OB, 'Data', 'Vazio = data de hoje.'), ('Versao', OB, 'Versão', ''),
 ('NumLotes', PO, 'N.º de lotes', '0 = n.º de fogos do gás.'), ('FogosPorLote', PO, 'Fogos por lote', ''), ('Uso', PO, 'Uso', ''),
 ('HabPorFogo', PO, 'Habitantes por fogo', ''), ('PisosAcimaSolo', PO, 'Pisos acima do solo', ''),
 ('Gabinete', RE, 'Gabinete', 'Vazio = sem identificação.'), ('Tecnico', RE, 'Técnico', ''), ('Inscricao', RE, 'Inscrição', 'Ex.: Engenheiro Civil, OE n.º ...'),
 ('LocalAssinatura', RE, 'Local da assinatura', ''),
 ('EntidadeGestora', EN, 'Entidade gestora (água e saneamento)', ''), ('DistribuidoraGas', EN, 'Distribuidora de gás', ''),
 ('Levantamento', EN, 'Levantamento topográfico', ''),
 ('NotasFinais', EN, 'Notas finais', 'Texto livre no fim de cada memória.'),
])

def esc(s): return s.replace('\\', '\\\\').replace('"', '\\"')

for f, classes in A.items():
    p = 'C3DTools/' + f
    raw = open(p, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf'); t = raw.decode('utf-8-sig'); crlf = '\r\n' in t; t = t.replace('\r\n', '\n')
    if 'using System.ComponentModel;' not in t:
        t = t.replace('using System', 'using System.ComponentModel;\nusing System', 1)
    for classe, props in classes:
        m = re.search(r'\bclass ' + classe + r'\b', t)
        ini = m.start()
        for prop, cat, nome, desc in props:
            r = re.compile(r'(?m)^(\s*)(public [^\n(]*?\b' + prop + r' \{ get;)')
            mm = r.search(t, ini)
            if not mm: raise SystemExit(f'{f}: {classe}.{prop} nao encontrado')
            if t[max(0, mm.start() - 200):mm.start()].rstrip().endswith(')]'): continue
            attr = f'{mm.group(1)}[Category("{esc(cat)}"), DisplayName("{esc(nome)}")' + (f', Description("{esc(desc)}")' if desc else '') + ']\n'
            t = t[:mm.start()] + attr + t[mm.start():]
    if crlf: t = t.replace('\n', '\r\n')
    open(p, 'wb').write((b'\xef\xbb\xbf' if bom else b'') + t.encode('utf-8'))
    print('ok', f)
