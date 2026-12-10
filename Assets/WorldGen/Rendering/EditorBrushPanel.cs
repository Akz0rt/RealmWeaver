using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Generation;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Настройки ВЫБРАННОГО инструмента — ряд в полосе опций сверху, а не боковая панель.
    /// У кисти рельефа это ряд «что рисуем» (горы, равнина, водоём, реки, бездна) и размер;
    /// у кисти биома — кнопка с текущим биомом и размер; у «Выбора» — счётчик, чем заполнить
    /// выделение, и кнопки «Применить» / «Сбросить».
    ///
    /// Панель НЕ выбирает инструмент: выбор живёт в столбике слева (MapToolStrip), который зовёт
    /// ShowBrush/ShowSelection. Сама кисть — в BrushToolController.
    ///
    /// Ряд опций живёт в СВОЕЙ канве и лишь прижимается к прорези полосы (MapToolbarUI.OptionSlot)
    /// через MapOptionBarWidgets.OptionRow. Перевесить его под прорезь нельзя: инструменты
    /// переключаются гашением объектов панелей, а ребёнок чужой канвы гаснуть вместе со своей
    /// панелью перестал бы — и опции двух инструментов стояли бы в полосе разом.
    ///
    /// Чего здесь БОЛЬШЕ НЕТ и не должно появиться снова (решения ДМ 22 августа 2026): сетки из
    /// семи пилюль «что редактируем» и ссылки «Кисть ↔ Точное выделение» — выбор инструмента
    /// живёт в одном месте; ползунка «Сила» — её задаёт то, сколько держать кисть на месте;
    /// строки «Форма» — на клетках Вороного квадратный отпечаток от круглого почти не отличим;
    /// сегмента «Поднять/Опустить/Сгладить» и ПОЛЗУНКА ВЫСОТЫ в «Выборе» — промежуточных высот
    /// пользователь не задаёт вовсе, «всё остальное делается под капотом»; ступеней температуры
    /// и влажности в «Выборе» — климат задаётся биомом, одной величиной вместо двух.
    /// </summary>
    public class EditorBrushPanel : MonoBehaviour, IMapChromeResponsive
    {
        public enum EditorMode { SelectionOverride, Brush, Labels }

        [Header("Источники")]
        public WorldMapRenderer mapRenderer;
        public CellSelectionController selectionController;
        public BrushToolController brushController;

        EditorMode currentMode = EditorMode.Brush;
        BrushTool currentTarget = BrushTool.Relief;
        ReliefLevel currentLevel = ReliefLevel.Mountain;

        Font builtinFont;
        Transform canvasTransform;
        MapOptionBarWidgets.PopoverHost popovers;

        GameObject rowRoot;
        GameObject reliefRow, biomeRow, selectionRow, labelRow;

        /// <summary>Слой названий областей. Ищем сами, а не полем инспектора: сцену эта арка не
        /// трогает, а ссылка нужна одному ряду опций. FindObjectsInactive.Include обязателен —
        /// на чужом экране карта выключена.</summary>
        RegionLabels.RegionLabelOverlay labelOverlay;
        RegionLabels.RegionLabelManager labelManager;
        MapOptionBarWidgets.BarDropdown labelListDropdown;
        MapOptionBarWidgets.BarSlider labelDensity;

        /// <summary>Последнее полученное правило сужения. Хранится, потому что ползунки строятся
        /// в Awake, а правило могло прийти раньше — и тогда новый ползунок родился бы широким
        /// на узкой вкладке.</summary>
        ChromeLayout lastChrome = new ChromeLayout(true, MapChromeLayout.SliderWide, false);
        readonly List<Image> labelColorSwatches = new List<Image>();

        MapOptionBarWidgets.SegmentedBar reliefSegments;
        MapOptionBarWidgets.BarSlider reliefSize, biomeSize, selectionSize;
        MapOptionBarWidgets.BarDropdown biomeDropdown, selectionReliefDropdown, selectionBiomeDropdown;
        Text selectionCountLabel;

        /// <summary>Клетка матрицы, которой красит кисть биома. По умолчанию центр — умеренный
        /// климат средней влажности.</summary>
        (int t, int m) biomeCell = (2, 2);

        /// <summary>Чем заполнить выделение. null — «не менять»: без этого выбор рельефа заставлял
        /// бы заодно переписать биом и наоборот, а «Применить» одно на двоих.</summary>
        ReliefLevel? selectionRelief;
        Biome? selectionBiome;

        /// <summary>Каким жестом сейчас выделяют. Решает одно: показывать ли ползунок толщины —
        /// у рамки толщины нет, у неё есть два угла.</summary>
        SelectionGesture currentGesture = SelectionGesture.Lasso;

        /// <summary>Порядок клавиш ряда «Рельеф». Земля | вода — черта после «Бездны».</summary>
        static readonly ReliefLevel[] ReliefOrder =
        {
            ReliefLevel.Mountain, ReliefLevel.Plain, ReliefLevel.Abyss, ReliefLevel.Water, ReliefLevel.River
        };
        static readonly string[] ReliefLabels = { "Горы", "Равнина", "Бездна", "Водоём", "Реки" };

        /// <summary>Чем можно залить выделение: рек тут нет — река это мазок, а не свойство
        /// клетки, и «залить рекой область» ничего не значит.</summary>
        static readonly ReliefLevel[] SelectionReliefOrder =
        {
            ReliefLevel.Mountain, ReliefLevel.Plain, ReliefLevel.Abyss, ReliefLevel.Water
        };

        void Awake()
        {
            builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
            // Стартовое состояние; чем панель покажется на самом деле, решит столбик инструментов
            // своим ShowBrush/ShowSelection — он зовёт их в своём Awake.
            SetMode(EditorMode.Brush);
            OnLevelChanged(ReliefLevel.Mountain);
            OnTargetChanged(BrushTool.Relief);
        }

        void OnEnable()
        {
            if (selectionController != null)
                selectionController.OnSelectionChanged += HandleSelectionChanged;
            // Панель снова показана — восстановить liveness кисти/выделения по текущему режиму.
            // Свой инструмент подтверждаем ЗАНОВО: панель точек интереса, владеющая тем же
            // BrushToolController, пока была видна, могла оставить activeTool своим — иначе кисть
            // продолжала бы применять чужой инструмент.
            if (rowRoot != null)
            {
                OnTargetChanged(currentTarget);
                SetMode(currentMode);
            }
        }

        void OnDisable()
        {
            if (selectionController != null)
                selectionController.OnSelectionChanged -= HandleSelectionChanged;
            // Панель спрятана — гасим оба редактирующих контроллера, чтобы кисть и выделение
            // не оставались живыми под другим инструментом. И закрываем всплывашку: она живёт
            // в этой же канве и иначе пережила бы уход инструмента.
            popovers?.CloseCurrent();
            if (brushController != null) brushController.brushModeActive = false;
            if (selectionController != null) selectionController.enabled = false;
            // И правку названий: она включается выбором инструмента, значит обязана гаснуть
            // вместе с ним — иначе щелчок по карте на чужом экране переименовывал бы область.
            labelOverlay?.SetEditMode(false);
        }

        /// <summary>Ужаться под узкую вкладку. Правило одно на все ползунки панели — держать
        /// их списком, а не перечислять по именам, значит не забыть новый.</summary>
        public void ApplyChrome(ChromeLayout layout)
        {
            lastChrome = layout;
            foreach (var slider in AllSliders())
                slider?.ApplyChrome(layout);
            if (selectionCountLabel != null) selectionCountLabel.gameObject.SetActive(!layout.Compact);
        }

        IEnumerable<MapOptionBarWidgets.BarSlider> AllSliders()
        {
            yield return reliefSize;
            yield return biomeSize;
            yield return selectionSize;
            yield return labelDensity;
        }

        void HandleSelectionChanged(IReadOnlyCollection<VoronoiCell> selected)
        {
            if (selectionCountLabel != null)
                selectionCountLabel.text = $"выбрано {selected.Count}";
        }

        // ── Открытые входы: столбик инструментов ─────────────────────────────────

        /// <summary>Показать настройки кисти по указанной цели. Зовёт столбик инструментов;
        /// он же перед этим включает саму панель, поэтому OnEnable успевает отработать раньше.</summary>
        public void ShowBrush(BrushTool target)
        {
            SetMode(EditorMode.Brush);
            OnTargetChanged(target);
        }

        /// <summary>Показать настройки инструмента «Подпись».</summary>
        public void ShowLabels() => SetMode(EditorMode.Labels);

        /// <summary>Показать настройки выделения по жесту: лассо или рамка. Жест принадлежит
        /// инструменту столбика — отдельного переключателя «Лассо / Бокс» в полосе нет, иначе
        /// два контрола владели бы одним выбором.</summary>
        public void ShowSelection(SelectionGesture gesture)
        {
            if (selectionController != null) selectionController.Gesture = gesture;
            currentGesture = gesture;
            SetMode(EditorMode.SelectionOverride);
        }

        /// <summary>Имя инструмента. Совпадает с подписью в столбике и в полосе — иначе нажатое
        /// слева и написанное сверху расходились бы в словах.</summary>
        public static string ToolTitle(BrushTool target)
        {
            switch (target)
            {
                case BrushTool.Relief:  return "Рельеф";
                case BrushTool.Biome:   return "Биом";
                default:                return "Кисть";
            }
        }

        // ── Переключение режима ──────────────────────────────────────────────────

        void SetMode(EditorMode mode)
        {
            currentMode = mode;
            bool selectionActive = mode == EditorMode.SelectionOverride;
            bool labelsActive = mode == EditorMode.Labels;
            if (selectionController != null)
            {
                selectionController.enabled = selectionActive;
                // Жест подтверждаем ЗАНОВО: контроллер один на два инструмента, и вернуться в
                // него можно как из лассо, так и из рамки.
                if (selectionActive) selectionController.Gesture = currentGesture;
            }
            if (brushController != null) brushController.brushModeActive = mode == EditorMode.Brush;

            // Правка названий включается САМИМ выбором инструмента. Отдельной галки
            // «Редактировать названия» больше нет: выбор инструмента и есть это решение.
            EnsureLabelRefs();
            // Зажигать слой перед правкой больше не надо: подписи видны всегда, гасить их
            // нечем — галку «Названия» ДМ убрал из докера 23 августа 2026.
            labelOverlay?.SetEditMode(labelsActive);

            popovers?.CloseCurrent();
            UpdateRowVisibility();
        }

        void OnTargetChanged(BrushTool target)
        {
            currentTarget = target;
            if (brushController != null) brushController.activeTool = target;

            popovers?.CloseCurrent();
            SyncSizeSliderTo();
            UpdateRowVisibility();
        }

        /// <summary>Ровно один ряд опций виден. Не «спрятать лишние», а именно «показать один»:
        /// при добавлении инструмента забыть спрятать легче, чем забыть показать.</summary>
        void UpdateRowVisibility()
        {
            bool brush = currentMode == EditorMode.Brush;
            bool selection = currentMode == EditorMode.SelectionOverride;
            if (reliefRow != null) reliefRow.SetActive(brush && currentTarget == BrushTool.Relief);
            if (biomeRow != null) biomeRow.SetActive(brush && currentTarget == BrushTool.Biome);
            if (selectionRow != null) selectionRow.SetActive(selection);
            if (labelRow != null) labelRow.SetActive(currentMode == EditorMode.Labels);
            // Плотность перечитываем при КАЖДОМ показе: у загруженного проекта она своя, а
            // построенный однажды ползунок помнил бы прежнюю.
            if (currentMode == EditorMode.Labels && labelDensity != null && mapRenderer != null)
                labelDensity.Retarget("Плотность", 0f, 100f, mapRenderer.labelDensity * 100f);
            // Толщина обводки есть только у лассо: у рамки нет линии, вдоль которой мерить.
            if (selectionSize != null)
                selectionSize.Root.SetActive(selection && currentGesture == SelectionGesture.Lasso);
        }

        void OnLevelChanged(ReliefLevel level)
        {
            // Бездна ещё не сделана: клавиша в ряду стоит, но не выбирается. Молча отказываем,
            // а не прячем — так видно, что она задумана, и ряд не прыгает, когда её доделают.
            if (level == ReliefLevel.Abyss) return;

            currentLevel = level;
            if (brushController != null) brushController.reliefLevel = level;
            SyncSizeSliderTo();
        }

        /// <summary>Ползунок «Размер кисти» один, а величины у вариантов разные: у обычной кисти
        /// это радиус захвата, у реки — ШИРИНА русла (река всегда идёт по одной клетке).
        /// Поэтому при смене варианта ползунку меняются границы, подпись и текущее значение.</summary>
        void SyncSizeSliderTo()
        {
            if (reliefSize == null || brushController == null) return;
            bool river = currentTarget == BrushTool.Relief && currentLevel == ReliefLevel.River;
            // Запомнить ДО смены границ. Сужение диапазона зажимает текущее значение и поднимает
            // onValueChanged — а тот, глядя на уже переключённый вариант, записал бы максимум в
            // ширину реки. Ширина так «залипала» бы после каждого захода в вариант.
            float want = river ? brushController.riverWidth : brushController.brushRadius;

            // Минимум русла 5, а не 1: поля дистанции берега и суши считаются в 1/4 разрешения
            // текстуры (CoastDistanceTexture, CoastDownscale), и русло тоньше этой сетки то
            // попадает в отсчёт, то нет — ореол и песчаная кромка шли бы вдоль реки клочьями.
            if (river) reliefSize.Retarget("Ширина русла", 5f, 20f, want);
            else reliefSize.Retarget("Размер кисти", 1f, 120f, want);
        }

        // ── Применение к выделению ───────────────────────────────────────────────

        /// <summary>Залить выделение выбранным рельефом и/или биомом. Что не выбрано — не трогаем:
        /// «Применить» одно на двоих, и без «не менять» выбор рельефа переписывал бы заодно биом.</summary>
        void ApplySelection()
        {
            if (mapRenderer == null || selectionController == null) return;
            var selected = selectionController.GetSelectedCells().ToList();
            if (selected.Count == 0) return;

            if (selectionRelief.HasValue) ApplyReliefTo(selected, selectionRelief.Value);

            if (selectionBiome.HasValue)
            {
                var rep = BiomeMatrix.RepresentativeClimate(selectionBiome.Value);
                if (rep.HasValue) mapRenderer.SetClimateLevels(selected, rep.Value.t, rep.Value.m);
            }
        }

        /// <summary>Тот же порядок действий, что у кисти рельефа (BrushToolController.ApplyRelief),
        /// только по набору клеток, а не по отпечатку: вода под горой и равниной отступает, гора
        /// снимается всем, кроме «Гор», рек это не касается — рекой область не заливают.</summary>
        void ApplyReliefTo(List<VoronoiCell> cells, ReliefLevel level)
        {
            foreach (var cell in cells)
            {
                bool isWater = cell.EffectiveIsOcean || cell.EffectiveIsLake;

                if (level == ReliefLevel.Water)
                {
                    mapRenderer.BrushSetWater(cell, makeLand: false);
                    continue;
                }

                if (isWater) mapRenderer.BrushSetWater(cell, makeLand: true);

                if (level == ReliefLevel.Mountain) mapRenderer.BrushSetMountain(cell, make: true);
                else if (cell.EffectiveElevation >= Mountains.MountainLayer.MountainElevation)
                    mapRenderer.BrushSetMountain(cell, make: false);
            }
            mapRenderer.RebakeAffectedCells(cells);
            mapRenderer.ReliefChangedLive();
        }

        void ResetSelection()
        {
            selectionController?.ClearSelection();
            selectionRelief = null;
            selectionBiome = null;
            selectionReliefDropdown?.SetValue("Не менять");
            selectionBiomeDropdown?.SetValue("Не менять");
        }

        // ── Сборка ───────────────────────────────────────────────────────────────

        void BuildUI()
        {
            var canvasGO = new GameObject("EditorBrushCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Выше докера слоёв: всплывашка из полосы обязана лечь поверх него, они пересекаются
            // в правом верхнем углу.
            canvas.sortingOrder = MapChromeMetrics.SortOptions;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            canvasTransform = canvasGO.transform;
            popovers = new MapOptionBarWidgets.PopoverHost(canvasTransform);

            // Прорезь не ищем: её найдёт сам ряд, и не один раз, а пока не найдёт. Порядок Awake
            // двух объектов сцены не определён — см. doc OptionRowFollower.
            rowRoot = MapOptionBarWidgets.OptionRow(canvasTransform, null);

            reliefRow = BuildRow("ReliefRow");
            BuildReliefRow(reliefRow.transform);
            biomeRow = BuildRow("BiomeRow");
            BuildBiomeRow(biomeRow.transform);
            selectionRow = BuildRow("SelectionRow");
            BuildSelectionRow(selectionRow.transform);
            labelRow = BuildRow("LabelRow");
            BuildLabelRow(labelRow.transform);

            ApplyChrome(lastChrome);   // ползунки родились — привести их к текущей ширине
        }

        /// <summary>Один ряд опций: растянут по прорези, элементы в строку, действия справа.</summary>
        GameObject BuildRow(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(rowRoot.transform, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var layout = go.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;
            return go;
        }

        void BuildReliefRow(Transform t)
        {
            int selected = System.Array.IndexOf(ReliefOrder, ReliefLevel.Mountain);
            int abyss = System.Array.IndexOf(ReliefOrder, ReliefLevel.Abyss);
            reliefSegments = MapOptionBarWidgets.Segmented(t, builtinFont, ReliefLabels, selected,
                index => OnLevelChanged(ReliefOrder[index]),
                new[] { abyss },
                separatorAfter: abyss);   // земля | вода

            reliefSize = MapOptionBarWidgets.Slider(t, builtinFont, "Размер кисти", 1f, 120f, 42f, v =>
            {
                if (brushController == null) return;
                if (currentTarget == BrushTool.Relief && currentLevel == ReliefLevel.River)
                    brushController.riverWidth = v;
                else
                    brushController.brushRadius = v;
            });

            MapOptionBarWidgets.Spacer(t);
            MapOptionBarWidgets.ActionButton(t, builtinFont, "Отменить всё", BarActionKind.Danger,
                () => mapRenderer?.UndoAllBrushStrokes());
        }

        void BuildBiomeRow(Transform t)
        {
            biomeDropdown = MapOptionBarWidgets.DropdownButton(t, builtinFont,
                BiomeDisplayName(BiomeMatrix.Get(biomeCell.t, biomeCell.m)), () => ToggleBiomePopover());

            biomeSize = MapOptionBarWidgets.Slider(t, builtinFont, "Размер кисти", 1f, 120f, 42f, v =>
            {
                if (brushController != null) brushController.brushRadius = v;
            });

            MapOptionBarWidgets.Spacer(t);
            MapOptionBarWidgets.ActionButton(t, builtinFont, "Отменить всё", BarActionKind.Danger,
                () => mapRenderer?.UndoAllBrushStrokes());

            SetBiomeCell(biomeCell.t, biomeCell.m);
        }

        void BuildSelectionRow(Transform t)
        {
            selectionCountLabel = MapOptionBarWidgets.Label(t, builtinFont, "выбрано 0",
                MapOptionBarWidgets.TextSize, ThemeRole.SpineMuted);

            selectionReliefDropdown = MapOptionBarWidgets.DropdownButton(t, builtinFont, "Не менять",
                () => ToggleSelectionReliefPopover());
            selectionBiomeDropdown = MapOptionBarWidgets.DropdownButton(t, builtinFont, "Не менять",
                () => ToggleSelectionBiomePopover());

            selectionSize = MapOptionBarWidgets.Slider(t, builtinFont, "Толщина обводки", 1f, 20f, 6f, v =>
            {
                if (selectionController != null) selectionController.LassoThickness = v;
            });

            MapOptionBarWidgets.Spacer(t);
            MapOptionBarWidgets.ActionButton(t, builtinFont, "Применить", BarActionKind.Primary, ApplySelection);
            MapOptionBarWidgets.ActionButton(t, builtinFont, "Сбросить", BarActionKind.Normal, ResetSelection);
        }

        // ── Подписи ──────────────────────────────────────────────────────────────

        /// <summary>Цвета названий — из ролей темы, а не набор произвольных красок: подпись на
        /// карте живёт в том же интерфейсе, что и всё остальное, и в светлой теме обязана
        /// перекраситься вместе с ним.</summary>
        static readonly ThemeRole[] LabelColorRoles =
        {
            ThemeRole.Txt, ThemeRole.Mut, ThemeRole.Accent, ThemeRole.AccentInk
        };

        void EnsureLabelRefs()
        {
            if (labelOverlay == null)
                labelOverlay = FindFirstObjectByType<RegionLabels.RegionLabelOverlay>(FindObjectsInactive.Include);
            if (labelManager == null)
                labelManager = FindFirstObjectByType<RegionLabels.RegionLabelManager>(FindObjectsInactive.Include);
        }

        void BuildLabelRow(Transform t)
        {
            EnsureLabelRefs();

            for (int i = 0; i < LabelColorRoles.Length; i++)
            {
                int index = i;
                var go = new GameObject($"Swatch_{LabelColorRoles[i]}");
                go.transform.SetParent(t, false);
                var img = go.AddComponent<Image>();
                ThemeService.Tag(img, LabelColorRoles[i]);
                // AccentInk почти чёрный: без обводки его квадрат неотличим от фона полосы.
                MapOptionBarWidgets.Edge(go, RectTransform.Edge.Top);
                MapOptionBarWidgets.Edge(go, RectTransform.Edge.Bottom);
                MapOptionBarWidgets.Edge(go, RectTransform.Edge.Left);
                MapOptionBarWidgets.Edge(go, RectTransform.Edge.Right);
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.transition = Selectable.Transition.None;   // не гасить настоящий цвет образца
                btn.onClick.AddListener(() => PickLabelColor(index));
                var le = go.AddComponent<LayoutElement>();
                le.preferredWidth = 20f;
                le.preferredHeight = 20f;
                labelColorSwatches.Add(img);
            }

            labelListDropdown = MapOptionBarWidgets.DropdownButton(t, builtinFont, "Названия · 0",
                () => popovers.Toggle("labels", labelListDropdown.Rect, 240f,
                    BuildLabelListPopover, labelListDropdown.SetOpen));

            labelDensity = MapOptionBarWidgets.Slider(t, builtinFont, "Плотность", 0f, 100f,
                mapRenderer != null ? mapRenderer.labelDensity * 100f : 40f,
                v => { if (mapRenderer != null) mapRenderer.labelDensity = v / 100f; });

            MapOptionBarWidgets.Spacer(t);
            MapOptionBarWidgets.ActionButton(t, builtinFont, "+ Название", BarActionKind.Primary, () =>
            {
                EnsureLabelRefs();
                labelOverlay?.ToggleAddMode();
            });
            MapOptionBarWidgets.ActionButton(t, builtinFont, "Пересоздать", BarActionKind.Normal, () =>
            {
                EnsureLabelRefs();
                labelManager?.RerollNames();
                UpdateLabelCount();
            });

            UpdateLabelCount();
        }

        void PickLabelColor(int index)
        {
            EnsureLabelRefs();
            labelOverlay?.SetLabelColor(ThemeService.Get(LabelColorRoles[index]));
        }

        void UpdateLabelCount()
        {
            EnsureLabelRefs();
            int n = labelManager != null ? labelManager.GetAll().Count : 0;
            labelListDropdown?.SetValue($"Названия · {n}");
        }

        /// <summary>Список названий. Переименовывают их НА КАРТЕ — щелчком по самой подписи, —
        /// поэтому здесь только перечень и пояснение, куда щёлкать: класть в узкую всплывашку
        /// поле ввода на каждую строку значило бы делать второе место для той же правки.</summary>
        void BuildLabelListPopover(Transform parent)
        {
            EnsureLabelRefs();

            var hint = MapOptionBarWidgets.Label(parent, builtinFont,
                "Щёлкните название на карте, чтобы переименовать",
                MapOptionBarWidgets.TextSize, ThemeRole.SpineMuted);
            hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            var hintLE = hint.GetComponent<LayoutElement>();
            hintLE.preferredWidth = 220f;
            hintLE.preferredHeight = 30f;

            if (labelManager == null) return;
            foreach (var label in labelManager.GetAll())
            {
                var id = label.Id;
                var go = new GameObject($"Label_{id}");
                go.transform.SetParent(parent, false);
                var img = go.AddComponent<Image>();
                ThemeService.Tag(img, ThemeRole.SpineRaised);
                go.AddComponent<LayoutElement>().preferredHeight = 22f;
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.onClick.AddListener(() =>
                {
                    labelManager?.SelectLabel(id);
                    popovers.CloseCurrent();
                });

                var h = go.AddComponent<HorizontalLayoutGroup>();
                h.padding = new RectOffset(9, 9, 0, 0);
                h.spacing = 6f;
                h.childControlWidth = true;
                h.childForceExpandWidth = false;
                h.childControlHeight = true;
                h.childForceExpandHeight = true;
                h.childAlignment = TextAnchor.MiddleLeft;

                var name = MapOptionBarWidgets.Label(go.transform, builtinFont,
                    string.IsNullOrEmpty(label.Text) ? "(без имени)" : label.Text,
                    MapOptionBarWidgets.TextSize, ThemeRole.SpineText);
                name.raycastTarget = false;
                name.GetComponent<LayoutElement>().flexibleWidth = 1f;

                var kind = MapOptionBarWidgets.Label(go.transform, builtinFont, KindName(label.Kind),
                    MapOptionBarWidgets.TextSize, ThemeRole.SpineMuted, TextAnchor.MiddleRight);
                kind.raycastTarget = false;
            }
        }

        static string KindName(RegionLabels.RegionLabelData.LabelKind kind)
        {
            switch (kind)
            {
                case RegionLabels.RegionLabelData.LabelKind.Continent: return "материк";
                case RegionLabels.RegionLabelData.LabelKind.Sea: return "море";
                default: return "область";
            }
        }

        // ── Всплывашки ───────────────────────────────────────────────────────────

        void ToggleBiomePopover()
        {
            popovers.Toggle("biome", biomeDropdown.Rect, 330f,
                parent => BuildBiomePopover(parent), biomeDropdown.SetOpen);
        }

        /// <summary>Две колонки: слева готовые названия, справа матрица тепло × влага. Оба пути
        /// ведут к ОДНОЙ величине — готовое название просто ставит свою клетку матрицы, иначе
        /// два списка разошлись бы уже на первом расхождении.</summary>
        void BuildBiomePopover(Transform parent)
        {
            var columns = new GameObject("Columns");
            columns.transform.SetParent(parent, false);
            columns.AddComponent<RectTransform>();
            var h = columns.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 12f;
            h.childControlWidth = true;
            h.childForceExpandWidth = false;
            h.childControlHeight = true;
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.UpperLeft;

            BuildBiomePresets(columns.transform);
            BuildBiomeMatrix(columns.transform);
        }

        void BuildBiomePresets(Transform parent)
        {
            var col = new GameObject("Presets");
            col.transform.SetParent(parent, false);
            col.AddComponent<RectTransform>();
            var v = col.AddComponent<VerticalLayoutGroup>();
            v.spacing = 4f;
            v.childControlWidth = true;
            v.childForceExpandWidth = true;
            v.childControlHeight = true;
            v.childForceExpandHeight = false;
            col.AddComponent<LayoutElement>().preferredWidth = 170f;

            MapOptionBarWidgets.Label(col.transform, builtinFont, "ГОТОВЫЕ",
                MapOptionBarWidgets.CaptionSize, ThemeRole.SpineMuted);

            var grid = new GameObject("Grid");
            grid.transform.SetParent(col.transform, false);
            grid.AddComponent<RectTransform>();
            var g = grid.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(81f, 22f);
            g.spacing = new Vector2(4f, 4f);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = 2;
            grid.AddComponent<LayoutElement>().preferredHeight = 4 * 22f + 3 * 4f;

            foreach (var biome in PresetBiomes)
            {
                var cell = BiomeMatrix.RepresentativeClimate(biome);
                if (!cell.HasValue) continue;   // биома нет в матрице — кнопке некуда вести
                var (t, m) = cell.Value;
                bool on = biomeCell == (t, m);

                var go = new GameObject($"Preset_{biome}");
                go.transform.SetParent(grid.transform, false);
                var img = go.AddComponent<Image>();
                ThemeService.Tag(img, on ? ThemeRole.ToolActive : ThemeRole.SpineRaised);
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.onClick.AddListener(() =>
                {
                    SetBiomeCell(t, m);
                    popovers.CloseCurrent();
                });

                var text = MapOptionBarWidgets.Label(go.transform, builtinFont, BiomeDisplayName(biome),
                    MapOptionBarWidgets.TextSize, on ? ThemeRole.OnToolActive : ThemeRole.SpineText,
                    TextAnchor.MiddleCenter, false, false);
                text.raycastTarget = false;
                var tr = text.GetComponent<RectTransform>();
                tr.anchorMin = Vector2.zero;
                tr.anchorMax = Vector2.one;
                tr.sizeDelta = Vector2.zero;
                tr.anchoredPosition = Vector2.zero;
            }
        }

        void BuildBiomeMatrix(Transform parent)
        {
            var col = new GameObject("Matrix");
            col.transform.SetParent(parent, false);
            col.AddComponent<RectTransform>();
            var v = col.AddComponent<VerticalLayoutGroup>();
            v.spacing = 4f;
            v.childControlWidth = true;
            v.childForceExpandWidth = true;
            v.childControlHeight = true;
            v.childForceExpandHeight = false;

            MapOptionBarWidgets.Label(col.transform, builtinFont, "ТЕПЛО →",
                MapOptionBarWidgets.CaptionSize, ThemeRole.SpineMuted);

            var grid = new GameObject("Grid");
            grid.transform.SetParent(col.transform, false);
            grid.AddComponent<RectTransform>();
            var g = grid.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(20f, 20f);
            g.spacing = new Vector2(2f, 2f);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = 5;
            grid.AddComponent<LayoutElement>().preferredHeight = 5 * 20f + 4 * 2f;

            // Строки — влажность сверху вниз, столбцы — тепло слева направо: так подписаны оси
            // в макете. В самой матрице порядок индексов обратный (Get(тепло, влага)).
            for (int m = 4; m >= 0; m--)
                for (int t = 0; t < 5; t++)
                {
                    int tt = t, mm = m;
                    var biome = BiomeMatrix.Get(tt, mm);
                    var go = new GameObject($"Cell_{tt}_{mm}");
                    go.transform.SetParent(grid.transform, false);
                    var img = go.AddComponent<Image>();
                    bool on = biomeCell == (tt, mm);
                    // Шахматка по чётности: без неё сетка серых квадратов сливается в поле.
                    ThemeService.Tag(img, on ? ThemeRole.ToolActive
                        : ((tt + mm) % 2 == 0 ? ThemeRole.SpineRaised : ThemeRole.SpineRaised));
                    var btn = go.AddComponent<Button>();
                    btn.targetGraphic = img;
                    btn.onClick.AddListener(() =>
                    {
                        SetBiomeCell(tt, mm);
                        popovers.CloseCurrent();
                    });
                    MapOptionBarWidgets.OnHover(go,
                        () => { if (matrixNameLabel != null) matrixNameLabel.text = BiomeDisplayName(biome); },
                        () => { if (matrixNameLabel != null) matrixNameLabel.text = CurrentBiomeName; });
                }

            MapOptionBarWidgets.Label(col.transform, builtinFont, "↓ ВЛАГА",
                MapOptionBarWidgets.CaptionSize, ThemeRole.SpineMuted);
            matrixNameLabel = MapOptionBarWidgets.Label(col.transform, builtinFont, CurrentBiomeName,
                MapOptionBarWidgets.TextSize, ThemeRole.ToolActive);
        }

        Text matrixNameLabel;

        string CurrentBiomeName => BiomeDisplayName(BiomeMatrix.Get(biomeCell.t, biomeCell.m));

        void SetBiomeCell(int t, int m)
        {
            biomeCell = (t, m);
            if (brushController != null) brushController.selectedClimateCell = (t, m);
            biomeDropdown?.SetValue(CurrentBiomeName);
            if (matrixNameLabel != null) matrixNameLabel.text = CurrentBiomeName;
        }

        void ToggleSelectionReliefPopover()
        {
            popovers.Toggle("selRelief", selectionReliefDropdown.Rect, 150f, parent =>
            {
                AddPopoverRow(parent, "Не менять", () => { selectionRelief = null; selectionReliefDropdown.SetValue("Не менять"); }, false);
                foreach (var level in SelectionReliefOrder)
                {
                    var lv = level;
                    bool abyss = lv == ReliefLevel.Abyss;
                    AddPopoverRow(parent, ReliefLabels[System.Array.IndexOf(ReliefOrder, lv)], () =>
                    {
                        selectionRelief = lv;
                        selectionReliefDropdown.SetValue(ReliefLabels[System.Array.IndexOf(ReliefOrder, lv)]);
                    }, abyss);
                }
            }, selectionReliefDropdown.SetOpen);
        }

        void ToggleSelectionBiomePopover()
        {
            popovers.Toggle("selBiome", selectionBiomeDropdown.Rect, 186f, parent =>
            {
                AddPopoverRow(parent, "Не менять", () => { selectionBiome = null; selectionBiomeDropdown.SetValue("Не менять"); }, false);
                // Только готовые названия: значения здесь задаются списком, а не мазком, и матрица
                // 5 × 5 для выбора одного значения — лишний способ сделать то же самое.
                foreach (var biome in PresetBiomes)
                {
                    var b = biome;
                    AddPopoverRow(parent, BiomeDisplayName(b), () =>
                    {
                        selectionBiome = b;
                        selectionBiomeDropdown.SetValue(BiomeDisplayName(b));
                    }, false);
                }
            }, selectionBiomeDropdown.SetOpen);
        }

        /// <summary>Строка списка во всплывашке. Выключенная — видна, но не нажимается («Бездна»).</summary>
        void AddPopoverRow(Transform parent, string label, System.Action onPick, bool disabled)
        {
            var go = new GameObject($"Row_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.SpineRaised);
            go.AddComponent<LayoutElement>().preferredHeight = 22f;

            if (!disabled)
            {
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.onClick.AddListener(() =>
                {
                    onPick?.Invoke();
                    popovers.CloseCurrent();
                });
            }

            var text = MapOptionBarWidgets.Label(go.transform, builtinFont, label,
                MapOptionBarWidgets.TextSize, disabled ? ThemeRole.SpineMuted : ThemeRole.SpineText,
                TextAnchor.MiddleLeft, false, false);
            text.raycastTarget = false;
            var tr = text.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(9f, 0f);
            tr.offsetMax = new Vector2(-9f, 0f);
        }

        // ── Названия биомов ──────────────────────────────────────────────────────

        /// <summary>Список «готовых» живёт в BiomeMatrix: это утверждение о матрице (каждое имя
        /// обязано в ней найтись), и только там его проверяет стенд.</summary>
        static Biome[] PresetBiomes => BiomeMatrix.Presets;

        public static string BiomeDisplayName(Biome b)
        {
            switch (b)
            {
                case Biome.Ocean: return "Океан";
                case Biome.Lake: return "Озеро";
                case Biome.Beach: return "Побережье";
                case Biome.IceWaste: return "Ледяная пустошь";
                case Biome.Tundra: return "Тундра";
                case Biome.Snow: return "Снега";
                case Biome.Glacier: return "Ледники";
                case Biome.ColdSteppe: return "Холодная степь";
                case Biome.ForestTundra: return "Лесотундра";
                case Biome.Taiga: return "Тайга";
                case Biome.ConiferForest: return "Хвойный лес";
                case Biome.Steppe: return "Степь";
                case Biome.Grassland: return "Луга";
                case Biome.Forest: return "Лес";
                case Biome.RainForest: return "Дождевой лес";
                case Biome.SemiDesert: return "Полупустыня";
                case Biome.Shrubland: return "Кустарники";
                case Biome.Savanna: return "Саванна";
                case Biome.WarmForest: return "Тёплый лес";
                case Biome.Desert: return "Пустыня";
                case Biome.TropicalForest: return "Тропический лес";
                default: return b.ToString();
            }
        }
    }
}
