using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;
using WorldGen.PlayerPrep.Data;

namespace WorldGen.PlayerPrep.Rendering
{
    /// <summary>Панель плана прокачки: таблица 1–20 своего класса поверх листа. Здесь игрок намечает
    /// подкласс, черты и прибавки — в том числе на уровни, до которых ещё не дорос.
    ///
    /// НИ ОДНОГО ПРАВИЛА ЗДЕСЬ НЕТ. Что можно выбрать (LevelChoiceOps.FeatOptions), что при этом
    /// происходит с файлом (ChooseSubclass/ChooseFeat/ChooseAsi/Clear), где потолок характеристики и
    /// какие прибавки уже действуют (SheetMath.AbilityTotal) — всё в чистом слое и всё под
    /// самопроверками. Панель только показывает и зовёт.
    ///
    /// СВОЙ ХОЛСТ, sortingOrder 30500 — выше экранов игрока (те рисуются на 0), но НИЖЕ вопроса о
    /// несохранённом (31000) и ConfirmDialog (32000). Порядок именно такой, потому что из-под панели
    /// можно уйти обеими дорогами: «Закрыть» ведёт к пересчёту листа, а тот показывает ошибки через
    /// ConfirmDialog. Ляг мы выше — рассказ об ошибке оказался бы под панелью, из-за которой появился.
    ///
    /// ПОДЛОЖКА ПЕРЕХВАТЫВАЕТ НАЖАТИЯ и не закрывает панель. Без Button на подложке кнопки листа,
    /// накрытые панелью, остались бы живыми: «Сохранить» под таблицей нажимался бы вслепую. А
    /// закрывать по щелчку мимо нельзя: игрок выбирает характеристики в два нажатия, и промах между
    /// ними стоил бы ему всего выбора. Дверь одна и подписана — «Закрыть».</summary>
    public class LevelPlanView : MonoBehaviour
    {
        /// <summary>Имя корневого объекта. Константа, потому что DismissStranded ищет панель ПО ИМЕНИ:
        /// после перезагрузки домена имя — единственная уцелевшая зацепка. Тот же приём и по той же
        /// причине, что у UnsavedChangesPrompt.CanvasName.</summary>
        const string CanvasName = "PlayerLevelPlanCanvas";

        static GameObject activeGO;

        /// <summary>Выдвижная панель справа на всю высоту (макет p08: 620 на экране 1440 — на холсте
        /// шириной 1920 это ≈ 820).</summary>
        const float PanelWidth = 820f;
        const float HeadHeight = 112f;
        const float RowHeight = 34f;
        const float LevelWidth = 62f;
        const float ChoiceWidth = 280f;

        /// <summary>Заведомо больше любой строки панели — та же уловка и по той же причине, что
        /// SheetView.StretchWidth: вертикальная раскладка отдаёт ребёнку Clamp(ширина колонки, min,
        /// preferred), поэтому строка с таким preferred получает ровно ширину колонки, а не ширину
        /// текста, который в неё положили.</summary>
        const float StretchWidth = 4000f;

        
        static readonly ThemeRole? PanelFill = ThemeRole.Panel;
        static readonly ThemeRole? RowFill = ThemeRole.Elev;
        // Мягкий акцент, а не Selected: на тёмном Selected обычный текст строки (Txt/Mut) не читается.
        static readonly ThemeRole? HighlightFill = ThemeRole.AccentSoft;
        static readonly ThemeRole? Accent = ThemeRole.Accent;
        // Те же два цвета, что у листа (SheetView.Muted/Faint), и это СОЗНАТЕЛЬНАЯ копия: цвет — не
        // правило, а вид, и таскать его через чужой публичный API ради двух чисел незачем. Разойдись
        // они — панель и лист просто станут разными на глаз, а не начнут считать по-разному.
        static readonly ThemeRole? Muted = ThemeRole.Mut;
        static readonly ThemeRole? Faint = ThemeRole.Disabled;

        CharacterFile file;
        RulesData rules;
        Action onClosed;

