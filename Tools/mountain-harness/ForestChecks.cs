using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Numerics;
using WorldGen.Generation;
using WorldGen.Generation.Forests;
using WorldGen.Generation.Mountains;

namespace MountainHarness
{
    /// <summary>
    /// Проверки арки лесов, шаг 1: тип леса берётся из биома клетки (решение ДМ 2026-12-11).
    /// Каждая проверка названа вместе с мутантом, которого обязана ловить.
    /// </summary>
    static partial class Program
    {
        static void ForestChecks()
        {
            Console.WriteLine("Леса, шаг 1 — тип леса из биома:");
            ForestTableMatchesDecision();
            ForestNeverOnWater();
            TreesClearedWhenNewMapHasNone();
            ForestKindsKeepSpecNumbers();

            Console.WriteLine("Леса, шаг 2а — поля и текстура:");
            ForestFieldsMatchBruteForce();
            ForestKeepsOffWater();
            ForestBlendAcrossBorder();
            ForestTextureBytes();
            ForestStrokeLocalEqualsFull();
            ForestStrokeIsFastAndClean();

            Console.WriteLine("Леса, шаг 2б — тайлы полога:");
            ForestTilesCoverReach();

            Console.WriteLine("Клетка — рельеф (упрощение свойств, шаг 1):");
            Console.WriteLine("Лес — пятна тона:");
            MottlePatches();
            MottleShaderWiring();

            CellTerrainMatchesOldRules();
            CellEditPaintsBiomeAnywhere();
            CellEditWaterKeepsBiome();
            CellEditNewLandTakesNeighbors();
            CellEditMountain();
            BiomeWarmthOrdered();
            ReliefDecorTexture();

            Console.WriteLine("Биомы — кисть рисует по любой суше:");
            LowlandTakesPaintedBiome();

            Console.WriteLine("Леса, шаг 3а — деревья над пологом:");
            ForestTreesMatchPrototype();
            ForestTreesFollowRules();
            ForestTreesAreFastAndClean();

            Console.WriteLine("Леса, шаг 3б — атлас и прямоугольники деревьев:");
            ForestAtlasIsBaked();
            ForestTreeQuadsFitAtlas();

            Console.WriteLine("Леса, шаг 4 — общая глубина:");
            TreeDepthSharesMountainScale();

            Console.WriteLine("Леса, шаг 5 — граница леса на горах:");
            ForestMtnMaskIsMountainLayers();
            ForestMtnMatchesPrototype();
            ForestMtnFollowsRules();
            ForestMtnStrokeLocalEqualsFull();
            ForestMtnStrokeIsFast();
        }

        /// <summary>Таблица ДМ: семь лесистых биомов, лесотундра без леса, остальные без леса.
        /// Мутанты: «хвойный лес → нет леса», «лесотундра → хвойный».</summary>
        static void ForestTableMatchesDecision()
        {
            var want = new Dictionary<Biome, ForestKind>
            {
                [Biome.Forest] = ForestKind.Leaf,
                [Biome.WarmForest] = ForestKind.Leaf,
                [Biome.Taiga] = ForestKind.Pine,
                [Biome.ConiferForest] = ForestKind.Pine,
                [Biome.TropicalForest] = ForestKind.Jungle,
                [Biome.RainForest] = ForestKind.Jungle,
            };
            var wrong = new List<string>();
            foreach (Biome b in Enum.GetValues(typeof(Biome)))
            {
                var expected = want.TryGetValue(b, out var k) ? k : ForestKind.None;
                var got = ForestBiomes.Of(b);
                if (got != expected) wrong.Add($"{b}: {got} вместо {expected}");
            }
            Check("лес: таблица «биом → лес» как решил ДМ (лесотундра без леса)", wrong.Count == 0, string.Join("; ", wrong));
        }

        /// <summary>Клетка с лесным биомом, но под водой — без леса; та же клетка на суше или
        /// горе — с лесом. Мутанты: «вода не проверяется» (первые две строки), «любое
        /// переопределение воды гасит лес» (третья).</summary>
        static void ForestNeverOnWater()
        {
            VoronoiCell Cell(CellTerrain t) => new VoronoiCell { Biome = Biome.Forest, Terrain = t };
            var lake = ForestBiomes.Of(Cell(CellTerrain.Lake));
            var ocean = ForestBiomes.Of(Cell(CellTerrain.Sea));
            var land = ForestBiomes.Of(Cell(CellTerrain.Land));
            var plain = ForestBiomes.Of(Cell(CellTerrain.Mountain));
            Check("лес: на воде леса нет даже при лесном биоме, на суше — есть",
                  lake == ForestKind.None && ocean == ForestKind.None && land == ForestKind.Leaf && plain == ForestKind.Leaf,
                  $"озеро {lake}, море {ocean}, суша {land}, гора {plain}");
        }

        /// <summary>Номер типа уходит в канал текстуры, и шейдер узнаёт тип по нему — номера обязаны
        /// совпадать с ТЗ (1 лиственный, 2 хвойный, 4 джунгли). И у каждого типа, который выдаёт
        /// таблица, должен быть вид — иначе слою нечем его красить. Мутанты: «джунгли = 3»,
        /// «вида джунглей нет», «цвета лиственного и хвойного перепутаны».</summary>
        static void ForestKindsKeepSpecNumbers()
        {
            bool numbers = (int)ForestKind.Leaf == 1 && (int)ForestKind.Pine == 2 && (int)ForestKind.Jungle == 4;
            var p = ForestParams.Default;
            var missing = new List<string>();
            foreach (Biome b in Enum.GetValues(typeof(Biome)))
            {
                var k = ForestBiomes.Of(b);
                if (k != ForestKind.None && p.Look(k) == null) missing.Add($"{k} (из {b})");
            }
            var leaf = p.Look(ForestKind.Leaf);
            bool colors = leaf != null && leaf.FillR == 0x86 && leaf.FillG == 0xa0 && leaf.FillB == 0x5a
                          && p.Look(ForestKind.Pine)?.FillR == 0x55 && p.Look(ForestKind.Pine)?.FillG == 0x76;
            Check("лес: номера типов как в ТЗ, у каждого типа есть вид и свои краски",
                  numbers && missing.Count == 0 && colors && p.Look(ForestKind.None) == null,
                  $"номера {(numbers ? "ок" : "сдвинуты")}, без вида: {string.Join(", ", missing)}, краски {(colors ? "ок" : "не те")}");
        }
    
        // ── шаг 2а: фикстура ────────────────────────────────────────────────────────────────────

        /// <summary>Озеро: круг в осях мира (x, z).</summary>
        static Func<Vector2, bool> LakeLand(Vector2 c, float r) => w => Vector2.Distance(w, c) > r;

        /// <summary>Карта 32×32 клеток по 15: слева лиственный, справа хвойный (стык по x = 240),
        /// пятно джунглей, полоса джунглей с углом трёх типов, полоса без леса и озеро. Клетки озера — вода и без леса.</summary>
        static (List<IReadOnlyList<Vector2>> map, byte[] kind, bool[] water, Func<Vector2, bool> land) ForestFixture(float lakeR = 50)
        {
            var map = SquareMap();
            var kind = new byte[map.Count];
            var water = new bool[map.Count];
            var lake = new Vector2(120, 360);
            var land = LakeLand(lake, lakeR);
            for (int cy = 0; cy < CellsPerSide; cy++)
                for (int cx = 0; cx < CellsPerSide; cx++)
                {
                    int c = cy * CellsPerSide + cx;
                    var center = new Vector2((cx + 0.5f) * CellSide, (cy + 0.5f) * CellSide);
                    var k = center.X < 240 ? ForestKind.Leaf : ForestKind.Pine;
                    if (Vector2.Distance(center, new Vector2(360, 120)) < 60) k = ForestKind.Jungle;
                    // Угол трёх типов у (240, 180): точка лиственного там равноудалена от хвойного
                    // и джунглей — при равенстве берётся меньший номер (хвойный), как в прототипе.
                    if (center.X < 240 && center.Y >= 180 && center.Y < 240) k = ForestKind.Jungle;
                    if (cy == 20) k = ForestKind.None;
                    if (cx == 0 || cy == 0 || cx == CellsPerSide - 1) k = ForestKind.None;
                    water[c] = !land(center);
                    if (water[c]) k = ForestKind.None;
                    kind[c] = (byte)k;
                }
            return (map, kind, water, land);
        }

        static ForestWorld FreshForest(List<IReadOnlyList<Vector2>> map, byte[] kind, bool[] water, Func<Vector2, bool> land, bool[] mtn = null)
        {
            var w = new ForestWorld(ForestParams.Default);
            w.Reset(map, MapSide);
            w.SetLand(land);
            Array.Copy(kind, w.KindInput, kind.Length);
            Array.Copy(water, w.WaterInput, water.Length);
            // Гора — только на суше (как в ForestLayer: !вода && высота гор).
            if (mtn != null) for (int c = 0; c < mtn.Length; c++) w.MountainInput[c] = mtn[c] && !water[c];
            w.Update(true, land);
            return w;
        }

        /// <summary>Эталон перебором (не преобразованием расстояний): для каждой точки — поиск
        /// ближайшего в квадрате радиуса потолка. Тот же растр, те же правила из ТЗ.</summary>
        sealed class ForestRef
        {
            public byte[] Forest, Blend; public float[] D, Dw; public bool[] Water;
        }

