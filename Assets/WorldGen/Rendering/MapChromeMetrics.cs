namespace WorldGen.Rendering
{
    /// <summary>
    /// Все числа раскладки редактора карты (вариант 3a из design_handoff_map_toolbar) — в одном месте.
    ///
    /// Раскладка — четыре зоны вокруг карты, как в графическом редакторе: полоса опций сверху,
    /// столбик инструментов слева, докер «Слои» справа, строка состояния снизу.
    ///
    /// Числа собраны здесь, а не рассыпаны по панелям, по цене одного урока: до этого высота полосы
    /// жила в MapToolbarUI, ширина столбика — в MapToolStrip, и каждая панель считала свой отступ
    /// сложением этих двух констант с собственным полем. Смена высоты полосы означала обход шести
    /// мест, и одно из них всегда забывалось.
    /// </summary>
    public static class MapChromeMetrics
    {
        // ── Полоса опций (сверху) ────────────────────────────────────────────────
        public const float OptionBarHeight = 34f;

        // ── Столбик инструментов (слева) ─────────────────────────────────────────
        public const float ToolStripWidth = 40f;
        public const float ToolButton = 32f;
        /// <summary>Сторона слота под значок внутри кнопки. Пока в слоте стоит БУКВА: рисованных
        /// значков в проекте нет (заявка на отрисовку — в плане арки). Слот сразу конечного
        /// размера, поэтому подмена буквы на картинку ничего не сдвинет.</summary>
        public const float ToolIcon = 18f;
        public const float ToolStripPad = 4f;
        public const float ToolStripGap = 3f;
        public const float SeparatorHeight = 7f;

        // ── Докер «Слои» (справа) ────────────────────────────────────────────────
        public const float DockerWidth = 240f;
        /// <summary>Корешок свёрнутого докера — появляется на узкой вкладке (чекпоинт C).</summary>
        public const float DockerSpineWidth = 28f;
        public const float DockerHeaderHeight = 26f;

        // ── Строка состояния (снизу) ─────────────────────────────────────────────
        public const float StatusBarHeight = 24f;

        // ── Общее ────────────────────────────────────────────────────────────────
        /// <summary>Высота кнопок и выпадашек в полосе опций.</summary>
        public const float ControlHeight = 24f;
        /// <summary>Зазор между кнопкой и раскрытой под ней всплывашкой.</summary>
        public const float PopoverGap = 6f;
        public const float BorderPx = 1f;

        // ── Пороги отклика на ширину вкладки (чекпоинт C) ────────────────────────
        /// <summary>Ширина, при которой видно всё.</summary>
        public const float WideMin = 1280f;
        /// <summary>Ниже этой ширины у настроек пропадают текстовые ярлыки, остаются значения.</summary>
        public const float LabelsDropBelow = 1000f;
        public const float SliderWide = 80f;
        public const float SliderNarrow = 52f;
        /// <summary>На этой ширине и уже докер складывается в корешок.</summary>
        public const float DockerCollapseAtOrBelow = 800f;

        // ── Порядок канв ─────────────────────────────────────────────────────────
        //
        // Новых канв не заводим: оболочка обрезает карту рамкой вкладки, и КАЖДУЮ отдельную канву
        // приходится отдельно находить и вписывать в рамку (SurfaceRegistry.Rewire, PaneChromeFrame).
        // Всплывашки живут последними детьми канвы своей панели.
        //
        // Докер НИЖЕ панелей опций намеренно: всплывашка из полосы опций обязана лечь поверх
        // докера — они пересекаются в правом верхнем углу.
        public const int SortChrome = 40;    // полоса опций, столбик, строка состояния
        public const int SortDocker = 55;    // MapLayersPanel
        public const int SortOptions = 62;   // EditorBrushPanel, PoiToolPanel и их всплывашки
    }
}
