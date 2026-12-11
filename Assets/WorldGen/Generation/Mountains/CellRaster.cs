using System;
using System.Collections.Generic;
using System.Numerics;

namespace WorldGen.Generation.Mountains
{
    /// <summary>
    /// Растр «какая клетка карты в этой точке» на весь мир: шаг PlacementParams.RasterStep, сетка
    /// от НАЧАЛА МИРА (ячейка k покрывает [k·шаг, (k+1)·шаг]). Строится раз на карту; дальше кисть
    /// меняет только свойства клеток, и слой перечитывает их по растру, не трогая многоугольники.
    ///
    /// Общий для гор (MountainWorld) и леса (ForestWorld) — так ТЗ лесов и просит: одна сетка
    /// мира, одни правила заливки.
    ///
    /// Оси — как в расстановке гор: y = −Z мира. Точка растра (x, y) лежит в мире в
    /// ((Ox + x + 0,5)·шаг, −(Oy + y + 0,5)·шаг).
    /// </summary>
    public sealed class CellRaster
    {
        public readonly double Cell = PlacementParams.RasterStep;

        public int W { get; private set; }
        public int H { get; private set; }
        /// <summary>Начало растра в ячейках мира.</summary>
        public int Ox { get; private set; }
        public int Oy { get; private set; }
        public int CellCount { get; private set; }

        /// <summary>Растр → номер клетки карты, −1 — ничья.</summary>
        public int[] CellOf { get; private set; }
        /// <summary>Второй хозяин: точка ровно на вертикальном шве принадлежит обеим клеткам (как в
        /// MountainMask.FillPolygon). Без него маска расходилась с эталоном на 30 пикселей.</summary>
        public int[] CellOf2 { get; private set; }
        /// <summary>По клетке: x0, y0, x1, y1 в растре; x1 &lt; 0 — клетка в растр не попала.</summary>
        public int[] CellRect { get; private set; }

        /// <summary>Растр по многоугольникам клеток в осях мира (x, z), по номеру клетки; pad —
        /// поле в ячейках вокруг габаритов. mapHeight — запасная рамка, если многоугольников нет.</summary>
        public static CellRaster Build(IReadOnlyList<IReadOnlyList<Vector2>> worldPolygons, int pad, float mapHeight)
        {
            var r = new CellRaster();
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            for (int c = 0; c < worldPolygons.Count; c++)
            {
                var poly = worldPolygons[c];
                if (poly == null) continue;
                for (int k = 0; k < poly.Count; k++)
                {
                    float x = poly[k].X, y = -poly[k].Y;
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                }
            }
            if (float.IsInfinity(minX)) { minX = 0; maxX = 1; minY = -mapHeight; maxY = 0; }

            float c2 = (float)r.Cell;
            r.Ox = (int)Math.Floor(minX / c2) - pad;
            r.Oy = (int)Math.Floor(minY / c2) - pad;
            r.W = (int)Math.Ceiling(maxX / c2) + pad - r.Ox + 1;
            r.H = (int)Math.Ceiling(maxY / c2) + pad - r.Oy + 1;

            r.CellCount = worldPolygons.Count;
            r.CellOf = new int[r.W * r.H];
            r.CellOf2 = new int[r.W * r.H];
            for (int k = 0; k < r.CellOf.Length; k++) { r.CellOf[k] = -1; r.CellOf2[k] = -1; }
            r.CellRect = new int[r.CellCount * 4];
            var xs = new List<float>(16);
            var flipped = new List<Vector2>(16);
            for (int c = 0; c < r.CellCount; c++)
            {
                var poly = worldPolygons[c];
                r.CellRect[c * 4] = int.MaxValue; r.CellRect[c * 4 + 1] = int.MaxValue;
                r.CellRect[c * 4 + 2] = -1; r.CellRect[c * 4 + 3] = -1;
                if (poly == null || poly.Count < 3) continue;
                flipped.Clear();
                for (int k = 0; k < poly.Count; k++) flipped.Add(new Vector2(poly[k].X, -poly[k].Y));
                r.FillCell(flipped, c, xs);
            }
            return r;
        }

        /// <summary>Точка мира (x, z) центра ячейки растра.</summary>
        public Vector2 WorldAt(int x, int y)
            => new Vector2((float)(Ox * Cell) + (x + 0.5f) * (float)Cell, -((float)(Oy * Cell) + (y + 0.5f) * (float)Cell));

        /// <summary>Заливка клетки в растр — правило MountainMask.FillPolygon (центр ячейки,
        /// полуоткрытые рёбра), только пишется номер клетки.</summary>
        void FillCell(List<Vector2> poly, int id, List<float> xs)
        {
            float Ox0 = (float)(Ox * Cell), Oy0 = (float)(Oy * Cell), C = (float)Cell;
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            foreach (var q in poly) { if (q.Y < lo) lo = q.Y; if (q.Y > hi) hi = q.Y; }
            int gy0 = Math.Max(0, (int)Math.Ceiling((lo - Oy0) / C - 0.5f));
            int gy1 = Math.Min(H - 1, (int)Math.Floor((hi - Oy0) / C - 0.5f));
            for (int gy = gy0; gy <= gy1; gy++)
            {
                float py = Oy0 + (gy + 0.5f) * C;
                xs.Clear();
                for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                {
                    Vector2 a = poly[j], b = poly[i];
                    if ((a.Y <= py) == (b.Y <= py)) continue;
                    float t = (py - a.Y) / (b.Y - a.Y);
                    xs.Add(a.X + t * (b.X - a.X));
                }
                if (xs.Count < 2) continue;
                xs.Sort();
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    int gx0 = Math.Max(0, (int)Math.Ceiling((xs[k] - Ox0) / C - 0.5f));
                    int gx1 = Math.Min(W - 1, (int)Math.Floor((xs[k + 1] - Ox0) / C - 0.5f));
                    for (int gx = gx0; gx <= gx1; gx++)
                    {
                        int pix = gy * W + gx;
                        if (CellOf[pix] >= 0 && CellOf[pix] != id) CellOf2[pix] = id; else CellOf[pix] = id;
                        int r = id * 4;
                        if (gx < CellRect[r]) CellRect[r] = gx;
                        if (gy < CellRect[r + 1]) CellRect[r + 1] = gy;
                        if (gx > CellRect[r + 2]) CellRect[r + 2] = gx;
                        if (gy > CellRect[r + 3]) CellRect[r + 3] = gy;
                    }
                }
            }
        }
    }
}
