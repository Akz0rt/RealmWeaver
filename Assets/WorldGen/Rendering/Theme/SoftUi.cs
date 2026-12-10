using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace WorldGen.Rendering.Theme
{
    /// <summary>Роль кнопки. Ghost дописана в конец (10.12.2026): тихая кнопка «← Назад», «↺ Начать заново».</summary>
    public enum SoftButtonKind { Primary, Normal, Danger, Ghost }

    /// <summary>Состояние чипа-переключателя (навык, язык, черта).</summary>
    public enum SoftChipState { Normal, Selected, Owned, Disabled }

    /// <summary>
    /// Набор деталей SoftUi. Через него и только через него экраны строят кнопки, поля, переключатели
    /// и карточки: вид живёт в одном месте. С 10.12.2026 — по дизайн-системе передачи «C · Гримуар»
    /// (design_handoff_realmweaver/design-system/components): каждая деталь умеет все состояния
    /// превью.
    ///
    /// Правила, которые держит каждая деталь:
    ///   • цвет — только ролью темы (ThemeService.Tag), ни одного числа; исключение — чёрная
    ///     полупрозрачная «тень нажатия» (6 % / 12 %), она одинакова во всех темах, как и в макете;
    ///   • рамок нет — блоки отделены оттенком фона и нижней кромкой (ShadowRest); кромка-обводка
    ///     только там, где её рисует макет: поле, галка, недоступная карточка, «уже есть»;
    ///   • акцент — одна главная кнопка, галка, фокус; выбранное — ТЁМНАЯ заливка Selected, и текст
    ///     на ней только OnSelected (Txt на Selected в Гримуаре — тёмное на тёмном, 1:1);
    ///   • наведение — тень нажатия или смена РОЛИ заливки, но не тинт.
    ///
    /// Имена исторические: SoftUi.Chip — неактивная метка («советуем», «Выбрано 2 / 4»), в макете
    /// это Pill; SoftUi.Pill — переключатель, в макете это Chip. Вид — по смыслу, не по имени.
    /// </summary>
    public static class SoftUi
    {
        public static Font Font => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        const float HoverShade = 0.06f, PressShade = 0.12f;

        // ── Каркас ───────────────────────────────────────────────────────────────────────────

        /// <summary>Карточка: заливка (по умолчанию surface), скругление 14, отступ 20, шаг 12, нижняя
        /// кромка. Ширину задаёт родитель; высота — по содержимому.</summary>
        public static RectTransform Card(Transform parent, ThemeRole fill = ThemeRole.Panel)
        {
            var rt = Node("Card", parent);
            Plate(rt.gameObject, fill, SoftMetrics.CardRadius);
            Edge(rt, SoftMetrics.CardRadius);
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            int p = SoftMetrics.CardPadding;
            v.padding = new RectOffset(p, p, p, p);
            v.spacing = SoftMetrics.FieldGap;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            return rt;
        }

        /// <summary>Нижняя кромка в пиксель под плашкой радиуса radius (shadow-rest). Лежит ВНЕ
        /// заливки, поэтому может быть ребёнком поверх неё и не мешает содержимому.</summary>
        public static Image Edge(RectTransform host, int radius)
        {
            var img = Layer(host, "Edge", SoftSprites.BottomEdge(radius), ThemeRole.ShadowRest);
            img.rectTransform.offsetMin = new Vector2(0f, -1f);
            return img;
        }

        // ── Текст ────────────────────────────────────────────────────────────────────────────

        /// <summary>Подпись поля: кегль 15, приглушённая, без капса (в макете — капитель шрифта темы).</summary>
        public static Text FieldLabel(Transform parent, string text) =>
            Label(parent, text, SoftMetrics.LabelSize, ThemeRole.Mut);

        public static Text Title(Transform parent, string text, int size) =>
            Label(parent, text, size, ThemeRole.Txt, bold: true);

        /// <summary>Абзац: Mut, перенос, высота по содержимому (её считает раскладка родителя).</summary>
        public static Text Paragraph(Transform parent, string text) =>
            Label(parent, text, SoftMetrics.SmallSize, ThemeRole.Mut, bold: false);

        /// <summary>Подпись любой роли — основа остальных. Перенос включён, переполнение по высоте
        /// разрешено: русский текст длиннее, и обрезать его молча нельзя.</summary>
        public static Text Label(Transform parent, string text, int size, ThemeRole role, bool bold = false,
                                 TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var rt = Node("Label", parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.fontSize = size;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.text = text;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            ThemeService.Tag(t, role);
            return t;
        }

        /// <summary>Подпись основным цветом (Txt). Перегрузка для частых простых подписей.</summary>
        public static Text Label(Transform parent, string text, int size, TextAnchor anchor = TextAnchor.MiddleLeft) =>
            Label(parent, text, size, ThemeRole.Txt, bold: false, anchor: anchor);

        /// <summary>LayoutElement объекта — существующий или новый. Детали набора уже несут свой
        /// LayoutElement; второй, добавленный вызывающим, спорил бы с первым молча.</summary>
        public static LayoutElement LayoutOf(GameObject go)
        {
            var le = go.GetComponent<LayoutElement>();
            return le != null ? le : go.AddComponent<LayoutElement>();
        }

        /// <summary>Перекрасить подпись кнопки набора. На заливке Selected — только OnSelected.
        /// Переживает смену темы и выключение/включение кнопки.</summary>
        public static void SetInk(Button button, ThemeRole role)
        {
            var state = button != null ? button.GetComponent<SoftButtonState>() : null;
            if (state != null) state.SetInk(role);
        }

        /// <summary>Сменить заливку кнопки набора (например, выбранный вариант — Selected).</summary>
        public static void SetFill(Button button, ThemeRole role)
        {
            var state = button != null ? button.GetComponent<SoftButtonState>() : null;
            if (state != null) state.SetFill(role);
        }

        // ── Кнопки ───────────────────────────────────────────────────────────────────────────

        /// <summary>Обычная кнопка, сразу включённая или выключенная.</summary>
        public static Button Button(Transform parent, string label, Action onClick, bool enabled)
        {
            var b = Button(parent, label, onClick);
            if (!enabled) SetEnabled(b, false);
            return b;
        }

        /// <summary>Кнопка высотой 34, скругление 10, подпись жирная 14. Роли: главная (accent, одна на
        /// экран), обычная (surface-2), опасная (danger), тихая (без заливки, Mut). Наведение — тень
        /// 6 %, нажатие — 12 %, у главной наведение — accent-hover. Ширина — по подписи; если родитель
        /// зажал ширину, подпись ужимается до 11, а не обрезается молча.</summary>
        public static Button Button(Transform parent, string label, Action onClick,
                                    SoftButtonKind kind = SoftButtonKind.Normal)
        {
            var rt = Node("Button_" + label, parent);
            var img = Plate(rt.gameObject, FillOf(kind), SoftMetrics.ControlRadius);
            var shade = Shade(rt, SoftMetrics.ControlRadius);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            int px = kind == SoftButtonKind.Ghost ? 6 : SoftMetrics.ButtonPaddingX;
            h.padding = new RectOffset(px, px, 0, 0);
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = SoftMetrics.ControlHeight;
            le.preferredHeight = SoftMetrics.ControlHeight;
            // ЯВНЫЕ нули: внутренняя раскладка кнопки тянет детей (childForceExpand), а такая раскладка
            // сама сообщает родителю «гибкость 1» — и кнопка без этих строк молча расползалась на всю
            // высоту и ширину шапки (тур скриншотов, 10.12.2026). Кому нужна ширина — ставит сам.
            le.flexibleWidth = 0f;
            le.flexibleHeight = 0f;

            var text = Label(rt, label, SoftMetrics.ControlTextSize, InkOf(kind), bold: true,
                anchor: TextAnchor.MiddleCenter);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = SoftMetrics.MinFitSize;
            text.resizeTextMaxSize = SoftMetrics.ControlTextSize;

            var state = rt.gameObject.AddComponent<SoftButtonState>();
            state.Init(btn, img, shade, text, kind);
            return btn;
        }

        /// <summary>Крупная кнопка (42, отступы 22, скругление 12, кегль 15) — только «Далее» внизу мастера.</summary>
        public static Button MakeLarge(Button button)
        {
            if (button == null) return null;
            const int r = 12;
            var le = LayoutOf(button.gameObject);
            le.minHeight = le.preferredHeight = SoftMetrics.ControlHeightLarge;
            var h = button.GetComponent<HorizontalLayoutGroup>();
            if (h != null) h.padding = new RectOffset(SoftMetrics.ButtonPaddingXLarge, SoftMetrics.ButtonPaddingXLarge, 0, 0);
            var img = button.GetComponent<Image>();
            if (img != null) img.sprite = SoftSprites.Rounded(r);
            var shade = button.transform.Find("Shade");
            if (shade != null) shade.GetComponent<Image>().sprite = SoftSprites.Rounded(r);
            var text = button.GetComponentInChildren<Text>();
            if (text != null) text.fontSize = text.resizeTextMaxSize = 15;
            return button;
        }

        /// <summary>Включить/выключить деталь набора: кнопку (Panel2 + Disabled, у тихой — без
        /// заливки) или чип (бледный, с кромкой).</summary>
        public static void SetEnabled(Button button, bool enabled)
        {
            if (button == null) return;
            var state = button.GetComponent<SoftButtonState>();
            if (state != null) { state.SetEnabled(enabled); return; }
            var chip = button.GetComponent<SoftChip>();
            if (chip != null) { chip.SetEnabled(enabled); return; }
            button.interactable = enabled;
        }

        /// <summary>Строка списка: название слева, приглушённая метка справа (тип, дата, путь), вся
        /// строка — кнопка. Прозрачная; наведение — surface-2; выбрана — Selected + OnSelected.</summary>
        public static Button ListRow(Transform parent, string title, string subtitle, Action onClick, bool selected = false)
        {
            var rt = Node("Row_" + title, parent);
            var img = Plate(rt.gameObject, selected ? ThemeRole.Selected : ThemeRole.Panel2, SoftMetrics.SegmentRadius);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            if (!selected)
            {
                var hover = rt.gameObject.AddComponent<SoftHover>();
                hover.Init(btn, img, ThemeRole.Panel2, ThemeRole.Panel2);
                hover.SetNormalAlpha(0f);
            }

            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(10, 10, 6, 6);
            h.spacing = 8f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;
            LayoutOf(rt.gameObject).minHeight = 32f;

            var t = Label(rt, title, SoftMetrics.BodySize, selected ? ThemeRole.OnSelected : ThemeRole.Txt, bold: selected);
            var tle = LayoutOf(t.gameObject);
            tle.flexibleWidth = 1f;
            tle.minWidth = 120f;
            if (!string.IsNullOrEmpty(subtitle))
            {
                var m = Label(rt, subtitle, SoftMetrics.SmallSize, selected ? ThemeRole.OnSelected : ThemeRole.Mut,
                              anchor: TextAnchor.MiddleRight);
                if (selected) ThemeService.Tag(m, ThemeRole.OnSelected, 0.8f);
                LayoutOf(m.gameObject).flexibleWidth = 1f;
            }
            return btn;
        }

        // ── Ввод ─────────────────────────────────────────────────────────────────────────────

        /// <summary>Поле ввода: surface, кромка line в пиксель, в фокусе — кромка accent в 2 px. Образец
        /// внутри курсивом, Mut. Каретка, выделение и кромка фокуса перекрашиваются при смене темы.</summary>
        public static InputField Field(Transform parent, string text, bool multiline = false, string placeholder = null)
        {
            var rt = Node("Field", parent);
            var img = Plate(rt.gameObject, ThemeRole.Panel, SoftMetrics.ControlRadius);
            var ring = Layer(rt, "Ring", SoftSprites.Ring(SoftMetrics.ControlRadius, 1f), ThemeRole.Border);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = SoftMetrics.ControlHeight;
            le.preferredHeight = multiline ? SoftMetrics.ControlHeight * 3f : SoftMetrics.ControlHeight;
            le.flexibleWidth = 1f;

            var textRt = Node("Text", rt);
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(12f, 6f);
            textRt.offsetMax = new Vector2(-12f, -6f);
            var t = textRt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.fontSize = SoftMetrics.BodySize;
            t.alignment = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = multiline ? VerticalWrapMode.Overflow : VerticalWrapMode.Truncate;
            t.supportRichText = false;
            ThemeService.Tag(t, ThemeRole.Txt);

            var field = rt.gameObject.AddComponent<InputField>();
            field.targetGraphic = img;
            field.transition = Selectable.Transition.None;
            field.textComponent = t;
            field.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
            field.text = text ?? "";
            if (!string.IsNullOrEmpty(placeholder))
            {
                // Образец в пустом поле — та же раскладка, что у текста; InputField сам прячет его при вводе.
                var phRt = Node("Placeholder", rt);
                phRt.anchorMin = textRt.anchorMin; phRt.anchorMax = textRt.anchorMax;
                phRt.offsetMin = textRt.offsetMin; phRt.offsetMax = textRt.offsetMax;
                var ph = phRt.gameObject.AddComponent<Text>();
                ph.font = Font;
                ph.fontSize = SoftMetrics.BodySize;
                ph.fontStyle = FontStyle.Italic;
                ph.alignment = t.alignment;
                ph.horizontalOverflow = HorizontalWrapMode.Wrap;
                ph.verticalOverflow = t.verticalOverflow;
                ph.raycastTarget = false;
                ph.text = placeholder;
                ThemeService.Tag(ph, ThemeRole.Mut);
                field.placeholder = ph;
            }
            rt.gameObject.AddComponent<SoftFieldColors>().Init(field, ring);
            return field;
        }

        /// <summary>Переключатель-сегменты (2–5). Светлый: дорожка surface-2, выбранный — surface,
        /// жирный, с нижней кромкой. Тёмный (лента карты): дорожка spine-sunken, выбранный — tool-active.
        /// onPick зовётся только при смене выбора пользователем.</summary>
        public static SoftSegments Segments(Transform parent, string[] labels, int selected, Action<int> onPick,
                                            bool dark = false)
        {
            var rt = Node("Segments", parent);
            Plate(rt.gameObject, dark ? ThemeRole.SpineSunken : ThemeRole.Panel2, SoftMetrics.ControlRadius);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            int inset = SoftMetrics.SegmentTrackInset;
            h.padding = new RectOffset(inset, inset, inset, inset);
            h.spacing = 0f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = le.preferredHeight = SoftMetrics.SegmentHeight + 2 * inset;
            le.flexibleHeight = 0f;   // см. Button: иначе сегменты растут по высоте родителя

            var seg = rt.gameObject.AddComponent<SoftSegments>();
            seg.Build(rt, labels, selected, onPick, dark);
            return seg;
        }

        /// <summary>Галка с подписью. Квадрат 18, скругление 5. Выкл.: surface-2 с кромкой Mut в 1,5 px;
        /// вкл.: accent с нарисованной галочкой on-accent.</summary>
        public static Toggle Check(Transform parent, string label, bool on, Action<bool> onChange)
        {
            var rt = Node("Check_" + label, parent);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 8f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;
            rt.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            var box = Node("Box", rt);
            var boxImg = Plate(box.gameObject, ThemeRole.Panel2, SoftMetrics.CheckRadius);
            var boxLe = box.gameObject.AddComponent<LayoutElement>();
            boxLe.minWidth = boxLe.preferredWidth = 18f;
            boxLe.minHeight = boxLe.preferredHeight = 18f;
            var ring = Layer(box, "Ring", SoftSprites.Ring(SoftMetrics.CheckRadius, 1.5f), ThemeRole.Mut);
            var tick = Tick(box, ThemeRole.AccentInk, 1f);
            tick.anchorMin = tick.anchorMax = new Vector2(0.5f, 0.5f);
            tick.anchoredPosition = Vector2.zero;
            tick.GetComponent<LayoutElement>().ignoreLayout = true;

            var text = Label(rt, label, SoftMetrics.BodySize, ThemeRole.Txt);
            text.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            var toggle = rt.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = boxImg;
            toggle.graphic = null;   // вид ведёт SoftCheck: галочка — две плашки, а не один Graphic
            toggle.transition = Selectable.Transition.None;
            toggle.isOn = on;
            if (onChange != null) toggle.onValueChanged.AddListener(v => onChange(v));
            rt.gameObject.AddComponent<SoftCheck>().Init(toggle, boxImg, ring.gameObject, tick.gameObject);
            return toggle;
        }

        /// <summary>Счётчик «− N +» на одной плашке surface-2. onDelta получает −1 или +1; число ставит
        /// вызывающий через SetValue — правило бюджета живёт у него. У края диапазона кнопка гаснет
        /// (SetLimits).</summary>
        public static SoftStepper Stepper(Transform parent, int value, Action<int> onDelta)
        {
            var rt = Node("Stepper", parent);
            Plate(rt.gameObject, ThemeRole.Panel2, SoftMetrics.ControlRadius);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 0f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = 0f;

            var (dec, decText) = StepperButton(rt, "−", () => onDelta?.Invoke(-1));
            var valueText = Label(rt, value.ToString(), SoftMetrics.BodySize, ThemeRole.Txt, bold: true,
                anchor: TextAnchor.MiddleCenter);
            var vle = valueText.gameObject.AddComponent<LayoutElement>();
            vle.minWidth = vle.preferredWidth = 36f;
            var (inc, incText) = StepperButton(rt, "+", () => onDelta?.Invoke(+1));

            var stepper = rt.gameObject.AddComponent<SoftStepper>();
            stepper.Init(dec, inc, decText, incText, valueText);
            return stepper;
        }

        static (Button, Text) StepperButton(RectTransform parent, string glyph, Action onClick)
        {
            var rt = Node("Step_" + glyph, parent);
            var img = Plate(rt.gameObject, ThemeRole.Panel2, SoftMetrics.ControlRadius);
            var shade = Shade(rt, SoftMetrics.ControlRadius);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => onClick());
            var hover = rt.gameObject.AddComponent<SoftHover>();
            hover.Init(btn, img, ThemeRole.Panel2, null, shade);
            hover.SetNormalAlpha(0f);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = 32f;
            le.minHeight = le.preferredHeight = 32f;
            var t = Label(rt, glyph, 16, ThemeRole.Txt, anchor: TextAnchor.MiddleCenter);
            Stretch(t.rectTransform);
            return (btn, t);
        }

        // ── Выбор (мастер персонажа) ───────────────────────────────────────────────────────

        /// <summary>Карточка выбора: класс, вид, предыстория, готовый герой. Заголовок 19, подпись 13 Mut,
        /// справа от заголовка — необязательная пилюля (badge). band — цветная полоса сверху (только у
        /// классов: GroupFighter / GroupRogue / GroupCaster / GroupOther).
        /// Состояния: наведение — кромка line в 2 px снаружи; выбрана — Selected + OnSelected и золотая
        /// галочка SelectedMark; недоступна — фон ground, кромка line, текст Disabled (объяснение
        /// «почему» — в подписи). struck — вариант, который дал бы дубль: подпись Disabled с припиской
        /// «пропадёт впустую». Ширину задаёт вызывающий.</summary>
        public static Button ChoiceCard(Transform parent, string title, string subline, bool selected,
                                        Action onClick, string badge = null, bool struck = false,
                                        ThemeRole? band = null, bool disabled = false)
        {
            int r = SoftMetrics.ChoiceRadius;
            var rt = Node("Card_" + title, parent);
            var fill = disabled ? ThemeRole.Bg : selected ? ThemeRole.Selected : ThemeRole.Panel;
            var img = Plate(rt.gameObject, fill, r);
            if (!disabled) Edge(rt, r);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            btn.interactable = !disabled;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            if (band.HasValue)
            {
                var b = Layer(rt, "Band", SoftSprites.BandTop(r, SoftMetrics.BandHeight), disabled ? ThemeRole.Border : band.Value);
                var brt = b.rectTransform;
                brt.anchorMin = new Vector2(0f, 1f);
                brt.anchorMax = Vector2.one;
                brt.pivot = new Vector2(0.5f, 1f);
                brt.offsetMin = new Vector2(0f, -SoftMetrics.BandHeight);
                brt.offsetMax = Vector2.zero;
            }
            if (disabled) Layer(rt, "Ring", SoftSprites.Ring(r, 1f), ThemeRole.Border);
            else if (!selected)
            {
                var ring = Layer(rt, "HoverRing", SoftSprites.Ring(r + 2, 2f), ThemeRole.Border);
                ring.rectTransform.offsetMin = new Vector2(-2f, -2f);
                ring.rectTransform.offsetMax = new Vector2(2f, 2f);
                ring.enabled = false;
                rt.gameObject.AddComponent<SoftHover>().Init(btn, img, fill, null, null, ring);
            }

            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(12, 12, band.HasValue ? 10 + SoftMetrics.BandHeight : 10, 12);
            v.spacing = 3f;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = (string.IsNullOrEmpty(subline) ? 46f : 66f) + (band.HasValue ? SoftMetrics.BandHeight : 0f);

            var head = Node("Head", rt);
            var h = head.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.spacing = 8f;
            var titleRole = disabled ? ThemeRole.Disabled : selected ? ThemeRole.OnSelected : ThemeRole.Txt;
            var t = Label(head, title, SoftMetrics.TitleS, titleRole, bold: true);
            LayoutOf(t.gameObject).flexibleWidth = 1f;
            if (!string.IsNullOrEmpty(badge)) Chip(head, badge);
            if (selected && !disabled)
            {
                var tick = Tick(head, ThemeRole.SelectedMark, 1.2f);
                var tle = tick.GetComponent<LayoutElement>();
                tle.minWidth = tle.preferredWidth = 16f;
            }

            if (!string.IsNullOrEmpty(subline))
            {
                var sub = Label(rt, struck ? subline + " · пропадёт впустую" : subline, SoftMetrics.SmallSize,
                                disabled || struck ? ThemeRole.Disabled : ThemeRole.Mut);
                if (selected && !disabled && !struck) ThemeService.Tag(sub, ThemeRole.OnSelected, 0.8f);
            }
            return btn;
        }

        /// <summary>Неактивная метка (в макете — Pill): «советуем», «с ДМ», «Выбрано 2 / 4». Высота 20,
        /// края полукругом, accent-soft с текстом accent-soft-text, кегль 12. На неё не нажимают.</summary>
        public static RectTransform Chip(Transform parent, string text, ThemeRole fill = ThemeRole.AccentSoft,
                                         ThemeRole ink = ThemeRole.AccentSoftText)
        {
            int r = Mathf.RoundToInt(SoftMetrics.PillHeight / 2f);
            var rt = Node("Chip_" + text, parent);
            Plate(rt.gameObject, fill, r);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(8, 8, 0, 0);
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = true;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = 0f;
            le.flexibleHeight = 0f;   // см. Button
            le.minHeight = le.preferredHeight = SoftMetrics.PillHeight;
            Label(rt, text, SoftMetrics.CaptionSize, ink, anchor: TextAnchor.MiddleCenter)
                .horizontalOverflow = HorizontalWrapMode.Overflow;
            return rt;
        }

        /// <summary>Плашка с полным текстом («Уже получено на прошлых шагах»): surface, скругление 16,
        /// надпись в акценте, перечень строкой (в uGUI нет раскладки «потоком»).</summary>
        public static RectTransform InfoPlate(Transform parent, string title, IEnumerable<string> items)
        {
            var rt = PlateFrame(parent);
            Label(rt, title, SoftMetrics.LabelSize, ThemeRole.Accent);
            Label(rt, string.Join("   ·   ", items), SoftMetrics.BodySize, ThemeRole.Txt);
            return rt;
        }

        /// <summary>Плашка «Выбрано»: надпись в акценте (kicker), имя крупно (28), сетка «название —
        /// значение» (92 + остальное). Ширину (300) задаёт вызывающий.</summary>
        public static RectTransform InfoPlate(Transform parent, string kicker, string name,
                                              IEnumerable<(string label, string value)> rows)
        {
            var rt = PlateFrame(parent);
            if (!string.IsNullOrEmpty(kicker)) Label(rt, kicker, SoftMetrics.LabelSize, ThemeRole.Accent);
            if (!string.IsNullOrEmpty(name)) Label(rt, name, SoftMetrics.TitleL, ThemeRole.Txt, bold: true);
            if (rows == null) return rt;
            var grid = Node("Grid", rt);
            var gv = grid.gameObject.AddComponent<VerticalLayoutGroup>();
            gv.spacing = 7f;
            gv.childControlWidth = true; gv.childControlHeight = true;
            gv.childForceExpandWidth = true; gv.childForceExpandHeight = false;
            foreach (var (label, value) in rows)
            {
                var row = Node("Row_" + label, grid);
                var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                h.spacing = 8f;
                h.childAlignment = TextAnchor.UpperLeft;
                h.childControlWidth = true; h.childControlHeight = true;
                h.childForceExpandWidth = false; h.childForceExpandHeight = false;
                var l = Label(row, label, SoftMetrics.SmallSize, ThemeRole.Mut, anchor: TextAnchor.UpperLeft);
                var lle = LayoutOf(l.gameObject);
                lle.minWidth = lle.preferredWidth = 92f;
                var v = Label(row, value, SoftMetrics.BodySize, ThemeRole.Txt, anchor: TextAnchor.UpperLeft);
                LayoutOf(v.gameObject).flexibleWidth = 1f;
            }
            return rt;
        }

        static RectTransform PlateFrame(Transform parent)
        {
            var rt = Node("Info", parent);
            Plate(rt.gameObject, ThemeRole.Panel, SoftMetrics.PanelRadius);
            Edge(rt, SoftMetrics.PanelRadius);
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(20, 20, 18, 18);
            v.spacing = 10f;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            return rt;
        }

        /// <summary>Переключатель (в макете — Chip): навык, язык, черта, характеристика.</summary>
        public static Button Pill(Transform parent, string label, bool selected, Action onClick) =>
            Pill(parent, label, selected ? SoftChipState.Selected : SoftChipState.Normal, onClick);

        /// <summary>Переключатель высотой 30, края полукругом. Обычный — surface-2; выбран — Selected,
        /// галочка и жирный OnSelected; «уже есть» — прозрачный с кромкой, Mut, зачёркнут (в подсказке
        /// скажи, откуда); недоступен — прозрачный с кромкой, Disabled. Два последних не нажимаются.</summary>
        public static Button Pill(Transform parent, string label, SoftChipState state, Action onClick)
        {
            int r = Mathf.RoundToInt(SoftMetrics.ChipHeight / 2f);
            var rt = Node("Pill_" + label, parent);
            var img = Plate(rt.gameObject, ThemeRole.Panel2, r);
            var shade = Shade(rt, r);
            var ring = Layer(rt, "Ring", SoftSprites.Ring(r, 1f), ThemeRole.Border);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(12, 12, 0, 0);
            h.spacing = 6f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = le.preferredHeight = SoftMetrics.ChipHeight;

            var tick = Tick(rt, ThemeRole.OnSelected, 1f);
            var tle = tick.GetComponent<LayoutElement>();
            tle.minWidth = tle.preferredWidth = 12f;
            var text = Label(rt, label, SoftMetrics.BodySize, ThemeRole.Txt, anchor: TextAnchor.MiddleCenter);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            var strike = Layer((RectTransform)text.transform, "Strike", null, ThemeRole.Mut);
            var srt = strike.rectTransform;
            srt.anchorMin = new Vector2(0f, 0.5f);
            srt.anchorMax = new Vector2(1f, 0.5f);
            srt.offsetMin = new Vector2(0f, -0.5f);
            srt.offsetMax = new Vector2(0f, 0.5f);

            var chip = rt.gameObject.AddComponent<SoftChip>();
            chip.Init(btn, img, shade, ring.gameObject, tick.gameObject, text, strike.gameObject, state);
            return btn;
        }

        /// <summary>Подсказка при наведении (через 0,35 с): тёмная плашка цвета столбца. Пустой текст —
        /// ничего не вешается. Повторный вызов на том же объекте заменяет текст.</summary>
        public static void Hint(Component target, string text) => Hint(target, null, text);

        /// <summary>Подсказка с заголовком (spine-heading) над текстом.</summary>
        public static void Hint(Component target, string title, string text)
        {
            if (target == null || string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(title)) return;
            var tip = target.GetComponent<SoftTooltip>();
            if (tip == null) tip = target.gameObject.AddComponent<SoftTooltip>();
            tip.Title = title;
            tip.Text = text;
        }

        /// <summary>Нарисованная галочка (в LegacyRuntime знака ✓ может не быть): уголок 9×5 с
        /// толщиной 2, повёрнутый на 45°, как в макете. scale — размер относительно 18-px галки.</summary>
        public static RectTransform Tick(Transform parent, ThemeRole role, float scale)
        {
            var holder = Node("Tick", parent);
            var le = holder.gameObject.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = 14f * scale;
            le.minHeight = le.preferredHeight = 14f * scale;
            holder.sizeDelta = new Vector2(14f * scale, 14f * scale);
            var glyph = Node("Glyph", holder);
            glyph.anchorMin = glyph.anchorMax = new Vector2(0.5f, 0.5f);
            glyph.sizeDelta = new Vector2(9f * scale, 5f * scale);
            glyph.anchoredPosition = new Vector2(0f, 1f * scale);
            glyph.localEulerAngles = new Vector3(0f, 0f, 45f);
            float th = 2f * scale;
            var left = Node("Left", glyph);
            left.anchorMin = Vector2.zero; left.anchorMax = new Vector2(0f, 1f);
            left.pivot = new Vector2(0f, 0.5f);
            left.sizeDelta = new Vector2(th, 0f);
            var bottom = Node("Bottom", glyph);
            bottom.anchorMin = Vector2.zero; bottom.anchorMax = new Vector2(1f, 0f);
            bottom.pivot = new Vector2(0.5f, 0f);
            bottom.sizeDelta = new Vector2(0f, th);
            foreach (var bar in new[] { left, bottom })
            {
                var img = bar.gameObject.AddComponent<Image>();
                img.raycastTarget = false;
                ThemeService.Tag(img, role);
            }
            return holder;
        }

        // ── Внутреннее ───────────────────────────────────────────────────────────────────────

        internal static RectTransform Node(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        internal static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        /// <summary>Слой поверх хозяина на весь его прямоугольник, вне раскладки, лучей не ловит:
        /// кромка, тень нажатия, полоса группы. sprite null — сплошная заливка.</summary>
        internal static Image Layer(RectTransform host, string name, Sprite sprite, ThemeRole role)
        {
            var rt = Node(name, host);
            Stretch(rt);
            rt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var img = rt.gameObject.AddComponent<Image>();
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1f;
            }
            img.raycastTarget = false;
            ThemeService.Tag(img, role);
            return img;
        }

        /// <summary>Тень нажатия: чёрная плашка, прозрачная в покое (её прозрачность ведёт SoftHover).</summary>
        internal static Image Shade(RectTransform host, int radius)
        {
            var rt = Node("Shade", host);
            Stretch(rt);
            rt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = SoftSprites.Rounded(radius);
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f;
            img.raycastTarget = false;
            img.color = new Color(0f, 0f, 0f, 0f);
            return img;
        }

        internal static void SetShade(Image shade, float alpha)
        {
            if (shade != null) shade.color = new Color(0f, 0f, 0f, alpha);
        }

        internal static float HoverAlpha => HoverShade;
        internal static float PressAlpha => PressShade;

        /// <summary>Скруглённая заливка заданной роли на объекте.</summary>
        public static Image Plate(GameObject go, ThemeRole role, int radius)
        {
            var img = go.GetComponent<Image>();
            if (img == null) img = go.AddComponent<Image>();
            img.sprite = SoftSprites.Rounded(radius);
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f;
            ThemeService.Tag(img, role);
            return img;
        }

        internal static ThemeRole FillOf(SoftButtonKind kind) =>
            kind == SoftButtonKind.Primary ? ThemeRole.Accent
            : kind == SoftButtonKind.Danger ? ThemeRole.Danger
            : ThemeRole.Panel2;

        internal static ThemeRole InkOf(SoftButtonKind kind) =>
            kind == SoftButtonKind.Primary ? ThemeRole.AccentInk
            : kind == SoftButtonKind.Danger ? ThemeRole.DangerInk
            : kind == SoftButtonKind.Ghost ? ThemeRole.Mut
            : ThemeRole.Txt;
    }

    /// <summary>Всплывающая подсказка: плашка цвета столбца (spine), заголовок spine-heading, текст
    /// spine-text, до 280 шириной, с мягкой тенью. Живёт в корневом холсте поверх всего (свой Canvas
    /// с overrideSorting), лучей не ловит — иначе курсор «уходил» бы с цели на неё и она мигала.
    /// Появляется через 0,35 с, держится у точки входа курсора и не вылезает за край экрана.</summary>
    public class SoftTooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public string Title;
        public string Text;
        const float PadX = 12f, PadY = 10f, Blur = 14f;

        float enterTime = -1f;
        Vector2 enterPos;
        Camera enterCam;
        GameObject panel;

        public void OnPointerEnter(PointerEventData e)
        {
            enterTime = Time.unscaledTime;
            enterPos = e.position;
            enterCam = e.enterEventCamera;
        }

        public void OnPointerExit(PointerEventData e) => Hide();
        void OnDisable() => Hide();
        void OnDestroy() => Hide();

        void Update()
        {
            if (enterTime < 0f || panel != null) return;
            if (Time.unscaledTime - enterTime >= SoftMetrics.TooltipDelay) Show();
        }

        void Hide()
        {
            enterTime = -1f;
            if (panel != null) Destroy(panel);
            panel = null;
        }

        Text MakeText(RectTransform parent, string s, int size, ThemeRole role, bool bold)
        {
            var rt = SoftUi.Node("Text", parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = SoftUi.Font;
            t.fontSize = size;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.text = s;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            ThemeService.Tag(t, role);
            return t;
        }

        static float HeightOf(Text t, float width)
        {
            var settings = t.GetGenerationSettings(new Vector2(width, 0f));
            return t.cachedTextGeneratorForLayout.GetPreferredHeight(t.text, settings) / t.pixelsPerUnit;
        }

        void Show()
        {
            var own = GetComponentInParent<Canvas>();
            bool hasTitle = !string.IsNullOrWhiteSpace(Title), hasText = !string.IsNullOrWhiteSpace(Text);
            if (own == null || !hasTitle && !hasText) { enterTime = -1f; return; }
            var root = own.rootCanvas;
            var rootRt = (RectTransform)root.transform;

            panel = new GameObject("Tooltip", typeof(RectTransform));
            var rt = (RectTransform)panel.transform;
            rt.SetParent(rootRt, false);
            var c = panel.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = 32000;

            var shadow = SoftUi.Layer(rt, "Shadow", SoftSprites.Shadow(SoftMetrics.ControlRadius, (int)Blur), ThemeRole.ShadowFloat);
            shadow.rectTransform.offsetMin = new Vector2(-Blur, -Blur - 6f);
            shadow.rectTransform.offsetMax = new Vector2(Blur, Blur - 6f);
            var plate = SoftUi.Layer(rt, "Plate", SoftSprites.Rounded(SoftMetrics.ControlRadius), ThemeRole.Spine);

            var title = hasTitle ? MakeText((RectTransform)plate.transform, Title, 15, ThemeRole.SpineHeading, true) : null;
            var body = hasText ? MakeText((RectTransform)plate.transform, Text, SoftMetrics.SmallSize, ThemeRole.SpineText, false) : null;

            // Ширина — по тексту, но не шире 280 с полями; высота — по переносу на этой ширине.
            float maxInner = SoftMetrics.TooltipMaxWidth - 2 * PadX;
            float width = Mathf.Min(maxInner, Mathf.Max(title != null ? title.preferredWidth : 0f,
                                                        body != null ? body.preferredWidth : 0f) + 2f);
            float y = PadY;
            if (title != null)
            {
                float th = HeightOf(title, width);
                title.rectTransform.sizeDelta = new Vector2(width, th);
                title.rectTransform.anchoredPosition = new Vector2(PadX, -y);
                y += th + 2f;
            }
            if (body != null)
            {
                float bh = HeightOf(body, width);
                body.rectTransform.sizeDelta = new Vector2(width, bh);
                body.rectTransform.anchoredPosition = new Vector2(PadX, -y);
                y += bh;
            }
            y += PadY;

            rt.pivot = new Vector2(0f, 1f);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(width + 2 * PadX, y);

            var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : (enterCam != null ? enterCam : root.worldCamera);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rootRt, enterPos, cam, out var local);
            var half = rootRt.rect.size / 2f;
            var size = rt.sizeDelta;
            var pos = local + new Vector2(14f, -18f);
            if (pos.x + size.x > half.x) pos.x = local.x - size.x - 8f;      // справа нет места — слева
            if (pos.y - size.y < -half.y) pos.y = local.y + size.y + 8f;     // снизу нет места — сверху
            pos.x = Mathf.Clamp(pos.x, -half.x, half.x - size.x);
            pos.y = Mathf.Clamp(pos.y, -half.y + size.y, half.y);
            rt.anchoredPosition = pos;
        }
    }

    /// <summary>Отклик детали на курсор. Наведение: смена роли заливки (если задана), тень 6 %
    /// (если есть плашка тени), показ кромки (если есть). Нажатие — тень 12 %. Выключенная деталь
    /// не откликается.</summary>
    public class SoftHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        Selectable owner;
        Image fill;
        ThemeRole normal;
        ThemeRole? hover;
        float? normalAlpha;
        Image shade;
        Graphic ring;   // включается компонентом, а не SetActive: Apply зовётся и из OnDisable, когда
                        // родителя сносят, а SetActive ребёнка в этот момент Unity запрещает
        bool inside, down;

        public void Init(Selectable owner, Image fill, ThemeRole normal, ThemeRole? hover,
                         Image shade = null, Graphic ring = null)
        {
            this.owner = owner; this.fill = fill; this.normal = normal; this.hover = hover;
            this.shade = shade; this.ring = ring;
            Apply();
        }

        public void SetNormal(ThemeRole role) { normal = role; Apply(); }
        public void SetHoverRole(ThemeRole? role) { hover = role; Apply(); }
        /// <summary>Прозрачность заливки в покое: 0 — деталь без фона (тихая кнопка, строка списка).</summary>
        public void SetNormalAlpha(float? alpha) { normalAlpha = alpha; Apply(); }

        public void OnPointerEnter(PointerEventData e) { inside = true; Apply(); }
        public void OnPointerExit(PointerEventData e) { inside = false; Apply(); }
        public void OnPointerDown(PointerEventData e) { down = true; Apply(); }
        public void OnPointerUp(PointerEventData e) { down = false; Apply(); }

        void OnDisable() { inside = false; down = false; Apply(); }

        public void Restore() { inside = false; down = false; Apply(); }

        void Apply()
        {
            bool live = owner == null || owner.IsInteractable();
            bool h = live && inside;
            if (fill != null)
            {
                if (h && hover.HasValue) ThemeService.Tag(fill, hover.Value);
                else ThemeService.Tag(fill, normal, normalAlpha);
            }
            SoftUi.SetShade(shade, !h ? 0f : down ? SoftUi.PressAlpha : SoftUi.HoverAlpha);
            if (ring != null) ring.enabled = h;
        }
    }

    /// <summary>Состояние кнопки набора: вид, наведение и выключение в одном месте.</summary>
    public class SoftButtonState : MonoBehaviour
    {
        Button button;
        Text text;
        SoftButtonKind kind;
        SoftHover hover;
        ThemeRole? inkOverride, fillOverride;

        public void Init(Button button, Image fill, Image shade, Text text, SoftButtonKind kind)
        {
            this.button = button; this.text = text; this.kind = kind;
            hover = gameObject.AddComponent<SoftHover>();
            hover.Init(button, fill, SoftUi.FillOf(kind), null, shade);
            Repaint();
        }

        public void SetEnabled(bool enabled)
        {
            button.interactable = enabled;
            Repaint();
        }

        public void SetInk(ThemeRole role) { inkOverride = role; Repaint(); }

        public void SetFill(ThemeRole role) { fillOverride = role; Repaint(); }

        void Repaint()
        {
            bool enabled = button.interactable;
            // Выключенная: surface-2 + Disabled у всех, и у главной (Disabled на акценте читается как
            // поломка, а не «пока нельзя»); тихая остаётся без заливки.
            var baseFill = enabled ? fillOverride ?? SoftUi.FillOf(kind) : ThemeRole.Panel2;
            bool transparent = kind == SoftButtonKind.Ghost && fillOverride == null;
            hover.SetNormalAlpha(transparent ? 0f : (float?)null);
            hover.SetHoverRole(enabled && kind == SoftButtonKind.Primary && fillOverride == null
                ? ThemeRole.AccentHover : (ThemeRole?)null);
            hover.SetNormal(baseFill);
            ThemeService.Tag(text, enabled ? (inkOverride ?? SoftUi.InkOf(kind)) : ThemeRole.Disabled);
        }
    }

    /// <summary>Чип-переключатель: вид по состоянию (SoftChipState).</summary>
    public class SoftChip : MonoBehaviour
    {
        Button button;
        Image fill;
        GameObject ring, tick, strike;
        Text text;
        SoftHover hover;
        SoftChipState state;

        public SoftChipState State => state;

        public void Init(Button button, Image fill, Image shade, GameObject ring, GameObject tick, Text text,
                         GameObject strike, SoftChipState state)
        {
            this.button = button; this.fill = fill; this.ring = ring; this.tick = tick; this.text = text;
            this.strike = strike;
            hover = gameObject.AddComponent<SoftHover>();
            hover.Init(button, fill, ThemeRole.Panel2, null, shade);
            SetState(state);
        }

        public void SetEnabled(bool enabled)
        {
            if (!enabled) SetState(SoftChipState.Disabled);
            else if (state == SoftChipState.Disabled) SetState(SoftChipState.Normal);
        }

        public void SetState(SoftChipState s)
        {
            state = s;
            bool flat = s == SoftChipState.Owned || s == SoftChipState.Disabled;
            button.interactable = !flat;
            hover.SetNormalAlpha(flat ? 0f : (float?)null);
            hover.SetNormal(s == SoftChipState.Selected ? ThemeRole.Selected : ThemeRole.Panel2);
            ring.SetActive(flat);
            tick.SetActive(s == SoftChipState.Selected);
            strike.SetActive(s == SoftChipState.Owned);
            text.fontStyle = s == SoftChipState.Selected ? FontStyle.Bold : FontStyle.Normal;
            ThemeService.Tag(text, s == SoftChipState.Selected ? ThemeRole.OnSelected
                                 : s == SoftChipState.Owned ? ThemeRole.Mut
                                 : s == SoftChipState.Disabled ? ThemeRole.Disabled
                                 : ThemeRole.Txt);
        }
    }

    /// <summary>Вид галки: следит за Toggle.isOn каждый кадр, потому что вызывающие ставят значение
    /// и через SetIsOnWithoutNotify, о котором Toggle никому не сообщает.</summary>
    public class SoftCheck : MonoBehaviour
    {
        Toggle toggle;
        Image box;
        GameObject ring, tick;
        bool? shown;

        public void Init(Toggle toggle, Image box, GameObject ring, GameObject tick)
        {
            this.toggle = toggle; this.box = box; this.ring = ring; this.tick = tick;
            Sync();
        }

        void Update() => Sync();

        void Sync()
        {
            if (toggle == null || shown == toggle.isOn) return;
            bool on = toggle.isOn;
            shown = on;
            ThemeService.Tag(box, on ? ThemeRole.Accent : ThemeRole.Panel2);
            ring.SetActive(!on);
            tick.SetActive(on);
        }
    }

    /// <summary>Каретка, выделение и кромка поля ввода. Каретка и выделение — не Graphic.color, Tag их
    /// не видит; кромка меняет толщину и роль в фокусе. Перекрашиваются на каждую смену темы.</summary>
    public class SoftFieldColors : MonoBehaviour
    {
        InputField field;
        Image ring;
        bool? focused;

        public void Init(InputField field, Image ring = null)
        {
            this.field = field;
            this.ring = ring;
            Apply();
            ThemeService.ThemeChanged += Apply;
        }

        void OnDestroy() => ThemeService.ThemeChanged -= Apply;

        void Update()
        {
            if (field == null || ring == null || focused == field.isFocused) return;
            focused = field.isFocused;
            ring.sprite = SoftSprites.Ring(SoftMetrics.ControlRadius, focused.Value ? 2f : 1f);
            ThemeService.Tag(ring, focused.Value ? ThemeRole.Accent : ThemeRole.Border);
        }

        void Apply()
        {
            if (field == null) return;
            field.customCaretColor = true;
            field.caretColor = ThemeService.Get(ThemeRole.Txt);
            var sel = ThemeService.Get(ThemeRole.Accent);
            sel.a = 0.35f;
            field.selectionColor = sel;
        }
    }

    /// <summary>Переключатель-сегменты. Selected — выбранный индекс; SetSelected меняет вид без
    /// вызова onPick (так экран ставит значение из файла, не порождая «изменения»).</summary>
    public class SoftSegments : MonoBehaviour
    {
        Image[] plates;
        GameObject[] edges;
        Text[] texts;
        Action<int> onPick;
        bool dark;

        public int Selected { get; private set; }

        public void Build(RectTransform track, string[] labels, int selected, Action<int> onPick, bool dark = false)
        {
            this.onPick = onPick;
            this.dark = dark;
            plates = new Image[labels.Length];
            edges = new GameObject[labels.Length];
            texts = new Text[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var rt = SoftUi.Node("Segment_" + labels[i], track);
                plates[i] = SoftUi.Plate(rt.gameObject, ThemeRole.Panel, SoftMetrics.SegmentRadius);
                edges[i] = SoftUi.Edge(rt, SoftMetrics.SegmentRadius).gameObject;
                var btn = rt.gameObject.AddComponent<Button>();
                btn.targetGraphic = plates[i];
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() =>
                {
                    if (index == Selected) return;
                    SetSelected(index);
                    this.onPick?.Invoke(index);
                });
                texts[i] = SoftUi.Label(rt, labels[i], SoftMetrics.ControlTextSize, ThemeRole.Mut,
                    anchor: TextAnchor.MiddleCenter);
                var trt = texts[i].rectTransform;
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(6f, 0f);
                trt.offsetMax = new Vector2(-6f, 0f);
                texts[i].resizeTextForBestFit = true;
                texts[i].resizeTextMinSize = SoftMetrics.MinFitSize;
                texts[i].resizeTextMaxSize = SoftMetrics.ControlTextSize;
            }
            SetSelected(selected);
        }

        public void SetSelected(int index)
        {
            Selected = index;
            for (int i = 0; i < plates.Length; i++)
            {
                bool on = i == index;
                // Невыбранный остаётся кликабельным: прозрачная плашка ловит луч, как и видимая.
                ThemeService.Tag(plates[i], dark ? ThemeRole.ToolActive : ThemeRole.Panel, on ? (float?)null : 0f);
                edges[i].SetActive(on && !dark);
                texts[i].fontStyle = on ? FontStyle.Bold : FontStyle.Normal;
                ThemeService.Tag(texts[i], on ? (dark ? ThemeRole.OnToolActive : ThemeRole.Txt)
                                              : (dark ? ThemeRole.SpineMuted : ThemeRole.Mut));
            }
        }
    }

    /// <summary>Счётчик «− N +»: показывает число и гасит кнопки на пределах.</summary>
    public class SoftStepper : MonoBehaviour
    {
        Button dec, inc;
        Text decText, incText, valueText;

        public void Init(Button dec, Button inc, Text decText, Text incText, Text valueText)
        {
            this.dec = dec; this.inc = inc; this.decText = decText; this.incText = incText;
            this.valueText = valueText;
        }

        public void SetValue(int value) => valueText.text = value.ToString();

        public void SetLimits(bool canDec, bool canInc)
        {
            Set(dec, decText, canDec);
            Set(inc, incText, canInc);
        }

        static void Set(Button b, Text t, bool on)
        {
            b.interactable = on;
            ThemeService.Tag(t, on ? ThemeRole.Txt : ThemeRole.Disabled);
            var hover = b.GetComponent<SoftHover>();
            if (hover != null) hover.Restore();
        }
    }
}
