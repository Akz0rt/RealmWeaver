using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;
using WorldGen.Notes.Rendering;
using WorldGen.PlayerPrep.Data;

namespace WorldGen.PlayerPrep.Rendering
{
    /// <summary>Корень сцены игрока. Держит три состояния — список листов, мастер, лист — и владеет
    /// «текущим» персонажем: кто его открыл и куда его сохранять, знает ровно один объект, а мастер и
    /// лист (задачи 10–12) только пользуются.
    ///
    /// Сцена игрока НЕ знает про .dndproj: ни одного using WorldGen.Persistence здесь нет и появиться
    /// не должно. Дверь между подготовкой игрока и подготовкой мастера односторонняя.
    ///
    /// Интерфейс строится кодом в Awake, как и на главном экране, поэтому PlayerPrep.unity содержит
    /// ровно один объект с этим компонентом.</summary>
    public class PlayerPrepScreenController : MonoBehaviour
    {
        /// <summary>Единственный на сцену. Задачи 10–12 достают через него Current/CurrentPath и
        /// переключают состояния.</summary>
        public static PlayerPrepScreenController Instance { get; private set; }

        /// <summary>Лист, с которым игрок сейчас работает. null на экране списка.</summary>
        public CharacterFile Current { get; private set; }

        /// <summary>Файл, из которого лист открыт. null, если он ещё ни разу не сохранён —
        /// SaveCurrent в этом случае спрашивает имя.</summary>
        public string CurrentPath { get; private set; }

        /// <summary>Показанный сейчас лист, либо null на всех остальных состояниях. Задача 12 зовёт
        /// через него Refresh после «Повысить уровень». ОБНУЛЯЕТСЯ в ClearContent: тот уничтожает
        /// объект листа, а ссылка на уничтоженный компонент — это MissingReferenceException у того,
        /// кто ею потом воспользуется.
        ///
        /// ЛОВУШКА ДЛЯ ЗАДАЧИ 12: обращаться сюда только через `if (Sheet != null)`, а НЕ через
        /// `Sheet?.Refresh()`. Тип наследует UnityEngine.Object, у которого сравнение с null
        /// перегружено и знает про уничтоженные объекты; оператор `?.` этой перегрузкой не
        /// пользуется — он проверяет настоящую ссылку и на уничтоженном листе пропустит вызов
        /// дальше, к MissingReferenceException.</summary>
        public SheetView Sheet { get; private set; }

        /// <summary>Лист, каким он лежит на диске (а точнее — каким его в последний раз записали или
        /// прочитали). null, когда ничего не открыто.
        ///
        /// СНИМОК, А НЕ ФЛАЖОК «изменено», и это решение целиком объяснено в SheetSnapshot: правку
        /// делают мастер, лист и всё, что появится дальше, а забытая пометка стоит молча потерянной
        /// работы игрока. Обновляется РОВНО В ТРЁХ местах, и все три — здесь: при открытии файла
        /// (OpenFromDisk, OpenRecent), при создании нового (CreateNew) и после удавшейся записи
        /// (SaveCurrent, SaveCurrentAs). BackToList обнуляет его заодно с Current — тем же вызовом.
        ///
        /// В SetCurrent снимка НЕТ НАМЕРЕННО, хотя пара Current/CurrentPath меняется именно там.
        /// SetCurrent зовут и OpenWizard, и OpenSheet — то есть каждый переход «лист ⇄ мастер».
        /// Обновляйся снимок там, правки мастера забывались бы в тот миг, когда игрок нажимает
        /// «Открыть лист», а правки листа — когда он нажимает «Изменить».</summary>
        string savedSnapshot;

        /// <summary>Тёмная шапка экрана листов (макет p04). У мастера и листа шапки свои.</summary>
        const float HeaderHeight = 140f;
        // Строка авторства — 480 знаков, кеглем 13 на ширине 1920 это две-три строки. Высота полосы
        // взята с запасом и КОНСТАНТОЙ, а не из Text.preferredHeight: в Awake раскладки ещё не было,
        // и preferredHeight там врёт (та же ловушка, что описана в задаче 11 про ContentSizeFitter).
        // «Мягкий» вид ужал полосу со 132 до 72: кегль 11, а канва при ScaleWithScreenSize всегда
        // 1920 единиц в ширину, так что 480 знаков ложатся в две строки на любом окне.
        const float FooterHeight = 72f;
        const int AttributionFontSize = 11;

        RectTransform contentRt;
        RulesData rules;        // null = справочник не загрузился, работать не с чем
        string rulesError;
        // Справочник разобрался, но сторож нашёл в нём беды. Отдельное поле, а не rulesError: тот
        // означает «работать не с чем» и читается только веткой rules == null, куда предупреждение
        // никогда бы не попало.
        System.Collections.Generic.List<string> rulesProblems = new System.Collections.Generic.List<string>();

