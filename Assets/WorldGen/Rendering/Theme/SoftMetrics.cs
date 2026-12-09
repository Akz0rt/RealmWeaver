namespace WorldGen.Rendering.Theme
{
    /// <summary>
    /// Мерки «Мягкого» вида — ОДНА таблица на весь клиент (спек 2026-12-09). Числа — ориентир из
    /// макета A-v2; на чекпоинте ДМ они подбираются по глазу и меняются только здесь.
    /// Единицы — единицы канвы: плашка рисуется 1 px спрайта = 1 единица (PPU 100 на канве 100).
    /// </summary>
    public static class SoftMetrics
    {
        public const int CardRadius = 14;
        public const int ControlRadius = 10;
        public const int SegmentRadius = 8;
        public const int CheckRadius = 5;

        public const int CardPadding = 20;
        public const float FieldGap = 12f;
        public const float ControlHeight = 34f;
        public const int ButtonPaddingX = 14;
        public const int SegmentTrackInset = 3;

        public const int LabelSize = 11;    // подпись поля: жирная, Mut, капсом
        public const int ControlTextSize = 13;
        public const int BodySize = 13;
        public const int SmallSize = 12;
        public const int MinFitSize = 11;   // нижняя граница ужатия длинной подписи в зажатой кнопке

        /// <summary>Пересчёт кеглей части игрока, написанных под прежний крупный вид (17 — основной,
        /// 24 — заголовок), в компактный «Мягкий». Одна таблица на все экраны игрока, чтобы не править
        /// полсотни вызовов по одному и чтобы мастер, лист и план не разошлись.</summary>
        public static int FromLegacySize(int size) =>
            size >= 24 ? 20 : size >= 21 ? 17 : size >= 20 ? 16 : size >= 18 ? 15
            : size >= 16 ? 14 : size >= 15 ? 13 : 12;
    }
}
