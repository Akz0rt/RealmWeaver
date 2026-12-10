using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;
using WorldGen.Notes.Rendering;
using WorldGen.PlayerPrep.Data;

namespace WorldGen.PlayerPrep.Rendering
{
    /// <summary>Лист персонажа: всё, что посчитал SheetMath, показанное разом — и каждое число умеет
    /// рассказать, откуда взялось.
    ///
    /// НИ ОДНОГО ПРАВИЛА ЗДЕСЬ НЕТ. Строку «+3 ловкость, +2 мастерство» собирает чистый слой и держат
    /// самопроверки; лист только выводит готовое. Собери он её сам — на экране появилось бы второе
    /// объяснение того же числа, которое никто не проверяет и которое разойдётся с первым при первой
    /// же правке правил. Ровно эта копия уже жила в прежний мастер (ExplainAbility) и переехала в
    /// SheetMath.ExplainAbility вместе с этой задачей.
    ///
    /// НИЧЕГО НЕ УДАЛЯЕТ. Неизвестные справочнику записи (UnknownIds) перечисляются в полосе
    /// предупреждений и остаются в файле: лист, собранный чужим или более новым справочником,
    /// открывается как есть, а не «чинится» молчаливой потерей выборов игрока.
    ///
    /// СТРОИТСЯ ИЗ Build, А НЕ ИЗ Awake, по той же причине, что и прежний мастер. Правило
    /// WorkspaceBuilder.DemolishForRebuild (WorkspaceBuilder.cs:133-136) — «строишь интерфейс в Awake,
    /// сначала снеси прошлую постройку, потому что Unity зовёт Awake заново при каждой перекомпиляции
    /// скриптов» — применимо только к тому, кто строит себя в Awake. Здесь Awake нет вовсе, а
    /// жизненным циклом содержимого владеет PlayerPrepScreenController.ClearContent, чей Awake
    /// пересобирает экран с нуля. Заводить Awake ради постройки нельзя: правило станет применимым.
    ///
    /// Обратное правило соблюдается тоже: числа нажимаются, то есть пересборка идёт из обработчика
    /// нажатия, поэтому Rebuild сносит прошлое отложенным Destroy, а не DestroyImmediate.
    ///
    /// ДВЕ ДОРОГИ ВМЕСТО ОДНОЙ, И ПУТАТЬ ИХ НЕЛЬЗЯ. Refresh — «файл изменился»: пересчитать чистым
    /// слоем и перерисовать. Rebuild — «изменился только показ» (раскрылось объяснение, появился путь
    /// к файлу): перерисовать по уже посчитанному. Всякая правка НА ЛИСТЕ меняет файл, поэтому ей
    /// нужен Refresh — кроме тех, от которых ни одно посчитанное число не зависит; какая правка что
    /// зовёт и почему, расписано у каждой поимённо (BuildHeader, SetPortrait, BuildHpOverrideRow,
    /// BuildBackstory).
    ///
    /// А ЗОВЁТСЯ ЭТО ОТЛОЖЕННО, если правка пришла из поля ввода, — см. RequestRefresh.</summary>
    public class SheetView : MonoBehaviour
    {
        /// <summary>Тёмная шапка листа (макет p07): имя, портрет, уровень и все действия.</summary>
        const float TopBarHeight = 96f;
        const float AvatarSide = 60f;
        const float MaxBackstoryHeight = 260f;
        /// <summary>Ниже этого предыстория не сжимается, даже будучи пустой: это поле ввода, и в
        /// нулевую высоту по нему не попасть мышью.</summary>
        const float MinBackstoryHeight = 72f;

        /// <summary>Заведомо больше любой колонки листа. Ставится предпочтительной шириной СТРОКАМ:
        /// вертикальная раскладка даёт ребёнку Clamp(ширина колонки, min, preferred), поэтому строка с
        /// таким preferred получает ровно ширину колонки, какой бы та ни была.
        ///
        /// Число, а не «ширина текста внутри строки», и это та самая ловушка, что стоила блокирующей
        /// находки в задаче 10: Text.preferredWidth меряет строку БЕЗ ПЕРЕНОСА, в одну линию, поэтому
        /// длинное объяснение просило бы тысячи точек, сумма предпочтительных ширин перевалила бы за
        /// доступную, и HorizontalLayoutGroup начал бы раздавать Lerp(min, preferred, t) с общим
        /// t &lt; 1 — колонки и подписи схлопнулись бы пропорционально. Ни одно слагаемое ширины на
        /// этом листе из текста не приходит.</summary>
        const float StretchWidth = 4000f;

        // Полоса предупреждений: высота считается по ЧИСЛУ строк, а не Text.preferredHeight. В момент
        // постройки раскладки ещё не было, ширины у текста нет, и preferredHeight там врёт — тот же
        // приём и по той же причине, что у PlayerPrepScreenController.FooterHeight.
        const float WarnLineHeight = 21f;
        const int WarnFontSize = 15;
        const float WarnCharsPerLine = 205f;      // 1860 точек кеглем 15 ≈ 205 знаков в строке
        const float MaxWarnHeight = 300f;

        static readonly ThemeRole? Muted = ThemeRole.Mut;
        static readonly ThemeRole? Faint = ThemeRole.Disabled;
        static readonly ThemeRole? WarnFill = ThemeRole.AccentSoft;
        static readonly ThemeRole? WarnText = ThemeRole.Accent;
        static readonly ThemeRole? PlaceholderFill = ThemeRole.Bg;

        CharacterFile file;
        RulesData rules;
        string rulesError;
        DerivedSheet sheet;

        /// <summary>Открытая вкладка правой колонки (макет p07): Умения, Снаряжение, Заклинания,
        /// Владения, Личность, Предыстория. Переживает пересборки — правка в поле не перекидывает
        /// игрока на первую вкладку.</summary>
        int activeTab;
        static readonly string[] TabNames = { "Умения", "Снаряжение", "Заклинания", "Владения", "Личность", "Предыстория" };

        /// <summary>Прокрутка внутри вкладки — та же «вернуть после пересборки», что у bodyScroll.</summary>
        ScrollRect tabScroll;
        float pendingTabScroll = 1f;

        /// <summary>Портрет собирается ОДИН РАЗ в Build и переживает пересборки. Каждое нажатие на
        /// число пересобирает лист целиком; декодируй мы байты в Rebuild, двадцать нажатий оставили бы
        /// в памяти двадцать текстур по 512 точек — без единой ошибки в журнале.</summary>
        Sprite portrait;

        Text backstoryText;
        InputField backstoryInput;
        LayoutElement backstoryElement;
        ScrollRect backstoryScroll;

        /// <summary>Каретка и длина предыстории, при которых прокрутка блока в последний раз
        /// подводилась к каретке. Нужны, чтобы ВЕСТИ прокрутку за кареткой, но не ДЕРЖАТЬ её там:
        /// подводи мы каждый кадр — игрок, крутящий колесо внутри длинной предыстории, не смог бы
        /// отвести взгляд от каретки, прокрутка отскакивала бы назад мгновенно. −1 значит «ещё ни
        /// разу», и первое же попадание в поле подводит.</summary>
        int caretShown = -1;
        int lengthShown = -1;

        ScrollRect bodyScroll;

        /// <summary>Заказанный, но ещё не выполненный Refresh. Ставится RequestRefresh, снимается в
        /// начале Refresh, выполняется в LateUpdate — и только когда указатель отпущен.</summary>
        bool refreshRequested;

        /// <summary>Куда была прокручена середина листа до пересборки, и сколько кадров ещё пытаться
        /// туда вернуться. Без этого нажатие на навык в самом низу (а навыков восемнадцать)
        /// перерисовывало лист и отбрасывало игрока в самое начало — к объяснению, ради которого он
        /// нажимал, приходилось прокручивать заново каждый раз.
        ///
        /// Несколько кадров, а не один: раскладка uGUI считается в Canvas.willRenderCanvases, ПОСЛЕ
        /// LateUpdate, поэтому в первый кадр высота содержимого ещё прежняя и доля прокрутки легла бы
        /// не туда. Промах стоит неточной позиции, а не поломки, — поэтому просто повторяем.</summary>
        float pendingScroll;
        int pendingScrollFrames;