        void Awake()
        {
            Instance = this;

            // Очищает непрозрачный модальный слой, который мог остаться после перезагрузки домена в
            // режиме Play — см. ConfirmDialog.DismissStranded. ProjectMenuBar делает это в своём Awake
            // ровно по той же причине, но его в сцене игрока нет: здесь всегда присутствующая
            // «обвязка» приложения — этот компонент, значит чинить некому, кроме него.
            ConfirmDialog.DismissStranded();
            // Ровно та же беда и ровно то же лекарство — см. UnsavedChangesPrompt.DismissStranded.
            UnsavedChangesPrompt.DismissStranded();
            // И третий такой же слой — панель плана прокачки (LevelPlanView.DismissStranded).
            LevelPlanView.DismissStranded();
            DemolishForRebuild();

            LoadRules();
            BuildChrome();
            BackToList();
        }

        /// <summary>Сносит то, что этот же Awake построил в ПРОШЛЫЙ раз, чтобы BuildChrome строил с чистого
        /// листа. Пересборка скриптов в режиме Play (Unity пересобирает, когда окну возвращают фокус — тот
        /// самый alt-tab) заново зовёт Awake на уже существующем компоненте, а BuildChrome — это цепочка
        /// new GameObject(...). Без сноса в сцене оказываются ДВА холста ScreenSpaceOverlay с одинаковым
        /// sortingOrder 0, и сверху может лечь СТАРЫЙ, с непрозрачным фоном и стёртыми перезагрузкой
        /// слушателями: экран выглядит правильно и не отвечает ни на одно нажатие. Дотянуться до старого
        /// нечем — contentRt к тому времени указывает уже на новый Content.
        ///
        /// DestroyImmediate, а не Destroy, и это не вкусовщина: Destroy откладывается до конца кадра, так
        /// что старый «Canvas» ещё кадр оставался бы ребёнком, отвечал бы на Transform.Find и читался бы как
        /// не-null через Unity-совместимое ==, пока этот же метод строит второй с тем же именем. В Awake
        /// DestroyImmediate разрешён. Ровно тот же приём и по той же причине — в
        /// WorkspaceBuilder.DemolishForRebuild и ProjectMenuBar.DemolishForRebuild.
        ///
        /// Довод из ClearContent («уничтожать нельзя, состояние переключают из обработчика нажатия») сюда не
        /// относится вовсе: Awake никто не зовёт из onClick.
        ///
        /// На холодном запуске это пустой цикл: в PlayerPrep.unity у объекта с этим компонентом детей нет.
        /// EventSystem под снос не попадает — он создаётся в корне сцены, а не ребёнком; уцелев, он ровно
        /// поэтому и не пересоздаётся проверкой в BuildChrome.</summary>
        void DemolishForRebuild()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
                DestroyImmediate(transform.GetChild(i).gameObject);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Справочник читается ОДИН раз и через try: SheetRulesSource.Rules не возвращает
        /// null, а бросает (файла нет / JSON не разобрался). Падать всей сценой из-за этого нельзя —
        /// игрок должен увидеть, что случилось.
        ///
        /// РАЗОБРАЛСЯ ≠ ЦЕЛ, и ровно здесь зовётся сторож RulesIntegrity.Check. До этого его знали
        /// только самопроверки, то есть стерёг он лишь тот справочник, что уже прошёл сборку, — а
        /// вся его ценность в обратном: справочник запечён в ресурсы и правится БЕЗ пересборки, и
        /// опечатка вроде «wisdom» вместо «wis» проходила молча, портя КД (а до соседней починки —
        /// и вовсе роняя лист).
        ///
        /// НАЙДЕННОЕ НЕ ЗАПРЕЩАЕТ РАБОТАТЬ, и это выбор, а не недоделка. Отказ означал бы, что одна
        /// описка в классе, которым игрок не играет, отнимает у него ВСЕ уже созданные листы; а
        /// править справочник, не видя, что получается, нельзя вовсе — приложение нужно открытым.
        /// Единственная беда, которая раньше была смертельной (характеристика вне шести → падение
        /// Compute), смертельной быть перестала в той же ветке. Поэтому — работаем и кричим:
        /// список ошибок стоит на экране списка листов, целиком, и уходит только вместе с ними.
        ///
        /// Check зовётся ВНУТРИ того же try: справочник, разобравшийся наполовину («"Skills": null»),
        /// способен уронить самого сторожа, и тогда защита сломала бы экран, который защищает.</summary>
        void LoadRules()
        {
            try
            {
                rules = SheetRulesSource.Rules;
                rulesProblems = RulesIntegrity.Check(rules);
                if (rulesProblems.Count > 0)
                    Debug.LogError($"[PlayerPrep] сторож нашёл в справочнике правил {rulesProblems.Count}: \n"
                                 + string.Join("\n", rulesProblems.ToArray()));
            }
            catch (System.Exception ex)
            {
                rules = null;
                rulesError = ex.Message;
                Debug.LogError($"[PlayerPrep] справочник правил не загрузился: {ex.Message}");
            }
        }

