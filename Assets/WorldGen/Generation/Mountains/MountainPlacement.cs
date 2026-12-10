using System;
using System.Collections.Generic;
using System.Numerics;

namespace WorldGen.Generation.Mountains
{
    /// <summary>Вид горы: от него зависит, какие варианты атласа ей подходят (шаг 2).</summary>
    public enum MountainKind
    {
        /// <summary>Одиночная, с плечом.</summary>
        Single,
        /// <summary>Мелкая и пологая.</summary>
        Gentle,
        /// <summary>Звено узкой гряды, вытянутое вдоль неё.</summary>
        Ridge,
    }

    /// <summary>Одна поставленная гора расстановки v2. Id — клетка (I, J) мировой сетки кандидатов.</summary>
    public struct PlacedMountain
    {
        public int I, J;
        /// <summary>Вершина на плане (центр подошвы), единицы мира.</summary>
        public float X, Y;
        public float R;
        /// <summary>Слой массы 0…2: край, середина, ядро.</summary>
        public int Tier;
        public MountainKind Kind;
        /// <summary>Бросок в [0, 1) для выбора варианта атласа внутри вида.</summary>
        public float VariantRoll;
        /// <summary>Полуширина и высота рисунка горы.</summary>
        public float HalfWidth, Height;
        /// <summary>Нижняя точка подошвы — ключ порядка маляра и глубины.</summary>
        public float BaseY;
        /// <summary>Полуширина массы T в точке горы.</summary>
        public float Thickness;
        /// <summary>Радиус задан «полом» главных вершин, а не глубиной.</summary>
        public bool FromPeak;
    }

    /// <summary>Кандидат до отбора. Открыт ради стенда: он сверяет поля с прототипом.</summary>
    public struct PlacementCandidate
    {
        public int I, J;
        public double X, Y, R, D, T, Tx, Pr, HwCap, Hv, Hv2, Pri;
    }

    /// <summary>
    /// Поле массива для расстановки: D — расстояние до края (единицы мира), T — полуширина массы:
    /// D на гребне, к которому ведёт подъём из этой клетки.
    /// </summary>
    public sealed class PlacementField
    {
        public MountainMask Mask;
        public float[] D;
        public float[] T;
        public float MaxD;

        /// <summary>Начало рамки в ЦЕЛЫХ ячейках мира. Считать координату от него, а не от
        /// Ox в единицах, — значит не зависеть от рамки даже в последнем знаке.</summary>
        int ox, oy;
        double cell;

        internal void Bind()
        {
            cell = Mask.Cell;
            ox = (int)Math.Round(Mask.Ox / Mask.Cell);
            oy = (int)Math.Round(Mask.Oy / Mask.Cell);
        }

        static double JsRound(double v) => Math.Floor(v + 0.5);

        /// <summary>D в точке мира: билинейно; если хоть один угол вне массы — ближайшая ячейка
        /// (как в прототипе: у кромки билинейка тянула бы ноль внутрь).</summary>
        public double SampleD(double x, double y)
        {
            double vx = x / cell - 0.5, vy = y / cell - 0.5;
            double fx = Math.Floor(vx), fy = Math.Floor(vy);
            int i = (int)fx - ox, j = (int)fy - oy;
            int w = Mask.W, h = Mask.H;
            if (i < 0 || j < 0 || i >= w - 1 || j >= h - 1) return 0;
            double tx = vx - fx, ty = vy - fy;
            double a = D[j * w + i], b = D[j * w + i + 1], c = D[(j + 1) * w + i], d = D[(j + 1) * w + i + 1];
            if (a == 0 || b == 0 || c == 0 || d == 0)
            {
                int ri = (int)JsRound(vx) - ox, rj = (int)JsRound(vy) - oy;
                return D[rj * w + ri];
            }
            return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty;
        }

        /// <summary>Полуширина массы в точке: T ближайшей ячейки, но не меньше самой D.</summary>
        public double Thickness(double x, double y)
        {
            int i = Math.Min(Mask.W - 1, Math.Max(0, (int)JsRound(x / cell - 0.5) - ox));
            int j = Math.Min(Mask.H - 1, Math.Max(0, (int)JsRound(y / cell - 0.5) - oy));
            return Math.Max(T[j * Mask.W + i], SampleD(x, y));
        }