        /// <summary>Уровень, чью строку подсветить (0 — никакую). Ставится после «Повысить уровень»:
        /// без подсветки игрок, поднявшийся на 4 уровень, ищет свою строку среди двадцати одинаковых.</summary>
        int highlight;

        /// <summary>Уровень, чей список вариантов сейчас раскрыт, либо 0. Раскрыт ровно один: два
        /// списка по двадцать строк каждый превратили бы таблицу в простыню.</summary>
        int openLevel;

        /// <summary>Характеристики, отмеченные в дороге «Повысить характеристики», пока игрок не нажал
        /// «Готово». ДО нажатия в файле не меняется ничего: выбор из двух шагов, и записывать его
        /// после первого значило бы записать половину.</summary>
        readonly List<string> asiPick = new List<string>();

        Transform content;

        /// <summary>Убирает панель, до которой не дотянется ни один живой обработчик. Зовётся из
        /// PlayerPrepScreenController.Awake рядом с ConfirmDialog.DismissStranded и
        /// UnsavedChangesPrompt.DismissStranded — и ровно по той же причине: перезагрузка домена в
        /// режиме Play (обычная перекомпиляция при возврате фокуса окну) стирает и статическое поле
        /// activeGO, и все runtime-подписки кнопок, а холст остаётся жить. Осталась бы затемняющая
        /// подложка, глотающая нажатия поверх всей сцены, и убрать её было бы нечем.</summary>
        public static void DismissStranded()
        {
            if (activeGO == null) activeGO = GameObject.Find(CanvasName);
            if (activeGO == null) return;
            // SetActive(false) ДО отложенного Destroy: подложка перестаёт закрывать экран в этом
            // кадре, а не в конце его.
            activeGO.SetActive(false);
            UnityEngine.Object.Destroy(activeGO);
            activeGO = null;
        }

