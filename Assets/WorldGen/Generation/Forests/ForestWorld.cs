using System;
using System.Numerics;
using WorldGen.Generation.Mountains;

namespace WorldGen.Generation.Forests
{
    /// <summary>
    /// Поля леса на весь мир и текстура карты для шейдера полога (docs/forest-mountains-spec.md,
    /// «Данные»; прототип — computeFields и packTex). Геометрия леса на CPU не строится: всё, что
    /// видно, рисует шейдер по этой текстуре.
    ///
    /// Растр — общий с горами (CellRaster): шаг 2, сетка от начала мира, y = −Z мира.
    ///
    /// Поля (все в единицах мира):
    /// • вода — из сглаженной маски берега (та же проба суши, что у гор);
    /// • Dw — до воды; лес не растёт ближе ShoreMargin;
    /// • маска гор — как у слоя гор (MountainWorld): клетка-гора, сглаживание большинством в окне
    ///   MaskSmoothing, подрезка по суше; Dm — вглубь гор, с потолком DmCap;
    /// • маска леса — тип клетки (из биома, ForestBiomes) &gt; 0, не вода, Dw ≥ ShoreMargin и
    ///   Dm &lt; treeLine(x, y) — рваная граница леса на склонах (шаг 5);
    /// • D — до края леса, насыщается на DCap (в текстуре D·4 упирается в 255 на 63,75);
    /// • переход биомов — ближайший чужой тип ob и доля m = 0,5·(1 − d/ширина) в полосе ширины.
    ///
    /// ПОЧЕМУ ПЕРЕСЧЁТ ПОД КИСТЬЮ ЗДЕСЬ ТОЧНЫЙ, а у гор — приближённый. Каждое поле нужно лишь до
    /// своего потолка: D — до насыщения текстуры, Dw — до ShoreMargin, расстояние до чужого типа — до
    /// ширины перехода. Поле с потолком меняется только ближе потолка к правке, а считается точно в
    /// окне «зона ⊕ потолок» (см. DistanceField.SquaredInWindow). Поэтому локальный счёт даёт ровно
    /// тот же ответ, что полный, — стенд это и проверяет. У гор глубина нужна без потолка, отсюда их
    /// «тихая замена» после мазка; лесу она не нужна.
    ///
    /// Ноль мусора после Reset: все массивы живут в объекте, счёт всегда один за раз.
    /// </summary>
    public sealed class ForestWorld
    {
        /// <summary>Номера типов леса — 1…5 (см. ForestKind); 0 — нет леса.</summary>
        public const int KindSlots = 6;

        /// <summary>Потолок D, единиц: в текстуре G = D·4 упирается в 255 на 63,75.</summary>
        public const float DCap = 64f;

        /// <summary>Потолок Dm, единиц. Граница леса — не глубже TreeLine + 0,8·Raggedness (12,2), а
        /// деревья берут Dm билинейно: при потолке 18 ячейка с зажатым углом имеет все углы глубже
        /// 18 − 2√2 &gt; 12,2, так что сравнения с границей потолок не трогает.</summary>
        public const float DmCap = 18f;

        /// <summary>Тайл рисования полога, в ячейках растра (64 ед.).</summary>
        public const int TileCells = 32;

        /// <summary>Как далеко от пикселя шейдер полога ищет лес, в ячейках растра: верх полога
        /// смотрит на высоту полога южнее, кроны выходят за край на свой радиус, тень на земле — на
        /// 1,5 севернее. Тайл рисуется, если лес есть в нём самом или ближе этого.</summary>
        int tileReach;

        /// <summary>Сколько ячеек растра вокруг клетки со сменившейся водой перечитывать сушу: маска
        /// берега сглажена и заходит за край клетки (то же число, что у гор).</summary>
        const int LandMargin = 6;

        readonly ForestParams p;
        readonly float shore, blendWidth, dwCap;
        readonly int capW, capD, capB, capM;
        readonly int smooth = (int)Math.Round(MountainSettings.MaskSmoothing / PlacementParams.RasterStep);
        float mapH;