        /// <summary>
        /// |n.x|, где n — направление ПОПЕРЁК гряды: главный собственный вектор структурного тензора
        /// ∇D в окне 3×3 с шагом 0,6R. Тензор, а не сам ∇D: на гребне ∇D меняет знак и
        /// обнуляется, а тензор устойчив.
        /// </summary>
        public double AcrossX(double x, double y, double r)
        {
            double s = 0.6 * r, h = cell;
            double jxx = 0, jxy = 0, jyy = 0;
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                {
                    double px = x + a * s, py = y + b * s;
                    double gx = SampleD(px + h, py) - SampleD(px - h, py);
                    double gy = SampleD(px, py + h) - SampleD(px, py - h);
                    jxx += gx * gx; jxy += gx * gy; jyy += gy * gy;
                }
            if (jxx + jyy < 1e-6) return 0;
            return Math.Abs(Math.Cos(0.5 * Math.Atan2(2 * jxy, jxx - jyy)));
        }

        internal double Cell => cell;
    }

    /// <summary>
    /// Расстановка гор v2 (docs/mountains-v2-spec.txt): кандидаты на МИРОВОЙ сетке, размер от
    /// глубины и «пола» главных вершин, жадный отбор с анизотропным отталкиванием. Заменяет
    /// цепочку «кольца → скелет → оси → звенья».
    ///
    /// Формулы перенесены из прототипа docs/mountains-v2-prototype.html (computeT, thickness,
    /// acrossX, place) — он эталон; стенд сверяет ответ с ним по golden-v2.json.
    /// </summary>
    public static class MountainPlacement
    {
        /// <summary>
        /// Маска массива по сетке МИРА: заливка клеток рельефа, сглаживание на
        /// MountainSettings.MaskSmoothing, подрезка по суше (после сглаживания, как сейчас).
        /// </summary>
        public static MountainMask BuildMask(IReadOnlyList<IReadOnlyList<Vector2>> polygons, Func<Vector2, bool> isLand)
        {
            int smooth = (int)Math.Round(MountainSettings.MaskSmoothing / PlacementParams.RasterStep);
            // Поле шире окна сглаживания: иначе окно у края рамки обрезано, и итог зависел бы от рамки.
            var mask = MountainMask.FromPolygonsAligned(polygons, PlacementParams.RasterStep,
                                                        Math.Max(MountainMask.PadCells, smooth + 2));
            if (mask == null) return null;
            mask.Smooth((int)Math.Round(MountainSettings.MaskSmoothing / mask.Cell));
            if (isLand != null) mask.ClipToLand(isLand);
            return mask;
        }

        /// <summary>Порядок обхода соседей — как в прототипе: при двух равных высших соседях
        /// побеждает первый, и от этого зависит, к какому гребню уйдёт T.</summary>
        static readonly int[] NeighbourX = { -1, 1, 0, 0, -1, 1, -1, 1 };
        static readonly int[] NeighbourY = { 0, 0, -1, 1, -1, -1, 1, 1 };

        /// <summary>Поле D (единицы мира) и T. T — один проход: ячейки по убыванию D, каждая берёт
        /// T соседа с наибольшим D, если тот строго выше, иначе сама гребень (T = D).</summary>
        public static PlacementField BuildField(MountainMask mask)
        {
            var raw = DistanceField.Build(mask);
            float cell = mask.Cell;
            int n = mask.W * mask.H;
            var d = new float[n];
            float maxD = 0;
            int count = 0;
            for (int k = 0; k < n; k++)
            {
                float v = raw[k] * cell;
                d[k] = v;
                if (v > maxD) maxD = v;
                if (v > 0) count++;
            }

            var keys = new float[count];
            var order = new int[count];
            for (int k = 0, m = 0; k < n; k++)
                if (d[k] > 0) { keys[m] = -d[k]; order[m] = k; m++; }
            // Равные D порядок не меняют: читается только СТРОГО больший сосед.
            Array.Sort(keys, order);

            var t = new float[n];
            int w = mask.W, h = mask.H;
            foreach (int c in order)
            {
                int cx = c % w, cy = c / w;
                int best = -1;
                float bd = d[c];
                for (int k = 0; k < 8; k++)
                {
                    int x = cx + NeighbourX[k], y = cy + NeighbourY[k];
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    int q = y * w + x;
                    if (d[q] > bd) { bd = d[q]; best = q; }
                }
                t[c] = best < 0 ? d[c] : t[best];
            }

            var field = new PlacementField { Mask = mask, D = d, T = t, MaxD = maxD };
            field.Bind();
            return field;
        }

