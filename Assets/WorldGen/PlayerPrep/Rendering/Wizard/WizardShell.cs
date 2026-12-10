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
        // Шапка и низ мастера — по общим частям макета (_parts/WizHead 140, _parts/WizFoot 72).
        const float HeaderHeight = 140f;
        const float StepsHeight = 36f;
        const float BottomHeight = 72f;
        const float PadX = 32f;

        /// <summary>Подсказка справа в шапке (WizHead hint) — только там, где она что-то сообщает.</summary>
        static readonly string[] HeaderHints =
        {
            "Смена класса сбросит часть выборов — спросим перед сменой", "", "", "", "", "", "",
            "Все поля необязательны", "Нажмите блок, чтобы вернуться к шагу",
        };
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

            // Номер шага и заголовок — в шапке (WizHead); здесь остаётся одна поясняющая фраза.
            SoftUi.Paragraph(contentRt, WizardFlow.Phrases[step]);
            steps[step].Build(contentRt, ctx);

            BuildBottom(WizardFlow.Missing(ctx.File, ctx.Rules, step));
        }

        // ── Шапка: заголовок, «Начать заново», полоса шагов ──────────────────────────────────

        /// <summary>Шапка мастера (WizHead): spine 140. Ряд — «← К списку», «Шаг N из 9» над заголовком шага
        /// 34, справа подсказка шага и «↺ Начать заново»; под ним полоса шагов rw-steps: пройденные —
        /// SpineText, текущий — вкладка цвета фона со скруглёнными верхними углами, закрытые — бледнее.</summary>
        void BuildHeader()
        {
            var bar = Node(transform, "Header");
            bar.anchorMin = new Vector2(0f, 1f); bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(0.5f, 1f);
            bar.sizeDelta = new Vector2(0f, HeaderHeight);
            bar.anchoredPosition = Vector2.zero;
            ThemeService.Tag(bar.gameObject.AddComponent<Image>(), ThemeRole.Spine);
            var v = bar.gameObject.AddComponent<VerticalLayoutGroup>();
            v.childAlignment = TextAnchor.LowerLeft;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;

            var top = Node(bar, "Top");
            var h = top.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset((int)PadX, (int)PadX, 0, 14);
            h.spacing = 16f;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.LowerLeft;
            SoftUi.LayoutOf(top.gameObject).flexibleHeight = 1f;

            var back = SoftUi.Button(top, "← К списку", AskBackToList, SoftButtonKind.Ghost);
            SoftUi.SetInk(back, ThemeRole.SpineMuted);

            var titles = Node(top, "Titles");
            var tv = titles.gameObject.AddComponent<VerticalLayoutGroup>();
            tv.spacing = 2f;
            tv.padding = new RectOffset(12, 0, 0, 0);
            tv.childControlWidth = true; tv.childControlHeight = true;
            tv.childForceExpandWidth = false; tv.childForceExpandHeight = false;
            if (ctx.Rules != null)
                SoftUi.Label(titles, $"Шаг {step + 1} из {WizardFlow.StepCount}", 15, ThemeRole.SpineHeading);
            SoftUi.Label(titles, ctx.Rules != null ? WizardFlow.Titles[step] : "Создание персонажа",
                SoftMetrics.TitleXL, ThemeRole.SpineText, bold: true);

            var spacer = Node(top, "Spacer");
            SoftUi.LayoutOf(spacer.gameObject).flexibleWidth = 1f;
            if (ctx.Rules != null && !string.IsNullOrEmpty(HeaderHints[step]))
                SoftUi.Label(top, HeaderHints[step], SoftMetrics.SmallSize, ThemeRole.SpineMuted);
            if (ctx.Rules != null)
            {
                var restart = SoftUi.Button(top, "↺ Начать заново", AskRestart, SoftButtonKind.Ghost);
                SoftUi.SetInk(restart, ThemeRole.SpineMuted);
            }

            if (ctx.Rules == null) return;
            var strip = Node(bar, "Steps");
            var sh = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
            sh.padding = new RectOffset((int)PadX, (int)PadX, 0, 0);
            sh.spacing = 2f;
            sh.childAlignment = TextAnchor.LowerLeft;
            sh.childControlWidth = true; sh.childControlHeight = true;
            sh.childForceExpandWidth = false; sh.childForceExpandHeight = true;
            SoftUi.LayoutOf(strip.gameObject).preferredHeight = StepsHeight;

            for (int i = 0; i < WizardFlow.StepCount; i++)
            {
                int target = i;
                bool current = i == step;
                bool canOpen = WizardFlow.CanOpen(ctx.File, ctx.Rules, i);
                bool done = !current && canOpen && WizardFlow.Missing(ctx.File, ctx.Rules, i).Count == 0;
                BuildStepTab(strip, $"{i + 1} · {WizardFlow.Names[i]}", current, done, canOpen,
                    () => GoTo(target));
            }
        }

        /// <summary>Вкладка шага (rw-step). Текущая — заливка цвета фона экрана, верхние углы 10.</summary>
        static void BuildStepTab(Transform strip, string label, bool current, bool done, bool canOpen, Action onClick)
        {
            var rt = Node(strip, "Step_" + label);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            int px = current ? 14 : 12;
            h.padding = new RectOffset(px, px, 8, 8);
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = true;
            h.childAlignment = TextAnchor.MiddleCenter;
            Image fill;
            if (current)
            {
                // скругление 10 со всех сторон, нижние углы закрыты прямоугольником — вкладка
                // сливается с фоном тела мастера
                fill = SoftUi.Plate(rt.gameObject, ThemeRole.Bg, 10);
                var square = SoftUi.Layer(rt, "Square", null, ThemeRole.Bg);
                square.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            }
            else
            {
                fill = rt.gameObject.AddComponent<Image>();
                ThemeService.Tag(fill, ThemeRole.Spine, 0f);   // прозрачная, но ловит нажатие
            }
            var ink = current ? ThemeRole.Txt : done ? ThemeRole.SpineText : ThemeRole.SpineMuted;
            var text = SoftUi.Label(rt, label, SoftMetrics.BodySize, ink, bold: current);
            if (!current && !canOpen) ThemeService.Tag(text, ink, 0.55f);
            if (current || !canOpen) return;
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = fill;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => onClick());
        }

        void AskBackToList()
        {
            var root = PlayerPrepScreenController.Instance;
            if (root == null) return;
            root.AskBeforeLeaving("Вернуться к списку листов?", root.BackToList);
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
            scrollRt.offsetMin = new Vector2(SideMargin, BottomHeight);
            scrollRt.offsetMax = new Vector2(-SideMargin, -HeaderHeight);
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
            foreach (var name in new[] { "Header", "Bottom" })
            {
                var old = transform.Find(name);
                if (old == null) continue;
                old.SetParent(null, false);
                Destroy(old.gameObject);
            }
            BuildHeader();
            BuildBottom(WizardFlow.Missing(ctx.File, ctx.Rules, step));
        }

        /// <summary>Низ мастера (WizFoot): полоса 72 цвета фона с линией сверху. Слева тихая «← Назад»,
        /// справа — чего не хватает (приглушённо) и крупная «Далее · …»: главная, когда шаг полон, иначе
        /// обычная и выключенная.</summary>
        void BuildBottom(List<string> missing)
        {
            var bar = Node(transform, "Bottom");
            bar.anchorMin = new Vector2(0f, 0f); bar.anchorMax = new Vector2(1f, 0f);
            bar.pivot = new Vector2(0.5f, 0f);
            bar.sizeDelta = new Vector2(0f, BottomHeight);
            bar.anchoredPosition = Vector2.zero;
            ThemeService.Tag(bar.gameObject.AddComponent<Image>(), ThemeRole.Bg);
            var line = Node(bar, "Line");
            line.anchorMin = new Vector2(0f, 1f); line.anchorMax = new Vector2(1f, 1f);
            line.pivot = new Vector2(0.5f, 1f);
            line.sizeDelta = new Vector2(0f, 1f);
            ThemeService.Tag(line.gameObject.AddComponent<Image>(), ThemeRole.Border);
            line.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            var h = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 16f;
            h.padding = new RectOffset((int)PadX, (int)PadX, 0, 0);
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;

            SoftUi.Button(bar, "← Назад", () => GoTo(step - 1), SoftButtonKind.Ghost);
            if (step == 0) SoftUi.SetEnabled(bar.GetChild(bar.childCount - 1).GetComponent<Button>(), false);

            string left = missing.Count > 0 ? "Осталось выбрать: " + string.Join(", ", missing) : "";
            var leftText = SoftUi.Label(bar, left, SoftMetrics.BodySize, ThemeRole.Mut, anchor: TextAnchor.MiddleRight);
            leftText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SoftUi.LayoutOf(leftText.gameObject).flexibleWidth = 1f;

            bool last = step == WizardFlow.StepCount - 1;
            bool ready = ctx.Rules != null && missing.Count == 0;
            string label = last ? "Создать персонажа" : $"Далее · {WizardFlow.Names[step + 1]} →";
            var next = SoftUi.MakeLarge(SoftUi.Button(bar, label, () =>
            {
                if (last) onFinished?.Invoke();
                else GoTo(step + 1);
            }, ready ? SoftButtonKind.Primary : SoftButtonKind.Normal));
            SoftUi.SetEnabled(next, ready);
        }

        static RectTransform Node(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }
    }
}
