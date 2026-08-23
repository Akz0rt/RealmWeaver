namespace WorldGen.Rendering
{
    /// <summary>
    /// Что чром показывает при данной ширине рабочей области.
    ///
    /// Лежит в папке Generation, хотя это правило про интерфейс, — ровно за тем же, зачем там
    /// лежит CompactLayout: офлайновый стенд компилирует только эту папку. Правило «на какой
    /// ширине что пропадает» иначе не проверил бы никто, а ошибка в нём выглядит как «панель
    /// вдруг пустая» и ловится глазами через неделю.
    ///
    /// Порядок уступок задан макетом (design_handoff_map_toolbar, «Сужение по горизонтали»):
    /// настройки инструмента и кнопки действий видны на ЛЮБОЙ ширине и никогда не уезжают в
    /// скрытое меню; уступают сперва текстовые ярлыки настроек, потом длина ползунка, и лишь
    /// в самом конце складывается докер.
    /// </summary>
    public readonly struct ChromeLayout
    {
        /// <summary>Показывать ли текстовые ярлыки у настроек («Размер кисти»). Значение
        /// остаётся видно всегда — пропадает только слово.</summary>
        public readonly bool ShowSliderCaptions;
        public readonly float SliderWidth;
        /// <summary>Свёрнут ли докер в корешок. Свёрнутый раскрывается поверх карты.</summary>
        public readonly bool DockerCollapsed;

        public ChromeLayout(bool showSliderCaptions, float sliderWidth, bool dockerCollapsed)
        {
            ShowSliderCaptions = showSliderCaptions;
            SliderWidth = sliderWidth;
            DockerCollapsed = dockerCollapsed;
        }
    }

    public static class MapChromeLayout
    {
        public const float LabelsDropBelow = 1000f;
        public const float DockerCollapseAtOrBelow = 800f;
        public const float SliderWide = 80f;
        public const float SliderNarrow = 52f;

        /// <summary>Правило целиком. Границы взяты из макета дословно: ярлыки пропадают НИЖЕ 1000
        /// (на самой 1000 они ещё есть), докер складывается НА 800 И УЖЕ (на 800 уже свёрнут).
        /// Оба края несимметричны намеренно — так написано в задании, и городить симметрию
        /// «для красоты» значит разойтись с прототипом на один пиксель в двух местах.</summary>
        public static ChromeLayout For(float width)
        {
            bool captions = width >= LabelsDropBelow;
            return new ChromeLayout(
                showSliderCaptions: captions,
                sliderWidth: captions ? SliderWide : SliderNarrow,
                dockerCollapsed: width <= DockerCollapseAtOrBelow);
        }
    }
}