        // ── Обвязка сцены ────────────────────────────────────────────────────────

        void BuildChrome()
        {
            var canvasGO = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            if (Object.FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
                new GameObject("EventSystem",
                    typeof(UnityEngine.EventSystems.EventSystem),
                    typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));

            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(canvasGO.transform, false);
            var bgRt = bg.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero; bgRt.offsetMax = Vector2.zero;
            ThemeService.Tag(bg.GetComponent<Image>(), ThemeRole.Bg);

            // Шапку и строку авторства строит сам вид: у списка, мастера и листа шапки разные
            // (макеты p04, p05–p06, p07), общей полосы над ними больше нет.
            contentRt = NewRect(canvasGO.transform, "Content");
            contentRt.anchorMin = Vector2.zero;
            contentRt.anchorMax = Vector2.one;
            contentRt.offsetMin = Vector2.zero;
            contentRt.offsetMax = Vector2.zero;
        }

        /// <summary>Шапка экрана листов (p04): spine высотой 140, слева «← Главный экран», надзаголовок
        /// «Справочник: …» и «Подготовка игрока», справа «Открыть лист…» и главная «Создать персонажа».</summary>
        void BuildListHeader(Transform parent)
        {
            var header = NewRect(parent, "Header");
            header.anchorMin = new Vector2(0f, 1f);
            header.anchorMax = new Vector2(1f, 1f);
            header.pivot = new Vector2(0.5f, 1f);
            header.offsetMin = new Vector2(0f, -HeaderHeight);
            header.offsetMax = Vector2.zero;
            ThemeService.Tag(header.gameObject.AddComponent<Image>(), ThemeRole.Spine);
            var h = header.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(48, 48, 0, 26);
            h.spacing = 16f;
            h.childAlignment = TextAnchor.LowerLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;

            var back = SoftUi.Button(header, "← Главный экран",
                () => AskBeforeLeaving("Выйти на главный экран?", () => SceneManager.LoadScene("Home")),
                SoftButtonKind.Ghost);
            SoftUi.SetInk(back, ThemeRole.SpineMuted);

            var titles = NewRect(header, "Titles", typeof(VerticalLayoutGroup));
            var v = titles.GetComponent<VerticalLayoutGroup>();
            v.spacing = 2f;
            v.padding = new RectOffset(16, 0, 0, 0);
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = false; v.childForceExpandHeight = false;
            string kicker = rules != null ? $"Справочник: {rules.Title}" : "Справочник правил не загрузился";
            SoftUi.Label(titles, kicker, 15, ThemeRole.SpineHeading);
            SoftUi.Label(titles, "Подготовка игрока", 38, ThemeRole.SpineText, bold: true);

            var spacer = NewRect(header, "Spacer");
            SoftUi.LayoutOf(spacer.gameObject).flexibleWidth = 1f;

            var open = SoftUi.Button(header, "Открыть лист…", OpenFromDisk);
            SoftUi.SetFill(open, ThemeRole.SpineRaised);
            SoftUi.SetInk(open, ThemeRole.SpineText);
            var create = SoftUi.MakeLarge(SoftUi.Button(header, "Создать персонажа", CreateNew, SoftButtonKind.Primary));
            if (rules == null) { SoftUi.SetEnabled(open, false); SoftUi.SetEnabled(create, false); }
        }

        /// <summary>Строка авторства справочника внизу экрана листов. Показывается ЦЕЛИКОМ — это требование
        /// лицензии CC-BY 4.0, а не украшение: сокращать её или прятать за кнопкой нельзя. С этапа 4
        /// передачи дизайна она живёт только на экране листов (у мастера и листа свои шапки без полосы
        /// внизу); справочник назван и в шапке («Справочник: …»).</summary>
        void BuildAttribution(Transform column)
        {
            string attribution = rules != null ? rules.Attribution : null;
            if (string.IsNullOrEmpty(attribution)) return;
            var body = SoftUi.Label(column, attribution, AttributionFontSize, ThemeRole.Mut, anchor: TextAnchor.LowerLeft);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            SoftUi.LayoutOf(body.gameObject).preferredHeight = 36f;
        }

        // ── Состояния ────────────────────────────────────────────────────────────

