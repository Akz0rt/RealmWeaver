using UnityEngine;
using UnityEngine.UI;
using WorldGen.Notes.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.Notes.Rendering
{
    /// <summary>
    /// The page's own editing toolbar: what a DM who does not know the keyboard can still do.
    ///
    /// IT CARRIES NO RULE OF ITS OWN. Every button asks DocumentPageView, which asks NotesDocOps — so the
    /// grammar of a document lives in one place and this class only decides what is enabled and what a
    /// button is called. That is also why it can be rebuilt from nothing at any time (see Attach).
    ///
    /// LEGACY uGUI, deliberately. Only the page's BODY TEXT went to TextMeshPro in Р2 (the arc's constraint:
    /// panels do not migrate), so this follows NotesToolbar's idiom — themed buttons over the built-in font —
    /// rather than starting a second, half-migrated chrome stack.
    ///
    /// WHAT THE LABELS SAY, AND WHY THEY ARE WORDS. The spec's row is «🖼 Изображение · 🔗 Ссылка · ↶ · ↷»;
    /// the built-in Liberation font has no emoji and no guarantee of the undo arrows, and a tofu box on the
    /// DM's first toolbar is worse than a plain word. «→ Раздел» reads as "turn this row into a section",
    /// which is what the button does — it converts the row the caret was last in, and does nothing when
    /// there was none, so it is disabled then rather than quietly doing nothing.
    ///
    /// LAST focus, not current: clicking any button moves Unity's selection to that button and deactivates
    /// the input field first, so "which row is focused" answers "none" by the time onClick runs. The page
    /// remembers instead (DocumentPageView.LastFocusedBlockId).
    /// </summary>
    public class PageToolbar : MonoBehaviour
    {
        public const string ObjectName = "PageToolbar";
        const float ButtonHeight = 30f;   // тихие кнопки rw-btn--ghost высотой 30 (макет n18)
        const float Spacing = 4f;

        DocumentPageView page;
        Font font;

        Button convertSection, convertItem, convertProse, insertImage, insertCanvas, insertLink, undo, redo;

        // «Ссылка» asks the PAGE rather than holding its own hook: the hook is the workspace's to fill
        // (PageLinkBridge.Configure sets DocumentPageView.LinkPicker), and one stored here would be a second
        // place for it to be missing from.

        /// <summary>Builds the bar into the strip the page reserves for it, replacing any previous one.
        ///
        /// REBUILT RATHER THAN REPAIRED, because everything here is chrome with no state worth keeping and
        /// because a Button's onClick is a runtime listener list that a domain reload does not restore.
        /// Throwing the old bar away and making a new one cannot half-work the way re-finding one can — and
        /// since the two-panes arc's Task 4 the reload question does not even arise here: a page view lives
        /// inside a pane, so the whole view (this bar with it) is destroyed and rebuilt on every
        /// reload.</summary>
        public static PageToolbar Attach(RectTransform parent, DocumentPageView page, Font font)
        {
            if (parent == null || page == null) return null;

            var existing = parent.Find(ObjectName);
            if (existing != null) DestroyImmediate(existing.gameObject);

            var barGO = new GameObject(ObjectName, typeof(RectTransform));
            barGO.transform.SetParent(parent, false);
            var barRect = barGO.GetComponent<RectTransform>();
            // Anchored to the strip's RIGHT edge and sized to its content, so «+ Раздел» keeps the left.
            // Полоса правки (n18): от «+ Раздел» до правого края; превращения и вставки — слева,
            // «Отменить / Вернуть» — прижаты вправо.
            barRect.anchorMin = new Vector2(0f, 0.5f);
            barRect.anchorMax = new Vector2(1f, 0.5f);
            barRect.pivot = new Vector2(0.5f, 0.5f);
            barRect.offsetMin = new Vector2(LeftInset, -ButtonHeight / 2f);
            barRect.offsetMax = new Vector2(-16f, ButtonHeight / 2f);

            var layout = barGO.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = Spacing;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;

            var bar = barGO.AddComponent<PageToolbar>();
            bar.page = page;
            bar.font = font;

            bar.convertSection = bar.BuildButton(barRect, "→ Раздел", () => page.ConvertFocused(BlockKind.Section));
            bar.convertItem = bar.BuildButton(barRect, "→ Пункт", () => page.ConvertFocused(BlockKind.Item));
            bar.convertProse = bar.BuildButton(barRect, "→ Проза", () => page.ConvertFocused(BlockKind.Prose));
            Separator(barRect);
            bar.insertImage = bar.BuildButton(barRect, "Картинка", bar.PickAndInsertImage);
            bar.insertCanvas = bar.BuildButton(barRect, "Доска", () => page.InsertCanvasAfterFocused());
            bar.insertLink = bar.BuildButton(barRect, "Ссылка", page.RequestInsertLink);
            var spacer = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
            spacer.transform.SetParent(barRect, false);
            spacer.GetComponent<LayoutElement>().flexibleWidth = 1f;
            bar.undo = bar.BuildButton(barRect, "↶ Отменить", page.Undo, quiet: true);
            bar.redo = bar.BuildButton(barRect, "↷ Вернуть", page.Redo, quiet: true);

            bar.RefreshEnabled();
            return bar;
        }

        /// <summary>Отступ полосы слева — место под «+ Раздел» (DocumentPageView.BuildAddSectionBar).</summary>
        public const float LeftInset = 112f;

        /// <summary>Тихая кнопка набора (rw-btn--ghost): без заливки, наведение — тень. Кнопки правки
        /// подписаны цветом текста, «Отменить / Вернуть» — приглушённым (quiet).</summary>
        Button BuildButton(RectTransform parent, string label, System.Action onClick, bool quiet = false)
        {
            var button = SoftUi.Button(parent, label, () => onClick?.Invoke(), SoftButtonKind.Ghost);
            button.gameObject.name = label;
            if (!quiet) SoftUi.SetInk(button, ThemeRole.Txt);
            var le = SoftUi.LayoutOf(button.gameObject);
            le.minHeight = le.preferredHeight = ButtonHeight;
            // подпись не переносится по буквам («Картинк/а» в узкой панели — тур, 10.12.2026);
            // узость решает ApplyCompact, а не сжатие кнопок
            var text = button.GetComponentInChildren<Text>();
            if (text != null) { text.horizontalOverflow = HorizontalWrapMode.Overflow; text.resizeTextForBestFit = false; }
            return button;
        }

        /// <summary>Вертикальная черта 1 × 20 между превращениями и вставками.</summary>
        static void Separator(RectTransform parent)
        {
            var go = new GameObject("Separator", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            ThemeService.Tag(img, ThemeRole.Border);
            var le = go.GetComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = 1f;
            le.minHeight = le.preferredHeight = 20f;
        }

        void PickAndInsertImage()
        {
            var bytes = ImagePicker.OpenFileDialog();
            if (bytes == null || bytes.Length == 0) return;   // the DM cancelled the dialog
            page.InsertImageAfterFocused(bytes);
        }

        /// <summary>Polled rather than driven by an event, because what these buttons depend on — whether any
        /// row has the caret — changes with a click on the page, a rebuild, an undo and a keystroke alike,
        /// and no one of those owns the question. Seven boolean comparisons a frame is less machinery than
        /// an event every one of those paths would have to remember to raise.</summary>
        // Узкая панель: сначала «Отменить/Вернуть» становятся стрелками, потом прячутся превращения
        // (они же доступны клавишами). Пороги — ширина самой полосы (без «+ Раздел»), сняты с тура.
        const float FullWidth = 660f, IconsWidth = 540f;
        int compactLevel = -1;

        void LateUpdate()
        {
            float w = ((RectTransform)transform).rect.width;
            int level = w >= FullWidth ? 0 : w >= IconsWidth ? 1 : 2;
            if (level == compactLevel || w < 1f) return;
            compactLevel = level;
            SetLabel(undo, level == 0 ? "↶ Отменить" : "↶");
            SetLabel(redo, level == 0 ? "↷ Вернуть" : "↷");
            bool converts = level < 2;
            foreach (var b in new[] { convertSection, convertItem, convertProse })
                if (b != null) b.gameObject.SetActive(converts);
            var sep = transform.Find("Separator");
            if (sep != null) sep.gameObject.SetActive(converts);
        }

        static void SetLabel(Button b, string label)
        {
            var t = b != null ? b.GetComponentInChildren<Text>(true) : null;
            if (t != null) t.text = label;
        }

        void Update()
        {
            if (page == null) return;
            RefreshEnabled();
        }

        void RefreshEnabled()
        {
            bool hasRow = page != null && !string.IsNullOrEmpty(page.LastFocusedBlockId);
            SetInteractable(convertSection, hasRow);
            SetInteractable(convertItem, hasRow);
            SetInteractable(convertProse, hasRow);
            SetInteractable(insertImage, hasRow);
            // Same gate as «Картинка», and for the same reason: both insert AFTER the focused row, so with no
            // focused row there is nowhere to put them and the click would be a silent no-op.
            SetInteractable(insertCanvas, hasRow);
            SetInteractable(insertLink, hasRow && page.CanInsertLink);
            SetInteractable(undo, page != null && page.CanUndo);
            SetInteractable(redo, page != null && page.CanRedo);
        }

        static void SetInteractable(Button button, bool value)
        {
            if (button != null && button.interactable != value) SoftUi.SetEnabled(button, value);
        }
    }
}
