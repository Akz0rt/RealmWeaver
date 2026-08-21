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
    public class MapToolbarUI : MonoBehaviour
    {
        public const float BarHeightPixels = 46f;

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
        Image layersButtonBg;
        Text layersButtonTxt;
        MapToolStrip toolStrip;
        MapTool activeTool = MapTool.Selection;
        GameObject barCanvasGO;   // the toolbar strip's own canvas (hidden/shown by SetChromeVisible)

        void Awake()
        {
            builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
            // «Выбор» — стартовый инструмент, и это не произвол: он единственный ничего не меняет
            // на карте. Начать с кисти значило бы, что первый же случайный щелчок по свежесозданному
            // миру что-то в нём красит.
            SelectTool(MapTool.Selection);
            SetLayersPanelOpen(false);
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
        public void SetChromeVisible(bool visible)
        {
            if (barCanvasGO != null) barCanvasGO.SetActive(visible);
            if (visible)
            {
                SelectTool(activeTool);   // вернуть панель активного инструмента, остальные погасить
                SetLayersPanelOpen(false);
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
        }

        void BuildUI()
        {
            var canvasGO = new GameObject("MapToolbarCanvas");
            barCanvasGO = canvasGO;
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 40; // above the map, below floating panels (which use higher orders elsewhere)
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            var canvasTransform = canvasGO.transform;

            var barGO = new GameObject("ToolbarBar");
            barGO.transform.SetParent(canvasTransform, false);
            var barImg = barGO.AddComponent<Image>();
            ThemeService.Tag(barImg, ThemeRole.Panel);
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
            barRect.sizeDelta = new Vector2(0f, BarHeightPixels);

            BuildLayersButton(barGO.transform);
            BuildZoomControls(barGO.transform);

            // Столбик — сосед полосы внутри ТОГО ЖЕ канваса, а не отдельный объект сцены: так его
            // задаром обрезает рамка вкладки (подробнее — в doc самого MapToolStrip).
            toolStrip = new MapToolStrip(canvasTransform, builtinFont, SelectTool);
        }

        void BuildLayersButton(Transform parent)
        {
            var go = new GameObject("LayersButton");
            go.transform.SetParent(parent, false);
            layersButtonBg = go.AddComponent<Image>();
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = layersButtonBg;
            btn.onClick.AddListener(() => SetLayersPanelOpen(!LayersPanelOpen));

            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(12f, 0f);
            rect.sizeDelta = new Vector2(88f, 30f);

            var textGO = new GameObject("Text");
            textGO.transform.SetParent(go.transform, false);
            layersButtonTxt = textGO.AddComponent<Text>();
            layersButtonTxt.text = "Слои";
            layersButtonTxt.font = builtinFont;
            layersButtonTxt.fontSize = 12;
            layersButtonTxt.alignment = TextAnchor.MiddleCenter;
            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.sizeDelta = Vector2.zero;
        }

        void BuildZoomControls(Transform parent)
        {
            var rowGO = new GameObject("ZoomControls");
            rowGO.transform.SetParent(parent, false);
            var rowRect = rowGO.AddComponent<RectTransform>();
            rowRect.anchorMin = new Vector2(1f, 0.5f);
            rowRect.anchorMax = new Vector2(1f, 0.5f);
            rowRect.pivot = new Vector2(1f, 0.5f);
            rowRect.anchoredPosition = new Vector2(-12f, 0f);
            rowRect.sizeDelta = new Vector2(220f, 34f);

            var layout = rowGO.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 6f;
            // childControlWidth=true is required for each button's LayoutElement.preferredWidth to
            // take effect; with it false the widths were ignored and "+"/"По размеру" got pushed
            // off the right edge. forceExpand=false keeps them at their preferred size.
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleRight;

            // "-" zooms out (sees more, orthographicSize grows -> multiplier > 1), "+" zooms in
            // (sees less/magnified, orthographicSize shrinks -> multiplier < 1). See
            // MapCameraController.ZoomBy's doc comment.
            AddIconButton(rowGO.transform, "−", () => cameraController?.ZoomBy(cameraController.buttonZoomStep));
            zoomPercentLabel = AddZoomLabel(rowGO.transform, () => cameraController?.ResetZoom());
            AddIconButton(rowGO.transform, "+", () => cameraController?.ZoomBy(1f / cameraController.buttonZoomStep));
            AddFitButton(rowGO.transform, () => cameraController?.ResetZoom());
        }

        void AddIconButton(Transform parent, string label, System.Action onClick)
        {
            var go = new GameObject($"ZoomBtn_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Elev);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            go.AddComponent<LayoutElement>().preferredWidth = 30f;
            go.GetComponent<LayoutElement>().preferredHeight = 30f;

            var textGO = new GameObject("Text");
            textGO.transform.SetParent(go.transform, false);
            var text = textGO.AddComponent<Text>();
            text.text = label;
            text.font = builtinFont;
            text.fontSize = 16;
            text.alignment = TextAnchor.MiddleCenter;
            ThemeService.Tag(text, ThemeRole.Txt);
            var textRect = textGO.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.sizeDelta = Vector2.zero;
        }

        Text AddZoomLabel(Transform parent, System.Action onClick)
        {
            var go = new GameObject("ZoomPercent");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Elev);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            go.AddComponent<LayoutElement>().preferredWidth = 50f;
            go.GetComponent<LayoutElement>().preferredHeight = 30f;

            var textGO = new GameObject("Text");
            textGO.transform.SetParent(go.transform, false);
            var text = textGO.AddComponent<Text>();
            text.text = "100%";
            text.font = builtinFont;
            text.fontSize = 12;
            text.alignment = TextAnchor.MiddleCenter;
            ThemeService.Tag(text, ThemeRole.Txt);
            var textRect = textGO.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.sizeDelta = Vector2.zero;
            return text;
        }

        void AddFitButton(Transform parent, System.Action onClick)
        {
            var go = new GameObject("FitButton");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Elev);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            go.AddComponent<LayoutElement>().preferredWidth = 90f;
            go.GetComponent<LayoutElement>().preferredHeight = 30f;

            var textGO = new GameObject("Text");
            textGO.transform.SetParent(go.transform, false);
            var text = textGO.AddComponent<Text>();
            text.text = "По размеру";
            text.font = builtinFont;
            text.fontSize = 11;
            text.alignment = TextAnchor.MiddleCenter;
            ThemeService.Tag(text, ThemeRole.Txt);
            var textRect = textGO.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.sizeDelta = Vector2.zero;
        }

        // ── Инструменты ──────────────────────────────────────────────────────────

        /// <summary>Кисти столбика ↔ цели BrushToolController. Инструменты «Выбор» и «Точка»
        /// кистью не являются и сюда не попадают — их обрабатывает SelectTool отдельно.</summary>
        static bool TryBrushOf(MapTool tool, out BrushTool brush)
        {
            switch (tool)
            {
                case MapTool.Elevation:   brush = BrushTool.Elevation;   return true;
                case MapTool.Temperature: brush = BrushTool.Temperature; return true;
                case MapTool.Moisture:    brush = BrushTool.Moisture;    return true;
                case MapTool.Biome:       brush = BrushTool.Biome;       return true;
                case MapTool.Water:       brush = BrushTool.Water;       return true;
                case MapTool.River:       brush = BrushTool.River;       return true;
                case MapTool.Mountain:    brush = BrushTool.Mountain;    return true;
                default:                  brush = BrushTool.Elevation;   return false;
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
            // Панель слоёв в этот перебор НЕ входит: она не инструмент, её видимостью правит
            // кнопка «Слои», и участие здесь означало бы, что любой выбор инструмента её гасит.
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
                    else panel.ShowSelection();
                }
            }

            toolStrip?.Highlight(tool);
        }

        // ── Слои ─────────────────────────────────────────────────────────────────

        public bool LayersPanelOpen => mapLayersPanel != null && mapLayersPanel.activeSelf;

        public void SetLayersPanelOpen(bool open)
        {
            if (mapLayersPanel != null) mapLayersPanel.SetActive(open);
            if (layersButtonBg != null)
                ThemeService.Tag(layersButtonBg, open ? ThemeRole.Accent : ThemeRole.Elev);
            if (layersButtonTxt != null)
                ThemeService.Tag(layersButtonTxt, open ? ThemeRole.AccentInk : ThemeRole.Txt);
        }
    }
}
