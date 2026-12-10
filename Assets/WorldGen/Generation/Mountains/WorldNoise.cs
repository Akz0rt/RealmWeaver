using System;

namespace WorldGen.Generation.Mountains
{
    /// <summary>
    /// Случайность расстановки v2, привязанная к МИРУ: всё зависит только от целых координат и
    /// мирового зерна. Никаких зёрен от оси, середины или массива — поэтому гора с id (i, j)
    /// одна и та же, как бы ни менялась рамка массива и что бы ни происходило за горизонтом.
    ///
    /// Перенос один в один из прототипа (docs/mountains-v2-prototype.html, функции hash, vnoise,
    /// peakNoise). Арифметика JS «Math.imul» и «&gt;&gt;&gt;» — это 32-битное беззнаковое
    /// умножение и сдвиг; здесь то же через uint, побитно (стенд сверяет с прототипом).
    /// </summary>
    public static class WorldNoise
    {
        /// <summary>Хэш целой точки в [0, 1).</summary>
        public static double Hash(int i, int j, int s)
        {
            unchecked
            {
                uint x = (uint)i * 374761393u + (uint)j * 668265263u + (uint)s * 1274126177u;
                x = (x ^ (x >> 13)) * 1274126177u;
                x ^= x >> 16;
                x *= 2246822519u;
                x ^= x >> 13;
                return x / 4294967296.0;
            }
        }

        /// <summary>Шум по значениям с плавной интерполяцией (smoothstep), период per.</summary>
        public static double ValueNoise(double x, double y, double per, int s)
        {
            double fx = x / per, fy = y / per;
            double flx = Math.Floor(fx), fly = Math.Floor(fy);
            int ix = (int)flx, iy = (int)fly;
            double tx = fx - flx, ty = fy - fly;
            double sx = tx * tx * (3 - 2 * tx), sy = ty * ty * (3 - 2 * ty);
            double a = Hash(ix, iy, s), b = Hash(ix + 1, iy, s), c = Hash(ix, iy + 1, s), d = Hash(ix + 1, iy + 1, s);
            return (a + (b - a) * sx) * (1 - sy) + (c + (d - c) * sx) * sy;
        }

        /// <summary>
        /// Шум вершин: две октавы (период ×1 с весом 0,7 и период /2,3 с весом 0,3), растянутые
        /// ×1,25 вокруг 0,5 и обрезанные в [0, 1]. Период делится на 2,3, а не множится на 1/2,3:
        /// так в прототипе, и иначе последний знак поедет.
        /// </summary>
        public static double PeakNoise(double x, double y, PlacementParams p)
        {
            int s = p.WorldSeed * 101;
            double v = ValueNoise(x, y, p.NoisePeriod, s) * 0.7 + ValueNoise(x, y, p.NoisePeriod / 2.3, s + 7) * 0.3;
            return Math.Min(1, Math.Max(0, (v - 0.5) * 1.25 + 0.5));
        }
    }
}
