using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using static C3DTools.Folhas;

namespace C3DTools
{
    /// <summary>
    /// Folha do perfil transversal tipo (1/20, ou 1/25-1/50 se não couber): camadas do pavimento tracejadas,
    /// lancis com fundação, passeios, leito, taludes, cotas das larguras, inclinações e legenda das camadas.
    /// Desenhado diretamente na folha (layout PTT_Viaria_01).
    /// </summary>
    public static class PerfilTipoDesenho
    {
        const string PrefixoLayout = "PTT_Viaria";
        const string Layer = "C-PTT-VIARIA";
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        // padrão de tracejado por ordem de camada (de cima para baixo)
        static readonly (string padrao, double escala, short cor)[] PadroesFaixa =
            { ("SOLID", 1, 250), ("ANSI31", 0.25, 8), ("DOTS", 0.5, 8), ("GRAVEL", 0.25, 8) };
        static readonly (string padrao, double escala, short cor)[] PadroesPasseio =
            { ("ANSI37", 0.35, 8), ("DOTS", 0.3, 8), ("GRAVEL", 0.25, 8) };
        static readonly (string padrao, double escala, short cor) PadraoBetao = ("ANSI33", 0.3, 8);

        public static void Desenhar(Database db, Transaction tr, CriteriosViaria c, ObjectId estilo, Action<string> log)
        {
            var t = c.PerfilTipo;
            double w = t.LarguraFaixa / 2;
            double xE = -(w + (t.PasseioEsquerdo > 0 ? t.LancilLargura + t.PasseioEsquerdo : 0));
            double xD = w + (t.PasseioDireito > 0 ? t.LancilLargura + t.PasseioDireito : 0);
            double talude = 0.6;                                   // desenvolvimento horizontal dos taludes desenhados (m)
            double larg = (xD - xE) + talude * (1 + 1.5) + 0.6;
            var (ax, ay, aw, ah) = AreaUtil(c.Formato);

            // escala: a mais detalhada em que a secção cabe na largura útil
            int esc = new[] { 20, 25, 50, 100 }.First(e => larg * 1000.0 / e <= aw - 40 || e == 100);
            double k = 1000.0 / esc;                               // mm de papel por metro

            Folhas.GarantirLayer(db, tr, Layer, 7, true);
            ApagarLayouts(tr, db, PrefixoLayout);
            var L = c.Legenda ?? new Legenda();
            var leg = new Legenda { Requerente = L.Requerente, Local = L.Local, Concelho = L.Concelho, Projeto = L.Projeto, Tecnico = L.Tecnico,
                                    Data = L.Data, Numero = L.Numero, Versao = L.Versao, Desenho = $"Perfil transversal tipo - {c.NomeVia}" };
            var notas = new List<string>
            {
                "Cotas em metros.",
                $"Inclinação transversal da faixa de rodagem {(t.InclinacaoTransversal * 100).ToString("F1", C)} %" + (t.DuasAguas ? ", a partir do eixo (duas águas)." : ", única."),
                $"Inclinação transversal dos passeios {(t.InclinacaoPasseio * 100).ToString("F1", C)} %, a descer para a faixa de rodagem.",
                $"Taludes: escavação {t.TaludeEscavacao.ToString("F2", C)}/1 e aterro {t.TaludeAterro.ToString("F2", C)}/1 (H/V).",
                "O leito do pavimento deve ser regularizado e compactado antes da execução das camadas.",
            };
            var ps = CriarFolha(db, tr, PrefixoLayout, c.Formato, leg, notas, $"esc.: 1/{esc}", estilo, 1, 1, log);

            var tracejado = Tracejado(db, tr);
            var d = new Desenho { Tr = tr, Bloco = ps, Db = db, Estilo = estilo, Tracejado = tracejado, Layer = Layer, LtEscala = EscalaTracejado(tr, tracejado, 1) };

            // geometria (cota 0 no eixo) a partir do cálculo das secções
            var sec = Transversais.Calcular("", 0, 0, _ => null, t);
            double Zs(double x) => Transversais.Interp(sec.Superficie, x);
            double xc = ax + aw / 2 - (xE + xD) / 2 * k;           // eixo centrado na área útil
            double yc = ay + ah - 150;                              // cota 0
            double X(double x) => xc + x * k;
            double Y(double z) => yc + z * k;
            var lwF = LineWeight.LineWeight013; var lwM = LineWeight.LineWeight025; var lwG = LineWeight.LineWeight035; var lwP = LineWeight.LineWeight050;

            // ---- camadas da faixa de rodagem
            double acum = 0;
            for (int j = 0; j < t.CamadasFaixa.Count; j++)
            {
                double a0 = acum, a1 = acum + t.CamadasFaixa[j].Espessura; acum = a1;
                var pol = new List<(double, double)>
                {
                    (X(-w), Y(Zs(-w) - a0)), (X(0), Y(Zs(0) - a0)), (X(w), Y(Zs(w) - a0)),
                    (X(w), Y(Zs(w) - a1)), (X(0), Y(Zs(0) - a1)), (X(-w), Y(Zs(-w) - a1)),
                };
                var pd = PadroesFaixa[Math.Min(j, PadroesFaixa.Length - 1)];
                d.HachuraEscala(pol, pd.cor, pd.padrao, pd.escala);
                d.Polilinha(pol.Append(pol[0]), CorTexto, lwF);
            }

            // ---- passeios, lancis e fundações
            foreach (int sg in new[] { -1, 1 })
            {
                double passeio = sg < 0 ? t.PasseioEsquerdo : t.PasseioDireito;
                if (passeio <= 0) continue;
                double xr = sg * w, zr = Zs(xr - sg * 0.01), zt = zr + t.LancilAltura;
                double xo = xr + sg * t.LancilLargura, xf = xo + sg * passeio;
                // lancil 0,15 x 0,30 e fundação em betão 0,30 x 0,15
                double zb = zr - (0.30 - t.LancilAltura);
                var lancil = new List<(double, double)> { (X(xr), Y(zt)), (X(xo), Y(zt)), (X(xo), Y(zb)), (X(xr), Y(zb)) };
                d.HachuraEscala(lancil, 8, "ANSI31", 0.25);
                d.Polilinha(lancil.Append(lancil[0]), CorTexto, lwG);
                double xf0 = xr - sg * 0.05, xf1 = xo + sg * 0.10;
                var fund = new List<(double, double)> { (X(xf0), Y(zb)), (X(xf1), Y(zb)), (X(xf1), Y(zb - 0.15)), (X(xf0), Y(zb - 0.15)) };
                d.HachuraEscala(fund, PadraoBetao.cor, PadraoBetao.padrao, PadraoBetao.escala);
                d.Polilinha(fund.Append(fund[0]), CorTexto, lwM);
                // camadas do passeio
                double ac = 0;
                for (int j = 0; j < t.CamadasPasseio.Count; j++)
                {
                    double a0 = ac, a1 = ac + t.CamadasPasseio[j].Espessura; ac = a1;
                    double xi = xo, xe = xf;
                    var pol = new List<(double, double)>
                    {
                        (X(xi), Y(Zs(xi + sg * 0.001) - a0)), (X(xe), Y(Zs(xe) - a0)), (X(xe), Y(Zs(xe) - a1)), (X(xi), Y(Zs(xi + sg * 0.001) - a1)),
                    };
                    var pd = PadroesPasseio[Math.Min(j, PadroesPasseio.Length - 1)];
                    d.HachuraEscala(pol, pd.cor, pd.padrao, pd.escala);
                    d.Polilinha(pol.Append(pol[0]), CorTexto, lwF);
                }
            }

            // ---- pavimento acabado, leito e taludes
            d.Polilinha(sec.Superficie.Select(p => (X(p.x), Y(p.z))), CorTexto, lwP);
            d.Polilinha(sec.Terraplenagem.Where(p => p.x >= xE - 1e-3 && p.x <= xD + 1e-3).Select(p => (X(p.x), Y(p.z))), CorTexto, lwG);
            double zeE = Zs(xE), zeD = Zs(xD);
            // à esquerda um talude de escavação, à direita um de aterro (exemplos)
            d.Linha(X(xE), Y(zeE), X(xE - talude), Y(zeE + talude / t.TaludeEscavacao), CorTexto, lwG);
            d.Linha(X(xD), Y(zeD), X(xD + talude * 1.5), Y(zeD - talude * 1.5 / t.TaludeAterro), CorTexto, lwG);
            d.Texto($"Talude de escavação {t.TaludeEscavacao.ToString("0.##", C)}/1", X(xE - talude), Y(zeE + talude / t.TaludeEscavacao) + 2, 2.2, 0, AttachmentPoint.BottomLeft);
            d.Texto($"Talude de aterro {t.TaludeAterro.ToString("0.##", C)}/1", X(xD + talude * 1.5), Y(zeD - talude * 1.5 / t.TaludeAterro) - 2, 2.2, 0, AttachmentPoint.TopRight);
            d.Texto("Leito do pavimento", X(w * 0.55), Y(Zs(w * 0.55) - t.EspFaixa) - 2.5, 2.0, 0, AttachmentPoint.TopCenter);

            // ---- eixo
            double yTopo = Y(Zs(xD) + 0.9);
            d.Linha(X(0), Y(-t.EspFaixa - 0.4), X(0), yTopo + 6, CorFina, lwF, tracejado: true);
            d.Texto("Eixo", X(0), yTopo + 7, 2.5, 0, AttachmentPoint.BottomCenter);

            // ---- inclinações transversais (seta a descer)
            void Inclinacao(double x0, double x1, string txt)
            {
                double xm = (x0 + x1) / 2, z = Zs(xm) + 0.12;
                // a seta aponta para o lado mais baixo, em coordenadas absolutas
                double xBaixo = Zs(x1) < Zs(x0) ? x1 : x0, xAlto = xBaixo == x1 ? x0 : x1;
                bool desceDir = xBaixo > xAlto;
                double xa = X(xm) - 7, xb = X(xm) + 7;
                double ya = Y(z) + (desceDir ? 0.6 : -0.6), yb = Y(z) + (desceDir ? -0.6 : 0.6);
                d.Linha(xa, ya, xb, yb, CorTexto, lwM);
                double tx = desceDir ? xb : xa, ty = desceDir ? yb : ya, dir = desceDir ? 1 : -1;
                d.HachuraEscala(new List<(double, double)> { (tx + dir * 1.8, ty - 0.15 * dir), (tx, ty + 0.7), (tx, ty - 0.7) }, CorTexto, "SOLID", 1);
                d.Texto(txt, X(xm), Y(z) + 1.6, 2.2, 0, AttachmentPoint.BottomCenter);
            }
            string Pc(double v) => (v * 100).ToString("0.0#", C) + "%";
            Inclinacao(0, -w, Pc(t.InclinacaoTransversal));
            Inclinacao(0, w, Pc(t.InclinacaoTransversal));
            if (t.PasseioEsquerdo > 0) Inclinacao(xE, -w - t.LancilLargura, Pc(t.InclinacaoPasseio));
            if (t.PasseioDireito > 0) Inclinacao(w + t.LancilLargura, xD, Pc(t.InclinacaoPasseio));

            // ---- cotas das larguras
            void Cota(double x0, double x1, double y, string txt)
            {
                d.Linha(X(x0), y, X(x1), y, CorTexto, lwF);
                foreach (var xx in new[] { x0, x1 })
                {
                    d.Linha(X(xx) - 1, y - 1, X(xx) + 1, y + 1, CorTexto, lwM);
                    d.Linha(X(xx), y - 1.5, X(xx), y + 1.5, CorTexto, lwF);
                }
                d.Texto(txt, (X(x0) + X(x1)) / 2, y + 1, 2.2, 0, AttachmentPoint.BottomCenter);
            }
            string M(double v) => v.ToString("F2", C);
            double yc1 = yTopo + 16, yc2 = yTopo + 26;
            var marcos = new List<double> { xE };
            if (t.PasseioEsquerdo > 0) marcos.Add(-w - t.LancilLargura);
            marcos.Add(-w); marcos.Add(0); marcos.Add(w);
            if (t.PasseioDireito > 0) marcos.Add(w + t.LancilLargura);
            marcos.Add(xD);
            marcos = marcos.Distinct().OrderBy(x => x).ToList();
            for (int i = 0; i < marcos.Count - 1; i++) Cota(marcos[i], marcos[i + 1], yc1, M(marcos[i + 1] - marcos[i]));
            Cota(-w, w, yc2, $"Faixa de rodagem {M(2 * w)}");
            Cota(xE, xD, yc2 + 10, $"Plataforma {M(xD - xE)}");
            foreach (var xx in marcos) d.Linha(X(xx), Y(Zs(xx) + 0.05), X(xx), yc1 - 1.5, CorFina, lwF);
            if (t.PasseioEsquerdo > 0) d.Texto("Passeio", X((xE - w - t.LancilLargura) / 2), yc1 - 6, 2.2, 0, AttachmentPoint.MiddleCenter);
            if (t.PasseioDireito > 0) d.Texto("Passeio", X((xD + w + t.LancilLargura) / 2), yc1 - 6, 2.2, 0, AttachmentPoint.MiddleCenter);

            // ---- título
            double yTit = yc2 + 22;
            d.Texto($"Perfil transversal tipo - {c.NomeVia}", ax + 8, yTit, 4, 0, AttachmentPoint.BottomLeft, 30);
            d.Texto($"Escala 1/{esc}", ax + 8, yTit - 5, 2.5, 0, AttachmentPoint.BottomLeft, obliquo: true);

            // ---- legenda das camadas (amostras com o mesmo tracejado)
            double ly = Y(Zs(w) - t.EspFaixa) - 40, lx = ax + 30;
            d.Texto("Faixa de rodagem", lx, ly + 8, 2.8, 0, AttachmentPoint.BottomLeft);
            double lx2 = ax + aw / 2 + 10;
            d.Texto("Passeios", lx2, ly + 8, 2.8, 0, AttachmentPoint.BottomLeft);
            void Amostra(double x, double y, (string padrao, double escala, short cor) pd, string txt)
            {
                var r = new List<(double, double)> { (x, y), (x + 16, y), (x + 16, y + 6), (x, y + 6) };
                d.HachuraEscala(r, pd.cor, pd.padrao, pd.escala);
                d.Polilinha(r.Append(r[0]), CorTexto, lwF);
                d.MTexto(txt, x + 20, y + 5.5, 2.2, aw / 2 - 60);
            }
            double yy = ly;
            for (int j = 0; j < t.CamadasFaixa.Count; j++, yy -= 10)
                Amostra(lx, yy, PadroesFaixa[Math.Min(j, PadroesFaixa.Length - 1)], $"{t.CamadasFaixa[j].Nome} - {(t.CamadasFaixa[j].Espessura * 100).ToString("0", C)} cm");
            double yy2 = ly;
            for (int j = 0; j < t.CamadasPasseio.Count; j++, yy2 -= 10)
                Amostra(lx2, yy2, PadroesPasseio[Math.Min(j, PadroesPasseio.Length - 1)], $"{t.CamadasPasseio[j].Nome} - {(t.CamadasPasseio[j].Espessura * 100).ToString("0", C)} cm");
            Amostra(lx2, yy2, ("ANSI31", 0.25, 8), $"Lancil de betão 0.15 x 0.30 m (espelho {(t.LancilAltura * 100).ToString("0", C)} cm)");
            Amostra(lx2, yy2 - 10, PadraoBetao, "Fundação do lancil em betão C16/20");
            try { LayoutManager.Current.CurrentLayout = "Model"; } catch { }
            if (Desenho.UltimoErroHachura != null) log("AVISO hachura: " + Desenho.UltimoErroHachura);
            log($"Perfil transversal tipo: escala 1/{esc} - layout '{PrefixoLayout}_01'.");
        }
    }
}
