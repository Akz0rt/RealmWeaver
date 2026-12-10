using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Generation;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Настройки инструмента «Точка» — ряд в полосе опций сверху, а не боковая панель:
    /// сколько сгенерировать, кнопка «Генерировать», отбор по типу, список точек, «+ Добавить»
    /// и «Очистить».
    ///
    /// Список точек и поиск по нему живут ВНУТРИ всплывашки, а не в полосе. Поиск в полосе съедал
    /// бы 130 px её ширины постоянно, а нужен он в те минуты, когда ищут точку.
    ///
    /// Ряд опций живёт в СВОЕЙ канве и лишь прижимается к прорези полосы — см. doc
    /// MapOptionBarWidgets.OptionRow: перевесить его под прорезь значит потерять его гашение
    /// вместе с панелью.
    /// </summary>
    public class PoiToolPanel : MonoBehaviour, IMapChromeResponsive
    {
        [Header("Источники")]
        public PoiManager poiManager;

        Font builtinFont;
        Transform canvasTransform;
        MapOptionBarWidgets.PopoverHost popovers;

        int genCount = 5;
        string searchText = "";
        PoiType? filterType = null;

        GameObject rowRoot;
        Transform listContent;
        InputField searchField;
        MapOptionBarWidgets.BarDropdown filterDropdown, listDropdown;
        Image addBtnBg;
        Text addBtnLabel;

        readonly Dictionary<string, Image> rowVisuals = new Dictionary<string, Image>();

        /// <summary>Отбор в всплывашке. Полный список типов из макета короче настоящего, поэтому
        /// берём настоящий: отбор, умеющий меньше типов, чем бывает точек, прячет часть карты.</summary>
        static readonly (PoiType? type, string label)[] Filters =
        {
            (null, "Все типы"),
            (PoiType.City, "Города"),
            (PoiType.Ruin, "Руины"),
            (PoiType.Dungeon, "Подземелья"),
            (PoiType.Fortress, "Крепости"),
            (PoiType.Tower, "Башни"),
            (PoiType.Temple, "Храмы"),
            (PoiType.Encounter, "Встречи"),
            (PoiType.Port, "Порты"),
        };

        void Awake()
        {
            builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
        }

        void OnEnable()
        {
            if (poiManager != null)
            {
                poiManager.OnPoisChanged += RebuildList;
                poiManager.OnSelectionChanged += HandleSelectionChanged;
                poiManager.OnPlacementArmedChanged += HandleArmedChanged;
            }
            RebuildList();
            HandleArmedChanged(poiManager != null && poiManager.PlacementArmed);
        }

        void OnDisable()
        {
            if (poiManager != null)
            {
                poiManager.OnPoisChanged -= RebuildList;
                poiManager.OnSelectionChanged -= HandleSelectionChanged;
                poiManager.OnPlacementArmedChanged -= HandleArmedChanged;
                poiManager.DisarmPlacement(); // не оставляем взвод активным при уходе с инструмента
            }
            popovers?.CloseCurrent();
        }

        // ── События ──────────────────────────────────────────────────────────────

        void HandleSelectionChanged(PoiData poi) => ApplyRowHighlight(poi?.Id);

        void HandleArmedChanged(bool armed)
        {
            if (addBtnLabel != null) addBtnLabel.text = armed ? "Отмена (Esc)" : "+ Добавить";
            if (addBtnBg != null) ThemeService.Tag(addBtnBg, armed ? ThemeRole.SpineRaised : ThemeRole.Accent);
            if (addBtnLabel != null) ThemeService.Tag(addBtnLabel, armed ? ThemeRole.SpineText : ThemeRole.AccentInk);
        }

        /// <summary>Ужаться под узкую вкладку. Ползунков в этом ряду нет — ужимать нечего;
        /// метод есть, чтобы полоса не разбирала панели по типам, а спрашивала интерфейс.
        /// Поле количества, кнопки и выпадашки не уступают ничего: настройки инструмента и
        /// действия обязаны быть видны на любой ширине.</summary>
        public void ApplyChrome(ChromeLayout layout) { }

        void OnSearchChanged(string value)
        {
            searchText = value;
            RebuildList();
        }

        void OnFilterChanged(PoiType? type)
        {
            filterType = type;
            filterDropdown?.SetValue(LabelOfFilter(type));
            RebuildList();
        }

        static string LabelOfFilter(PoiType? type)
        {
            foreach (var (t, label) in Filters)
                if (t.Equals(type)) return label;
            return "Все типы";
        }

        // ── Список ───────────────────────────────────────────────────────────────

        /// <summary>Пересобрать список во всплывашке. Всплывашка живёт только пока раскрыта, и
        /// после её закрытия listContent — уничтоженный объект: сравнение с null это ловит.</summary>
        void RebuildList()
        {
            UpdateCountLabel();
            if (listContent == null) return;

            for (int i = listContent.childCount - 1; i >= 0; i--)
                Destroy(listContent.GetChild(i).gameObject);
            rowVisuals.Clear();

            if (poiManager == null) return;
            string q = (searchText ?? "").Trim().ToLowerInvariant();
            foreach (var poi in poiManager.GetAllPois())
            {
                if (filterType.HasValue && poi.Type != filterType.Value) continue;
                if (q.Length > 0 && !(poi.Name ?? "").ToLowerInvariant().Contains(q)) continue;
                BuildRow(poi);
            }
            ApplyRowHighlight(poiManager.GetSelectedPoi()?.Id);
        }

        void UpdateCountLabel()
        {
            int n = poiManager != null ? poiManager.GetAllPois().Count : 0;
            listDropdown?.SetValue($"Точки · {n}");
        }

        void ApplyRowHighlight(string selectedId)
        {
            foreach (var kvp in rowVisuals)
                ThemeService.Tag(kvp.Value, kvp.Key == selectedId ? ThemeRole.SpineSelected : ThemeRole.SpineRaised);
        }

        /// <summary>Строка списка: слева название, справа тип приглушённым. Значка и стороны света
        /// здесь больше нет — во всплывашке 240 px строка в 42 px высотой съедала бы её целиком,
        /// а тип точки и есть то, по чему её отличают в списке.</summary>
        void BuildRow(PoiData poi)
        {
            var rowGO = new GameObject($"Row_{poi.Id}");
            rowGO.transform.SetParent(listContent, false);
            var bg = rowGO.AddComponent<Image>();
            ThemeService.Tag(bg, ThemeRole.SpineRaised);
            var btn = rowGO.AddComponent<Button>();
            btn.targetGraphic = bg;
            string id = poi.Id;
            btn.onClick.AddListener(() =>
            {
                poiManager?.SelectPoi(id);
                popovers.CloseCurrent();
            });
            rowGO.AddComponent<LayoutElement>().preferredHeight = 22f;

            var h = rowGO.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(9, 9, 0, 0);
            h.spacing = 6f;
            h.childControlWidth = true;
            h.childForceExpandWidth = false;
            h.childControlHeight = true;
            h.childForceExpandHeight = true;
            h.childAlignment = TextAnchor.MiddleLeft;

            var name = MapOptionBarWidgets.Label(rowGO.transform, builtinFont,
                string.IsNullOrEmpty(poi.Name) ? "(без имени)" : poi.Name,
                MapOptionBarWidgets.TextSize, ThemeRole.SpineText);
            name.raycastTarget = false;
            name.GetComponent<LayoutElement>().flexibleWidth = 1f;

            var type = MapOptionBarWidgets.Label(rowGO.transform, builtinFont, TypeName(poi.Type),
                MapOptionBarWidgets.TextSize, ThemeRole.SpineMuted, TextAnchor.MiddleRight);
            type.raycastTarget = false;

            rowVisuals[poi.Id] = bg;
        }

        // ── Сборка ───────────────────────────────────────────────────────────────

        void BuildUI()
        {
            var canvasGO = new GameObject("PoiToolCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = MapChromeMetrics.SortOptions;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            canvasTransform = canvasGO.transform;
            popovers = new MapOptionBarWidgets.PopoverHost(canvasTransform);

            // Прорезь не ищем: её найдёт сам ряд, и не один раз, а пока не найдёт. Порядок Awake
            // двух объектов сцены не определён — см. doc OptionRowFollower.
            rowRoot = MapOptionBarWidgets.OptionRow(canvasTransform, null);
            var t = rowRoot.transform;

            BuildCountField(t);
            MapOptionBarWidgets.ActionButton(t, builtinFont, "Генерировать", BarActionKind.Normal,
                () => poiManager?.GenerateAll(genCount));

            filterDropdown = MapOptionBarWidgets.DropdownButton(t, builtinFont, "Все типы",
                () => popovers.Toggle("poiFilter", filterDropdown.Rect, 150f,
                    BuildFilterPopover, filterDropdown.SetOpen));

            listDropdown = MapOptionBarWidgets.DropdownButton(t, builtinFont, "Точки · 0",
                () => popovers.Toggle("poiList", listDropdown.Rect, 240f,
                    BuildListPopover, OnListPopoverToggled));

            MapOptionBarWidgets.Spacer(t);
            BuildAddButton(t);
            MapOptionBarWidgets.ActionButton(t, builtinFont, "Очистить", BarActionKind.Danger,
                () => poiManager?.ClearAll());
        }

        /// <summary>Поле количества. Целые числа и не меньше нуля — генератору отрицательное
        /// количество сказать нечего, а пустое поле читаем как ноль, а не как «оставить прежнее»:
        /// иначе стёртое поле молча генерировало бы прошлое число.</summary>
        void BuildCountField(Transform t)
        {
            var go = new GameObject("CountField");
            go.transform.SetParent(t, false);
            var bg = go.AddComponent<Image>();
            ThemeService.Tag(bg, ThemeRole.SpineSunken);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Top);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Bottom);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Left);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Right);
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = 38f;
            le.preferredHeight = MapChromeMetrics.ControlHeight;

            var textGO = new GameObject("Text");
            textGO.transform.SetParent(go.transform, false);
            var text = textGO.AddComponent<Text>();
            text.font = builtinFont;
            text.fontSize = MapOptionBarWidgets.TextSize;
            text.alignment = TextAnchor.MiddleCenter;
            text.supportRichText = false;
            ThemeService.Tag(text, ThemeRole.SpineText);
            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(7f, 3f);
            tr.offsetMax = new Vector2(-7f, -3f);

            var field = go.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.textComponent = text;
            field.contentType = InputField.ContentType.IntegerNumber;
            field.lineType = InputField.LineType.SingleLine;
            field.text = genCount.ToString();
            field.onValueChanged.AddListener(v =>
            {
                genCount = int.TryParse(v, out var n) ? Mathf.Max(0, n) : 0;
            });
        }

        void BuildAddButton(Transform t)
        {
            var go = new GameObject("AddButton");
            go.transform.SetParent(t, false);
            addBtnBg = SoftUi.Plate(go, ThemeRole.Accent, SoftMetrics.SegmentRadius);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = addBtnBg;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => poiManager?.TogglePlacement());

            addBtnLabel = MapOptionBarWidgets.Label(go.transform, builtinFont, "+ Добавить",
                MapOptionBarWidgets.TextSize, ThemeRole.AccentInk, TextAnchor.MiddleCenter, false, false);
            addBtnLabel.raycastTarget = false;
            var tr = addBtnLabel.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.sizeDelta = Vector2.zero;
            tr.anchoredPosition = Vector2.zero;

            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = 96f;   // ширина под «Отмена (Esc)», иначе кнопка прыгает при взводе
            le.preferredHeight = MapChromeMetrics.ControlHeight;
        }

        // ── Всплывашки ───────────────────────────────────────────────────────────

        void BuildFilterPopover(Transform parent)
        {
            foreach (var (type, label) in Filters)
            {
                var t = type;
                AddPopoverRow(parent, label, () => OnFilterChanged(t));
            }
        }

        void OnListPopoverToggled(bool open)
        {
            listDropdown.SetOpen(open);
            if (!open) listContent = null;
        }

        void BuildListPopover(Transform parent)
        {
            BuildSearchField(parent);

            var listGO = new GameObject("List");
            listGO.transform.SetParent(parent, false);
            listGO.AddComponent<RectTransform>();
            var v = listGO.AddComponent<VerticalLayoutGroup>();
            v.spacing = 2f;
            v.childControlWidth = true;
            v.childForceExpandWidth = true;
            v.childControlHeight = true;
            v.childForceExpandHeight = false;
            listGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            listContent = listGO.transform;
            RebuildList();
        }

        void BuildSearchField(Transform parent)
        {
            var go = new GameObject("Search");
            go.transform.SetParent(parent, false);
            var bg = go.AddComponent<Image>();
            ThemeService.Tag(bg, ThemeRole.SpineSunken);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Top);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Bottom);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Left);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Right);
            go.AddComponent<LayoutElement>().preferredHeight = 24f;

            var textGO = new GameObject("Text");
            textGO.transform.SetParent(go.transform, false);
            var text = textGO.AddComponent<Text>();
            text.font = builtinFont;
            text.fontSize = MapOptionBarWidgets.TextSize;
            text.alignment = TextAnchor.MiddleLeft;
            text.supportRichText = false;
            ThemeService.Tag(text, ThemeRole.SpineText);
            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(8f, 3f);
            tr.offsetMax = new Vector2(-8f, -3f);

            var placeholderGO = new GameObject("Placeholder");
            placeholderGO.transform.SetParent(go.transform, false);
            var placeholder = placeholderGO.AddComponent<Text>();
            placeholder.text = "Поиск по названию";
            placeholder.font = builtinFont;
            placeholder.fontSize = MapOptionBarWidgets.TextSize;
            placeholder.alignment = TextAnchor.MiddleLeft;
            ThemeService.Tag(placeholder, ThemeRole.SpineMuted);
            var pr = placeholderGO.GetComponent<RectTransform>();
            pr.anchorMin = Vector2.zero;
            pr.anchorMax = Vector2.one;
            pr.offsetMin = new Vector2(8f, 3f);
            pr.offsetMax = new Vector2(-8f, -3f);

            searchField = go.AddComponent<InputField>();
            searchField.targetGraphic = bg;
            searchField.textComponent = text;
            searchField.placeholder = placeholder;
            searchField.lineType = InputField.LineType.SingleLine;
            // Строку поиска всплывашка переживает: закрыл, открыл — тот же отбор, что и был.
            searchField.text = searchText;
            searchField.onValueChanged.AddListener(OnSearchChanged);
        }

        void AddPopoverRow(Transform parent, string label, System.Action onPick)
        {
            var go = new GameObject($"Row_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.SpineRaised);
            go.AddComponent<LayoutElement>().preferredHeight = 22f;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() =>
            {
                onPick?.Invoke();
                popovers.CloseCurrent();
            });

            var text = MapOptionBarWidgets.Label(go.transform, builtinFont, label,
                MapOptionBarWidgets.TextSize, ThemeRole.SpineText, TextAnchor.MiddleLeft, false, false);
            text.raycastTarget = false;
            var tr = text.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(9f, 0f);
            tr.offsetMax = new Vector2(-9f, 0f);
        }

        static string TypeName(PoiType t)
        {
            switch (t)
            {
                case PoiType.City: return "Город";
                case PoiType.Ruin: return "Руины";
                case PoiType.Dungeon: return "Подземелье";
                case PoiType.Fortress: return "Крепость";
                case PoiType.Tower: return "Башня";
                case PoiType.Temple: return "Храм";
                case PoiType.Encounter: return "Встреча";
                case PoiType.Port: return "Порт";
                default: return "Точка";
            }
        }
    }
}
