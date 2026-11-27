# Pré-traçado automático (C3DPRETRACADO)

Propõe o **traçado inicial de todas as redes e a localização das entradas e dos marcos de incêndio**, a partir dos arruamentos, dos lotes, dos edifícios, dos lancis e das cotas, nas layers que os comandos de cálculo leem. O projetista revê e só depois corre *Atualizar tudo*. Cada decisão fica no relatório `PreTracado_relatorio.txt` com a regra e a fonte.

Código: `C3DTools/PreTracado.cs` (comum ao Civil 3D e ao LT) e `C3DTools/Geom2D.cs` (paralelas, projeções e troços sem a API do AutoCAD). Regras configuráveis em `C3DTools_pretracado.json` e no separador *Pré-traçado* dos Dados do projeto. Botão *Pré-traçado* no friso (grupo Projeto) e na janela do LT.

## 0. Perguntas e arruamentos deduzidos dos lotes

- **Desenho por gravar:** o comando para e pede para gravar (as regras, a layer dos lotes e o relatório ficam na pasta do desenho).
- **Layer dos lotes:** no Civil 3D seleciona-se um lote (Enter = a layer gravada); no LT escolhe-se numa janela que lista as layers com o número de contornos fechados. Fica em `CamadaLotes` no `C3DTools_pretracado.json`. Lotes = contornos fechados da layer: polilinhas fechadas (leves ou antigas 2D/3D) ou **linhas soltas, arcos e polilinhas abertas** que fecham em conjunto (`C3DTools/Contornos.cs`: pontas a ≤ 0,10 m juntas, ligações em T e cruzamentos partidos, folgas até 0,5 m fechadas no prolongamento da linha, faces ≥ 20 m²); um contorno cujos contornos interiores cobrem ≥ 60 % da área (quarteirão, limite) sai, senão saem os interiores (edifícios); faixas estreitas (área/perímetro < 1 m) e círculos não contam; nome do lote pelo texto dentro do contorno (da própria layer, "Lote N" de qualquer layer, ou um número).
- **Sem eixos em `EIXO_ESTRADA`** (ou só com os de um pré-traçado anterior, sem alterações), os eixos são **deduzidos dos lotes** (`C3DTools/Arruamentos.cs`):
  - eixo = linha média do espaço livre entre frentes de lotes que se olham, a 6–30 m umas das outras (grelha de 0,5 m, lote mais próximo de cada célula, esqueleto); canais que coincidem com vias existentes não contam;
  - cruzamentos pela interseção das direções das ruas; pontas curtas para dentro eliminadas; ramos que param perto de outra rua prolongados até ela (sem atravessar lotes);
  - **cada lote tem frente para uma rua:** lotes sem lotes em frente ficam servidos por uma rua com o eixo à meia largura do perfil tipo, na frente virada para o resto do loteamento (ou até ao limite da operação / zona verde, se indicados — opcional; o espaço entre traseiras e o limite não conta);
  - ligação à via existente: ponto indicado (clique), ponta que chega à via, ou o caminho mais curto sem atravessar lotes; redes separadas ligam-se à mais próxima (no prolongamento de um eixo, esse eixo continua);
  - saem ordenados como os comandos de cálculo os querem (raiz na via existente, filhos a começar sobre o pai) e escritos em `EIXO_ESTRADA`.
- Eixos desenhados pelo projetista em `EIXO_ESTRADA` são sempre usados tal como estão.

## 1. Entradas