        /// <summary>Единственное место, где пара «текущий лист + куда его сохранять» меняется вместе.
        ///
        /// ИНВАРИАНТ: CurrentPath никогда не указывает на файл, из которого пришёл НЕ тот лист, что лежит в
        /// Current. Разъехаться этой паре нельзя: SaveCurrent при непустом CurrentPath пишет молча, без
        /// вопросов, и рассинхронизация означает не ошибку на экране, а тихо переписанного другого
        /// персонажа. Поэтому Current присваивается здесь и только здесь — вместе с путём.</summary>
        void SetCurrent(CharacterFile file, string path)
        {
            Current = file;
            CurrentPath = path;
        }

        /// <summary>Показать мастер. Задачи 10 и 12 зовут это, чтобы отправить игрока доделывать лист.
        ///
        /// path — файл, из которого лист пришёл; НЕ передавать для только что созданного персонажа. Раньше
        /// аргумента не было вовсе, и естественный вызов «создать ещё одного» — OpenWizard(new CharacterFile
        /// { … }) — оставлял CurrentPath от ранее открытого персонажа, после чего первое же «Сохранить»
        /// молча переписывало чужой файл. Умолчание именно null, а не CurrentPath, потому что цена ошибки
        /// несимметрична: забыть путь стоит одного лишнего вопроса «куда сохранить» — это заметно и
        /// поправимо, а унаследовать чужой путь стоит потерянного персонажа и незаметно. Продолжая работу
        /// над УЖЕ сохранённым листом, передавайте OpenWizard(file, CurrentPath).
        ///
        /// ⚠ ВХОД ПУБЛИЧНЫЙ, А КОНТРАКТ — НЕТ. «Создать ещё одного» — это OpenWizard(new CharacterFile
        /// { … }) И СРАЗУ RememberSaved(), как делает CreateNew; второй половины снаружи не достать,
        /// метод приватный. Позови кто-нибудь один только OpenWizard — новый пустой персонаж унаследует
        /// снимок ПРЕЖНЕГО, и выход с него спросит «сохранить?» там, где терять нечего. Цена — лишний
        /// вопрос, а не потерянная работа, поэтому это оставлено как есть; понадобится звать извне —
        /// снимайте снимок здесь, а из CreateNew уберите.</summary>
        public void OpenWizard(CharacterFile file, string path = null)
        {
            if (file == null) return;
            SetCurrent(file, path);
            ClearContent();
            ShowWizard(file);
        }

        /// <summary>Показать лист. CurrentPath не трогается: открыть лист можно и у ещё не сохранённого
        /// персонажа, только что собранного мастером. Инвариант при этом цел, а не нарушен ради удобства: на
        /// всех вызовах — из OpenFromDisk, из OpenRecent и из возврата мастера (задача 10) — Current уже
        /// равен file, так что этот вызов лист не МЕНЯЕТ, а подтверждает, и разъезжаться паре не с чем.</summary>
        public void OpenSheet(CharacterFile file)
        {
            if (file == null) return;
            SetCurrent(file, CurrentPath);
            ClearContent();
            ShowSheet(file);
        }

        /// <summary>Вернуться к списку. Current и CurrentPath ОБНУЛЯЮТСЯ намеренно: иначе SaveCurrent,
        /// вызванный после возврата, молча переписал бы файл, который игрок считает закрытым. Мастеру и
        /// листу файл передаётся аргументом, так что ни на что оставшееся это не влияет.</summary>
        public void BackToList()
        {
            SetCurrent(null, null);
            // Снимок обнуляется вместе с листом — тем же вызовом, что снимает его в остальных трёх
            // местах: Of(null) и есть null. Отдельной строчки «savedSnapshot = null» здесь нет
            // намеренно, чтобы способ обнулить снимок не разошёлся со способом его взять.
            RememberSaved();
            ClearContent();
            ShowList();
        }

        /// <summary>Мастер (задача 10). Обратный вызов ведёт на лист того же самого персонажа: OpenSheet
        /// пути не трогает, а Current к этому времени уже равен file, поэтому пара «лист + путь» остаётся
        /// целой.</summary>
        void ShowWizard(CharacterFile file)
        {
            Wizard.WizardShell.Build(contentRt, file, () => OpenSheet(file));
        }

        /// <summary>Лист (задача 11). Возвращённый компонент запоминается в Sheet — через него задача
        /// 12 зовёт Refresh после «Повысить уровень».</summary>
        void ShowSheet(CharacterFile file)
        {
            Sheet = SheetView.Build(contentRt, file);
        }