        static ForestRef BruteForest(ForestWorld w, byte[] cellKind, Func<Vector2, bool> land, List<IReadOnlyList<Vector2>> map)
        {
            var p = ForestParams.Default;
            var raster = CellRaster.Build(map, Math.Max(MountainMask.PadCells, (int)Math.Round(MountainSettings.MaskSmoothing / PlacementParams.RasterStep) + 2), MapSide);
            int W = w.W, H = w.H, n = W * H;
            double c = PlacementParams.RasterStep;
            var kindPt = new byte[n]; var water = new bool[n];
            for (int k = 0; k < n; k++)
            {
                int x = k % W, y = k / W;
                byte kd = 0;
                if (raster.CellOf[k] >= 0) kd = cellKind[raster.CellOf[k]];
                if (kd == 0 && raster.CellOf2[k] >= 0) kd = cellKind[raster.CellOf2[k]];
                kindPt[k] = kd;
                water[k] = !land(raster.WorldAt(x, y));
            }
            int capW = (int)Math.Ceiling(p.ShoreMargin / c) + 1;
            float Near(int x, int y, int cap, float capUnits, Func<int, bool> target)
            {
                double best = double.MaxValue;
                for (int yy = Math.Max(0, y - cap); yy <= Math.Min(H - 1, y + cap); yy++)
                    for (int xx = Math.Max(0, x - cap); xx <= Math.Min(W - 1, x + cap); xx++)
                        if (target(yy * W + xx)) { double dd = (xx - x) * (xx - x) + (yy - y) * (yy - y); if (dd < best) best = dd; }
                float v = best == double.MaxValue ? float.MaxValue : (float)Math.Sqrt(best) * (float)c;
                return v < capUnits ? v : capUnits;
            }
            var r = new ForestRef { Forest = new byte[n], Blend = new byte[n], D = new float[n], Dw = new float[n], Water = water };
            for (int k = 0; k < n; k++)
            {
                r.Dw[k] = Near(k % W, k / W, capW, (float)(capW * c), q => water[q]);
                r.Forest[k] = kindPt[k] > 0 && !water[k] && r.Dw[k] >= p.ShoreMargin ? kindPt[k] : (byte)0;
            }
            int capD = (int)Math.Ceiling(ForestWorld.DCap / c), capB = (int)Math.Ceiling(p.BiomeBlendWidth / c);
            for (int k = 0; k < n; k++)
            {
                r.D[k] = Near(k % W, k / W, capD, ForestWorld.DCap, q => r.Forest[q] == 0);
                int a = r.Forest[k];
                if (a == 0) continue;
                int bt = 0; float bd = float.MaxValue;
                for (int t = 1; t < ForestWorld.KindSlots; t++)
                {
                    if (t == a) continue;
                    int tt = t;
                    float dd = Near(k % W, k / W, capB, (float)p.BiomeBlendWidth, q => r.Forest[q] == tt);
                    if (dd < bd) { bd = dd; bt = t; }
                }
                if (bt == 0 || !(bd < p.BiomeBlendWidth)) continue;
                double m = 0.5 * (1 - bd / p.BiomeBlendWidth);
                r.Blend[k] = (byte)(bt | ((int)Math.Floor(m / 0.5 * 31 + 0.5) << 3));
            }
            return r;
        }

        // ── шаг 2а: проверки ────────────────────────────────────────────────────────────────────

        /// <summary>Маска леса, D, Dw и переход совпадают с перебором во всех точках.
        /// Мутанты: «D в ячейках, а не в единицах», «потолок D 32», «ширина перехода 8»,
        /// «при равенстве — больший номер».</summary>
        static void ForestFieldsMatchBruteForce()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            var r = BruteForest(w, kind, land, map);
            int bad = 0; string first = "";
            for (int k = 0; k < r.D.Length; k++)
            {
                bool ok = w.Forest[k] == r.Forest[k] && Math.Abs(w.D[k] - r.D[k]) < 1e-3f
                          && Math.Abs(Math.Min(w.Dw[k], 3f) - Math.Min(r.Dw[k], 3f)) < 1e-3f && w.Blend[k] == r.Blend[k];
                if (ok) continue;
                if (bad++ == 0) first = $"точка {k % w.W},{k / w.W}: лес {w.Forest[k]}/{r.Forest[k]}, D {w.D[k]:F2}/{r.D[k]:F2}, Dw {w.Dw[k]:F2}/{r.Dw[k]:F2}, переход {w.Blend[k]}/{r.Blend[k]}";
            }
            Check("лес: маска, D, Dw и переход = перебор во всех точках", bad == 0, $"расхождений {bad}; первое — {first}");
        }

