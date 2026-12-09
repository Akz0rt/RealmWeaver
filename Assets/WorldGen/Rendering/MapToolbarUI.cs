using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Хром карты: полоса 46px под меню-баром (кнопка «Слои» слева, масштаб справа) И вертикальный
    /// столбик инструментов у левого края под ней (MapToolStrip, живёт в ЭТОМ канвасе — см. его doc).
    ///
    /// Владеет тем, ЧЕМ ДМ действует: выбор инструмента в столбике решает, какая панель настроек
    /// показана и какой контроллер жив. До 22 августа 2026 здесь были три вкладки Карта/Редактор/
    /// Точки, и «что редактируем» выбиралось ещё дважды внутри панели кисти; ДМ попросил свести
    /// три переключателя в один список инструментов.
    ///
    /// Панель слоёв под это правило НЕ подпадает: слои — не инструмент, а вид. Она выпадает по
    /// кнопке «Слои» и гасится повторным нажатием, независимо от того, какой инструмент выбран.
    /// </summary>
    /// <summary>Кто умеет ужиматься на узкой вкладке. Правило считает MapChromeLayout, а
    /// разослать его — забота полосы: она единственная знает свою ширину.</summary>
    public interface IMapChromeResponsive
    {
        void ApplyChrome(ChromeLayout layout);
    }

    public class MapToolbarUI : MonoBehaviour
    {
        /// <summary>Высота полосы опций. Живёт в MapChromeMetrics вместе с остальной раскладкой;
        /// имя оставлено прежним, потому что по нему считают отступ несколько панелей.</summary>
        public const float BarHeightPixels = MapChromeMetrics.OptionBarHeight;

        [Header("Источники")]
        public MapCameraController cameraController;
        [Tooltip("Выпадашка видимости слоёв — показывается кнопкой «Слои», а не инструментом.")]
        public GameObject mapLayersPanel;
        [Tooltip("Настройки кисти и «Точного выделения».")]
        public GameObject editorBrushPanel;
        [Tooltip("Постановка точки интереса и её список.")]
        public GameObject poiToolPanel;

        Font builtinFont;
        Text zoomPercentLabel;
        Text mapInfoLabel;
        Text toolTitleLabel;
        MapToolStrip toolStrip;
        WorldMapRenderer mapRendererCache;
        float nextMapInfoRefresh;
        RectTransform optionBarRect;
        float lastChromeWidth = -1f;

        /// <summary>Прорезь в полосе опций, куда панель выбранного инструмента прижимает свой ряд.
        /// Панели НЕ перевешивают ряд сюда: он остаётся ребёнком своей канвы и лишь копирует этот
        /// прямоугольник (MapOptionBarWidgets.OptionRow) — иначе он перестал бы гаснуть вместе
        /// с панелью, и опции двух инструментов стояли бы в полосе разом.</summary>
        public RectTransform OptionSlot { get; private set; }
        MapTool activeTool = MapTool.Lasso;
        GameObject barCanvasGO;   // the toolbar strip's own canvas (hidden/shown by SetChromeVisible)

        void Awake()
        {
            builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
            // «Лассо» — стартовый инструмент, и это не произвол: правило прежнее — стартовым
            // обязан быть тот, что ничего не меняет на карте. Начать с кисти значило бы, что
            // первый же случайный щелчок по свежесозданному миру что-то в нём красит.
            SelectTool(MapTool.Lasso);
            // Докер слоёв раскрыт всегда: слои переехали из выпадашки в постоянную панель справа.
            // Свернуть его в корешок можно будет на узкой вкладке — это чекпоинт C.
            SetLayersPanelOpen(true);
        }

        /// <summary>Все три панели карты. Ходят по этому списку и SetChromeVisible, и SelectTool,
        /// поэтому «какие вообще есть панели» определено ровно в одном месте.
        /// Exposed publicly for MapSurfaceHost: these are sibling GameObjects of this one,
        /// referenced by nothing else in the scene, so a component that needs to reach the map's full chrome
        /// (to confine it to a workspace pane — see MapSurfaceHost.EnsureFrames) can only get at them through
        /// the toolbar that owns them. Deliberately NOT folded into MapSurfaceHost's `chrome` array, which
        /// drives SetActive: activating all at once and letting SetChromeVisible switch the rest back off
        /// is precisely the OnEnable-before-OnDisable interleaving SelectTool's own comment below
        /// exists to prevent, since a docked panel can hold mutable
        /// BrushToolController state across those callbacks.
        ///
        /// IReadOnlyList over the cached array, not a fresh GameObject[] per get: returning the array itself
        /// would let a caller write through it, while re-allocating on
        /// every get made the property look free when it was not. Built lazily in the getter rather than in
        /// Awake because a Play-mode domain reload wipes this plain field while the serialized panel
        /// references above survive — the lazy form recovers with no Awake re-entry, which matters because
        /// this class has no reload-detecting Awake of the kind WorkspaceBuilder/NotesRootBuilder carry.
        ///
        /// ACCEPTED CONSEQUENCE of caching at all: re-assigning one of those fields in the INSPECTOR
        /// mid-Play no longer takes effect immediately (the pre-cache version re-read them on every get); the
        /// old array is held until something nulls the field, e.g. a domain reload. Nothing in C# ever writes
        /// them (they are set only by SampleScene), so this is reachable exclusively by a human editing
        /// the Inspector during Play.</summary>
        public IReadOnlyList<GameObject> DockedPanels =>
            dockedPanels ??= new[] { mapLayersPanel, editorBrushPanel, poiToolPanel };

        GameObject[] dockedPanels;

        /// <summary>Show/hide the whole map-editor chrome this toolbar owns — полосу со столбиком И
        /// панели (они соседние объекты, MapScreenController до них сам не дотянется).
        /// Called by MapScreenController so the toolbar + panels don't leak onto the generation/POI-editor
        /// screens. При показе возвращается панель ТЕКУЩЕГО инструмента; выпадашка слоёв — нет:
        /// она закрывается, как всякая выпадашка, а не переживает уход с экрана.</summary>
        /// <summary>Нарисован ли чром прямо сейчас. Спрашивает SurfaceRegistry, прежде чем
        /// отрезать карте место под панели.
        ///
        /// Отвечает САМ ОБЪЕКТ, а не отдельный флаг рядом: флаг пришлось бы помнить гасить во всех
        /// местах, где чром уходит, а забытый флаг здесь даёт не кривую панель, а отрезанную полосу,
        /// которую никто не закрашивает — то есть мусор на экране. Так вырез и чром разойтись
        /// не могут в принципе.</summary>
        public bool ChromeVisible => barCanvasGO != null && barCanvasGO.activeSelf;

        public void SetChromeVisible(bool visible)
        {
            if (barCanvasGO != null) barCanvasGO.SetActive(visible);
            if (visible)
            {
                SelectTool(activeTool);   // вернуть панель активного инструмента, остальные погасить
                // И докер — ЯВНО. Ветка «спрятать» ниже гасит ВСЕ панели из DockedPanels, включая
                // слои, а SelectTool про слои ничего не знает: они не инструмент. Без этой строки
                // докер исчезал бы навсегда после первого же ухода на экран генерации и обратно.
                SetLayersPanelOpen(true);
                RefreshMapInfo();
            }
            else
            {
                foreach (var p in DockedPanels)
                    if (p != null) p.SetActive(false);
            }
        }

        void Update()
        {
            if (cameraController != null && zoomPercentLabel != null)
                zoomPercentLabel.text = $"{Mathf.RoundToInt(cameraController.CurrentZoomPercent)}%";

            ApplyChromeIfWidthChanged();

            // Число клеток меняется только при генерации и загрузке — каждый кадр его считать
            // незачем, раз в секунду хватает с запасом.
            if (Time.unscaledTime >= nextMapInfoRefresh)
            {
                nextMapInfoRefresh = Time.unscaledTime + 1f;
                RefreshMapInfo();
            }
        }

        /// <summary>Разослать правило сужения, если ширина изменилась.
        ///
        /// Сравниваем с прошлой шириной, а не рассылаем каждый кадр: применение трогает раскладку
        /// (пересчёт ширин ползунков), и делать это шестьдесят раз в секунду ради ширины, которая
        /// меняется только когда ДМ тянет край вкладки, — чистая трата. Первый проход проходит
        /// всегда: lastChromeWidth стартует с −1, а ширина неотрицательна.</summary>
        void ApplyChromeIfWidthChanged()
        {
            if (optionBarRect == null) return;
            float width = optionBarRect.rect.width;
            if (width <= 0f || Mathf.Approximately(width, lastChromeWidth)) return;
            lastChromeWidth = width;

            var layout = MapChromeLayout.For(width);
            foreach (var panel in DockedPanels)
            {
                if (panel == null) continue;
                // GetComponent, а не поимённый перебор типов: панель, которая захочет ужиматься,
                // объявляет об этом интерфейсом, и полосу править не придётся.
                var responsive = panel.GetComponent<IMapChromeResponsive>();
                responsive?.ApplyChrome(layout);
            }
        }

        /// <summary>Сведения о карте в строке состояния. Рендерер ищем сами, а не через поле
        /// инспектора: сцену эта арка не трогает, а ссылка нужна ровно ради одной подписи.
        /// FindObjectsInactive.Include обязателен — на чужом экране карта выключена.</summary>
        void RefreshMapInfo()
        {
            if (mapInfoLabel == null) return;
            if (mapRendererCache == null)
                mapRendererCache = FindFirstObjectByType<WorldMapRenderer>(FindObjectsInactive.Include);
            int count = mapRendererCache != null && mapRendererCache.Cells != null
                ? mapRendererCache.Cells.Count : 0;
            mapInfoLabel.text = count > 0 ? $"Вороного · {count} клеток" : "Вороного";
        }

        void BuildUI()
        {
            var canvasGO = new GameObject("MapToolbarCanvas");
            barCanvasGO = canvasGO;
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = MapChromeMetrics.SortChrome; // над картой, под панелями опций
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            var canvasTransform = canvasGO.transform;

            BuildToolRail(canvasTransform); // первым: столбик рисуется поверх него
            BuildOptionBar(canvasTransform);
            BuildStatusBar(canvasTransform);

            // Столбик — сосед полосы внутри ТОГО ЖЕ канваса, а не отдельный объект сцены: так его
            // задаром обрезает рамка вкладки (подробнее — в doc самого MapToolStrip).
            toolStrip = new MapToolStrip(canvasTransform, builtinFont, SelectTool);
        }

        /// <summary>Фон левой колонки во всю высоту между полосой опций и строкой состояния.
        ///
        /// Столбик инструментов сам по высоте СОДЕРЖИМОГО (ToolStripSizer), а карте отрезана вся
        /// колонка шириной в столбик. Под кнопками остаётся полоса, которую камера не чистит, —
        /// без рельса там был бы неочищенный кадровый буфер. Ловит клики (raycastTarget), чтобы
        /// щелчок в пустой колонке не долетел до карты.</summary>
        void BuildToolRail(Transform canvasTransform)
        {
            var railGO = new GameObject("ToolRail");
            railGO.transform.SetParent(canvasTransform, false);
            var img = railGO.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Panel);
            MapOptionBarWidgets.Edge(railGO, RectTransform.Edge.Right);

            var r = railGO.GetComponent<RectTransform>();
            r.anchorMin = new Vector2(0f, 0f);
            r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(0f, -MapChromeMetrics.OptionBarHeight);
            r.sizeDelta = new Vector2(MapChromeMetrics.ToolStripWidth,
                -(MapChromeMetrics.OptionBarHeight + MapChromeMetrics.StatusBarHeight));
        }

        /// <summary>Полоса опций сверху: название выбранного инструмента, черта, дальше — прорезь,
        /// куда его панель кладёт свои настройки. Кнопки «Слои» здесь больше нет (слои переехали
        /// в докер справа), зума — тоже (он уехал в строку состояния).</summary>
        void BuildOptionBar(Transform canvasTransform)
        {
            var barGO = new GameObject("OptionBar");
            barGO.transform.SetParent(canvasTransform, false);
            var barImg = barGO.AddComponent<Image>();
            ThemeService.Tag(barImg, ThemeRole.Panel2);
            var barRect = barGO.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0f, 1f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(0.5f, 1f);
            // Flush with the TOP of whatever this canvas is confined to. That used to be the window, and the
            // -40f this line carried dodged the 40px menu bar drawn above it. The workspace shell now hosts
            // this canvas inside a pane (PaneChromeFrame, driven from MapSurfaceHost), and the rect it is
            // driven to — the pane's ContentArea — is already below the menu bar AND below the tab strip, so
            // keeping the dodge double-counted 40 pixels and showed as a gap under the tab strip. Full
            // reasoning, shared by all six sites that dropped this term: MapLayersPanel.cs:74.
            barRect.anchoredPosition = Vector2.zero;
            barRect.sizeDelta = new Vector2(0f, MapChromeMetrics.OptionBarHeight);
            optionBarRect = barRect;
            MapOptionBarWidgets.Edge(barGO, RectTransform.Edge.Bottom);

            var layout = barGO.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(8, 8, 0, 0);
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;

            toolTitleLabel = MapOptionBarWidgets.Label(barGO.transform, builtinFont, "",
                MapOptionBarWidgets.TitleSize, ThemeRole.Txt, TextAnchor.MiddleLeft, true);
            MapOptionBarWidgets.Divider(barGO.transform, 20f);

            // Прорезь под опции инструмента. Своих детей у неё нет: панель инструмента копирует
            // её прямоугольник, оставаясь в своей канве (см. doc свойства OptionSlot).
            var slotGO = new GameObject("OptionSlot");
            slotGO.transform.SetParent(barGO.transform, false);
            OptionSlot = slotGO.AddComponent<RectTransform>();
            var slotLE = slotGO.AddComponent<LayoutElement>();
            slotLE.flexibleWidth = 1f;
            slotLE.preferredHeight = MapChromeMetrics.OptionBarHeight;
        }

        /// <summary>Строка состояния снизу: зум слева, сведения о карте справа.</summary>
        void BuildStatusBar(Transform canvasTransform)
        {
            var barGO = new GameObject("StatusBar");
            barGO.transform.SetParent(canvasTransform, false);
            var barImg = barGO.AddComponent<Image>();
            ThemeService.Tag(barImg, ThemeRole.Panel);
            var barRect = barGO.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0f, 0f);
            barRect.anchorMax = new Vector2(1f, 0f);
            barRect.pivot = new Vector2(0.5f, 0f);
            barRect.anchoredPosition = Vector2.zero;
            barRect.sizeDelta = new Vector2(0f, MapChromeMetrics.StatusBarHeight);
            MapOptionBarWidgets.Edge(barGO, RectTransform.Edge.Top);

            var layout = barGO.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(8, 8, 0, 0);
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;

            // "-" zooms out (sees more, orthographicSize grows -> multiplier > 1), "+" zooms in
            // (sees less/magnified, orthographicSize shrinks -> multiplier < 1). See
            // MapCameraController.ZoomBy's doc comment.
            AddStatusButton(barGO.transform, "−", 20f, 18f, 12,
                () => cameraController?.ZoomBy(cameraController.buttonZoomStep));
            zoomPercentLabel = MapOptionBarWidgets.Label(barGO.transform, builtinFont, "100%",
                MapOptionBarWidgets.TextSize, ThemeRole.Mut, TextAnchor.MiddleCenter);
            zoomPercentLabel.GetComponent<LayoutElement>().preferredWidth = 34f;
            AddStatusButton(barGO.transform, "+", 20f, 18f, 12,
                () => cameraController?.ZoomBy(1f / cameraController.buttonZoomStep));
            AddStatusButton(barGO.transform, "По размеру", 74f, 18f, MapOptionBarWidgets.TextSize,
                () => cameraController?.ResetZoom());

            MapOptionBarWidgets.Spacer(barGO.transform);
            mapInfoLabel = MapOptionBarWidgets.Label(barGO.transform, builtinFont, "Вороного",
                MapOptionBarWidgets.TextSize, ThemeRole.Mut, TextAnchor.MiddleRight);
        }

        void AddStatusButton(Transform parent, string label, float width, float height, int fontSize,
                             System.Action onClick)
        {
            var go = new GameObject($"Status_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Elev);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.preferredHeight = height;

            var text = MapOptionBarWidgets.Label(go.transform, builtinFont, label, fontSize,
                ThemeRole.Txt, TextAnchor.MiddleCenter, false, false);
            text.raycastTarget = false;
            var tr = text.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.sizeDelta = Vector2.zero;
            tr.anchoredPosition = Vector2.zero;
        }

        // ── Инструменты ──────────────────────────────────────────────────────────

        /// <summary>Кисти столбика ↔ цели BrushToolController. Инструменты «Выбор» и «Точка»
        /// кистью не являются и сюда не попадают — их обрабатывает SelectTool отдельно.</summary>
        static bool TryBrushOf(MapTool tool, out BrushTool brush)
        {
            switch (tool)
            {
                case MapTool.Relief: brush = BrushTool.Relief; return true;
                case MapTool.Biome:  brush = BrushTool.Biome;  return true;
                default:             brush = BrushTool.Relief; return false;
            }
        }

        /// <summary>Как инструмент подписан в полосе опций. Слово одно и то же, что и в подсказке
        /// столбика, — иначе полоса и столбик называли бы одно разными словами.</summary>
        static string TitleOf(MapTool tool)
        {
            switch (tool)
            {
                case MapTool.Relief: return "Рельеф";
                case MapTool.Biome:  return "Биом";
                case MapTool.Poi:    return "Точка";
                case MapTool.Box:    return "Бокс";
                case MapTool.Label:  return "Подпись";
                default:             return "Лассо";
            }
        }

        public void SelectTool(MapTool tool)
        {
            activeTool = tool;

            // Уходящую гасим ПЕРВОЙ, приходящую включаем ВТОРОЙ — порядок несущий. Панель держит
            // на общем BrushToolController изменяемое состояние через OnEnable/OnDisable; включи мы
            // сперва новую, её OnEnable мог бы отработать раньше OnDisable старой, и уборка
            // уходящей затёрла бы то, что пришедшая только что выставила.
            //
            // Панель слоёв в этот перебор НЕ входит: она не инструмент, а вид, и участие здесь
            // означало бы, что любой выбор инструмента гасит докер.
            bool wantPoi = tool == MapTool.Poi;
            GameObject leaving = wantPoi ? editorBrushPanel : poiToolPanel;
            GameObject arriving = wantPoi ? poiToolPanel : editorBrushPanel;

            // Уже открытую панель НЕ дёргаем. Семь кистей и «Выбор» живут в ОДНОЙ панели, так что
            // безусловная пара SetActive(false)+SetActive(true) гоняла бы OnDisable/OnEnable на
            // каждый щелчок по столбику: панель на кадр гасла бы, кисть успевала выключиться и
            // включиться обратно, а видел бы ДМ мигание на ровном месте.
            if (leaving != null && leaving.activeSelf) leaving.SetActive(false);
            if (arriving != null && !arriving.activeSelf) arriving.SetActive(true);

            if (!wantPoi && editorBrushPanel != null)
            {
                var panel = editorBrushPanel.GetComponent<EditorBrushPanel>();
                if (panel != null)
                {
                    if (TryBrushOf(tool, out var brush)) panel.ShowBrush(brush);
                    else if (tool == MapTool.Label) panel.ShowLabels();
                    else panel.ShowSelection(tool == MapTool.Box ? SelectionGesture.Box
                                                                 : SelectionGesture.Lasso);
                }
            }

            if (toolTitleLabel != null)
            {
                toolTitleLabel.text = TitleOf(tool);
                // Ширина подписи задана в LayoutElement и сама не пересчитается: без этой строки
                // черта после названия стояла бы по самому длинному из прежних имён.
                var le = toolTitleLabel.GetComponent<LayoutElement>();
                if (le != null) le.preferredWidth = toolTitleLabel.preferredWidth;
            }

            toolStrip?.Highlight(tool);
        }

        // ── Слои ─────────────────────────────────────────────────────────────────

        public bool LayersPanelOpen => mapLayersPanel != null && mapLayersPanel.activeSelf;

        /// <summary>Раскрыть или свернуть докер слоёв. Кнопки «Слои» в полосе больше нет: слои
        /// стали постоянной панелью справа, и в чекпоинте A этот метод зовут только показ и
        /// сокрытие всего чрома. Сворачивать докер в корешок будет чекпоинт C — под узкую
        /// вкладку; метод оставлен ради него.</summary>
        public void SetLayersPanelOpen(bool open)
        {
            if (mapLayersPanel != null) mapLayersPanel.SetActive(open);
        }
    }
}
