using System;

namespace WorldGen.Generation.Forests
{
    /// <summary>Дерево над пологом. Оси — как в прототипе леса: x мира, y = mapHeight − z (начало
    /// в верхнем левом углу карты, y растёт на юг). Именно в этих осях бросаются хэши, поэтому
    /// расстановка совпадает с прототипом дерево в дерево.</summary>
    public struct ForestTree
    {
        /// <summary>Номер кандидата i·10000 + j, как в прототипе.</summary>
        public int Id;
        /// <summary>Место — double, как в прототипе: отбор сравнивает расстояния до бита.</summary>
        public double X, Y;
        public ForestKind Kind;
        /// <summary>Высота и ширина дерева, единиц мира.</summary>
        public float H, W;
        /// <summary>Бросок высоты: от него и разброс высоты, и зеркало (&gt; 0,5 — зеркально).</summary>
        public float Hv;
    }

    /// <summary>
    /// Деревья над пологом (docs/forest-mountains-spec.md, «Верхушки деревьев»; прототип —
    /// placeTrees). Считается ЦЕЛИКОМ при каждом пересчёте леса: кандидатов на карту — пара
    /// тысяч, это доли миллисекунды, зато ответ точный (жадный отбор по приоритету — дело
    /// глобальное, и рамка под кистью дала бы каскад у своего края).
    ///
    /// Ноль мусора после Reset: кандидаты, ключи сортировки и вёдра заведены раз на карту.
    ///
    /// Чем отличается от прототипа: D леса здесь зажат в ForestWorld.DCap (64 ед.) — на этом стоит
    /// точный пересчёт под кистью. Глубже 64 ед. от опушки вероятность дерева от D почти не зависит
    /// (exp(−64/12) ≈ 0,005), но может отличаться от прототипа на эти доли.
    /// Граница леса на горах: дерево не встаёт, где Dm глубже treeLine(x, y) − 0,25·TreeLine
    /// (верхушки не торчат у самой границы, где полог уже редеет).
    /// На стенде этот запас почти не виден: у границы лес кончается, и дерево там и так отсекает
    /// отступ от опушки (4,7 &gt; 1,9). Держим его ради точного совпадения с прототипом.
    /// </summary>
    public sealed class ForestTrees
    {
        readonly ForestParams p;
        readonly double gT, minD, an = 1.6;

        float mapW, mapH;
        int ni, nj;
        ForestTree[] cand;
        long[] keys;
        int[] order;
        int count;

        // Вёдра жадного отбора: ячейка minSpacing по (x, y).
        int bw, bh;
        int[] head, next;

        ForestTree[] trees;
        public int Count { get; private set; }
        public ForestTree this[int i] => trees[i];

        public ForestTrees(ForestParams p)
        {
            this.p = p;
            minD = p.TreeMinSpacing;
            gT = Math.Max(3, minD * p.TreeCandidateStep);
        }

        public void Reset(float mapWidth, float mapHeight)
        {
            mapW = mapWidth; mapH = mapHeight;
            ni = (int)Math.Ceiling(mapW / gT); nj = (int)Math.Ceiling(mapH / gT);
            int n = ni * nj;
            cand = new ForestTree[n];
            keys = new long[n];
            order = new int[n];
            trees = new ForestTree[n];
            bw = (int)Math.Floor(mapW / minD) + 3; bh = (int)Math.Floor(mapH / minD) + 3;
            head = new int[bw * bh];
            next = new int[n];
            Count = 0;
            // Новая карта: прежние деревья ещё нарисованы. Следующий Place обязан сказать «поменялось»,
            // даже если на новой карте деревьев нет (0 = 0) — иначе слой оставит деревья прошлой карты
            // («деревья в море» на крупных «Островах», где лесу не хватает места под деревья).
            resetPending = true;
        }

        bool resetPending;

        /// <summary>Хэш леса из прототипа (hash, не hashM гор): до бита, деление на 2³²−1.</summary>
        public static double Hash(int i, int j, int s) => HashU(i, j, s) / 4294967295.0;

        static uint HashU(int i, int j, int s)
        {
            unchecked
            {
                uint x = (uint)i * 374761393u + (uint)j * 668265263u + (uint)s * 1274126177u;
                x = (x ^ (x >> 13)) * 1274126177u;
                x ^= x >> 16;
                x *= 2246822519u;
                x ^= x >> 13;
                return x;
            }
        }

