using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using WorldGen.Generation.Mountains;

namespace MountainHarness
{
    /// <summary>
    /// Проверки MountainWorld (шаг 4а): горы на весь мир, локальный пересчёт под кистью, ноль
    /// мусора, тайлы. Эталон — MountainPlacement (сверен с прототипом 1570/1570).
    /// </summary>
    static partial class Program
    {
        static void WorldChecks()
        {
            Console.WriteLine("── Горы на весь мир (MountainWorld) ──");
            WorldFullMatchesPlacement();
            WorldMaskMatchesPolygons();
            LocalMatchesFull();
            StrokeTouchesOnlyNearbyTiles();
            StrokeIsFastAndClean();
            MountainsGrowOnReclaimedSea();
            CoastRetreatUncoversMountains();
        }

        /// <summary>Полный пересчёт мира = эталон MountainPlacement на маске прототипа.
        /// Мутанты: другой порядок равных приоритетов; соседи без окна вёдер 3×3.</summary>
        static void WorldFullMatchesPlacement()
        {
            var mask = GoldenMask();
            var want = MountainPlacement.Place(mask, PlacementParams.Default);
            var world = new MountainWorld(PlacementParams.Default);
            world.LoadMask(mask);
            var got = world.Snapshot();
            var map = got.ToDictionary(m => (m.I, m.J));
            int bad = 0; string first = null;
            foreach (var m in want)
            {
                if (map.TryGetValue((m.I, m.J), out var o) && o.X == m.X && o.Y == m.Y && o.R == m.R && o.Tier == m.Tier
                    && o.Kind == m.Kind && o.HalfWidth == m.HalfWidth && o.Height == m.Height && o.Thickness == m.Thickness) continue;
                bad++; first ??= $"гора ({m.I},{m.J})";
            }
            Check("мир: полный пересчёт = эталон расстановки", want.Count > 1000 && got.Count == want.Count && bad == 0,
                  $"эталон {want.Count}, мир {got.Count}, расхождений {bad}; {first}");
        }

        // ── карта из квадратных клеток ──

        const float MapSide = 480f, CellSide = 15f;
        static readonly int CellsPerSide = (int)(MapSide / CellSide);

        static List<IReadOnlyList<Vector2>> SquareMap()
        {
            var list = new List<IReadOnlyList<Vector2>>();
            for (int cy = 0; cy < CellsPerSide; cy++)
                for (int cx = 0; cx < CellsPerSide; cx++)
                {
                    float x = cx * CellSide, z = cy * CellSide;
                    list.Add(new[] { new Vector2(x, z), new Vector2(x + CellSide, z), new Vector2(x + CellSide, z + CellSide), new Vector2(x, z + CellSide) });
                }
            return list;
        }

        /// <summary>Мазок: клетки, чей центр ближе radius к точке, становятся горами (или нет).</summary>
        static void Paint(bool[] input, Vector2 at, float radius, bool value)
        {
            for (int cy = 0; cy < CellsPerSide; cy++)
                for (int cx = 0; cx < CellsPerSide; cx++)
                {
                    var c = new Vector2((cx + 0.5f) * CellSide, (cy + 0.5f) * CellSide);
                    if (Vector2.Distance(c, at) <= radius) input[cy * CellsPerSide + cx] = value;
                }
        }

        static MountainWorld FreshWorld(List<IReadOnlyList<Vector2>> map, bool[] input, Func<Vector2, bool> land = null)
        {
            var w = new MountainWorld(PlacementParams.Default);
            w.Reset(map, MapSide);
            w.SetLand(land);
            Array.Copy(input, w.Input, input.Length);
            w.Update(true);
            return w;
        }