        CellRaster raster;
        int[] cellOf, cellOf2, cellRect;
        int cellCount;
        byte[] prevKind;
        bool[] prevWater, prevMountain;
        byte[] mRaw, mMask;
        float[] dm, tl;
        int[] sat;
        bool needFull = true;

        bool[] land;
        byte[] kindPt, water, forest, blend, inside;
        float[] blendM;                     // доля перехода без округления: по ней бросает деревья
        float[] dw, d;
        readonly float[][] dt = new float[KindSlots][];
        DistanceField.Scratch scratch;

        /// <summary>Тип леса клетки по номеру клетки (ForestKind). Пишет главный поток перед Update.</summary>
        public byte[] KindInput { get; private set; }
        /// <summary>Флаг «клетка — вода» по номеру клетки: по его смене движок перечитывает сушу
        /// вокруг клетки (сигнала «суша поменялась» приложение не шлёт).</summary>
        public bool[] WaterInput { get; private set; }
        /// <summary>Флаг «клетка — гора» по номеру клетки (то же правило, что у слоя гор).</summary>
        public bool[] MountainInput { get; private set; }

        public int W { get; private set; }
        public int H { get; private set; }
        /// <summary>Начало растра в ячейках мира: текстура (x, y) — точка мира
        /// ((Ox + x + 0,5)·2, −(Oy + y + 0,5)·2).</summary>
        public int Ox => raster.Ox;
        public int Oy => raster.Oy;
        public double Cell => raster.Cell;

        /// <summary>Текстура карты, RGBA8, строка y растра за строкой: R — тип леса, G — D·4, B —
        /// переход (младшие 3 бита — ближайший чужой тип, старшие 5 — round(m/0,5·31)), A — вода.</summary>
        public byte[] Tex { get; private set; }

        /// <summary>Рамка текстуры, изменившейся за последний Update (включительно); DirtyX1 &lt; 0 —
        /// ничего не менялось.</summary>
        public int DirtyX0, DirtyY0, DirtyX1 = -1, DirtyY1 = -1;
        public bool LastWasLocal { get; private set; }

        /// <summary>Тайлы полога: рисовать ли тайл (tx, ty) — индекс ty·TilesX + tx; тайл покрывает
        /// ячейки растра [tx·TileCells, (tx+1)·TileCells).</summary>
        public bool[] TileActive { get; private set; }
        public int TilesX { get; private set; }
        public int TilesY { get; private set; }
        /// <summary>Набор рисуемых тайлов поменялся за последний Update.</summary>
        public bool TilesChanged { get; private set; }

        // Для стенда.
        public byte[] Forest => forest;
        public float[] D => d;
        public float[] Dw => dw;
        public byte[] Blend => blend;
        public float[] BlendM => blendM;
        public bool[] Land => land;
        public float[] Dm => dm;
        public byte[] KindPt => kindPt;
        public byte[] MountainMask => mMask;
        public float[] TreeLineAt => tl;

        public ForestWorld(ForestParams p)
        {
            this.p = p;
            shore = (float)p.ShoreMargin;
            blendWidth = (float)p.BiomeBlendWidth;
            double c = PlacementParams.RasterStep;
            capW = (int)Math.Ceiling(p.ShoreMargin / c) + 1;
            dwCap = (float)(capW * c);
            capD = (int)Math.Ceiling(DCap / c);
            capB = (int)Math.Ceiling(p.BiomeBlendWidth / c);
            capM = (int)Math.Ceiling(DmCap / c);
            tileReach = (int)Math.Ceiling((p.CanopyHeight + 2 * p.CrownSize + 2) / c) + 1;
        }

        // ════════════════════════ подготовка (раз на карту) ════════════════════════════════════

