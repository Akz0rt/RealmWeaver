namespace WorldGen.Generation
{
    /// <summary>
    /// Снимок клетки для отмены мазка (Ctrl+Z): сохраняется один раз при первом касании клетки в
    /// мазке и возвращается обратно при отмене. Клетка — это рельеф и биом (шаг 4 арки клеток),
    /// их и запоминаем; геометрия (Site/Polygon/NeighborIds) кистями не меняется.
    /// </summary>
    public struct CellSnapshot
    {
        public CellTerrain Terrain;
        public Biome Biome;

        public static CellSnapshot Capture(VoronoiCell cell) =>
            new CellSnapshot { Terrain = cell.Terrain, Biome = cell.Biome };

        public void RestoreOverridesTo(VoronoiCell cell)
        {
            cell.Terrain = Terrain;
            cell.Biome = Biome;
        }
    }
}
