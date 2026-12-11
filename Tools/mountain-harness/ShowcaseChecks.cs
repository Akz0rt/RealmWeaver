using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WorldGen.Generation;
using WorldGen.Generation.Showcase;

namespace MountainHarness
{
    static partial class Program
    {
        static void ShowcaseChecks()
        {
            Console.WriteLine("Показ создания мира — снимки стадий:");
            RevealInteriorFirst();
            RevealNeverShowsWaterAsLand();
            ClimateDoesNotTouchCells();
            BiomesSnapshotIsCopy();
            Console.WriteLine("Показ создания мира — темп:");
            PacerHoldsEachStageMinimum();
            PacerWaitsForSlowStage();
            PacerNotDoneWithoutFinish();
            Console.WriteLine("Показ создания мира — кадры и растр:");
            LandRevealFollowsT();
            BiomesEndOnMapColors();
            LakeDiffersFromSea();
            RasterAndCoast();
            Console.WriteLine("Показ создания мира — горы и леса:");
            MarksAppearInTheirStages();
            MountainsShadedOnLaterStages();
        }

        /// <summary>Блок гор 5×5 и лес рядом. Этап «горы»: при t=0 виден только центр хребта, при t=1 —
        /// весь, леса ещё нет; этап «леса»: горы целиком, лес по порядку; «биомы» — знаков нет.
        /// Мутанты: «горы видны с этапа биомов», «порядок гор не изнутри».</summary>
        static void MarksAppearInTheirStages()
        {
            var (cells, corners) = ShowcaseGrid();
            int Id(int i, int j) => j * 20 + i;
            foreach (var c in cells)
            {
                bool land = Vector2.Distance(c.Site, new Vector2(10, 10)) <= 7f;
                c.Terrain = land ? CellTerrain.Land : CellTerrain.Sea;
                c.Biome = land ? Biome.Grassland : Biome.Ocean;
            }
            for (int j = 8; j <= 12; j++) for (int i = 8; i <= 12; i++) cells[Id(i, j)].Terrain = CellTerrain.Mountain;
            for (int j = 8; j <= 12; j++) for (int i = 5; i <= 7; i++) cells[Id(i, j)].Biome = Biome.Forest;
            var b = ShowcaseSnapshot.Capture(ShowcaseStage.Biomes, cells, corners, null, 0.5f);
            var m = b.As(ShowcaseStage.Mountains); var f = b.As(ShowcaseStage.Forests);
            int center = Id(10, 10), edge = Id(8, 10), wood = Id(6, 10);
            bool ok = ShowcaseFrames.Marks(b, center, 1f) == 0
                   && ShowcaseFrames.Marks(m, center, 0f) == ShowcaseFrames.MarkMountain && ShowcaseFrames.Marks(m, edge, 0f) == 0
                   && ShowcaseFrames.Marks(m, edge, 1f) == ShowcaseFrames.MarkMountain && ShowcaseFrames.Marks(m, wood, 1f) == 0
                   && ShowcaseFrames.Marks(f, edge, 0f) == ShowcaseFrames.MarkMountain && ShowcaseFrames.Marks(f, wood, 1f) == ShowcaseFrames.MarkForest
                   && ShowcaseFrames.Marks(f, Id(0, 0), 1f) == 0;
            Check("показ: горы проявляются на своём этапе от середины хребта, лес — на своём",
                  ok, $"биомы {ShowcaseFrames.Marks(b, center, 1f)}, горы t0 центр {ShowcaseFrames.Marks(m, center, 0f)} край {ShowcaseFrames.Marks(m, edge, 0f)}, лес {ShowcaseFrames.Marks(f, wood, 1f)}");
        }

