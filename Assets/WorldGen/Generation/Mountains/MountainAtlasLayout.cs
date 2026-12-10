using System;

namespace WorldGen.Generation.Mountains
{
    /// <summary>
    /// Договор об атласе гор v2 между выпечкой (Tools/mountain-harness, режим atlas) и отрисовкой
    /// (шаг 3: квад на гору + шейдер). Живёт в чистом слое, чтобы обе стороны читали одни числа.
    ///
    /// РАСКЛАДКА. Сетка Columns×Rows клеток по CellPx точек. Варианты идут по видам горы подряд:
    /// одиночные, звенья гряды, пологие. Номер варианта горы = начало своего вида + бросок·число.
    ///
    /// КЛЕТКА. Внутри поля Margin лежит «рамка горы»: по ширине — от −hw до +hw, по высоте — от
    /// нижней точки подошвы (BaseY расстановки) до вершины (Height). Поле нужно под половину линии
    /// туши, выходящую за силуэт, и чтобы мипмапы не тянули краску соседней клетки. Квад горы
    /// в мире поэтому шире рамки: см. QuadScaleX/QuadScaleY.
    ///
    /// КАНАЛЫ (RGBA8, данные — линейно, без sRGB):
    ///   R — тело: доля покрытия ячейки силуэтом;
    ///   G — расстояние до СЕРЕДИНЫ видимой линии гребня, точки атласа / DistanceRangePx;
    ///   B — крошка: 255 — метка видна на всех слоях массы, 170 — со среднего, 85 — только в ядре
    ///       (метки слоя с меньшей густотой — префикс меток большей, MountainInk.PlaceGrit);
    ///   A — половина толщины линии у ближайшей её точки при густоте 1 (средний слой), точки
    ///       атласа / DistanceRangePx; 0 — линии здесь нет (низ горы не обводится).
    /// Шейдер: w = A > 0 ? max(A·Density(слой), MinInkPx·fw) : 0, ink = 1 − smoothstep(w − fw, w + fw, G).
    /// Отсечение — по max(тело, тушь): наружная половина линии лежит вне силуэта.
    /// </summary>
    public static class MountainAtlasLayout
    {
        public const int CellPx = 128;
        public const int Columns = 8;
        public const int Rows = 4;
        public const int WidthPx = CellPx * Columns;
        public const int HeightPx = CellPx * Rows;

        /// <summary>Поле клетки вокруг рамки горы, точки атласа.</summary>
        public const int Margin = 14;

        /// <summary>Чем кодируются расстояния в каналах G и A: значение 255 = столько точек атласа.</summary>
        public const float DistanceRangePx = 32f;

        public const int SingleStart = 0, SingleCount = 16;
        public const int RidgeStart = 16, RidgeCount = 10;
        public const int GentleStart = 26, GentleCount = 6;
        public const int VariantCount = 32;

        /// <summary>Размер рамки горы внутри клетки, точки атласа.</summary>
        public const int FramePx = CellPx - 2 * Margin;

        /// <summary>Во сколько раз квад горы больше её рамки — по обеим осям одинаково.</summary>
        public const float QuadScale = CellPx / (float)FramePx;

        /// <summary>
        /// Пропорции рамки (ширина 2·hw к высоте), под которые запечён каждый вид. Средние по
        /// расстановке v2: hw ≈ 0,95·r·(1 + 0,35·tx), hh ≈ 1,9·r. У звена гряды tx &gt; 0,75 —
        /// оно шире. Отклонение конкретной горы ±15 % лишь чуть растягивает линию.
        /// </summary>
        public const float SingleAspect = 1.05f;
        public const float RidgeAspect = 1.3f;
        public const float GentleAspect = 1.05f;

        public static float Aspect(MountainKind kind)
            => kind == MountainKind.Ridge ? RidgeAspect : kind == MountainKind.Gentle ? GentleAspect : SingleAspect;

        /// <summary>Номер варианта для горы данного вида и броска в [0, 1).</summary>
        public static int Variant(MountainKind kind, float roll)
        {
            int start, count;
            switch (kind)
            {
                case MountainKind.Ridge: start = RidgeStart; count = RidgeCount; break;
                case MountainKind.Gentle: start = GentleStart; count = GentleCount; break;
                default: start = SingleStart; count = SingleCount; break;
            }
            int k = (int)Math.Floor(Math.Max(0f, Math.Min(0.999999f, roll)) * count);
            return start + k;
        }

        public static MountainKind KindOf(int variant)
            => variant >= GentleStart ? MountainKind.Gentle : variant >= RidgeStart ? MountainKind.Ridge : MountainKind.Single;

        /// <summary>Левый верхний угол клетки варианта, точки атласа (строки сверху вниз).</summary>
        public static void CellOrigin(int variant, out int x, out int y)
        {
            x = (variant % Columns) * CellPx;
            y = (variant / Columns) * CellPx;
        }

        /// <summary>Значение канала крошки для метки, которая появляется начиная со слоя tierFrom.</summary>
        public static byte GritLevel(int tierFrom) => (byte)(255 - 85 * Math.Max(0, Math.Min(2, tierFrom)));
    }
}
