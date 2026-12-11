using System.Collections.Generic;
using System.Numerics;

namespace WorldGen.Generation.Showcase
{
    /// <summary>Этапы показа создания мира. Номера = индексы GenerationProgressUI.StepLabels.</summary>
    public enum ShowcaseStage { Land = 0, Water = 1, Climate = 2, Biomes = 3, Mountains = 4, Forests = 5, Coast = 6 }

    /// <summary>
    /// Копия того, что листу экрана загрузки нужно знать о мире после этапа генератора. Снимается в
    /// фоновом потоке генератора и уходит в главный поток — поэтому только копии массивов, никаких
    /// ссылок на живые клетки, которые генератор ещё меняет. Массивы индексированы по cell.Id; то,
    /// что на этапе ещё не известно, — null.
    /// </summary>
    public sealed class ShowcaseSnapshot
    {
        public ShowcaseStage Stage;
        /// <summary>0 суша, 1 море, 2 озеро.</summary>
        public byte[] Water;
        /// <summary>Порядок проявления суши 0..1: 0 — дальше всего от воды (первой), 1 — у берега; вода — 1.</summary>
        public float[] Reveal;
        public float[] Warmth;
        public float[] Moisture;
        public Biome[] Biome;
        /// <summary>Фактура холмов (ReliefDecor.HeightOf).</summary>
        public float[] Relief;
        /// <summary>Горы и леса (с этапа «биомы»): признак клетки и порядок проявления 0..1 внутри
        /// своего пятна — 0 в середине хребта/леса (первыми), 1 у края; у прочих клеток — 1.</summary>
        public bool[] Mountain, Forest;
        public float[] MountainReveal, ForestReveal;

        /// <summary>Растр листа «пиксель → cell.Id» (строка 0 = низ карты) — только в первом снимке,
        /// считается в потоке генератора, чтобы не грузить главный поток.</summary>
        public int[] Raster;
        public int RasterW, RasterH;
        public const int SheetRasterWidth = 512;

        /// <summary>Копия снимка с другим этапом (данные общие — снимки не меняются после создания).</summary>
        public ShowcaseSnapshot As(ShowcaseStage stage) => new ShowcaseSnapshot
        {
            Stage = stage, Water = Water, Reveal = Reveal, Warmth = Warmth, Moisture = Moisture, Biome = Biome, Relief = Relief,
            Mountain = Mountain, Forest = Forest, MountainReveal = MountainReveal, ForestReveal = ForestReveal
        };