        /// <summary>Гора на листе темнее равнины того же биома и остаётся тёмной на «лесах» и «береге».
        /// Мутант: «тень гор забыта после их этапа».</summary>
        static void MountainsShadedOnLaterStages()
        {
            var pal = TestPalette();
            var s = new ShowcaseSnapshot { Stage = ShowcaseStage.Coast, Water = new byte[] { 0, 0 }, Reveal = new[] { 0f, 0f },
                Biome = new[] { Biome.Steppe, Biome.Steppe }, Relief = new[] { 0.25f, 0.25f }, Warmth = new[] { 0.5f, 0.5f },
                Mountain = new[] { true, false }, Forest = new[] { false, false }, MountainReveal = new[] { 0f, 1f }, ForestReveal = new[] { 1f, 1f } };
            var o = new uint[2];
            ShowcaseFrames.CellColors(s, null, 0f, false, 0f, pal, o);
            Check("показ: гора темнее равнины и на последних этапах",
                  o[1] == pal.Biome[(int)Biome.Steppe] && o[0] == ShowcaseFrames.Mul(o[1], ShowcaseFrames.MountainShade), $"{o[0]:X8} {o[1]:X8}");
        }

        static ShowcasePalette TestPalette()
        {
            var p = new ShowcasePalette
            {
                Sea = 0x3060A0FF, SeaDeep = 0x102040FF, Lake = 0x40A0C0FF, Land = 0xD0C8A6FF, Grid = 0x202020FF,
                Ink = 0x101010FF, Cold = 0x8090C0FF, Warm = 0xC09060FF, Dry = 0xC0B070FF, Wet = 0x507050FF,
                Biome = new uint[32]
            };
            for (int i = 0; i < p.Biome.Length; i++) p.Biome[i] = 0x10203000u + (uint)(i * 0x050301) * 0x100u | 0xFFu;
            return p;
        }

        /// <summary>Этап «суша»: t=0 — всё море, t=1 — вся суша проявлена, вода — море.
        /// Мутант: «сравнение Reveal >= t».</summary>
        static void LandRevealFollowsT()
        {
            var pal = TestPalette();
            var s = new ShowcaseSnapshot { Stage = ShowcaseStage.Land, Water = new byte[] { 0, 0, 1 }, Reveal = new float[] { 0.2f, 1f, 1f } };
            var a = new uint[3]; var b = new uint[3]; var m = new uint[3];
            ShowcaseFrames.CellColors(s, null, 0f, false, 0f, pal, a);
            ShowcaseFrames.CellColors(s, null, 1f, false, 0f, pal, b);
            ShowcaseFrames.CellColors(s, null, 0.5f, false, 0f, pal, m);
            Check("показ: на этапе «суша» клетки проявляются по порядку",
                  a.All(c => c == pal.Sea) && b[0] == pal.Land && b[1] == pal.Land && b[2] == pal.Sea && m[0] == pal.Land && m[1] == pal.Sea,
                  $"t0 {string.Join(",", a.Select(c => c.ToString("X8")))} t1 {string.Join(",", b.Select(c => c.ToString("X8")))}");
        }

        /// <summary>Конец этапа «биомы» — ровно цвета карты: суша с фактурой 0,25 = цвет биома, озеро = Lake.
        /// Мутант: «рельеф не обнулён при 0,25».</summary>
        static void BiomesEndOnMapColors()
        {
            var pal = TestPalette();
            var prev = new ShowcaseSnapshot { Stage = ShowcaseStage.Climate, Water = new byte[] { 0, 2 }, Warmth = new[] { 0.8f, 0.5f }, Moisture = new[] { 0.3f, 0.5f } };
            var s = new ShowcaseSnapshot { Stage = ShowcaseStage.Biomes, Water = new byte[] { 0, 2 }, Reveal = new[] { 0f, 1f },
                Biome = new[] { Biome.Savanna, Biome.Lake }, Relief = new[] { 0.25f, 0f }, Warmth = new[] { 0.8f, 0.5f } };
            var o = new uint[2];
            ShowcaseFrames.CellColors(s, prev, 1f, false, 0f, pal, o);
            Check("показ: конец этапа «биомы» — цвета как на карте",
                  o[0] == pal.Biome[(int)Biome.Savanna] && o[1] == pal.Lake, $"{o[0]:X8} vs {pal.Biome[(int)Biome.Savanna]:X8}, озеро {o[1]:X8}");
        }