        /// <summary>Открыть панель. onClosed зовётся ровно один раз, панель к этому мигу уже
        /// уничтожена — чтобы обработчик мог показать поверх себя что угодно.
        ///
        /// Справочник передаётся снаружи, а не читается здесь: у листа он уже прочитан и, если не
        /// прочитался, разговор об этом ведёт лист. Второе чтение здесь означало бы второе место, где
        /// объясняют непрочитанный справочник.</summary>
        public static LevelPlanView Open(CharacterFile file, RulesData rules, int highlightLevel, Action onClosed)
        {
            if (activeGO != null) UnityEngine.Object.Destroy(activeGO);

            var canvasGO = new GameObject(CanvasName,
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30500;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            activeGO = canvasGO;

            var view = canvasGO.AddComponent<LevelPlanView>();
            view.file = file;
            view.rules = rules;
            view.highlight = highlightLevel;
            // Подсвеченная строка сразу и раскрыта: панель после «Повысить уровень» открывается ради
            // одного-единственного выбора, и заставлять игрока искать и нажимать ту самую строку
            // значит открыть её зря. На уровне без ячейки выбора это ничего не раскрывает (см. Rebuild).
            view.openLevel = highlightLevel;
            view.onClosed = onClosed;
            view.BuildChrome();
            view.Rebuild();
            return view;
        }

        // ── Обвязка ──────────────────────────────────────────────────────────────

        void BuildChrome()
        {
            // Button без слушателя — тот же приём, что у ConfirmDialog и UnsavedChangesPrompt: глотает
            // нажатия, не делая ничего.
            var backdrop = NewRect(transform, "Backdrop", typeof(Image), typeof(Button));
            backdrop.anchorMin = Vector2.zero;
            backdrop.anchorMax = Vector2.one;
            backdrop.offsetMin = Vector2.zero;
            backdrop.offsetMax = Vector2.zero;
            ThemeService.Tag(backdrop.GetComponent<Image>(), ThemeRole.Scrim);

            var panel = NewRect(transform, "Plan", typeof(Image));
            panel.anchorMin = new Vector2(1f, 0f);
            panel.anchorMax = new Vector2(1f, 1f);
            panel.pivot = new Vector2(1f, 0.5f);
            panel.sizeDelta = new Vector2(PanelWidth, 0f);
            panel.anchoredPosition = Vector2.zero;
            // Своя заливка панели прозрачна (ловит клики, чтобы они не закрывали план): дети рисуются
            // поверх родителя, поэтому тень — первым слоем, а поверхность — слоем за ней.
            ThemeService.Tag(panel.GetComponent<Image>(), PanelFill.Value, 0f);
            const int blur = 24;
            var shadow = SoftUi.Layer(panel, "Shadow", SoftSprites.Shadow(0, blur), ThemeRole.ShadowFloat);
            shadow.rectTransform.offsetMin = new Vector2(-blur, -blur);
            shadow.rectTransform.offsetMax = new Vector2(0f, blur);
            SoftUi.Layer(panel, "Fill", null, PanelFill.Value);

            // Шапка: надзаголовок «План прокачки», «Класс · уровни 1–20», пояснение; справа «Закрыть».
            var cls = rules == null || file == null ? null : rules.Classes.FirstOrDefault(c => c.Id == file.ClassId);
            var head = NewRect(panel, "Head", typeof(VerticalLayoutGroup));
            head.anchorMin = new Vector2(0f, 1f);
            head.anchorMax = new Vector2(1f, 1f);
            head.pivot = new Vector2(0.5f, 1f);
            head.offsetMin = new Vector2(24f, -HeadHeight);
            head.offsetMax = new Vector2(-180f, -22f);
            var hv = head.GetComponent<VerticalLayoutGroup>();
            hv.spacing = 2f;
            hv.childControlWidth = true; hv.childControlHeight = true;
            hv.childForceExpandWidth = true; hv.childForceExpandHeight = false;
            SoftUi.Label(head, "План прокачки", 15, ThemeRole.Accent);
            SoftUi.Label(head, cls == null ? "Уровни 1–20" : $"{cls.Name} · уровни 1–20", SoftMetrics.TitleL, ThemeRole.Txt, bold: true);
            SoftUi.Label(head, "Выборы сохраняются в листе и применяются при «Повысить уровень».",
                SoftMetrics.SmallSize, ThemeRole.Mut);

            var rule = NewRect(panel, "Rule", typeof(Image));
            rule.anchorMin = new Vector2(0f, 1f);
            rule.anchorMax = new Vector2(1f, 1f);
            rule.pivot = new Vector2(0.5f, 1f);
            rule.sizeDelta = new Vector2(0f, 1f);
            rule.anchoredPosition = new Vector2(0f, -HeadHeight - 8f);
            ThemeService.Tag(rule.GetComponent<Image>(), ThemeRole.Border);

            var close = SoftUi.Button(panel, "Закрыть", Close);
            var closeRt = (RectTransform)close.transform;
            closeRt.anchorMin = new Vector2(1f, 1f);
            closeRt.anchorMax = new Vector2(1f, 1f);
            closeRt.pivot = new Vector2(1f, 1f);
            closeRt.anchoredPosition = new Vector2(-24f, -22f);
            closeRt.sizeDelta = new Vector2(120f, SoftMetrics.ControlHeight);

            var scrollRt = NewRect(panel, "Body", typeof(ScrollRect));
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(12f, 12f);
            scrollRt.offsetMax = new Vector2(-12f, -(HeadHeight + 16f));
            var scroll = scrollRt.GetComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 30f;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            var viewport = NewRect(scrollRt, "Viewport", typeof(RectMask2D), typeof(Image));
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero;
            viewport.offsetMax = Vector2.zero;
            ThemeService.Tag(viewport.GetComponent<Image>(), ThemeRole.Bg, 0f); // ловит колесо, не виден
            scroll.viewport = viewport;

            var body = NewRect(viewport, "Content", typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            var vlg = body.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(0, 12, 0, 12);
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;
            body.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            body.anchorMin = new Vector2(0f, 1f);
            body.anchorMax = new Vector2(1f, 1f);
            body.pivot = new Vector2(0.5f, 1f);
            body.sizeDelta = Vector2.zero;
            body.anchoredPosition = Vector2.zero;
            scroll.content = body;

            content = body;
        }

        /// <summary>Уничтожает панель и отвечает наружу. Destroy, а не DestroyImmediate: сюда попадают
        /// из обработчика нажатия, а тот уничтожил бы кнопку прямо посреди её собственного клика.</summary>
        void Close()
        {
            var owner = gameObject;
            var callback = onClosed;
            onClosed = null;                       // ответ ровно один раз
            if (activeGO == owner) activeGO = null;
            // SetActive(false) ДО отложенного Destroy — тот же приём и по той же причине, что в
            // DismissStranded: Destroy откладывается до конца кадра, и без этого подложка ещё кадр
            // закрывала бы собой лист, который обработчик как раз пересчитывает.
            owner.SetActive(false);
            Destroy(owner);
            if (callback != null) callback();
        }

        /// <summary>Esc закрывает панель. Без него выхода, кроме кнопки, нет вовсе: подложка нажатия
        /// глотает, а привычка «мимо или Esc» у любого окна одна. Клавиатура читается через новый
        /// ввод — тот же способ, что у PageSearchBar и NavigatorView; Keyboard.current бывает null
        /// (устройства нет вовсе), и это не ошибка.</summary>
        void Update()
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.escapeKey.wasPressedThisFrame && !SoftDialog.IsOpen) Close();
        }