        /// <summary>Единственная точка входа. Корень сцены зовёт её из ShowSheet.</summary>
        public static SheetView Build(Transform parent, CharacterFile file)
        {
            var go = new GameObject("Sheet", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var view = go.AddComponent<SheetView>();
            view.file = file;
            view.portrait = MakeSprite(file == null ? null : file.Portrait);
            view.Refresh();
            return view;
        }

        /// <summary>Пересчитать и перерисовать. Зовётся задачей 12 после «Повысить уровень»: там
        /// меняется файл, поэтому мало перерисовать — надо сначала посчитать заново.</summary>
        public void Refresh()
        {
            // Заказ выполнен — снимаем его ЗДЕСЬ, а не только в LateUpdate: Refresh зовут и напрямую
            // (кнопка «Среднее»), и заказ, доживший до конца кадра, пересобрал бы лист второй раз.
            refreshRequested = false;

            // Справочник читается через try: SheetRulesSource.Rules не возвращает null, а бросает.
            // Пустой экран вместо объяснения — худшее, чем можно ответить на непрочитанный справочник.
            try { rules = SheetRulesSource.Rules; rulesError = null; }
            catch (Exception ex) { rules = null; rulesError = ex.Message; }

            sheet = rules == null || file == null ? null : SheetMath.Compute(file, rules);
            Rebuild();
        }

        /// <summary>«Пересчитать лист, но НЕ СЕЙЧАС». Единственное, чем поле ввода имеет право отвечать
        /// на окончание правки.
        ///
        /// ПОЧЕМУ НЕЛЬЗЯ СРАЗУ. Модуль ввода при нажатии сперва снимает выделение
        /// (InputSystemUIInputModule.cs:661 — `SetSelectedGameObject(null)`), и только следующей
        /// строкой рассылает pointerDown. Снятие выделения — это InputField.OnDeselect →
        /// DeactivateInputField → onEndEdit, то есть НАШ обработчик выполняется ВНУТРИ разбора чужого
        /// нажатия. Пересобери он лист прямо там — на отпускании кнопки модуль заново ищет, кому слать
        /// щелчок (`pointerClickHandler` на строке 706), находит уже НОВУЮ кнопку, сравнивает её с
        /// запомненной при нажатии (строка 707) и, не совпав, не шлёт щелчок вовсе. Ровно это и
        /// наблюдалось: набрал в «Свои хиты», нажал «Сохранить» — ничего, сработало только второе
        /// нажатие.
        ///
        /// ПОЧЕМУ КОНЦА КАДРА МАЛО. Между нажатием и отпусканием проходят кадры (человеческий щелчок —
        /// это десятые доли секунды), так что пересборка, отложенная до ближайшего LateUpdate, всё
        /// равно успела бы встать между ними и съела бы щелчок точно так же. Поэтому ждём НЕ конца
        /// кадра, а отпускания указателя: к этому мигу щелчок уже разослан.
        ///
        /// ЗАКОЛЬЦЕВАТЬСЯ ЭТО НЕ МОЖЕТ. Пересборка уничтожает поля, а уничтожение зовёт
        /// DeactivateInputField ещё раз (InputField.OnDisable) — но тот выходит первой же строкой,
        /// `if (!m_AllowInput) return` (InputField.cs:3239): поле деактивировано ещё при нажатии,
        /// второго onEndEdit не будет, и заказ сам себя не переставит.</summary>
        void RequestRefresh() => refreshRequested = true;

        /// <summary>Держат ли сейчас кнопку указателя. Pointer, а не Mouse: у пера и у сенсорного
        /// экрана `press` тот же самый, а модуль ввода не различает, чем именно нажали.</summary>
        static bool PointerHeld()
        {
            var pointer = UnityEngine.InputSystem.Pointer.current;
            return pointer != null && pointer.press.isPressed;
        }

        void OnDestroy() => ReleasePortrait();

        /// <summary>Высота предыстории и её прокрутка. Считается ЗДЕСЬ, а не при постройке, потому что
        /// высота текста меряется по нынешней ширине прямоугольника, а в момент постройки её ещё
        /// нет — раскладка отработает только к концу кадра.
        ///
        /// ContentSizeFitter на самом блоке предыстории повесить НЕЛЬЗЯ: его высотой управляет
        /// вертикальная раскладка тела листа, и вдвоём они дерутся, а высота скачет. Не годится он
        /// теперь и на содержимом прокрутки — почему, расписано в BuildBackstory. Поэтому ОБЕ высоты
        /// назначаются здесь, и обе — от одного и того же числа.
        ///
        /// Сравнение с уже назначенной высотой обязательно: присваивание preferredHeight помечает
        /// раскладку грязной, и безусловное присваивание каждый кадр пересчитывало бы весь лист.</summary>
        void LateUpdate()
        {
            // Заказанная пересборка — ПЕРВЫМ делом и только на отпущенном указателе (см. RequestRefresh).
            if (refreshRequested && !PointerHeld())
            {
                Refresh();
                // Мерить в этом же кадре нечего: у только что построенного прямоугольников ещё нет,
                // раскладка отработает в Canvas.willRenderCanvases, уже ПОСЛЕ нас.
                return;
            }

            if (pendingScrollFrames > 0 && bodyScroll != null)
            {
                pendingScrollFrames--;
                bodyScroll.verticalNormalizedPosition = Mathf.Clamp01(pendingScroll);
                if (tabScroll != null) tabScroll.verticalNormalizedPosition = Mathf.Clamp01(pendingTabScroll);
            }

            if (backstoryText == null || backstoryElement == null || backstoryScroll == null) return;

            // НА НЕПОЛОЖИТЕЛЬНОЙ ШИРИНЕ НЕ МЕРЯЕМ ВОВСЕ. В кадре постройки прямоугольник ещё нулевой
            // (раскладка считается в Canvas.willRenderCanvases, ПОСЛЕ LateUpdate), а перенос по словам
            // на ширине 0 даёт по строке на знак — высота выходит огромной, клампится к пределу, и
            // блок предыстории на один кадр раздувался до 260 точек при КАЖДОЙ пересборке. Заодно это
            // портило возврат прокрутки: pendingScrollFrames считает долю от высоты содержимого, а та
            // в этом кадре была раздутой.
            float width = backstoryText.GetPixelAdjustedRect().size.x;
            if (width <= 0f) return;

            // Меряется ТЕКСТ ИЗ ФАЙЛА, а не backstoryText.text: второе — то, что InputField решил
            // показать, то есть обрезок по высоте прямоугольника, и мерить по нему значило бы
            // спрашивать у окна, какого размера должно быть окно.
            float textHeight = MeasureHeight(backstoryText, file == null ? "" : file.Backstory, width);

            float height = Mathf.Clamp(textHeight + 16f, MinBackstoryHeight, MaxBackstoryHeight);
            if (Mathf.Abs(backstoryElement.preferredHeight - height) > 0.5f)
                backstoryElement.preferredHeight = height;

            // Содержимое прокрутки — сам текст, и его прямоугольник обязан быть ВО ВСЮ высоту текста,
            // даже когда коробка ниже. Иначе InputField, у которого это textComponent, покажет ровно
            // столько строк, сколько влезло, и прокручивать станет нечего.
            var textRt = backstoryText.rectTransform;
            if (Mathf.Abs(textRt.sizeDelta.y - textHeight) > 0.5f)
                textRt.sizeDelta = new Vector2(textRt.sizeDelta.x, textHeight);

            // Прокрутка включается, только когда СОДЕРЖИМОМУ не хватает ВЬЮПОРТА: короткая предыстория
            // не должна уезжать под колесом мыши, которое игрок крутит, чтобы пролистать весь лист.
            //
            // Сравниваются сопоставимые величины, и это не придирка. Вьюпорт — это коробка минус её
            // поля (6 сверху и 6 снизу, см. BuildBackstory), а содержимое — сам текст. Сравнение
            // «блок с полями против предела» включало бы прокрутку раньше, чем текст перестал
            // влезать: в этой полосе ScrollRect стоял бы включённым впустую и через IScrollHandler
            // съедал колесо, не сдвигая ничего.
            bool needsScroll = textHeight > height - 12f + 0.5f;
            if (backstoryScroll.enabled != needsScroll)
            {
                backstoryScroll.enabled = needsScroll;
                backstoryScroll.vertical = needsScroll;
            }

            RevealCaret(width, textHeight, height - 12f);
        }

        /// <summary>Подвести прокрутку предыстории к каретке, если та ушла за край видимого.
        ///
        /// БЕЗ ЭТОГО ИГРОК ПЕЧАТАЕТ ВСЛЕПУЮ, начиная примерно с тринадцатой строки. Собственное
        /// слежение за кареткой у InputField отключено ЗДЕСЬ ЖЕ, и не по недосмотру: оно живёт в
        /// SetDrawRangeToContainCaretPosition, которое берёт пределы из прямоугольника textComponent,
        /// а мы этому прямоугольнику назначаем ПОЛНУЮ высоту текста (иначе прокручивать было бы
        /// нечего — см. выше). Влезает всё, m_DrawStart навсегда 0, показывается весь текст, и поле
        /// считает, что каретка и так видна. Видна она при этом внутри прямоугольника, а не внутри
        /// вьюпорта, который её и обрезает. Отобрав у поля слежение, обязаны дать своё.
        ///
        /// НЕ ВЕРНУЛИ ПРОКРУТКУ САМОМУ InputField (второй возможный ответ) намеренно: тогда высоту
        /// прямоугольника пришлось бы держать по вьюпорту, содержимого у ScrollRect не осталось бы, и
        /// вместе со слежением за кареткой вернулась бы невозможность пролистать длинную предысторию
        /// КОЛЕСОМ — читать её, не трогая, стало бы нельзя. Правило задачи 11 при этом цело: блок
        /// растёт до 260 точек, дальше прокручивается, ContentSizeFitter не появился, а короткая
        /// предыстория колесо по-прежнему не перехватывает (ScrollRect выключен).
        ///
        /// ПОДВОДИТ, А НЕ ДЕРЖИТ: только когда каретка или сам текст изменились с прошлого раза.
        /// Иначе колесо внутри поля не работало бы вовсе — прокрутка отскакивала бы к каретке в тот же
        /// кадр.</summary>
        void RevealCaret(float width, float textHeight, float viewportHeight)
        {
            if (backstoryInput == null || !backstoryInput.isFocused) return;

            string s = file == null || file.Backstory == null ? "" : file.Backstory;
            int caret = Mathf.Clamp(backstoryInput.caretPosition, 0, s.Length);
            if (caret == caretShown && s.Length == lengthShown) return;
            caretShown = caret;
            lengthShown = s.Length;

            if (!backstoryScroll.enabled) return;              // влезло целиком — подводить не к чему
            float scrollable = textHeight - viewportHeight;
            if (scrollable <= 0f) return;

            if (!CaretBand(backstoryText, s, caret, width, out float top, out float lineHeight)) return;

            // Сколько точек текста сейчас скрыто ВЫШЕ верхнего края вьюпорта. verticalNormalizedPosition
            // единица — самый верх, ноль — самый низ.
            float offset = (1f - backstoryScroll.verticalNormalizedPosition) * scrollable;
            // Запас в одну строку снизу: строка каретки должна оказаться видимой целиком даже если
            // генератор текста разошёлся с нашим счётом строк на единицу (пустая строка в самом конце).
            float lowest = top + lineHeight * 2f - viewportHeight;
            float highest = top;
            if (lowest > highest) lowest = highest;
            float wanted = Mathf.Clamp(offset, lowest, highest);
            if (Mathf.Abs(wanted - offset) <= 0.5f) return;

            backstoryScroll.verticalNormalizedPosition = Mathf.Clamp01(1f - wanted / scrollable);
        }

        /// <summary>Где внутри текста стоит строка с кареткой: `top` — сколько точек текста над её
        /// верхом, `lineHeight` — её высота. false, если посчитать не по чему.
        ///
        /// СТРОКА ИЩЕТСЯ ТЕМ ЖЕ СПОСОБОМ, КАКИМ ЕЁ ИЩЕТ САМ InputField (DetermineCharacterLine: первая
        /// строка, следующая за которой начинается ПОЗЖЕ каретки), и на том же полном тексте — так что
        /// это ровно та строка, в которой каретка и нарисована. Свой счёт строк («поделить длину на
        /// знаки в строке», как в полосе предупреждений) здесь не годится вовсе: перенос идёт по
        /// словам, и на первом же длинном слове счёт разошёлся бы с показанным.</summary>
        static bool CaretBand(Text t, string s, int caret, float width, out float top, out float lineHeight)
        {
            top = 0f;
            lineHeight = 0f;
            if (t == null || t.font == null || width <= 0f) return false;

            var settings = t.GetGenerationSettings(new Vector2(width, 0f));
            settings.verticalOverflow = VerticalWrapMode.Overflow;
            var generator = t.cachedTextGeneratorForLayout;
            if (!generator.Populate(s ?? "", settings)) return false;

            var lines = generator.lines;
            if (lines.Count == 0) return false;

            int index = lines.Count - 1;
            for (int i = 0; i < lines.Count - 1; i++)
                if (lines[i + 1].startCharIdx > caret) { index = i; break; }

            // topY убывает вниз, поэтому разность берётся от первой строки к нужной. Делится на
            // pixelsPerUnit по той же причине, что и в MeasureHeight: генератор считает в точках
            // текстуры, а раскладка — в точках холста.
            top = (lines[0].topY - lines[index].topY) / t.pixelsPerUnit;
            lineHeight = lines[index].height / t.pixelsPerUnit;
            return true;
        }

        /// <summary>Сколько точек занял бы ЦЕЛИКОМ текст `s`, набранный шрифтом и кеглем подписи `t`
        /// на ширине `width`.
        ///
        /// Ровно то же, что делает у себя внутри Text.preferredHeight, — с одной разницей, ради
        /// которой всё и написано: меряется ПЕРЕДАННАЯ строка, а не та, что лежит в подписи. Для
        /// подписи это одно и то же; для содержимого InputField — нет, там в подписи живёт обрезок.
        ///
        /// Ширина ПЕРЕДАЁТСЯ, а не спрашивается у подписи: звать это на нулевой ширине нельзя (см.
        /// LateUpdate), и проверка обязана стоять там, где есть чем ответить на «ещё рано».</summary>
        static float MeasureHeight(Text t, string s, float width)
        {
            if (t == null || t.font == null) return 0f;
            var settings = t.GetGenerationSettings(new Vector2(width, 0f));
            return t.cachedTextGeneratorForLayout.GetPreferredHeight(s ?? "", settings) / t.pixelsPerUnit;
        }

        // ── Пересборка ───────────────────────────────────────────────────────────

        /// <summary>Перерисовывает лист целиком — одна дорога вместо частичных обновлений.
        ///
        /// Отложенный Destroy, а НЕ DestroyImmediate: сюда попадают из обработчика нажатия (любое
        /// число на листе — кнопка), а DestroyImmediate уничтожил бы кнопку прямо посреди её
        /// собственного клика. SetParent(null) перед Destroy — потому что Destroy откладывается до
        /// конца кадра, и без отвязки старая раскладка ещё кадр делила бы место с новой.</summary>
        void Rebuild()
        {
            // Ссылки на предыстория-блок обнуляются ПЕРВЫМИ. Их читает LateUpdate, а пересборка может
            // не построить блок вовсе (пустая предыстория, непрочитанный справочник) — и ссылки
            // остались бы смотреть на уничтоженные объекты.
            backstoryText = null;
            backstoryInput = null;
            backstoryElement = null;
            backstoryScroll = null;
            // Каретка нового поля ещё нигде не показана: −1 не совпадёт ни с одной настоящей.
            caretShown = -1;
            lengthShown = -1;

            // Куда была прокручена середина — запомнить ДО сноса, вернуть после (см. поле pendingScroll).
            if (bodyScroll != null)
            {
                pendingScroll = bodyScroll.verticalNormalizedPosition;
                pendingScrollFrames = 3;
            }
            if (tabScroll != null) pendingTabScroll = tabScroll.verticalNormalizedPosition;
            bodyScroll = null;
            tabScroll = null;

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i).gameObject;
                child.transform.SetParent(null, false);
                Destroy(child);
            }

