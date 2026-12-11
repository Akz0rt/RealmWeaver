using System;
using System.Collections.Generic;
using System.Numerics;

namespace WorldGen.Generation.Mountains
{
    /// <summary>
    /// Горы v2 на ВЕСЬ мир сразу, с пересчётом под кистью (шаг 4а, docs/mountains-v2-spec.txt,
    /// раздел про скорость). Формулы — те же, что в MountainPlacement (эталон, сверенный с
    /// прототипом); стенд проверяет, что полный пересчёт здесь даёт ровно тот же ответ.
    ///
    /// Чем отличается от MountainPlacement:
    /// 1. Маска — из растра «какая клетка карты в этой точке» (строится раз на карту) и флага
    ///    «клетка — гора». Кисть меняет только флаги, многоугольники не перебираются.
    /// 2. Под кистью — локальный пересчёт. Поле D считается в окне, которое растёт вдвое, пока
    ///    ответ в зоне не станет точным (ближайший край обязан лежать внутри окна). T — в той же
    ///    зоне; кандидаты — в зоне + 0,6R; отбор — в зоне + 2·rMax, горы снаружи входят в отбор
    ///    как уже принятые. Хвост приближений (T, каскад отбора) убирает полный пересчёт, который
    ///    слой зовёт, когда рука замерла.
    /// 3. Ноль мусора: все массивы живут в объекте и переиспользуются (счёт всегда один за раз).
    /// 4. Ответ — по тайлам: правка помечает только тайлы, где горы поменялись.
    ///
    /// Оси — как в расстановке и прототипе: y = −Z мира (см. MountainQuads).
    /// </summary>
    public sealed class MountainWorld
    {
        public const float TileSize = 64f;

        readonly PlacementParams p;
        readonly double cell = PlacementParams.RasterStep;
        readonly int smooth = (int)Math.Round(MountainSettings.MaskSmoothing / PlacementParams.RasterStep);

        // ── растр (ячейки по 2 ед., начало — целые ячейки мира) ──
        int W, H, ox, oy;
        int[] cellOf;          // растр → номер клетки карты, −1 — ничья
        int[] cellOf2;         // второй хозяин: точка ровно на вертикальном шве принадлежит обеим клеткам (как в FillPolygon)
        int[] cellRect;        // по клетке: x0, y0, x1, y1 в растре
        int cellCount;
        bool[] prevInput, prevWater;
        byte[] raw, mask;
        bool[] land;
        float[] D, T;
        float minZ, maxZ;

        // ── буферы ──
        int[] sat;
        double[] win, f, outp, z;
        int[] v;
        float[] sortKeys;
        int[] sortCells;

        // ── сетка кандидатов (мировая, шаг g) ──
        double g;
        int si0, sj0, SW, SH;
        PlacementCandidate[] cand;
        bool[] valid, acc, prevAcc;
        PlacedMountain[] placed, prevPlaced;
        int[] order;
        double[] orderKeys;
        float[] tileKeys;
        int[] tileSlots;
        int[] bucketHead, bucketNext;
        int bx0, by0, BW, BH;
        double bucketC;

        // ── тайлы ──
        int tx0, ty0, TW, TH;
        MountainQuadData[] tiles;
        bool[] tileDirty;
        readonly List<PlacedMountain> tileList = new List<PlacedMountain>();
        readonly ByPainter painterOrder = new ByPainter();

        /// <summary>Флаг «клетка — гора» по номеру клетки. Пишет главный поток перед Update.</summary>
        public bool[] Input { get; private set; }
        /// <summary>Флаг «клетка — вода» по номеру клетки. Сигнала «суша поменялась» приложение не
        /// шлёт (кисть гор сама отвоёвывает сушу у моря), поэтому смену воды движок замечает по
        /// этим флагам и обновляет снимок суши вокруг таких клеток.</summary>
        public bool[] WaterInput { get; private set; }
        /// <summary>Тайлы, поменявшиеся за последний Update.</summary>
        public readonly List<int> DirtyTiles = new List<int>();
        public bool LastWasLocal { get; private set; }
        public int MountainCount { get; private set; }
        public int TileCount => tiles == null ? 0 : tiles.Length;
        public MountainQuadData Tile(int t) => tiles[t];
        public bool Ready => mask != null;

        bool needFull = true;

        public MountainWorld(PlacementParams p)
        {
            this.p = p;
        }

        // ════════════════════════ подготовка (может выделять память: раз на карту) ═════════════