        // ── Таблица ──────────────────────────────────────────────────────────────

        void Rebuild()
        {
            if (content == null) return;
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject;
                // Отвязка перед отложенным Destroy: иначе старая раскладка ещё кадр делила бы место с
                // новой. Тот же приём, что в SheetView.Rebuild.
                child.transform.SetParent(null, false);
                Destroy(child);
            }

            var cls = rules == null || file == null ? null
                : rules.Classes.FirstOrDefault(c => c.Id == file.ClassId);
            var rows = LevelPlanOps.Rows(cls, file);
            if (rows.Count == 0)
            {
                // Пустая таблица — не пустая панель: класса может не быть вовсе, а может быть чужой.
                // Молчание читалось бы как поломка.
                AddNote(content, cls == null
                    ? "Класс не выбран (или неизвестен справочнику) — таблицы прокачки нет."
                    : $"У класса «{cls.Name}» в справочнике нет ни одного уровня.", 17, Muted);
                return;
            }

            foreach (var row in rows)
            {
                BuildRow(row, cls);
                // Проверка на ячейку обязательна, а не «раз уровень совпал». openLevel ставится не
                // только нажатием, но и снаружи — подсвеченным уровнем после «Повысить уровень», — а
                // тот запросто оказывается уровнем без всякого выбора.
                if (openLevel == row.Level && !string.IsNullOrEmpty(row.ChoiceKind)) BuildOptions(row, cls);
            }
        }