        /// <summary>Плашка «В справочнике неполадки» (p04): accent-soft, заголовок слева, список справа.</summary>
        void ShowRulesProblems(Transform column)
        {
            if (rulesProblems == null || rulesProblems.Count == 0) return;
            const int shown = 3;
            var text = new StringBuilder();
            for (int i = 0; i < rulesProblems.Count && i < shown; i++)
                text.Append(i == 0 ? "" : " · ").Append(rulesProblems[i]);
            if (rulesProblems.Count > shown)
                text.Append(" · …и ещё ").Append(rulesProblems.Count - shown).Append(" — весь список в журнале");
            text.Append(". Листы считаются по справочнику как есть — числа могут быть неверными.");

            var plate = NewRect(column, "RulesProblems", typeof(HorizontalLayoutGroup));
            SoftUi.Plate(plate.gameObject, ThemeRole.AccentSoft, SoftMetrics.CardRadius);
            var h = plate.GetComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(16, 16, 12, 12);
            h.spacing = 12f;
            h.childAlignment = TextAnchor.UpperLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            SoftUi.Label(plate, "В справочнике неполадки", 16, ThemeRole.AccentSoftText, bold: true);
            var body = SoftUi.Label(plate, text.ToString(), SoftMetrics.SmallSize, ThemeRole.AccentSoftText,
                anchor: TextAnchor.UpperLeft);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            SoftUi.LayoutOf(body.gameObject).flexibleWidth = 1f;
        }

        /// <summary>Экран листов (макет p04): шапка, затем колонка — неполадки справочника, «Последние
        /// листы» сеткой карточек по три, внизу строка авторства. Пустой список и незагруженный
        /// справочник — карточки на месте сетки (правая колонка макета показывает их как состояния).</summary>
        void ShowList()
        {
            BuildListHeader(contentRt);

            var column = NewRect(contentRt, "SheetList", typeof(VerticalLayoutGroup));
            column.anchorMin = Vector2.zero;
            column.anchorMax = Vector2.one;
            column.offsetMin = new Vector2(48f, 16f);
            column.offsetMax = new Vector2(-48f, -(HeaderHeight + 32f));
            var layout = column.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 14f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;

            if (rules == null)
            {
                var card = StateCard(column, "Справочник правил не загрузился",
                    "Создать и открыть листы пока нельзя. Проверьте папку правил и перезапустите приложение.\n"
                    + rulesError, danger: true);
                if (!string.IsNullOrEmpty(Application.consoleLogPath))
                {
                    // кнопка — по подписи, а не во всю карточку: ряд с выравниванием влево
                    var row = NewRect(card, "Actions", typeof(HorizontalLayoutGroup));
                    var rh = row.GetComponent<HorizontalLayoutGroup>();
                    rh.childControlWidth = true; rh.childControlHeight = true;
                    rh.childForceExpandWidth = false; rh.childForceExpandHeight = false;
                    rh.childAlignment = TextAnchor.MiddleLeft;
                    SoftUi.Button(row, "Открыть журнал", () => Application.OpenURL("file:///" + Application.consoleLogPath));
                }
            }
            else
            {
                ShowRulesProblems(column);
                SectionHeading(column, "Последние листы");
                var recents = RecentSheetsList.Get();
                if (recents.Count == 0)
                    StateCard(column, "Последних листов нет",
                        "Создайте персонажа или откройте лист с диска — он появится здесь.", danger: false);
                else
                    BuildRecentGrid(column, recents);
            }

            var filler = NewRect(column, "Filler");
            SoftUi.LayoutOf(filler.gameObject).flexibleHeight = 1f;
            BuildAttribution(column);
        }

        /// <summary>Заголовок раздела с линией до правого края (p04 «Последние листы»).</summary>
        static void SectionHeading(Transform column, string title)
        {
            var row = NewRect(column, "Heading_" + title, typeof(HorizontalLayoutGroup));
            var h = row.GetComponent<HorizontalLayoutGroup>();
            h.spacing = 12f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            SoftUi.Label(row, title, 20, ThemeRole.Txt, bold: true);
            var rule = NewRect(row, "Rule", typeof(Image));
            ThemeService.Tag(rule.GetComponent<Image>(), ThemeRole.Border);
            var le = SoftUi.LayoutOf(rule.gameObject);
            le.flexibleWidth = 1f;
            le.preferredHeight = le.minHeight = 1f;
        }

        /// <summary>Карточка состояния (p04, правая колонка): заголовок 17, пояснение 13.</summary>
        static RectTransform StateCard(Transform column, string title, string text, bool danger)
        {
            var card = SoftUi.Card(column);
            var v = card.GetComponent<VerticalLayoutGroup>();
            if (v != null) { v.padding = new RectOffset(16, 16, 16, 16); v.spacing = 6f; }
            SoftUi.Label(card, title, 17, danger ? ThemeRole.Danger : ThemeRole.Txt, bold: true);
            var body = SoftUi.Label(card, text, SoftMetrics.SmallSize, ThemeRole.Mut, anchor: TextAnchor.UpperLeft);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            return card;
        }

