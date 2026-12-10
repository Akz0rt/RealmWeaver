using UnityEngine;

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
        /// <summary>Совсем узкая вкладка: ползунки, масштаб «− % +» и сведения о карте прячутся.</summary>
        public readonly bool Compact;

        public ChromeLayout(bool showSliderCaptions, float sliderWidth, bool dockerCollapsed, bool compact = false)
        {
            Compact = compact;
            ShowSliderCaptions = showSliderCaptions;
            SliderWidth = sliderWidth;
            DockerCollapsed = dockerCollapsed;
        }
    }

    /// <summary>
    /// Прямоугольник в пикселях экрана — СВОЙ, а не UnityEngine.Rect.
    ///
    /// Причина ровно одна: офлайновый стенд компилирует эту папку со своими заглушками, а Rect
    /// в них нет. Завести его заглушкой значило бы проверять свой Rect вместо настоящего — тот же
    /// приём, которым SelectionGeometry держится без Unity. Настоящий Rect собирается на той
    /// стороне, в SurfaceRegistry, из этих четырёх чисел.
    ///
    /// Поля как у Unity: X/Y — ЛЕВЫЙ НИЖНИЙ угол, Y растёт ВВЕРХ.
    /// </summary>
    public readonly struct PixelRect
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Width;
        public readonly float Height;

        public PixelRect(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public float XMax => X + Width;
        public float YMax => Y + Height;
    }

    public static class MapChromeLayout
    {
        public const float LabelsDropBelow = 1000f;
        public const float DockerCollapseAtOrBelow = 800f;
        public const float SliderWide = 80f;
        public const float SliderNarrow = 52f;
        public const float CompactBelow = 720f;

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
                dockerCollapsed: width <= DockerCollapseAtOrBelow,
                compact: width < CompactBelow);
        }

        /// <summary>Отрезать у прямоугольника вкладки место под чром: карта рисуется только
        /// в том, что осталось.
        ///
        /// Числа отступов приходят СНАРУЖИ, а не берутся из MapChromeMetrics: метрики лежат
        /// в папке Rendering, которой стенд не видит, а дублировать их здесь значило бы завести
        /// второй источник одного числа. Правило — геометрия, числа — у метрик.
        ///
        /// Y растёт вверх, поэтому полоса опций (СВЕРХУ) отнимается от верхнего края, а строка
        /// состояния (СНИЗУ) — от нижнего. Если вкладка уже самого чрома, получается прямоугольник
        /// НУЛЕВОГО размера, а не отрицательного и не вывернутого: камера с таким видоискателем
        /// просто ничего не рисует, а вывернутый дал бы мусор на весь экран.</summary>
        public static PixelRect CarveViewport(PixelRect pane, float left, float top, float right, float bottom)
        {
            float xMin = pane.X + left;
            float xMax = pane.XMax - right;
            float yMin = pane.Y + bottom;
            float yMax = pane.YMax - top;
            return new PixelRect(xMin, yMin, Mathf.Max(0f, xMax - xMin), Mathf.Max(0f, yMax - yMin));
        }
    }
}