        void BuildRow(PlanRow row, ClassDef cls)
        {
            bool choice = !string.IsNullOrEmpty(row.ChoiceKind);
            var rt = NewRect(content, "Row" + row.Level, typeof(Image), typeof(HorizontalLayoutGroup));
            var le = SoftUi.LayoutOf(rt.gameObject);
            le.preferredHeight = RowHeight;
            le.preferredWidth = StretchWidth;
            SoftUi.Plate(rt.gameObject, (row.Level == highlight ? HighlightFill : RowFill).Value,
                SoftMetrics.SegmentRadius);
            var hlg = rt.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.padding = new RectOffset(10, 10, 0, 0);
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childForceExpandWidth = false;
            hlg.childControlHeight = true;
            hlg.childForceExpandHeight = true;

            if (choice)
            {
                // Кнопка ВИСИТ НА САМОЙ СТРОКЕ, а подписи внутри неё нажатий не крадут: uGUI ищет
                // ближайшего вверх по дереву, кто умеет отвечать на щелчок, — и находит эту кнопку.
                int level = row.Level;
                var btn = rt.gameObject.AddComponent<Button>();
                btn.targetGraphic = rt.GetComponent<Image>();
                btn.onClick.AddListener(() =>
                {
                    // Второе нажатие по той же строке сворачивает список. Отметки характеристик
                    // сбрасываются при КАЖДОМ переключении: перенеси мы их на соседний уровень,
                    // «Готово» записало бы туда выбор, которого игрок там не делал.
                    openLevel = openLevel == level ? 0 : level;
                    asiPick.Clear();
                    Rebuild();
                });
            }

            // Будущие уровни приглушены: таблица сразу читается как «вот докуда я дошёл».
            ThemeRole main = row.Reached ? ThemeRole.Txt : ThemeRole.Mut;
            ThemeRole side = row.Reached ? ThemeRole.Mut : ThemeRole.Disabled;

            var level0 = SoftUi.Label(rt, row.Level.ToString(), SoftMetrics.FromLegacySize(17),
                row.Reached ? ThemeRole.Accent : ThemeRole.Mut, bold: true);
            Fixed(level0.gameObject, LevelWidth);

            var summary = SoftUi.Label(rt, row.Summary ?? "—", SoftMetrics.FromLegacySize(15), side);
            var sumLe = SoftUi.LayoutOf(summary.gameObject);
            sumLe.preferredWidth = 0f;              // остаток ширины, а не ширина текста
            sumLe.flexibleWidth = 1f;

            var cell = SoftUi.Label(rt, choice ? ChoiceText(row, cls) : "", SoftMetrics.FromLegacySize(15),
                choice ? main : side);
            Fixed(cell.gameObject, ChoiceWidth);
        }

        /// <summary>Что написано в ячейке выбора: чем она может быть занята и чем занята сейчас.
        ///
        /// Незнакомый вид называется СВОИМ именем, а не «повышением характеристик». Раньше сюда
        /// попадало всё, что не подкласс, — и строка обещала бы «повышение характеристик или черта»
        /// там, где раскрытый список честно говорит «показывать не умею» (см. BuildOptions). Подпись и
        /// список обязаны врать или не врать вместе.</summary>
        string ChoiceText(PlanRow row, ClassDef cls)
        {
            string what = row.ChoiceKind == "subclass" ? "подкласс"
                        : row.ChoiceKind == "asi" ? "повышение характеристик или черта"
                        : $"выбор «{row.ChoiceKind}»";
            return what + ": " + ChosenText(row, cls);
        }

        /// <summary>Что намечено. Три случая на каждое имя — «не выбрано», «неизвестно «id»» и само
        /// имя — разбирает SheetView.Part: та же тройка живёт в подзаголовке листа, и вторая её копия
        /// здесь склеила бы «выбран незнакомый» с «не выбран», как это уже было на листе.</summary>
        string ChosenText(PlanRow row, ClassDef cls)
        {
            if (row.ChosenKind == "subclass")
            {
                string name = cls == null ? null
                    : cls.Subclasses.FirstOrDefault(s => s.Id == row.ChosenId)?.Name;
                return SheetView.Part(name, row.ChosenId, "подкласс", "не выбрано");
            }
            if (row.ChosenKind == "feat")
            {
                string name = rules == null ? null
                    : rules.Feats.FirstOrDefault(f => f.Id == row.ChosenId)?.Name;
                return SheetView.Part(name, row.ChosenId, "черта", "не выбрано");
            }
            if (row.ChosenKind == "asi")
            {
                var bumps = BumpsAt(row.Level);
                // Пометка без прибавок — законное состояние, хотя нынешняя панель его больше не
                // создаёт: так выглядят листы, сохранённые ПРЕЖНИМ правилом, которое урезало прибавку
                // потолком в миг записи и на самой двадцатке не писало ничего. Говорим об этом
                // словами, а не пустым местом.
                if (bumps.Count == 0) return "прибавки не записаны";
                // Печатается ЗАПИСАННОЕ — то самое «+2», которое выбрал игрок. Урезать строку потолком
                // здесь нельзя дважды: во-первых, это была бы вторая копия правила, живущего в
                // SheetMath.AbilityTotal; во-вторых, надкусанная прибавка вернётся целиком, если игрок
                // понизит базу в мастере. Сколько из обещанного дошло, говорит лист
                // (SheetMath.ExplainAbility) — там, где стоит само число.
                return string.Join(", ", bumps
                    .Select(b => SheetMath.Signed(b.Amount) + " " + SheetMath.AbilityName(b.AbilityId))
                    .ToArray());
            }
            return "не выбрано";
        }