        void BuildRecentGrid(Transform column, System.Collections.Generic.List<string> recents)
        {
            var grid = NewRect(column, "RecentGrid", typeof(GridLayoutGroup));
            var g = grid.GetComponent<GridLayoutGroup>();
            g.spacing = new Vector2(14f, 14f);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = 3;
            g.cellSize = new Vector2(400f, 86f);
            grid.gameObject.AddComponent<RecentGridSizer>().Init(g, 3);
            foreach (string path in recents) AddRecentCard(grid, path);
        }

        /// <summary>Карточка последнего листа (rw-choice): полоса цвета группы класса, буква-аватар 52,
        /// имя, «Плут 3 · полурослик · преступник» и когда меняли. Битый или пропавший файл — карточка
        /// всё равно есть (молча пропадать из списка она не должна), что случилось — скажет нажатие.</summary>
        void AddRecentCard(Transform grid, string path)
        {
            string name = path, sub = ShortPath(path), when = "";
            ThemeRole band = ThemeRole.GroupOther;
            try
            {
                name = Path.GetFileNameWithoutExtension(path);
                if (File.Exists(path))
                {
                    when = SheetCardText.When(File.GetLastWriteTime(path), System.DateTime.Now);
                    var file = CharacterSerializer.FromJson(File.ReadAllText(path, Encoding.UTF8));
                    if (!string.IsNullOrWhiteSpace(file.Name)) name = file.Name;
                    var cls = FindClass(file.ClassId);
                    band = BandOf(cls?.Role);
                    sub = SheetCardText.Subline(cls?.Name, file.Level, RaceName(file), BackgroundName(file));
                }
                else sub = "файла больше нет";
            }
            catch (System.Exception) { /* битый или из версии новее — карточку всё равно показываем */ }

            var card = NewRect(grid, "Recent_" + name);
            const int r = SoftMetrics.ChoiceRadius;
            var fill = SoftUi.Plate(card.gameObject, ThemeRole.Panel, r);
            SoftUi.Edge(card, r);
            var bandImg = SoftUi.Layer(card, "Band", SoftSprites.BandTop(r, SoftMetrics.BandHeight), band);
            var brt = bandImg.rectTransform;
            brt.anchorMin = new Vector2(0f, 1f); brt.anchorMax = Vector2.one;
            brt.pivot = new Vector2(0.5f, 1f);
            brt.offsetMin = new Vector2(0f, -SoftMetrics.BandHeight); brt.offsetMax = Vector2.zero;
            var ring = SoftUi.Layer(card, "HoverRing", SoftSprites.Ring(r + 2, 2f), ThemeRole.Border);
            ring.rectTransform.offsetMin = new Vector2(-2f, -2f);
            ring.rectTransform.offsetMax = new Vector2(2f, 2f);
            ring.enabled = false;
            var btn = card.gameObject.AddComponent<Button>();
            btn.targetGraphic = fill;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => OpenRecent(path));
            card.gameObject.AddComponent<SoftHover>().Init(btn, fill, ThemeRole.Panel, null, null, ring);

            var h = card.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(14, 14, 14 + SoftMetrics.BandHeight, 14);
            h.spacing = 12f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;

            var avatar = NewRect(card, "Avatar");
            SoftUi.Plate(avatar.gameObject, ThemeRole.Panel2, 12);
            var ale = SoftUi.LayoutOf(avatar.gameObject);
            ale.minWidth = ale.preferredWidth = 52f;
            ale.minHeight = ale.preferredHeight = 52f;
            var letter = SoftUi.Label(avatar, SheetCardText.Initial(name), 22, ThemeRole.Txt, bold: true,
                anchor: TextAnchor.MiddleCenter);
            SoftUi.Stretch(letter.rectTransform);

            var texts = NewRect(card, "Texts", typeof(VerticalLayoutGroup));
            var v = texts.GetComponent<VerticalLayoutGroup>();
            v.spacing = 2f;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            SoftUi.LayoutOf(texts.gameObject).flexibleWidth = 1f;
            SoftUi.Label(texts, name, SoftMetrics.TitleS, ThemeRole.Txt, bold: true);
            SoftUi.Label(texts, sub, SoftMetrics.SmallSize, ThemeRole.Mut);
            if (!string.IsNullOrEmpty(when)) SoftUi.Label(texts, when, SoftMetrics.CaptionSize, ThemeRole.Mut);
            SoftUi.Hint(card, path);
        }

        /// <summary>Цвет полосы карточки — по группе класса, как в шаге «Класс» мастера.</summary>
        internal static ThemeRole BandOf(string role)
        {
            switch (role)
            {
                case "martial": return ThemeRole.GroupFighter;
                case "skirmisher": return ThemeRole.GroupRogue;
                case "caster": return ThemeRole.GroupCaster;
                default: return ThemeRole.GroupOther;
            }
        }