        /// <summary>Маска из растра клеток = маска MountainPlacement.BuildMask из многоугольников
        /// гор, с подрезкой по суше. Мутанты: подрезка не применена; клетка не своя.</summary>
        static void WorldMaskMatchesPolygons()
        {
            var map = SquareMap();
            var input = new bool[map.Count];
            Paint(input, new Vector2(240, 240), 110, true);
            Paint(input, new Vector2(330, 250), 30, false);
            Func<Vector2, bool> land = q => q.X < 300 || q.Y > 230;    // мир: вода в правом нижнем углу
            var world = FreshWorld(map, input, land);
            var polys = map.Where((_, k) => input[k]).ToList();
            var want = MountainPlacement.BuildMask(MountainQuads.ToPlacementSpace(polys), MountainQuads.LandInPlacementSpace(land));
            int wox = (int)Math.Round(want.Ox / want.Cell), woy = (int)Math.Round(want.Oy / want.Cell);
            int bad = 0, filled = 0;
            for (int y = 0; y < want.H; y++)
                for (int x = 0; x < want.W; x++)
                {
                    byte a = want.Cells[y * want.W + x];
                    if (a != 0) filled++;
                    if (world.MaskAt(wox + x, woy + y) != a) { bad++; if (bad <= 6) Console.WriteLine($"    маска: ({(wox + x) * 2},{(woy + y) * 2}) эталон {a}"); }
                }
            Check("мир: маска из растра клеток = маска из многоугольников", filled > 1000 && bad == 0,
                  $"ячеек массы {filled}, расхождений {bad}");
        }

        static int Diff(List<PlacedMountain> a, List<PlacedMountain> b)
        {
            var map = b.ToDictionary(m => (m.I, m.J));
            int bad = b.Count;
            foreach (var m in a)
            {
                if (map.TryGetValue((m.I, m.J), out var o) && o.X == m.X && o.R == m.R && o.Tier == m.Tier && o.Kind == m.Kind
                    && o.HalfWidth == m.HalfWidth && o.Height == m.Height) bad--;
                else bad++;
            }
            return bad;
        }

        /// <summary>Серия мазков локально = полный пересчёт по тем же клеткам (не больше 2 % гор:
        /// допуск из-за приближения T и каскада отбора у кромки зоны, его снимает полный
        /// пересчёт по отпусканию кисти). Мутанты: окно D без проверки точности; отбор без
        /// принятых снаружи.</summary>
        static void LocalMatchesFull()
        {
            var map = SquareMap();
            var input = new bool[map.Count];
            Paint(input, new Vector2(150, 200), 70, true);
            Paint(input, new Vector2(330, 300), 45, true);
            var world = FreshWorld(map, input);

            var strokes = new (Vector2 at, float r, bool v)[]
            {
                (new Vector2(225, 205), 20, true), (new Vector2(240, 215), 20, true), (new Vector2(90, 140), 18, false),
                (new Vector2(380, 330), 16, true), (new Vector2(150, 200), 12, false), (new Vector2(300, 260), 25, true),
            };
            int local = 0, worst = 0, total = 0;
            foreach (var s in strokes)
            {
                Paint(input, s.at, s.r, s.v);
                Array.Copy(input, world.Input, input.Length);
                world.Update(false);
                if (world.LastWasLocal) local++;
                int d = Diff(world.Snapshot(), FreshWorld(map, input).Snapshot());
                worst = Math.Max(worst, d); total += d;
            }
            int all = world.MountainCount;
            Check("мир: мазки считаются локально и совпадают с полным пересчётом",
                  local == strokes.Length && worst * 50 <= all,
                  $"локальных {local}/{strokes.Length}, гор {all}, расхождений: худший мазок {worst}, всего {total}");

            world.Update(true);
            int after = Diff(world.Snapshot(), FreshWorld(map, input).Snapshot());
            Check("мир: полный пересчёт после мазков = с нуля", after == 0 && !world.LastWasLocal, $"расхождений {after}");
        }