        public static ShowcaseSnapshot Capture(ShowcaseStage stage, IReadOnlyList<VoronoiCell> cells, IReadOnlyList<Corner> corners,
            IReadOnlyList<TemperatureEpicenter> tempEpicenters, float baseTemperature)
        {
            int n = 0;
            foreach (var c in cells) if (c.Id + 1 > n) n = c.Id + 1;
            var s = new ShowcaseSnapshot { Stage = stage, Water = new byte[n] };

            switch (stage)
            {
                case ShowcaseStage.Land:
                {
                    // как CellWaterAssigner: вода, если водных углов не меньше половины
                    var water = new int[n]; var total = new int[n];
                    foreach (var k in corners)
                        foreach (int id in k.TouchingCellIds)
                            if (id < n) { total[id]++; if (k.IsWater) water[id]++; }
                    foreach (var c in cells)
                        s.Water[c.Id] = (byte)(total[c.Id] > 0 && water[c.Id] * 2 >= total[c.Id] ? 1 : 0);
                    break;
                }
                case ShowcaseStage.Water:
                case ShowcaseStage.Climate:
                    foreach (var c in cells)
                        s.Water[c.Id] = (byte)(c.IsOcean ? 1 : c.Biome == WorldGen.Generation.Biome.Lake ? 2 : 0);
                    break;
                default:
                    foreach (var c in cells)
                        s.Water[c.Id] = (byte)(c.Terrain == CellTerrain.Sea ? 1 : c.Terrain == CellTerrain.Lake ? 2 : 0);
                    break;
            }
            s.Reveal = RevealOrder(cells, s.Water, n);

            if (stage == ShowcaseStage.Climate)
            {
                s.Moisture = new float[n];
                var cnt = new int[n];
                foreach (var k in corners)
                    foreach (int id in k.TouchingCellIds)
                        if (id < n) { s.Moisture[id] += k.Moisture; cnt[id]++; }
                for (int i = 0; i < n; i++) if (cnt[i] > 0) s.Moisture[i] /= cnt[i];

                // температура на КОПИЯХ: настоящие клетки генератор ещё не досчитал
                var copies = new List<VoronoiCell>(cells.Count);
                foreach (var c in cells) copies.Add(new VoronoiCell(c.Id, c.Site));
                TemperatureField.ApplyTemperature(copies,
                    tempEpicenters != null ? new List<TemperatureEpicenter>(tempEpicenters) : new List<TemperatureEpicenter>(),
                    baseTemperature, elevationTempDrop: 0f);
                s.Warmth = new float[n];
                foreach (var c in copies) s.Warmth[c.Id] = c.Temperature;
            }
            else if (stage >= ShowcaseStage.Biomes)
            {
                s.Biome = new Biome[n]; s.Relief = new float[n]; s.Warmth = new float[n];
                s.Mountain = new bool[n]; s.Forest = new bool[n];
                int salt = ReliefDecor.SaltOf(cells);
                foreach (var c in cells)
                {
                    s.Biome[c.Id] = c.Biome;
                    s.Relief[c.Id] = ReliefDecor.HeightOf(c, salt);
                    s.Warmth[c.Id] = BiomeMatrix.Warmth(c.Biome);
                    s.Mountain[c.Id] = c.Terrain == CellTerrain.Mountain;
                    s.Forest[c.Id] = Forests.ForestBiomes.Of(c) != Forests.ForestKind.None;
                }
                s.MountainReveal = PatchOrder(cells, s.Mountain, n);
                s.ForestReveal = PatchOrder(cells, s.Forest, n);
            }
            return s;
        }

        /// <summary>Порядок внутри пятен (горы/леса): «вода» для RevealOrder — всё, что не пятно.</summary>
        static float[] PatchOrder(IReadOnlyList<VoronoiCell> cells, bool[] inPatch, int n)
        {
            var outside = new byte[n];
            for (int i = 0; i < n; i++) outside[i] = (byte)(inPatch[i] ? 0 : 1);
            return RevealOrder(cells, outside, n);
        }

        /// <summary>BFS по соседям от водных клеток. Суша: (maxD − d) / (maxD − 1) — самые далёкие 0,
        /// у берега 1. Суша без воды вокруг — 0. Вода — 1.</summary>
        static float[] RevealOrder(IReadOnlyList<VoronoiCell> cells, byte[] water, int n)
        {
            var byId = new VoronoiCell[n];
            foreach (var c in cells) byId[c.Id] = c;
            var d = new int[n];
            var q = new Queue<int>();
            for (int i = 0; i < n; i++) { d[i] = int.MaxValue; if (byId[i] != null && water[i] != 0) { d[i] = 0; q.Enqueue(i); } }
            int maxD = 0;
            while (q.Count > 0)
            {
                int id = q.Dequeue();
                foreach (int nb in byId[id].NeighborIds)
                    if (nb < n && byId[nb] != null && d[nb] == int.MaxValue)
                    { d[nb] = d[id] + 1; if (d[nb] > maxD) maxD = d[nb]; q.Enqueue(nb); }
            }
            var r = new float[n];
            for (int i = 0; i < n; i++)
            {
                if (byId[i] == null) continue;
                if (water[i] != 0) r[i] = 1f;
                else if (d[i] == int.MaxValue || maxD <= 1) r[i] = d[i] == int.MaxValue ? 0f : 1f;
                else r[i] = (maxD - d[i]) / (float)(maxD - 1);
            }
            return r;
        }
    }
}
