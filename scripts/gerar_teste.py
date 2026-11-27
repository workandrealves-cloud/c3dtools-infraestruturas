"""Gera um DXF de teste: levantamento topográfico fictício + eixos em planta
(estrada, esgotos, águas) para experimentar o fluxo do Civil 3D."""
import math
import random
import sys

import ezdxf

OUT = sys.argv[1] if len(sys.argv) > 1 else "teste_levantamento.dxf"
random.seed(42)

X0, X1 = 1000.0, 1320.0
Y0, Y1 = 4990.0, 5180.0


def terreno(x, y):
    """Terreno ondulado: pendente geral para sudoeste, vale de linha de água
    a sul e uma pequena elevação a norte."""
    z = 120.0 + 0.045 * (x - X0) + 0.06 * (y - Y0)
    z += 2.5 * math.sin((x - X0) / 45.0) * math.cos((y - Y0) / 60.0)
    # vale (linha de água) aproximadamente ao longo de y = 5010 + 0.15*(x-1000)
    d = y - (5010.0 + 0.15 * (x - X0))
    z -= 5.0 * math.exp(-(d * d) / (2 * 18.0 ** 2))
    # cabeço a norte
    r2 = (x - 1180.0) ** 2 + (y - 5160.0) ** 2
    z += 6.0 * math.exp(-r2 / (2 * 40.0 ** 2))
    return z


def eixo_com_curva(a, pi, b, raio, offset=0.0):
    """Devolve vértices e bulges de uma polilinha reta-curva-reta (concordância
    circular no PI). offset > 0 desloca para a esquerda do sentido de avanço."""
    ux1, uy1 = pi[0] - a[0], pi[1] - a[1]
    l1 = math.hypot(ux1, uy1); ux1, uy1 = ux1 / l1, uy1 / l1
    ux2, uy2 = b[0] - pi[0], b[1] - pi[1]
    l2 = math.hypot(ux2, uy2); ux2, uy2 = ux2 / l2, uy2 / l2
    defl = math.atan2(ux1 * uy2 - uy1 * ux2, ux1 * ux2 + uy1 * uy2)  # +esq, -dir
    t = raio * math.tan(abs(defl) / 2)
    tc = (pi[0] - ux1 * t, pi[1] - uy1 * t)
    ct = (pi[0] + ux2 * t, pi[1] + uy2 * t)
    lado = 1 if defl > 0 else -1  # centro da curva à esquerda se defl > 0
    # normais à esquerda
    n1 = (-uy1, ux1)
    n2 = (-uy2, ux2)
    off = lambda p, n: (p[0] + n[0] * offset, p[1] + n[1] * offset)
    r_off = raio - lado * offset
    bulge = math.tan(defl / 4) * 1.0  # o bulge não depende do raio
    assert r_off > 0
    pts = [off(a, n1), off(tc, n1), off(ct, n2), off(b, n2)]
    bulges = [0.0, bulge, 0.0, 0.0]
    return pts, bulges


doc = ezdxf.new("R2018", setup=True)
doc.units = ezdxf.units.M
doc.header["$INSUNITS"] = 6
msp = doc.modelspace()

for nome, cor in [("TOPO_PONTOS", 7), ("TOPO_COTAS", 8), ("EIXO_ESTRADA", 1),
                  ("EIXO_ESGOTOS", 30), ("EIXO_AGUAS", 5), ("NOTAS", 2)]:
    doc.layers.add(nome, color=cor)

# Pontos cotados: malha ~10 m com ruído (simula levantamento real)
n = 0
y = Y0
while y <= Y1 + 1e-6:
    x = X0
    while x <= X1 + 1e-6:
        px = x + random.uniform(-2.5, 2.5)
        py = y + random.uniform(-2.5, 2.5)
        pz = round(terreno(px, py) + random.uniform(-0.03, 0.03), 2)
        msp.add_point((px, py, pz), dxfattribs={"layer": "TOPO_PONTOS"})
        msp.add_text(f"{pz:.2f}", height=0.6,
                     dxfattribs={"layer": "TOPO_COTAS"}).set_placement((px + 0.4, py + 0.2))
        n += 1
        x += 10.0
    y += 10.0

