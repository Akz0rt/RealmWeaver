using System.Collections.Generic;

namespace WorldGen.Generation
{
    /// <summary>
    /// Откуда у клетки берутся рельеф и биом (арка «упрощение свойств клеток», шаг 4). Клетка хранит
    /// только их; высота, климат и признак «океан» — черновик генератора. Правила здесь ровно те,
    /// по которым рельеф выводился из старых полей (шаг 1), — ими же переносятся старые сохранения.
    /// Чистые функции, без Unity — их гоняет стенд.
    /// </summary>
    public static class CellTerrainRules
    {
        /// <summary>С какой высоты суша генератора — гора.</summary>
        public const float MountainElevation = 0.5f;

        public static CellTerrain TerrainOf(bool isOcean, bool isLake, float elevation) =>
            isOcean ? CellTerrain.Sea
            : isLake ? CellTerrain.Lake
            : elevation >= MountainElevation ? CellTerrain.Mountain
            : CellTerrain.Land;

        /// <summary>Биом по рельефу и климату: у воды — Океан/Озеро, у суши и гор — из матрицы.</summary>
        public static Biome BiomeOf(CellTerrain terrain, float temperature, float moisture) =>
            terrain == CellTerrain.Sea ? Biome.Ocean
            : terrain == CellTerrain.Lake ? Biome.Lake
            : BiomeClassifier.Classify(temperature, moisture, 0f, false, false);

        /// <summary>Конец генерации: рельеф и биом из черновика. Озеро генератор помечает биомом
        /// Lake (CellWaterAssigner) — читаем метку ДО того, как биом перезаписан.</summary>
        public static void FinalizeGenerated(IEnumerable<VoronoiCell> cells)
        {
            foreach (var c in cells)
            {
                c.Terrain = TerrainOf(c.IsOcean, !c.IsOcean && c.Biome == Biome.Lake, c.Height);
                c.Biome = BiomeOf(c.Terrain, c.Temperature, c.Humidity);
            }
        }

        /// <summary>Старые поля сохранения (формат ≤ 19) → рельеф и биом, по прежним правилам:
        /// правка воды (0 нет, 1 суша, 2 озеро, 3 океан) важнее признака «океан»; озеро без правки —
        /// по сохранённому биому Lake; гора — высота с правкой ≥ 0,5; биом суши — климат с правками.</summary>
        public static (CellTerrain terrain, Biome biome) FromLegacy(
            float height, bool isOcean, float temperature, float humidity,
            float? elevationOverride, int waterOverride, float? temperatureOverride, float? moistureOverride,
            Biome storedBiome)
        {
            bool ocean = waterOverride == 3 || (waterOverride == 0 && isOcean);
            bool lake = waterOverride == 2 || (waterOverride == 0 && !isOcean && storedBiome == Biome.Lake);
            var t = TerrainOf(ocean, lake, elevationOverride ?? height);
            return (t, BiomeOf(t, temperatureOverride ?? temperature, moistureOverride ?? humidity));
        }
    }
}
