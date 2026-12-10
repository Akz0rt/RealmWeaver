using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Notes.Rendering;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Рамка мастера «9 шагов» (устройство dice20): заголовок с «Начать заново», полоса
    /// шагов, заголовок шага, прокручиваемое тело, прибитая снизу плашка «← Назад / Далее · шаг →» и
    /// строка «Осталось выбрать…». Что выбрано и куда можно — решает WizardFlow (чистый слой).</summary>
    public class WizardShell : MonoBehaviour
    {
        const float HeaderHeight = 92f;
        const float BottomHeight = 64f;
        const float MissingHeight = 24f;
        const float SideMargin = 24f;
        const float MaxBodyWidth = 960f;

        readonly IWizardStep[] steps = new IWizardStep[WizardFlow.StepCount];
        WizardContext ctx;
        Action onFinished;
        string rulesError;
        int step;

        // Прокрутка переживает перестройку того же шага: клик по карточке внизу не должен
        // отбрасывать к началу страницы.
        RectTransform contentRt;       // колонка, в которую строят шаги
        RectTransform scrollContent;   // то, что двигает ScrollRect
        float keepScrollY = -1f;
        int keepScrollFrames;

        public static WizardShell Build(Transform parent, CharacterFile file, Action onFinished)
        {
            var go = new GameObject("WizardShell", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

            var shell = go.AddComponent<WizardShell>();
            shell.onFinished = onFinished;
            RulesData rules = null;
            try { rules = SheetRulesSource.Rules; }
            catch (Exception ex) { shell.rulesError = ex.Message; }
            shell.ctx = new WizardContext { File = file, Rules = rules };
            shell.ctx.Rebuild = shell.RebuildKeepScroll;
            shell.ctx.Confirm = shell.Confirm;
            shell.ctx.Tell = (title, text) => SoftDialog.Tell(shell, title, text);
            shell.ctx.GoTo = shell.GoTo;
            shell.ctx.RefreshFrame = shell.RefreshFrame;
            shell.steps[0] = new StepClass();
            shell.steps[1] = new StepRace();
            shell.steps[2] = new StepBackground();
            shell.steps[3] = new StepAbilities();
            shell.steps[4] = new StepSkills();
            shell.steps[5] = new StepProficiencies();
            shell.steps[6] = new StepEquipment();
            shell.steps[7] = new StepBiography();
            shell.steps[8] = new StepReview();
            // «Доделать в мастере» с листа: начать с первого незаполненного шага, а не с класса.
            if (rules != null && !string.IsNullOrEmpty(file?.ClassId))
                shell.step = WizardFlow.FirstIncomplete(file, rules);
            shell.Rebuild();
            return shell;
        }

        void Confirm(string title, string text, string yes, Action onYes)
        {
            // Окно SoftUi: кнопка подписана по делу и красная — всё, о чём мастер спрашивает, стирает
            // выборы без возврата. Ответ может прийти, когда рамки уже нет: проверяем, что она жива.
            SoftDialog.Ask(this, title, text, yes, ok =>
            {
                if (this == null || !ok) return;
                onYes?.Invoke();
            }, danger: true);
        }

        void RebuildKeepScroll()
        {
            if (scrollContent != null) { keepScrollY = scrollContent.anchoredPosition.y; keepScrollFrames = 2; }
            Rebuild();
        }

        void GoTo(int next)
        {
            step = Mathf.Clamp(next, 0, WizardFlow.StepCount - 1);
            keepScrollY = -1f;
            Rebuild();
        }

        void LateUpdate()
        {
            // Высота содержимого известна только после раскладки — восстанавливаем через кадр.
            if (keepScrollFrames <= 0 || scrollContent == null) return;
            if (--keepScrollFrames == 0 && keepScrollY >= 0f)
                scrollContent.anchoredPosition = new Vector2(scrollContent.anchoredPosition.x, keepScrollY);
        }

        void Rebuild()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i).gameObject;
                child.transform.SetParent(null, false);
                Destroy(child);
            }

            BuildHeader();
            contentRt = BuildBody();

            if (ctx.Rules == null)
            {
                SoftUi.Label(contentRt, "Справочник правил не загрузился, собирать персонажа не из чего:\n" + rulesError,
                    SoftMetrics.BodySize, ThemeRole.Danger);
                return;
            }

            SoftUi.Label(contentRt, $"ШАГ {step + 1} ИЗ {WizardFlow.StepCount}", SoftMetrics.CaptionSize, ThemeRole.Mut, bold: true);
            SoftUi.Title(contentRt, WizardFlow.Titles[step], 22);
            SoftUi.Paragraph(contentRt, WizardFlow.Phrases[step]);
            steps[step].Build(contentRt, ctx);

            BuildBottom(WizardFlow.Missing(ctx.File, ctx.Rules, step));
        }

        // ── Шапка: заголовок, «Начать заново», полоса шагов ──────────────────────────────────

        void BuildHeader()
        {
            var bar = Node(transform, "Header");
            bar.anchorMin = new Vector2(0f, 1f); bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(0.5f, 1f);
            bar.sizeDelta = new Vector2(-2 * SideMargin, HeaderHeight);
            bar.anchoredPosition = new Vector2(0f, -8f);
            var v = bar.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = 8f;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;

            var top = Node(bar, "Top");
            var h = top.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            var title = SoftUi.Title(top, "Создание персонажа", 20);
            SoftUi.LayoutOf(title.gameObject).flexibleWidth = 1f;
            if (ctx.Rules != null)
                SoftUi.Button(top, "↺ Начать заново", AskRestart);

            if (ctx.Rules == null) return;
            var strip = Node(bar, "Steps");
            var sh = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
            sh.spacing = 6f;
            sh.childControlWidth = true; sh.childControlHeight = true;
            sh.childForceExpandWidth = true; sh.childForceExpandHeight = true;
            SoftUi.LayoutOf(strip.gameObject).preferredHeight = SoftMetrics.ControlHeight;

            for (int i = 0; i < WizardFlow.StepCount; i++)
            {
                int target = i;
                bool canOpen = WizardFlow.CanOpen(ctx.File, ctx.Rules, i);
                bool done = i != step && canOpen && WizardFlow.Missing(ctx.File, ctx.Rules, i).Count == 0;
                string label = i == step ? $"{i + 1} · {WizardFlow.Names[i]}" : done ? $"{i + 1} √" : $"{i + 1}";
                var b = SoftUi.Button(strip, label, () => GoTo(target), canOpen || i == step);
                SoftUi.LayoutOf(b.gameObject).flexibleWidth = i == step ? 4f : 1f;
                if (i == step) { SoftUi.SetFill(b, ThemeRole.Selected); SoftUi.SetInk(b, ThemeRole.OnSelected); }
                else if (done) SoftUi.SetInk(b, ThemeRole.Txt);
            }
        }

        void AskRestart()
        {
            Confirm("Начать заново?", "Все выборы этого персонажа сотрутся. Вернуть их будет нечем.", "Начать заново", () =>
            {
                var f = ctx.File;
                string rulesId = f.RulesId;
                // Тот же объект, а не новый: на него держит ссылку экран части игрока (путь, снимок).
                var fresh = new CharacterFile { RulesId = rulesId };
                Newtonsoft.Json.JsonConvert.PopulateObject(
                    Newtonsoft.Json.JsonConvert.SerializeObject(fresh), f,
                    new Newtonsoft.Json.JsonSerializerSettings { ObjectCreationHandling = Newtonsoft.Json.ObjectCreationHandling.Replace });
                GoTo(0);
            });
        }

        // ── Тело ────────────────────────────────────────────────────────────────────────────

        RectTransform BuildBody()
        {
            var scrollRt = Node(transform, "Body");
            scrollRt.anchorMin = Vector2.zero; scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(SideMargin, BottomHeight + MissingHeight);
            scrollRt.offsetMax = new Vector2(-SideMargin, -(HeaderHeight + 16f));
            var scroll = scrollRt.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false; scroll.vertical = true;
            scroll.scrollSensitivity = 30f;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            var viewport = Node(scrollRt, "Viewport");
            viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero; viewport.offsetMax = Vector2.zero;
            viewport.gameObject.AddComponent<RectMask2D>();
            ThemeService.Tag(viewport.gameObject.AddComponent<Image>(), ThemeRole.Bg, 0f);   // ловит колесо
            scroll.viewport = viewport;

            var content = Node(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f); content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            var outer = content.gameObject.AddComponent<VerticalLayoutGroup>();
            outer.childAlignment = TextAnchor.UpperCenter;
            outer.padding = new RectOffset(0, 12, 8, 24);
            outer.childControlWidth = true; outer.childControlHeight = true;
            outer.childForceExpandWidth = false; outer.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = content;

            // Колонка не шире MaxBodyWidth, по центру: на широком мониторе карточки не растягиваются,
            // на узком — сужаются вместе с окном (раскладка ужимает от preferred к min = 0).
            var column = Node(content, "Column");
            var le = column.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = MaxBodyWidth;
            var vlg = column.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = SoftMetrics.FieldGap;
            vlg.childControlWidth = true; vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
            scrollContent = content;
            return column;
        }

        // ── Низ: «Осталось выбрать…» и «← Назад / Далее · шаг →» ─────────────────────────────

        void RefreshFrame()
        {
            if (ctx.Rules == null) return;
            foreach (var name in new[] { "Header", "Bottom", "Missing" })
            {
                var old = transform.Find(name);
                if (old == null) continue;
                old.SetParent(null, false);
                Destroy(old.gameObject);
            }
            BuildHeader();
            BuildBottom(WizardFlow.Missing(ctx.File, ctx.Rules, step));
        }

        void BuildBottom(List<string> missing)
        {
            if (missing.Count > 0)
            {
                var line = SoftUi.Label(transform, "Осталось выбрать: " + string.Join(", ", missing),
                    SoftMetrics.SmallSize, ThemeRole.Mut, anchor: TextAnchor.MiddleCenter);
                line.gameObject.name = "Missing";
                var lrt = line.rectTransform;
                lrt.anchorMin = new Vector2(0f, 0f); lrt.anchorMax = new Vector2(1f, 0f);
                lrt.pivot = new Vector2(0.5f, 0f);
                lrt.sizeDelta = new Vector2(-2 * SideMargin, MissingHeight);
                lrt.anchoredPosition = new Vector2(0f, BottomHeight);
            }

            var bar = Node(transform, "Bottom");
            bar.anchorMin = new Vector2(0.5f, 0f); bar.anchorMax = new Vector2(0.5f, 0f);
            bar.pivot = new Vector2(0.5f, 0f);
            bar.anchoredPosition = new Vector2(0f, 14f);
            var h = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 8f;
            h.padding = new RectOffset(6, 6, 6, 6);
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            SoftUi.Plate(bar.gameObject, ThemeRole.Elev, SoftMetrics.CardRadius);
            var fit = bar.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            SoftUi.Button(bar, "← Назад", () => GoTo(step - 1), step > 0);
            bool last = step == WizardFlow.StepCount - 1;
            string label = last ? "Создать персонажа" : $"Далее · {WizardFlow.Names[step + 1]} →";
            var next = SoftUi.Button(bar, label, () =>
            {
                if (last) onFinished?.Invoke();
                else GoTo(step + 1);
            }, SoftButtonKind.Primary);
            SoftUi.SetEnabled(next, ctx.Rules != null && missing.Count == 0);
        }

        static RectTransform Node(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }
    }
}
