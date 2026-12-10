namespace WorldGen.Rendering
{
    /// <summary>
    /// Все числа раскладки редактора карты — в одном месте.
    ///
    /// С 10.12.2026 (этап 3 передачи дизайна, макеты m14–m17; решение ДМ «как в макете») хром ПЛАВАЕТ
    /// поверх карты, а карта занимает всю рамку вкладки: плашка инструментов слева сверху, карточка
    /// «Слои» справа сверху, одна тёмная лента внизу — опции инструмента вместе со строкой состояния.
    /// Всё с отступом FloatInset от краёв рамки. Прежняя раскладка 3a (полоса опций сверху, столбик
    /// во всю высоту, пристыкованный докер, вырез карты под них) этим заменена.
    ///
    /// Числа собраны здесь, а не рассыпаны по панелям, по цене одного урока: когда высота полосы жила
    /// в одном файле, а ширина столбика в другом, смена одного числа означала обход шести мест.
    /// </summary>
    public static class MapChromeMetrics
    {
        /// <summary>Отступ плавающих плашек от краёв рамки вкладки и друг от друга.</summary>
        public const float FloatInset = 12f;

        // ── Нижняя лента (rw-ribbon): опции инструмента + состояние ──────────────
        public const float RibbonHeight = 46f;
        public const int RibbonRadius = 12;
        /// <summary>Сколько места снизу занимает лента вместе с отступами: выше неё открываются
        /// всплывашки и кончается плашка инструментов.</summary>
        public const float RibbonReserve = FloatInset + RibbonHeight + FloatInset;

        // ── Плашка инструментов (rw-tools) ───────────────────────────────────────
        public const float ToolButton = 34f;
        public const float ToolStripPad = 6f;
        public const float ToolStripGap = 4f;
        public const float ToolStripWidth = ToolButton + 2f * ToolStripPad;
        public const int ToolStripRadius = 12;
        /// <summary>Сторона слота под значок внутри кнопки. Пока в слоте стоит БУКВА: рисованных
        /// значков в проекте нет (их нарисует автор). Слот сразу конечного размера.</summary>
        public const float ToolIcon = 18f;
        public const float SeparatorHeight = 5f;

        // ── Карточка «Слои» (справа сверху) ──────────────────────────────────────
        public const float DockerWidth = 186f;
        /// <summary>Свёрнутая карточка — язычок «С» 28 × 120 (макет m15).</summary>
        public const float DockerSpineWidth = 28f;
        public const float DockerSpineHeight = 120f;
        public const int DockerRadius = 14;

        // ── Общее ────────────────────────────────────────────────────────────────
        /// <summary>Высота кнопок, сегментов и выпадашек в ленте.</summary>
        public const float ControlHeight = 28f;
        /// <summary>Зазор между лентой и раскрытой НАД ней всплывашкой.</summary>
        public const float PopoverGap = 6f;
        public const float BorderPx = 1f;

        // Пороги сужения живут НЕ здесь, а в MapChromeLayout (папка Generation): это правило,
        // а не размер, и его проверяет офлайновый стенд.

        // ── Порядок канв ─────────────────────────────────────────────────────────
        //
        // Новых канв не заводим: каждую отдельную канву приходится вписывать в рамку вкладки
        // (SurfaceRegistry.Rewire, PaneChromeFrame). Всплывашки живут последними детьми канвы своей
        // панели. Карточка «Слои» НИЖЕ панелей опций: всплывашка из ленты обязана лечь поверх неё.
        public const int SortChrome = 40;    // лента, плашка инструментов
        public const int SortDocker = 55;    // MapLayersPanel
        public const int SortOptions = 62;   // EditorBrushPanel, PoiToolPanel и их всплывашки
    }
}