        /// <summary>Этап «вода», t=1: озеро другого цвета, чем море. Мутант: «озеро красится как море».</summary>
        static void LakeDiffersFromSea()
        {
            var pal = TestPalette();
            var s = new ShowcaseSnapshot { Stage = ShowcaseStage.Water, Water = new byte[] { 1, 2, 0 }, Reveal = new[] { 1f, 1f, 0f } };
            var o = new uint[3];
            ShowcaseFrames.CellColors(s, null, 1f, false, 0f, pal, o);
            Check("показ: озеро отличается от моря", o[1] == pal.Lake && o[0] != o[1] && o[2] == pal.Land, $"{o[0]:X8} {o[1]:X8} {o[2]:X8}");
        }

        /// <summary>Два квадрата: суша слева, вода справа, растр 20×10. Берег — последний столбец суши.
        /// Мутант: «берег со стороны воды».</summary>
        static void RasterAndCoast()
        {
            var land = new VoronoiCell(0, new Vector2(5, 5)) { Polygon = new List<Vector2> { new(0, 0), new(10, 0), new(10, 10), new(0, 10) } };
            var sea = new VoronoiCell(1, new Vector2(15, 5)) { Polygon = new List<Vector2> { new(10, 0), new(20, 0), new(20, 10), new(10, 10) } };
            var ids = ShowcaseFrames.RasterCellIds(new[] { land, sea }, 20f, 10f, 20, 10);
            var coast = ShowcaseFrames.CoastPixels(ids, 20, 10, new byte[] { 0, 1 });
            bool rasterOk = Enumerable.Range(0, 200).All(p => ids[p] == ((p % 20) < 10 ? 0 : 1));
            bool coastOk = Enumerable.Range(0, 200).All(p => coast[p] == ((p % 20) == 9));
            Check("показ: растр клеток и береговые пиксели со стороны суши", rasterOk && coastOk, $"растр {rasterOk}, берег {coastOk}");
        }

        static ShowcaseSnapshot Snap(ShowcaseStage st) => new ShowcaseSnapshot { Stage = st };

        /// <summary>Все снимки пришли разом — этапы всё равно идут по секунде, экран ждёт доигрыша.
        /// Мутант: «показываем последний пришедший».</summary>
        static void PacerHoldsEachStageMinimum()
        {
            var p = new ShowcasePacer();
            for (int k = 0; k < 7; k++) p.Arrive(Snap((ShowcaseStage)k), 0f);
            p.MarkFinished(0f);
            var a = p.Sample(0.5f); var b = p.Sample(1.5f); var c = p.Sample(6.5f);
            Check("показ: каждый этап держится секунду, даже если все пришли разом",
                  ShowcasePacer.MinStageSeconds == 1f && a.stage == ShowcaseStage.Land && b.stage == ShowcaseStage.Water
                  && c.stage == ShowcaseStage.Coast && !p.Done(6.9f) && p.Done(7.0f) && p.Current.Stage == ShowcaseStage.Coast,
                  $"0,5→{a.stage} 1,5→{b.stage} 6,5→{c.stage} done(6,9)={p.Done(6.9f)} done(7)={p.Done(7f)}");
        }