            var warnings = Warnings();
            float warnHeight = WarnBandHeight(warnings);
            if (warnHeight > 0f) BuildWarnBand(warnings, warnHeight);
            BuildTopBar();
            var content = BuildBody(warnHeight);

            if (sheet == null)
            {
                AddLabel(content, rules == null
                    ? "Справочник правил не загрузился, считать лист не по чему:\n" + rulesError
                    : "Лист не открыт.", 18, null);
                return;
            }

            BuildMain(content);
        }

        // ── Предупреждения ───────────────────────────────────────────────────────

        /// <summary>Что лист обязан сказать вслух, прежде чем игрок поверит числам. Пусто — полосы
        /// нет вовсе.</summary>
        List<string> Warnings()
        {
            var list = new List<string>();
            if (sheet == null) return list;

            if (rules != null && !string.IsNullOrEmpty(file.RulesId) && file.RulesId != rules.Id)
                list.Add($"Лист собран другим справочником ({file.RulesId}). Поля разрешены как смогли.");

            // Перечисляем, но НЕ вычищаем: выбор игрока, которого не знает нынешний справочник,
            // остаётся в файле — вернётся справочник, вернётся и выбор.
            if (sheet.UnknownIds.Count > 0)
                list.Add("Незнакомые записи (оставлены в файле как есть): "
                         + string.Join("; ", sheet.UnknownIds.ToArray()));

            if (sheet.Missing.Count > 0)
                list.Add("Чего не хватает: " + string.Join("; ", sheet.Missing.ToArray()));

            return list;
        }

        static int WarnLines(string message) =>
            Mathf.Max(1, Mathf.CeilToInt(message.Length / WarnCharsPerLine));

        float WarnBandHeight(List<string> warnings)
        {
            if (warnings.Count == 0) return 0f;
            float height = 20f;                                   // отступы полосы
            foreach (var w in warnings) height += WarnLines(w) * WarnLineHeight + 4f;
            return Mathf.Min(height, MaxWarnHeight);
        }

        void BuildWarnBand(List<string> warnings, float height)
        {
            var band = NewRect(transform, "Warnings", typeof(Image), typeof(VerticalLayoutGroup));
            band.anchorMin = new Vector2(0f, 1f);
            band.anchorMax = new Vector2(1f, 1f);
            band.pivot = new Vector2(0.5f, 1f);
            // Полоса «чего не хватает» под шапкой (p07): accent-soft, скругление 12, поля 12 / 24.
            band.offsetMin = new Vector2(24f, -(TopBarHeight + 12f + height));
            band.offsetMax = new Vector2(-24f, -(TopBarHeight + 12f));
            SoftUi.Plate(band.gameObject, WarnFill.Value, SoftMetrics.ChoiceRadius);

            var vlg = band.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(14, 14, 8, 8);
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;

            foreach (var w in warnings)
            {
                var label = SoftUi.Label(band, w, WarnFontSize);
                ThemeService.Tag(label, ThemeRole.AccentSoftText);
                SoftUi.LayoutOf(label.gameObject).preferredHeight =
                    WarnLines(w) * WarnLineHeight;
            }

            // КНОПКИ «Доделать в мастере» ЗДЕСЬ БОЛЬШЕ НЕТ, и это не потеря. Дорога в мастер теперь
            // открыта всегда — кнопкой «Изменить» в шапке листа (задача 11б), а вторая кнопка в ту
            // же дверь появлялась бы и исчезала вместе с полосой предупреждений. Дверь, которая
            // переезжает по экрану в зависимости от того, всё ли заполнено, не запоминается; одна
            // дверь на постоянном месте — запоминается. Строка «Чего не хватает» осталась на месте и
            // говорит ровно то же, что говорила.
        }

        /// <summary>Открыть мастер на ЭТОМ же персонаже и с ЕГО путём. Путь передаётся намеренно:
        /// OpenWizard без него забудет, откуда лист открыт, и первое «Сохранить» после доделки
        /// спросило бы имя файла заново.</summary>
        void BackToWizard()
        {
            var root = PlayerPrepScreenController.Instance;
            if (root == null) return;
            root.OpenWizard(file, root.CurrentPath);
        }

        // ── Обвязка ──────────────────────────────────────────────────────────────