        /// <summary>
        /// Новая карта: растр клеток. worldPolygons — многоугольники клеток в осях мира (x, z),
        /// по номеру клетки; mapHeight — для глубины гор (MountainQuads.Depth).
        /// </summary>
        public void Reset(IReadOnlyList<IReadOnlyList<Vector2>> worldPolygons, float mapHeight)
        {
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            for (int c = 0; c < worldPolygons.Count; c++)
            {
                var poly = worldPolygons[c];
                if (poly == null) continue;
                for (int k = 0; k < poly.Count; k++)
                {
                    float x = poly[k].X, y = -poly[k].Y;
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                }
            }
            if (float.IsInfinity(minX)) { minX = 0; maxX = 1; minY = -mapHeight; maxY = 0; }

            int pad = Math.Max(MountainMask.PadCells, smooth + 2);
            float c2 = (float)cell;
            int ix0 = (int)Math.Floor(minX / c2) - pad, iy0 = (int)Math.Floor(minY / c2) - pad;
            int w = (int)Math.Ceiling(maxX / c2) + pad - ix0 + 1, h = (int)Math.Ceiling(maxY / c2) + pad - iy0 + 1;
            Allocate(w, h, ix0, iy0, 0f, mapHeight);

            cellCount = worldPolygons.Count;
            cellOf = new int[W * H];
            cellOf2 = new int[W * H];
            for (int k = 0; k < cellOf.Length; k++) { cellOf[k] = -1; cellOf2[k] = -1; }
            cellRect = new int[cellCount * 4];
            Input = new bool[cellCount];
            prevInput = new bool[cellCount];
            WaterInput = new bool[cellCount];
            prevWater = new bool[cellCount];
            var xs = new List<float>(16);
            var flipped = new List<Vector2>(16);
            for (int c = 0; c < cellCount; c++)
            {
                var poly = worldPolygons[c];
                cellRect[c * 4] = int.MaxValue; cellRect[c * 4 + 1] = int.MaxValue;
                cellRect[c * 4 + 2] = -1; cellRect[c * 4 + 3] = -1;
                if (poly == null || poly.Count < 3) continue;
                flipped.Clear();
                for (int k = 0; k < poly.Count; k++) flipped.Add(new Vector2(poly[k].X, -poly[k].Y));
                FillCell(flipped, c, xs);
            }
            for (int k = 0; k < land.Length; k++) land[k] = true;
            needFull = true;
        }

        /// <summary>Готовая маска (стенд: эталон прототипа). Маска — уже сглаженная и подрезанная.</summary>
        public void LoadMask(MountainMask m)
        {
            int mox = (int)Math.Round(m.Ox / m.Cell), moy = (int)Math.Round(m.Oy / m.Cell);
            Allocate(m.W, m.H, mox, moy, -(float)((moy + m.H) * cell), -(float)(moy * cell));
            cellOf = null; cellOf2 = null; Input = null;
            Array.Copy(m.Cells, mask, mask.Length);
            Array.Copy(m.Cells, raw, raw.Length);
            for (int k = 0; k < land.Length; k++) land[k] = true;
            FullFromMask();
        }

        /// <summary>Снимок суши: по точке растра один вызов. null — суша везде.</summary>
        public void SetLand(Func<Vector2, bool> worldIsLand)
        {
            if (land == null) return;
            LandIn(0, 0, W - 1, H - 1, worldIsLand);
            needFull = true;
        }

        void LandIn(int x0, int y0, int x1, int y1, Func<Vector2, bool> worldIsLand)
        {
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = (float)(ox * cell) + (x + 0.5f) * (float)cell;
                    float py = (float)(oy * cell) + (y + 0.5f) * (float)cell;
                    land[y * W + x] = worldIsLand == null || worldIsLand(new Vector2(px, -py));
                }
        }

        /// <summary>Сколько ячеек растра вокруг клетки со сменившейся водой перечитывать сушу:
        /// маска берега сглажена и заходит за край клетки.</summary>
        const int LandMargin = 6;

        void Allocate(int w, int h, int ix0, int iy0, float zLo, float zHi)
        {
            W = w; H = h; ox = ix0; oy = iy0; minZ = zLo; maxZ = zHi;
            int n = W * H;
            raw = new byte[n]; mask = new byte[n]; land = new bool[n];
            D = new float[n]; T = new float[n];
            sat = new int[(W + 1) * (H + 1)];
            win = new double[n];
            int len = Math.Max(W, H);
            f = new double[len]; outp = new double[len]; z = new double[len + 1]; v = new int[len];
            sortKeys = new float[n]; sortCells = new int[n];

            double R = p.R;
            g = p.GridStepR * R;
            double x0 = ox * cell, y0 = oy * cell, x1 = (ox + W) * cell, y1 = (oy + H) * cell;
            si0 = (int)Math.Floor(x0 / g); sj0 = (int)Math.Floor(y0 / g);
            SW = (int)Math.Floor(x1 / g) - si0 + 1; SH = (int)Math.Floor(y1 / g) - sj0 + 1;
            int ns = SW * SH;
            cand = new PlacementCandidate[ns];
            valid = new bool[ns]; acc = new bool[ns]; prevAcc = new bool[ns];
            placed = new PlacedMountain[ns]; prevPlaced = new PlacedMountain[ns];
            order = new int[ns];
            orderKeys = new double[ns];
            tileKeys = new float[ns]; tileSlots = new int[ns];
            bucketNext = new int[ns];

            bucketC = Math.Max(4, 2 * p.RMaxR * R * p.Sigma);
            double an = p.Anisotropy;
            bx0 = (int)Math.Floor(x0 / bucketC) - 2; by0 = (int)Math.Floor(Math.Min(y0 * an, y1 * an) / bucketC) - 2;
            BW = (int)Math.Floor(x1 / bucketC) - bx0 + 3; BH = (int)Math.Floor(Math.Max(y0 * an, y1 * an) / bucketC) - by0 + 3;
            bucketHead = new int[BW * BH];

            tx0 = TileX(si0); ty0 = TileY(sj0);
            TW = TileX(si0 + SW - 1) - tx0 + 1; TH = TileY(sj0 + SH - 1) - ty0 + 1;
            tiles = new MountainQuadData[TW * TH];
            for (int t = 0; t < tiles.Length; t++) tiles[t] = new MountainQuadData();
            tileDirty = new bool[tiles.Length];
            DirtyTiles.Clear();
            needFull = true;
        }