        public static List<PlacedMountain> Place(MountainMask mask, PlacementParams p)
            => mask == null ? new List<PlacedMountain>() : Select(Candidates(BuildField(mask), p), p);

        /// <summary>Кандидаты: по одной точке в каждой ячейке мировой сетки с шагом g, внутри массы.</summary>
        public static List<PlacementCandidate> Candidates(PlacementField f, PlacementParams p)
        {
            var list = new List<PlacementCandidate>();
            var mask = f.Mask;
            double R = p.R, g = p.GridStepR * R, rMin = p.RMinR * R, rMax = p.RMaxR * R, h = f.Cell;
            double rPk = p.PeakFloorR * R;
            int seed = p.WorldSeed;

            int i0 = (int)Math.Floor(mask.Ox / g), i1 = (int)Math.Floor((mask.Ox + mask.W * mask.Cell) / g);
            int j0 = (int)Math.Floor(mask.Oy / g), j1 = (int)Math.Floor((mask.Oy + mask.H * mask.Cell) / g);
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    double x = (i + 0.5 + (WorldNoise.Hash(i, j, seed) - 0.5) * 0.9) * g;
                    double y = (j + 0.5 + (WorldNoise.Hash(i, j, seed + 1) - 0.5) * 0.9) * g;
                    double d = f.SampleD(x, y);
                    if (d <= 0.5) continue;

                    double n0 = WorldNoise.PeakNoise(x, y, p);
                    double gapW = d > 2 * R ? 1 : p.GapWeightThinRidge;
                    if (n0 < p.GapThreshold * gapW) continue;

                    // «Пол» главных вершин: в узком мазке гребень получает крупные горы, к краю — спад.
                    double T = rPk > 0 ? f.Thickness(x, y) : d;
                    double peak = rPk > 0 ? rPk * Math.Pow(Math.Min(1, d / T), p.PeakGamma) : 0;
                    double r = Math.Min(rMax, Math.Max(Math.Max(rMin, p.K * d), peak));
                    r *= 1 + p.NoiseAmplitude * (n0 - 0.5) * 1.2;
                    r *= 0.92 + 0.16 * WorldNoise.Hash(i, j, seed + 2);
                    if (d < 0.35 * r && peak <= p.K * d) r = d / 0.35;
                    if (r < rMin * 0.8) continue;

                    double gx = f.SampleD(x + h, y) - f.SampleD(x - h, y);
                    double gy = f.SampleD(x, y + h) - f.SampleD(x, y - h);
                    double gl = Math.Sqrt(gx * gx + gy * gy);
                    double tx = gl > 0.2 ? Math.Abs(-gy / gl) : 0;
                    double pr = peak > p.K * d ? Math.Pow(Math.Min(1, d / T), p.PeakGamma) : -1;
                    // У вертикальной гряды ширина мазка лежит по горизонтали: вершина не шире своей доли.
                    double hwCap = pr < 0 ? double.PositiveInfinity
                                          : p.PeakWidthPerHalfWidth * T / Math.Max(f.AcrossX(x, y, R), 0.2);

                    list.Add(new PlacementCandidate
                    {
                        I = i, J = j, X = x, Y = y, R = r, D = d, T = T, Tx = tx, Pr = pr, HwCap = hwCap,
                        Hv = WorldNoise.Hash(i, j, seed + 3),
                        Hv2 = WorldNoise.Hash(i, j, seed + 4),
                        Pri = r * (0.85 + 0.3 * WorldNoise.Hash(i, j, seed + 5)),
                    });
                }
            return list;
        }

