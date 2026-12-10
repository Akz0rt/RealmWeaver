using System;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;

namespace WorldGen.Notes.Rendering
{
    /// <summary>
    /// Shared modal dialogs (Screen F). Two shapes over one layout:
    ///   • Show — destructive confirm: danger icon plate, title + body, «Отмена» / «Удалить».
    ///   • ShowInfo — acknowledge/error: info icon plate, title + body, «Ок» (+ optional «Подробнее»).
    /// Both dim the screen with a click-swallowing backdrop that does NOT dismiss on outside-click —
    /// an explicit button is required. Only one dialog exists at a time (each call replaces the prior).
    /// </summary>
    public static class ConfirmDialog
    {
        static GameObject activeDialogGO;

        /// <summary>The dialog root's GameObject name. A named constant because DismissStranded looks it up
        /// by name after a domain reload, where the name is the only handle that survives — the same rule
        /// QuickOpenPopup.CanvasName and NavContextMenu.CanvasName state for their own overlays.</summary>
        const string CanvasName = "ConfirmDialogCanvas";

        /// <summary>Destroys a dialog that no live code can reach. Called from ProjectMenuBar.Awake — see
        /// there for why this one's cleanup lives in the app's chrome rather than beside the other two.
        ///
        /// THE WORST OF THE THREE STRANDED OVERLAYS, and the only one with no recovery of its own.
        /// `activeDialogGO` is a plain static that a Play-mode domain reload wipes while the canvas lives
        /// on; every footer button's dismissal is a runtime `AddListener` closure the same reload deletes;
        /// and unlike NavContextMenu there is no by-name lookup anywhere in this class to be made reachable
        /// — BuildBase's `if (activeDialogGO != null) Destroy(...)` simply sees null and builds a second
        /// dialog on top of the first. What is left on screen is an OPAQUE backdrop (ThemeRole.Bg, not the
        /// menu's Color.clear) at sortingOrder 32000, above every other canvas in the project including the
        /// palette's 4000, deliberately non-dismissing (the Button has no listener BY DESIGN — a confirm
        /// must be explicit), covering the entire application with something no click can remove.
        ///
        /// Reached in ordinary use: this dialog is what «Создать новый мир?» and every save/load error use,
        /// so a DM recompiling while checkpoint-testing meets it. Before Task 11 it was one dead thing among
        /// many — the whole shell stayed inert after a reload — which is why it was never noticed; reviving
        /// everything else is what made it the only thing left holding the session down.
        ///
        /// Deliberately NOT folded into BuildBase's existing null check: that only runs when a new dialog is
        /// SHOWN, and nothing can be shown from under an opaque modal backdrop. Same trap NavContextMenu.Close
        /// was in — able to find the strand, never able to be called.</summary>
        public static void DismissStranded()
        {
            if (activeDialogGO == null) activeDialogGO = GameObject.Find(CanvasName);
            if (activeDialogGO == null) return;
            // SetActive(false) before the deferred Destroy, so the backdrop stops covering the app on THIS
            // frame rather than at end of frame — the same precaution NavContextMenu.Close and
            // QuickOpenPopup.DestroyStrandedCanvas take.
            activeDialogGO.SetActive(false);
            UnityEngine.Object.Destroy(activeDialogGO);
            activeDialogGO = null;
        }

        public static void Show(Font font, string title, string message, Action<bool> onResult)
            => Show(font, title, message, "Удалить", onResult, danger: true);

        /// <summary>Вопрос «Отмена / {yes}» в виде d13: кнопка «да» подписана по делу («Удалить этаж»,
        /// «Создать»), danger — красная (необратимое), иначе — основная.</summary>
        public static void Show(Font font, string title, string message, string yes, Action<bool> onResult, bool danger = true)
        {
            var footer = BuildBase(title, message);
            AddFooterButton(footer, "Отмена", SoftButtonKind.Normal, () =>
            {
                Close();
                onResult?.Invoke(false);
            });
            AddFooterButton(footer, yes, danger ? SoftButtonKind.Danger : SoftButtonKind.Primary, () =>
            {
                Close();
                onResult?.Invoke(true);
            });
        }