        /// <summary>Медленный этап: показ доигрывает текущий и ждёт («рябь»), потом идёт дальше.
        /// Мутант: «waiting никогда не true».</summary>
        static void PacerWaitsForSlowStage()
        {
            var p = new ShowcasePacer();
            p.Arrive(Snap(ShowcaseStage.Land), 0f);
            var a = p.Sample(2.0f);
            p.Arrive(Snap(ShowcaseStage.Water), 3.0f);
            var b = p.Sample(3.5f);
            Check("показ: медленный этап — ждём с рябью, затем следующий с начала",
                  a.stage == ShowcaseStage.Land && a.t == 1f && a.waiting
                  && b.stage == ShowcaseStage.Water && Math.Abs(b.t - 0.5f) < 1e-4f && !b.waiting,
                  $"2,0→{a.stage}/{a.t:F2}/{a.waiting} 3,5→{b.stage}/{b.t:F2}/{b.waiting}");
        }

        /// <summary>Без MarkFinished показ не кончается. Мутант: «Done без MarkFinished».</summary>
        static void PacerNotDoneWithoutFinish()
        {
            var p = new ShowcasePacer();
            for (int k = 0; k < 7; k++) p.Arrive(Snap((ShowcaseStage)k), 0f);
            Check("показ: без конца отрисовки экран не закрывается", !p.Done(100f), "Done без MarkFinished");
        }

        /// <summary>Сетка 20×20 квадратных клеток (центры (i+0,5; j+0,5)), соседи по сторонам, углы общие.
        /// Суша — клетки с центром в круге радиуса 7 вокруг (10,10), кроме клеток из lake. Угол — вода,
        /// если все касающиеся его клетки — вода (как IsWater углов у генератора).</summary>
        static (List<VoronoiCell> cells, List<Corner> corners) ShowcaseGrid(HashSet<int> lake = null)
        {
            const int N = 20;
            var cells = new List<VoronoiCell>();
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    var c = new VoronoiCell(j * N + i, new Vector2(i + 0.5f, j + 0.5f));
                    c.Polygon = new List<Vector2> { new(i, j), new(i + 1, j), new(i + 1, j + 1), new(i, j + 1) };
                    if (i > 0) c.NeighborIds.Add(c.Id - 1);
                    if (i < N - 1) c.NeighborIds.Add(c.Id + 1);
                    if (j > 0) c.NeighborIds.Add(c.Id - N);
                    if (j < N - 1) c.NeighborIds.Add(c.Id + N);
                    cells.Add(c);
                }
            bool Land(int id) => Vector2.Distance(cells[id].Site, new Vector2(10, 10)) <= 7f && (lake == null || !lake.Contains(id));
            var corners = new List<Corner>();
            for (int y = 0; y <= N; y++)
                for (int x = 0; x <= N; x++)
                {
                    var k = new Corner(y * (N + 1) + x, new Vector2(x, y));
                    for (int dy = -1; dy <= 0; dy++)
                        for (int dx = -1; dx <= 0; dx++)
                        {
                            int i = x + dx, j = y + dy;
                            if (i >= 0 && j >= 0 && i < N && j < N) k.TouchingCellIds.Add(j * N + i);
                        }
                    k.IsWater = k.TouchingCellIds.All(id => !Land(id));
                    corners.Add(k);
                }
            return (cells, corners);
        }

        /// <summary>Суша проявляется от середины материка к берегу: самые далёкие от воды клетки — Reveal 0,
        /// клетки у моря — 1, вода — 1. Мутант: «порядок не перевёрнут» (берег первым).</summary>
        static void RevealInteriorFirst()
        {
            var (cells, corners) = ShowcaseGrid();
            var s = ShowcaseSnapshot.Capture(ShowcaseStage.Land, cells, corners, null, 0.5f);
            int center = 9 * 20 + 9, coast = 10 * 20 + 3;   // (3,10): центр в 6,5 от середины — суша у моря
            bool waterIs1 = cells.Where(c => s.Water[c.Id] != 0).All(c => s.Reveal[c.Id] == 1f);
            Check("показ: суша проявляется от середины к берегу",
                  s.Water[center] == 0 && s.Water[coast] == 0 && s.Reveal[center] < 0.1f && s.Reveal[coast] > 0.9f && waterIs1,
                  $"середина {s.Reveal[center]:F2}, у берега {s.Reveal[coast]:F2}, вода=1 {waterIs1}");
        }

