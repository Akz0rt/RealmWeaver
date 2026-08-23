using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>Чем ДМ сейчас действует по карте. Ровно один инструмент активен всегда.
    ///
    /// Раньше это решение было размазано по трём местам: вкладка «Редактор» против вкладки «Точки»
    /// в верхней полосе, ссылка «Кисть ↔ Точное выделение» в шапке панели кисти и сетка из семи
    /// пилюль «что редактируем» внутри неё. Три переключателя на одно решение — ДМ 22 августа 2026
    /// попросил свести их в один.</summary>
    public enum MapTool
    {
        Relief,        // земля и вода: горы, равнина, водоём, реки, бездна — варианты ОДНОЙ кисти
        Biome,         // климат клетки по матрице тепло × влага
        Poi,           // постановка точки интереса + её список
        // Дописаны 23 августа 2026 (чекпоинт B). Прежний единый «Выбор» — кисть по радиусу —
        // распался на два ЖЕСТА, и это не переименование: лассо считает мазок границей и
        // заливает внутренность, рамка берёт прямоугольник по двум углам.
        //
        // Отдельного переключателя «Лассо / Бокс» быть не должно: жест задаётся клавишей в
        // столбике, иначе два контрола владеют одним выбором — ровно та болезнь, от которой
        // ДМ избавлялся в августе, сводя три переключателя в один список.
        Lasso,
        Box,
        Label          // названия областей на карте: правка, цвет, плотность
    }

    /// <summary>
    /// Вертикальный столбик инструментов у левого края карты — палитра, как в графическом
    /// редакторе: ширина 40 px, кнопка 32 × 32, внутри слот 18 × 18 под значок.
    ///
    /// НЕ MonoBehaviour и НЕ отдельный объект сцены — намеренно. Столбик строится внутри канваса
    /// верхней полосы (MapToolbarUI), и это не экономия на объекте, а обход целого класса возни:
    /// оболочка рабочего пространства обрезает карту рамкой вкладки, и каждый ОТДЕЛЬНЫЙ канвас
    /// приходится отдельно находить и отдельно вписывать в эту рамку (см. SurfaceRegistry.Rewire).
    /// Живя в чужом канвасе, столбик получает рамку даром.
    ///
    /// В слоте значка пока стоит БУКВА. Рисованных значков в проекте нет — заявка на отрисовку
    /// шести штук отдана ДМ (план арки 2026-08-23-map-toolbar-3a). Слот сразу конечного размера,
    /// поэтому подмена буквы на картинку ничего не сдвинет. Названия инструментов ушли из кнопок
    /// в подсказку при наведении: в 40 px слово не влезает, а именно узкий столбик и делает
    /// панель палитрой, а не списком кнопок.
    /// </summary>
    public sealed class MapToolStrip
    {
        /// <summary>Ширина столбика. Панели настроек отступают на неё вправо — иначе легли бы
        /// поверх него. Число живёт в MapChromeMetrics вместе с остальной раскладкой.</summary>
        public const float WidthPixels = MapChromeMetrics.ToolStripWidth;

        readonly Dictionary<MapTool, Image> buttonBg = new Dictionary<MapTool, Image>();
        readonly Dictionary<MapTool, Text> buttonTxt = new Dictionary<MapTool, Text>();
        readonly Action<MapTool> onPick;
        readonly Font font;

        Transform content;
        GameObject tooltipGO;
        Text tooltipText;
        RectTransform tooltipRect;

        public GameObject Root { get; }

        /// <summary>Порядок столбика: сперва кисти (они меняют карту), потом черта, потом то,
        /// что карту не красит. Буква — заглушка слота значка, подсказка — что всплывает при
        /// наведении (название и, через точку, чем инструмент занят).</summary>
        static readonly (MapTool tool, string letter, string tip)[] Brushes =
        {
            (MapTool.Relief, "Р", "Рельеф · земля и вода"),
            (MapTool.Biome,  "Б", "Биом · тепло и влага"),
        };

        static readonly (MapTool tool, string letter, string tip)[] Others =
        {
            (MapTool.Lasso, "Л",  "Лассо · обводка от руки"),
            (MapTool.Box,   "Бк", "Бокс · рамка по двум углам"),
            (MapTool.Label, "П",  "Подпись · названия на карте"),
            (MapTool.Poi,   "Т",  "Точка · точки интереса"),
        };

        public MapToolStrip(Transform parent, Font font, Action<MapTool> onPick)
        {
            this.font = font;
            this.onPick = onPick;

            Root = new GameObject("MapToolStrip");
            Root.transform.SetParent(parent, false);
            var bg = Root.AddComponent<Image>();
            ThemeService.Tag(bg, ThemeRole.Panel);
            MapOptionBarWidgets.Edge(Root, RectTransform.Edge.Right);

            var rect = Root.GetComponent<RectTransform>();
            // Прижат к левому краю, под полосой опций. anchorMax.y = 1 и растяжка по высоте НЕ
            // используются: столбику нужна высота ПО СОДЕРЖИМОМУ, иначе полоса фона тянется до
            // самого низа карты и закрывает её без всякой пользы.
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(0f, -MapChromeMetrics.OptionBarHeight);
            rect.sizeDelta = new Vector2(WidthPixels, 0f);

            // Столбик — окно прокрутки, а не просто колонка. Когда вкладку делят пополам, семь
            // кнопок по 32 px в оставшуюся высоту не влезают, и уступать обязана НЕ кнопка:
            // сжатая кнопка перестаёт быть квадратом под значок. Уступает видимая длина столбика.
            var scroll = Root.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 20f;
            Root.AddComponent<RectMask2D>();

            var contentGO = new GameObject("Content");
            contentGO.transform.SetParent(Root.transform, false);
            var contentRect = contentGO.AddComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = Vector2.zero;
            scroll.content = contentRect;
            scroll.viewport = Root.GetComponent<RectTransform>();

            var layout = contentGO.AddComponent<VerticalLayoutGroup>();
            int pad = Mathf.RoundToInt(MapChromeMetrics.ToolStripPad);
            layout.padding = new RectOffset(pad, pad, pad, pad);
            layout.spacing = MapChromeMetrics.ToolStripGap;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            contentGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            // Высоту самого окна держит отдельный сторож: по содержимому, пока оно влезает,
            // и по свободному месту, когда перестало.
            var sizer = Root.AddComponent<ToolStripSizer>();
            sizer.content = contentRect;
            // Тени (UiShadow) здесь НЕТ намеренно: ДМ убрал размытую кайму у панелей карты
            // 22 августа 2026. Не восстанавливать «для единообразия» — единообразие как раз в том,
            // что её нет ни у столбика, ни у настроек инструмента, ни у точек, ни у слоёв.

            content = contentGO.transform;
            foreach (var (tool, letter, tip) in Brushes) AddButton(tool, letter, tip);
            AddSeparator();
            foreach (var (tool, letter, tip) in Others) AddButton(tool, letter, tip);

            BuildTooltip(parent);
        }

        /// <summary>Подсветить выбранный инструмент. Зовёт владелец ПОСЛЕ того, как переключил
        /// панели: подсветка обязана показывать то, что уже произошло, а не то, что вот-вот
        /// произойдёт — иначе неудавшееся переключение оставит столбик врущим.</summary>
        public void Highlight(MapTool tool)
        {
            foreach (var kvp in buttonBg)
            {
                bool on = kvp.Key == tool;
                ThemeService.Tag(kvp.Value, on ? ThemeRole.Accent : ThemeRole.Elev);
                // Значок (пока буква) в покое приглушённый, на золотой заливке — тёмный.
                ThemeService.Tag(buttonTxt[kvp.Key], on ? ThemeRole.AccentInk : ThemeRole.Mut);
            }
        }

        void AddButton(MapTool tool, string letter, string tip)
        {
            var go = new GameObject($"Tool_{tool}");
            go.transform.SetParent(content, false);
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Elev);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onPick?.Invoke(tool));
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = MapChromeMetrics.ToolButton;
            le.minHeight = MapChromeMetrics.ToolButton;   // кнопка не сжимается, столбик скроллится

            // Слот под значок: квадрат 18 × 18 по центру кнопки. Сейчас в нём буква, потом —
            // картинка того же размера. Текст растянут по слоту, а не по кнопке, чтобы подмена
            // не потребовала трогать раскладку.
            var slotGO = new GameObject("IconSlot");
            slotGO.transform.SetParent(go.transform, false);
            var slotRect = slotGO.AddComponent<RectTransform>();
            slotRect.anchorMin = new Vector2(0.5f, 0.5f);
            slotRect.anchorMax = new Vector2(0.5f, 0.5f);
            slotRect.pivot = new Vector2(0.5f, 0.5f);
            slotRect.anchoredPosition = Vector2.zero;
            slotRect.sizeDelta = new Vector2(MapChromeMetrics.ToolIcon, MapChromeMetrics.ToolIcon);

            var textGO = new GameObject("Letter");
            textGO.transform.SetParent(slotGO.transform, false);
            var text = textGO.AddComponent<Text>();
            text.text = letter;
            text.font = font;
            text.fontSize = 13;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            ThemeService.Tag(text, ThemeRole.Mut);
            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.sizeDelta = Vector2.zero;
            tr.anchoredPosition = Vector2.zero;

            MapOptionBarWidgets.OnHover(go,
                () => ShowTooltip(tip, go.GetComponent<RectTransform>()),
                HideTooltip);

            buttonBg[tool] = img;
            buttonTxt[tool] = text;
        }

        /// <summary>Черта между кистями и остальным. Не кнопка и не текст — тонкая полоска,
        /// чтобы группы читались как группы, а не как один длинный список.</summary>
        void AddSeparator()
        {
            var go = new GameObject("Separator");
            go.transform.SetParent(content, false);
            go.AddComponent<LayoutElement>().preferredHeight = MapChromeMetrics.SeparatorHeight;

            var lineGO = new GameObject("Line");
            lineGO.transform.SetParent(go.transform, false);
            var img = lineGO.AddComponent<Image>();
            img.raycastTarget = false;
            ThemeService.Tag(img, ThemeRole.Border);
            var tr = lineGO.GetComponent<RectTransform>();
            tr.anchorMin = new Vector2(0f, 0.5f);
            tr.anchorMax = new Vector2(1f, 0.5f);
            tr.pivot = new Vector2(0.5f, 0.5f);
            tr.sizeDelta = new Vector2(0f, MapChromeMetrics.BorderPx);
            tr.anchoredPosition = Vector2.zero;
        }

        // ── Подсказка ────────────────────────────────────────────────────────────

        /// <summary>Одна подсказка на весь столбик, а не по штуке на кнопку: показана всё равно
        /// не больше одной. Живёт ПОСЛЕДНИМ ребёнком канваса, иначе её накрывает полоса опций.</summary>
        void BuildTooltip(Transform canvasTransform)
        {
            tooltipGO = new GameObject("ToolTooltip");
            tooltipGO.transform.SetParent(canvasTransform, false);
            tooltipGO.transform.SetAsLastSibling();
            var img = tooltipGO.AddComponent<Image>();
            img.raycastTarget = false;
            ThemeService.Tag(img, ThemeRole.Elev);
            MapOptionBarWidgets.Edge(tooltipGO, RectTransform.Edge.Top);
            MapOptionBarWidgets.Edge(tooltipGO, RectTransform.Edge.Bottom);
            MapOptionBarWidgets.Edge(tooltipGO, RectTransform.Edge.Left);
            MapOptionBarWidgets.Edge(tooltipGO, RectTransform.Edge.Right);

            tooltipRect = tooltipGO.GetComponent<RectTransform>();
            tooltipRect.anchorMin = new Vector2(0f, 1f);
            tooltipRect.anchorMax = new Vector2(0f, 1f);
            tooltipRect.pivot = new Vector2(0f, 0.5f);

            var textGO = new GameObject("Text");
            textGO.transform.SetParent(tooltipGO.transform, false);
            tooltipText = textGO.AddComponent<Text>();
            tooltipText.font = font;
            tooltipText.fontSize = MapOptionBarWidgets.TextSize;
            tooltipText.alignment = TextAnchor.MiddleLeft;
            tooltipText.raycastTarget = false;
            tooltipText.horizontalOverflow = HorizontalWrapMode.Overflow;
            tooltipText.verticalOverflow = VerticalWrapMode.Overflow;
            ThemeService.Tag(tooltipText, ThemeRole.Txt);
            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(8f, 4f);
            tr.offsetMax = new Vector2(-8f, -4f);

            tooltipGO.SetActive(false);
        }

        void ShowTooltip(string tip, RectTransform button)
        {
            if (tooltipGO == null) return;
            tooltipText.text = tip;
            tooltipGO.SetActive(true);
            // Ширина по тексту: отступы 4 / 8 из макета.
            tooltipRect.sizeDelta = new Vector2(tooltipText.preferredWidth + 16f,
                                                tooltipText.preferredHeight + 8f);

            // Справа от кнопки, напротив её центра. Считаем по мировым углам, а не по числам
            // раскладки: канвас может быть вписан в рамку вкладки, и тогда локальные координаты
            // столбика уже не совпадают с оконными.
            var corners = new Vector3[4];
            button.GetWorldCorners(corners);
            float centerY = (corners[0].y + corners[1].y) * 0.5f;
            tooltipRect.position = new Vector3(corners[2].x + MapChromeMetrics.PopoverGap, centerY, corners[2].z);
        }

        void HideTooltip()
        {
            if (tooltipGO != null) tooltipGO.SetActive(false);
        }
    }

    /// <summary>Держит высоту окна прокрутки столбика: по содержимому, пока оно влезает между
    /// полосой опций и строкой состояния, и по свободному месту, когда перестало.
    ///
    /// Отдельным сторожем, а не разовым расчётом: высота хозяина меняется, когда ДМ делит вкладку
    /// пополам, и посчитанная однажды высота осталась бы врать до перезапуска.</summary>
    public sealed class ToolStripSizer : MonoBehaviour
    {
        public RectTransform content;
        RectTransform self;

        void Awake() => self = GetComponent<RectTransform>();

        void LateUpdate()
        {
            if (content == null || self == null) return;
            var host = self.parent as RectTransform;
            if (host == null) return;

            float available = host.rect.height
                              - MapChromeMetrics.OptionBarHeight
                              - MapChromeMetrics.StatusBarHeight;
            if (available <= 0f) return;

            float wanted = LayoutUtility.GetPreferredHeight(content);
            // Ноль здесь — не «столбик пустой», а «раскладка ещё не пересчиталась»: в кадре
            // сборки этот сторож может отработать раньше неё. Записав ноль, мы схлопнули бы
            // столбик, а RectMask2D срезал бы все кнопки до следующего кадра.
            if (wanted <= 0f) return;
            self.sizeDelta = new Vector2(self.sizeDelta.x, Mathf.Min(wanted, available));
        }
    }
}
