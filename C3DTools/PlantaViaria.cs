using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.DatabaseServices;

namespace C3DTools
{
    /// <summary>
    /// Planta de traçado do arruamento (1/200): eixo com quilometragem, pontos notáveis e elementos das curvas,
    /// limites da faixa de rodagem, lancis e passeios, e localização dos perfis transversais. Layer C-PLANTA-VIARIA.
    /// </summary>
    public static class PlantaViaria
    {
        public const string Layer = "C-PLANTA-VIARIA";
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        const short CorEixo = 1, CorBorda = 7, CorPasseio = 8, CorPerfil = 30;

        static string Pk(double s) { s = Math.Max(0, Math.Round(s, 2)); int km = (int)Math.Floor(s / 1000 + 1e-9); return $"{km}+{(s - km * 1000).ToString("000.##", C)}"; }

        public static List<Point2d> Desenhar(Database db, Transaction tr, Alignment al, CriteriosViaria c, List<Seccao> secs, List<ElementoPlanta> planta,
                                             ObjectId estilo, double escala, Action<string> log, bool limpar = true)
        {
            double P = escala / 1000.0;
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            if (limpar) Folhas.LimparLayer(db, tr, Layer, CorEixo);
            else Folhas.GarantirLayer(db, tr, Layer, CorEixo, true);
            var tipo = Folhas.Tracejado(db, tr);
            var d = new Desenho { Tr = tr, Bloco = ms, Db = db, Estilo = estilo, Layer = Layer, Tracejado = tipo, LtEscala = Folhas.EscalaTracejado(tr, tipo, P) };
            double s0 = al.StartingStation, L = al.EndingStation - s0;
            Point2d Pt(double s, double off)
            {
                double x = 0, y = 0;
                try { al.PointLocation(Math.Min(Math.Max(s0 + s, s0), al.EndingStation - 1e-4), off, ref x, ref y); } catch { }
                return new Point2d(x, y);
            }
            double Ang(double s) { var a = Pt(Math.Max(0, s - 0.5), 0); var b = Pt(Math.Min(L, s + 0.5), 0); return Math.Atan2(b.Y - a.Y, b.X - a.X); }
            double Legivel(double a) { while (a > Math.PI / 2) a -= Math.PI; while (a <= -Math.PI / 2) a += Math.PI; return a; }
            var ss = new List<double>(); for (double s = 0; s < L; s += 1) ss.Add(s); ss.Add(L);

            // eixo
            var eixo = ss.Select(s => Pt(s, 0)).ToList();
            d.Polilinha(eixo.Select(p => (p.X, p.Y)), CorEixo, LineWeight.LineWeight025, tracejado: true);

            // limites: faixa de rodagem, lancis e passeios (offsets positivos à direita no Civil 3D)
            var t = c.PerfilTipo; double w = t.LarguraFaixa / 2;
            void Paralela(double off, short cor, LineWeight lw) => d.Polilinha(ss.Select(s => Pt(s, off)).Select(p => (p.X, p.Y)), cor, lw);
            Paralela(-w, CorBorda, LineWeight.LineWeight035); Paralela(w, CorBorda, LineWeight.LineWeight035);
            if (t.PasseioEsquerdo > 0) { Paralela(-(w + t.LancilLargura), CorBorda, LineWeight.LineWeight025); Paralela(-(w + t.LancilLargura + t.PasseioEsquerdo), CorPasseio, LineWeight.LineWeight025); }
            if (t.PasseioDireito > 0) { Paralela(w + t.LancilLargura, CorBorda, LineWeight.LineWeight025); Paralela(w + t.LancilLargura + t.PasseioDireito, CorPasseio, LineWeight.LineWeight025); }

            // quilometragem
            double passo = c.IntervaloCotas > 0 ? c.IntervaloCotas : 25;
            for (double s = 0; s <= L + 1e-6; s += passo)
            {
                var p = Pt(s, 0); double a = Ang(s); var n = new Vector2d(-Math.Sin(a), Math.Cos(a));
                d.Linha(p.X - n.X * 1.5 * P, p.Y - n.Y * 1.5 * P, p.X + n.X * 1.5 * P, p.Y + n.Y * 1.5 * P, CorEixo, LineWeight.LineWeight025);
                var q = p + n * 2.5 * P;
                d.Texto(Pk(s), q.X, q.Y, 2.0 * P, Legivel(a + Math.PI / 2), AttachmentPoint.MiddleLeft, CorEixo);
            }

            // pontos notáveis e elementos das curvas
            foreach (var e in planta)
            {
                foreach (var (s, nome) in new[] { (e.S0, e.Curva ? "TC" : "TT"), (e.S1, e.Curva ? "CT" : "TT") })
                {
                    if (!e.Curva && s > 0.01 && s < L - 0.01) continue;
                    var p = Pt(s, 0);
                    d.Polilinha(Enumerable.Range(0, 25).Select(i => (p.X + 0.6 * P * Math.Cos(i * Math.PI / 12), p.Y + 0.6 * P * Math.Sin(i * Math.PI / 12))), CorEixo, LineWeight.LineWeight025);
                    if (e.Curva)
                    {
                        double a = Ang(s); var n = new Vector2d(-Math.Sin(a), Math.Cos(a));
                        var q = p - n * 3 * P;
                        d.Texto($"{nome} {Pk(s)}", q.X, q.Y, 1.8 * P, Legivel(a + Math.PI / 2), AttachmentPoint.MiddleRight, CorEixo);
                    }
                }
                if (e.Curva)
                {
                    double sm = (e.S0 + e.S1) / 2, a = Ang(sm), dd = Math.Abs(e.Delta), r = e.Raio;
                    // texto do lado do centro da curva
                    var pIn = Pt(sm, e.Delta > 0 ? -(w + 6) : (w + 6));
                    var linhas = $"R = {r.ToString("F2", C)} m\\PD = {(e.S1 - e.S0).ToString("F2", C)} m\\PT = {(r * Math.Tan(dd / 2)).ToString("F2", C)} m\\Pα = {(dd * 200 / Math.PI).ToString("F4", C)} grad";
                    var m = d.MTexto(linhas, pIn.X, pIn.Y, 2.0 * P, 40 * P, CorEixo, AttachmentPoint.MiddleCenter);
                    m.Rotation = Legivel(a);
                }
            }

            // perfis transversais: traço e identificação
            foreach (var sc in secs)
            {
                double xe = w + t.LancilLargura + Math.Max(t.PasseioDireito, t.PasseioEsquerdo) + 2.5;
                var a2 = Pt(sc.S, -xe); var b2 = Pt(sc.S, xe);
                d.Linha(a2.X, a2.Y, b2.X, b2.Y, CorPerfil, LineWeight.LineWeight025);
                double ang = Math.Atan2(b2.Y - a2.Y, b2.X - a2.X);
                var q = b2 + new Vector2d(Math.Cos(ang), Math.Sin(ang)) * 1.5 * P;
                d.Texto(sc.Nome, q.X, q.Y, 2.5 * P, Legivel(ang), AttachmentPoint.MiddleLeft, CorPerfil);
            }

            // larguras no primeiro trainel reto (cotas simples)
            var reta = planta.FirstOrDefault(e => !e.Curva && e.S1 - e.S0 > 20);
            if (reta != null)
            {
                double sm = reta.S0 + Math.Min(15, (reta.S1 - reta.S0) / 2);
                var marcos = new List<double>();
                if (t.PasseioEsquerdo > 0) marcos.Add(-(w + t.LancilLargura + t.PasseioEsquerdo));
                marcos.AddRange(new[] { -w, 0, w });
                if (t.PasseioDireito > 0) marcos.Add(w + t.LancilLargura + t.PasseioDireito);
                for (int i = 0; i < marcos.Count - 1; i++)
                {
                    var a3 = Pt(sm, marcos[i]); var b3 = Pt(sm, marcos[i + 1]);
                    d.Linha(a3.X, a3.Y, b3.X, b3.Y, CorBorda, LineWeight.LineWeight013);
                    var mm = new Point2d((a3.X + b3.X) / 2, (a3.Y + b3.Y) / 2);
                    double ang = Math.Atan2(b3.Y - a3.Y, b3.X - a3.X);
                    d.Texto((marcos[i + 1] - marcos[i]).ToString("F2", C), mm.X, mm.Y, 1.8 * P, Legivel(ang), AttachmentPoint.BottomCenter);
                }
            }
            d.Texto(c.NomeVia, Pt(L * 0.4, 0).X, Pt(L * 0.4, 0).Y, 4 * P, Legivel(Ang(L * 0.4)), AttachmentPoint.BottomCenter, 30);
            log($"Planta de tracado da viaria na layer {Layer}.");
            return eixo;
        }

        public static List<EntradaLegenda> Simbologia(CriteriosViaria c) => new()
        {
            new() { Texto = "Eixo da via e quilometragem", Amostra = (d, x, y, w) => { d.Tracejado = Folhas.Tracejado(d.Db, d.Tr); d.LtEscala = Folhas.EscalaTracejado(d.Tr, d.Tracejado, 1); d.Linha(x, y, x + w, y, CorEixo, LineWeight.LineWeight025, true); } },
            new() { Texto = "Limite da faixa de rodagem / lancil", Amostra = (d, x, y, w) => d.Linha(x, y, x + w, y, CorBorda, LineWeight.LineWeight035) },
            new() { Texto = "Limite do passeio", Amostra = (d, x, y, w) => d.Linha(x, y, x + w, y, CorPasseio, LineWeight.LineWeight025) },
            new() { Texto = "Perfil transversal (ver folhas de perfis transversais)", Amostra = (d, x, y, w) => { d.Linha(x + 2, y - 2, x + 2, y + 2, CorPerfil, LineWeight.LineWeight025); d.Texto("P1", x + 4, y, 2.0, 0, AttachmentPoint.MiddleLeft, CorPerfil); } },
            new() { Texto = "TC / CT - tangente-curva / curva-tangente; R - raio; D - desenvolvimento; T - tangente; α - ângulo ao centro", Amostra = (d, x, y, w) => d.Polilinha(Enumerable.Range(0, 25).Select(i => (x + w / 2 + 0.8 * Math.Cos(i * Math.PI / 12), y + 0.8 * Math.Sin(i * Math.PI / 12))), CorEixo, LineWeight.LineWeight025) },
        };
    }
}