# Eixos: estrada ao centro, esgotos 1.0 m à direita, águas 2.5 m à esquerda
A, PI, B, R = (1020.0, 5030.0), (1150.0, 5120.0), (1295.0, 5075.0), 90.0
for layer, off in [("EIXO_ESTRADA", 0.0), ("EIXO_ESGOTOS", -1.0), ("EIXO_AGUAS", 2.5)]:
    pts, bul = eixo_com_curva(A, PI, B, R, off)
    msp.add_lwpolyline([(p[0], p[1], 0, 0, bb) for p, bb in zip(pts, bul)],
                       format="xyseb", dxfattribs={"layer": layer})

# Coletor afluente: desce do cabeco a norte e liga no coletor principal (2.a reta, x = 1240)
pts, _ = eixo_com_curva(A, PI, B, R, -1.0)
(ax, ay), (bx, by) = pts[2], pts[3]
tj = (1240.0 - ax) / (bx - ax)
lig = (ax + tj * (bx - ax), ay + tj * (by - ay))
msp.add_lwpolyline([(1262.0, 5168.0), (1250.0, 5130.0), lig], dxfattribs={"layer": "EIXO_ESGOTOS"})

# Ramal de águas (paralelo ao coletor afluente) e marcos de incêndio / ramais domiciliários
for nome, cor in [("MARCOS_INCENDIO", 1), ("RAMAIS_AGUA", 1)]:
    doc.layers.add(nome, color=cor)
pts_a, _ = eixo_com_curva(A, PI, B, R, 2.5)
(ax2, ay2), (bx2, by2) = pts_a[2], pts_a[3]
tj2 = (1236.0 - ax2) / (bx2 - ax2)
lig_a = (ax2 + tj2 * (bx2 - ax2), ay2 + tj2 * (by2 - ay2))
msp.add_lwpolyline([(1258.0, 5168.0), (1247.0, 5131.0), lig_a], dxfattribs={"layer": "EIXO_AGUAS"})
for p in [(1060.0, 5063.0), (1255.0, 5160.0)]:
    msp.add_point((p[0], p[1], 0), dxfattribs={"layer": "MARCOS_INCENDIO"})
for p in [(1050.0, 5043.0), (1090.0, 5071.0), (1130.0, 5098.0), (1200.0, 5112.0), (1265.0, 5095.0), (1250.0, 5140.0)]:
    msp.add_point((p[0], p[1], 0), dxfattribs={"layer": "RAMAIS_AGUA"})

# Rede de gás no passeio do lado direito (4.5 m) e fogos (um ponto por fogo)
for nome, cor in [("EIXO_GAS", 6), ("RAMAIS_GAS", 1)]:
    doc.layers.add(nome, color=cor)
pts_g, bul_g = eixo_com_curva(A, PI, B, R, -4.5)
msp.add_lwpolyline([(p[0], p[1], 0, 0, bb) for p, bb in zip(pts_g, bul_g)], format="xyseb", dxfattribs={"layer": "EIXO_GAS"})
for p in [(1045.0, 5030.0), (1080.0, 5053.0), (1115.0, 5078.0), (1160.0, 5098.0), (1205.0, 5094.0), (1240.0, 5083.0), (1270.0, 5074.0), (1290.0, 5068.0)]:
    msp.add_point((p[0], p[1], 0), dxfattribs={"layer": "RAMAIS_GAS"})

msp.add_mtext(
    "DESENHO DE TESTE - DADOS FICTICIOS\\P"
    f"{n} pontos cotados (layer TOPO_PONTOS)\\P"
    "Eixos: EIXO_ESTRADA (R=90 m), EIXO_ESGOTOS (1.0 m dir.), EIXO_AGUAS (2.5 m esq.)\\P"
    "Unidades: metros",
    dxfattribs={"layer": "NOTAS", "char_height": 2.5},
).set_location((X0, Y1 + 15))

doc.saveas(OUT)
zs = [p.dxf.location.z for p in msp.query("POINT")]
print(f"OK: {OUT} | pontos={n} | Z min={min(zs):.2f} max={max(zs):.2f}")