        /// <summary>Мазок у края массива перезаливает ровно те тайлы, где горы поменялись, — и они
        /// рядом с мазком. Мутанты: помечать все тайлы зоны отбора; помечать все тайлы.</summary>
        static void StrokeTouchesOnlyNearbyTiles()
        {
            var map = SquareMap();
            var input = new bool[map.Count];
            Paint(input, new Vector2(240, 240), 200, true);
            var world = FreshWorld(map, input);
            var before = world.Snapshot().ToDictionary(m => (m.I, m.J));
            var at = new Vector2(50, 240);          // у западного края массива
            Paint(input, at, 20, false);
            Array.Copy(input, world.Input, input.Length);
            world.Update(false);
            var after = world.Snapshot().ToDictionary(m => (m.I, m.J));

            var want = new HashSet<int>();
            foreach (var key in before.Keys.Union(after.Keys))
            {
                bool had = before.TryGetValue(key, out var a), has = after.TryGetValue(key, out var b);
                if (had && has && a.X == b.X && a.R == b.R && a.Tier == b.Tier && a.Kind == b.Kind
                    && a.HalfWidth == b.HalfWidth && a.Height == b.Height && a.VariantRoll == b.VariantRoll) continue;
                want.Add(world.TileOfSlot(key.I, key.J));
            }
            var got = new HashSet<int>(world.DirtyTiles);
            double g = PlacementParams.Default.GridStepR * PlacementParams.Default.R;
            int far = 0;
            foreach (var key in after.Keys.Union(before.Keys))
                if (want.Contains(world.TileOfSlot(key.I, key.J)))
                {
                    double x = (key.I + 0.5) * g, z = -(key.J + 0.5) * g;   // ось y расстановки = −Z
                    if (Math.Abs(x - at.X) > 160 || Math.Abs(z - at.Y) > 160) far++;
                }
            Check("мир: мазок перезаливает ровно тайлы с изменившимися горами, и они рядом",
                  world.LastWasLocal && want.Count > 0 && got.SetEquals(want) && far == 0,
                  $"помечено {got.Count}, поменялось {want.Count} из {world.TileCount}, дальних гор {far}, локально {world.LastWasLocal}");
        }

        /// <summary>Кисть гор по морю: вода под ней становится сушей, и горы на новой суше обязаны
        /// встать — сразу, под кистью (ошибка ДМ 2026-12-11: выходила голая суша). Сигнала «суша
        /// поменялась» приложение не шлёт — движок замечает смену воды у клеток сам.
        /// Мутанты: снимок суши не обновляется; обновляется, но без пересчёта маски там.</summary>
        static void MountainsGrowOnReclaimedSea()
        {
            var map = SquareMap();
            var water = new bool[map.Count];
            for (int k = 0; k < map.Count; k++) water[k] = (k % CellsPerSide) * CellSide >= 240;   // восточная половина — море
            Func<Vector2, bool> land = q => !water[(int)(Math.Clamp(q.Y, 0, MapSide - 1) / CellSide) * CellsPerSide
                                                  + (int)(Math.Clamp(q.X, 0, MapSide - 1) / CellSide)];
            var input = new bool[map.Count];
            Paint(input, new Vector2(150, 240), 60, true);
            var world = new MountainWorld(PlacementParams.Default);
            world.Reset(map, MapSide);
            world.SetLand(land);
            Array.Copy(input, world.Input, input.Length);
            Array.Copy(water, world.WaterInput, water.Length);
            world.Update(true, land);
            int before = world.MountainCount;

            // Мазок в море: вода → суша → гора.
            var at = new Vector2(330, 240);
            for (int cy = 0; cy < CellsPerSide; cy++)
                for (int cx = 0; cx < CellsPerSide; cx++)
                    if (Vector2.Distance(new Vector2((cx + 0.5f) * CellSide, (cy + 0.5f) * CellSide), at) <= 50)
                    { water[cy * CellsPerSide + cx] = false; input[cy * CellsPerSide + cx] = true; }
            Array.Copy(input, world.Input, input.Length);
            Array.Copy(water, world.WaterInput, water.Length);
            world.Update(false, land);
            int nearNew = world.Snapshot().Count(m => Math.Abs(m.X - at.X) < 40 && Math.Abs(-m.Y - at.Y) < 40);
            Check("мир: горы встают на суше, отвоёванной у моря, прямо под кистью",
                  world.LastWasLocal && nearNew > 10 && world.MountainCount > before,
                  $"гор у мазка {nearNew}, всего {before} → {world.MountainCount}, локально {world.LastWasLocal}");
        }