| Dado | Onde | Notas |
|---|---|---|
| Arruamentos novos | `EIXO_ESTRADA` (ou deduzidos dos lotes) | **A raiz começa na via existente; os filhos começam sobre o arruamento de que derivam** (os comandos de cálculo ligam eixos pelo início, tolerância 3 m). Não há inversões automáticas: um eixo que começa livre e termina sobre outro é tratado como acesso (anel) e gera aviso. Eixos que invertem o sentido (viragem > 120°) geram aviso. |
| Vias existentes | `RUIDO_VIA_*` ou `EIXO_VIA_EXISTENTE` | Usadas **quando não há arruamentos novos** (lotes à face de via existente): redes só do lado dos lotes e só no troço com frentes; sem coletores novos (os ramais ligam aos coletores públicos). |
| Lancis | `LANCIL` | Distância medida ao eixo, por rua e lado (mediana a cada 10 m). Sem lancis usa-se o perfil tipo. |
| Lotes | layer escolhida (por defeito `LOTES`; polilinhas fechadas ou linhas soltas) | Cada lote fica com a via com que confina; a **frente** é a aresta (≥ 1,5 m) mais próxima e paralela ao eixo. O **limite** por lado é o percentil 10 das distâncias das frentes (lotes mais próximos). |
| Edifícios | `IMPLANTACAO`, `EDIFICIO` | Entrada em frente ao edifício. |
| Quadro de lotes | quadro sinótico (xlsx) ou lista de lotes dos dados; uso da obra | Uso (gás só em lotes não industriais) e cota de soleira (0 = em falta → terreno). |
| Cotas | superfície `Pavimento` (rasante) e, fora dela, `TN` | No LT o botão corre C3DBASE e C3DVIARIA antes. `TN`: pontos da layer `TOPO_PONTOS`; senão pontos/blocos cotados em layers de levantamento (`PONTO`, `PUNTO`, `NODE`, `SPOT`, `COTAS` no nome) ou, sem elas, os `POINT` com Z de qualquer layer; em último caso cotas escritas como texto (a layer com mais cotas é a referência; textos de outras layers só entram se forem coerentes com as cotas vizinhas — larguras, áreas e cotagens ficam de fora). Limite do terreno: triângulos do bordo com lado > 6 × o espaçamento típico dos pontos (40–200 m) eliminados, só se eixos, implantações e lancis continuarem sobre o terreno (senão alarga-se; levantamentos por perfis ficam sem limite, com aviso); limite exterior opcional numa polilinha fechada na layer `LIMITE_TERRENO` (a maior). Só ao criar a superfície `TN`. Pontas fora do terreno geram aviso. |

## 2. Regras e fontes

Tipos: **R** = regulamento; **P** = prática observada nos processos de concurso analisados; **C** = convenção do C3DTools.

| Elemento | Regra por defeito | Tipo e fonte |
|---|---|---|
| Coletor doméstico | no eixo; o cálculo escolhe o sentido e as câmaras (≤ 60 m) | P: Barcelos, Alcochete |
| Anéis (rua que termina sobre outra) | coletores partidos no ponto alto do terreno, um para cada ponta | P: prática de projeto |
| Coletor pluvial | paralelo, a min(1,80 m; lancil medido − 0,75 m); ligado à rua recetora na interseção | C |
| Redes em pressão: lados | dois passeios só nas ruas de acesso; nas derivadas, uma linha no lado com mais lotes e ramais a atravessar a via (opção `DoisLadosSoNaRaiz`) | P/C |
| Água / BT | 0,50 m / 0,30 m do lancil | C; P: Póvoa (conduta a 0,80 m dos limites de propriedade) |
| Gás | 0,80 m do limite dos lotes, ≥ 0,20 m da água e dos cabos | R (a confirmar): Portaria 386/94 art. 25.º, citado em Grândola |
| ITUR | 0,35 m do limite, ≥ 0,40 m das outras redes | P: Póvoa (0,40 m em paralelo) |
| Sem passeio útil | redes encostadas ao limite dos lotes do lado da faixa, com os afastamentos mínimos (aviso) | C (como nos casos sem passeio) |
| Sem lancil e > 3 m até aos lotes | redes no passeio do perfil tipo, junto ao lancil (aviso para desenhar os lancis) | C |
| Ligação entre eixos | redes dos filhos começam sobre a do pai a ≥ 4 m do início; outro acesso liga-se ao primeiro ao longo da via existente (aviso) | C |
| Entradas | uma por lote, a meio da frente (ou em frente ao edifício), 0,50 m para dentro | P: um ramal por entrada (Póvoa) |
| Marcos de incêndio | cada entrada a ≤ 30 m de um marco; opcional espaçamento ≤ 60 m | P: Póvoa (com referência ao RT-SCIE); Alcochete |
| Câmaras, válvulas, PT, armários, colunas, câmaras ITUR, ecopontos | colocados pelos comandos de cálculo | ver memórias |

