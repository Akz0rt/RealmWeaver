using System;
using System.Collections.Generic;

namespace WorldGen.Generation
{
    /// <summary>
    /// ЕДИНСТВЕННЫЙ вход для правки клетки (арка «упрощение свойств клеток»): кисти, выделение,
    /// «долина реки» и сшивка воды с краем карты пишут клетку только отсюда. С шага 4 клетка
    /// хранит рельеф и биом — их здесь и пишем, напрямую.
    ///
    /// Биом — то, что ДМ выбрал, и ничто его не перезаписывает: «Побережья» вокруг правок нет
    /// (песок у воды рисует шейдер). У воды биом — Ocean/Lake под стать рельефу.
    /// Чистые функции, без Unity — их гоняет стенд.
    /// </summary>
    public static class CellEdit
    {
        /// <summary>Биом новой суши, когда рядом нет суши, у которой его взять.</summary>
        public const Biome FallbackLandBiome = Biome.Grassland;

        /// <summary>Биомы, которые можно нарисовать на суше, — в порядке списка кисти.
        /// От холода к жаре, внутри — от сухого к влажному. Без воды и без «Побережья».</summary>
        public static readonly Biome[] PaintableBiomes =
        {
            Biome.Glacier, Biome.Snow, Biome.IceWaste, Biome.Tundra, Biome.ForestTundra,
            Biome.ColdSteppe, Biome.Taiga, Biome.ConiferForest,
            Biome.Steppe, Biome.Grassland, Biome.Forest, Biome.RainForest,
            Biome.SemiDesert, Biome.Shrubland, Biome.Savanna, Biome.WarmForest,
            Biome.Desert, Biome.TropicalForest,
        };

        // ── Биом ─────────────────────────────────────────────────────────────────

        /// <summary>Ставит клетке суши (в том числе горе) ровно этот биом. Воду и биомы не из
        /// списка (вода, «Побережье») не трогает.</summary>
        public static void SetBiome(VoronoiCell cell, Biome biome)
        {
            if (cell == null || cell.IsWater) return;
            if (Array.IndexOf(PaintableBiomes, biome) < 0) return;
            cell.Biome = biome;
        }

        /// <summary>Самый частый биом среди соседей-суши (вода и «Побережье» не в счёт). При
        /// равенстве — тот, что раньше в списке кисти. null — соседей-суши нет.</summary>
        public static Biome? NeighborLandBiome(VoronoiCell cell, Func<int, VoronoiCell> byId)
        {
            Dictionary<Biome, int> count = null;
            foreach (int id in cell.NeighborIds)
            {
                var n = byId(id);
                if (n == null || n.IsWater || Array.IndexOf(PaintableBiomes, n.Biome) < 0) continue;
                count ??= new Dictionary<Biome, int>();
                count.TryGetValue(n.Biome, out int k);
                count[n.Biome] = k + 1;
            }
            if (count == null) return null;
            Biome best = default; int bestN = -1, bestRank = int.MaxValue;
            foreach (var kv in count)
            {
                int rank = Array.IndexOf(PaintableBiomes, kv.Key);
                if (kv.Value > bestN || (kv.Value == bestN && rank < bestRank))
                { best = kv.Key; bestN = kv.Value; bestRank = rank; }
            }
            return best;
        }

        // ── Рельеф ───────────────────────────────────────────────────────────────

        /// <summary>Делает клетку водоёмом: морем, если она касается моря, иначе озером (решает
        /// программа).</summary>
        public static void SetWater(VoronoiCell cell, Func<int, VoronoiCell> byId)
        {
            bool touchesSea = false;
            foreach (int id in cell.NeighborIds)
            {
                var n = byId(id);
                if (n != null && n.Terrain == CellTerrain.Sea) { touchesSea = true; break; }
            }
            SetSeaOrLake(cell, touchesSea);
        }

        /// <summary>Делает воду сушей. Биом — самый частый у соседей-суши; нет таких — луга.
        /// Сушу не трогает.</summary>
        public static void SetLandFromWater(VoronoiCell cell, Func<int, VoronoiCell> byId)
        {
            if (!cell.IsWater) return;
            cell.Terrain = CellTerrain.Land;
            cell.Biome = NeighborLandBiome(cell, byId) ?? FallbackLandBiome;
        }

        /// <summary>Горы на суше: make — «Горы», иначе — «Суша». Биом не меняется, воду не трогает.
        /// Возвращает «поменялся ли рельеф» — по нему решают, пересчитывать ли рисунок гор.</summary>
        public static bool SetMountain(VoronoiCell cell, bool make)
        {
            if (cell == null || cell.IsWater) return false;
            var want = make ? CellTerrain.Mountain : CellTerrain.Land;
            if (cell.Terrain == want) return false;
            cell.Terrain = want;
            return true;
        }

        /// <summary>Вид воды: море или озеро (сшивка с краем карты, правка воды кистью).</summary>
        public static void SetSeaOrLake(VoronoiCell cell, bool sea)
        {
            cell.Terrain = sea ? CellTerrain.Sea : CellTerrain.Lake;
            cell.Biome = sea ? Biome.Ocean : Biome.Lake;
        }
    }
}
