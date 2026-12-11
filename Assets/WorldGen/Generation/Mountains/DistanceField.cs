using System;

namespace WorldGen.Generation.Mountains
{
    /// <summary>
    /// §3 «Поле расстояний»: для каждой ячейки маски — расстояние до ближайшей ячейки фона, В
    /// ЯЧЕЙКАХ. Это центральный объект всего алгоритма: из него выводятся и оси, и ширина массы, и
    /// критерий «кольцо здесь уместно или скелет», и ярусы.
    ///
    /// Преобразование Фельзенцвальба–Хаттенлохера: два прохода (по столбцам, затем по строкам), в
    /// каждом одномерная задача решается как поиск нижней огибающей семейства парабол за линейное
    /// время. Итог — ТОЧНОЕ евклидово расстояние за O(N), без приближений вроде чамфер-масок.
    /// Приближение тут стоило бы дорого: на нём стоит и толщина массы, и ярусы, и вся геометрия
    /// поехала бы по диагоналям.
    /// </summary>
    public static class DistanceField
    {
        const double Inf = 1e20;

        /// <summary>Расстояние до фона в ячейках. Для ячеек фона — ноль.</summary>
        public static float[] Build(MountainMask mask) => Build(mask.Cells, mask.W, mask.H);

        /// <summary>То же для произвольного растра. Нужно не только маске пятна: расстояние до
        /// принятых колец меряется так же, только растр там — сами кольца.</summary>
        public static float[] Build(byte[] cells, int w, int h)
        {
            var d = new double[w * h];
            for (int i = 0; i < d.Length; i++) d[i] = cells[i] != 0 ? Inf : 0.0;

            int n = Math.Max(w, h);
            var f = new double[n];
            var outp = new double[n];
            var v = new int[n];
            var z = new double[n + 1];

            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++) f[y] = d[y * w + x];
                Transform1D(f, outp, v, z, h);
                for (int y = 0; y < h; y++) d[y * w + x] = outp[y];
            }

            var result = new float[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++) f[x] = d[y * w + x];
                Transform1D(f, outp, v, z, w);
                for (int x = 0; x < w; x++) result[y * w + x] = (float)Math.Sqrt(outp[x]);
            }
            return result;
        }

        /// <summary>Буферы для счёта в окне: заводятся раз на растр, дальше — ни байта мусора.</summary>
        public sealed class Scratch
        {
            /// <summary>Итог SquaredInWindow: КВАДРАТ расстояния в ячейках, построчно по окну.</summary>
            public readonly double[] Win;
            internal readonly double[] F, Out, Z;
            internal readonly int[] V;

            public Scratch(int w, int h)
            {
                int n = Math.Max(w, h);
                Win = new double[w * h];
                F = new double[n]; Out = new double[n]; Z = new double[n + 1]; V = new int[n];
            }
        }

        /// <summary>
        /// Квадрат расстояния (в ячейках) от каждой ячейки окна [x0..x1]×[y0..y1] до ближайшей
        /// ячейки окна с inside == 0 — в s.Win, построчно по окну. Растр inside — шириной stride.
        ///
        /// Фон за краем окна не виден. Поэтому точен ответ, только если ближайший фон лежит внутри
        /// окна: окно = зона ⊕ потолок даёт точные значения в зоне ниже потолка (их фон ближе
        /// потолка, значит, в окне), а значения выше потолка всё равно зажимаются в потолок.
        /// </summary>
        public static void SquaredInWindow(byte[] inside, int stride, int x0, int y0, int x1, int y1, Scratch s)
        {
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            var win = s.Win;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) win[y * w + x] = inside[(y0 + y) * stride + x0 + x] != 0 ? Inf : 0.0;
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++) s.F[y] = win[y * w + x];
                Transform1D(s.F, s.Out, s.V, s.Z, h);
                for (int y = 0; y < h; y++) win[y * w + x] = s.Out[y];
            }
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++) s.F[x] = win[y * w + x];
                Transform1D(s.F, s.Out, s.V, s.Z, w);
                for (int x = 0; x < w; x++) win[y * w + x] = s.Out[x];
            }
        }

        /// <summary>Одномерное преобразование: нижняя огибающая парабол f(q) + (x−q)².</summary>
        static void Transform1D(double[] f, double[] outp, int[] v, double[] z, int len)
        {
            int k = 0;
            v[0] = 0;
            z[0] = -Inf;
            z[1] = Inf;

            for (int q = 1; q < len; q++)
            {
                double s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                while (s <= z[k])
                {
                    k--;
                    s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                }
                k++;
                v[k] = q;
                z[k] = s;
                z[k + 1] = Inf;
            }

            k = 0;
            for (int q = 0; q < len; q++)
            {
                while (z[k + 1] < q) k++;
                double dx = q - v[k];
                outp[q] = dx * dx + f[v[k]];
            }
        }

        /// <summary>Наибольшее значение поля — «толщина» пятна в ячейках.</summary>
        public static float Max(float[] field)
        {
            float max = 0f;
            for (int i = 0; i < field.Length; i++) if (field[i] > max) max = field[i];
            return max;
        }

        /// <summary>Сглаживание поля усреднением по 3×3. Нужно доводке оси: подтяжка к гребню ищет
        /// максимум поля, а на сыром поле максимум дрожит от ячейки к ячейке, и ось обрастает
        /// шипами.</summary>
        public static float[] Blur(float[] field, int w, int h, int passes)
        {
            var a = (float[])field.Clone();
            var b = new float[w * h];
            for (int pass = 0; pass < passes; pass++)
            {
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        float sum = 0f;
                        int count = 0;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int yy = y + dy;
                            if (yy < 0 || yy >= h) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int xx = x + dx;
                                if (xx < 0 || xx >= w) continue;
                                sum += a[yy * w + xx];
                                count++;
                            }
                        }
                        b[y * w + x] = sum / count;
                    }
                }
                var t = a; a = b; b = t;
            }
            return a;
        }

        /// <summary>Билинейная выборка поля в дробных координатах сетки.</summary>
        public static float Sample(float[] field, int w, int h, float gx, float gy)
        {
            if (gx < 0f) gx = 0f;
            if (gy < 0f) gy = 0f;
            if (gx > w - 1) gx = w - 1;
            if (gy > h - 1) gy = h - 1;

            int x0 = (int)gx, y0 = (int)gy;
            int x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
            float tx = gx - x0, ty = gy - y0;

            float a = field[y0 * w + x0] + (field[y0 * w + x1] - field[y0 * w + x0]) * tx;
            float b = field[y1 * w + x0] + (field[y1 * w + x1] - field[y1 * w + x0]) * tx;
            return a + (b - a) * ty;
        }
    }
}