        /// <summary>Новая карта: растр клеток. worldPolygons — многоугольники клеток в осях мира
        /// (x, z), по номеру клетки.</summary>
        public void Reset(System.Collections.Generic.IReadOnlyList<System.Collections.Generic.IReadOnlyList<Vector2>> worldPolygons, float mapHeight)
        {
            // Запас за краем мира — тот же, что у слоя гор (MountainWorld.Reset): растр тогда
            // совпадает с горным точка в точку, и маска гор у края (окно сглаживания обрезается
            // краем растра) выходит та же. За краем мира лес кончается: там нет клеток.
            raster = CellRaster.Build(worldPolygons, Math.Max(Mountains.MountainMask.PadCells, smooth + 2), mapHeight);
            W = raster.W; H = raster.H;
            cellOf = raster.CellOf; cellOf2 = raster.CellOf2; cellRect = raster.CellRect;
            cellCount = raster.CellCount;
            KindInput = new byte[cellCount]; prevKind = new byte[cellCount];
            WaterInput = new bool[cellCount]; prevWater = new bool[cellCount];
            MountainInput = new bool[cellCount]; prevMountain = new bool[cellCount];
            mapH = mapHeight;

            int n = W * H;
            land = new bool[n];
            for (int k = 0; k < n; k++) land[k] = true;
            kindPt = new byte[n]; water = new byte[n]; forest = new byte[n]; blend = new byte[n]; inside = new byte[n];
            blendM = new float[n];
            mRaw = new byte[n]; mMask = new byte[n]; dm = new float[n]; tl = new float[n];
            sat = new int[(W + 1) * (H + 1)];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    var wp = raster.WorldAt(x, y);
                    tl[y * W + x] = (float)TreeLine(p, wp.X, mapH - wp.Y);
                }
            dw = new float[n]; d = new float[n];
            for (int t = 1; t < KindSlots; t++) dt[t] = new float[n];
            scratch = new DistanceField.Scratch(W, H);
            Tex = new byte[n * 4];
            TilesX = (W + TileCells - 1) / TileCells;
            TilesY = (H + TileCells - 1) / TileCells;
            TileActive = new bool[TilesX * TilesY];
            needFull = true;
        }

