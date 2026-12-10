namespace WorldGen.Rendering.Theme
{
    /// <summary>
    /// Мерки SoftUi — ОДНА таблица на весь клиент. С 10.12.2026 — по tokens.json передачи дизайна
    /// «C · Гримуар»; на чекпоинте ДМ они подбираются по глазу и меняются только здесь.
    /// Единицы — единицы канвы: плашка рисуется 1 px спрайта = 1 единица (PPU 100 на канве 100).
    /// </summary>
    public static class SoftMetrics
    {
        // Скругления (radius-* в tokens.json). Пилюли 999 рисуются радиусом в полвысоты.
        public const int CardRadius = 14;
        public const int PanelRadius = 16;     // плашка «Выбрано», окно вопроса, рамка карты
        public const int ChoiceRadius = 12;    // карточка выбора (rw-choice)
        public const int ControlRadius = 10;
        public const int SegmentRadius = 8;    // сегмент, строка списка
        public const int CheckRadius = 5;

        public const int CardPadding = 20;
        public const float FieldGap = 12f;
        public const float ControlHeight = 34f;
        public const float ControlHeightLarge = 42f;   // «Далее» внизу мастера
        public const int ButtonPaddingX = 14;
        public const int ButtonPaddingXLarge = 22;
        public const int SegmentTrackInset = 2;
        public const float SegmentHeight = 30f;
        public const float ChipHeight = 30f;
        public const float PillHeight = 20f;
        public const int BandHeight = 5;       // цветная полоса группы класса
        public const float PlateWidth = 300f;  // плашка «Выбрано»
        public const float DialogWidth = 420f;
        public const float TooltipMaxWidth = 280f;
        public const float TooltipDelay = 0.35f;

        // Кегли (стили type.groups в tokens.json).
        public const int LabelSize = 15;       // подпись поля: шрифт заголовков, Mut, без капса
        public const int ControlTextSize = 14; // body-strong: кнопки
        public const int BodySize = 14;        // body
        public const int SmallSize = 13;       // body-s: подписи карточек, строка состояния
        public const int CaptionSize = 12;     // caption: пилюли, счётчики
        public const int TitleS = 19;          // имя на карточке выбора, раздел экрана
        public const int TitleM = 20;          // заголовок окна вопроса, карточка места
        public const int TitleL = 28;          // имя на плашке «Выбрано»
        public const int TitleXL = 34;         // заголовок шага мастера
        public const int MinFitSize = 11;      // нижняя граница ужатия длинной подписи в зажатой кнопке

        /// <summary>Пересчёт кеглей части игрока, написанных под прежний крупный вид (17 — основной,
        /// 24 — заголовок), в компактный «Мягкий». Одна таблица на все экраны игрока, чтобы не править
        /// полсотни вызовов по одному и чтобы мастер, лист и план не разошлись.</summary>
        public static int FromLegacySize(int size) =>
            size >= 24 ? 20 : size >= 21 ? 17 : size >= 20 ? 16 : size >= 18 ? 15
            : size >= 16 ? 14 : size >= 15 ? 13 : 12;
    }
}
