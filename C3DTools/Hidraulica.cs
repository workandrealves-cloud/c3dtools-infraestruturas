using System;

namespace C3DTools
{
    /// <summary>Escoamento em superfície livre em secção circular (Manning-Strickler).</summary>
    public static class Hidraulica
    {
        const double YMaxQ = 0.938; // h/D de caudal máximo

        static void Geometria(double D, double y, out double A, out double R)
        {
            double th = 2 * Math.Acos(1 - 2 * y);                 // ângulo molhado
            A = D * D / 8 * (th - Math.Sin(th));
            double P = D * th / 2;
            R = P > 0 ? A / P : 0;
        }

        public static double Caudal(double D, double i, double Ks, double y)
        {
            Geometria(D, y, out var A, out var R);
            return Ks * A * Math.Pow(R, 2.0 / 3) * Math.Sqrt(i);
        }

        /// Q em m3/s. Devolve h/D e velocidade. Se Q exceder a capacidade, h/D = 1 (em carga).
        public static (double hD, double V) Escoamento(double D, double i, double Ks, double Q)
        {
            if (Q <= 0) return (0, 0);
            if (Q >= Caudal(D, i, Ks, YMaxQ))
                return (1.0, Q / (Math.PI * D * D / 4));
            double lo = 1e-6, hi = YMaxQ;
            for (int k = 0; k < 60; k++)
            {
                double m = 0.5 * (lo + hi);
                if (Caudal(D, i, Ks, m) < Q) lo = m; else hi = m;
            }
            double y = 0.5 * (lo + hi);
            Geometria(D, y, out var A, out _);
            return (y, Q / A);
        }

        /// Maior inclinação em [iMin, iMax] para a qual a velocidade não excede vMax.
        public static double InclinacaoMaxPorVelocidade(double D, double Ks, double Q, double vMax, double iMin, double iMax)
        {
            if (Q <= 0 || Escoamento(D, iMax, Ks, Q).V <= vMax) return iMax;
            if (Escoamento(D, iMin, Ks, Q).V > vMax) return iMin;
            double lo = iMin, hi = iMax;
            for (int k = 0; k < 60; k++)
            {
                double m = 0.5 * (lo + hi);
                if (Escoamento(D, m, Ks, Q).V <= vMax) lo = m; else hi = m;
            }
            return lo;
        }
    }
}