        int TileX(int i) => (int)Math.Floor((i + 0.5) * g / TileSize);
        int TileY(int j) => (int)Math.Floor((j + 0.5) * g / TileSize);

        /// <summary>Заливка клетки в растр — правило MountainMask.FillPolygon (центр ячейки,
        /// полуоткрытые рёбра), только пишется номер клетки.</summary>
        void FillCell(List<Vector2> poly, int id, List<float> xs)
        {
            float Ox = (float)(ox * cell), Oy = (float)(oy * cell), Cell = (float)cell;
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            foreach (var q in poly) { if (q.Y < lo) lo = q.Y; if (q.Y > hi) hi = q.Y; }
            int gy0 = Math.Max(0, (int)Math.Ceiling((lo - Oy) / Cell - 0.5f));
            int gy1 = Math.Min(H - 1, (int)Math.Floor((hi - Oy) / Cell - 0.5f));
            for (int gy = gy0; gy <= gy1; gy++)
            {
                float py = Oy + (gy + 0.5f) * Cell;
                xs.Clear();
                for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                {
                    Vector2 a = poly[j], b = poly[i];
                    if ((a.Y <= py) == (b.Y <= py)) continue;
                    float t = (py - a.Y) / (b.Y - a.Y);
                    xs.Add(a.X + t * (b.X - a.X));
                }
                if (xs.Count < 2) continue;
                xs.Sort();
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    int gx0 = Math.Max(0, (int)Math.Ceiling((xs[k] - Ox) / Cell - 0.5f));
                    int gx1 = Math.Min(W - 1, (int)Math.Floor((xs[k + 1] - Ox) / Cell - 0.5f));
                    for (int gx = gx0; gx <= gx1; gx++)
                    {
                        int pix = gy * W + gx;
                        if (cellOf[pix] >= 0 && cellOf[pix] != id) cellOf2[pix] = id; else cellOf[pix] = id;
                        int r = id * 4;
                        if (gx < cellRect[r]) cellRect[r] = gx;
                        if (gy < cellRect[r + 1]) cellRect[r + 1] = gy;
                        if (gx > cellRect[r + 2]) cellRect[r + 2] = gx;
                        if (gy > cellRect[r + 3]) cellRect[r + 3] = gy;
                    }
                }
            }
        }

        // ════════════════════════ пересчёт (без выделения памяти) ══════════════════════════════

        /// <summary>
        /// Пересчёт по Input. forceFull — полный (после правки суши, по отпусканию кисти). Итог —
        /// DirtyTiles и данные этих тайлов.
        /// </summary>
        public void Update(bool forceFull, Func<Vector2, bool> worldIsLand = null)
        {
            DirtyTiles.Clear();
            if (cellOf == null || Input == null) return;
            // Полный пересчёт перечитывает сушу целиком: локальные заплатки снимка (ниже) берут
            // только окрестность клетки, а сглаженный берег мог сдвинуться и чуть дальше.
            if (forceFull && worldIsLand != null) SetLand(worldIsLand);

            // Изменившиеся клетки и их рамка в растре.
            int rx0 = int.MaxValue, ry0 = int.MaxValue, rx1 = -1, ry1 = -1, changed = 0;
            for (int c = 0; c < cellCount; c++)
            {
                if (WaterInput[c] != prevWater[c])
                {
                    prevWater[c] = WaterInput[c];
                    int q = c * 4;
                    if (worldIsLand != null && cellRect[q + 2] >= 0)
                    {
                        int lx0 = Math.Max(0, cellRect[q] - LandMargin), ly0 = Math.Max(0, cellRect[q + 1] - LandMargin);
                        int lx1 = Math.Min(W - 1, cellRect[q + 2] + LandMargin), ly1 = Math.Min(H - 1, cellRect[q + 3] + LandMargin);
                        LandIn(lx0, ly0, lx1, ly1, worldIsLand);
                        changed++;
                        rx0 = Math.Min(rx0, lx0); ry0 = Math.Min(ry0, ly0);
                        rx1 = Math.Max(rx1, lx1); ry1 = Math.Max(ry1, ly1);
                    }
                }
                if (Input[c] == prevInput[c]) continue;
                prevInput[c] = Input[c];
                changed++;
                int r = c * 4;
                if (cellRect[r + 2] < 0) continue;
                for (int y = cellRect[r + 1]; y <= cellRect[r + 3]; y++)
                    for (int x = cellRect[r]; x <= cellRect[r + 2]; x++)
                    {
                        int k = y * W + x;
                        if (cellOf[k] == c || cellOf2[k] == c) raw[k] = Owned(k);
                    }
                rx0 = Math.Min(rx0, cellRect[r]); ry0 = Math.Min(ry0, cellRect[r + 1]);
                rx1 = Math.Max(rx1, cellRect[r + 2]); ry1 = Math.Max(ry1, cellRect[r + 3]);
            }

            bool full = forceFull || needFull
                     || (rx1 >= 0 && (long)(rx1 - rx0 + 1) * (ry1 - ry0 + 1) * 3 > (long)W * H);
            if (full)
            {
                if (needFull) for (int k = 0; k < raw.Length; k++) raw[k] = Owned(k);
                needFull = false;
                SmoothRect(0, 0, W - 1, H - 1, out _, out _, out _, out _);
                FullFromMask();
                return;
            }
            if (changed == 0 || rx1 < 0) { LastWasLocal = true; return; }

            // Маска: сглаживание достаёт на smooth ячеек.
            SmoothRect(Math.Max(0, rx0 - smooth), Math.Max(0, ry0 - smooth), Math.Min(W - 1, rx1 + smooth), Math.Min(H - 1, ry1 + smooth),
                       out int mx0, out int my0, out int mx1, out int my1);
            LastWasLocal = true;
            if (mx1 < 0) return;   // маска не изменилась — горы тоже

            LocalDistance(mx0, my0, mx1, my1, out _, out _, out _, out _, out int zx0, out int zy0, out int zx1, out int zy1);
            if (zx1 < 0) return;
            // T — в рамке изменившейся D с запасом в потолок: подъём от соседних ячеек.
            int tm = CapCells();
            tChanged0 = zx0; tChanged1 = zy0; tChanged2 = zx1; tChanged3 = zy1;   // рамка изменений: D, потом T
            ThicknessIn(Math.Max(0, zx0 - tm), Math.Max(0, zy0 - tm), Math.Min(W - 1, zx1 + tm), Math.Min(H - 1, zy1 + tm));
            zx0 = tChanged0; zy0 = tChanged1; zx1 = tChanged2; zy1 = tChanged3;

            // Кандидаты: в зоне + окно AcrossX (0,6R) + билинейка.
            double e = 0.6 * p.R + 2 * cell;
            double wx0 = (ox + zx0) * cell - e, wx1 = (ox + zx1 + 1) * cell + e;
            double wy0 = (oy + zy0) * cell - e, wy1 = (oy + zy1 + 1) * cell + e;
            SlotRange(wx0, wy0, wx1, wy1, out int ci0, out int cj0, out int ci1, out int cj1);
            for (int j = cj0; j <= cj1; j++)
                for (int i = ci0; i <= ci1; i++) EvalSlot(i, j);

            // Отбор: + 2·rMax; горы снаружи — уже принятые.
            double sm = 2 * p.RMaxR * p.R;
            SlotRange(wx0 - sm, wy0 - sm, wx1 + sm, wy1 + sm, out int si, out int sj, out int ei, out int ej);
            SelectIn(si, sj, ei, ej);
            Publish(si, sj, ei, ej);
        }

        byte Owned(int k)
            => (byte)((cellOf[k] >= 0 && Input[cellOf[k]]) || (cellOf2[k] >= 0 && Input[cellOf2[k]]) ? 1 : 0);

        void FullFromMask()
        {
            LastWasLocal = false;
            Distance(0, 0, W - 1, H - 1);
            for (int k = 0; k < D.Length; k++) D[k] = (float)Math.Sqrt(win[k]) * (float)cell;
            ThicknessIn(0, 0, W - 1, H - 1);
            for (int j = sj0; j < sj0 + SH; j++)
                for (int i = si0; i < si0 + SW; i++) EvalSlot(i, j);
            SelectIn(si0, sj0, si0 + SW - 1, sj0 + SH - 1);
            Publish(si0, sj0, si0 + SW - 1, sj0 + SH - 1);
        }

        void SlotRange(double x0, double y0, double x1, double y1, out int i0, out int j0, out int i1, out int j1)
        {
            i0 = Math.Max(si0, (int)Math.Floor(x0 / g) - 1);
            j0 = Math.Max(sj0, (int)Math.Floor(y0 / g) - 1);
            i1 = Math.Min(si0 + SW - 1, (int)Math.Floor(x1 / g) + 1);
            j1 = Math.Min(sj0 + SH - 1, (int)Math.Floor(y1 / g) + 1);
        }

        // ── маска ──

        /// <summary>Сглаживание (MountainMask.Smooth) и подрезка по суше (ClipToLand) для ячеек
        /// рамки; рамка изменившихся ячеек маски — наружу (mx1 &lt; 0 — ничего).</summary>
        void SmoothRect(int x0, int y0, int x1, int y1, out int mx0, out int my0, out int mx1, out int my1)
        {
            mx0 = my0 = int.MaxValue; mx1 = my1 = -1;
            int s = smooth;
            int ax0 = Math.Max(0, x0 - s), ay0 = Math.Max(0, y0 - s), ax1 = Math.Min(W - 1, x1 + s), ay1 = Math.Min(H - 1, y1 + s);
            int aw = ax1 - ax0 + 1, ah = ay1 - ay0 + 1, sw = aw + 1;
            for (int k = 0; k < sw; k++) sat[k] = 0;
            for (int y = 0; y < ah; y++)
            {
                sat[(y + 1) * sw] = 0;
                for (int x = 0; x < aw; x++)
                    sat[(y + 1) * sw + x + 1] = raw[(ay0 + y) * W + ax0 + x]
                        + sat[y * sw + x + 1] + sat[(y + 1) * sw + x] - sat[y * sw + x];
            }
            for (int y = y0; y <= y1; y++)
            {
                int wy0 = Math.Max(0, y - s), wy1 = Math.Min(H - 1, y + s);
                for (int x = x0; x <= x1; x++)
                {
                    int wx0 = Math.Max(0, x - s), wx1 = Math.Min(W - 1, x + s);
                    int filled = sat[(wy1 - ay0 + 1) * sw + wx1 - ax0 + 1] - sat[(wy0 - ay0) * sw + wx1 - ax0 + 1]
                               - sat[(wy1 - ay0 + 1) * sw + wx0 - ax0] + sat[(wy0 - ay0) * sw + wx0 - ax0];
                    int total = (wy1 - wy0 + 1) * (wx1 - wx0 + 1);
                    int k = y * W + x;
                    byte m = (byte)(filled * 2 > total && land[k] ? 1 : 0);
                    if (m == mask[k]) continue;
                    mask[k] = m;
                    if (x < mx0) mx0 = x; if (y < my0) my0 = y; if (x > mx1) mx1 = x; if (y > my1) my1 = y;
                }
            }
        }

        // ── поле D ──

        /// <summary>
        /// Глубина, начиная с которой гора от D уже не зависит: радиус упёрся в rMax (K·d ≥ rMax),
        /// «пол» вершин не главный (пик ≤ rPk ≤ K·d), слой массы — максимальный. Плюс две ячейки
        /// на билинейку. Локальному пересчёту D нужна точной только до неё — отсюда окно.
        /// </summary>
        int CapCells()
        {
            double R = p.R;
            double cap = Math.Max(Math.Max(p.RMaxR * R, p.PeakFloorR * R) / p.K, p.TierBandR * R * p.MaxTier);
            return (int)Math.Ceiling(cap / cell) + 2;
        }

        /// <summary>
        /// D в зоне = изменившаяся маска + «потолок». Окно = зона + «потолок»: у ячейки зоны
        /// ближайший край ближе потолка лежит в окне, поэтому D до потолка — точная. Глубже
        /// потолка гора от D не зависит (кроме направления склона и T — их добирает полный
        /// пересчёт): там прежняя D остаётся, если и она за потолком. Наружу — рамка ячеек, где
        /// D до потолка изменилась (cx1 &lt; 0 — нигде).
        /// </summary>
        void LocalDistance(int mx0, int my0, int mx1, int my1, out int zx0, out int zy0, out int zx1, out int zy1,
                           out int cx0, out int cy0, out int cx1, out int cy1)
        {
            int m = CapCells();
            zx0 = Math.Max(0, mx0 - m); zy0 = Math.Max(0, my0 - m);
            zx1 = Math.Min(W - 1, mx1 + m); zy1 = Math.Min(H - 1, my1 + m);
            int wx0 = Math.Max(0, zx0 - m), wy0 = Math.Max(0, zy0 - m);
            int wx1 = Math.Min(W - 1, zx1 + m), wy1 = Math.Min(H - 1, zy1 + m);
            Distance(wx0, wy0, wx1, wy1);
            int ww = wx1 - wx0 + 1;
            float capD = (float)(m * cell);
            cx0 = cy0 = int.MaxValue; cx1 = cy1 = -1;
            for (int y = zy0; y <= zy1; y++)
                for (int x = zx0; x <= zx1; x++)
                {
                    int k = y * W + x;
                    float now = (float)Math.Sqrt(win[(y - wy0) * ww + x - wx0]) * (float)cell, was = D[k];
                    if (now >= capD && was >= capD) continue;      // глубже потолка — без разницы
                    if (now == was) continue;
                    D[k] = now;
                    if (x < cx0) cx0 = x; if (y < cy0) cy0 = y; if (x > cx1) cx1 = x; if (y > cy1) cy1 = y;
                }
        }

        const double Inf = 1e20;

        /// <summary>Квадрат расстояния до ближайшей пустой ячейки окна (в ячейках) — в win,
        /// построчно по окну. Арифметика DistanceField.Build один в один.</summary>
        void Distance(int x0, int y0, int x1, int y1)
        {
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) win[y * w + x] = mask[(y0 + y) * W + x0 + x] != 0 ? Inf : 0.0;
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++) f[y] = win[y * w + x];
                Transform1D(h);
                for (int y = 0; y < h; y++) win[y * w + x] = outp[y];
            }
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++) f[x] = win[y * w + x];
                Transform1D(w);
                for (int x = 0; x < w; x++) win[y * w + x] = outp[x];
            }
        }

        void Transform1D(int len)
        {
            int k = 0;
            v[0] = 0; z[0] = -Inf; z[1] = Inf;
            for (int q = 1; q < len; q++)
            {
                double s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                while (s <= z[k])
                {
                    k--;
                    s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                }
                k++; v[k] = q; z[k] = s; z[k + 1] = Inf;
            }
            k = 0;
            for (int q = 0; q < len; q++)
            {
                while (z[k + 1] < q) k++;
                double dx = q - v[k];
                outp[q] = dx * dx + f[v[k]];
            }
        }

        // ── поле T ──

        static readonly int[] NeighbourX = { -1, 1, 0, 0, -1, 1, -1, 1 };
        static readonly int[] NeighbourY = { 0, 0, -1, 1, -1, -1, 1, 1 };

        /// <summary>T в рамке — правило MountainPlacement.BuildField; соседи за рамкой берут
        /// прежнее T (приближение, его снимает полный пересчёт).</summary>
        void ThicknessIn(int x0, int y0, int x1, int y1)
        {
            int count = 0;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int k = y * W + x;
                    if (D[k] > 0) { sortKeys[count] = -D[k]; sortCells[count] = k; count++; }
                    else if (T[k] != 0)
                    {
                        T[k] = 0;
                        if (x < tChanged0) tChanged0 = x; if (y < tChanged1) tChanged1 = y;
                        if (x > tChanged2) tChanged2 = x; if (y > tChanged3) tChanged3 = y;
                    }
                }
            Array.Sort(sortKeys, sortCells, 0, count);
            for (int n = 0; n < count; n++)
            {
                int c = sortCells[n];
                int cx = c % W, cy = c / W;
                int best = -1;
                float bd = D[c];
                for (int k = 0; k < 8; k++)
                {
                    int x = cx + NeighbourX[k], y = cy + NeighbourY[k];
                    if (x < 0 || y < 0 || x >= W || y >= H) continue;
                    int q = y * W + x;
                    if (D[q] > bd) { bd = D[q]; best = q; }
                }
                float t = best < 0 ? D[c] : T[best];
                if (t == T[c]) continue;
                T[c] = t;
                if (cx < tChanged0) tChanged0 = cx; if (cy < tChanged1) tChanged1 = cy;
                if (cx > tChanged2) tChanged2 = cx; if (cy > tChanged3) tChanged3 = cy;
            }
        }

        int tChanged0, tChanged1, tChanged2, tChanged3;

        // ── выборки поля (PlacementField один в один) ──

        static double JsRound(double v) => Math.Floor(v + 0.5);

        double SampleD(double x, double y)
        {
            double vx = x / cell - 0.5, vy = y / cell - 0.5;
            double fx = Math.Floor(vx), fy = Math.Floor(vy);
            int i = (int)fx - ox, j = (int)fy - oy;
            if (i < 0 || j < 0 || i >= W - 1 || j >= H - 1) return 0;
            double tx = vx - fx, ty = vy - fy;
            double a = D[j * W + i], b = D[j * W + i + 1], c = D[(j + 1) * W + i], d = D[(j + 1) * W + i + 1];
            if (a == 0 || b == 0 || c == 0 || d == 0)
            {
                int ri = (int)JsRound(vx) - ox, rj = (int)JsRound(vy) - oy;
                return D[rj * W + ri];
            }
            return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty;
        }

        double Thickness(double x, double y)
        {
            int i = Math.Min(W - 1, Math.Max(0, (int)JsRound(x / cell - 0.5) - ox));
            int j = Math.Min(H - 1, Math.Max(0, (int)JsRound(y / cell - 0.5) - oy));
            return Math.Max(T[j * W + i], SampleD(x, y));
        }

        double AcrossX(double x, double y, double r)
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

        // ── кандидаты (MountainPlacement.Candidates один в один) ──

        void EvalSlot(int i, int j)
        {
            int slot = (j - sj0) * SW + (i - si0);
            valid[slot] = false;
            double R = p.R, rMin = p.RMinR * R, rMax = p.RMaxR * R, h = cell, rPk = p.PeakFloorR * R;
            int seed = p.WorldSeed;

            double x = (i + 0.5 + (WorldNoise.Hash(i, j, seed) - 0.5) * 0.9) * g;
            double y = (j + 0.5 + (WorldNoise.Hash(i, j, seed + 1) - 0.5) * 0.9) * g;
            double d = SampleD(x, y);
            if (d <= 0.5) return;

            double n0 = WorldNoise.PeakNoise(x, y, p);
            double gapW = d > 2 * R ? 1 : p.GapWeightThinRidge;
            if (n0 < p.GapThreshold * gapW) return;

            double Tk = rPk > 0 ? Thickness(x, y) : d;
            double peak = rPk > 0 ? rPk * Math.Pow(Math.Min(1, d / Tk), p.PeakGamma) : 0;
            double r = Math.Min(rMax, Math.Max(Math.Max(rMin, p.K * d), peak));
            r *= 1 + p.NoiseAmplitude * (n0 - 0.5) * 1.2;
            r *= 0.92 + 0.16 * WorldNoise.Hash(i, j, seed + 2);
            if (d < 0.35 * r && peak <= p.K * d) r = d / 0.35;
            if (r < rMin * 0.8) return;

            double gx = SampleD(x + h, y) - SampleD(x - h, y);
            double gy = SampleD(x, y + h) - SampleD(x, y - h);
            double gl = Math.Sqrt(gx * gx + gy * gy);
            double tx = gl > 0.2 ? Math.Abs(-gy / gl) : 0;
            double pr = peak > p.K * d ? Math.Pow(Math.Min(1, d / Tk), p.PeakGamma) : -1;
            double hwCap = pr < 0 ? double.PositiveInfinity
                                  : p.PeakWidthPerHalfWidth * Tk / Math.Max(AcrossX(x, y, R), 0.2);

            valid[slot] = true;
            cand[slot] = new PlacementCandidate
            {
                I = i, J = j, X = x, Y = y, R = r, D = d, T = Tk, Tx = tx, Pr = pr, HwCap = hwCap,
                Hv = WorldNoise.Hash(i, j, seed + 3),
                Hv2 = WorldNoise.Hash(i, j, seed + 4),
                Pri = r * (0.85 + 0.3 * WorldNoise.Hash(i, j, seed + 5)),
            };
        }

        // ── отбор (MountainPlacement.Select: та же сетка вёдер 3×3 и тот же порядок) ──

        int BucketOf(double x, double y)
        {
            int bx = (int)Math.Floor(x / bucketC) - bx0, by = (int)Math.Floor(y * p.Anisotropy / bucketC) - by0;
            return by * BW + bx;
        }

        void SelectIn(int i0, int j0, int i1, int j1)
        {
            // Горы в зоне решаются заново; снаружи — остаются и мешают как принятые.
            int n = 0;
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    int slot = (j - sj0) * SW + (i - si0);
                    acc[slot] = false;
                    if (valid[slot]) { orderKeys[n] = -cand[slot].Pri; order[n++] = slot; }
                }
            for (int k = 0; k < bucketHead.Length; k++) bucketHead[k] = -1;
            for (int slot = 0; slot < acc.Length; slot++)
            {
                if (!acc[slot]) continue;
                int b = BucketOf(cand[slot].X, cand[slot].Y);
                bucketNext[slot] = bucketHead[b]; bucketHead[b] = slot;
            }
            // Сортировка по массиву ключей, а не с компаратором: тот на каждый вызов заводит
            // делегат, то есть мусор под кистью. Равные приоритеты на деле не встречаются (это
            // произведение двух хэшей), а стенд сверяет полный пересчёт с эталоном до горы.
            Array.Sort(orderKeys, order, 0, n);

            double R = p.R, rMin = p.RMinR * R, an = p.Anisotropy, sig = p.Sigma;
            for (int q = 0; q < n; q++)
            {
                int slot = order[q];
                var c = cand[slot];
                double X = c.X, Y = c.Y * an;
                int bx = (int)Math.Floor(X / bucketC) - bx0, by = (int)Math.Floor(Y / bucketC) - by0;
                bool ok = true;
                for (int b = -1; b <= 1 && ok; b++)
                    for (int a = -1; a <= 1 && ok; a++)
                        for (int k = bucketHead[(by + b) * BW + bx + a]; k >= 0; k = bucketNext[k])
                        {
                            var m = cand[k];
                            double dx = m.X - X, dy = m.Y * an - Y, lim = sig * (m.R + c.R);
                            if (dx * dx + dy * dy < lim * lim) { ok = false; break; }
                        }
                if (!ok) continue;

                int bs = by * BW + bx;
                bucketNext[slot] = bucketHead[bs]; bucketHead[bs] = slot;
                acc[slot] = true;
                int tier = Math.Max(Math.Min(p.MaxTier, (int)Math.Floor(c.D / (p.TierBandR * R))),
                                    c.Pr < 0 ? 0 : Math.Min(p.MaxTier, (int)Math.Floor(c.Pr * (p.MaxTier + 0.999))));
                MountainKind kind = c.Tx > 0.75 && c.D < 2.2 * R ? MountainKind.Ridge
                                  : c.R < rMin * 1.25 ? MountainKind.Gentle
                                  : MountainKind.Single;
                placed[slot] = new PlacedMountain
                {
                    I = c.I, J = c.J,
                    X = (float)c.X, Y = (float)c.Y, R = (float)c.R,
                    Tier = tier, Kind = kind, VariantRoll = (float)c.Hv2,
                    HalfWidth = (float)Math.Min(c.R * (1 + 0.35 * c.Tx) * 0.95, c.HwCap),
                    Height = (float)(c.R * p.HeightPerRadius * (0.85 + 0.3 * c.Hv)),
                    BaseY = (float)(c.Y + c.R / an * 0.45),
                    Thickness = (float)c.T,
                    FromPeak = c.Pr >= 0,
                };
            }
        }

        // ── итог: что поменялось → тайлы ──

        static bool Same(in PlacedMountain a, in PlacedMountain b)
            => a.X == b.X && a.Y == b.Y && a.R == b.R && a.Tier == b.Tier && a.Kind == b.Kind
            && a.VariantRoll == b.VariantRoll && a.HalfWidth == b.HalfWidth && a.Height == b.Height;

        void Publish(int i0, int j0, int i1, int j1)
        {
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    int slot = (j - sj0) * SW + (i - si0);
                    bool was = prevAcc[slot], now = acc[slot];
                    if (was == now && (!now || Same(placed[slot], prevPlaced[slot]))) continue;
                    prevAcc[slot] = now; prevPlaced[slot] = placed[slot];
                    int t = (TileY(j) - ty0) * TW + TileX(i) - tx0;
                    if (!tileDirty[t]) { tileDirty[t] = true; DirtyTiles.Add(t); }
                }

            int total = 0;
            for (int slot = 0; slot < acc.Length; slot++) if (acc[slot]) total++;
            MountainCount = total;

            foreach (int t in DirtyTiles) { tileDirty[t] = false; BuildTile(t); }
        }

        sealed class ByPainter : IComparer<PlacedMountain>
        {
            public int Compare(PlacedMountain a, PlacedMountain b)
            {
                int c = a.BaseY.CompareTo(b.BaseY);
                if (c != 0) return c;
                c = a.J.CompareTo(b.J);
                return c != 0 ? c : a.I.CompareTo(b.I);
            }
        }

        void BuildTile(int t)
        {
            int tx = t % TW + tx0, ty = t / TW + ty0;
            int i0 = Math.Max(si0, (int)Math.Floor(tx * TileSize / g) - 1), i1 = Math.Min(si0 + SW - 1, (int)Math.Ceiling((tx + 1) * TileSize / g) + 1);
            int j0 = Math.Max(sj0, (int)Math.Floor(ty * TileSize / g) - 1), j1 = Math.Min(sj0 + SH - 1, (int)Math.Ceiling((ty + 1) * TileSize / g) + 1);
            int n = 0;
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    int slot = (j - sj0) * SW + (i - si0);
                    if (acc[slot] && TileX(i) == tx && TileY(j) == ty) { tileKeys[n] = placed[slot].BaseY; tileSlots[n++] = slot; }
                }
            // Порядок маляра внутри тайла (дальние раньше); глубину всё равно держит буфер глубины.
            Array.Sort(tileKeys, tileSlots, 0, n);
            tileList.Clear();
            for (int k = 0; k < n; k++) tileList.Add(placed[tileSlots[k]]);
            MountainQuads.Build(tileList, minZ, maxZ, tiles[t]);
        }

        // ════════════════════════ для стенда ═══════════════════════════════════════════════════

        /// <summary>Все горы в порядке маляра (выделяет память — только для стенда).</summary>
        public List<PlacedMountain> Snapshot()
        {
            var list = new List<PlacedMountain>();
            for (int slot = 0; slot < acc.Length; slot++) if (acc[slot]) list.Add(placed[slot]);
            list.Sort(painterOrder);
            return list;
        }

        /// <summary>Маска мира (для сверки с маской из многоугольников).</summary>
        public byte MaskAt(int worldCellX, int worldCellY)
        {
            int x = worldCellX - ox, y = worldCellY - oy;
            return x < 0 || y < 0 || x >= W || y >= H ? (byte)0 : mask[y * W + x];
        }

        /// <summary>Тайл горы (I, J) — для проверки «мазок трогает только соседние тайлы».</summary>
        public int TileOfSlot(int i, int j) => (TileY(j) - ty0) * TW + TileX(i) - tx0;
    }
}