        /// <summary>Леса нет на воде и ближе ShoreMargin к ней, но у самой кромки он есть.
        /// Мутанты: «проба суши не учитывается», «ShoreMargin не учитывается» (тогда лес у кромки
        /// с Dw &lt; 1,5 — его не бывает при шаге 2, поэтому ловит первая половина условия).</summary>
        static void ForestKeepsOffWater()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            int onWater = 0, nearShore = 0;
            for (int k = 0; k < w.Forest.Length; k++)
            {
                if (w.Forest[k] == 0) continue;
                if (!w.Land[k] || w.Dw[k] < ForestParams.Default.ShoreMargin) onWater++;
                else if (w.Dw[k] <= 2.5f) nearShore++;
            }
            Check("лес: на воде и ближе 1,5 к ней леса нет, у самой кромки — есть",
                  onWater == 0 && nearShore > 0, $"на воде {onWater}, у кромки {nearShore}");
        }

        /// <summary>Строка поперёк стыка лиственного и хвойного (x = 240): у самой границы доля
        /// ≈ 0,5 (ближайший чужой — в шаге растра, 2 ед.: 0,5·(1 − 2/16) ≈ 0,44) и чужой тип — хвойный, к 16 ед. вглубь спадает до 0 и не растёт по пути.
        /// Мутант: «доля растёт вглубь» (m = 0,5·d/ширина).</summary>
        static void ForestBlendAcrossBorder()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            int y = (int)Math.Floor(-280 / w.Cell) - w.Oy;   // мир z = 280 → y растра (y = −z); вдали от джунглей
            var ms = new List<double>(); var obs = new List<int>();
            for (double wx = 239; wx >= 215; wx -= 2)
            {
                int x = (int)Math.Floor(wx / w.Cell) - w.Ox;
                int b = w.Blend[y * w.W + x];
                obs.Add(b & 7); ms.Add((b >> 3) / 31.0 * 0.5);
            }
            bool mono = true;
            for (int i = 1; i < ms.Count; i++) if (ms[i] > ms[i - 1] + 1e-9) mono = false;
            Check("лес: переход у стыка ≈ 0,5 (чужой — хвойный), к 16 ед. вглубь — 0",
                  ms[0] >= 0.5 * (1 - w.Cell / ForestParams.Default.BiomeBlendWidth) - 0.01 && obs[0] == (int)ForestKind.Pine && ms[^1] == 0 && mono,
                  $"доли {string.Join(" ", ms.ConvertAll(m => m.ToString("F2")))}; чужой у стыка {obs[0]}");
        }

        /// <summary>Байты текстуры — как в ТЗ: R тип, G = D·4 (до 255), B = ob | q≪3, A — вода.
        /// Мутанты: «G = D·2», «A перевёрнут», «R — тип клетки, а не маска леса».</summary>
        static void ForestTextureBytes()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            int bad = 0, saturated = 0, wet = 0;
            for (int k = 0; k < w.Forest.Length; k++)
            {
                int o = k * 4;
                int g = Math.Min(255, (int)Math.Floor(w.D[k] * 4 + 0.5));
                if (w.Tex[o] != w.Forest[k] || w.Tex[o + 1] != g || w.Tex[o + 2] != w.Blend[k] || w.Tex[o + 3] != (w.Land[k] ? 0 : 255)) bad++;
                if (w.Tex[o + 1] == 255) saturated++;
                if (w.Tex[o + 3] == 255) wet++;
            }
            Check("лес: байты текстуры как в ТЗ (R тип, G = D·4, B переход, A вода)",
                  bad == 0 && saturated > 0 && wet > 0, $"не тех точек {bad}, насыщенных G {saturated}, воды {wet}");
        }

        /// <summary>Мазки кистью «Биом» и правка воды: локальный счёт = полный с нуля, а всё, что
        /// поменялось в текстуре, лежит в рамке Dirty (её одну слой и зальёт в видеокарту).
        /// Мутанты: «окно без запаса потолка», «рамка — только клетки правки», «суша вокруг клетки
        /// со сменой воды не перечитывается».</summary>
        static void ForestStrokeLocalEqualsFull()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            int worst = 0, outside = 0, notLocal = 0;
            void Stroke(Vector2 at, float radius, ForestKind to)
            {
                for (int c = 0; c < kind.Length; c++)
                {
                    var center = new Vector2((c % CellsPerSide + 0.5f) * CellSide, (c / CellsPerSide + 0.5f) * CellSide);
                    if (Vector2.Distance(center, at) <= radius && !water[c]) kind[c] = (byte)to;
                }
            }
            void Step()
            {
                var before = (byte[])w.Tex.Clone();
                Array.Copy(kind, w.KindInput, kind.Length);
                Array.Copy(water, w.WaterInput, water.Length);
                w.Update(false, land);
                if (!w.LastWasLocal) notLocal++;
                for (int k = 0; k < before.Length; k++)
                {
                    if (before[k] == w.Tex[k]) continue;
                    int px = (k / 4) % w.W, py = (k / 4) / w.W;
                    if (px < w.DirtyX0 || px > w.DirtyX1 || py < w.DirtyY0 || py > w.DirtyY1) outside++;
                }
                var full = FreshForest(map, kind, water, land);
                int diff = 0;
                for (int k = 0; k < full.Tex.Length; k++) if (full.Tex[k] != w.Tex[k]) diff++;
                for (int t = 0; t < full.TileActive.Length; t++) if (full.TileActive[t] != w.TileActive[t]) diff++;
                // Деревья читают ТОЧНЫЕ поля (D против отступа, доля перехода против хэша) — байты
                // текстуры их округляют, поэтому сравниваем и сами поля, и расстановку.
                for (int k = 0; k < full.D.Length; k++)
                    if (full.D[k] != w.D[k] || full.BlendM[k] != w.BlendM[k] || full.Forest[k] != w.Forest[k]) diff++;
                var tf = PlacedTrees(full); var tw = PlacedTrees(w);
                if (tf.Count != tw.Count) diff++;
                else for (int k = 0; k < tf.Count; k++) if (tf[k].Id != tw[k].Id || tf[k].Kind != tw[k].Kind) diff++;
                worst = Math.Max(worst, diff);
            }
            Stroke(new Vector2(230, 200), 40, ForestKind.Pine); Step();     // лиственный → хвойный у стыка
            Stroke(new Vector2(300, 300), 30, ForestKind.None); Step();     // вырубка посреди хвойного
            Stroke(new Vector2(100, 100), 45, ForestKind.Jungle); Step();   // джунгли в лиственном
            Stroke(new Vector2(300, 300), 20, ForestKind.Leaf); Step();     // лиственный в вырубке
            // Вырубка справа сверху, потом одна клетка леса у самого края тайла (x = 390…405, тайл
            // слева кончается на x = 380): левый тайл обязан включиться только за счёт досягаемости.
            for (int c = 0; c < kind.Length; c++) if (c % CellsPerSide >= 18 && c / CellsPerSide <= 10) kind[c] = 0;
            Step();
            kind[4 * CellsPerSide + 26] = (byte)ForestKind.Leaf; Step();
            // Озеро выросло: клетки стали водой, берег сдвинулся.
            land = LakeLand(new Vector2(120, 360), 80);
            for (int c = 0; c < kind.Length; c++)
            {
                var center = new Vector2((c % CellsPerSide + 0.5f) * CellSide, (c / CellsPerSide + 0.5f) * CellSide);
                if (!land(center)) { water[c] = true; kind[c] = 0; }
            }
            Step();
            Check("лес: мазок под кистью = полный пересчёт (текстура, тайлы, точные поля, деревья), изменения — в рамке Dirty",
                  worst == 0 && outside == 0 && notLocal == 0, $"байт расходится {worst}, вне рамки {outside}, не локальных {notLocal}");
        }

        /// <summary>«Страна» вся в лиственном лесу: мазок хвойным у края — не дольше 4 мс и без
        /// мусора. Мутанты: «полный пересчёт вместо локального», «буфер окна заводится заново».</summary>
        static void ForestStrokeIsFastAndClean()
        {
            var map = SquareMap();
            var kind = new byte[map.Count];
            var water = new bool[map.Count];
            for (int c = 0; c < kind.Length; c++) kind[c] = (byte)ForestKind.Leaf;
            var w = FreshForest(map, kind, water, null);
            var times = new List<double>();
            long bytes = 0; int local = 0;
            var sw = new Stopwatch();
            for (int pass = 0; pass < 3; pass++)
                for (int k = 0; k < 12; k++)
                {
                    var at = new Vector2(40 + 6 * k, 120);
                    var to = (k + pass) % 2 == 0 ? ForestKind.Pine : ForestKind.Leaf;
                    for (int c = 0; c < kind.Length; c++)
                    {
                        var center = new Vector2((c % CellsPerSide + 0.5f) * CellSide, (c / CellsPerSide + 0.5f) * CellSide);
                        if (Vector2.Distance(center, at) <= 12) kind[c] = (byte)to;
                    }
                    Array.Copy(kind, w.KindInput, kind.Length);
                    long a0 = GC.GetAllocatedBytesForCurrentThread();
                    sw.Restart();
                    w.Update(false);
                    sw.Stop();
                    long a1 = GC.GetAllocatedBytesForCurrentThread();
                    if (pass < 2) continue;
                    times.Add(sw.Elapsed.TotalMilliseconds); bytes += a1 - a0;
                    if (w.LastWasLocal) local++;
                }
            times.Sort();
            double med = times[times.Count / 2];
            Check("лес: мазок по «стране» ≤ 4 мс и без мусора", local == times.Count && med <= 4.0 && bytes == 0,
                  $"медиана {med:F2} мс (макс {times[^1]:F2}), мусор {bytes} байт, локальных {local}/{times.Count}");
        }
    
        /// <summary>Тайл рисуется ровно тогда, когда лес есть в нём или ближе TileReach (столько
        /// шейдер видит от пикселя), и такие тайлы есть, и пустые — тоже. Мутанты: «запас 0» (у
        /// края тайла опушка соседнего обрезалась бы), «рисовать все тайлы».</summary>
        static void ForestTilesCoverReach()
        {
            var (map, kind, water, land) = ForestFixture();
            // Пустая полоса справа: тайлы там должны выключиться.
            for (int c = 0; c < kind.Length; c++) if (c % CellsPerSide >= 26) kind[c] = 0;
            var w = FreshForest(map, kind, water, land);
            int n = ForestWorld.TileCells, m = w.TileReach, bad = 0, on = 0, off = 0;
            for (int ty = 0; ty < w.TilesY; ty++)
                for (int tx = 0; tx < w.TilesX; tx++)
                {
                    bool any = false;
                    for (int y = Math.Max(0, ty * n - m); y <= Math.Min(w.H - 1, (ty + 1) * n - 1 + m) && !any; y++)
                        for (int x = Math.Max(0, tx * n - m); x <= Math.Min(w.W - 1, (tx + 1) * n - 1 + m); x++)
                            if (w.Forest[y * w.W + x] != 0) { any = true; break; }
                    bool got = w.TileActive[ty * w.TilesX + tx];
                    if (got != any) bad++;
                    if (got) on++; else off++;
                }
            bool reachOk = m * w.Cell >= ForestParams.Default.CanopyHeight + ForestParams.Default.CrownSize;
            Check("лес: тайл рисуется, если лес в нём или ближе досягаемости шейдера",
                  bad == 0 && on > 0 && off > 0 && reachOk, $"не тех тайлов {bad}, рисуется {on}, пустых {off}, досягаемость {m * w.Cell} ед.");
        }
    
        // ---------- шаг 3а: деревья ----------

        /// <summary>Маска леса из прототипной раскладки: индекс j·N + i, где i = x/2, j = (480 − z)/2.</summary>
        static byte[] ProtoForest(ForestWorld w)
        {
            int n = (int)(MapSide / w.Cell);
            var f = new byte[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int x = i - w.Ox, y = j - n - w.Oy;
                    if (x >= 0 && y >= 0 && x < w.W && y < w.H) f[j * n + i] = w.Forest[y * w.W + x];
                }
            return f;
        }

        static string HarnessFile(string name)
        {
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "Tools", "mountain-harness");
            return Directory.Exists(dir) ? Path.Combine(dir, name) : name;
        }

        /// <summary>Выгрузка маски леса тестовой карты для forest-golden.mjs.</summary>
        static void ForestTreesDump()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            var f = ProtoForest(w);
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"N\":").Append((int)(MapSide / w.Cell)).Append(",\"forest\":[");
            for (int k = 0; k < f.Length; k++) { if (k > 0) sb.Append(','); sb.Append(f[k]); }
            sb.Append("]}");
            string path = HarnessFile("forest-trees-input.json");
            File.WriteAllText(path, sb.ToString());
            Console.WriteLine($"маска леса → {path}; дальше: node Tools/mountain-harness/forest-golden.mjs");
        }

        /// <summary>Новая карта без единого дерева после карты с деревьями: Place обязан сказать «поменялось»,
        /// иначе слой не перерисует деревья и на новой карте останутся деревья прошлой — «деревья в море»,
        /// которые ДМ увидел на крупных «Островах». Мутант — прежний код (Reset обнуляет Count молча).</summary>
        static void TreesClearedWhenNewMapHasNone()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            var t = PlacedTrees(w);
            int before = t.Count;
            var w2 = FreshForest(map, new byte[kind.Length], water, land);
            t.Reset(MapSide, MapSide);
            bool changed = t.Place(w2);
            Check("лес: новая карта без деревьев стирает деревья прошлой", before > 0 && changed && t.Count == 0,
                  $"было {before}, поменялось {changed}, стало {t.Count}");
        }

        static ForestTrees PlacedTrees(ForestWorld w)
        {
            var t = new ForestTrees(ForestParams.Default);
            t.Reset(MapSide, MapSide);
            t.Place(w);
            return t;
        }

        /// <summary>Дерево в дерево с прототипом (placeTrees на той же маске; эталон снят
        /// forest-golden.mjs). Мутанты: «без поправки на наклон» (an = 1), «опушка с юга» (gy со
        /// знаком минус), «переход без деревьев чужого типа», «приоритет по возрастанию», «высота
        /// без разброса», «ширина ели как у круглой», «густота без множителя типа».</summary>
        static void ForestTreesMatchPrototype()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            var t = PlacedTrees(w);
            var g = JsonDocument.Parse(File.ReadAllText(HarnessFile("forest-trees-golden.json"))).RootElement.GetProperty("trees");
            int n = g.GetArrayLength(), bad = 0, kinds = 0;
            string first = "";
            var seen = new HashSet<int>();
            for (int k = 0; k < Math.Min(n, t.Count); k++)
            {
                var e = g[k]; var c = t[k];
                bool ok = e.GetProperty("id").GetInt32() == c.Id && e.GetProperty("t").GetInt32() == (int)c.Kind
                          && Math.Abs(e.GetProperty("x").GetDouble() - c.X) < 1e-9 && Math.Abs(e.GetProperty("y").GetDouble() - c.Y) < 1e-9
                          && Math.Abs(e.GetProperty("H").GetDouble() - c.H) < 1e-4 && Math.Abs(e.GetProperty("W").GetDouble() - c.W) < 1e-4;
                if (!ok) { bad++; if (first == "") first = $" первое расхождение #{k}: прототип {e}, C# id {c.Id} t {(int)c.Kind} ({c.X:0.###},{c.Y:0.###}) H {c.H:0.###} W {c.W:0.###}"; }
                seen.Add((int)c.Kind);
            }
            kinds = seen.Count;
            Check("лес: деревья — как в прототипе, дерево в дерево (место, тип, высота, ширина)",
                  n == t.Count && bad == 0 && n > 20 && kinds == 3, $"прототип {n}, C# {t.Count}, не совпало {bad}, типов {kinds}{first}");
        }

        /// <summary>Правила ТЗ: дерево только на лесе и не у опушки (D ≥ отступ + 0,8 кроны), не
        /// ближе minSpacing (по вертикали ×1,6), высота/ширина по виду; тот же лес — те же
        /// деревья; у северной опушки деревьев гуще, чем в глубине. Мутанты: «без проверки
        /// опушки», «без отбора по расстоянию», «вес опушки = 0».</summary>
        static void ForestTreesFollowRules()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            var t = PlacedTrees(w);
            var p = ForestParams.Default;
            int off = 0, close = 0, size = 0, edgeN = 0, deepN = 0;
            for (int a = 0; a < t.Count; a++)
            {
                var c = t[a];
                int i = (int)Math.Floor(c.X / w.Cell) - w.Ox, j = (int)Math.Floor((c.Y - MapSide) / w.Cell) - w.Oy;
                int k = j * w.W + i;
                if (w.Forest[k] == 0 || w.D[k] < p.EdgeInset + p.CrownSize * 0.8 - w.Cell) off++;
                var look = p.Look(c.Kind);
                double ratio = look.Tree == TreeShape.Fir ? 0.3 : look.Tree == TreeShape.Round ? 0.36 : 0.45;
                double hc = p.CanopyHeight * p.TreeHeightPerCanopy;
                if (c.H < hc * p.TreeHeightJitterMin - 1e-4 || c.H > hc * p.TreeHeightJitterMax + 1e-4 || Math.Abs(c.W - c.H * ratio) > 1e-4) size++;
                for (int b = a + 1; b < t.Count; b++)
                {
                    double dx = t[b].X - c.X, dy = (t[b].Y - c.Y) * 1.6;
                    if (dx * dx + dy * dy < p.TreeMinSpacing * p.TreeMinSpacing) close++;
                }
                int band = Band(w, k, p);
                if (band == 1) edgeN++; else if (band == 2) deepN++;
            }
            // Площади полос: точек леса у СЕВЕРНОЙ опушки (D растёт на юг) и в глубине (D > 30).
            int edgeA = 0, deepA = 0;
            for (int k = 0; k < w.Forest.Length; k++)
            {
                int band = Band(w, k, p);
                if (band == 1) edgeA++; else if (band == 2) deepA++;
            }
            double edgeDen = edgeN / (double)Math.Max(1, edgeA), deepDen = deepN / (double)Math.Max(1, deepA);
            var again = PlacedTrees(FreshForest(map, kind, water, land));
            bool same = again.Count == t.Count;
            for (int a = 0; same && a < t.Count; a++) same = again[a].Id == t[a].Id && again[a].Kind == t[a].Kind;
            Check("лес: деревья только в лесу, не у опушки, не теснее 18, размер по виду; повтор — те же",
                  off == 0 && close == 0 && size == 0 && same && t.Count > 0,
                  $"вне леса/у опушки {off}, тесно {close}, размер {size}, повтор {(same ? "тот же" : "другой")}");
            Check("лес: у северной опушки деревьев гуще, чем в глубине",
                  edgeDen > deepDen * 1.15, $"у опушки {edgeDen * 1000:0.00}, в глубине {deepDen * 1000:0.00} на 1000 точек");
        }

        /// <summary>1 — полоса у северной опушки (дерево там вообще может встать, D &lt; 12, D растёт к
        /// югу), 2 — глубина (D &gt; 30), 0 — прочее.</summary>
        static int Band(ForestWorld w, int k, ForestParams p)
        {
            if (w.Forest[k] == 0) return 0;
            double d = w.D[k];
            if (d > 30) return 2;
            int x = k % w.W, y = k / w.W;
            if (d < p.EdgeInset + p.CrownSize * 0.8 || d >= 12 || y < 1 || y >= w.H - 1 || x < 1 || x >= w.W - 1) return 0;
            double gy = w.D[k + w.W] - w.D[k - w.W], gx = w.D[k + 1] - w.D[k - 1];
            return gy > 0.5 * Math.Sqrt(gx * gx + gy * gy) ? 1 : 0;
        }

        /// <summary>Расстановка целиком по «стране» — быстро и без мусора (считается на каждый
        /// пересчёт леса). Мутант: «массивы на каждый вызов».</summary>
        static void ForestTreesAreFastAndClean()
        {
            var (map, kind, water, land) = ForestFixture();
            var w = FreshForest(map, kind, water, land);
            var t = new ForestTrees(ForestParams.Default);
            t.Reset(MapSide, MapSide);
            for (int k = 0; k < 20; k++) t.Place(w);
            var sw = new Stopwatch();
            var times = new List<double>(64);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < 50; k++)
            {
                sw.Restart(); t.Place(w); times.Add(sw.Elapsed.TotalMilliseconds);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            times.Sort();
            Check("лес: расстановка деревьев ≤ 1 мс (медиана) и без мусора",
                  times[times.Count / 2] <= 1.0 && bytes < 1024, $"медиана {times[times.Count / 2]:0.000} мс, макс {times[^1]:0.000}, мусор {bytes} Б");
        }
    
        /// <summary>Жалоба ДМ 2026-12-11: на части суши кисть биома оставляла «Побережье». Причина —
        /// порог пляжа по высоте (0,1): после перераспределения высот ниже него ~19% суши. Теперь
        /// биом суши — только климат, на любой высоте. Мутант: вернуть «высота &lt; 0,1 → пляж».</summary>
        static void LowlandTakesPaintedBiome()
        {
            int bad = 0;
            for (int t = 0; t < 5; t++)
                for (int m = 0; m < 5; m++)
                    foreach (float e in new[] { 0f, 0.05f, 0.099f, 0.5f, 1f })
                    {
                        var want = BiomeMatrix.Get(t, m);
                        var got = BiomeClassifier.Classify(BiomeMatrix.LevelCenter(t), BiomeMatrix.LevelCenter(m), e, false, false);
                        if (got != want) bad++;
                    }
            Check("биом: суша любой высоты (и низина у моря) берёт климат кисти, а не «Побережье»", bad == 0, $"не тот биом в {bad} случаях");
        }
    
        /// <summary>Атлас в проекте — ровно выпечка (или его перерисовали руками — тогда стенд
        /// скажет об этом, а не молча проглотит).</summary>
        static void ForestAtlasIsBaked()
        {
            var png = Png.Encode(ForestAtlasBaker.Bake(), ForestTreeAtlas.WidthPx, ForestTreeAtlas.HeightPxAtlas);
            bool same = File.Exists(ForestAtlasBaker.AtlasPath) && File.ReadAllBytes(ForestAtlasBaker.AtlasPath).AsSpan().SequenceEqual(png);
            Check("лес: атлас деревьев в проекте = выпечка (forest-atlas)", same, "файл отличается или его нет");
        }

        /// <summary>Атлас и прямоугольник дерева сходятся: картинка дерева в клетке (непрозрачные
        /// точки) на карте встаёт основанием на место дерева, макушкой — на высоту H, полушириной —
        /// W (с точностью до точки атласа и толщины туши); линия обрезки — между основанием и
        /// макушкой. Мутанты: «основание по низу клетки», «рост по клетке», «зеркало перепутано»
        /// (проверяется по краям u), «без утопления в полог».</summary>
        static void ForestTreeQuadsFitAtlas()
        {
            var rgba = ForestAtlasBaker.Bake();
            int aw = ForestTreeAtlas.WidthPx, ah = ForestTreeAtlas.HeightPxAtlas, cs = ForestTreeAtlas.CellPx;
            var p = ForestParams.Default;
            int bad = 0; string why = "";
            foreach (var look in p.Looks)
            {
                int cell = ForestTreeAtlas.CellOf(look.Kind);
                int top = ah, bottom = -1, left = aw, right = -1;
                for (int y = 0; y < ah; y++)
                    for (int x = cell * cs; x < (cell + 1) * cs; x++)
                        if (rgba[(y * aw + x) * 4 + 3] >= 128) { top = Math.Min(top, y); bottom = Math.Max(bottom, y); left = Math.Min(left, x); right = Math.Max(right, x); }
                foreach (double hv in new[] { 0.2, 0.8 })
                {
                    double hgt = p.CanopyHeight * p.TreeHeightPerCanopy;
                    var t = new ForestTree { X = 100, Y = 200, Kind = look.Kind, H = (float)hgt, W = (float)(hgt * ForestTreeAtlas.Ratio(look.Tree)), Hv = (float)hv };
                    var q = ForestTreeAtlas.QuadOf(t, p, MapSide);
                    double sy = (q.Y1 - q.Y0) / ah, sx = (q.X1 - q.X0) / cs;
                    double baseY = q.Y0 + (bottom + 1) * sy, topY = q.Y0 + top * sy;
                    // Половина туши контура (+ точка сглаживания) — в единицах мира: у ели и кроны
                    // линия 2,5 точки атласа, у ствола пальмы — 5,2.
                    double ink = (look.Tree == TreeShape.Palm ? 6 : 3.5) * sy;
                    bool mirrored = q.U0 > q.U1;
                    bool ok = Math.Abs(baseY - t.Y) <= ink
                              && (look.Tree == TreeShape.Palm || Math.Abs((t.Y - topY) - t.H) <= ink + (look.Tree == TreeShape.Round ? 0.045 * t.H : 0))   // бугорки кроны — до +3,9%
                              && q.Cut < t.Y && q.Cut > t.Y - t.H && q.Visible > 0 && q.Visible < t.H
                              && mirrored == (hv > 0.5)
                              && Math.Abs(Math.Min(q.U0, q.U1) - cell / (double)ForestTreeAtlas.Cells) < 1e-12;
                    if (look.Tree != TreeShape.Palm)
                        ok &= Math.Abs((right - left + 1) * sx / 2 - t.W) <= ink * 1.5;
                    if (!ok) { bad++; why = $" {look.Name}: основание {baseY:0.00} (дерево {t.Y}), рост {t.Y - topY:0.00} из {t.H:0.00}, полуширина {(right - left + 1) * sx / 2:0.00} из {t.W:0.00}, обрезка {q.Cut:0.00}"; }
                }
            }
            Check("лес: дерево из атласа встаёт на своё место, своего роста и ширины; обрезка между основанием и макушкой",
                  bad == 0, $"не так у {bad}{why}");
        }
    
        /// <summary>Дерево стоит над картой на высоте своего ОСНОВАНИЯ по той же шкале, что гора с
        /// подошвой там же (MountainQuads.Depth от 0 до высоты карты): южнее — выше, то есть ближе
        /// к камере. Полог в шейдере пишет ту же функцию — её стенд не видит, но числа шкалы
        /// (DepthLow/High, высота карты) слой берёт отсюда же. Мутанты: «по макушке», «шкала
        /// перевёрнута», «своя шкала у деревьев».</summary>
        static void TreeDepthSharesMountainScale()
        {
            var p = ForestParams.Default;
            int bad = 0;
            float prev = float.NegativeInfinity;
            for (double y = 20; y <= MapSide - 20; y += 20)          // с севера на юг
            {
                var t = new ForestTree { X = 100, Y = y, Kind = ForestKind.Pine, H = 10.5f, W = 3.15f, Hv = 0.3f };
                var q = ForestTreeAtlas.QuadOf(t, p, MapSide);
                float mountain = MountainQuads.Depth((float)(MapSide - y), 0f, MapSide);
                if (q.Depth != mountain || q.Depth <= prev) bad++;
                prev = q.Depth;
            }
            Check("лес: дерево — на высоте своего основания по шкале гор, южнее — ближе", bad == 0, $"не так в {bad} точках");
        }
    
        // ---------- шаг 5: граница леса на горах ----------

        /// <summary>Хребет поперёк хвойного (от (260, 300) до (440, 380), полуширина 35), горка в
        /// лиственном (100, 120) r 30 и горка у озера (185, 360) r 30 — клетки-горы остаются лесного
        /// биома, как на настоящей карте.</summary>
        static bool[] RidgeMountains()
        {
            var mtn = new bool[CellsPerSide * CellsPerSide];
            var a = new Vector2(260, 300); var b = new Vector2(440, 380);
            for (int c = 0; c < mtn.Length; c++)
            {
                var p = new Vector2((c % CellsPerSide + 0.5f) * CellSide, (c / CellsPerSide + 0.5f) * CellSide);
                var ab = b - a; float t = Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f);
                mtn[c] = Vector2.Distance(p, a + ab * t) < 35 || Vector2.Distance(p, new Vector2(100, 120)) < 30
                         || Vector2.Distance(p, new Vector2(185, 360)) < 30;      // горка у озера: маска гор подрезается берегом
            }
            return mtn;
        }

        /// <summary>Поле растра в прототипной раскладке (j·N + i, i = x/2, j = (480 − z)/2).</summary>
        static int[] ProtoLayout(ForestWorld w, Func<int, int> at)
        {
            int n = (int)(MapSide / w.Cell);
            var f = new int[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int x = i - w.Ox, y = j - n - w.Oy;
                    if (x >= 0 && y >= 0 && x < w.W && y < w.H) f[j * n + i] = at(y * w.W + x);
                }
            return f;
        }

        static ForestWorld RidgeForest()
        {
            var (map, kind, water, land) = ForestFixture();
            return FreshForest(map, kind, water, land, RidgeMountains());
        }

        /// <summary>Выгрузка для forest-golden.mjs mtn: тип клеток по точкам, вода, маска гор.</summary>
        static void ForestMtnDump()
        {
            var w = RidgeForest();
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"N\":").Append((int)(MapSide / w.Cell));
            void Arr(string name, int[] a)
            {
                sb.Append(",\"").Append(name).Append("\":[");
                for (int k = 0; k < a.Length; k++) { if (k > 0) sb.Append(','); sb.Append(a[k]); }
                sb.Append(']');
            }
            Arr("type", ProtoLayout(w, k => w.KindPt[k]));
            Arr("water", ProtoLayout(w, k => w.Land[k] ? 0 : 1));
            Arr("relief", ProtoLayout(w, k => w.MountainMask[k]));
            sb.Append('}');
            string path = HarnessFile("forest-mtn-input.json");
            File.WriteAllText(path, sb.ToString());
            Console.WriteLine($"→ {path}; дальше: node Tools/mountain-harness/forest-golden.mjs mtn");
        }

        /// <summary>С хребтом — как прототип: маска леса точка в точку и деревья дерево в дерево
        /// (прототип сам строит Dw, Dm, treeLine, лес и деревья по типу, воде и маске гор).
        /// Мутанты: «без границы леса», «граница без шума», «шум со своим зерном», «деревья без
        /// запаса у границы».</summary>
        static void ForestMtnMatchesPrototype()
        {
            var w = RidgeForest();
            var t = PlacedTrees(w);
            var g = JsonDocument.Parse(File.ReadAllText(HarnessFile("forest-mtn-golden.json"))).RootElement;
            var mine = ProtoLayout(w, k => w.Forest[k]);
            var gf = g.GetProperty("forest");
            int badF = 0, k0 = 0;
            foreach (var e in gf.EnumerateArray()) { if (e.GetInt32() != mine[k0]) badF++; k0++; }
            var gt = g.GetProperty("trees");
            int n = gt.GetArrayLength(), badT = 0;
            for (int k = 0; k < Math.Min(n, t.Count); k++)
            {
                var e = gt[k]; var c = t[k];
                if (e.GetProperty("id").GetInt32() != c.Id || e.GetProperty("t").GetInt32() != (int)c.Kind) badT++;
            }
            int mtnPts = 0, cutPts = 0;
            for (int k = 0; k < w.Forest.Length; k++)
            {
                if (w.MountainMask[k] != 0) mtnPts++;
                if (w.KindPt[k] != 0 && w.Land[k] && w.Dw[k] >= 1.5f && w.Forest[k] == 0) cutPts++;
            }
            Check("лес с хребтом: маска леса и деревья — как в прототипе",
                  badF == 0 && n == t.Count && badT == 0 && mtnPts > 500 && cutPts > 200,
                  $"точек леса не совпало {badF}, деревьев прототип {n} / C# {t.Count}, не совпало {badT}; гор {mtnPts}, срезано границей {cutPts}");
        }

        /// <summary>Правила ТЗ: леса нет глубже границы (Dm ≥ treeLine), деревьев нет глубже
        /// treeLine − 0,25·TreeLine, но лес на склоны заходит (есть лес с Dm &gt; 0). Мутант: «лес
        /// не заходит в горы» (Dm &gt; 0 → нет леса).</summary>
        static void ForestMtnFollowsRules()
        {
            var w = RidgeForest();
            var t = PlacedTrees(w);
            var p = ForestParams.Default;
            int deep = 0, onSlope = 0, badTree = 0;
            for (int k = 0; k < w.Forest.Length; k++)
            {
                if (w.Forest[k] == 0) continue;
                if (w.Dm[k] >= w.TreeLineAt[k]) deep++;
                if (w.Dm[k] > 2) onSlope++;
            }
            for (int a = 0; a < t.Count; a++)
            {
                int i = (int)Math.Floor(t[a].X / w.Cell) - w.Ox, j = (int)Math.Floor((t[a].Y - MapSide) / w.Cell) - w.Oy;
                double lim = ForestWorld.TreeLine(p, t[a].X, t[a].Y) - 0.25 * p.TreeLine;
                if (w.Dm[j * w.W + i] > lim + 2 * w.Cell) badTree++;
            }
            Check("лес с хребтом: нет леса глубже границы, нет деревьев у границы, склоны в лесу есть",
                  deep == 0 && badTree == 0 && onSlope > 50, $"глубже границы {deep}, деревьев у границы {badTree}, леса на склонах {onSlope}");
        }

        /// <summary>Кисть гор по лесу: локальный пересчёт = полный (текстура, точные поля, маска гор,
        /// деревья). Мутанты: «маска гор без запаса сглаживания», «Dm без окна».</summary>
        static void ForestMtnStrokeLocalEqualsFull()
        {
            var (map, kind, water, land) = ForestFixture();
            var mtn = RidgeMountains();
            var w = FreshForest(map, kind, water, land, mtn);
            int worst = 0, steps = 0, local = 0;
            void Step()
            {
                for (int c = 0; c < mtn.Length; c++) w.MountainInput[c] = mtn[c] && !water[c];
                w.Update(false, land);
                steps++; if (w.LastWasLocal) local++;
                var full = FreshForest(map, kind, water, land, mtn);
                int diff = 0;
                for (int k = 0; k < full.Tex.Length; k++) if (full.Tex[k] != w.Tex[k]) diff++;
                for (int k = 0; k < full.D.Length; k++)
                    if (full.D[k] != w.D[k] || full.Dm[k] != w.Dm[k] || full.MountainMask[k] != w.MountainMask[k] || full.Forest[k] != w.Forest[k]) diff++;
                var tf = PlacedTrees(full); var tw = PlacedTrees(w);
                if (tf.Count != tw.Count) diff++;
                else for (int k = 0; k < tf.Count; k++) if (tf[k].Id != tw[k].Id) diff++;
                worst = Math.Max(worst, diff);
            }
            void Paint(Vector2 at, float r, bool on)
            {
                for (int c = 0; c < mtn.Length; c++)
                {
                    var p = new Vector2((c % CellsPerSide + 0.5f) * CellSide, (c / CellsPerSide + 0.5f) * CellSide);
                    if (Vector2.Distance(p, at) < r) mtn[c] = on;
                }
            }
            Paint(new Vector2(150, 300), 25, true); Step();      // новая гора посреди лиственного
            Paint(new Vector2(170, 310), 20, true); Step();      // нарастить
            Paint(new Vector2(350, 340), 30, false); Step();     // пробить хребет
            Paint(new Vector2(150, 300), 40, false); Step();     // стереть
            Check("лес с хребтом: кисть гор — локальный пересчёт = полный (поля, маска гор, деревья)",
                  worst == 0 && local == steps, $"худший мазок: {worst} расхождений; локальных {local} из {steps}");
        }
    
        /// <summary>Маска гор у леса — та же, что у слоя гор (MountainWorld) на той же карте:
        /// иначе граница леса легла бы мимо нарисованных гор. Мутанты: «без сглаживания», «без
        /// подрезки по суше».</summary>
        static void ForestMtnMaskIsMountainLayers()
        {
            var (map, kind, water, land) = ForestFixture();
            var mtn = RidgeMountains();
            var f = FreshForest(map, kind, water, land, mtn);
            var m = new MountainWorld(PlacementParams.Default);
            m.Reset(map, MapSide);
            m.SetLand(land);
            for (int c = 0; c < mtn.Length; c++) m.Input[c] = mtn[c] && !water[c];
            Array.Copy(water, m.WaterInput, water.Length);
            m.Update(true, land);
            int bad = 0, on = 0;
            for (int y = 0; y < f.H; y++)
                for (int x = 0; x < f.W; x++)
                {
                    byte a = f.MountainMask[y * f.W + x], b = m.MaskAt(f.Ox + x, f.Oy + y);
                    if (a != b) { bad++; if (bad <= 3) Console.WriteLine($"    точка мира ({(f.Ox + x + 0.5) * 2}, {-(f.Oy + y + 0.5) * 2}): лес {a}, горы {b}"); }
                    if (a != 0) on++;
                }
            Check("лес с хребтом: маска гор у леса = маска слоя гор", bad == 0 && on > 500, $"не совпало точек {bad}, гор {on}");
        }
    
        /// <summary>Кисть гор по сплошному лесу карты 480×480: мазок ≤ 4 мс (медиана) без мусора;
        /// полный пересчёт (открытие, отпускание кисти) — для сведения. Мутант: «каждый мазок —
        /// полный пересчёт».</summary>
        static void ForestMtnStrokeIsFast()
        {
            var map = SquareMap();
            var kind = new byte[map.Count];
            var water = new bool[map.Count];
            for (int c = 0; c < kind.Length; c++) kind[c] = (byte)ForestKind.Pine;
            var mtn = RidgeMountains();
            var w = FreshForest(map, kind, water, null, mtn);
            var sw = new Stopwatch();
            var times = new List<double>(64);
            long bytes = 0; int local = 0;
            for (int pass = 0; pass < 3; pass++)
                for (int k = 0; k < 12; k++)
                {
                    var at = new Vector2(60 + 8 * k, 200);
                    bool on = (k + pass) % 2 == 0;
                    for (int c = 0; c < mtn.Length; c++)
                    {
                        var center = new Vector2((c % CellsPerSide + 0.5f) * CellSide, (c / CellsPerSide + 0.5f) * CellSide);
                        if (Vector2.Distance(center, at) <= 12) w.MountainInput[c] = on;
                    }
                    long a0 = GC.GetAllocatedBytesForCurrentThread();
                    sw.Restart(); w.Update(false); sw.Stop();
                    long a1 = GC.GetAllocatedBytesForCurrentThread();
                    if (pass < 2) continue;
                    times.Add(sw.Elapsed.TotalMilliseconds); bytes += a1 - a0;
                    if (w.LastWasLocal) local++;
                }
            times.Sort();
            sw.Restart();
            for (int k = 0; k < 5; k++) w.Update(true);
            double fullMs = sw.Elapsed.TotalMilliseconds / 5;
            Check("лес с хребтом: мазок кисти гор ≤ 4 мс и без мусора",
                  times[times.Count / 2] <= 4 && bytes == 0 && local == times.Count,
                  $"медиана {times[times.Count / 2]:0.00} мс, макс {times[^1]:0.00}, мусор {bytes} Б, локальных {local}/{times.Count}; полный пересчёт {fullMs:0.0} мс");
            Console.WriteLine($"    (мазок: медиана {times[times.Count / 2]:0.00} мс, макс {times[^1]:0.00}; полный пересчёт {fullMs:0.0} мс)");
        }
    
        /// <summary>Перенос старых сохранений (формат ≤ 19 → 20): рельеф и биом из старых полей —
        /// ровно прежние правила шага 1, записанные здесь заново, независимо от CellTerrainRules.
        /// Перебор всех сочетаний. Мутанты: «озеро при переносе стало морем», «гора с &gt; 0,5»,
        /// «гора важнее воды», «нарисованный биом (правка климата) потерян при переносе».</summary>
        static void CellTerrainMatchesOldRules()
        {
            int bad = 0, n = 0;
            var seen = new HashSet<CellTerrain>();
            foreach (int wo in new[] { 0, 1, 2, 3 })
                foreach (bool ocean in new[] { false, true })
                    foreach (var stored in new[] { Biome.Lake, Biome.Grassland, Biome.Ocean, Biome.Beach })
                        foreach (float? eo in new float?[] { null, 0.2f, 0.5f, 0.8f })
                            foreach (float h in new[] { 0f, 0.49f, 0.5f, 0.9f })
                                foreach (float? tOv in new float?[] { null, 0.9f })
                                {
                                    float temp = 0.1f, hum = 0.1f, mOv = 0.1f;
                                    var (t, b) = CellTerrainRules.FromLegacy(h, ocean, temp, hum, eo, wo, tOv, tOv.HasValue ? mOv : (float?)null, stored);
                                    bool isO = wo == 3 || (wo == 0 && ocean);
                                    bool isL = wo == 2 || (wo == 0 && !ocean && stored == Biome.Lake);
                                    var want = isO ? CellTerrain.Sea : isL ? CellTerrain.Lake
                                             : (eo ?? h) >= 0.5f ? CellTerrain.Mountain : CellTerrain.Land;
                                    var wantB = isO ? Biome.Ocean : isL ? Biome.Lake
                                              : BiomeMatrix.Get(BiomeMatrix.Level5(tOv ?? temp), BiomeMatrix.Level5(tOv.HasValue ? mOv : hum));
                                    if (t != want || b != wantB) bad++;
                                    seen.Add(t); n++;
                                }
            // Нарисованная пустыня (правка климата жарко+сухо) на холодной клетке переносится пустыней.
            var (_, painted) = CellTerrainRules.FromLegacy(0.3f, false, 0.05f, 0.9f, null, 0, 0.9f, 0.1f, Biome.Tundra);
            Check("клетка: перенос старых сохранений — рельеф и биом по прежним правилам; нарисованное цело",
                  bad == 0 && seen.Count == 4 && painted == Biome.Desert, $"не так в {bad} из {n}, видов {seen.Count}, нарисованное → {painted}");
        }

        static VoronoiCell Cell(int id, CellTerrain t = CellTerrain.Land, Biome b = Biome.Grassland)
            => new VoronoiCell(id, new Vector2(id, 0))
               { Terrain = t, Biome = t == CellTerrain.Sea ? Biome.Ocean : t == CellTerrain.Lake ? Biome.Lake : b };

        static Func<int, VoronoiCell> Lookup(params VoronoiCell[] cs)
        {
            var d = cs.ToDictionary(c => c.Id);
            return id => d.TryGetValue(id, out var c) ? c : null;
        }

        static void Link(VoronoiCell a, VoronoiCell b) { a.NeighborIds.Add(b.Id); b.NeighborIds.Add(a.Id); }

        /// <summary>Каждый биом списка встаёт на сушу и на гору ровно как выбран, рельеф не меняется;
        /// вода и не-списочные биомы («Побережье», «Океан») не красятся. Мутанты: «на горе не
        /// красить», «вода красится».</summary>
        static void CellEditPaintsBiomeAnywhere()
        {
            int bad = 0;
            foreach (var b in CellEdit.PaintableBiomes)
                foreach (var t in new[] { CellTerrain.Land, CellTerrain.Mountain })
                {
                    var c = Cell(1, t, Biome.IceWaste);
                    CellEdit.SetBiome(c, b);
                    if (c.Biome != b || c.Terrain != t) bad++;
                }
            var w = Cell(3, CellTerrain.Sea); CellEdit.SetBiome(w, Biome.Desert);
            var l = Cell(4); CellEdit.SetBiome(l, Biome.Beach); CellEdit.SetBiome(l, Biome.Ocean);
            Check("клетка: каждый биом встаёт на сушу и гору как выбран; вода и «Побережье» — нет",
                  bad == 0 && w.Biome == Biome.Ocean && l.Biome == Biome.Grassland && CellEdit.PaintableBiomes.Length == 18
                  && !CellEdit.PaintableBiomes.Contains(Biome.Beach), $"не так в {bad}, вода={w.Biome}, суша={l.Biome}");
        }

        /// <summary>Правка воды рядом с нарисованным биомом его не трогает: сушу превратили в воду
        /// у моря (стала морем), сшивка сделала её озером — сосед остался пустыней. Мутант:
        /// «Побережье вокруг правки».</summary>
        static void CellEditWaterKeepsBiome()
        {
            var a = Cell(1); var b = Cell(2); var sea = Cell(3, CellTerrain.Sea);
            Link(a, b); Link(b, sea); Link(a, sea);
            var look = Lookup(a, b, sea);
            CellEdit.SetBiome(a, Biome.Desert);
            CellEdit.SetWater(b, look);
            bool wasSea = b.Terrain == CellTerrain.Sea && b.Biome == Biome.Ocean;
            CellEdit.SetSeaOrLake(b, sea: false);
            bool nowLake = b.Terrain == CellTerrain.Lake && b.Biome == Biome.Lake;
            var lone = Cell(5); CellEdit.SetWater(lone, Lookup(lone));
            Check("клетка: правка воды рядом не меняет нарисованный биом; вода у моря — море, без моря — озеро",
                  a.Biome == Biome.Desert && wasSea && nowLake && lone.Terrain == CellTerrain.Lake,
                  $"a={a.Biome} море={wasSea} озеро={nowLake} одинокая={lone.Terrain}");
        }

        /// <summary>Новая суша на месте воды берёт САМЫЙ ЧАСТЫЙ биом соседей-суши — не первого
        /// соседа (тайга); нет соседей-суши — луга, а не пустой биом «Океан». Сушу не трогает.
        /// Мутанты: «первый сосед», «без соседей — пустой биом».</summary>
        static void CellEditNewLandTakesNeighbors()
        {
            var w = Cell(1, CellTerrain.Lake);
            var l1 = Cell(2); var l2 = Cell(3); var l3 = Cell(4); var s = Cell(5, CellTerrain.Sea);
            Link(w, l1); Link(w, l2); Link(w, l3); Link(w, s);
            CellEdit.SetBiome(l1, Biome.Taiga); CellEdit.SetBiome(l2, Biome.Desert); CellEdit.SetBiome(l3, Biome.Desert);
            CellEdit.SetLandFromWater(w, Lookup(w, l1, l2, l3, s));
            bool takes = w.Biome == Biome.Desert && w.Terrain == CellTerrain.Land;

            var lone = Cell(6, CellTerrain.Sea); var s2 = Cell(7, CellTerrain.Sea); Link(lone, s2);
            CellEdit.SetLandFromWater(lone, Lookup(lone, s2));
            var dry = Cell(8, CellTerrain.Mountain, Biome.Savanna); CellEdit.SetLandFromWater(dry, Lookup(dry));
            Check("клетка: новая суша берёт самый частый биом соседей-суши (нет их — луга); суша не трогается",
                  takes && lone.Biome == CellEdit.FallbackLandBiome && lone.Terrain == CellTerrain.Land
                  && dry.Terrain == CellTerrain.Mountain && dry.Biome == Biome.Savanna,
                  $"w={w.Biome}/{w.Terrain} одинокая={lone.Biome} гора={dry.Terrain}/{dry.Biome}");
        }

        /// <summary>Горы: поднять — «Горы» и «поменялось», повтор — «нет», стереть — «Суша»; биом
        /// остаётся; на воде — ничего. Отмена возвращает рельеф и биом. Мутанты: «всегда
        /// поменялось», «отмена не вернула рельеф».</summary>
        static void CellEditMountain()
        {
            var c = Cell(1); CellEdit.SetBiome(c, Biome.Savanna);
            var undo = new BrushUndoManagerProbe(c);
            bool up = CellEdit.SetMountain(c, true) && c.Terrain == CellTerrain.Mountain;
            bool again = !CellEdit.SetMountain(c, true);
            bool down = CellEdit.SetMountain(c, false) && c.Terrain == CellTerrain.Land;
            CellEdit.SetMountain(c, true); CellEdit.SetBiome(c, Biome.Desert);
            undo.Restore();
            bool restored = c.Terrain == CellTerrain.Land && c.Biome == Biome.Savanna;
            var w = Cell(2, CellTerrain.Sea);
            bool water = !CellEdit.SetMountain(w, true) && w.Terrain == CellTerrain.Sea;
            Check("клетка: горы ставятся и стираются, биом остаётся, вода не трогается, отмена возвращает",
                  up && again && down && water && restored, $"{up} {again} {down} {water} отмена={restored}");
        }

        /// <summary>Отмена мазка — тот же снимок, что у BrushUndoManager (CellSnapshot).</summary>
        sealed class BrushUndoManagerProbe
        {
            readonly VoronoiCell cell; readonly CellSnapshot snap;
            public BrushUndoManagerProbe(VoronoiCell c) { cell = c; snap = CellSnapshot.Capture(c); }
            public void Restore() => snap.RestoreOverridesTo(cell);
        }

        // ── Пятна тона: копия vn/mottle из ForestCanopy.shader (тот же хэш hsh/h01) ──
        static uint Hsh(int cx, int cy, uint s)
        {
            uint x = unchecked((uint)cx * 374761393u + (uint)cy * 668265263u + s * 1274126177u);
            x = unchecked((x ^ (x >> 13)) * 1274126177u); x ^= x >> 16; x = unchecked(x * 2246822519u); x ^= x >> 13;
            return x;
        }
        static float H01(int cx, int cy, uint s) => (float)(Hsh(cx, cy, s) / 4294967295.0);
        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        static float Vn(float px, float py, uint s)
        {
            float ix = MathF.Floor(px), iy = MathF.Floor(py), fx = px - ix, fy = py - iy;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); int ax = (int)ix, ay = (int)iy;
            return Lerp(Lerp(H01(ax, ay, s), H01(ax + 1, ay, s), fx), Lerp(H01(ax, ay + 1, s), H01(ax + 1, ay + 1, s), fx), fy);
        }
        static float MottleM(float gx, float gy, uint seed) => Vn(gx / 34f, gy / 34f, seed + 70) * 0.65f + Vn(gx / 13f, gy / 13f, seed + 71) * 0.35f;
        static float Smooth(float e0, float e1, float x) { float t = Math.Clamp((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t); }
        static Vector3 Mottle(Vector3 b, Vector3 shade, float m, float k)
        {
            b = Vector3.Lerp(b, Vector3.Lerp(b, shade, 0.55f), Smooth(0.54f, 0.70f, m) * k);
            b = Vector3.Lerp(b, b * 1.16f + new Vector3(0.015f, 0.025f, 0f), Smooth(0.44f, 0.28f, m) * k);
            return b;
        }

        /// <summary>Лес 150×100 клеток: крупных (≥ 60 клеток) тёмных участков в среднем по 8 сидам
        /// 3–6, и светлых тоже 3–6; при силе 0 цвет тот же бит в бит; пятна заметны
        /// (тёмное ≥ 10 % темнее, светлое ≥ 8 % светлее). Мутанты: масштаб 34 → 8 (рябь вместо
        /// пятен — участков много и мелких), «пятна выключены».</summary>
        static void MottlePatches()
        {
            const int W = 150, Hh = 100;
            var counts = new List<int>(); var dk = new List<int>(); var lt = new List<int>();
            foreach (uint seed in new uint[] { 1, 7, 42, 99, 123, 777, 2024, 31337 })
            {
                var m = new float[W * Hh];
                for (int y = 0; y < Hh; y++) for (int x = 0; x < W; x++) m[y * W + x] = MottleM(x + 0.5f + seed % 97, y + 0.5f, seed);
                int big = 0;
                foreach (bool dark in new[] { true, false })
                {
                    int before = big;
                    var seen = new bool[W * Hh];
                    for (int i = 0; i < W * Hh; i++)
                    {
                        if (seen[i] || !(dark ? m[i] > 0.62f : m[i] < 0.36f)) continue;
                        int area = 0; var st = new Stack<int>(); st.Push(i); seen[i] = true;
                        while (st.Count > 0)
                        {
                            int c = st.Pop(); area++; int cx = c % W, cy = c / W;
                            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                            {
                                int nx = cx + dx, ny = cy + dy; if (nx < 0 || ny < 0 || nx >= W || ny >= Hh) continue;
                                int n = ny * W + nx; if (seen[n] || !(dark ? m[n] > 0.62f : m[n] < 0.36f)) continue;
                                seen[n] = true; st.Push(n);
                            }
                        }
                        if (area >= 60) big++;
                    }
                    (dark ? dk : lt).Add(big - before);
                }
                counts.Add(big);
            }
            double avg = counts.Average(), avgD = dk.Average(), avgL = lt.Average();
            var fill = new Vector3(0.36f, 0.42f, 0.25f); var shade = new Vector3(0.18f, 0.22f, 0.14f);
            bool zero = true;
            for (float mm = 0; mm <= 1; mm += 0.01f) zero &= Mottle(fill, shade, mm, 0f) == fill;
            float darkL = Mottle(fill, shade, 0.75f, 0.85f).X / fill.X, lightL = Mottle(fill, shade, 0.2f, 0.85f).X / fill.X;
            Check("лес: пятна тона — по 3–6 крупных тёмных и светлых участков на лес 150×100, при 0 цвет прежний, пятна заметны",
                  avgD >= 3 && avgD <= 6 && avgL >= 3 && avgL <= 6 && zero && darkL <= 0.9f && lightL >= 1.08f,
                  $"тёмных {avgD:F1} [{string.Join(",", dk)}], светлых {avgL:F1} [{string.Join(",", lt)}], ноль={zero}, тёмн={darkL:F2} светл={lightL:F2}");
        }

        /// <summary>Шейдер: пятна от ЗЕМЛИ (g у полога, w+(0,hit) у елей), а не от экрана, и ДО
        /// штриховки — штрих и тушь поверх. Мутанты: «mottle от i.pos», «mottle после штриховки»,
        /// «_Mottle не передаётся».</summary>
        static void MottleShaderWiring()
        {
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
            string sh = File.ReadAllText(Path.Combine(root, "Assets/WorldGen/Rendering/Forests/ForestCanopy.shader"));
            string layer = File.ReadAllText(Path.Combine(root, "Assets/WorldGen/Rendering/Forests/ForestLayer.cs"));
            int top = sh.IndexOf("_Dark[t].rgb, g, seed);"), topHatch = sh.IndexOf("hatchL * smoothstep(0.15, 0.45, sh)");
            int fir = sh.IndexOf("_Dark[2].rgb, w + float2(0, hit), seed);"), firHatch = sh.IndexOf("hatchL * step(0.0, bdx)");
            bool ok = top > 0 && topHatch > top && fir > 0 && firHatch > fir
                      && sh.Contains("float m = vn(g / 34.0, seed + 70u) * 0.65 + vn(g / 13.0, seed + 71u) * 0.35;")
                      && layer.Contains("SetFloat(\"_Mottle\", (float)p.ForestMottle)") && new ForestParams().ForestMottle == 0.85;
            Check("лес: пятна в шейдере — от земли, до штриховки, сила 0,85 передаётся", ok,
                  $"полог {top}/{topHatch}, ели {fir}/{firHatch}");
        }
    
        /// <summary>Фактура суши (ReliefDecor): у воды 0; суша — нижние ступени, горы выше; соседние
        /// клетки похожи (пологие холмы), далёкие — разные (по карте есть и низины, и холмы); одно место —
        /// одно число. Мутанты: «плоско» (без шума), «шахматка» (только разброс клетки), «горы не выше».</summary>
        static void ReliefDecorTexture()
        {
            var rnd = new Random(5);
            var cells = new List<VoronoiCell>();
            for (int i = 0; i < 4000; i++)
                cells.Add(new VoronoiCell(i, new Vector2((float)rnd.NextDouble() * 750f, (float)rnd.NextDouble() * 750f)) { Terrain = CellTerrain.Land });
            int salt = ReliefDecor.SaltOf(cells);
            var h = cells.Select(c => ReliefDecor.HeightOf(c, salt)).ToArray();
            // соседи: пары ближе 8 единиц; далёкие: пары на расстоянии > 200
            double near = 0, far = 0; int nn = 0, nf = 0;
            for (int i = 0; i < cells.Count; i++)
                for (int j = i + 1; j < cells.Count && (nn < 3000 || nf < 3000); j += 7)
                {
                    float d = Vector2.Distance(cells[i].Site, cells[j].Site);
                    if (d < 8f && nn < 3000) { near += Math.Abs(h[i] - h[j]); nn++; }
                    else if (d > 200f && nf < 3000) { far += Math.Abs(h[i] - h[j]); nf++; }
                }
            near /= Math.Max(1, nn); far /= Math.Max(1, nf);
            int lowBand = h.Count(x => x < 0.2f), highBand = h.Count(x => x >= 0.3f);
            bool landRange = h.All(x => x >= 0f && x < 0.5f);
            var m = new VoronoiCell(1, cells[1].Site) { Terrain = CellTerrain.Mountain };
            var w = new VoronoiCell(2, cells[2].Site) { Terrain = CellTerrain.Sea };
            bool mountain = ReliefDecor.HeightOf(m, salt) >= 0.5f;
            bool water = ReliefDecor.HeightOf(w, salt) == 0f;
            bool stable = ReliefDecor.HeightOf(cells[3], salt) == h[3] && ReliefDecor.SaltOf(cells) == salt;
            Check("карта: фактура суши — пологие холмы (соседи похожи, по карте разное), горы выше, вода 0",
                  nn > 100 && near < far * 0.5 && lowBand > 200 && highBand > 200 && landRange && mountain && water && stable,
                  $"соседи {near:F3} / далёкие {far:F3} (пар {nn}/{nf}), низин {lowBand}, холмов {highBand}, суша<0,5 {landRange}, гора {mountain}, вода {water}, стабильно {stable}");
        }

        /// <summary>Теплота биома (оттенок карты, шаг 3): есть у каждого рисуемого биома, в [0,1],
        /// холодные (ледники, тундра) холоднее умеренных (луга, лес), те — жарких (пустыня,
        /// тропический лес); вода нейтральна (0,5). Мутанты: «теплоты нет у биома» (0,5 всем),
        /// «шкала перевёрнута».</summary>
        static void BiomeWarmthOrdered()
        {
            float W(Biome b) => BiomeMatrix.Warmth(b);
            bool all = CellEdit.PaintableBiomes.All(b => W(b) >= 0f && W(b) <= 1f);
            float cold = new[] { Biome.Glacier, Biome.Tundra, Biome.IceWaste, Biome.Snow }.Max(W);
            float mild = new[] { Biome.Grassland, Biome.Forest, Biome.Steppe }.Min(W);
            float mildMax = new[] { Biome.Grassland, Biome.Forest, Biome.Steppe }.Max(W);
            float hot = new[] { Biome.Desert, Biome.TropicalForest }.Min(W);
            Check("клетка: теплота биома есть у каждого и растёт от холодных к жарким; вода нейтральна",
                  all && cold < mild && mildMax < hot && W(Biome.Ocean) == 0.5f && W(Biome.Lake) == 0.5f,
                  $"холод ≤{cold:F2} умер {mild:F2}..{mildMax:F2} жар ≥{hot:F2}");
        }
    }
}
