using System.Collections.Generic;
using UnityEngine;
using WorldGen.Generation;

namespace WorldGen.Rendering.GpuMap
{
    /// <summary>RGBAFloat текстура атрибутов клеток, индекс = cellId. Крошечная (тексел на клетку),
    /// перезаливается целиком при правке (&lt;0.1мс). В текселе: biome index, «высота только для рисунка»
    /// (ReliefDecor — фактура суши, не хранится), теплота биома (BiomeMatrix.Warmth), waterType. Point-фильтр. Соответствие раскладки — с MapTerrain.shader (см. attr() в шейдере).
    ///
    /// Раньше текстура была вдвое выше: во втором слоте лежал номер политического региона. Регионы
    /// убраны 21 августа 2026, слот опустел и снят вместе с ними.</summary>
    public class CellAttributeTexture
    {
        public Texture2D Texture { get; private set; }
        public int Width { get; private set; }
        int cellRows;               // высота текстуры в строках
        Color[] pixels;
        int cellCount;

        public int CellRows => cellRows;

        public CellAttributeTexture(IReadOnlyList<VoronoiCell> cells) => Rebuild(cells);

        int decorSalt;

        public void Rebuild(IReadOnlyList<VoronoiCell> cells)
        {
            cellCount = cells.Count;
            Width = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(cellCount)));
            cellRows = Mathf.Max(1, Mathf.CeilToInt(cellCount / (float)Width));
            if (Texture != null) Object.Destroy(Texture);
            Texture = new Texture2D(Width, cellRows, TextureFormat.RGBAFloat, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            pixels = new Color[Width * cellRows];
            decorSalt = ReliefDecor.SaltOf(cells);
            foreach (var cell in cells) Write(cell);
            Apply();
        }

        void Write(VoronoiCell cell)
        {
            int id = cell.Id;
            int x = id % Width, y = id / Width;
            float waterType = cell.Terrain == CellTerrain.Lake ? 2f : (cell.Terrain == CellTerrain.Sea ? 1f : 0f);
            pixels[y * Width + x] = new Color(
                (float)cell.Biome,
                ReliefDecor.HeightOf(cell, decorSalt),   // высота только для рисунка (фактура суши)
                BiomeMatrix.Warmth(cell.Biome),
                waterType);
        }

        public void UpdateCell(VoronoiCell cell) => Write(cell);
        public void UpdateCells(IEnumerable<VoronoiCell> cells) { foreach (var c in cells) Write(c); }
        public void Apply() { Texture.SetPixels(pixels); Texture.Apply(false); }
    }
}
