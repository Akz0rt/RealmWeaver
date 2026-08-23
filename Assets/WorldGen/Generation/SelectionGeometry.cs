using System;
using System.Collections.Generic;

namespace WorldGen.Generation
{
    /// <summary>
    /// Чем набирают выделение клеток: обводка от руки (лассо) и рамка по двум углам.
    ///
    /// Ни строчки про UnityEngine — намеренно, как в RoomLinkGeometry. Так это гоняет офлайновый
    /// стенд, и правила выделения падают до того, как ДМ откроет редактор, а не после.
    ///
    /// Клетка представлена ОДНОЙ точкой — своим центром (site у VoronoiCell). Многоугольник самой
    /// клетки не учитываем: на карте в тысячи клеток разница видна только у клеток, которые
    /// контур режет пополам, а стоила бы она пересечения многоугольников на каждый мазок.
    /// Полоса вдоль мазка (см. thickness) как раз и есть лекарство для этого края.
    /// </summary>
    public static class SelectionGeometry
    {
        public readonly struct Pt
        {
            public readonly float X, Y;
            public Pt(float x, float y) { X = x; Y = y; }
        }

        /// <summary>
        /// Клетки, попавшие в обводку: внутренность замкнутого контура ПЛЮС полоса шириной
        /// thickness вдоль самого мазка.
        ///
        /// Контур замыкается сам — последняя точка соединяется с первой, ДМ не обязан сводить
        /// концы. Полоса вдоль линии нужна не для красоты: узкая петля, проведённая «по краю»,
        /// иначе не захватила бы клетки под самой линией, чьи центры остались снаружи.
        ///
        /// Мазок короче трёх точек площади не ограничивает — от него остаётся только полоса.
        /// </summary>
        public static List<int> Lasso(IReadOnlyList<Pt> sites, IReadOnlyList<Pt> stroke, float thickness)
        {
            var result = new List<int>();
            if (sites == null || stroke == null || stroke.Count == 0) return result;

            float half = Math.Max(0f, thickness) * 0.5f;
            bool hasArea = stroke.Count >= 3;

            // Габариты контура с запасом на полосу: клетку вне них не имеет смысла и проверять,
            // а карт с тысячами клеток это избавляет от тысяч проходов по всему контуру.
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < stroke.Count; i++)
            {
                if (stroke[i].X < minX) minX = stroke[i].X;
                if (stroke[i].X > maxX) maxX = stroke[i].X;
                if (stroke[i].Y < minY) minY = stroke[i].Y;
                if (stroke[i].Y > maxY) maxY = stroke[i].Y;
            }
            minX -= half; minY -= half; maxX += half; maxY += half;

            for (int i = 0; i < sites.Count; i++)
            {
                var p = sites[i];
                if (p.X < minX || p.X > maxX || p.Y < minY || p.Y > maxY) continue;

                if (hasArea && PointInPolygon(stroke, p)) { result.Add(i); continue; }
                if (half > 0f && DistanceToPolyline(stroke, p, closed: hasArea) <= half) result.Add(i);
            }
            return result;
        }

        /// <summary>Клетки внутри прямоугольника по двум углам. Порядок углов любой: ДМ тянет
        /// рамку в ту сторону, в какую ему удобно, и «снизу-справа вверх-влево» — такая же
        /// нормальная рамка, как и обратная.</summary>
        public static List<int> Box(IReadOnlyList<Pt> sites, Pt a, Pt b)
        {
            var result = new List<int>();
            if (sites == null) return result;

            float minX = Math.Min(a.X, b.X), maxX = Math.Max(a.X, b.X);
            float minY = Math.Min(a.Y, b.Y), maxY = Math.Max(a.Y, b.Y);

            for (int i = 0; i < sites.Count; i++)
            {
                var p = sites[i];
                if (p.X >= minX && p.X <= maxX && p.Y >= minY && p.Y <= maxY) result.Add(i);
            }
            return result;
        }

        /// <summary>Точка внутри многоугольника — луч вправо, считаем пересечения (чёт-нечет).
        /// Невыпуклость держит честно: вырез буквы П даёт два пересечения, то есть «снаружи».</summary>
        public static bool PointInPolygon(IReadOnlyList<Pt> polygon, Pt p)
        {
            if (polygon == null || polygon.Count < 3) return false;

            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                // Сторона пересекает горизонталь точки? Границы взяты полуоткрыто (одна строгая,
                // другая нет) — иначе вершина, лежащая ровно на луче, считалась бы дважды.
                bool straddles = (a.Y > p.Y) != (b.Y > p.Y);
                if (!straddles) continue;

                float t = (p.Y - a.Y) / (b.Y - a.Y);
                float crossX = a.X + t * (b.X - a.X);
                if (p.X < crossX) inside = !inside;
            }
            return inside;
        }

        /// <summary>Расстояние от точки до ломаной. closed — считать ли замыкающее звено
        /// (у контура лассо оно есть, у незамкнутого мазка из двух точек — нет).</summary>
        public static float DistanceToPolyline(IReadOnlyList<Pt> line, Pt p, bool closed = false)
        {
            if (line == null || line.Count == 0) return float.MaxValue;
            if (line.Count == 1) return Distance(line[0], p);

            float best = float.MaxValue;
            for (int i = 0; i + 1 < line.Count; i++)
                best = Math.Min(best, DistanceToSegment(line[i], line[i + 1], p));
            if (closed && line.Count > 2)
                best = Math.Min(best, DistanceToSegment(line[line.Count - 1], line[0], p));
            return best;
        }

        static float DistanceToSegment(Pt a, Pt b, Pt p)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            float lenSq = dx * dx + dy * dy;
            if (lenSq <= 1e-12f) return Distance(a, p);   // вырожденное звено — просто точка

            float t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
            t = Math.Max(0f, Math.Min(1f, t));            // проекция за концы звена не уезжает
            float cx = a.X + t * dx, cy = a.Y + t * dy;
            return (float)Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
        }

        static float Distance(Pt a, Pt b)
            => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    }
}