        /// <summary>
        /// Жадный отбор по убыванию приоритета: кандидат принят, если ни один принятый не ближе
        /// σ·(rᵢ + rⱼ) в метрике, где dy растянут на анизотропию. Соседи ищутся по плоской сетке
        /// с ячейкой 2·rMax·σ — дальше этого конфликтов не бывает, поэтому хватает окна 3×3.
        /// Итог — в порядке маляра (дальние раньше).
        /// </summary>
        public static List<PlacedMountain> Select(List<PlacementCandidate> cands, PlacementParams p)
        {
            var result = new List<PlacedMountain>();
            if (cands.Count == 0) return result;

            double R = p.R, rMin = p.RMinR * R, rMax = p.RMaxR * R, an = p.Anisotropy, sig = p.Sigma;
            // Равные приоритеты — в порядке строк сетки (j, потом i), как у устойчивой сортировки JS.
            cands.Sort((a, b) =>
            {
                int c = b.Pri.CompareTo(a.Pri);
                if (c != 0) return c;
                c = a.J.CompareTo(b.J);
                return c != 0 ? c : a.I.CompareTo(b.I);
            });

            double C = Math.Max(4, 2 * rMax * sig);
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var c in cands)
            {
                minX = Math.Min(minX, c.X); maxX = Math.Max(maxX, c.X);
                minY = Math.Min(minY, c.Y * an); maxY = Math.Max(maxY, c.Y * an);
            }
            int gx0 = (int)Math.Floor(minX / C) - 1, gy0 = (int)Math.Floor(minY / C) - 1;
            int gw = (int)Math.Floor(maxX / C) - gx0 + 2, gh = (int)Math.Floor(maxY / C) - gy0 + 2;
            var head = new int[gw * gh];
            for (int k = 0; k < head.Length; k++) head[k] = -1;
            var next = new List<int>();
            var acc = new List<PlacementCandidate>();

            foreach (var c in cands)
            {
                double X = c.X, Y = c.Y * an;
                int ci = (int)Math.Floor(X / C) - gx0, cj = (int)Math.Floor(Y / C) - gy0;
                bool ok = true;
                for (int b = -1; b <= 1 && ok; b++)
                    for (int a = -1; a <= 1 && ok; a++)
                    {
                        for (int k = head[(cj + b) * gw + ci + a]; k >= 0; k = next[k])
                        {
                            var m = acc[k];
                            double dx = m.X - X, dy = m.Y * an - Y, lim = sig * (m.R + c.R);
                            if (dx * dx + dy * dy < lim * lim) { ok = false; break; }
                        }
                    }
                if (!ok) continue;

                int slot = cj * gw + ci;
                next.Add(head[slot]);
                head[slot] = acc.Count;
                acc.Add(c);

                int tier = Math.Max(Math.Min(p.MaxTier, (int)Math.Floor(c.D / (p.TierBandR * R))),
                                    c.Pr < 0 ? 0 : Math.Min(p.MaxTier, (int)Math.Floor(c.Pr * (p.MaxTier + 0.999))));
                MountainKind kind = c.Tx > 0.75 && c.D < 2.2 * R ? MountainKind.Ridge
                                  : c.R < rMin * 1.25 ? MountainKind.Gentle
                                  : MountainKind.Single;
                result.Add(new PlacedMountain
                {
                    I = c.I, J = c.J,
                    X = (float)c.X, Y = (float)c.Y, R = (float)c.R,
                    Tier = tier, Kind = kind, VariantRoll = (float)c.Hv2,
                    HalfWidth = (float)Math.Min(c.R * (1 + 0.35 * c.Tx) * 0.95, c.HwCap),
                    Height = (float)(c.R * p.HeightPerRadius * (0.85 + 0.3 * c.Hv)),
                    BaseY = (float)(c.Y + c.R / an * 0.45),
                    Thickness = (float)c.T,
                    FromPeak = c.Pr >= 0,
                });
            }

            // Порядок маляра; при равной подошве — порядок отбора (устойчиво, как в прототипе).
            var idx = new int[result.Count];
            for (int k = 0; k < idx.Length; k++) idx[k] = k;
            Array.Sort(idx, (a, b) =>
            {
                int c = result[a].BaseY.CompareTo(result[b].BaseY);
                return c != 0 ? c : a.CompareTo(b);
            });
            var sorted = new List<PlacedMountain>(result.Count);
            foreach (int k in idx) sorted.Add(result[k]);
            return sorted;
        }
    }
}