        /// <summary>Берег сглажен и срезает край гор у самой воды. Море рядом засыпали сушей (кистью
        /// равнины, горы не трогая) — срез обязан уйти сразу, хотя ни одна клетка гор не менялась.
        /// Мутант: снимок суши обновлён, а маска там не пересчитана.</summary>
        static void CoastRetreatUncoversMountains()
        {
            var map = SquareMap();
            var water = new bool[map.Count];
            for (int k = 0; k < map.Count; k++) water[k] = (k % CellsPerSide) * CellSide >= 240;
            // Сглаженный берег: суша — дальше 8 ед. от центра любой водяной клетки по x.
            Func<Vector2, bool> land = q =>
            {
                int cy = (int)(Math.Clamp(q.Y, 0, MapSide - 1) / CellSide);
                for (int cx = 0; cx < CellsPerSide; cx++)
                    if (water[cy * CellsPerSide + cx] && Math.Abs(q.X - Math.Clamp(q.X, cx * CellSide, (cx + 1) * CellSide)) < 8) return false;
                return true;
            };
            var input = new bool[map.Count];
            for (int cy = 10; cy < 22; cy++)
                for (int cx = 8; cx < 16; cx++) input[cy * CellsPerSide + cx] = true;   // гряда x 120…240 вплотную к морю
            var world = new MountainWorld(PlacementParams.Default);
            world.Reset(map, MapSide);
            world.SetLand(land);
            Array.Copy(input, world.Input, input.Length);
            Array.Copy(water, world.WaterInput, water.Length);
            world.Update(true, land);
            // Восточная кромка гряды посередине (z = 240 → ячейка y = −120): ячейки x 116…119, центры 233…239 ед.
            int Strip() { int n = 0; for (int x = 116; x <= 119; x++) n += world.MaskAt(x, -120); return n; }
            int before = Strip();

            for (int cy = 0; cy < CellsPerSide; cy++) water[cy * CellsPerSide + 16] = false;   // засыпали полосу моря у гряды
            Array.Copy(water, world.WaterInput, water.Length);
            world.Update(false, land);
            int after = Strip();
            Check("мир: берег отступил — срез гор у воды уходит сразу",
                  before == 0 && after == 4 && world.LastWasLocal, $"кромка гряды в маске: было {before}, стало {after}, локально {world.LastWasLocal}");
        }

        /// <summary>«Страна» почти целиком в горах: мазок у края — не дольше 4 мс и без мусора.
        /// Мутанты: массив заводится заново на каждый пересчёт; полный пересчёт вместо локального.</summary>
        static void StrokeIsFastAndClean()
        {
            var map = SquareMap();
            var input = new bool[map.Count];
            Paint(input, new Vector2(240, 240), 230, true);
            var world = FreshWorld(map, input);
            var times = new List<double>();
            long bytes = 0; int local = 0;
            // Три прохода одним путём кисти (мазок попеременно стирает и ставит): в первых двух
            // списки тайлов один раз дорастают до своей длины — это не мусор под кистью; меряется
            // третий, повторяющий первый.
            var w = new Stopwatch();
            for (int pass = 0; pass < 3; pass++)
                for (int k = 0; k < 12; k++)
                {
                    Paint(input, new Vector2(40 + 6 * k, 120), 12, (k + pass) % 2 == 0 ? false : true);
                    Array.Copy(input, world.Input, input.Length);
                    long a0 = GC.GetAllocatedBytesForCurrentThread();
                    w.Restart();
                    world.Update(false);
                    w.Stop();
                    long a1 = GC.GetAllocatedBytesForCurrentThread();
                    if (pass < 2) continue;
                    times.Add(w.Elapsed.TotalMilliseconds); bytes += a1 - a0;
                    if (world.LastWasLocal) local++;
                }
            times.Sort();
            double med = times[times.Count / 2];
            Check("мир: мазок по «стране» ≤ 4 мс и без мусора", local == times.Count && med <= 4.0 && bytes == 0,
                  $"медиана {med:F2} мс (макс {times[^1]:F2}), мусор {bytes} байт, локальных {local}/{times.Count}, гор {world.MountainCount}");
        }
    }
}
