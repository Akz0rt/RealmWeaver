using System.Collections.Generic;
using System.Numerics;

namespace WorldGen.Generation
{
    /// <summary>
    /// Рельеф клетки — то, ЧТО она такое на карте (арка «упрощение свойств клеток», 2026-12-11).
    /// Море и Озеро — оба «водоём»: какое из двух, решает программа (связь с краем карты), а не ДМ.
    /// Бездна — место оставлено, сама ещё не сделана (ни одна клетка её пока не получает).
    /// </summary>
    public enum CellTerrain : byte { Land, Mountain, Abyss, Sea, Lake }

    /// <summary>
    /// Базовая единица карты - одна ячейка Voronoi-диаграммы.
    /// Чистый C# класс без зависимостей от UnityEngine, чтобы его можно было
    /// тестировать и пересчитывать вне Play Mode (например, в фоновом потоке).
    /// </summary>
    public class VoronoiCell
    {
        public int Id;

        /// <summary>Исходная точка-семя (центр клетки до/после релаксации).</summary>
        public Vector2 Site;

        /// <summary>Вершины полигона клетки по периметру, по порядку (CW или CCW - см. примечание в VoronoiBuilder).</summary>
        public List<Vector2> Polygon = new List<Vector2>();

        /// <summary>Id соседних клеток (через общее ребро Delaunay/Voronoi).</summary>
        public List<int> NeighborIds = new List<int>();

        /// <summary>Рельеф клетки — ХРАНИТСЯ (формат 20). Это и биом — вся правда о клетке; пишет их
        /// генератор (CellTerrainRules.FinalizeGenerated) и кисти (CellEdit).</summary>
        public CellTerrain Terrain;

        /// <summary>Биом — ХРАНИТСЯ, ровно как нарисован. У воды — Ocean/Lake под стать рельефу.</summary>
        public Biome Biome;

        /// <summary>Водоём: море или озеро.</summary>
        public bool IsWater => Terrain == CellTerrain.Sea || Terrain == CellTerrain.Lake;

        /// <summary>Newtonsoft (по соглашению имён): IsWater выводится, в сохранение его не пишем.</summary>
        public bool ShouldSerializeIsWater() => false;

        // ---- Черновик генератора: НЕ сохраняется, после генерации никто не читает ----

        /// <summary>Высота [0, 1] — только для генерации (горы — где ≥ CellTerrainRules.MountainElevation).</summary>
        [System.NonSerialized] public float Height;

        /// <summary>Внешний океан — только для генерации.</summary>
        [System.NonSerialized] public bool IsOcean;

        /// <summary>Температура [0, 1] — только для генерации (биом).</summary>
        [System.NonSerialized] public float Temperature;

        /// <summary>Влажность [0, 1] — только для генерации (биом).</summary>
        [System.NonSerialized] public float Humidity;

        /// <summary>Parameterless constructor for Newtonsoft.Json deserialization (ProjectSerializer) — fields are populated by the serializer afterward.</summary>
        public VoronoiCell() { }

        public VoronoiCell(int id, Vector2 site)
        {
            Id = id;
            Site = site;
        }
    }
}