        List<AbilityBump> BumpsAt(int level) => file == null
            ? new List<AbilityBump>()
            : file.Bumps.Where(b => SheetMath.BumpLevel(b.Source) == level).ToList();

        // ── Варианты под раскрытой строкой ───────────────────────────────────────

        void BuildOptions(PlanRow row, ClassDef cls)
        {
            if (row.ChoiceKind == "subclass") BuildSubclassOptions(row, cls);
            else if (row.ChoiceKind == "asi") BuildAsiOptions(row, cls);
            // Третьего вида ячейки в правилах нет, но справочник — данные: незнакомый вид выбора
            // показывается словами, а не списком чужих вариантов. Подсунуть игроку черты там, где
            // класс просит чего-то своего, — худший ответ, чем честное «не знаю».
            else AddNote(content, $"Выбор вида «{row.ChoiceKind}» эта панель показывать не умеет.", 15, Muted);

            if (!string.IsNullOrEmpty(row.ChosenKind))
            {
                int level = row.Level;
                AddWideButton("Убрать выбор", () =>
                {
                    LevelChoiceOps.Clear(file, level, cls);
                    openLevel = 0;
                    asiPick.Clear();
                    Rebuild();
                });
            }
        }

        void BuildSubclassOptions(PlanRow row, ClassDef cls)
        {
            AddNote(content, "Подкласс на " + row.Level + " уровне", 17, Accent);
            var subs = cls == null ? new List<SubclassDef>() : cls.Subclasses;
            if (subs.Count == 0)
            {
                // Класс без подклассов в справочнике — не поломка панели, а состояние данных.
                AddNote(content, cls == null
                    ? "Класса нет — выбирать не из чего."
                    : $"У класса «{cls.Name}» в справочнике нет ни одного подкласса.", 15, Muted);
                return;
            }
            foreach (var sub in subs)
            {
                string id = sub.Id;
                int level = row.Level;
                AddWideButton(sub.Name, () =>
                {
                    LevelChoiceOps.ChooseSubclass(file, level, id);
                    openLevel = 0;
                    Rebuild();
                });
                if (!string.IsNullOrEmpty(sub.Text)) AddNote(content, sub.Text, 14, Faint);
            }
        }