## 3. Verificações
- Gravidade de cada lote: soleira (ou terreno na entrada) − 0,80 m − 2 % × ramal, contra o extradorso do coletor a max(recobrimento mínimo, profundidade mínima − 0,20 m), tolerância 0,10 m. R: DR 23/95 (critérios do cálculo); P: Barcelos (ramais ≥ 1 %).
- Raiz cujo terreno desce para o fim do arruamento: aviso (coletores profundos ou estação elevatória).
- Redes (incluindo o pluvial) dentro de lotes, passeios sem largura e faixas largas sem lancil: aviso.

## 4. Saídas
- **Civil 3D:** desenha no desenho ativo. Só escreve numa layer vazia ou só com objetos de um pré-traçado anterior sem alterações (reconhecidos pela geometria registada em `PreTracado_objetos.json`, gravado depois do commit); de resto escreve em `PRE_<layer>`.
- **LT:** grava `<nome>_PreTracado.dwg` (desenho com a proposta), sem tocar no desenho do projetista nem no `_C3DTools.dwg`.
- **Ambos:** `PreTracado.dxf` (só a proposta, polilinhas R12; para o LT usar o `_PreTracado.dwg`) e `PreTracado_relatorio.txt`.

## 5. Validação
58 casos de teste (redes apagadas, só arruamentos/lotes/terreno → pré-traçado → cálculo completo): 58/58 com proposta, sem erros nem eixos ignorados; avisos de cálculo de esgotos e pluviais iguais aos originais (± 2); comprimentos de coletores iguais; redes em pressão −11 % (regra de um lado). Caso real: Póvoa de Varzim reconstruída a partir dos PDFs do concurso. Revisto duas vezes por um agente independente (Fable 5.2).

**Arruamentos deduzidos:** 58 casos sem `EIXO_ESTRADA` (só lotes, vias existentes e terreno) → dedução → pré-traçado → cálculo completo: 58/58 sem erros. Nos 49 casos com arruamentos novos, mediana de 88 % do comprimento deduzido sobre os eixos originais (a menos de 2,5 m) e 61 % dos originais cobertos (17,2 km deduzidos contra 24,3 km originais); os casos de teste são sintéticos (lotes dispersos, estradas que continuam para lá dos lotes), por isso a comparação com os eixos originais só confirma que funciona em loteamentos regulares — falta um desenho de arquitetura real. Revisto pelo Fable 5.2 (limite fechado, anéis falsos, poda, contornos aninhados, UCS corrigidos).

**Caso real (levantamento topográfico)** (levantamento com pontos na layer `Puntos`, 14 lotes, 1 arruamento; DXF com 1712 entidades com dono inválido, lidas pelo LT como do espaço do modelo, com aviso): terreno com 508 pontos (27,66 a 41,10 m), pré-traçado com 6 eixos e 32 pontos, cálculo completo sem erros. Com só as cotas em texto: 508 cotas + 41 etiquetas de curvas de nível aceites; 56 números intrusos (larguras, áreas) rejeitados.

## 6. Fora desta versão
Lotes em blocos ou xrefs; lotes com folgas > 0,5 m; anéis sem nenhum cruzamento nem ponta; arruamentos só a partir dos lancis; larguras por troço e estacionamento; lotes de arquitetura em layers com nomes arbitrários (2.ª fase com IA a classificar layers); sumidouros; redes de água em malha; comparação com a cota de ligação do C3DLIGACAO; lotes só com frente para a via existente quando também há arruamentos novos; várias vias existentes com lotes (redes desligadas entre si).