        /// <summary>Расстановка по полям леса. Возвращает, поменялся ли набор деревьев.</summary>
        public bool Place(ForestWorld w)
        {
            if (cand == null) return false;
            int seed = p.WorldSeed;
            double cw = p.CrownSize, inset = p.EdgeInset;
            count = 0;
            for (int j = 0; j < nj; j++)
                for (int i = 0; i < ni; i++)
                {
                    double x = (i + 0.5 + (Hash(i, j, seed + 21) - 0.5) * 0.9) * gT;
                    double y = (j + 0.5 + (Hash(i, j, seed + 22) - 0.5) * 0.9) * gT;
                    int pt = Point(w, x, y);
                    int t = pt < 0 ? 0 : w.Forest[pt];
                    if (t == 0) continue;
                    if (Sample(w, w.Dm, x, y) > ForestWorld.TreeLine(p, x, y) - 0.25 * p.TreeLine) continue;
                    // Переход биомов: деревья перемешиваются так же, как кроны.
                    int ob = w.Blend[pt] & 7;
                    if (ob != 0 && Hash(i, j, seed + 26) < w.BlendM[pt]) t = ob;
                    double d = Sample(w, w.D, x, y);
                    if (d < inset + cw * 0.8) continue;
                    double gx = Sample(w, w.D, x + 2, y) - Sample(w, w.D, x - 2, y);
                    double gy = Sample(w, w.D, x, y + 2) - Sample(w, w.D, x, y - 2);
                    double gl = Math.Sqrt(gx * gx + gy * gy);
                    double edge = Math.Exp(-d / (3 * cw)) * (gl > 0.05 ? Math.Max(0.15, gy / gl) : 0.15);
                    var look = p.Look((ForestKind)t);
                    double den = look != null ? look.TreeDensity : 1;
                    double pr = p.TreeDensity * den * ((1 - p.TreeTopEdgeVsWhole) * (0.15 + 2.4 * edge) + p.TreeTopEdgeVsWhole * 0.5);
                    if (Hash(i, j, seed + 23) >= pr) continue;
                    double hv = Hash(i, j, seed + 25);
                    cand[count] = new ForestTree { Id = i * 10000 + j, X = x, Y = y, Kind = (ForestKind)t, Hv = (float)hv };
                    // Приоритет по убыванию, при равенстве — порядок обхода (сортировка в JS
                    // устойчива): ключ = (2³²−1 − хэш) в старших битах, номер — в младших.
                    keys[count] = ((long)(uint.MaxValue - HashU(i, j, seed + 24)) << 24) | (long)count;
                    order[count] = count;
                    count++;
                }
            Array.Sort(keys, order, 0, count);

            // Жадный отбор: не ближе minSpacing (по вертикали — с поправкой на наклон взгляда).
            for (int k = 0; k < head.Length; k++) head[k] = -1;
            int placed = 0;
            bool changed = false;
            double hc = Math.Max(p.CanopyHeight, 1.5);
            for (int k = 0; k < count; k++)
            {
                var c = cand[order[k]];
                int ci = (int)Math.Floor(c.X / minD) + 1, cj = (int)Math.Floor(c.Y / minD) + 1;
                bool ok = true;
                for (int b = -1; b <= 1 && ok; b++)
                    for (int a = -1; a <= 1 && ok; a++)
                    {
                        int bx = ci + a, by = cj + b;
                        if (bx < 0 || by < 0 || bx >= bw || by >= bh) continue;
                        for (int m = head[by * bw + bx]; m >= 0; m = next[m])
                        {
                            double dx = trees[m].X - c.X, dy = (trees[m].Y - c.Y) * an;
                            if (dx * dx + dy * dy < minD * minD) { ok = false; break; }
                        }
                    }
                if (!ok) continue;
                double hgt = hc * p.TreeHeightPerCanopy * (p.TreeHeightJitterMin + (p.TreeHeightJitterMax - p.TreeHeightJitterMin) * c.Hv);
                var lk = p.Look(c.Kind);
                double ratio = lk == null ? 0.45 : lk.Tree == TreeShape.Fir ? 0.3 : lk.Tree == TreeShape.Round ? 0.36 : 0.45;
                c.H = (float)hgt; c.W = (float)(hgt * ratio);
                if (placed >= Count || trees[placed].Id != c.Id || trees[placed].Kind != c.Kind) changed = true;
                trees[placed] = c;
                int cell = cj * bw + ci;
                next[placed] = head[cell]; head[cell] = placed;
                placed++;
            }
            if (placed != Count || resetPending) changed = true;
            resetPending = false;
            Count = placed;
            return changed;
        }

        /// <summary>Точка растра леса под (x, y) — y в осях прототипа; −1 — вне растра.</summary>
        int Point(ForestWorld w, double x, double y)
        {
            int i = (int)Math.Floor(x / w.Cell) - w.Ox;
            int j = (int)Math.Floor((y - mapH) / w.Cell) - w.Oy;
            if (i < 0 || j < 0 || i >= w.W || j >= w.H) return -1;
            return j * w.W + i;
        }

        /// <summary>Билинейная выборка поля (D леса, Dm) — sampleF прототипа: узлы в центрах ячеек,
        /// вне растра — 0.</summary>
        double Sample(ForestWorld w, float[] D, double x, double y)
        {
            double fx = x / w.Cell - 0.5 - w.Ox, fy = (y - mapH) / w.Cell - 0.5 - w.Oy;
            int i = (int)Math.Floor(fx), j = (int)Math.Floor(fy);
            if (i < 0 || j < 0 || i >= w.W - 1 || j >= w.H - 1) return 0;
            double tx = fx - i, ty = fy - j;
            double a = D[j * w.W + i], b = D[j * w.W + i + 1], c = D[(j + 1) * w.W + i], e = D[(j + 1) * w.W + i + 1];
            return (a + (b - a) * tx) * (1 - ty) + (c + (e - c) * tx) * ty;
        }
    }
}