        /// <summary>Single-button acknowledgement for errors/warnings. The «Подробнее» secondary
        /// button is built but hidden unless onDetails is provided.</summary>
        public static void ShowInfo(Font font, string title, string message, Action onDismiss = null, Action onDetails = null)
        {
            var footer = BuildBase(title, message);

            var detailsGO = AddFooterButton(footer, "Подробнее", SoftButtonKind.Ghost, () => onDetails?.Invoke());
            detailsGO.SetActive(onDetails != null);

            AddFooterButton(footer, "Ок", SoftButtonKind.Primary, () =>
            {
                Close();
                onDismiss?.Invoke();
            });
        }

        static void Close()
        {
            if (activeDialogGO == null) return;
            activeDialogGO.SetActive(false);   // затемнение гаснет в этот же кадр, а не в конце
            UnityEngine.Object.Destroy(activeDialogGO);
            activeDialogGO = null;
        }

        // ── Construction ─────────────────────────────────────────────────────────
        // Вид — окно вопроса из макета d13 (как SoftDialog): затемнение scrim, карточка 420 со скруглением 16
        // и тенью, заголовок 20 полужирный, текст 14, кнопки справа. Своё имя холста и порядок детей
        // (Backdrop, затем Dialog/…/Footer/Btn_*) сохранены: на них стоят ConfirmDialogSelfTests и
        // DismissStranded.

        static Transform BuildBase(string title, string message)
        {
            Close();

            var canvasGO = new GameObject(CanvasName);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            activeDialogGO = canvasGO;

            // Затемнение ловит клики и не закрывает окно (Button без слушателя): ответ должен быть явным.
            var backdropGO = new GameObject("Backdrop", typeof(RectTransform));
            backdropGO.transform.SetParent(canvasGO.transform, false);
            var backdropImg = backdropGO.AddComponent<Image>();
            ThemeService.Tag(backdropImg, ThemeRole.Scrim);
            backdropImg.raycastTarget = true;
            backdropGO.AddComponent<Button>().transition = Selectable.Transition.None;
            SoftUi.Stretch((RectTransform)backdropGO.transform);

            var card = SoftUi.Node("Dialog", canvasGO.transform);   // после затемнения → поверх него
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(SoftMetrics.DialogWidth, 0f);
            const int blur = 24;
            var shadow = SoftUi.Layer(card, "Shadow", SoftSprites.Shadow(SoftMetrics.PanelRadius, blur), ThemeRole.ShadowFloat);
            shadow.rectTransform.offsetMin = new Vector2(-blur, -blur - 10f);
            shadow.rectTransform.offsetMax = new Vector2(blur, blur - 10f);
            SoftUi.Layer(card, "Fill", SoftSprites.Rounded(SoftMetrics.PanelRadius), ThemeRole.Panel).raycastTarget = true;
            var v = card.gameObject.AddComponent<VerticalLayoutGroup>();
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var body = SoftUi.Node("Body", card);
            var bv = body.gameObject.AddComponent<VerticalLayoutGroup>();
            bv.padding = new RectOffset(22, 22, 20, 8);
            bv.spacing = 8f;
            bv.childControlWidth = true; bv.childControlHeight = true;
            bv.childForceExpandWidth = true; bv.childForceExpandHeight = false;
            SoftUi.Label(body, title ?? "", SoftMetrics.TitleM, ThemeRole.Txt, bold: true).gameObject.name = "Title";
            if (!string.IsNullOrEmpty(message))
                SoftUi.Label(body, message, SoftMetrics.BodySize, ThemeRole.Txt).gameObject.name = "Message";

            var footer = SoftUi.Node("Footer", card);
            var ah = footer.gameObject.AddComponent<HorizontalLayoutGroup>();
            ah.padding = new RectOffset(22, 22, 14, 18);
            ah.spacing = 8f;
            ah.childAlignment = TextAnchor.MiddleRight;
            ah.childControlWidth = true; ah.childControlHeight = true;
            ah.childForceExpandWidth = false; ah.childForceExpandHeight = false;
            return footer;
        }

        static GameObject AddFooterButton(Transform footer, string label, SoftButtonKind kind, Action onClick)
        {
            var b = SoftUi.Button(footer, label, onClick, kind);
            b.gameObject.name = $"Btn_{label}";
            return b.gameObject;
        }
    }
}
