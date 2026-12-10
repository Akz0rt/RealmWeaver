using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace WorldGen.Rendering.Theme
{
    /// <summary>
    /// Окно вопроса SoftUi (design-system/components/Dialog): затемнение scrim, карточка 420 со
    /// скруглением 16 и мягкой тенью, заголовок-вопрос (20), текст о последствиях, необязательное
    /// «Подробнее», кнопки справа. Кнопка подтверждения подписана ПО ДЕЛУ («Сменить класс»), а не
    /// общим «Удалить», как у ConfirmDialog части ДМ.
    ///
    /// Живёт в корневом холсте того, кто спросил (своя Canvas с overrideSorting 31000): так оно
    /// наследует масштаб экрана. 31000 — ниже ConfirmDialog (32000): если ответ на вопрос кончится
    /// ошибкой, рассказ о ней должен лечь поверх, а не под.
    ///
    /// Esc — первая кнопка (отказ). Enter — последняя, но только если она не опасная: необратимое
    /// подтверждается мышью. После перезагрузки домена в Play ответы теряются — окно, у которого
    /// нет ответа, убирает себя само, а не держит экран.
    /// </summary>
    public static class SoftDialog
    {
        public struct Choice
        {
            public string Label;
            public SoftButtonKind Kind;
            public Action OnPick;
            public Choice(string label, SoftButtonKind kind, Action onPick) { Label = label; Kind = kind; OnPick = onPick; }
        }

        static GameObject active;

        /// <summary>Окно открыто: экранам, у которых своя Esc, — не реагировать на неё в этот кадр.</summary>
        public static bool IsOpen => active != null;

        /// <summary>Вопрос «Отмена / {yes}». danger — подтверждение красным (необратимое).</summary>
        public static void Ask(Component anchor, string title, string text, string yes, Action<bool> onAnswer,
                               bool danger = false, string more = null, string no = "Отмена")
        {
            Show(anchor, title, text, more,
                new Choice(no, SoftButtonKind.Normal, () => onAnswer?.Invoke(false)),
                new Choice(yes, danger ? SoftButtonKind.Danger : SoftButtonKind.Primary, () => onAnswer?.Invoke(true)));
        }

        /// <summary>Сообщение с одной кнопкой «Ок».</summary>
        public static void Tell(Component anchor, string title, string text, Action onOk = null, string more = null)
        {
            Show(anchor, title, text, more, new Choice("Ок", SoftButtonKind.Primary, onOk));
        }

        /// <summary>Общий случай: кнопки слева направо (например, «Отмена», «Не сохранять», «Сохранить»).</summary>
        public static GameObject Show(Component anchor, string title, string text, string more, params Choice[] choices)
        {
            var own = anchor != null ? anchor.GetComponentInParent<Canvas>() : null;
            if (own == null)
            {
                Debug.LogError($"SoftDialog: «{title}» — не найден холст у {anchor}, окно не показано.");
                return null;
            }
            Close();

            var rootRt = SoftUi.Node("SoftDialog", own.rootCanvas.transform);
            SoftUi.Stretch(rootRt);
            var canvas = rootRt.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 31000;
            rootRt.gameObject.AddComponent<GraphicRaycaster>();
            active = rootRt.gameObject;

            // Затемнение ловит клики и не закрывает окно: ответ должен быть явным.
            var scrim = rootRt.gameObject.AddComponent<Image>();
            ThemeService.Tag(scrim, ThemeRole.Scrim);
            scrim.raycastTarget = true;

            var card = SoftUi.Node("Dialog", rootRt);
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
            SoftUi.Label(body, title, SoftMetrics.TitleM, ThemeRole.Txt, bold: true);
            if (!string.IsNullOrEmpty(text)) SoftUi.Label(body, text, SoftMetrics.BodySize, ThemeRole.Txt);
            if (!string.IsNullOrEmpty(more))
            {
                var moreText = SoftUi.Label(body, more, SoftMetrics.SmallSize, ThemeRole.Mut);
                moreText.gameObject.SetActive(false);
                var row = SoftUi.Node("MoreRow", body);
                var rh = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                rh.childControlWidth = true; rh.childControlHeight = true;
                rh.childForceExpandWidth = false; rh.childForceExpandHeight = false;
                row.SetSiblingIndex(moreText.transform.GetSiblingIndex());
                Button toggle = null;
                toggle = SoftUi.Button(row, "Подробнее", () =>
                {
                    bool show = !moreText.gameObject.activeSelf;
                    moreText.gameObject.SetActive(show);
                    toggle.GetComponentInChildren<Text>().text = show ? "Скрыть подробности" : "Подробнее";
                }, SoftButtonKind.Ghost);
            }

            var actions = SoftUi.Node("Actions", card);
            var ah = actions.gameObject.AddComponent<HorizontalLayoutGroup>();
            ah.padding = new RectOffset(22, 22, 14, 18);
            ah.spacing = 8f;
            ah.childAlignment = TextAnchor.MiddleRight;
            ah.childControlWidth = true; ah.childControlHeight = true;
            ah.childForceExpandWidth = false; ah.childForceExpandHeight = false;

            var keys = rootRt.gameObject.AddComponent<SoftDialogKeys>();
            Action first = null, last = null;
            bool lastDanger = false;
            for (int i = 0; i < choices.Length; i++)
            {
                var ch = choices[i];
                Action pick = () => { Close(); ch.OnPick?.Invoke(); };
                SoftUi.Button(actions, ch.Label, pick, ch.Kind);
                if (i == 0) first = pick;
                last = pick;
                lastDanger = ch.Kind == SoftButtonKind.Danger;
            }
            keys.Init(first, lastDanger ? null : last);
            return active;
        }

        public static void Close()
        {
            if (active == null) return;
            active.SetActive(false);   // сразу, а не в конце кадра: затемнение не должно пережить ответ
            UnityEngine.Object.Destroy(active);
            active = null;
        }
    }

    /// <summary>Клавиши окна вопроса и самоуборка после перезагрузки домена.</summary>
    public class SoftDialogKeys : MonoBehaviour
    {
        Action cancel, confirm;
        bool armed;

        public void Init(Action cancel, Action confirm)
        {
            this.cancel = cancel; this.confirm = confirm;
            armed = true;
        }

        void Update()
        {
            // После перезагрузки домена делегаты пусты, а флаг сброшен — окно без ответа не должно
            // держать экран под затемнением.
            if (!armed || cancel == null) { Destroy(gameObject); return; }
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.escapeKey.wasPressedThisFrame) cancel();
            else if (confirm != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) confirm();
        }
    }
}