        ClassDef FindClass(string id)
        {
            if (rules == null || string.IsNullOrEmpty(id)) return null;
            foreach (var c in rules.Classes) if (c.Id == id) return c;
            return null;
        }

        string RaceName(CharacterFile f)
        {
            if (f.RaceId == CharacterRules.CustomId) return f.CustomRace?.Name;
            if (rules != null) foreach (var x in rules.Races) if (x.Id == f.RaceId) return x.Name;
            return null;
        }

        string BackgroundName(CharacterFile f)
        {
            if (f.BackgroundId == CharacterRules.CustomId) return f.CustomBackground?.Name;
            if (rules != null) foreach (var x in rules.Backgrounds) if (x.Id == f.BackgroundId) return x.Name;
            return null;
        }

        /// <summary>Убирает содержимое предыдущего состояния. SetParent(null) ПЕРЕД Destroy — потому
        /// что Destroy откладывается до конца кадра, и без отвязки старая раскладка ещё кадр делила бы
        /// место с новой. DestroyImmediate здесь нельзя: состояния переключаются из обработчиков нажатия,
        /// а он уничтожил бы кнопку прямо посреди её собственного клика.</summary>
        void ClearContent()
        {
            // Ссылка на лист гибнет ВМЕСТЕ с самим листом. Оставь её — и задача 12, позвав Refresh
            // после возврата к списку, получила бы MissingReferenceException вместо тихого «листа нет».
            Sheet = null;
            for (int i = contentRt.childCount - 1; i >= 0; i--)
            {
                var child = contentRt.GetChild(i).gameObject;
                child.transform.SetParent(null, false);
                Destroy(child);
            }
        }

        // ── Создать / открыть / сохранить ────────────────────────────────────────

        void CreateNew()
        {
            // rules — это и есть SheetRulesSource.Rules, прочитанный один раз в Awake; здесь он заведомо
            // не null, потому что при null список кнопок вообще не строится.
            // Путь НЕ передаётся: персонаж ещё нигде не лежит, и первое «Сохранить» обязано спросить имя.
            OpenWizard(new CharacterFile { RulesId = rules.Id });
            // Снимок с ПУСТОГО персонажа: «создал и сразу передумал» — это не потерянная работа, и
            // вопросом при выходе такой лист не заслуживает. Первое же изменение в мастере снимок
            // разойдётся, и вопрос появится.
            RememberSaved();
        }

        void OpenFromDisk()
        {
            try
            {
                var (file, path) = SheetFileService.Open();
                if (file == null) return;              // отменили — ничего не делаем
                SetCurrent(file, path);
                RememberSaved();                       // только что с диска — расходиться не с чем
                // Файл собран другим справочником — открываем, но предупреждаем сверху (задача 11).
                OpenSheet(file);
            }
            catch (System.Exception ex)
            {
                ConfirmDialog.ShowInfo(SoftUi.Font, "Не удалось открыть лист", ex.Message);
            }
        }

        void OpenRecent(string path)
        {
            if (!File.Exists(path))
            {
                // p04: «Файла … больше нет. Его удалили или переместили.» + «Убрать из списка».
                ConfirmDialog.Show(SoftUi.Font, "Не удалось открыть лист",
                    $"Файла «{Path.GetFileName(path)}» больше нет. Его удалили или переместили.",
                    "Убрать из списка", ok =>
                    {
                        if (!ok || this == null) return;
                        RecentSheetsList.Remove(path);
                        if (Current == null) { ClearContent(); ShowList(); }
                    }, danger: false);
                return;
            }
            try
            {
                var file = SheetFileService.LoadFrom(path);
                SetCurrent(file, path);
                RememberSaved();                       // только что с диска — расходиться не с чем
                OpenSheet(file);
            }
            catch (System.Exception ex)
            {
                ConfirmDialog.ShowInfo(SoftUi.Font, "Не удалось открыть лист", ex.Message);
            }
        }

        /// <summary>Сохранить туда, откуда открыли; если файла ещё нет — спросить имя. Отмена диалога
        /// имени ничего не меняет.
        ///
        /// ОТВЕЧАЕТ, СОСТОЯЛАСЬ ЛИ ЗАПИСЬ, и зовущему это нужно: мастер показывает после сохранения
        /// «лист сохранён», а сказать так про отменённый диалог имени или про упавшую запись значило
        /// бы соврать в единственном месте, где человеку нечем проверить. Хуже того, ConfirmDialog
        /// держит на экране ровно один диалог: радостное сообщение просто СМЕНИЛО БЫ СОБОЙ рассказ об
        /// ошибке, который поставила эта же строчка catch.</summary>
        public bool SaveCurrent()
        {
            if (Current == null) return false;
            try
            {
                if (string.IsNullOrEmpty(CurrentPath))
                {
                    string path = SheetFileService.SaveAs(Current);
                    if (string.IsNullOrEmpty(path)) return false;   // отменили
                    CurrentPath = path;
                }
                else SheetFileService.Save(Current, CurrentPath);
                RememberSaved();
                return true;
            }
            catch (System.Exception ex)
            {
                ConfirmDialog.ShowInfo(SoftUi.Font, "Не удалось сохранить лист", ex.Message);
                return false;
            }
        }