        /// <summary>Озеро внутри материка на этапе «вода» — озеро (2), а не суша. Мутант: «озеро считается сушей».</summary>
        static void RevealNeverShowsWaterAsLand()
        {
            var lake = new HashSet<int> { 10 * 20 + 13, 10 * 20 + 14, 11 * 20 + 13, 11 * 20 + 14 };
            var (cells, corners) = ShowcaseGrid(lake);
            foreach (var c in cells)
            {
                bool land = Vector2.Distance(c.Site, new Vector2(10, 10)) <= 7f && !lake.Contains(c.Id);
                c.IsOcean = !land && !lake.Contains(c.Id);
                c.Biome = lake.Contains(c.Id) ? Biome.Lake : land ? Biome.Grassland : Biome.Ocean;
            }
            var s = ShowcaseSnapshot.Capture(ShowcaseStage.Water, cells, corners, null, 0.5f);
            bool lakeOk = lake.All(id => s.Water[id] == 2 && s.Reveal[id] == 1f);
            Check("показ: озеро на этапе «вода» — озеро, а не суша и не море",
                  lakeOk && s.Water[0] == 1 && s.Water[9 * 20 + 9] == 0,
                  $"озеро {string.Join(",", lake.Select(id => s.Water[id]))}, край {s.Water[0]}, середина {s.Water[9 * 20 + 9]}");
        }

        /// <summary>Климат снимается на копиях: температура и высота настоящих клеток не меняются; у тёплого
        /// эпицентра теплее, чем вдали. Мутант: «температура считается на настоящих клетках».</summary>
        static void ClimateDoesNotTouchCells()
        {
            var (cells, corners) = ShowcaseGrid();
            foreach (var c in cells) { c.Temperature = 0.123f; c.Height = 0.456f; }
            foreach (var k in corners) k.Moisture = k.Position.X / 20f;
            var eps = new List<TemperatureEpicenter> { new TemperatureEpicenter(new Vector2(2.5f, 2.5f), 1f, 6f), new TemperatureEpicenter(new Vector2(17.5f, 17.5f), 0f, 6f) };
            var s = ShowcaseSnapshot.Capture(ShowcaseStage.Climate, cells, corners, eps, 0.2f);
            int near = 2 * 20 + 2, far = 17 * 20 + 17;
            bool untouched = cells.All(c => c.Temperature == 0.123f && c.Height == 0.456f);
            Check("показ: климат снимается на копиях клеток, тепло у эпицентра",
                  untouched && s.Warmth[near] > s.Warmth[far] + 0.2f && s.Moisture[far] > s.Moisture[near],
                  $"клетки целы {untouched}, тепло {s.Warmth[near]:F2}/{s.Warmth[far]:F2}, влага {s.Moisture[near]:F2}/{s.Moisture[far]:F2}");
        }

        /// <summary>Снимок биомов — копия: правка клетки после снимка его не меняет. Мутант: «ссылка на живые данные».</summary>
        static void BiomesSnapshotIsCopy()
        {
            var (cells, corners) = ShowcaseGrid();
            foreach (var c in cells) { c.Terrain = c.Id == 0 ? CellTerrain.Sea : CellTerrain.Land; c.Biome = c.Id == 0 ? Biome.Ocean : Biome.Forest; }
            var s = ShowcaseSnapshot.Capture(ShowcaseStage.Biomes, cells, corners, null, 0.5f);
            cells[5].Biome = Biome.Desert; cells[5].Terrain = CellTerrain.Lake;
            Check("показ: снимок биомов — копия, а не живые клетки",
                  s.Biome[5] == Biome.Forest && s.Water[5] == 0 && s.Water[0] == 1 && s.Relief != null && s.Relief[5] > 0f,
                  $"биом {s.Biome[5]}, вода {s.Water[5]}/{s.Water[0]}");
        }
    }
}
