using System;
using System.Collections.Generic;
using System.Numerics;

namespace WorldGen.Generation.Mountains
{
    // Прежний путь гор: маска из МАЗКОВ (MountainBlob). Нужна только стенду — старым проверкам и
    // выпечке атласа; приложение строит маску из клеток карты.
    public sealed partial class MountainMask
    {
        /// <summary>
        /// Растеризует пятно из МАЗКОВ. desiredCell — желаемый шаг (ChooseCell), maxCells — потолок
        /// на число ячеек: если не влезает, шаг увеличивается, пока не влезет.
        ///
        /// ВНИМАНИЕ: с 2026-08-14 это путь СТЕНДА, а не приложения. Источником гор стал рельеф, и
        /// приложение строит маску из многоугольников клеток карты (FromPolygons). Мазок остался
        /// удобной заготовкой для проверок — «масса в форме проведённой линии» описывается одной
        /// строкой, — но кисть в него больше не пишет и в файле его нет. Не подключай обратно как
        /// живой путь, не прочитав раздел «Разворот» в плане арки.
        /// </summary>
        public static MountainMask Build(MountainBlob blob, float desiredCell, int maxCells = 4_000_000)
            => Build(blob, desiredCell, null, maxCells);

        /// <summary>
        /// Тот же расчёт с ограничением по суше: ячейка, чей ЦЕНТР не на суше, гаснет. Считается
        /// после всех мазков и ластиков — вода тут ровно такой же вычитающий штамп, только чужой.
        /// isLand = null означает «ограничения нет».
        /// </summary>
        public static MountainMask Build(MountainBlob blob, float desiredCell,
                                         Func<Vector2, bool> isLand, int maxCells = 4_000_000)
        {
            if (blob == null || blob.Strokes.Count == 0) return null;

            StrokeGeometry.Bounds(blob.Strokes, out float minX, out float minY, out float maxX, out float maxY);
            if (float.IsInfinity(minX)) return null;

            var mask = Allocate(minX, minY, maxX, maxY, desiredCell, maxCells);

            foreach (var stroke in blob.Strokes) mask.Stamp(stroke, 1);
            foreach (var eraser in blob.Erasers) mask.Stamp(eraser, 0);
            if (isLand != null) mask.ClipToLand(isLand);
            return mask;
        }

        /// <summary>Кладёт мазок в маску: value = 1 рисует, 0 стирает.</summary>
        void Stamp(MountainStroke stroke, byte value)
        {
            var pts = stroke.Points;
            if (pts.Count == 0) return;
            if (pts.Count == 1) { StampSegment(pts[0], pts[0], stroke.Radius, value); return; }
            for (int i = 1; i < pts.Count; i++) StampSegment(pts[i - 1], pts[i], stroke.Radius, value);
        }

        void StampSegment(Vector2 a, Vector2 b, float r, byte value)
        {
            int gx0 = Math.Max(0, (int)Math.Floor((Math.Min(a.X, b.X) - r - Ox) / Cell));
            int gx1 = Math.Min(W - 1, (int)Math.Ceiling((Math.Max(a.X, b.X) + r - Ox) / Cell));
            int gy0 = Math.Max(0, (int)Math.Floor((Math.Min(a.Y, b.Y) - r - Oy) / Cell));
            int gy1 = Math.Min(H - 1, (int)Math.Ceiling((Math.Max(a.Y, b.Y) + r - Oy) / Cell));

            Vector2 d = b - a;
            float len2 = d.LengthSquared();
            float r2 = r * r;

            for (int gy = gy0; gy <= gy1; gy++)
            {
                float py = Oy + (gy + 0.5f) * Cell;
                for (int gx = gx0; gx <= gx1; gx++)
                {
                    float px = Ox + (gx + 0.5f) * Cell;
                    float t = len2 > 0f ? ((px - a.X) * d.X + (py - a.Y) * d.Y) / len2 : 0f;
                    t = t < 0f ? 0f : (t > 1f ? 1f : t);
                    float qx = px - (a.X + d.X * t), qy = py - (a.Y + d.Y * t);
                    if (qx * qx + qy * qy <= r2) Cells[gy * W + gx] = value;
                }
            }
        }
    }
}