        void BuildAsiOptions(PlanRow row, ClassDef cls)
        {
            int level = row.Level;

            AddNote(content, "Повысить характеристики", 17, Accent);
            AddNote(content, $"Одна характеристика на +2 либо две по +1. Выше {SheetMath.AbilityCap} не поднимается.",
                14, Faint);

            var line = NewRect(content, "Abilities", typeof(HorizontalLayoutGroup));
            var lineLe = SoftUi.LayoutOf(line.gameObject);
            lineLe.preferredHeight = 40f;
            lineLe.preferredWidth = StretchWidth;
            var hlg = line.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childForceExpandWidth = false;
            hlg.childControlHeight = true;
            hlg.childForceExpandHeight = true;

            foreach (var id in SheetMath.AbilityOrder())
            {
                string abilityId = id;
                // «Сколько сейчас» спрашивается у чистого слоя и НА ТОМ уровне, куда ставится прибавка:
                // к этому мигу действуют все прибавки по него включительно. Потолок 20 тоже его
                // правило — здесь только показ недоступной кнопки.
                int now = SheetMath.AbilityTotal(file, abilityId, level);
                bool capped = now >= SheetMath.AbilityCap;
                bool picked = asiPick.Contains(abilityId);
                string label = (picked ? "[×] " : "[ ] ") + SheetMath.AbilityName(abilityId) + " " + now;
                var btn = SoftUi.Button(line, label, () =>
                {
                    if (asiPick.Contains(abilityId)) asiPick.Remove(abilityId);
                    else if (asiPick.Count < 2) asiPick.Add(abilityId);
                    Rebuild();
                }, !capped);
                if (picked) { SoftUi.SetFill(btn, ThemeRole.Selected); SoftUi.SetInk(btn, ThemeRole.OnSelected); }
                Fixed(btn.gameObject, 186f);
            }

            bool ready = asiPick.Count == 1 || asiPick.Count == 2;
            var pickedNames = asiPick.Select(SheetMath.AbilityName).ToArray();
            string done = asiPick.Count == 1 ? $"Готово: +2 {pickedNames[0]}"
                        : asiPick.Count == 2 ? $"Готово: +1 {pickedNames[0]}, +1 {pickedNames[1]}"
                        : "Готово (отметь одну или две)";
            AddWideButton(done, () =>
            {
                LevelChoiceOps.ChooseAsi(file, level, new List<string>(asiPick));
                openLevel = 0;
                asiPick.Clear();
                Rebuild();
            }, ready);

            AddNote(content, "Взять черту", 17, Accent);
            var feats = LevelChoiceOps.FeatOptions(rules, level);
            if (feats.Count == 0)
            {
                AddNote(content, "Черт этого разряда в справочнике нет.", 15, Muted);
                return;
            }
            foreach (var feat in feats)
            {
                string id = feat.Id;
                AddWideButton(feat.Name, () =>
                {
                    LevelChoiceOps.ChooseFeat(file, level, id);
                    openLevel = 0;
                    asiPick.Clear();
                    Rebuild();
                });
                if (!string.IsNullOrEmpty(feat.Text)) AddNote(content, feat.Text, 14, Faint);
            }
        }

        // ── Мелочи ───────────────────────────────────────────────────────────────

        void AddWideButton(string label, Action onClick, bool enabled = true)
        {
            var btn = SoftUi.Button(content, label, onClick, enabled);
            var le = SoftUi.LayoutOf(btn.gameObject);
            le.preferredHeight = SoftMetrics.ControlHeight;
            le.preferredWidth = StretchWidth;
            var text = btn.GetComponentInChildren<Text>();
            if (text != null) text.alignment = TextAnchor.MiddleLeft;
        }

        /// <summary>Подпись отдельной строкой. Высота НЕ задаётся: её спрашивает у самого текста
        /// вертикальная раскладка, уже посчитавшая ширину. Напиши мы сюда число — рассказ о черте
        /// длиннее одной строки нарисовался бы ПОВЕРХ следующей: у подписей проекта verticalOverflow =
        /// Overflow, они не режутся.</summary>
        static void AddNote(Transform parent, string text, int size, ThemeRole? role)
        {
            var label = SoftUi.Label(parent, text, SoftMetrics.FromLegacySize(size), role ?? ThemeRole.Txt,
                bold: size >= 17);
            SoftUi.LayoutOf(label.gameObject).preferredWidth = StretchWidth;
        }

        static void Fixed(GameObject go, float width)
        {
            var le = go.GetComponent<LayoutElement>();
            if (le == null) le = go.AddComponent<LayoutElement>();
            le.minWidth = width;
            le.preferredWidth = width;
            le.flexibleWidth = 0f;
        }

        static RectTransform NewRect(Transform parent, string name, params Type[] extra)
        {
            var types = new Type[extra.Length + 1];
            types[0] = typeof(RectTransform);
            for (int i = 0; i < extra.Length; i++) types[i + 1] = extra[i];
            var go = new GameObject(name, types);
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }
    }
}
