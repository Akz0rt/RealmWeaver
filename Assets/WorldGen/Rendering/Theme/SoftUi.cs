using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace WorldGen.Rendering.Theme
{
    public enum SoftButtonKind { Primary, Normal, Danger }

    /// <summary>
    /// Набор деталей «Мягкого» вида (спек 2026-12-09-ui-kit-soft-redesign). Через него и только через
    /// него экраны строят кнопки, поля, переключатели и карточки: вид живёт в одном месте.
    ///
    /// Правила, которые держит каждая деталь:
    ///   • цвет — только ролью темы (ThemeService.Tag), ни одного числа;
    ///   • рамок нет — блоки отделены оттенком фона; скругление — плашкой SoftSprites;
    ///   • золото (Accent) — только у главной кнопки; выбранное — Selected, светло-серым;
    ///   • наведение меняет РОЛЬ заливки (SoftHover), а не тинт: тинт умножает и в тёмной теме
    ///     умеет только темнить.
    /// </summary>
    public static class SoftUi
    {
        public static Font Font => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        // ── Каркас ───────────────────────────────────────────────────────────────────────────

        /// <summary>Скруглённая карточка с вертикальной раскладкой (отступ 20, шаг 12).
        /// Ширину задаёт родитель или LayoutElement вызывающего; высота — по содержимому родителя.</summary>
        public static RectTransform Card(Transform parent, ThemeRole fill = ThemeRole.Panel)
        {
            var rt = Node("Card", parent);
            Plate(rt.gameObject, fill, SoftMetrics.CardRadius);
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

        // ── Текст ────────────────────────────────────────────────────────────────────────────

        public static Text FieldLabel(Transform parent, string text) =>
            Label(parent, text.ToUpperInvariant(), SoftMetrics.LabelSize, ThemeRole.Mut, bold: true);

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

        /// <summary>Перекрасить подпись кнопки набора (например, выбранный чип). Переживает смену темы
        /// и выключение/включение кнопки.</summary>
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

        /// <summary>Кнопка высотой 34 со скруглением 10. Ширина — по подписи (отступы 14); если
        /// родитель зажал ширину, подпись ужимается до 11, а не обрезается молча.</summary>
        public static Button Button(Transform parent, string label, Action onClick,
                                    SoftButtonKind kind = SoftButtonKind.Normal)
        {
            var rt = Node("Button_" + label, parent);
            var img = Plate(rt.gameObject, FillOf(kind), SoftMetrics.ControlRadius);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            int px = SoftMetrics.ButtonPaddingX;
            h.padding = new RectOffset(px, px, 0, 0);
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = SoftMetrics.ControlHeight;
            le.preferredHeight = SoftMetrics.ControlHeight;

            var text = Label(rt, label, SoftMetrics.ControlTextSize, InkOf(kind),
                bold: kind == SoftButtonKind.Primary, anchor: TextAnchor.MiddleCenter);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = SoftMetrics.MinFitSize;
            text.resizeTextMaxSize = SoftMetrics.ControlTextSize;

            var state = rt.gameObject.AddComponent<SoftButtonState>();
            state.Init(btn, img, text, kind);
            return btn;
        }

        /// <summary>Включить/выключить кнопку набора: текст Disabled, заливка без наведения (у
        /// главной — Elev: серый текст на золоте читается как поломка, а не как «пока нельзя»).</summary>
        public static void SetEnabled(Button button, bool enabled)
        {
            var state = button != null ? button.GetComponent<SoftButtonState>() : null;
            if (state != null) state.SetEnabled(enabled);
            else if (button != null) button.interactable = enabled;
        }

        /// <summary>Строка списка: заголовок + приглушённая подпись, вся строка — кнопка.</summary>
        public static Button ListRow(Transform parent, string title, string subtitle, Action onClick)
        {
            var rt = Node("Row_" + title, parent);
            var img = Plate(rt.gameObject, ThemeRole.Elev, SoftMetrics.ControlRadius);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            rt.gameObject.AddComponent<SoftHover>().Init(btn, img, ThemeRole.Elev, ThemeRole.Selected);

            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(12, 12, 8, 8);
            v.spacing = 2f;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            rt.gameObject.AddComponent<LayoutElement>().minHeight = SoftMetrics.ControlHeight;

            Label(rt, title, SoftMetrics.BodySize, ThemeRole.Txt);
            if (!string.IsNullOrEmpty(subtitle)) Label(rt, subtitle, SoftMetrics.SmallSize, ThemeRole.Mut);
            return btn;
        }

        // ── Ввод ─────────────────────────────────────────────────────────────────────────────

        /// <summary>Поле ввода на фоне Bg со скруглением 10. Каретка и выделение — тоже ролями и
        /// перекрашиваются при смене темы (SoftFieldColors): Tag до них не дотягивается.</summary>
        public static InputField Field(Transform parent, string text, bool multiline = false, string placeholder = null)
        {
            var rt = Node("Field", parent);
            var img = Plate(rt.gameObject, ThemeRole.Bg, SoftMetrics.ControlRadius);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = SoftMetrics.ControlHeight;
            le.preferredHeight = multiline ? SoftMetrics.ControlHeight * 3f : SoftMetrics.ControlHeight;
            le.flexibleWidth = 1f;

            var textRt = Node("Text", rt);
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(10f, 6f);
            textRt.offsetMax = new Vector2(-10f, -6f);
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
                // Пример серым в пустом поле — та же раскладка, что у текста; InputField сам прячет его при вводе.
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
                ThemeService.Tag(ph, ThemeRole.Disabled);
                field.placeholder = ph;
            }
            rt.gameObject.AddComponent<SoftFieldColors>().Init(field);
            return field;
        }

        /// <summary>Переключатель-сегменты: дорожка Bg, выбранный — Selected + Txt, прочие — Mut без
        /// плашки. onPick зовётся только при смене выбора пользователем.</summary>
        public static SoftSegments Segments(Transform parent, string[] labels, int selected, Action<int> onPick)
        {
            var rt = Node("Segments", parent);
            Plate(rt.gameObject, ThemeRole.Bg, SoftMetrics.ControlRadius);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            int inset = SoftMetrics.SegmentTrackInset;
            h.padding = new RectOffset(inset, inset, inset, inset);
            h.spacing = inset;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = SoftMetrics.ControlHeight;
            le.preferredHeight = SoftMetrics.ControlHeight;

            var seg = rt.gameObject.AddComponent<SoftSegments>();
            seg.Build(rt, labels, selected, onPick);
            return seg;
        }

        /// <summary>Галка с подписью. Квадрат 18 на фоне Bg; отметка — плашка Txt внутри.</summary>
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
            var boxImg = Plate(box.gameObject, ThemeRole.Bg, SoftMetrics.CheckRadius);
            var boxLe = box.gameObject.AddComponent<LayoutElement>();
            boxLe.minWidth = boxLe.preferredWidth = 18f;
            boxLe.minHeight = boxLe.preferredHeight = 18f;

            var mark = Node("Mark", box);
            mark.anchorMin = Vector2.zero;
            mark.anchorMax = Vector2.one;
            mark.offsetMin = new Vector2(4f, 4f);
            mark.offsetMax = new Vector2(-4f, -4f);
            var markImg = Plate(mark.gameObject, ThemeRole.Txt, 3);
            markImg.raycastTarget = false;

            var text = Label(rt, label, SoftMetrics.BodySize, ThemeRole.Txt);
            text.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            var toggle = rt.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = boxImg;
            toggle.graphic = markImg;
            toggle.transition = Selectable.Transition.None;
            toggle.isOn = on;
            if (onChange != null) toggle.onValueChanged.AddListener(v => onChange(v));
            return toggle;
        }

        /// <summary>Счётчик «− N +». onDelta получает −1 или +1; число ставит вызывающий через
        /// SetValue — правило бюджета живёт у него, а не в детали.</summary>
        public static SoftStepper Stepper(Transform parent, int value, Action<int> onDelta)
        {
            var rt = Node("Stepper", parent);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 6f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;

            var dec = Button(rt, "−", () => onDelta?.Invoke(-1));
            Square(dec);
            var valueText = Label(rt, value.ToString(), SoftMetrics.BodySize + 2, ThemeRole.Txt, bold: true,
                anchor: TextAnchor.MiddleCenter);
            var vle = valueText.gameObject.AddComponent<LayoutElement>();
            vle.minWidth = vle.preferredWidth = 36f;
            var inc = Button(rt, "+", () => onDelta?.Invoke(+1));
            Square(inc);

            var stepper = rt.gameObject.AddComponent<SoftStepper>();
            stepper.Init(dec, inc, valueText);
            return stepper;
        }

        // ── Выбор (мастер персонажа) ───────────────────────────────────────────────────────

        /// <summary>Карточка варианта: заголовок + приглушённая строка под ним, справа сверху —
        /// необязательный чип (кость хитов). Выбранная — заливка Selected (не золото). struck —
        /// вариант, который дал бы дубль: строка цветом Disabled с припиской «пропадёт впустую»
        /// (зачёркивания в LegacyRuntime нет). Ширину задаёт вызывающий.</summary>
        public static Button ChoiceCard(Transform parent, string title, string subline, bool selected,
                                        Action onClick, string badge = null, bool struck = false)
        {
            var rt = Node("Card_" + title, parent);
            var fill = selected ? ThemeRole.Selected : ThemeRole.Panel2;
            var img = Plate(rt.gameObject, fill, SoftMetrics.ControlRadius);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            if (!selected) rt.gameObject.AddComponent<SoftHover>().Init(btn, img, ThemeRole.Panel2, ThemeRole.Elev);

            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(12, 12, 10, 10);
            v.spacing = 2f;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = string.IsNullOrEmpty(subline) ? 40f : 58f;

            var head = Node("Head", rt);
            var h = head.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            h.spacing = 6f;
            var t = Label(head, title, SoftMetrics.BodySize, ThemeRole.Txt, bold: true);
            LayoutOf(t.gameObject).flexibleWidth = 1f;
            if (!string.IsNullOrEmpty(badge)) Chip(head, badge);

            if (!string.IsNullOrEmpty(subline))
                Label(rt, struck ? subline + " · пропадёт впустую" : subline, SoftMetrics.SmallSize,
                      struck ? ThemeRole.Disabled : ThemeRole.Mut);
            return btn;
        }

        /// <summary>Маленькая метка: «советуем», «d10», «по согласованию с ДМ». Не золото.</summary>
        public static RectTransform Chip(Transform parent, string text, ThemeRole fill = ThemeRole.Elev,
                                         ThemeRole ink = ThemeRole.Mut)
        {
            var rt = Node("Chip_" + text, parent);
            Plate(rt.gameObject, fill, SoftMetrics.CheckRadius);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(7, 7, 2, 2);
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = 0f;
            Label(rt, text, SoftMetrics.LabelSize, ink, bold: true, anchor: TextAnchor.MiddleCenter)
                .horizontalOverflow = HorizontalWrapMode.Overflow;
            return rt;
        }

        /// <summary>Плашка «Уже получено…»: заголовок и перечень одной переносимой строкой
        /// (в uGUI нет раскладки «потоком», а чипы рядами без неё обрезались бы).</summary>
        public static RectTransform InfoPlate(Transform parent, string title, System.Collections.Generic.IEnumerable<string> items)
        {
            var rt = Node("Info", parent);
            Plate(rt.gameObject, ThemeRole.Panel2, SoftMetrics.ControlRadius);
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(12, 12, 10, 10);
            v.spacing = 4f;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            Label(rt, title, SoftMetrics.SmallSize, ThemeRole.Txt, bold: true);
            Label(rt, string.Join("   ·   ", items), SoftMetrics.SmallSize, ThemeRole.Mut);
            return rt;
        }

        /// <summary>Пилюля-переключатель: навык, инструмент, характеристика. Выбранная — Selected.</summary>
        public static Button Pill(Transform parent, string label, bool selected, Action onClick)
        {
            var rt = Node("Pill_" + label, parent);
            var fill = selected ? ThemeRole.Selected : ThemeRole.Elev;
            var img = Plate(rt.gameObject, fill, SoftMetrics.SegmentRadius);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            if (!selected) rt.gameObject.AddComponent<SoftHover>().Init(btn, img, ThemeRole.Elev, ThemeRole.Selected);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(10, 10, 0, 0);
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = true;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = le.preferredHeight = 28f;
            Label(rt, label, SoftMetrics.SmallSize, selected ? ThemeRole.Txt : ThemeRole.Mut, bold: selected,
                  anchor: TextAnchor.MiddleCenter).horizontalOverflow = HorizontalWrapMode.Overflow;
            return btn;
        }

        /// <summary>Подсказка при наведении: плашка с текстом у курсора. Пустой текст — ничего не
        /// вешается. Повторный вызов на том же объекте заменяет текст.</summary>
        public static void Hint(Component target, string text)
        {
            if (target == null || string.IsNullOrWhiteSpace(text)) return;
            var tip = target.GetComponent<SoftTooltip>();
            if (tip == null) tip = target.gameObject.AddComponent<SoftTooltip>();
            tip.Text = text;
        }

        // ── Внутреннее ───────────────────────────────────────────────────────────────────────

        static void Square(Button b)
        {
            var le = b.GetComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = SoftMetrics.ControlHeight;
            var h = b.GetComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(0, 0, 0, 0);
        }

        internal static RectTransform Node(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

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
            : kind == SoftButtonKind.Danger ? ThemeRole.AccentSoft
            : ThemeRole.Elev;

        internal static ThemeRole HoverOf(SoftButtonKind kind) =>
            kind == SoftButtonKind.Primary ? ThemeRole.Accent   // у золота наведение — прозрачностью
            : kind == SoftButtonKind.Danger ? ThemeRole.Selected
            : ThemeRole.Selected;

        internal static ThemeRole InkOf(SoftButtonKind kind) =>
            kind == SoftButtonKind.Primary ? ThemeRole.AccentInk
            : kind == SoftButtonKind.Danger ? ThemeRole.DangerInk
            : ThemeRole.Txt;
    }

    /// <summary>Наведение меняет роль заливки. У главной кнопки роль та же, а заливка чуть
    /// прозрачнее: золото на тёмном от этого светлеет, на светлом — бледнеет, в обеих темах заметно.</summary>
    /// <summary>Всплывающая подсказка. Плашка живёт в корневом холсте поверх всего (свой Canvas с
    /// overrideSorting), лучей не ловит — иначе курсор «уходил» бы с цели на неё и она мигала.
    /// Появляется через 0.35 с, держится у точки входа курсора и не вылезает за край экрана.</summary>
    public class SoftTooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public string Text;
        const float Delay = 0.35f, MaxWidth = 340f, Pad = 10f;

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
            if (Time.unscaledTime - enterTime >= Delay) Show();
        }

        void Hide()
        {
            enterTime = -1f;
            if (panel != null) Destroy(panel);
            panel = null;
        }

        void Show()
        {
            var own = GetComponentInParent<Canvas>();
            if (own == null || string.IsNullOrWhiteSpace(Text)) { enterTime = -1f; return; }
            var root = own.rootCanvas;
            var rootRt = (RectTransform)root.transform;

            panel = new GameObject("Tooltip", typeof(RectTransform));
            var rt = (RectTransform)panel.transform;
            rt.SetParent(rootRt, false);
            var c = panel.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = 32000;
            var img = SoftUi.Plate(panel, ThemeRole.Elev, SoftMetrics.ControlRadius);
            img.raycastTarget = false;

            var textRt = SoftUi.Node("Text", rt);
            var t = textRt.gameObject.AddComponent<Text>();
            t.font = SoftUi.Font;
            t.fontSize = SoftMetrics.SmallSize + 1;
            t.text = Text;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            ThemeService.Tag(t, ThemeRole.Txt);

            // Ширина — по тексту, но не шире MaxWidth; высота — по переносу на этой ширине.
            float width = Mathf.Min(MaxWidth, t.preferredWidth + 2f);
            var settings = t.GetGenerationSettings(new Vector2(width, 0f));
            float height = t.cachedTextGeneratorForLayout.GetPreferredHeight(Text, settings) / t.pixelsPerUnit;
            rt.pivot = new Vector2(0f, 1f);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(width + 2 * Pad, height + 2 * Pad);
            textRt.anchorMin = Vector2.zero; textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(Pad, Pad); textRt.offsetMax = new Vector2(-Pad, -Pad);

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

    public class SoftHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        Selectable owner;
        Image fill;
        ThemeRole normal, hover;
        bool fade;

        public void Init(Selectable owner, Image fill, ThemeRole normal, ThemeRole hover, bool fade = false)
        {
            this.owner = owner; this.fill = fill; this.normal = normal; this.hover = hover; this.fade = fade;
        }

        public void SetNormal(ThemeRole role) { normal = role; Restore(); }

        public void OnPointerEnter(PointerEventData e)
        {
            if (owner == null || !owner.IsInteractable()) return;
            ThemeService.Tag(fill, hover, fade ? 0.85f : (float?)null);
        }

        public void OnPointerExit(PointerEventData e) => Restore();

        void OnDisable() => Restore();

        public void Restore() { if (fill != null) ThemeService.Tag(fill, normal); }
    }

    /// <summary>Состояние кнопки набора: вид, наведение и выключение в одном месте.</summary>
    public class SoftButtonState : MonoBehaviour
    {
        Button button;
        Image fill;
        Text text;
        SoftButtonKind kind;
        SoftHover hover;

        public void Init(Button button, Image fill, Text text, SoftButtonKind kind)
        {
            this.button = button; this.fill = fill; this.text = text; this.kind = kind;
            hover = gameObject.AddComponent<SoftHover>();
            hover.Init(button, fill, SoftUi.FillOf(kind), SoftUi.HoverOf(kind), fade: kind == SoftButtonKind.Primary);
        }

        ThemeRole? inkOverride, fillOverride;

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
            var baseFill = fillOverride ?? SoftUi.FillOf(kind);
            if (!enabled && kind == SoftButtonKind.Primary) baseFill = ThemeRole.Elev;
            hover.SetNormal(baseFill);
            ThemeService.Tag(text, enabled ? (inkOverride ?? SoftUi.InkOf(kind)) : ThemeRole.Disabled);
        }
    }

    /// <summary>Каретка и выделение поля ввода — роли, которых Tag не видит (это не Graphic.color).
    /// Перекрашиваются на каждую смену темы, а не один раз при сборке.</summary>
    public class SoftFieldColors : MonoBehaviour
    {
        InputField field;

        public void Init(InputField field)
        {
            this.field = field;
            Apply();
            ThemeService.ThemeChanged += Apply;
        }

        void OnDestroy() => ThemeService.ThemeChanged -= Apply;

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
        Text[] texts;
        Action<int> onPick;

        public int Selected { get; private set; }

        public void Build(RectTransform track, string[] labels, int selected, Action<int> onPick)
        {
            this.onPick = onPick;
            plates = new Image[labels.Length];
            texts = new Text[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var rt = SoftUi.Node("Segment_" + labels[i], track);
                plates[i] = SoftUi.Plate(rt.gameObject, ThemeRole.Selected, SoftMetrics.SegmentRadius);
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
                trt.offsetMin = new Vector2(4f, 0f);
                trt.offsetMax = new Vector2(-4f, 0f);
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
                ThemeService.Tag(plates[i], ThemeRole.Selected, on ? (float?)null : 0f);
                ThemeService.Tag(texts[i], on ? ThemeRole.Txt : ThemeRole.Mut);
            }
        }
    }

    /// <summary>Счётчик «− N +»: показывает число и гасит кнопки на пределах.</summary>
    public class SoftStepper : MonoBehaviour
    {
        Button dec, inc;
        Text valueText;

        public void Init(Button dec, Button inc, Text valueText)
        {
            this.dec = dec; this.inc = inc; this.valueText = valueText;
        }

        public void SetValue(int value) => valueText.text = value.ToString();

        public void SetLimits(bool canDec, bool canInc)
        {
            SoftUi.SetEnabled(dec, canDec);
            SoftUi.SetEnabled(inc, canInc);
        }
    }
}
