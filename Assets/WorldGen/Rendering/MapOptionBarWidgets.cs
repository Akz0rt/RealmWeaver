using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>Как красится кнопка действия в полосе опций.</summary>
    public enum BarActionKind
    {
        Primary,   // главное действие: золотая заливка
        Normal,    // обычное
        Danger     // опасное: «Отменить всё», «Очистить»
    }

    /// <summary>
    /// Словарь элементов полосы опций редактора карты: сегментированный переключатель,
    /// кнопка-выпадашка, ползунок, кнопка действия, всплывашка и ряд опций как таковой.
    ///
    /// Зачем отдельным файлом. Опции трёх разных панелей (кисти, выделение, точки) обязаны
    /// выглядеть ОДИНАКОВО — иначе полоса читается как три чужих друг другу куска. Раньше каждая
    /// панель строила свои кнопки сама, и они разъезжались на пару пикселей и на полтона.
    ///
    /// Ни одного числа размера здесь не выдумано: всё либо из MapChromeMetrics, либо из макета
    /// design_handoff_map_toolbar (раздел «Общие элементы полосы»). Движок не умеет ни теней, ни
    /// скруглений, ни градиентов — все границы это сплошная линия 1 px ролью Border, все выделения
    /// это смена заливки.
    /// </summary>
    public static class MapOptionBarWidgets
    {
        // Кегли из макета. 11 — рабочий размер полосы, 12 — только название инструмента слева.
        // Лента тёмная (rw-ribbon на spine, этап 3 передачи дизайна): все детали ниже — в ролях
        // столбца: текст spine-text, приглушённый spine-muted, кнопка spine-raised, выбранное tool-active.
        public const int TextSize = 13;
        public const int TitleSize = 17;
        public const int CaptionSize = 12;

        // ── Линии ────────────────────────────────────────────────────────────────

        /// <summary>Линия 1 px ролью Border вдоль одной стороны объекта.
        ///
        /// Сделана дочерней картинкой, а не компонентом Outline, намеренно: Outline красится
        /// цветом ОДИН раз при создании и не знает про смену темы (ThemeService.Tag умеет только
        /// Graphic), да и рисует обводку сразу со всех сторон, а макету нужна одна сторона.</summary>
        public static Image Edge(GameObject host, RectTransform.Edge side, float thickness = -1f)
        {
            if (thickness <= 0f) thickness = MapChromeMetrics.BorderPx;
            var go = new GameObject($"Edge_{side}");
            go.transform.SetParent(host.transform, false);
            var img = go.AddComponent<Image>();
            img.raycastTarget = false;
            ThemeService.Tag(img, ThemeRole.SpineRaised);

            var r = go.GetComponent<RectTransform>();
            switch (side)
            {
                case RectTransform.Edge.Top:
                    r.anchorMin = new Vector2(0f, 1f); r.anchorMax = Vector2.one;
                    r.pivot = new Vector2(0.5f, 1f); r.sizeDelta = new Vector2(0f, thickness);
                    break;
                case RectTransform.Edge.Bottom:
                    r.anchorMin = Vector2.zero; r.anchorMax = new Vector2(1f, 0f);
                    r.pivot = new Vector2(0.5f, 0f); r.sizeDelta = new Vector2(0f, thickness);
                    break;
                case RectTransform.Edge.Left:
                    r.anchorMin = Vector2.zero; r.anchorMax = new Vector2(0f, 1f);
                    r.pivot = new Vector2(0f, 0.5f); r.sizeDelta = new Vector2(thickness, 0f);
                    break;
                default: // Right
                    r.anchorMin = new Vector2(1f, 0f); r.anchorMax = Vector2.one;
                    r.pivot = new Vector2(1f, 0.5f); r.sizeDelta = new Vector2(thickness, 0f);
                    break;
            }
            r.anchoredPosition = Vector2.zero;
            return img;
        }

        /// <summary>Вертикальная черта-разделитель ВНУТРИ ряда: отдельный элемент раскладки
        /// шириной 1 px и заданной высоты (в макете 20 px после названия инструмента).</summary>
        public static GameObject Divider(Transform parent, float height)
        {
            var go = new GameObject("Divider");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.raycastTarget = false;
            ThemeService.Tag(img, ThemeRole.SpineRaised);
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = MapChromeMetrics.BorderPx;
            le.preferredHeight = height;
            le.flexibleWidth = 0f;
            return go;
        }

        // ── Текст ────────────────────────────────────────────────────────────────

        public static Text Label(Transform parent, Font font, string text, int size, ThemeRole role,
                                 TextAnchor align = TextAnchor.MiddleLeft, bool bold = false,
                                 bool asLayoutItem = true)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.text = text;
            t.font = font;
            t.fontSize = size;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            ThemeService.Tag(t, role);
            // Подпись внутри кнопки растянута по ней и в раскладке ряда не участвует — тогда
            // LayoutElement ей не нужен. Раньше он всё равно вешался и тут же уничтожался, но
            // Destroy откладывается до конца кадра, и один кадр раскладка считалась по мёртвому
            // элементу: кнопки на первом кадре выходили не той ширины.
            if (asLayoutItem)
            {
                var le = go.AddComponent<LayoutElement>();
                le.preferredHeight = MapChromeMetrics.ControlHeight;
                le.preferredWidth = t.preferredWidth;
            }
            return t;
        }

        // ── Сегментированный переключатель ───────────────────────────────────────

        /// <summary>Ряд кнопок, из которых выбрана ровно одна. Нейтрального состояния нет —
        /// это правило ДМ и оно шире одного элемента: у «Рельефа» вариант активен всегда.</summary>
        public sealed class SegmentedBar
        {
            public GameObject Root;
            readonly List<Image> backs = new List<Image>();
            readonly List<Text> texts = new List<Text>();
            readonly HashSet<int> disabled = new HashSet<int>();
            int selected;

            public int Selected => selected;

            internal void Add(Image back, Text text, bool isDisabled)
            {
                if (isDisabled) disabled.Add(backs.Count);
                backs.Add(back);
                texts.Add(text);
            }

            public bool IsDisabled(int index) => disabled.Contains(index);

            public void SetSelected(int index)
            {
                if (IsDisabled(index)) return;
                selected = index;
                Repaint();
            }

            public void Repaint()
            {
                for (int i = 0; i < backs.Count; i++)
                {
                    if (disabled.Contains(i))
                    {
                        ThemeService.Tag(backs[i], ThemeRole.ToolActive, 0f);
                        ThemeService.Tag(texts[i], ThemeRole.SpineMuted, 0.45f);
                        continue;
                    }
                    bool on = i == selected;
                    ThemeService.Tag(backs[i], ThemeRole.ToolActive, on ? (float?)null : 0f);
                    ThemeService.Tag(texts[i], on ? ThemeRole.OnToolActive : ThemeRole.SpineMuted);
                }
            }
        }

        /// <param name="disabledIndexes">Клавиши, которые видны, но не нажимаются (например
        /// «Бездна»: механики ещё нет, а место в ряду за ней уже держится).</param>
        /// <param name="separatorAfter">После какой клавиши поставить вертикальную черту
        /// (у «Рельефа» она делит землю и воду). −1 — без черты.</param>
        public static SegmentedBar Segmented(Transform parent, Font font, string[] labels, int selected,
                                             Action<int> onPick, int[] disabledIndexes = null,
                                             int separatorAfter = -1)
        {
            var host = new GameObject("Segmented");
            host.transform.SetParent(parent, false);
            SoftUi.Plate(host, ThemeRole.SpineSunken, SoftMetrics.ControlRadius);   // rw-seg--dark

            var layout = host.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(2, 2, 2, 2);
            layout.spacing = 0f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = true;
            layout.childAlignment = TextAnchor.MiddleLeft;
            var fitter = host.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            host.AddComponent<LayoutElement>().preferredHeight = MapChromeMetrics.ControlHeight;

            var bar = new SegmentedBar { Root = host };
            var off = new HashSet<int>(disabledIndexes ?? Array.Empty<int>());

            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var go = new GameObject($"Seg_{labels[i]}");
                go.transform.SetParent(host.transform, false);
                var img = SoftUi.Plate(go, ThemeRole.ToolActive, SoftMetrics.SegmentRadius);

                var text = Label(go.transform, font, labels[i], TextSize, ThemeRole.SpineMuted,
                                 TextAnchor.MiddleCenter, false, false);
                text.raycastTarget = false;
                var tr = text.GetComponent<RectTransform>();
                tr.anchorMin = Vector2.zero;
                tr.anchorMax = Vector2.one;
                tr.sizeDelta = Vector2.zero;
                tr.anchoredPosition = Vector2.zero;

                var le = go.AddComponent<LayoutElement>();
                // Отступы 4 / 8 из макета: ширина клавиши = текст + 16.
                le.preferredWidth = text.preferredWidth + 20f;
                le.preferredHeight = MapChromeMetrics.ControlHeight - 4f;

                bool isOff = off.Contains(i);
                if (!isOff)
                {
                    var btn = go.AddComponent<Button>();
                    btn.targetGraphic = img;
                    btn.transition = Selectable.Transition.None;
                    btn.onClick.AddListener(() =>
                    {
                        bar.SetSelected(index);
                        onPick?.Invoke(index);
                    });
                }
                bar.Add(img, text, isOff);

                if (i == separatorAfter) Divider(host.transform, MapChromeMetrics.ControlHeight - 8f);
            }

            bar.SetSelected(Mathf.Clamp(selected, 0, labels.Length - 1));
            bar.Repaint();   // на случай, если стартовая клавиша оказалась выключенной
            return bar;
        }

        // ── Кнопка-выпадашка ─────────────────────────────────────────────────────

        /// <summary>Кнопка, раскрывающая всплывашку. Ярлык кнопки — ТЕКУЩЕЕ ЗНАЧЕНИЕ без префикса
        /// («Горы ▾», а не «Рельеф: Горы ▾»): с префиксом полоса не влезает в узкую вкладку.</summary>
        public sealed class BarDropdown
        {
            public GameObject Root;
            public RectTransform Rect;
            internal Image back;
            internal Text value;
            internal Text caret;

            public void SetValue(string text) => value.text = text;

            public void SetOpen(bool open)
            {
                ThemeService.Tag(back, open ? ThemeRole.ToolActive : ThemeRole.SpineRaised);
                ThemeService.Tag(value, open ? ThemeRole.OnToolActive : ThemeRole.SpineText);
                ThemeService.Tag(caret, open ? ThemeRole.OnToolActive : ThemeRole.SpineMuted);
            }
        }

        public static BarDropdown DropdownButton(Transform parent, Font font, string value, Action onClick)
        {
            var go = new GameObject("Dropdown");
            go.transform.SetParent(parent, false);
            var img = SoftUi.Plate(go, ThemeRole.SpineRaised, SoftMetrics.SegmentRadius);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => onClick?.Invoke());

            var layout = go.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(10, 10, 0, 0);
            layout.spacing = 5f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = true;
            layout.childAlignment = TextAnchor.MiddleLeft;
            go.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            go.AddComponent<LayoutElement>().preferredHeight = MapChromeMetrics.ControlHeight;

            var valueText = Label(go.transform, font, value, TextSize, ThemeRole.SpineText);
            valueText.raycastTarget = false;
            var caret = Label(go.transform, font, "▾", 10, ThemeRole.SpineMuted);
            caret.raycastTarget = false;
            caret.GetComponent<LayoutElement>().preferredWidth = 9f;

            return new BarDropdown
            {
                Root = go,
                Rect = go.GetComponent<RectTransform>(),
                back = img,
                value = valueText,
                caret = caret
            };
        }

        // ── Ползунок ─────────────────────────────────────────────────────────────

        /// <summary>Ползунок полосы: подпись, дорожка, значение. Значение целое — промежуточных
        /// долей ДМ не задаёт нигде.</summary>
        public sealed class BarSlider
        {
            public GameObject Root;
            internal Text caption;
            internal Text valueText;
            internal Slider slider;
            internal LayoutElement trackLayout;

            public float Value
            {
                get => slider.value;
                set => slider.value = value;
            }

            /// <summary>Сменить назначение ползунка на лету: у «Рельефа» вариант «Реки» подменяет
            /// «Размер кисти» на «Ширину русла» с другими границами.</summary>
            public void Retarget(string label, float min, float max, float value)
            {
                caption.text = label;
                slider.minValue = min;
                slider.maxValue = max;
                slider.SetValueWithoutNotify(Mathf.Clamp(value, min, max));
                valueText.text = Mathf.RoundToInt(slider.value).ToString();
            }

            /// <summary>Применить правило сужения: на узкой вкладке у ползунка пропадает
            /// словесный ярлык (значение остаётся видно) и укорачивается дорожка.</summary>
            public void ApplyChrome(ChromeLayout layout)
            {
                // компактно — прячем всё содержимое, а не Root: Root включает/выключает сама панель
                if (caption != null) caption.gameObject.SetActive(layout.ShowSliderCaptions && !layout.Compact);
                if (trackLayout != null)
                {
                    trackLayout.preferredWidth = layout.SliderWidth;
                    trackLayout.gameObject.SetActive(!layout.Compact);
                }
                if (valueText != null) valueText.gameObject.SetActive(!layout.Compact);
            }
        }

        public static BarSlider Slider(Transform parent, Font font, string label,
                                       float min, float max, float value, Action<float> onChange)
        {
            var host = new GameObject("Slider");
            host.transform.SetParent(parent, false);
            var layout = host.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;
            host.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            host.AddComponent<LayoutElement>().preferredHeight = MapChromeMetrics.ControlHeight;

            var caption = Label(host.transform, font, label, TextSize, ThemeRole.SpineMuted);

            // Дорожка. Unity-шный Slider берёт на себя и клик по дорожке (ставит значение по доле
            // от ширины), и таскание ручки — своими руками это не переписываем.
            var trackGO = new GameObject("Track");
            trackGO.transform.SetParent(host.transform, false);
            var trackLE = trackGO.AddComponent<LayoutElement>();
            trackLE.preferredWidth = MapChromeLayout.SliderWide;
            trackLE.preferredHeight = MapChromeMetrics.ControlHeight;

            var slider = trackGO.AddComponent<UnityEngine.UI.Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = true;
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;

            var bg = new GameObject("Background");
            bg.transform.SetParent(trackGO.transform, false);
            var bgImg = SoftUi.Plate(bg, ThemeRole.SpineRaised, 2);
            StretchCentered(bg.GetComponent<RectTransform>(), 4f);

            var fillArea = new GameObject("FillArea");
            fillArea.transform.SetParent(trackGO.transform, false);
            StretchCentered(fillArea.AddComponent<RectTransform>(), 4f);
            var fill = new GameObject("Fill");
            fill.transform.SetParent(fillArea.transform, false);
            var fillImg = SoftUi.Plate(fill, ThemeRole.ToolActive, 2);
            var fillRect = fill.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.sizeDelta = Vector2.zero;

            var handleArea = new GameObject("HandleArea");
            handleArea.transform.SetParent(trackGO.transform, false);
            var handleAreaRect = handleArea.AddComponent<RectTransform>();
            handleAreaRect.anchorMin = Vector2.zero;
            handleAreaRect.anchorMax = Vector2.one;
            handleAreaRect.sizeDelta = Vector2.zero;
            var handle = new GameObject("Handle");
            handle.transform.SetParent(handleArea.transform, false);
            var handleImg = SoftUi.Plate(handle, ThemeRole.SpineText, 7);   // круглая ручка 14
            var handleRect = handle.GetComponent<RectTransform>();
            handleRect.sizeDelta = new Vector2(14f, 14f);

            slider.fillRect = fillRect;
            slider.handleRect = handleRect;
            slider.targetGraphic = handleImg;

            var valueText = Label(host.transform, font, "0", TextSize, ThemeRole.SpineText, TextAnchor.MiddleRight, true);
            valueText.GetComponent<LayoutElement>().preferredWidth = 26f;

            var handleObj = new BarSlider
            {
                Root = host,
                caption = caption,
                valueText = valueText,
                slider = slider,
                trackLayout = trackLE
            };

            slider.onValueChanged.AddListener(v =>
            {
                valueText.text = Mathf.RoundToInt(v).ToString();
                onChange?.Invoke(v);
            });
            slider.SetValueWithoutNotify(Mathf.Clamp(value, min, max));
            valueText.text = Mathf.RoundToInt(slider.value).ToString();
            return handleObj;
        }

        static void StretchCentered(RectTransform r, float height)
        {
            r.anchorMin = new Vector2(0f, 0.5f);
            r.anchorMax = new Vector2(1f, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = Vector2.zero;
            r.sizeDelta = new Vector2(0f, height);
        }

        // ── Кнопка действия ──────────────────────────────────────────────────────

        public static GameObject ActionButton(Transform parent, Font font, string label,
                                              BarActionKind kind, Action onClick)
        {
            var go = new GameObject($"Action_{label}");
            go.transform.SetParent(parent, false);
            var img = SoftUi.Plate(go, ThemeRole.SpineRaised, SoftMetrics.SegmentRadius);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => onClick?.Invoke());

            ThemeRole back, ink;
            switch (kind)
            {
                // Макет m15-Select: главное — accent, обычное — spine-raised, «Отменить всё» —
                // тихая кнопка (без заливки, текст spine-muted; наведение — spine-raised).
                case BarActionKind.Primary: back = ThemeRole.Accent; ink = ThemeRole.AccentInk; break;
                case BarActionKind.Danger: back = ThemeRole.SpineRaised; ink = ThemeRole.SpineMuted; break;
                default: back = ThemeRole.SpineRaised; ink = ThemeRole.SpineText; break;
            }
            var shade = SoftUi.Shade(go.GetComponent<RectTransform>(), SoftMetrics.SegmentRadius);
            var hover = go.AddComponent<SoftHover>();
            hover.Init(btn, img, back, kind == BarActionKind.Primary ? ThemeRole.AccentHover : back,
                       kind == BarActionKind.Danger ? null : shade);
            if (kind == BarActionKind.Danger) hover.SetNormalAlpha(0f);

            var text = Label(go.transform, font, label, TextSize, ink, TextAnchor.MiddleCenter, false, false);
            text.raycastTarget = false;
            var tr = text.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.sizeDelta = Vector2.zero;
            tr.anchoredPosition = Vector2.zero;

            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = text.preferredWidth + 24f;   // отступы 0 / 9
            le.preferredHeight = MapChromeMetrics.ControlHeight;
            return go;
        }

        // ── Всплывашки ───────────────────────────────────────────────────────────

        /// <summary>
        /// Держит открытую всплывашку. Одновременно открыта не больше одной: щелчок по другой
        /// кнопке закрывает прежнюю, повторный щелчок по той же — закрывает её.
        ///
        /// Всплывашка создаётся в канве СВОЕЙ панели последним ребёнком, а не в отдельной канве:
        /// оболочка обрезает карту рамкой вкладки, и каждую отдельную канву пришлось бы отдельно
        /// находить и вписывать в рамку (SurfaceRegistry.Rewire).
        /// </summary>
        public sealed class PopoverHost
        {
            readonly Transform canvasTransform;
            string openId;
            GameObject open;
            Action<bool> openMarker;

            public PopoverHost(Transform canvasTransform) => this.canvasTransform = canvasTransform;

            public bool IsOpen(string id) => openId == id && open != null;

            /// <param name="marker">Кому сообщить, что он раскрыт (кнопка красится золотом).</param>
            public void Toggle(string id, RectTransform anchor, float width,
                               Action<Transform> build, Action<bool> marker = null, bool alignRight = false)
            {
                bool wasOpen = IsOpen(id);
                CloseCurrent();
                if (wasOpen) return;

                var panel = BuildPanel(anchor, width, alignRight);
                build?.Invoke(panel.transform);
                open = panel;
                openId = id;
                openMarker = marker;
                marker?.Invoke(true);
            }

            public void CloseCurrent()
            {
                openMarker?.Invoke(false);
                openMarker = null;
                if (open != null) UnityEngine.Object.Destroy(open);
                open = null;
                openId = null;
            }

            GameObject BuildPanel(RectTransform anchor, float width, bool alignRight)
            {
                // Всплывашка ленты (макет m15): тёмная карточка spine со скруглением 14 и тенью, открывается
                // ВВЕРХ — лента внизу рамки.
                var go = new GameObject("Popover", typeof(RectTransform));
                go.transform.SetParent(canvasTransform, false);
                go.transform.SetAsLastSibling();
                const int blur = 18;
                var shadowImg = SoftUi.Layer(go.GetComponent<RectTransform>(), "Shadow",
                    SoftSprites.Shadow(14, blur), ThemeRole.ShadowFloat);
                shadowImg.rectTransform.offsetMin = new Vector2(-blur, -blur - 6f);
                shadowImg.rectTransform.offsetMax = new Vector2(blur, blur - 6f);
                SoftUi.Plate(go, ThemeRole.Spine, 14).raycastTarget = true;

                var layout = go.AddComponent<VerticalLayoutGroup>();
                layout.padding = new RectOffset(14, 14, 14, 14);
                layout.spacing = 8f;
                layout.childControlWidth = true;
                layout.childForceExpandWidth = true;
                layout.childControlHeight = true;
                layout.childForceExpandHeight = false;
                go.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                var rect = go.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(alignRight ? 1f : 0f, 0f);   // низ всплывашки — над кнопкой
                rect.sizeDelta = new Vector2(width, 0f);

                var corners = new Vector3[4];
                anchor.GetWorldCorners(corners);   // 0 нижний-левый, 1 верхний-левый, 2 верхний-правый
                float x = alignRight ? corners[2].x : corners[0].x;
                // Над лентой, а не над самой кнопкой: всплывашка не перекрывает ленту.
                float ribbonTop = corners[1].y + 8f;
                rect.position = new Vector3(x, ribbonTop + MapChromeMetrics.PopoverGap, corners[0].z);
                return go;
            }
        }

        // ── Ряд опций ────────────────────────────────────────────────────────────

        /// <summary>
        /// Корень ряда опций инструмента. Живёт в канве СВОЕЙ панели и каждый кадр прижимается
        /// к прорези в полосе опций.
        ///
        /// Почему не просто перевесить ряд под прорезь: MapToolbarUI переключает инструменты
        /// гашением объектов панелей (SetActive). Ребёнок чужой канвы гаснуть вместе со своей
        /// панелью перестал бы — и после первой же смены инструмента в полосе стояли бы опции
        /// двух инструментов разом.
        /// </summary>
        public sealed class OptionRowFollower : MonoBehaviour
        {
            public RectTransform slot;
            RectTransform self;
            readonly Vector3[] corners = new Vector3[4];

            void Awake() => self = GetComponent<RectTransform>();

            void LateUpdate()
            {
                // Прорезь ищем ЗДЕСЬ, а не один раз при создании. Порядок Awake двух объектов
                // сцены не определён: панель могла построиться раньше, чем MapToolbarUI создал
                // прорезь, и тогда единожды прочитанный null остался бы навсегда — ряд опций
                // лежал бы в левом нижнем углу нулевого размера, то есть полоса выглядела бы
                // пустой. Тот же поиск спасает и после перезагрузки домена, которая обнуляет
                // обычные поля, оставляя ссылки сцены живыми.
                if (slot == null)
                {
                    var toolbar = FindFirstObjectByType<MapToolbarUI>(FindObjectsInactive.Include);
                    slot = toolbar != null ? toolbar.OptionSlot : null;
                }
                if (slot == null || self == null) return;
                slot.GetWorldCorners(corners);
                float width = corners[2].x - corners[0].x;
                float height = corners[1].y - corners[0].y;
                if (width <= 0f || height <= 0f) return;
                self.position = corners[0];
                self.sizeDelta = new Vector2(width, height);
            }
        }

        /// <summary>Создать ряд опций в канве панели и привязать его к прорези полосы.</summary>
        public static GameObject OptionRow(Transform panelCanvas, RectTransform slot)
        {
            var go = new GameObject("OptionRow");
            go.transform.SetParent(panelCanvas, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = Vector2.zero;

            var layout = go.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;

            go.AddComponent<OptionRowFollower>().slot = slot;
            return go;
        }

        /// <summary>Распорка, отжимающая всё последующее к правому краю ряда (кнопки действий
        /// в макете прижаты к краю полосы).</summary>
        public static GameObject Spacer(Transform parent)
        {
            var go = new GameObject("Spacer");
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var le = go.AddComponent<LayoutElement>();
            le.flexibleWidth = 1f;
            le.preferredHeight = 1f;
            return go;
        }

        // ── Подсказка при наведении ──────────────────────────────────────────────

        /// <summary>Повесить на объект показ и скрытие подсказки. EventTrigger, а не наследник
        /// Button: подсказка нужна и у некнопок, и добавляется поверх любой уже висящей логики.</summary>
        public static void OnHover(GameObject go, Action onEnter, Action onExit)
        {
            var trigger = go.GetComponent<EventTrigger>();
            if (trigger == null) trigger = go.AddComponent<EventTrigger>();

            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => onEnter?.Invoke());
            trigger.triggers.Add(enter);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => onExit?.Invoke());
            trigger.triggers.Add(exit);
        }
    }
}
