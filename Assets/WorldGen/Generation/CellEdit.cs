using System;
using System.Collections.Generic;

namespace WorldGen.Generation
{
    /// <summary>
    /// ЕДИНСТВЕННЫЙ вход для правки клетки (арка «упрощение свойств клеток», шаг 2): кисти,
    /// выделение, «долина реки» и сшивка воды с краем карты пишут клетку только отсюда — рельеф
    /// и биом. Пока что эти действия раскладывают значение по старым полям (правки высоты, воды,
    /// климата), поэтому сохранения не меняются; на шаге 3 поменяется лишь начинка этого файла.
    ///
    /// Биом здесь — то, что ДМ выбрал, и ничто его не перезаписывает: «Побережья» вокруг правок
    /// больше нет (песок у воды рисует шейдер). Чистые функции, без Unity — их гоняет стенд.
    /// </summary>
    public static class CellEdit
    {
        /// <summary>Потолок высоты новой суши: НИЖЕ порога гор, иначе нарисованный берег
        /// вырастал бы горной грядой, которую ДМ не просил.</summary>
        public const float LandCeiling = VoronoiCell.MountainElevation - 0.05f;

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

        /// <summary>Ставит клетке суши (в том числе горе) ровно этот биом. Пишет через климат —
        /// при открытии проекта биом пересчитывается из климата, и записанный напрямую он бы
        /// пропал. Воду и неизвестные биомы не трогает.</summary>
        public static void SetBiome(VoronoiCell cell, Biome biome)
        {
            if (cell == null || cell.IsWater) return;
            var rep = BiomeMatrix.RepresentativeClimate(biome);
            if (!rep.HasValue) return;
            cell.TemperatureOverride = BiomeMatrix.LevelCenter(rep.Value.t);
            cell.MoistureOverride = BiomeMatrix.LevelCenter(rep.Value.m);
            CellOverrideService.RecomputeBiome(cell, 0f);
        }

        /// <summary>Самый частый биом среди соседей-суши (вода и «Побережье» не в счёт). При
        /// равенстве — тот, что раньше в списке кисти. null — соседей-суши нет.</summary>
        public static Biome? NeighborLandBiome(VoronoiCell cell, Func<int, VoronoiCell> byId)
        {
            Dictionary<Biome, int> count = null;
            foreach (int id in cell.NeighborIds)
            {
                var n = byId(id);
                if (n == null || n.IsWater || n.Biome == Biome.Beach || n.Biome == Biome.Ocean || n.Biome == Biome.Lake) continue;
                count ??= new Dictionary<Biome, int>();
                count.TryGetValue(n.Biome, out int k);
                count[n.Biome] = k + 1;
            }
            if (count == null) return null;
            Biome best = default; int bestN = -1, bestRank = int.MaxValue;
            foreach (var kv in count)
            {
                int rank = Array.IndexOf(PaintableBiomes, kv.Key);
                if (rank < 0) rank = PaintableBiomes.Length + (int)kv.Key;
                if (kv.Value > bestN || (kv.Value == bestN && rank < bestRank))
                { best = kv.Key; bestN = kv.Value; bestRank = rank; }
            }
            return best;
        }

        // ── Рельеф ───────────────────────────────────────────────────────────────

        /// <summary>Делает клетку водоёмом: морем, если она касается моря, иначе озером (решает
        /// программа). Высота — 0.</summary>
        public static void SetWater(VoronoiCell cell, Func<int, VoronoiCell> byId)
        {
            bool touchesSea = false;
            foreach (int id in cell.NeighborIds)
            {
                var n = byId(id);
                if (n != null && n.Terrain == CellTerrain.Sea) { touchesSea = true; break; }
            }
            cell.WaterOverride = touchesSea ? WaterOverrideType.ForceOcean : WaterOverrideType.ForceLake;
            cell.ElevationOverride = 0f;
            CellOverrideService.RecomputeBiome(cell, 0f);
        }

        /// <summary>Делает воду сушей высоты height (не выше LandCeiling). Биом — самый частый
        /// у соседей-суши; нет таких — прежнее правило (по климату, что хранился у воды).
        /// Сушу не трогает: её биом и высота остаются как были.</summary>
        public static void SetLandFromWater(VoronoiCell cell, float height, Func<int, VoronoiCell> byId)
        {
            if (!cell.IsWater) return;
            cell.WaterOverride = WaterOverrideType.ForceLand;
            cell.ElevationOverride = Math.Clamp(height, 0f, LandCeiling);
            var nb = NeighborLandBiome(cell, byId);
            if (nb.HasValue) SetBiome(cell, nb.Value);
            else CellOverrideService.RecomputeBiome(cell, 0f);
        }

        /// <summary>Горы на суше: make — поднять до paintElevation, иначе опустить до
        /// erasedElevation (только если клетка выше). Биом не меняется. Возвращает «поменялся
        /// ли РЕЛЬЕФ» (клетка вошла в горы или вышла из них) — по нему решают, пересчитывать ли
        /// рисунок гор. Воду не трогает.</summary>
        public static bool SetMountain(VoronoiCell cell, bool make, float paintElevation, float erasedElevation)
        {
            if (cell == null || cell.IsWater) return false;
            float current = cell.EffectiveElevation;
            float target = make ? Math.Max(current, paintElevation) : Math.Min(current, erasedElevation);
            if (Math.Abs(target - current) < 1e-6f) return false;
            bool was = cell.Terrain == CellTerrain.Mountain;
            cell.ElevationOverride = target;
            CellOverrideService.RecomputeBiome(cell, 0f);
            return (cell.Terrain == CellTerrain.Mountain) != was;
        }

        /// <summary>Сшивка с краем карты: водоём, связанный с краем, — море, отрезанный — озеро.
        /// Меняет только вид воды; суша вокруг (и её биом) не трогается.</summary>
        public static void SetSeaOrLake(VoronoiCell cell, bool sea)
        {
            cell.WaterOverride = sea ? WaterOverrideType.ForceOcean : WaterOverrideType.ForceLake;
            CellOverrideService.RecomputeBiome(cell, 0f);
        }
    }
}