        /// <summary>Прокручиваемая середина: ScrollRect + Viewport(RectMask2D) + Content
        /// (VerticalLayoutGroup + ContentSizeFitter) — та же связка, что у мастера и у всех боковых
        /// панелей проекта. Лист целиком в экран не помещается никогда.</summary>
        Transform BuildBody(float warnHeight)
        {
            var scrollRt = NewRect(transform, "Body", typeof(ScrollRect));
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(24f, 16f);
            scrollRt.offsetMax = new Vector2(-24f, -(TopBarHeight + 12f + (warnHeight > 0f ? warnHeight + 12f : 0f)));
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

            var content = NewRect(viewport, "Content", typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            var vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.padding = new RectOffset(0, 0, 0, 0);
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            content.anchoredPosition = Vector2.zero;
            scroll.content = content;
            // Лист помещается на один экран (p07): содержимое не ниже окна, лишняя высота уходит во
            // вкладки. Прокрутка остаётся запасной — для низких окон (21:9 и т. п.).
            content.gameObject.AddComponent<MinHeightOfViewport>().Init(viewport);

            bodyScroll = scroll;
            return content;
        }

        /// <summary>Шапка листа (p07): spine 96. «← Листы», портрет 60 (нажатие — выбрать или убрать),
        /// имя (правится прямо здесь) и «Плут · Эльф · Преступник», уровень; справа ряд действий —
        /// «Изменить», «Повысить уровень», «План прокачки ▸», «Сохранить как…» на spine-raised и главная
        /// «Сохранить», под ним имя файла и «есть несохранённые изменения».</summary>
        void BuildTopBar()
        {
            var bar = NewRect(transform, "TopBar", typeof(Image), typeof(HorizontalLayoutGroup));
            bar.anchorMin = new Vector2(0f, 1f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(0.5f, 1f);
            bar.offsetMin = new Vector2(0f, -TopBarHeight);
            bar.offsetMax = Vector2.zero;
            ThemeService.Tag(bar.GetComponent<Image>(), ThemeRole.Spine);
            var h = bar.GetComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(24, 24, 0, 0);
            h.spacing = 18f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;

            var root = PlayerPrepScreenController.Instance;
            bool live = sheet != null && file != null && rules != null;

            var back = SoftUi.Button(bar, "← Листы", AskBackToList, SoftButtonKind.Ghost);
            SoftUi.SetInk(back, ThemeRole.SpineMuted);
            SoftUi.Hint(back, "К списку листов");

            if (sheet != null && file != null)
            {
                BuildAvatar(bar);

                var who = NewRect(bar, "Who", typeof(VerticalLayoutGroup));
                var wv = who.GetComponent<VerticalLayoutGroup>();
                wv.spacing = 2f;
                wv.childControlWidth = true; wv.childControlHeight = true;
                wv.childForceExpandWidth = true; wv.childForceExpandHeight = false;
                var wle = SoftUi.LayoutOf(who.gameObject);
                wle.preferredWidth = 420f;
                wle.flexibleWidth = 0.01f;
                var nameInput = AddInput(who, file.Name, "Без имени", v => file.Name = v,
                    multiline: false, height: 36f, fontSize: 26, textColor: ThemeRole.SpineText);
                // имя — как заголовок, а не как поле: заливка прозрачная, текст жирный
                ThemeService.Tag(nameInput.GetComponent<Image>(), ThemeRole.Spine, 0f);
                nameInput.textComponent.fontStyle = FontStyle.Bold;
                nameInput.textComponent.fontSize = 26;
                if (nameInput.placeholder is Text ph) { ph.fontSize = 26; ThemeService.Tag(ph, ThemeRole.SpineMuted); }
                nameInput.onEndEdit.AddListener(_ => RequestRefresh());
                SoftUi.Hint(nameInput, "Имя персонажа", "Нажмите, чтобы переименовать");
                var subtitle = SoftUi.Label(who, Subtitle(), SoftMetrics.BodySize, ThemeRole.SpineMuted);
                subtitle.horizontalOverflow = HorizontalWrapMode.Overflow;

                SoftUi.Label(bar, $"{sheet.Level} уровень", 16, ThemeRole.SpineHeading, bold: true);
                // «−» — понизить уровень (раньше — строка «Уровень» в теле листа). Повышение — кнопкой справа.
                var down = SoftUi.Button(bar, "−", () => { LevelPlanOps.LevelDown(file); Refresh(); }, SoftButtonKind.Ghost);
                SoftUi.SetInk(down, ThemeRole.SpineMuted);
                if (sheet.Level <= 1) SoftUi.SetEnabled(down, false);
                SoftUi.Hint(down, "Понизить уровень", "Снять последний уровень. Выборы плана прокачки сохранятся.");
            }

            var spacer = NewRect(bar, "Spacer");
            SoftUi.LayoutOf(spacer.gameObject).flexibleWidth = 1f;

            var right = NewRect(bar, "Actions", typeof(VerticalLayoutGroup));
            var rv = right.GetComponent<VerticalLayoutGroup>();
            rv.spacing = 8f;
            rv.childAlignment = TextAnchor.MiddleRight;
            rv.childControlWidth = true; rv.childControlHeight = true;
            rv.childForceExpandWidth = false; rv.childForceExpandHeight = false;

            var buttons = NewRect(right, "Buttons", typeof(HorizontalLayoutGroup));
            var bh = buttons.GetComponent<HorizontalLayoutGroup>();
            bh.spacing = 6f;
            bh.childControlWidth = true; bh.childControlHeight = true;
            bh.childForceExpandWidth = false; bh.childForceExpandHeight = false;
            bool canRaise = live && sheet.Level < 20 && CurrentClass() != null && file.Level >= 1;
            SpineButton(buttons, "Изменить", BackToWizard, root != null && file != null);
            SpineButton(buttons, "Повысить уровень", RaiseLevel, canRaise);
            SpineButton(buttons, "План прокачки ▸", () => OpenPlan(0), live);
            SpineButton(buttons, "Сохранить как…", SaveAsThroughRoot, root != null);
            var save = SoftUi.Button(buttons, "Сохранить", SaveThroughRoot, SoftButtonKind.Primary);
            if (root == null) SoftUi.SetEnabled(save, false);

            if (root != null)
            {
                string fileName = string.IsNullOrEmpty(root.CurrentPath)
                    ? "ещё не сохранён" : System.IO.Path.GetFileName(root.CurrentPath);
                string status = root.HasUnsavedChanges
                    ? $"{fileName} · <color=#{ColorUtility.ToHtmlStringRGB(ThemeService.Get(ThemeRole.SpineHeading))}>есть несохранённые изменения</color>"
                    : fileName;
                var line = SoftUi.Label(right, status, SoftMetrics.CaptionSize, ThemeRole.SpineMuted, anchor: TextAnchor.MiddleRight);
                line.supportRichText = true;
                if (!string.IsNullOrEmpty(root.CurrentPath)) SoftUi.Hint(line, root.CurrentPath);
            }
        }

        static void SpineButton(Transform parent, string label, Action onClick, bool enabled)
        {
            var b = SoftUi.Button(parent, label, onClick);
            SoftUi.SetFill(b, ThemeRole.SpineRaised);
            SoftUi.SetInk(b, ThemeRole.SpineText);
            if (!enabled) SoftUi.SetEnabled(b, false);
        }

        /// <summary>Портрет 60 × 60 на spine-raised; без картинки — первая буква имени. Нажатие: нет
        /// портрета — сразу выбор файла; есть — окно «Заменить… / Убрать».</summary>
        void BuildAvatar(Transform bar)
        {
            var rt = NewRect(bar, "Avatar");
            var plate = SoftUi.Plate(rt.gameObject, ThemeRole.SpineRaised, SoftMetrics.CardRadius);
            var le = SoftUi.LayoutOf(rt.gameObject);
            le.minWidth = le.preferredWidth = AvatarSide;
            le.minHeight = le.preferredHeight = AvatarSide;
            if (portrait != null)
            {
                var pic = NewRect(rt, "Picture", typeof(Image));
                pic.anchorMin = Vector2.zero; pic.anchorMax = Vector2.one;
                pic.offsetMin = new Vector2(3f, 3f); pic.offsetMax = new Vector2(-3f, -3f);
                var img = pic.GetComponent<Image>();
                img.sprite = portrait;
                img.preserveAspect = true;
                img.raycastTarget = false;
            }
            else
            {
                var letter = SoftUi.Label(rt, WorldGen.PlayerPrep.Data.SheetCardText.Initial(file.Name), 28,
                    ThemeRole.SpineText, bold: true, anchor: TextAnchor.MiddleCenter);
                letter.raycastTarget = false;
                StretchInside(letter.rectTransform);
            }
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = plate;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(PortraitMenu);
            SoftUi.Hint(rt, "Портрет", portrait != null ? "Заменить или убрать портрет" : "Выбрать картинку для портрета");
        }

        void PortraitMenu()
        {
            bool hasPortrait = file.Portrait != null && file.Portrait.Length > 0;
            if (!hasPortrait) { PickPortrait(); return; }
            SoftDialog.Show(this, "Портрет", "Заменить картинку или убрать портрет с листа?", null,
                new SoftDialog.Choice("Отмена", SoftButtonKind.Normal, null),
                new SoftDialog.Choice("Убрать", SoftButtonKind.Danger, () => SetPortrait(null)),
                new SoftDialog.Choice("Заменить…", SoftButtonKind.Primary, PickPortrait));
        }

        void RaiseLevel()
        {
            if (file == null || rules == null) return;
            var steps = LevelPlanOps.LevelUp(file, rules);
            LevelChoiceOps.ApplyPlanFor(file, file.Level);
            if (steps.Any(s => s.Kind == "subclass" || s.Kind == "asi")) OpenPlan(file.Level);
            else Refresh();
        }

        /// <summary>Открыть панель плана. Лист пересчитывается ПО ЗАКРЫТИИ — панель правит тот же
        /// файл, из которого он считается.
        ///
        /// Замыкание идёт через корень, а не через this, и проверяет `Sheet != null`, а НЕ
        /// `Sheet?.Refresh()`: у UnityEngine.Object сравнение с null знает про уничтоженные объекты, а
        /// оператор `?.` — нет, он проверил бы настоящую ссылку и пропустил вызов дальше, к
        /// MissingReferenceException (см. PlayerPrepScreenController.Sheet).</summary>
        void OpenPlan(int highlightLevel)
        {
            if (file == null || rules == null) return;
            LevelPlanView.Open(file, rules, highlightLevel, () =>
            {
                var root = PlayerPrepScreenController.Instance;
                if (root == null) return;
                if (root.Sheet != null) root.Sheet.Refresh();
            });
        }

        /// <summary>Вопрос про несохранённое задаёт КОРЕНЬ: снимок сохранённого состояния знает
        /// только он, и вторая копия этого разговора здесь отвечала бы на один и тот же вопрос иначе,
        /// чем такая же копия в мастере. Заодно исчезла проверка «if (this == null)» — замыкание,
        /// живущее через кадр, теперь принадлежит корню и проверяет себя само.</summary>
        void AskBackToList()
        {
            var root = PlayerPrepScreenController.Instance;
            if (root == null) return;
            root.AskBeforeLeaving("Вернуться к списку листов?", root.BackToList);
        }

        /// <summary>«Сохранить» ОТВЕЧАЕТ ВСЛУХ, ровно как у мастера: молчаливая запись в уже известный
        /// путь неотличима от бездействия, а проверить человеку нечем. Сообщение — только при удавшейся
        /// записи: про отменённый диалог имени говорить нечего, а про упавшую запись уже сказал
        /// SaveCurrent, и наше сообщение сменило бы его собой (ConfirmDialog держит один диалог).</summary>
        void SaveThroughRoot()
        {
            var root = PlayerPrepScreenController.Instance;
            if (root == null) return;
            bool saved = root.SaveCurrent();
            Rebuild();   // показать путь, если он только что появился
            if (saved)
                ConfirmDialog.ShowInfo(SoftUi.Font, "Лист сохранён",
                    string.IsNullOrEmpty(root.CurrentPath) ? "" : "Файл: " + root.CurrentPath);
        }

        /// <summary>«Сохранить как…» МОЛЧИТ в ответ, и это не забывчивость. Сказать «лист сохранён»
        /// здесь не по чему: SaveCurrentAs ничего не возвращает, а отменённый диалог имени оставляет
        /// CurrentPath прежним — на уже сохранённом листе радостное сообщение выскочило бы после
        /// отмены, когда не записано ничего. Хуже того, при упавшей записи SaveCurrentAs сам
        /// показывает «Не удалось сохранить лист», а ConfirmDialog держит на экране ровно один диалог:
        /// наше сообщение СМЕНИЛО БЫ СОБОЙ рассказ об ошибке.
        ///
        /// Ответ игроку тут и так есть — сам диалог выбора имени файла: «первое в жизни сохранение
        /// спрашивает имя, и диалог сам по себе служит ответом» (SaveCurrent). «Сохранить как…»
        /// спрашивает имя ВСЕГДА, значит и отвечает всегда.</summary>
        void SaveAsThroughRoot()
        {
            var root = PlayerPrepScreenController.Instance;
            if (root == null) return;
            root.SaveCurrentAs();
            Rebuild();   // показать новый путь в шапке
        }

        // ── Шапка ────────────────────────────────────────────────────────────────

        /// <summary>Выбрать портрет. Отменённый диалог отдаёт null, и затирать им уже выбранный
        /// портрет нельзя: отмена значит «ничего не менять», а не «убрать» — убирает отдельная
        /// кнопка. То же правило и та же формулировка, что в прежний мастер (PickPortrait).</summary>
        void PickPortrait()
        {
            try
            {
                var bytes = PortraitImport.PickAndDownscale();
                if (bytes == null || bytes.Length == 0) return;
                SetPortrait(bytes);
            }
            catch (Exception ex)
            {
                ConfirmDialog.ShowInfo(SoftUi.Font, "Не удалось загрузить портрет", ex.Message);
            }
        }

        /// <summary>Поменять портрет в файле и на экране. null убирает его вовсе.
        ///
        /// СТАРЫЙ СПРАЙТ ОСВОБОЖДАЕТСЯ ЗДЕСЬ, и это не педантизм: спрайт держит текстуру до 512 точек,
        /// сборщик мусора Unity её сам не заберёт, и десяток примерок портрета оставил бы десяток
        /// текстур в памяти — без единой строчки в журнале.
        ///
        /// ЕДИНСТВЕННАЯ ПРАВКА ЛИСТА, КОТОРОЙ ХВАТАЕТ Rebuild. Портрет меняет файл, но не меняет ни
        /// одного посчитанного числа: SheetMath.Compute байтов портрета не читает вовсе, и в
        /// «Чего не хватает» его нет (весь список — SheetMathSkills.cs:120-145: имя, вид, класс,
        /// предыстория, характеристики, прибавки, навыки, компетентность, подкласс). Пересчитывать
        /// нечего, перерисовать — есть что.
        ///
        /// И зовётся это ПРЯМО СЕЙЧАС, а не через RequestRefresh: сюда попадают из onClick, а он
        /// выполняется на ОТПУСКАНИИ, когда щелчок уже разослан, — то самое условие, ради которого
        /// правки из полей ввода откладываются.</summary>
        void SetPortrait(byte[] bytes)
        {
            ReleasePortrait();
            file.Portrait = bytes;
            portrait = MakeSprite(bytes);
            Rebuild();
        }

        void ReleasePortrait()
        {
            if (portrait == null) return;
            var texture = portrait.texture;
            Destroy(portrait);
            if (texture != null) Destroy(texture);
            portrait = null;
        }

        /// <summary>«полурослик · плут 5 · вор · солдат». Случаев на каждое место ТРИ, и ни один не
        /// подменяется соседним: имя нашлось — пишем имя; выбора нет — «вид не выбран»; выбор есть, а
        /// справочник его не знает — «вид: неизвестно «aasimar»».
        ///
        /// Раньше третий случай склеивался со вторым, и лист врал под собственным предупреждением: в
        /// полосе стояло «неизвестно «aasimar»», а строкой ниже — «вид не выбран». У класса вместе с
        /// именем пропадал ещё и уровень, хотя уровень известен всегда и от класса не зависит.</summary>
        string Subtitle()
        {
            var parts = new List<string>();
            parts.Add(Part(RaceName(), file.RaceId, "вид", "вид не выбран"));
            parts.Add(ClassPart());
            // Подкласса может не быть вовсе — тогда и места под него в строке нет. А вот выбранный,
            // но незнакомый справочнику показывается наравне с остальными.
            //
            // Спрашивается ПОСЧИТАННЫЙ подкласс, а не file.SubclassId. Разница видна после «−»: выбор
            // в файле остаётся (это выбор, а не состояние), но на 2 уровне подкласса у персонажа ещё
            // нет — а подзаголовок печатал «плут 2 · вор». Проверять «дорос ли» здесь нельзя: то же
            // условие уже стоит в чистом слое, где строится «Подкласс не выбран».
            if (!string.IsNullOrEmpty(sheet.ActiveSubclassId))
                parts.Add(Part(SubclassName(), sheet.ActiveSubclassId, "подкласс", ""));
            parts.Add(Part(BackgroundName(), file.BackgroundId, "предыстория", "предыстория не выбрана"));
            return string.Join(" · ", parts.ToArray());
        }

        /// <summary>«плут 5», «класс не выбран, 5 уровень», «класс: неизвестно «bogus», 5 уровень».
        /// Уровень стоит РЯДОМ с классом, но приходит не от него — поэтому вместе с именем не исчезает.
        ///
        /// Берётся ГОТОВЫМ из чистого слоя (sheet.Level, прижатый к 1–20). Прижимай его лист сам —
        /// на файле с уровнем 25 подпись сказала бы «плут 25» над числами, посчитанными для
        /// двадцатого, и это была бы вторая копия правила, которую никто не проверяет.</summary>
        string ClassPart()
        {
            string name = ClassName();
            if (!string.IsNullOrEmpty(name)) return $"{name.ToLowerInvariant()} {sheet.Level}";
            return $"{Part(null, file.ClassId, "класс", "класс не выбран")}, {sheet.Level} уровень";
        }

        /// <summary>Имя из справочника строчными, «не выбрано» либо «неизвестно «id»» — три разных
        /// ответа на три разных случая. Идентификатор печатается КАК ЕСТЬ, без ToLowerInvariant: он не
        /// текст для чтения, а то, что игрок будет искать глазами в своём .dndchar, и «Aasimar»,
        /// показанный как «aasimar», он там не найдёт.
        ///
        /// ВИДЕН ПАНЕЛИ ПЛАНА (LevelPlanView), и это нарочно: там те же три случая на имя подкласса и
        /// имя черты. Своя копия этой тройки склеила бы «выбран незнакомый» с «не выбран» — ровно та
        /// подмена случая, из-за которой лист врал под собственным предупреждением. Правил из слоя
        /// Data здесь нет: это способ ПОКАЗАТЬ, а не посчитать.</summary>
        internal static string Part(string name, string id, string what, string absent)
        {
            if (!string.IsNullOrEmpty(name)) return name.ToLowerInvariant();
            return string.IsNullOrEmpty(id) ? absent : $"{what}: неизвестно «{id}»";
        }

        string RaceName() => rules == null ? null
            : CharacterRules.RaceOf(file, rules)?.Name;

        ClassDef CurrentClass() => rules == null ? null
            : rules.Classes.FirstOrDefault(c => c.Id == file.ClassId);

        string ClassName() => CurrentClass()?.Name;

        string SubclassName() => CurrentClass()?.Subclasses
            .FirstOrDefault(s => s.Id == file.SubclassId)?.Name;

        string BackgroundName() => rules == null ? null
            : CharacterRules.BackgroundOf(file, rules)?.Name;

        // ── Две колонки ──────────────────────────────────────────────────────────

        /// <summary>Знак у бонуса ставит чистый слой — тот же, что собирает строки Explain. Своя копия
        /// здесь означала бы «+0 ловкость» в объяснении и «0» в самом числе прямо над ним.</summary>
        static string Signed(int v) => SheetMath.Signed(v);

        // ── Нижние разделы ───────────────────────────────────────────────────────

        // ── Одноэкранный лист (макет p07) ─────────────────────────────────────────

        const float LeftWidth = 420f;    // 320 в макете на 1440 ≈ 420 на холсте 1920
        const float MiddleWidth = 380f;  // 290 в макете

        /// <summary>Три колонки: характеристики со спасбросками и «Бой и защита» → навыки → атаки и
        /// вкладки. Объяснение каждого числа — во всплывающей подсказке (раньше раскрывалось строкой
        /// под числом; на листе в один экран раскрываться некуда).</summary>
        void BuildMain(Transform content)
        {
            var row = NewRect(content, "Main", typeof(HorizontalLayoutGroup));
            SoftUi.LayoutOf(row.gameObject).flexibleHeight = 1f;
            var h = row.GetComponent<HorizontalLayoutGroup>();
            h.spacing = 12f;
            h.childAlignment = TextAnchor.UpperLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = true;

            var left = Column(row, "Left");
            FixWidth(left, LeftWidth);
            left.GetComponent<VerticalLayoutGroup>().spacing = 12f;
            BuildAbilitiesCard(left);
            BuildCombatCard(left);

            var middle = Column(row, "Middle");
            FixWidth(middle, MiddleWidth);
            BuildSkillsCard(middle);

            var right = Column(row, "Right");
            var rightLe = SoftUi.LayoutOf(right.gameObject);
            rightLe.preferredWidth = 0f;
            rightLe.flexibleWidth = 1f;
            right.GetComponent<VerticalLayoutGroup>().spacing = 12f;
            BuildAttacksCard(right);
            BuildTabs(right);
        }

        static void FixWidth(Transform column, float width)
        {
            var le = SoftUi.LayoutOf(column.gameObject);
            le.minWidth = le.preferredWidth = width;
            le.flexibleWidth = 0f;
        }

        /// <summary>Карточка листа (rw-card): заголовок 17 и приглушённая пометка справа.</summary>
        static RectTransform SheetCard(Transform parent, string title, string note = null, float spacing = 6f)
        {
            var card = SoftUi.Card(parent);
            var v = card.GetComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(16, 16, 14, 14);
            v.spacing = spacing;
            var head = GridRow(card, "Head", 0f, 8f);
            head.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.LowerLeft;
            SoftUi.Label(head, title, 17, ThemeRole.Txt, bold: true);
            var gap = NewRect(head, "Gap");
            SoftUi.LayoutOf(gap.gameObject).flexibleWidth = 1f;
            if (!string.IsNullOrEmpty(note)) SoftUi.Label(head, note, SoftMetrics.CaptionSize, ThemeRole.Mut);
            return card;
        }

        static RectTransform GridRow(Transform parent, string name, float height, float spacing = 8f)
        {
            var row = NewRect(parent, name, typeof(HorizontalLayoutGroup));
            var h = row.GetComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            if (height > 0f)
            {
                var le = SoftUi.LayoutOf(row.gameObject);
                le.minHeight = le.preferredHeight = height;
            }
            return row;
        }

        /// <summary>Ячейка строки: width &gt; 0 — фиксированная ширина, иначе — весь остаток.</summary>
        static Text Cell(Transform row, string text, int size, ThemeRole role, float width, TextAnchor anchor,
                         bool bold = false)
        {
            var t = SoftUi.Label(row, text, size, role, bold: bold, anchor: anchor);
            var le = SoftUi.LayoutOf(t.gameObject);
            if (width > 0f) { le.minWidth = le.preferredWidth = width; le.flexibleWidth = 0f; }
            else { le.preferredWidth = 0f; le.flexibleWidth = 1f; }
            return t;
        }

        static void HairRule(Transform parent)
        {
            var rule = NewRect(parent, "Rule", typeof(Image));
            var img = rule.GetComponent<Image>();
            img.raycastTarget = false;
            ThemeService.Tag(img, ThemeRole.Border);
            var le = SoftUi.LayoutOf(rule.gameObject);
            le.minHeight = le.preferredHeight = 1f;
            le.flexibleHeight = 0f;
        }

        /// <summary>Метка владения: пустой кружок — нет, золотой — владение, золотой в кольце —
        /// компетентность.</summary>
        static void Dot(Transform row, bool proficient, bool expertise)
        {
            var box = NewRect(row, "Dot");
            var le = SoftUi.LayoutOf(box.gameObject);
            le.minWidth = le.preferredWidth = 12f;
            le.minHeight = le.preferredHeight = 12f;
            le.flexibleWidth = 0f;
            var dot = NewRect(box, "Mark", typeof(Image));
            dot.anchorMin = dot.anchorMax = new Vector2(0.5f, 0.5f);
            dot.sizeDelta = new Vector2(8f, 8f);
            var img = dot.GetComponent<Image>();
            img.raycastTarget = false;
            img.type = Image.Type.Sliced;
            img.sprite = proficient ? SoftSprites.Rounded(4) : SoftSprites.Ring(4, 1.5f);
            ThemeService.Tag(img, proficient ? ThemeRole.Accent : ThemeRole.Disabled);
            if (!expertise) return;
            var ring = NewRect(box, "Ring", typeof(Image));
            ring.anchorMin = ring.anchorMax = new Vector2(0.5f, 0.5f);
            ring.sizeDelta = new Vector2(12f, 12f);
            var ri = ring.GetComponent<Image>();
            ri.sprite = SoftSprites.Ring(6, 1.5f);
            ri.type = Image.Type.Sliced;
            ri.raycastTarget = false;
            ThemeService.Tag(ri, ThemeRole.Accent);
        }

        /// <summary>Подсказка-объяснение на строке или плитке. Подсказке нужна цель, ловящая луч, —
        /// прозрачная заливка во всю строку, если своей нет.</summary>
        static void Explain(RectTransform target, string title, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (target.GetComponent<Graphic>() == null)
                ThemeService.Tag(target.gameObject.AddComponent<Image>(), ThemeRole.Bg, 0f);
            SoftUi.Hint(target, title, text);
        }

        /// <summary>«Характеристики»: МОД крупно · название и СОКР · значение · спасбросок с меткой.</summary>
        void BuildAbilitiesCard(Transform column)
        {
            var card = SheetCard(column, "Характеристики");
            var caps = GridRow(card, "Captions", 16f);
            Cell(caps, "МОД", 11, ThemeRole.Mut, 44f, TextAnchor.MiddleCenter);
            Cell(caps, "", 11, ThemeRole.Mut, 0f, TextAnchor.MiddleLeft);
            Cell(caps, "ЗНАЧ", 11, ThemeRole.Mut, 52f, TextAnchor.MiddleCenter);
            Cell(caps, "СПАСБР.", 11, ThemeRole.Mut, 70f, TextAnchor.MiddleRight);
            foreach (var id in SheetMath.AbilityOrder())
            {
                HairRule(card);
                var save = sheet.Saves.FirstOrDefault(x => x.AbilityId == id);
                var row = GridRow(card, "Ability_" + id, 44f);
                Cell(row, Signed(sheet.Modifiers.Get(id)), 26, ThemeRole.Txt, 44f, TextAnchor.MiddleCenter, bold: true);
                var names = NewRect(row, "Names", typeof(VerticalLayoutGroup));
                var nv = names.GetComponent<VerticalLayoutGroup>();
                nv.childAlignment = TextAnchor.MiddleLeft;
                nv.childControlWidth = true; nv.childControlHeight = true;
                nv.childForceExpandWidth = true; nv.childForceExpandHeight = false;
                var nle = SoftUi.LayoutOf(names.gameObject);
                nle.preferredWidth = 0f; nle.flexibleWidth = 1f;
                SoftUi.Label(names, SheetMath.AbilityName(id), SoftMetrics.BodySize, ThemeRole.Txt, bold: true);
                SoftUi.Label(names, SheetMath.AbilityShort(id), SoftMetrics.CaptionSize, ThemeRole.Mut);
                Cell(row, sheet.Total.Get(id).ToString(), 15, ThemeRole.Txt, 52f, TextAnchor.MiddleCenter);
                var saveBox = GridRow(row, "Save", 0f, 6f);
                saveBox.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
                var sle = SoftUi.LayoutOf(saveBox.gameObject);
                sle.minWidth = sle.preferredWidth = 70f;
                sle.flexibleWidth = 0f;
                if (save != null)
                {
                    Dot(saveBox, save.Proficient, false);
                    SoftUi.Label(saveBox, Signed(save.Bonus), SoftMetrics.BodySize, ThemeRole.Txt, bold: true,
                        anchor: TextAnchor.MiddleRight);
                }
                string explain = sheet.AbilityExplain.TryGetValue(id, out var ae) ? ae : null;
                if (save != null && !string.IsNullOrEmpty(save.Explain))
                    explain = string.IsNullOrEmpty(explain) ? "Спасбросок: " + save.Explain
                                                            : explain + "\nСпасбросок: " + save.Explain;
                Explain(row, SheetMath.AbilityName(id), explain);
            }
        }

        /// <summary>«Бой и защита»: шесть плиток (хиты — тёмная), пассивная Внимательность и свои хиты.</summary>
        void BuildCombatCard(Transform column)
        {
            var card = SheetCard(column, "Бой и защита", spacing: 10f);
            var tiles = new (string Value, string Caption, string Explain, bool Dark)[]
            {
                (sheet.MaxHp.ToString(), file.MaxHpOverride.HasValue ? "Хиты (свои)" : "Хиты", sheet.MaxHpExplain, true),
                (sheet.ArmorClass.ToString(), "КД", sheet.ArmorClassExplain, false),
                (Signed(sheet.Initiative), "Инициатива", sheet.InitiativeExplain, false),
                (sheet.Speed + " фт", "Скорость", sheet.SpeedExplain, false),
                (string.IsNullOrEmpty(sheet.HitDie) ? "—" : sheet.HitDie, "Кость хитов", null, false),
                (Signed(sheet.ProficiencyBonus), "Мастерство", sheet.ProficiencyExplain, false),
            };
            for (int r = 0; r < 2; r++)
            {
                var line = GridRow(card, "Tiles" + r, 0f, 6f);
                line.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = true;
                for (int c = 0; c < 3; c++)
                {
                    var t = tiles[r * 3 + c];
                    var tile = NewRect(line, "Tile_" + t.Caption, typeof(VerticalLayoutGroup));
                    SoftUi.Plate(tile.gameObject, t.Dark ? ThemeRole.Selected : ThemeRole.Panel2, SoftMetrics.ControlRadius);
                    var tv = tile.GetComponent<VerticalLayoutGroup>();
                    tv.padding = new RectOffset(4, 4, 8, 8);
                    tv.childAlignment = TextAnchor.MiddleCenter;
                    tv.childControlWidth = true; tv.childControlHeight = true;
                    tv.childForceExpandWidth = true; tv.childForceExpandHeight = false;
                    var tle = SoftUi.LayoutOf(tile.gameObject);
                    tle.preferredWidth = 0f; tle.flexibleWidth = 1f;
                    var ink = t.Dark ? ThemeRole.OnSelected : ThemeRole.Txt;
                    SoftUi.Label(tile, t.Value, 22, ink, bold: true, anchor: TextAnchor.MiddleCenter);
                    var cap = SoftUi.Label(tile, t.Caption, SoftMetrics.CaptionSize, ink, anchor: TextAnchor.MiddleCenter);
                    ThemeService.Tag(cap, ink, 0.8f);
                    Explain(tile, t.Caption, t.Explain);
                }
            }

            int? passive = SheetMath.PassivePerception(sheet);
            if (passive.HasValue)
            {
                var pr = GridRow(card, "Passive", 20f);
                Cell(pr, "Пассивная Внимательность", SoftMetrics.SmallSize, ThemeRole.Mut, 0f, TextAnchor.MiddleLeft);
                Cell(pr, passive.Value.ToString(), SoftMetrics.SmallSize, ThemeRole.Txt, 40f, TextAnchor.MiddleRight, bold: true);
                Explain(pr, "Пассивная Внимательность", "10 + бонус навыка Внимательность");
            }

            // Свои хиты (броски вместо среднего) — раньше отдельной строкой листа.
            var hp = GridRow(card, "HpOverride", 30f);
            Cell(hp, "Свои хиты", SoftMetrics.SmallSize, ThemeRole.Mut, 0f, TextAnchor.MiddleLeft);
            var input = AddInput(hp, file.MaxHpOverride.HasValue ? file.MaxHpOverride.Value.ToString() : "",
                "среднее", v => file.MaxHpOverride = SheetEdits.ParseMaxHpOverride(v),
                multiline: false, height: 30f, fontSize: 15);
            input.contentType = InputField.ContentType.IntegerNumber;
            input.onEndEdit.AddListener(_ => RequestRefresh());
            var ile = input.GetComponent<LayoutElement>();
            ile.minWidth = ile.preferredWidth = 90f;
            ile.flexibleWidth = 0f;
            SoftUi.Hint(input, "Свои хиты", "Если хиты бросали кубами — впишите итог. Пусто — среднее по правилам.");
            var avg = SoftUi.Button(hp, "Среднее", () => { file.MaxHpOverride = null; Refresh(); },
                file.MaxHpOverride.HasValue);
            var avgLe = SoftUi.LayoutOf(avg.gameObject);
            avgLe.minHeight = avgLe.preferredHeight = 30f;
        }

        /// <summary>«Навыки»: метка · название · СОКР · бонус; без владения — приглушённо.</summary>
        void BuildSkillsCard(Transform column)
        {
            var card = SheetCard(column, "Навыки", "● владение · ◉ компетентность", spacing: 0f);
            SoftUi.LayoutOf(card.gameObject).flexibleHeight = 1f;
            foreach (var skill in sheet.Skills)
            {
                var row = GridRow(card, "Skill_" + skill.SkillId, 24f);
                Dot(row, skill.Proficient, skill.Expertise);
                Cell(row, skill.Name, SoftMetrics.SmallSize, skill.Proficient ? ThemeRole.Txt : ThemeRole.Mut, 0f,
                    TextAnchor.MiddleLeft);
                Cell(row, SheetMath.AbilityShort(skill.AbilityId), 11, ThemeRole.Mut, 32f, TextAnchor.MiddleLeft);
                Cell(row, Signed(skill.Bonus), SoftMetrics.SmallSize, ThemeRole.Txt, 28f, TextAnchor.MiddleRight, bold: true);
                string text = skill.Explain;
                if (!string.IsNullOrEmpty(skill.Hint))
                    text = string.IsNullOrEmpty(text) ? skill.Hint : skill.Hint + "\n" + text;
                Explain(row, skill.Name, text);
            }
            var filler = NewRect(card, "Filler");
            SoftUi.LayoutOf(filler.gameObject).flexibleHeight = 1f;
        }

        /// <summary>«Атаки»: оружие из снаряжения. Попадания и урона у оружия в справочнике пока нет —
        /// так и сказано, числа не выдумываются.</summary>
        void BuildAttacksCard(Transform column)
        {
            var card = SheetCard(column, "Атаки", "попадание · урон", spacing: 2f);
            var weapons = file.Equipment
                .Select(id => rules?.Items.FirstOrDefault(i => i.Id == id))
                .Where(i => i != null && i.Kind == "weapon")
                .GroupBy(i => i.Id).Select(g => g.First())
                .ToList();
            if (weapons.Count == 0)
            {
                AddLabel(card, "Оружия в снаряжении нет.", 15, Muted);
                return;
            }
            foreach (var w in weapons)
            {
                HairRule(card);
                var row = GridRow(card, "Weapon_" + w.Id, 28f);
                Cell(row, w.Name, SoftMetrics.SmallSize, ThemeRole.Txt, 0f, TextAnchor.MiddleLeft);
                Cell(row, "—", SoftMetrics.SmallSize, ThemeRole.Mut, 50f, TextAnchor.MiddleLeft, bold: true);
                Cell(row, "урона в справочнике нет", SoftMetrics.SmallSize, ThemeRole.Mut, 0f, TextAnchor.MiddleLeft);
                Explain(row, w.Name, w.Text);
            }
        }

        /// <summary>Вкладки (p07): полоса на surface-2, открытая — surface со скруглением; содержимое —
        /// на surface в своей прокрутке, во всю оставшуюся высоту.</summary>
        void BuildTabs(Transform column)
        {
            var box = NewRect(column, "Tabs", typeof(VerticalLayoutGroup));
            SoftUi.Plate(box.gameObject, ThemeRole.Panel2, SoftMetrics.PanelRadius);
            var v = box.GetComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(6, 6, 6, 6);
            v.spacing = 6f;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            var ble = SoftUi.LayoutOf(box.gameObject);
            ble.flexibleHeight = 1f;
            ble.preferredHeight = 200f;

            var strip = GridRow(box, "Strip", 32f, 2f);
            for (int i = 0; i < TabNames.Length; i++)
            {
                int index = i;
                bool on = i == activeTab;
                int? count = i == 0 ? sheet.Features.Count : i == 1 ? file.Equipment.Count : (int?)null;
                var tab = NewRect(strip, "Tab_" + TabNames[i], typeof(HorizontalLayoutGroup));
                Image img;
                if (on) img = SoftUi.Plate(tab.gameObject, ThemeRole.Panel, SoftMetrics.ControlRadius);
                else
                {
                    img = tab.gameObject.AddComponent<Image>();
                    ThemeService.Tag(img, ThemeRole.Panel, 0f);
                }
                var th = tab.GetComponent<HorizontalLayoutGroup>();
                th.padding = new RectOffset(12, 12, 0, 0);
                th.spacing = 6f;
                th.childAlignment = TextAnchor.MiddleCenter;
                th.childControlWidth = true; th.childControlHeight = true;
                th.childForceExpandWidth = false; th.childForceExpandHeight = false;
                var tle = SoftUi.LayoutOf(tab.gameObject);
                tle.minHeight = tle.preferredHeight = 32f;
                SoftUi.Label(tab, TabNames[i], SoftMetrics.BodySize, on ? ThemeRole.Txt : ThemeRole.Mut, bold: on);
                if (count.HasValue && count.Value > 0)
                    SoftUi.Chip(tab, count.Value.ToString(), ThemeRole.Panel2, ThemeRole.Mut);
                var btn = tab.gameObject.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() =>
                {
                    if (activeTab == index) return;
                    activeTab = index;
                    tabScroll = null;          // новая вкладка — с начала
                    pendingTabScroll = 1f;
                    Rebuild();
                });
            }

            var area = NewRect(box, "Area", typeof(ScrollRect));
            SoftUi.Plate(area.gameObject, ThemeRole.Panel, SoftMetrics.ChoiceRadius);
            var ale = SoftUi.LayoutOf(area.gameObject);
            ale.flexibleHeight = 1f;
            ale.preferredHeight = 120f;
            var scroll = area.GetComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 30f;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var viewport = NewRect(area, "Viewport", typeof(RectMask2D), typeof(Image));
            viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero; viewport.offsetMax = Vector2.zero;
            ThemeService.Tag(viewport.GetComponent<Image>(), ThemeRole.Bg, 0f);   // ловит колесо
            scroll.viewport = viewport;
            var inner = NewRect(viewport, "Content", typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            inner.anchorMin = new Vector2(0f, 1f); inner.anchorMax = new Vector2(1f, 1f);
            inner.pivot = new Vector2(0.5f, 1f);
            inner.sizeDelta = Vector2.zero;
            var iv = inner.GetComponent<VerticalLayoutGroup>();
            iv.padding = new RectOffset(12, 12, 12, 12);
            iv.spacing = 8f;
            iv.childControlWidth = true; iv.childControlHeight = true;
            iv.childForceExpandWidth = true; iv.childForceExpandHeight = false;
            inner.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = inner;
            tabScroll = scroll;

            switch (activeTab)
            {
                case 0: BuildFeatureCards(inner); break;
                case 1: BuildEquipment(inner); break;
                case 2: BuildSpells(inner); break;
                case 3: BuildProficiencies(inner); break;
                case 4: BuildPersona(inner); break;
                default: BuildBackstory(inner); break;
            }
        }

        /// <summary>«Умения» — карточками по две в ряд на цвете фона: название и метка источника
        /// («плут 1», «эльф», «черта»), под ними текст.</summary>
        void BuildFeatureCards(Transform content)
        {
            if (sheet.Features.Count == 0)
            {
                AddLabel(content, "Пока ни одного — они приходят от вида, класса и предыстории.", 15, Muted);
                return;
            }
            RectTransform pair = null;
            for (int i = 0; i < sheet.Features.Count; i++)
            {
                var f = sheet.Features[i];
                if (i % 2 == 0)
                {
                    pair = GridRow(content, "Pair" + i / 2, 0f, 8f);
                    var ph = pair.GetComponent<HorizontalLayoutGroup>();
                    ph.childAlignment = TextAnchor.UpperLeft;
                    ph.childForceExpandWidth = true;
                    ph.childForceExpandHeight = true;
                }
                var card = NewRect(pair, "Feature_" + f.Id, typeof(VerticalLayoutGroup));
                SoftUi.Plate(card.gameObject, ThemeRole.Bg, SoftMetrics.ChoiceRadius);
                var cv = card.GetComponent<VerticalLayoutGroup>();
                cv.padding = new RectOffset(12, 12, 10, 10);
                cv.spacing = 2f;
                cv.childControlWidth = true; cv.childControlHeight = true;
                cv.childForceExpandWidth = true; cv.childForceExpandHeight = false;
                var cle = SoftUi.LayoutOf(card.gameObject);
                cle.preferredWidth = 0f; cle.flexibleWidth = 1f;
                var head = GridRow(card, "Head", 0f, 8f);
                var name = SoftUi.Label(head, f.Name, SoftMetrics.BodySize, ThemeRole.Txt, bold: true);
                name.horizontalOverflow = HorizontalWrapMode.Wrap;
                var nle = SoftUi.LayoutOf(name.gameObject);
                nle.preferredWidth = 0f; nle.flexibleWidth = 1f;
                SoftUi.Chip(head, FeatureSource(f), ThemeRole.Panel2, ThemeRole.Mut);
                if (!string.IsNullOrEmpty(f.Text))
                {
                    var text = SoftUi.Label(card, f.Text, SoftMetrics.SmallSize, ThemeRole.Mut, anchor: TextAnchor.UpperLeft);
                    text.horizontalOverflow = HorizontalWrapMode.Wrap;
                }
            }
            if (sheet.Features.Count % 2 == 1)
            {
                var empty = NewRect(pair, "Empty");
                var ele = SoftUi.LayoutOf(empty.gameObject);
                ele.preferredWidth = 0f; ele.flexibleWidth = 1f;
            }
        }

        /// <summary>Метка источника умения: «плут 1» (класс и уровень), «эльф», «мудрец», «черта».</summary>
        string FeatureSource(FeatureLine f)
        {
            switch (f.Source)
            {
                case "class":
                {
                    string cls = ClassName();
                    return string.IsNullOrEmpty(cls) ? "класс" : $"{cls.ToLowerInvariant()} {Mathf.Max(1, f.Level)}";
                }
                case "race": return (RaceName() ?? "вид").ToLowerInvariant();
                case "background": return (BackgroundName() ?? "предыстория").ToLowerInvariant();
                case "feat": return "черта";
                default: return SourceName(f.Source);
            }
        }

        static string SourceName(string source)
        {
            switch (source)
            {
                case "race": return "вид";
                case "class": return "класс";
                case "background": return "предыстория";
                case "feat": return "черта";
                default: return source;
            }
        }

        /// <summary>Что персонаж получил от вида, класса, предыстории и выборов — с источником у
        /// каждой строки (SheetMath.Grants). Навыки здесь не повторяются: у них своя колонка.</summary>
        void BuildProficiencies(Transform content)
        {
            var grants = SheetMath.Grants(file, rules);
            void Group(string caption, Func<Grant, bool> pick)
            {
                var rows = grants.Where(pick).ToList();
                if (rows.Count == 0) return;
                AddCaption(content, caption);
                foreach (var g in rows)
                {
                    var label = AddLabel(content, $"· {g.Name}  ·  {g.Source}", 16, null);
                    SoftUi.LayoutOf(label.gameObject).preferredHeight = 22f;
                }
            }
            Group("Языки", g => g.Kind == "language");
            Group("Инструменты", g => g.Kind == "tool");
            Group("Доспехи и оружие", g => g.Kind == "armor" || g.Kind == "weapon");
            Group("Черты и выборы", g => g.Kind == "feat" || g.Kind == "option");
        }

        static readonly Dictionary<string, string> AlignmentNames = new Dictionary<string, string>
        {
            { "lg", "Законно-добрый" }, { "ng", "Нейтрально-добрый" }, { "cg", "Хаотично-добрый" },
            { "ln", "Законно-нейтральный" }, { "n", "Нейтральный" }, { "cn", "Хаотично-нейтральный" },
            { "le", "Законно-злой" }, { "ne", "Нейтрально-злой" }, { "ce", "Хаотично-злой" },
        };

        /// <summary>Мировоззрение, внешность и характер из мастера. Показываются только заполненные
        /// поля; если не заполнено ничего — раздела нет вовсе.</summary>
        void BuildPersona(Transform content)
        {
            var rows = new List<(string Key, string Value)>();
            if (!string.IsNullOrEmpty(file.Alignment))
                rows.Add(("Мировоззрение", AlignmentNames.TryGetValue(file.Alignment, out var an) ? an : file.Alignment));
            var a = file.Appearance; var p = file.Personality;
            if (a != null)
            {
                rows.Add(("Возраст", a.Age)); rows.Add(("Рост", a.Height)); rows.Add(("Вес", a.Weight));
                rows.Add(("Глаза", a.Eyes)); rows.Add(("Волосы", a.Hair)); rows.Add(("Кожа", a.Skin));
                rows.Add(("Внешность", a.Description));
            }
            if (p != null)
            {
                rows.Add(("Черты характера", p.Traits)); rows.Add(("Идеалы", p.Ideals));
                rows.Add(("Привязанности", p.Bonds)); rows.Add(("Слабости", p.Flaws));
            }
            rows.RemoveAll(r => string.IsNullOrWhiteSpace(r.Value));
            if (rows.Count == 0)
            {
                AddLabel(content, "Пока пусто — облик и характер заполняются в мастере, шаг «Биография» («Изменить» в шапке).", 15, Muted);
                return;
            }

            foreach (var (key, value) in rows)
            {
                var title = AddLabel(content, key, 15, Muted);
                SoftUi.LayoutOf(title.gameObject).preferredHeight = 20f;
                AddLabel(content, value, 16, null);
            }
        }

        void BuildEquipment(Transform content)
        {
            if (file.Equipment.Count == 0)
            {
                AddLabel(content, "Пусто.", 15, Muted);
                return;
            }

            if (file.Gold > 0)
            {
                var gold = AddLabel(content, $"Золото: {file.Gold} зм", 16, null);
                SoftUi.LayoutOf(gold.gameObject).preferredHeight = 22f;
            }

            foreach (var id in file.Equipment)
            {
                // Незнакомый идентификатор показывается САМ СОБОЙ, а не пропускается: строка про него
                // уже стоит в полосе предупреждений, и молча исчезнуть из списка он не должен.
                var item = rules.Items.FirstOrDefault(i => i.Id == id);
                var label = AddLabel(content, "· " + (item == null ? $"неизвестно «{id}»" : item.Name),
                    16, item == null ? WarnText : (ThemeRole?)null);
                SoftUi.LayoutOf(label.gameObject).preferredHeight = 22f;
            }
        }

        void BuildSpells(Transform content)
        {
            if (sheet.SpellSlots == null)
            {
                AddLabel(content, "Этот класс не колдует.", 15, Muted);
                return;
            }

            var slots = new List<string>();
            for (int i = 0; i < sheet.SpellSlots.Length; i++)
                if (sheet.SpellSlots[i] > 0) slots.Add($"{i + 1} круг — {sheet.SpellSlots[i]}");
            var slotsLabel = AddLabel(content, slots.Count == 0
                ? "Ячеек на этом уровне ещё нет."
                : "Ячейки: " + string.Join(",  ", slots.ToArray()), 16, null);
            SoftUi.LayoutOf(slotsLabel.gameObject).preferredHeight = 24f;

            AddLabel(content, "Заклинания вписываются вручную — справочника заклинаний в этой версии нет.",
                14, Muted).gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

            AddInput(content, file.SpellNotes, "Заговоры, подготовленные заклинания, пометки…",
                v => file.SpellNotes = v, multiline: true, height: 160f, fontSize: 16);
        }

        /// <summary>Предыстория: правится прямо на листе, растёт до предела, дальше прокручивается.
        /// Высоты назначает LateUpdate — см. его шапку.
        ///
        /// СОБРАНА ИЗ ТРЁХ ОБЪЕКТОВ, И РАЗДЕЛЕНИЕ ВАЖНО. InputField висит на внешней коробке, а
        /// ScrollRect — на вложенной. Повесь их на один объект, и оба получали бы каждое перетаскивание:
        /// система событий выполняет обработчик на ВСЕХ подходящих компонентах объекта, так что
        /// протяжка мышью одновременно выделяла бы текст и крутила бы его. Разнесённые, они делят
        /// работу честно: нажатие всплывает мимо ScrollRect (тот не берёт PointerDown) до InputField и
        /// ставит каретку, а протяжка останавливается на ScrollRect и прокручивает.
        ///
        /// ContentSizeFitter НА ТЕКСТЕ ЗДЕСЬ БОЛЬШЕ НЕТ, и это не упрощение, а исправление. Пока текст
        /// был просто подписью, фиттер честно мерил его целиком. Став содержимым InputField, тот же
        /// текст стал ОБРЕЗАННЫМ: многострочный InputField показывает ровно столько строк, сколько
        /// влезает в прямоугольник textComponent, — и фиттер, меряя показанное, получал бы высоту
        /// одной строки, ставил бы её прямоугольнику, отчего InputField показал бы одну строку.
        /// Замкнутый круг, из которого предыстория никогда не вырастает. Поэтому обе высоты — и
        /// коробки, и содержимого прокрутки — считаются в LateUpdate по ПОЛНОМУ тексту из файла
        /// (MeasureHeight), а не по тому, что видно на экране.</summary>
        void BuildBackstory(Transform content)
        {

            var box = NewRect(content, "Backstory", typeof(Image), typeof(InputField));
            backstoryElement = SoftUi.LayoutOf(box.gameObject);
            backstoryElement.preferredWidth = StretchWidth;
            backstoryElement.preferredHeight = MinBackstoryHeight;   // до первого LateUpdate
            SoftUi.Plate(box.gameObject, PlaceholderFill.Value, SoftMetrics.ControlRadius);

            var input = box.GetComponent<InputField>();
            backstoryInput = input;
            input.targetGraphic = box.GetComponent<Image>();
            input.lineType = InputField.LineType.MultiLineNewline;

            var scrollRt = NewRect(box, "Scroll", typeof(ScrollRect));
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(10f, 6f);
            scrollRt.offsetMax = new Vector2(-10f, -6f);
            backstoryScroll = scrollRt.GetComponent<ScrollRect>();
            backstoryScroll.horizontal = false;
            backstoryScroll.vertical = false;          // включится, только если текст не влез
            backstoryScroll.enabled = false;
            backstoryScroll.scrollSensitivity = 24f;
            backstoryScroll.movementType = ScrollRect.MovementType.Clamped;

            var viewport = NewRect(scrollRt, "Viewport", typeof(RectMask2D), typeof(Image));
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(0f, 0f);
            viewport.offsetMax = new Vector2(-4f, 0f);
            ThemeService.Tag(viewport.GetComponent<Image>(), ThemeRole.Bg, 0f); // ловит колесо, не виден
            backstoryScroll.viewport = viewport;

            backstoryText = SoftUi.Label(viewport, "", 16, TextAnchor.UpperLeft);
            backstoryText.supportRichText = false;
            // verticalOverflow остаётся Overflow (умолчание подписи набора). Truncate здесь — тихая
            // поломка: обрезанный текст мерился бы обрезанным, и блок не вырос бы никогда.
            var textRt = backstoryText.rectTransform;
            textRt.anchorMin = new Vector2(0f, 1f);
            textRt.anchorMax = new Vector2(1f, 1f);
            textRt.pivot = new Vector2(0.5f, 1f);
            textRt.sizeDelta = Vector2.zero;
            textRt.anchoredPosition = Vector2.zero;
            backstoryScroll.content = textRt;
            input.textComponent = backstoryText;

            // Подсказка живёт в КОРОБКЕ, а не во вьюпорте: она не содержимое прокрутки и ездить
            // вместе с ним не должна.
            var placeholder = SoftUi.Label(box, "Откуда он родом, что его гонит вперёд, кого он потерял…",
                16, TextAnchor.UpperLeft);
            ThemeService.Tag(placeholder, Faint.Value);
            placeholder.fontStyle = FontStyle.Normal;
            StretchInside(placeholder.rectTransform);
            input.placeholder = placeholder;

            input.text = file.Backstory ?? "";
            // Пересборки НЕТ намеренно: она уничтожила бы поле вместе с кареткой на первой же букве.
            // Высота блока при этом успевает за текстом — её каждый кадр пересчитывает LateUpdate.
            //
            // И ПЕРЕСЧЁТА ПО ОКОНЧАНИИ ПРАВКИ ТОЖЕ НЕТ — единственная правка листа, которой не нужно
            // вообще ничего. Предыстория в файле есть, но ни одно посчитанное число её не читает:
            // SheetMath.Compute к file.Backstory не обращается, а строка «предыстория» в подзаголовке
            // и в «Чего не хватает» — это BackgroundId, выбор из справочника, а не этот текст. Заказав
            // здесь Refresh «для единообразия», мы бы уничтожали поле вместе с прокруткой каждый раз,
            // когда игрок из него выходит, — ради перерисовки, ничего не меняющей.
            input.onValueChanged.AddListener(v => file.Backstory = v);
        }

        // ── Мелкие построители ───────────────────────────────────────────────────

        static Transform Column(Transform parent, string name)
        {
            var rt = NewRect(parent, name, typeof(VerticalLayoutGroup));
            var vlg = rt.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;
            return rt;
        }

        static Text AddLabel(Transform parent, string text, int size, ThemeRole? role)
        {
            return SoftUi.Label(parent, text, SoftMetrics.FromLegacySize(size), role ?? ThemeRole.Txt,
                bold: size >= 18);
        }

        static void AddCaption(Transform parent, string text)
        {
            var label = SoftUi.FieldLabel(parent, text);
            SoftUi.LayoutOf(label.gameObject).preferredHeight = 20f;
        }

        /// <summary>Поле правки. Собирается тем же порядком, что и в прежний мастер (AddInput) и
        /// QuickOpenPopup.BuildInputRow: textComponent и placeholder назначаются ДО присваивания text,
        /// иначе InputField пишет в пустоту.
        ///
        /// Пересборку НЕ зовёт НИ ОДНО поле: она уничтожила бы поле прямо во время набора вместе с
        /// кареткой и фокусом. Кому перерисовка нужна (хиты), тот вешает её на onEndEdit — то есть на
        /// уход из поля.</summary>
        InputField AddInput(Transform parent, string value, string placeholderText, Action<string> onChanged,
            bool multiline, float height, int fontSize, ThemeRole? textColor = null)
        {
            var rt = NewRect(parent, "Input", typeof(Image), typeof(InputField));
            var le = SoftUi.LayoutOf(rt.gameObject);
            le.preferredHeight = height;
            le.preferredWidth = StretchWidth;
            var image = rt.GetComponent<Image>();
            SoftUi.Plate(image.gameObject, PlaceholderFill.Value, SoftMetrics.ControlRadius);

            var input = rt.GetComponent<InputField>();
            input.targetGraphic = image;
            input.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;

            fontSize = SoftMetrics.FromLegacySize(fontSize);
            var text = SoftUi.Label(rt, "", fontSize, textColor ?? ThemeRole.Txt,
                anchor: multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
            text.supportRichText = false;
            // Подпись набора переносит по словам — многострочному полю это нужно, однострочному вредно:
            // длинное имя уехало бы на вторую строку внутри поля высотой в одну. Та же оговорка, что
            // в прежний мастер (AddInput).
            text.horizontalOverflow = multiline ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            text.verticalOverflow = multiline ? VerticalWrapMode.Truncate : VerticalWrapMode.Overflow;
            StretchInside(text.rectTransform);
            input.textComponent = text;

            var placeholder = SoftUi.Label(rt, placeholderText, fontSize,
                multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
            ThemeService.Tag(placeholder, Faint.Value);
            placeholder.fontStyle = FontStyle.Normal;
            StretchInside(placeholder.rectTransform);
            input.placeholder = placeholder;

            input.text = value ?? "";
            input.onValueChanged.AddListener(v => onChanged(v));
            input.transition = Selectable.Transition.None;
            rt.gameObject.AddComponent<SoftFieldColors>().Init(input);   // каретка по теме
            return input;
        }

        static void StretchInside(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(10f, 6f);
            rt.offsetMax = new Vector2(-10f, -6f);
        }

        /// <summary>Байты портрета в спрайт. Своя копия, потому что общего построителя в проекте нет:
        /// PoiMarkerView, DungeonInspectorPanel и PoiInfoPopup держат по такой же приватной. Тихо
        /// возвращает null на битых байтах — портрет не та вещь, из-за которой лист не должен
        /// открыться.</summary>
        static Sprite MakeSprite(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                var tex = new Texture2D(2, 2);
                if (!tex.LoadImage(bytes)) { Destroy(tex); return null; }
                return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            catch (Exception)
            {
                return null;
            }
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