        /// <summary>«Сохранить как…». Живёт здесь, а не в вызывающем экране, потому что у CurrentPath
        /// приватный сеттер: позови задача 11 SheetFileService.SaveAs напрямую — файл сохранился бы, а
        /// «куда сохранять дальше» осталось бы старым.</summary>
        public void SaveCurrentAs()
        {
            if (Current == null) return;
            try
            {
                string path = SheetFileService.SaveAs(Current);
                if (string.IsNullOrEmpty(path)) return;       // отменили
                CurrentPath = path;
                RememberSaved();
            }
            catch (System.Exception ex)
            {
                ConfirmDialog.ShowInfo(SoftUi.Font, "Не удалось сохранить лист", ex.Message);
            }
        }

        // ── Несохранённое ────────────────────────────────────────────────────────

        /// <summary>Разошёлся ли открытый лист с тем, что записано на диск. false, когда ничего не
        /// открыто, — на экране списка терять нечего.</summary>
        public bool HasUnsavedChanges => Current != null && SheetSnapshot.Differs(savedSnapshot, Current);

        /// <summary>«Считать нынешнее состояние сохранённым». Три точки обновления снимка перечислены
        /// у поля savedSnapshot; звать это откуда-то ещё — значит объявить работу игрока сохранённой,
        /// когда её никто не записывал.</summary>
        void RememberSaved() => savedSnapshot = SheetSnapshot.Of(Current);

        /// <summary>Единственный выход с листа и из мастера. Нечего терять — уходим молча; есть что —
        /// спрашиваем «Сохранить» / «Не сохранять» / «Отмена».
        ///
        /// «Сохранить» на ещё не сохранённом листе попадает в «Сохранить как…» само: SaveCurrent при
        /// пустом CurrentPath спрашивает имя файла. И ИМЕННО ПОЭТОМУ уход привязан к его ответу, а не
        /// стоит следующей строчкой: отменённый диалог имени и упавшая запись оба дают false, и уйти
        /// после них значило бы выбросить лист под кнопкой, подписанной «Сохранить».
        ///
        /// leave зовётся ЧЕРЕЗ КАДР, из обработчика чужой кнопки, поэтому проверка на уничтоженный
        /// компонент обязательна: перекомпиляция скриптов при открытом вопросе пересобирает сцену, а
        /// замыкание остаётся жить. Сравнение с null здесь — Unity-совместимое (тип наследует
        /// UnityEngine.Object), оператор `?.` тут не годится по причине, расписанной у поля Sheet.</summary>
        public void AskBeforeLeaving(string title, System.Action leave)
        {
            if (leave == null) return;
            if (!HasUnsavedChanges) { leave(); return; }

            string where = string.IsNullOrEmpty(CurrentPath)
                ? "Этот лист ещё ни разу не сохранён — «Сохранить» спросит, куда его положить."
                : "Файл: " + CurrentPath;
            UnsavedChangesPrompt.Ask(SoftUi.Font, title,
                "В листе есть несохранённые изменения.\n" + where,
                choice =>
                {
                    if (this == null) return;
                    if (choice == UnsavedChoice.Save) { if (SaveCurrent()) leave(); }
                    else if (choice == UnsavedChoice.Discard) leave();
                    // UnsavedChoice.Cancel — не делаем ничего: игрок остаётся там, где был.
                });
        }

        // ── Мелочи ───────────────────────────────────────────────────────────────

        /// <summary>null, если класс не выбран или пришёл из чужого справочника — подставлять вместо
        /// незнакомого идентификатора чужое имя нельзя.</summary>
        string ClassName(string classId)
        {
            if (rules == null || string.IsNullOrEmpty(classId)) return null;
            foreach (var c in rules.Classes)
                if (c.Id == classId) return c.Name;
            return null;
        }

        static string ShortPath(string path)
        {
            const int max = 64;
            if (string.IsNullOrEmpty(path) || path.Length <= max) return path;
            return "…" + path.Substring(path.Length - (max - 1));
        }

        static RectTransform NewRect(Transform parent, string name, params System.Type[] extra)
        {
            var types = new System.Type[extra.Length + 1];
            types[0] = typeof(RectTransform);
            for (int i = 0; i < extra.Length; i++) types[i + 1] = extra[i];
            var go = new GameObject(name, types);
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

    }
}