        /// <summary>Снимок суши целиком: по точке растра один вызов. null — суша везде.</summary>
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
                    land[y * W + x] = worldIsLand == null || worldIsLand(raster.WorldAt(x, y));
        }

        /// <summary>Граница леса на горах в точке (x, y) осей прототипа (y = высота карты − z):
        /// на сколько лес заходит вглубь гор — плавная рваная линия (прототип, treeLine).</summary>
        public static double TreeLine(ForestParams p, double x, double y)
            => p.TreeLine + (WorldNoise.ValueNoise(x, y, p.TreeLineNoisePeriod, 777) - 0.5) * 1.6 * p.TreeLineRaggedness;

        // ════════════════════════ пересчёт (без выделения памяти) ══════════════════════════════

        /// <summary>Пересчёт по KindInput и WaterInput. forceFull — полный, с перечитанной сушей.
        /// Итог — Tex и рамка Dirty*.</summary>
        public void Update(bool forceFull, Func<Vector2, bool> worldIsLand = null)
        {
            DirtyX1 = DirtyY1 = -1;
            TilesChanged = false;
            if (raster == null) return;
            if (forceFull && worldIsLand != null) SetLand(worldIsLand);

            int rx0 = int.MaxValue, ry0 = int.MaxValue, rx1 = -1, ry1 = -1;
            for (int c = 0; c < cellCount; c++)
            {
                int q = c * 4;
                if (WaterInput[c] != prevWater[c])
                {
                    prevWater[c] = WaterInput[c];
                    if (worldIsLand != null && cellRect[q + 2] >= 0)
                    {
                        int lx0 = Math.Max(0, cellRect[q] - LandMargin), ly0 = Math.Max(0, cellRect[q + 1] - LandMargin);
                        int lx1 = Math.Min(W - 1, cellRect[q + 2] + LandMargin), ly1 = Math.Min(H - 1, cellRect[q + 3] + LandMargin);
                        LandIn(lx0, ly0, lx1, ly1, worldIsLand);
                        rx0 = Math.Min(rx0, lx0); ry0 = Math.Min(ry0, ly0);
                        rx1 = Math.Max(rx1, lx1); ry1 = Math.Max(ry1, ly1);
                    }
                }
                bool kindSame = KindInput[c] == prevKind[c], mtnSame = MountainInput[c] == prevMountain[c];
                if (kindSame && mtnSame) continue;
                prevKind[c] = KindInput[c];
                prevMountain[c] = MountainInput[c];
                if (cellRect[q + 2] < 0) continue;
                rx0 = Math.Min(rx0, cellRect[q]); ry0 = Math.Min(ry0, cellRect[q + 1]);
                rx1 = Math.Max(rx1, cellRect[q + 2]); ry1 = Math.Max(ry1, cellRect[q + 3]);
            }

            if (forceFull || needFull)
            {
                needFull = false;
                LastWasLocal = false;
                Recompute(0, 0, W - 1, H - 1, true);
                return;
            }
            LastWasLocal = true;
            if (rx1 < 0) return;
            Recompute(rx0, ry0, rx1, ry1, false);
        }

        void Recompute(int rx0, int ry0, int rx1, int ry1, bool full)
        {
            // 1. Тип и вода в точках правки.
            for (int y = ry0; y <= ry1; y++)
                for (int x = rx0; x <= rx1; x++)
                {
                    int k = y * W + x;
                    byte kind = 0;
                    if (cellOf[k] >= 0) kind = KindInput[cellOf[k]];
                    if (kind == 0 && cellOf2[k] >= 0) kind = KindInput[cellOf2[k]];
                    kindPt[k] = kind;
                    water[k] = (byte)(land[k] ? 0 : 1);
                    mRaw[k] = (byte)((cellOf[k] >= 0 && MountainInput[cellOf[k]]) || (cellOf2[k] >= 0 && MountainInput[cellOf2[k]]) ? 1 : 0);
                }

            // 1б. Маска гор (как MountainWorld.SmoothRect) и Dm там, где маска поменялась.
            Grow(rx0, ry0, rx1, ry1, smooth, out int sx0, out int sy0, out int sx1, out int sy1);
            SmoothMountains(sx0, sy0, sx1, sy1, full, out int mx0, out int my0, out int mx1, out int my1);
            int zx0 = int.MaxValue, zy0 = int.MaxValue, zx1 = -1, zy1 = -1;
            if (mx1 >= 0)
            {
                Grow(mx0, my0, mx1, my1, capM, out zx0, out zy0, out zx1, out zy1);
                Grow(zx0, zy0, zx1, zy1, capM, out int mwx0, out int mwy0, out int mwx1, out int mwy1);
                for (int y = mwy0; y <= mwy1; y++)
                    for (int x = mwx0; x <= mwx1; x++) { int k = y * W + x; inside[k] = mMask[k]; }
                Field(dm, zx0, zy0, zx1, zy1, mwx0, mwy0, mwx1, mwy1, DmCap);
            }

            // 2. Dw — до воды, с потолком чуть выше ShoreMargin.
            Grow(rx0, ry0, rx1, ry1, capW, out int ax0, out int ay0, out int ax1, out int ay1);
            Grow(ax0, ay0, ax1, ay1, capW, out int wx0, out int wy0, out int wx1, out int wy1);
            for (int y = wy0; y <= wy1; y++)
                for (int x = wx0; x <= wx1; x++) { int k = y * W + x; inside[k] = (byte)(water[k] == 0 ? 1 : 0); }
            Field(dw, ax0, ay0, ax1, ay1, wx0, wy0, wx1, wy1, dwCap);

            // 3. Маска леса — там, где могли поменяться тип, вода, Dw или Dm.
            int fx0 = int.MaxValue, fy0 = int.MaxValue, fx1 = -1, fy1 = -1;
            int lx0 = ax0, ly0 = ay0, lx1 = ax1, ly1 = ay1;
            if (zx1 >= 0) Union(ref lx0, ref ly0, ref lx1, ref ly1, zx0, zy0, zx1, zy1);
            for (int y = ly0; y <= ly1; y++)
                for (int x = lx0; x <= lx1; x++)
                {
                    int k = y * W + x;
                    byte now = kindPt[k] > 0 && water[k] == 0 && dw[k] >= shore && dm[k] < tl[k] ? kindPt[k] : (byte)0;
                    if (now == forest[k] && !full) continue;
                    forest[k] = now;
                    if (x < fx0) fx0 = x; if (y < fy0) fy0 = y; if (x > fx1) fx1 = x; if (y > fy1) fy1 = y;
                }
            if (full) { fx0 = 0; fy0 = 0; fx1 = W - 1; fy1 = H - 1; }

            int ux0 = ax0, uy0 = ay0, ux1 = ax1, uy1 = ay1;   // рамка текстуры: вода меняет канал A
            if (fx1 >= 0)
            {
                // 4. D — до края леса.
                Grow(fx0, fy0, fx1, fy1, capD, out int dx0, out int dy0, out int dx1, out int dy1);
                Grow(dx0, dy0, dx1, dy1, capD, out wx0, out wy0, out wx1, out wy1);
                for (int y = wy0; y <= wy1; y++)
                    for (int x = wx0; x <= wx1; x++) { int k = y * W + x; inside[k] = (byte)(forest[k] != 0 ? 1 : 0); }
                Field(d, dx0, dy0, dx1, dy1, wx0, wy0, wx1, wy1, DCap);
                Union(ref ux0, ref uy0, ref ux1, ref uy1, dx0, dy0, dx1, dy1);

                // 5. Расстояние до каждого типа и переход между типами.
                Grow(fx0, fy0, fx1, fy1, capB, out int bx0, out int by0, out int bx1, out int by1);
                Grow(bx0, by0, bx1, by1, capB, out wx0, out wy0, out wx1, out wy1);
                for (int t = 1; t < KindSlots; t++)
                {
                    for (int y = wy0; y <= wy1; y++)
                        for (int x = wx0; x <= wx1; x++) { int k = y * W + x; inside[k] = (byte)(forest[k] != t ? 1 : 0); }
                    Field(dt[t], bx0, by0, bx1, by1, wx0, wy0, wx1, wy1, blendWidth);
                }
                for (int y = by0; y <= by1; y++)
                    for (int x = bx0; x <= bx1; x++) blend[y * W + x] = BlendAt(y * W + x, out blendM[y * W + x]);
                Union(ref ux0, ref uy0, ref ux1, ref uy1, bx0, by0, bx1, by1);
            }

            // 6. Текстура.
            for (int y = uy0; y <= uy1; y++)
                for (int x = ux0; x <= ux1; x++)
                {
                    int k = y * W + x, o = k * 4;
                    Tex[o] = forest[k];
                    Tex[o + 1] = (byte)Math.Min(255, (int)Math.Floor(d[k] * 4f + 0.5f));
                    Tex[o + 2] = blend[k];
                    Tex[o + 3] = (byte)(water[k] != 0 ? 255 : 0);
                }
            DirtyX0 = ux0; DirtyY0 = uy0; DirtyX1 = ux1; DirtyY1 = uy1;

            // 7. Тайлы полога — те, до которых дотягивается изменившийся лес.
            if (fx1 >= 0)
            {
                int tx0 = Math.Max(0, (fx0 - tileReach) / TileCells), ty0 = Math.Max(0, (fy0 - tileReach) / TileCells);
                int tx1 = Math.Min(TilesX - 1, (fx1 + tileReach) / TileCells), ty1 = Math.Min(TilesY - 1, (fy1 + tileReach) / TileCells);
                for (int ty = ty0; ty <= ty1; ty++)
                    for (int tx = tx0; tx <= tx1; tx++)
                    {
                        bool on = AnyForest(tx * TileCells - tileReach, ty * TileCells - tileReach,
                                            (tx + 1) * TileCells - 1 + tileReach, (ty + 1) * TileCells - 1 + tileReach);
                        int t = ty * TilesX + tx;
                        if (TileActive[t] == on) continue;
                        TileActive[t] = on;
                        TilesChanged = true;
                    }
            }
        }

        /// <summary>Сглаживание маски гор большинством в окне ±smooth (окно обрезано краем растра) и
        /// подрезка по суше — ровно MountainWorld.SmoothRect. Рамка изменившихся точек — наружу.</summary>
        void SmoothMountains(int x0, int y0, int x1, int y1, bool all, out int mx0, out int my0, out int mx1, out int my1)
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
                    sat[(y + 1) * sw + x + 1] = mRaw[(ay0 + y) * W + ax0 + x]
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
                    if (m == mMask[k] && !all) continue;
                    mMask[k] = m;
                    if (x < mx0) mx0 = x; if (y < my0) my0 = y; if (x > mx1) mx1 = x; if (y > my1) my1 = y;
                }
            }
        }

        bool AnyForest(int x0, int y0, int x1, int y1)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(W - 1, x1); y1 = Math.Min(H - 1, y1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    if (forest[y * W + x] != 0) return true;
            return false;
        }

        /// <summary>Сколько ячеек растра от пикселя шейдер ищет лес (для стенда).</summary>
        public int TileReach => tileReach;

        /// <summary>Переход биомов в точке (прототип, computeFields): ближайший чужой тип ob; если
        /// он ближе ширины перехода — m = 0,5·(1 − d/ширина). При равенстве берётся меньший номер.</summary>
        byte BlendAt(int k, out float mExact)
        {
            mExact = 0f;
            int a = forest[k];
            if (a == 0) return 0;
            int bt = 0; float bd = float.MaxValue;
            for (int t = 1; t < KindSlots; t++)
            {
                if (t == a) continue;
                float dd = dt[t][k];
                if (dd < bd) { bd = dd; bt = t; }
            }
            if (bt == 0 || !(bd < blendWidth)) return 0;
            double m = 0.5 * (1 - bd / blendWidth);
            mExact = (float)m;
            int q = (int)Math.Floor(m / 0.5 * 31 + 0.5);
            return (byte)(bt | (q << 3));
        }

        /// <summary>Поле в зоне по окну: расстояние в единицах мира, зажатое в потолок.</summary>
        void Field(float[] target, int zx0, int zy0, int zx1, int zy1, int wx0, int wy0, int wx1, int wy1, float cap)
        {
            DistanceField.SquaredInWindow(inside, W, wx0, wy0, wx1, wy1, scratch);
            int ww = wx1 - wx0 + 1;
            float c = (float)raster.Cell;
            var win = scratch.Win;
            for (int y = zy0; y <= zy1; y++)
                for (int x = zx0; x <= zx1; x++)
                {
                    float v = (float)Math.Sqrt(win[(y - wy0) * ww + x - wx0]) * c;
                    target[y * W + x] = v < cap ? v : cap;
                }
        }

        void Grow(int x0, int y0, int x1, int y1, int m, out int gx0, out int gy0, out int gx1, out int gy1)
        {
            gx0 = Math.Max(0, x0 - m); gy0 = Math.Max(0, y0 - m);
            gx1 = Math.Min(W - 1, x1 + m); gy1 = Math.Min(H - 1, y1 + m);
        }

        static void Union(ref int x0, ref int y0, ref int x1, ref int y1, int bx0, int by0, int bx1, int by1)
        {
            if (bx0 < x0) x0 = bx0; if (by0 < y0) y0 = by0;
            if (bx1 > x1) x1 = bx1; if (by1 > y1) y1 = by1;
        }
    }
}
