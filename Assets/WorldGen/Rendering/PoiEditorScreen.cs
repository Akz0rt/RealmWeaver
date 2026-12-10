using System.Collections.Generic;
using SFB;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Generation;
using WorldGen.Notes.Rendering;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>
    /// The POI editor. Left column = live map-scale preview (populated in RefreshPreview); right
    /// column = the PoiEditPanel-derived controls (name/type/description/icon/scales/notes/delete),
    /// plus the «КАРТА ЛОКАЦИИ» row, which opens the point's own interior.
    ///
    /// A SURFACE, NOT A SCREEN (Task 10c). ScreenSurfaceHosts owns whether this GameObject is active
    /// and confines its canvas to a pane's ContentArea through a PaneChromeFrame — so this is one tab
    /// among others, not a mutually-exclusive screen the window switches to. Nothing here is reached
    /// through AppScreen any more: that enum knows only Generation/Progress/Workspace.
    ///
    /// Decoupled from the screen controller: the back button and delete call
    /// <see cref="OnCloseRequested"/> (wired to MapScreenController.ClosePoiEditor). Edits go through
    /// PoiManager.UpdatePoi*; every edit calls RefreshPreview() so the live preview stays in sync.
    /// UI is built lazily (EnsureBuilt) so Bind works even before the GameObject is first activated.
    /// </summary>
    public class PoiEditorScreen : MonoBehaviour
    {
        [Header("Источники")]
        public PoiManager poiManager;
        [Tooltip("Notes root — резолвит/создаёт привязанную к POI группу страниц при «Открыть →».")]
        public NotesRootBuilder notesRoot;
        [Tooltip("Карта — превью показывает фрагмент реальной карты под точкой (для оценки масштаба иконки).")]
        public WorldMapRenderer mapRenderer;
        [Tooltip("Владелец подземелий — используется, чтобы показать статус «КАРТА ЛОКАЦИИ» и открыть редактор подземелья.")]
        public DungeonManager dungeonManager;

        /// <summary>Invoked by the top bar's back button and after delete. Wired to MapScreenController.ClosePoiEditor.</summary>
        public System.Action OnCloseRequested;
        /// <summary>Invoked by the «КАРТА ЛОКАЦИИ» row. Wired to MapScreenController.OpenDungeonEditor.</summary>
        public System.Action<PoiData> OnOpenDungeonRequested;
        /// <summary>Invoked by the «Открыть →» notes row, with (pageId, title). Wired to
        /// MapScreenController.OpenPageTab — see there for why a page is opened through the workspace's tabs
        /// rather than by moving a document-wide "active page". A hook rather than a serialized reference for
        /// the same reason OnCloseRequested is one: nothing here may reach into the map screen, and the wiring
        /// is code (MapScreenController.Start), so no scene edit is needed to make it work.</summary>
        public System.Action<string, string> OnOpenPageRequested;

        /// <summary>Container for the live map-scale preview; EnsurePreviewWidgets fills it.</summary>
        public RectTransform PreviewContainer { get; private set; }

        PoiData current;
        bool built;

        Font font;
        InputField nameField;
        InputField descField;
        Image iconThumb;
        Slider iconScaleSlider;
        Slider labelScaleSlider;
        Transform previewImageSection;   // children rebuilt by RefreshPreviewImageSection() after every change
        Text notesLabel;
        Text mapSectionLabel;
        Text mapExplanation;
        Button mapButton;
        GameObject mapCaptionGO;
        GameObject mapRowGO;
        Image previewIcon;
        Text previewLabel;
        RawImage previewMapImage;   // shows a fragment of the real map (RenderTexture) under the icon
        Camera previewCamera;
        RenderTexture previewRT;
        readonly Dictionary<PoiType, Button> typeButtons =
            new Dictionary<PoiType, Button>();

        // Preview camera half-height in world units (fixed reference zoom). The icon is drawn at its
        // TRUE world size relative to this fragment, so the DM can judge icon-vs-map scale. ~100 → the
        // fragment spans 200 world units; a default 36-unit icon reads at ~18% of the preview height.
        const float PreviewOrthoSize = 100f;
        const int PreviewRTSize = 512;

        static readonly ExtensionFilter[] IconFilters =
        {
            new ExtensionFilter("Images", "png", "jpg", "jpeg", "gif"),
        };

        void Awake()
        {
            if (isActiveAndEnabled) EnsureBuilt();
        }

        void EnsureBuilt()
        {
            if (built) return;
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
            built = true;
        }

        /// <summary>Bind the editor to a POI and populate all controls. Safe before first activation.</summary>
        public void Bind(PoiData poi)
        {
            EnsureBuilt();
            current = poi;
            if (poi == null) return;
            ApplyTypeHighlight(poi.Type);
            nameField.SetTextWithoutNotify(poi.Name);
            descField.SetTextWithoutNotify(poi.Description);
            iconScaleSlider.SetValueWithoutNotify(poi.IconScale);
            labelScaleSlider.SetValueWithoutNotify(poi.LabelScale);
            UpdateIconThumb(poi);
            RefreshPreviewImageSection();
            UpdateNotesLabel(poi);
            RefreshPreview();
            RefreshMapSectionLabel();
        }

        /// <summary>Refresh the preview: move the fragment camera over the POI's map location and draw the
        /// icon (and label) at their TRUE world size relative to that fragment, so the DM can judge how big
        /// the icon is on the map. Icon px = worldSize·IconScale × (previewSquare / fragmentWorldHeight).</summary>
        public void RefreshPreview()
        {
            if (PreviewContainer == null) return;
            EnsurePreviewWidgets();
            bool has = current != null;
            previewIcon.enabled = has;
            previewLabel.enabled = has;
            previewMapImage.enabled = has;
            if (!has) return;

            float h = PreviewContainer.rect.height;
            float w = PreviewContainer.rect.width;
            if (h < 1f || w < 1f) return; // not laid out yet (Bind runs before activation) — LateUpdate retries

            // Match the camera's aspect to the container so the fragment fills it without distortion,
            // and place the top-down fragment camera over the POI's world position.
            if (previewCamera != null)
            {
                previewCamera.aspect = w / h;
                float y = poiManager != null ? poiManager.poiYOffset : 0.5f;
                Vector3 world = mapRenderer != null
                    ? mapRenderer.transform.TransformPoint(new Vector3(current.WorldPosition.X, y, current.WorldPosition.Y))
                    : new Vector3(current.WorldPosition.X, y, current.WorldPosition.Y);
                previewCamera.transform.position = new Vector3(world.x, world.y + 1000f, world.z);
            }

            // Icon at TRUE scale: worldSize·IconScale → px via (containerHeight / fragmentWorldHeight),
            // where fragmentWorldHeight = 2·orthoSize.
            float worldToPx = h / (2f * PreviewOrthoSize);
            previewIcon.sprite = IconSpriteFor(current);
            float iconWorld = (poiManager != null ? poiManager.iconWorldSize : 36f) * Mathf.Max(0.01f, current.IconScale);
            float iconPx = iconWorld * worldToPx;
            previewIcon.rectTransform.sizeDelta = new Vector2(iconPx, iconPx);

            previewLabel.text = string.IsNullOrEmpty(current.Name) ? "Без названия" : current.Name;
            float labelWorld = (poiManager != null ? poiManager.labelCharacterSize : 1.5f) * Mathf.Max(0.01f, current.LabelScale) * 6f;
            previewLabel.fontSize = Mathf.Clamp(Mathf.RoundToInt(labelWorld * worldToPx), 8, 120);
            previewLabel.rectTransform.anchoredPosition = new Vector2(0f, -(iconPx * 0.5f) - 6f);
        }

        void EnsurePreviewWidgets()
        {
            if (previewIcon != null) return;

            // Fragment camera → RenderTexture: renders the real map WITHOUT POI markers (culls the "POI"
            // layer). Child of this screen, so it only renders while the editor is open.
            previewRT = new RenderTexture(PreviewRTSize, PreviewRTSize, 16) { name = "PoiPreviewRT" };
            var camGO = new GameObject("PoiPreviewCamera");
            camGO.transform.SetParent(transform, false);
            camGO.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // top-down, like the main map camera
            previewCamera = camGO.AddComponent<Camera>();
            previewCamera.orthographic = true;
            previewCamera.orthographicSize = PreviewOrthoSize;
            previewCamera.nearClipPlane = 0.3f;
            previewCamera.farClipPlane = 5000f;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = new Color(0.04f, 0.05f, 0.07f, 1f);
            previewCamera.targetTexture = previewRT;
            int poiLayer = LayerMask.NameToLayer("POI");
            previewCamera.cullingMask = poiLayer >= 0 ? ~(1 << poiLayer) : ~0; // everything except POI markers

            // Map fragment (centered square RawImage).
            var mapGO = new GameObject("PreviewMap");
            mapGO.transform.SetParent(PreviewContainer, false);
            previewMapImage = mapGO.AddComponent<RawImage>();
            previewMapImage.texture = previewRT;
            previewMapImage.raycastTarget = false;
            var mrr = previewMapImage.rectTransform;
            mrr.anchorMin = Vector2.zero;   // fill the whole preview container
            mrr.anchorMax = Vector2.one;
            mrr.offsetMin = Vector2.zero;
            mrr.offsetMax = Vector2.zero;

            // Icon overlay (on top of the fragment, centered = camera centre = POI position).
            var iconGO = new GameObject("PreviewIcon");
            iconGO.transform.SetParent(PreviewContainer, false);
            previewIcon = iconGO.AddComponent<Image>();
            previewIcon.preserveAspect = true;
            previewIcon.raycastTarget = false;
            var ir = previewIcon.rectTransform;
            ir.anchorMin = new Vector2(0.5f, 0.5f);
            ir.anchorMax = new Vector2(0.5f, 0.5f);
            ir.pivot = new Vector2(0.5f, 0.5f);

            var lblGO = new GameObject("PreviewLabel");
            lblGO.transform.SetParent(PreviewContainer, false);
            previewLabel = lblGO.AddComponent<Text>();
            previewLabel.font = font;
            previewLabel.alignment = TextAnchor.UpperCenter;
            previewLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            previewLabel.verticalOverflow = VerticalWrapMode.Overflow;
            ThemeService.Tag(previewLabel, ThemeRole.Txt);
            previewLabel.raycastTarget = false;
            var lr = previewLabel.rectTransform;
            lr.anchorMin = new Vector2(0.5f, 0.5f);
            lr.anchorMax = new Vector2(0.5f, 0.5f);
            lr.pivot = new Vector2(0.5f, 1f);
            lr.sizeDelta = new Vector2(PreviewContainer.rect.width, 30f);
        }

        void LateUpdate()
        {
            // Bind() runs before the editor GameObject is activated (container rect = 0 then), so re-run
            // the layout-dependent preview sizing each frame while open — this makes the fragment fill the
            // section and the icon read at the right size once the layout is computed.
            if (built && current != null) RefreshPreview();
        }

        void OnDestroy()
        {
            if (previewRT != null) { previewRT.Release(); Destroy(previewRT); previewRT = null; }
        }

        // ── Data helpers ─────────────────────────────────────────────────────────

        void UpdateIconThumb(PoiData poi)
        {
            if (iconThumb == null) return;
            iconThumb.sprite = IconSpriteFor(poi);
        }

        static Sprite IconSpriteFor(PoiData poi)
        {
            if (poi.CustomIconBytes != null && poi.CustomIconBytes.Length > 0)
            {
                var tex = new Texture2D(2, 2);
                if (tex.LoadImage(poi.CustomIconBytes))
                    return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            return PoiPlaceholderFactory.GetPlaceholder(poi.Type);
        }

        void UpdateNotesLabel(PoiData poi)
        {
            if (notesLabel == null) return;
            var doc = notesRoot != null ? notesRoot.DocumentController : null;
            var group = doc != null ? doc.FindGroupByPoiId(poi.Id) : null;
            notesLabel.text = group != null ? $"Группа «{group.Title}»" : "Заметки ещё не созданы";
        }

        void OnPickIconClicked()
        {
            if (current == null) return;
            var paths = StandaloneFileBrowser.OpenFilePanel("Выбрать иконку", "", IconFilters, false);
            if (paths == null || paths.Length == 0 || string.IsNullOrEmpty(paths[0])) return;
            byte[] bytes = System.IO.File.ReadAllBytes(paths[0]);
            poiManager.UpdatePoiIconBytes(current.Id, bytes, paths[0]);
            UpdateIconThumb(current);
            RefreshPreview();
        }

        void ResetIconToType()
        {
            if (current == null) return;
            poiManager.UpdatePoiIconBytes(current.Id, null, null);
            UpdateIconThumb(current);
            RefreshPreview();
        }

        // Preview image (Ц1.7 Task 4): mirrors DungeonInspectorPanel.BuildPreviewSection/PickPreviewImage
        // (Room.Preview) but for PoiData.Preview — the container is built once (EnsureBuilt/BuildColumns)
        // and its children are torn down + rebuilt here on every change, so the thumbnail/button labels
        // stay in sync without this screen needing a whole-panel Rebuild() like DungeonInspectorPanel has.
        void RefreshPreviewImageSection()
        {
            if (previewImageSection == null || current == null) return;
            for (int i = previewImageSection.childCount - 1; i >= 0; i--)
                Destroy(previewImageSection.GetChild(i).gameObject);

            // e20: миниатюра 120 × 80 слева, «Заменить…» и тихое «Убрать» справа.
            var frame = new GameObject("Thumb", typeof(RectTransform));
            frame.transform.SetParent(previewImageSection, false);
            SoftUi.Plate(frame, ThemeRole.Panel2, SoftMetrics.ControlRadius).raycastTarget = false;
            frame.AddComponent<Mask>().showMaskGraphic = true;
            var fle = frame.AddComponent<LayoutElement>();
            fle.preferredWidth = 120f; fle.preferredHeight = 80f;
            if (current.Preview != null)
            {
                var tex = new Texture2D(2, 2);
                if (tex.LoadImage(current.Preview))
                {
                    var picGO = new GameObject("Picture", typeof(RectTransform));
                    picGO.transform.SetParent(frame.transform, false);
                    Stretch((RectTransform)picGO.transform);
                    var img = picGO.AddComponent<Image>();
                    img.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                    img.preserveAspect = true;
                    img.raycastTarget = false;
                }
            }

            SoftUi.Button(previewImageSection, current.Preview != null ? "Заменить…" : "Добавить…", OnPickPreviewImageClicked);
            if (current.Preview != null)
                SoftUi.Button(previewImageSection, "Убрать", RemovePreviewImage, SoftButtonKind.Ghost);
        }

        // StandaloneFileBrowser.OpenFilePanel -> ImageImport.LoadAndShrink(path, 512) -> PoiData.Preview.
        // Same IconFilters extension list DungeonInspectorPanel.PreviewImageFilters uses (png/jpg/jpeg/gif).
        // LoadAndShrink bounds the longest side to 512px and re-encodes to PNG regardless of source format.
        // A null result (unreadable/undecodable file) or a cancelled picker is a silent no-op, matching the
        // PickPreviewImage precedent. current.Preview is the SAME PoiData reference PoiManager holds in its
        // list (Bind() never copies), so this direct field write is the write-through — same convention as
        // UpdatePoiDescription (also a bare field set, no marker refresh/OnPoisChanged needed for text-only data).
        void OnPickPreviewImageClicked()
        {
            if (current == null) return;
            var paths = StandaloneFileBrowser.OpenFilePanel("Выбрать изображение", "", IconFilters, false);
            if (paths == null || paths.Length == 0 || string.IsNullOrEmpty(paths[0])) return;
            byte[] shrunk = ImageImport.LoadAndShrink(paths[0], 512);
            if (shrunk == null) return;
            current.Preview = shrunk;
            RefreshPreviewImageSection();
        }

        void RemovePreviewImage()
        {
            if (current == null) return;
            current.Preview = null;
            RefreshPreviewImageSection();
        }

        /// <summary>«Открыть →»: get-or-create the point's own page group, then open its first page IN A TAB
        /// and close this editor's tab behind it. Опубликован наружу через OnOpenPageRequested, а не звонком
        /// в модель заметок: страницу теперь показывает та панель, у которой она во вкладке, поэтому
        /// «открыть» — это действие рабочего пространства, а не документа.
        ///
        /// A group created here always has its page, so `Pages[0]` cannot be out of range; a group that
        /// somehow arrives EMPTY (a project saved by a future version, a group the DM emptied from the
        /// navigator) is left alone rather than indexed into — the editor simply does not close.</summary>
        void OnOpenPagesClicked()
        {
            if (current == null || notesRoot == null) return;
            var doc = notesRoot.DocumentController;
            var group = doc.FindGroupByPoiId(current.Id);
            if (group == null)
            {
                group = doc.CreateGroup(current.Name, current.Id);
                doc.CreatePage(group.Id, "Страница 1");
            }
            if (group.Pages.Count == 0) return;

            var page = group.Pages[0];
            OnOpenPageRequested?.Invoke(page.Id, page.Name);
            OnCloseRequested?.Invoke();
        }

        // ── UI construction ──────────────────────────────────────────────────────

        void BuildUI()
        {
            var canvasGO = new GameObject("PoiEditorCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();

            var root = new GameObject("Root");
            root.transform.SetParent(canvasGO.transform, false);
            var rootImg = root.AddComponent<Image>();
            ThemeService.Tag(rootImg, ThemeRole.Bg);
            Stretch(root.GetComponent<RectTransform>());

            // Лист редактора (e20): поверхность со скруглением 16 на цвете фона, отступ 14.
            var surface = new GameObject("Surface", typeof(RectTransform));
            surface.transform.SetParent(root.transform, false);
            var sr = (RectTransform)surface.transform;
            Stretch(sr);
            sr.offsetMin = new Vector2(14f, 14f);
            sr.offsetMax = new Vector2(-14f, -14f);
            SoftUi.Plate(surface, ThemeRole.Panel, SoftMetrics.PanelRadius).raycastTarget = false;

            BuildTopBar(surface.transform);
            BuildColumns(surface.transform);
        }

        void BuildTopBar(Transform parent)
        {
            var bar = new GameObject("TopBar", typeof(RectTransform));
            bar.transform.SetParent(parent, false);
            var br = bar.GetComponent<RectTransform>();
            br.anchorMin = new Vector2(0f, 1f);
            br.anchorMax = new Vector2(1f, 1f);
            br.pivot = new Vector2(0.5f, 1f);
            br.sizeDelta = new Vector2(0f, TopBarHeight);
            br.anchoredPosition = Vector2.zero;

            var h = bar.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(24, 24, 0, 0);
            h.spacing = 16f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;

            var back = SoftUi.Button(bar.transform, "← К миру", () => OnCloseRequested?.Invoke(), SoftButtonKind.Ghost);
            SoftUi.SetInk(back, ThemeRole.Txt);
            SoftUi.Label(bar.transform, "Редактирование локации", SoftMetrics.CaptionSize, ThemeRole.Mut, bold: true);
            var spacer = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
            spacer.transform.SetParent(bar.transform, false);
            spacer.GetComponent<LayoutElement>().flexibleWidth = 1f;
            var hint = SoftUi.Label(bar.transform, "Смена типа при созданной карте спросит: карта сбросится",
                SoftMetrics.SmallSize, ThemeRole.Mut);
            hint.horizontalOverflow = HorizontalWrapMode.Overflow;
            topHint = hint.gameObject;

            // нижняя линия полосы
            var line = new GameObject("Line", typeof(RectTransform), typeof(Image));
            line.transform.SetParent(bar.transform, false);
            line.AddComponent<LayoutElement>().ignoreLayout = true;
            var lr = (RectTransform)line.transform;
            lr.anchorMin = new Vector2(0f, 0f); lr.anchorMax = new Vector2(1f, 0f);
            lr.pivot = new Vector2(0.5f, 0f);
            lr.sizeDelta = new Vector2(0f, 1f); lr.anchoredPosition = Vector2.zero;
            var li = line.GetComponent<Image>();
            li.raycastTarget = false;
            ThemeService.Tag(li, ThemeRole.Border);
        }

        void BuildColumns(Transform parent)
        {
            // Правая колонка 420 (e20): «Как на карте», привязанные заметки, карточка «Карта локации».
            var right = new GameObject("SideColumn", typeof(RectTransform));
            right.transform.SetParent(parent, false);
            var rr = (RectTransform)right.transform;
            rr.anchorMin = new Vector2(1f, 0f);
            rr.anchorMax = new Vector2(1f, 1f);
            rr.pivot = new Vector2(1f, 1f);
            rr.sizeDelta = new Vector2(SideWidth, -(TopBarHeight + 22f + 22f));
            rr.anchoredPosition = new Vector2(-24f, -(TopBarHeight + 22f));
            var rv = right.AddComponent<VerticalLayoutGroup>();
            rv.spacing = 8f;
            rv.childControlWidth = true; rv.childControlHeight = true;
            rv.childForceExpandWidth = true; rv.childForceExpandHeight = false;

            var side = right.transform;
            AddCaption(side, "Как на карте");
            var preview = new GameObject("PreviewFrame", typeof(RectTransform));
            preview.transform.SetParent(side, false);
            SoftUi.Plate(preview, ThemeRole.Panel2, SoftMetrics.CardRadius).raycastTarget = false;
            preview.AddComponent<Mask>().showMaskGraphic = true;
            preview.AddComponent<LayoutElement>().preferredHeight = PreviewHeight;
            var inner = new GameObject("PreviewContainer");
            inner.transform.SetParent(preview.transform, false);
            PreviewContainer = inner.AddComponent<RectTransform>();
            Stretch(PreviewContainer);

            AddGap(side, 8f);
            AddCaption(side, "Привязанные заметки");
            BuildNotesRow(side);
            AddGap(side, 8f);
            BuildMapStub(side);

            // Левая колонка — форма, с прокруткой.
            var left = new GameObject("EditColumn", typeof(RectTransform));
            left.transform.SetParent(parent, false);
            var lr = (RectTransform)left.transform;
            lr.anchorMin = new Vector2(0f, 0f);
            lr.anchorMax = new Vector2(1f, 1f);
            lr.offsetMin = new Vector2(24f, 22f);
            lr.offsetMax = new Vector2(-(24f + SideWidth + 28f), -(TopBarHeight + 22f));
            // в узкой панели правая колонка ужимается, иначе форма сжималась до 100 px (тур, 10.12.2026)
            var cs = parent.gameObject.AddComponent<ColumnsSizer>();
            cs.side = rr; cs.form = lr; cs.hint = topHint;

            var scrollRect = left.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.scrollSensitivity = 30f;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;

            var viewportGO = new GameObject("Viewport");
            viewportGO.transform.SetParent(left.transform, false);
            viewportGO.AddComponent<RectMask2D>();
            var vpImg = viewportGO.AddComponent<Image>();
            vpImg.color = new Color(0, 0, 0, 0);
            var vpRect = viewportGO.GetComponent<RectTransform>();
            Stretch(vpRect);
            scrollRect.viewport = vpRect;

            var content = new GameObject("Content");
            content.transform.SetParent(viewportGO.transform, false);
            var vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.padding = new RectOffset(0, 8, 0, 8);
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;
            content.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.sizeDelta = Vector2.zero;
            contentRect.anchoredPosition = Vector2.zero;
            scrollRect.content = contentRect;

            var t = content.transform;
            AddCaption(t, "Имя");
            nameField = BuildInputField(t, multiline: false);
            nameField.onEndEdit.AddListener(v => { if (current != null) { poiManager.UpdatePoiName(current.Id, v); RefreshPreview(); } });

            AddGap(t, 10f);
            AddCaption(t, "Тип");
            BuildTypeSelector(t);

            AddGap(t, 10f);
            AddCaption(t, "Описание");
            descField = BuildInputField(t, multiline: true);
            descField.onEndEdit.AddListener(v => { if (current != null) poiManager.UpdatePoiDescription(current.Id, v); });

            AddGap(t, 10f);
            AddCaption(t, "Изображение");
            previewImageSection = BuildPreviewImageSection(t);

            AddGap(t, 10f);
            AddCaption(t, "Иконка на карте");
            BuildIconRow(t);
            iconScaleSlider = AddScaleSliderRow(t, "Иконка", 1f, v => { if (current != null) { poiManager.UpdatePoiIconScale(current.Id, v); RefreshPreview(); } });
            labelScaleSlider = AddScaleSliderRow(t, "Подпись", 1f, v => { if (current != null) { poiManager.UpdatePoiLabelScale(current.Id, v); RefreshPreview(); } });

            AddGap(t, 14f);
            BuildDeleteRow(t);
        }

        const float TopBarHeight = 58f;
        const float SideWidth = 420f;
        const float PreviewHeight = 200f;

        static void AddGap(Transform parent, float height)
        {
            var go = new GameObject("Gap", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.AddComponent<LayoutElement>().preferredHeight = height;
        }

        // ── Section builders (adapted from PoiEditPanel, which is still live as the map's own chrome) ──

        void BuildTypeSelector(Transform t)
        {
            // Сетка 4 × 2 чипов высотой 34 (e20): выбранный — Selected, прочие — Panel2.
            var pickTypes = new (PoiType type, string label)[]
            {
                (PoiType.City, "Город"), (PoiType.Fortress, "Крепость"),
                (PoiType.Tower, "Башня"), (PoiType.Temple, "Храм"), (PoiType.Ruin, "Руины"),
                (PoiType.Dungeon, "Подземелье"), (PoiType.Encounter, "Встреча"),
                (PoiType.Port, "Порт"),
            };
            var container = new GameObject("TypeSelector", typeof(RectTransform));
            container.transform.SetParent(t, false);
            var grid = container.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(120f, SoftMetrics.ControlHeight);
            grid.spacing = new Vector2(6f, 6f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 4;
            // ширина = ширине колонки, а не «4 ячейки»: иначе сетка сама себе задавала ширину
            // (её preferred = 4 ячейки → ячейки по этой ширине) и уезжала за край (тур, 10.12.2026)
            var gle = container.AddComponent<LayoutElement>();
            gle.minWidth = 0f; gle.preferredWidth = 0f; gle.flexibleWidth = 1f;
            gle.preferredHeight = SoftMetrics.ControlHeight * 2f + 6f;
            var sizer = container.AddComponent<TypeGridSizer>();
            sizer.grid = grid; sizer.le = gle;

            foreach (var (type, label) in pickTypes)
            {
                var b = SoftUi.Button(container.transform, label, () => OnTypePicked(type));
                SoftUi.SetFill(b, ThemeRole.Panel2);
                typeButtons[type] = b;
            }
        }

        /// <summary>Ширина ячейки сетки типов — четверть ширины колонки (сетка uGUI сама не тянется).</summary>
        sealed class TypeGridSizer : MonoBehaviour
        {
            public GridLayoutGroup grid;
            public LayoutElement le;
            // каждый кадр, а не по OnRectTransformDimensionsChange: событие приходило со старой,
            // полноэкранной шириной, и вторая колонка типов уезжала за край (тур, 10.12.2026)
            void LateUpdate()
            {
                if (grid == null) return;
                float w = ((RectTransform)transform).rect.width;
                if (w < 1f) return;
                int cols = w >= 4f * 90f + 18f ? 4 : 2;   // узко — две колонки по четыре ряда
                if (grid.constraintCount != cols)
                {
                    grid.constraintCount = cols;
                    int rows = 8 / cols;
                    if (le != null) le.preferredHeight = grid.cellSize.y * rows + grid.spacing.y * (rows - 1);
                }
                float cell = Mathf.Floor((w - grid.spacing.x * (cols - 1)) / cols);
                if (Mathf.Abs(cell - grid.cellSize.x) > 0.5f) grid.cellSize = new Vector2(cell, grid.cellSize.y);
            }
        }

        GameObject topHint;

        /// <summary>Правая колонка: 420, но не больше 42% ширины поверхности (не уже 220);
        /// подсказку в шапке прячем, когда поверхность уже 900.</summary>
        sealed class ColumnsSizer : MonoBehaviour
        {
            public RectTransform side, form;
            public GameObject hint;
            float lastW = -1f;
            void LateUpdate()
            {
                float w = ((RectTransform)transform).rect.width;
                if (w < 1f || Mathf.Abs(w - lastW) < 0.5f) return;
                lastW = w;
                float sw = Mathf.Clamp(Mathf.Floor(w * 0.42f), 220f, SideWidth);
                if (side != null) side.sizeDelta = new Vector2(sw, side.sizeDelta.y);
                if (form != null) form.offsetMax = new Vector2(-(24f + sw + 28f), form.offsetMax.y);
                if (hint != null) hint.SetActive(w >= 900f);
            }
        }

        void ApplyTypeHighlight(PoiType type)
        {
            foreach (var kvp in typeButtons)
            {
                bool on = kvp.Key == type;
                SoftUi.SetFill(kvp.Value, on ? ThemeRole.Selected : ThemeRole.Panel2);
                SoftUi.SetInk(kvp.Value, on ? ThemeRole.OnSelected : ThemeRole.Txt);
            }
        }

        /// <summary>Handles a type-button click. If the POI already has a saved interior whose Kind
        /// won't match the new type's interior kind (or the new type has no interior at all, e.g.
        /// City), the saved map would become a mismatch — confirm with the DM before discarding it.
        /// Otherwise applies the type change immediately (bug #3: this must run RefreshMapSectionLabel
        /// so the «КАРТА ЛОКАЦИИ» row updates right away, not only after leaving and reopening).</summary>
        void OnTypePicked(PoiType type)
        {
            if (current == null) return;
            var newKind = Profiles.InteriorKindForPoiType(type);
            var existing = dungeonManager != null ? dungeonManager.GetByPoiId(current.Id) : null;
            // Conflict when a map exists AND the new type's interior kind differs (a null new-kind, e.g. City, also conflicts).
            bool conflict = existing != null && newKind != existing.Kind;
            if (conflict)
            {
                string mapWord = existing.Kind == InteriorKind.Building ? "здания"
                               : existing.Kind == InteriorKind.Settlement ? "поселения"
                               : "подземелья";
                ConfirmDialog.Show(font, "Сменить тип точки?",
                    $"У этой точки есть карта {mapWord}, которая не подойдёт новому типу. Сбросить карту?", "Сменить тип",
                    ok =>
                    {
                        if (!ok) return;                       // keep the OLD type + map — do nothing
                        dungeonManager.RemoveForPoi(current.Id);
                        ApplyType(type);
                    });
                return;                                        // wait for the dialog; do NOT change the type yet
            }
            ApplyType(type);
        }

        void ApplyType(PoiType type)
        {
            poiManager.UpdatePoiType(current.Id, type);
            ApplyTypeHighlight(type);
            RefreshPreview();
            RefreshMapSectionLabel();   // #3: refresh the map row visibility + label immediately on type change
        }

        // Persistent container for the «ИЗОБРАЖЕНИЕ» section — its contents are (re)built by
        // RefreshPreviewImageSection, which is called once from Bind() and again after every add/
        // replace/remove so the thumbnail and button labels stay in sync with current.Preview.
        Transform BuildPreviewImageSection(Transform t)
        {
            var container = new GameObject("PreviewImageSection", typeof(RectTransform));
            container.transform.SetParent(t, false);
            var vlg = container.AddComponent<HorizontalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childAlignment = TextAnchor.MiddleLeft;
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = false;
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;
            // No ContentSizeFitter here: a VerticalLayoutGroup already reports its own preferred height
            // via ILayoutElement, computed from its children — adding a ContentSizeFitter on top would
            // fight the outer content VLG (childControlHeight=true) for the same axis (Unity anti-pattern).
            return container.transform;
        }

        void BuildIconRow(Transform t)
        {
            var rowGO = new GameObject("IconRow");
            rowGO.transform.SetParent(t, false);
            var hlg = rowGO.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childForceExpandWidth = false;
            hlg.childControlHeight = true;
            hlg.childForceExpandHeight = false;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            rowGO.AddComponent<LayoutElement>().preferredHeight = SoftMetrics.ControlHeight;

            var previewGO = new GameObject("Preview");
            previewGO.transform.SetParent(rowGO.transform, false);
            previewGO.AddComponent<RectTransform>();
            SoftUi.Plate(previewGO, ThemeRole.Panel2, SoftMetrics.SegmentRadius).raycastTarget = false;
            var ple = previewGO.AddComponent<LayoutElement>();
            ple.preferredWidth = SoftMetrics.ControlHeight; ple.preferredHeight = SoftMetrics.ControlHeight;
            var iconGO = new GameObject("Icon");
            iconGO.transform.SetParent(previewGO.transform, false);
            iconThumb = iconGO.AddComponent<Image>();
            iconThumb.preserveAspect = true;
            iconThumb.raycastTarget = false;
            var iconRect = iconGO.GetComponent<RectTransform>();
            iconRect.anchorMin = Vector2.zero;
            iconRect.anchorMax = Vector2.one;
            iconRect.offsetMin = new Vector2(3f, 3f);
            iconRect.offsetMax = new Vector2(-3f, -3f);

            SoftUi.Button(rowGO.transform, "Выбрать иконку…", OnPickIconClicked);
            SoftUi.Button(rowGO.transform, "Как у типа", ResetIconToType, SoftButtonKind.Ghost);
        }

        void BuildNotesRow(Transform t)
        {
            // rw-row (e20): имя группы слева, «Открыть →» акцентом справа.
            var rowGO = new GameObject("NotesRow", typeof(RectTransform));
            rowGO.transform.SetParent(t, false);
            var bg = SoftUi.Plate(rowGO, ThemeRole.Panel2, SoftMetrics.SegmentRadius);
            rowGO.AddComponent<LayoutElement>().preferredHeight = SoftMetrics.ControlHeight;
            var btn = rowGO.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(OnOpenPagesClicked);

            notesLabel = MakeText(rowGO.transform, "Заметки ещё не созданы", SoftMetrics.BodySize, ThemeRole.Txt, FontStyle.Normal, TextAnchor.MiddleLeft);
            notesLabel.raycastTarget = false;
            var lr = notesLabel.rectTransform;
            lr.anchorMin = new Vector2(0f, 0f);
            lr.anchorMax = new Vector2(1f, 1f);
            lr.offsetMin = new Vector2(12f, 0f);
            lr.offsetMax = new Vector2(-100f, 0f);

            var open = MakeText(rowGO.transform, "Открыть →", SoftMetrics.SmallSize, ThemeRole.Accent, FontStyle.Normal, TextAnchor.MiddleRight);
            open.raycastTarget = false;
            var orr = open.rectTransform;
            orr.anchorMin = new Vector2(1f, 0f);
            orr.anchorMax = new Vector2(1f, 1f);
            orr.pivot = new Vector2(1f, 0.5f);
            orr.sizeDelta = new Vector2(90f, 0f);
            orr.anchoredPosition = new Vector2(-12f, 0f);
        }

        void BuildMapStub(Transform t)
        {
            // Карточка «Карта локации» (e20): поле фона, заголовок, пояснение по виду, главная кнопка.
            var card = new GameObject("MapCard", typeof(RectTransform));
            card.transform.SetParent(t, false);
            mapRowGO = card;
            mapCaptionGO = card;
            SoftUi.Plate(card, ThemeRole.Bg, SoftMetrics.CardRadius).raycastTarget = false;
            var v = card.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(16, 16, 16, 16);
            v.spacing = 10f;
            v.childAlignment = TextAnchor.UpperLeft;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = false; v.childForceExpandHeight = false;

            SoftUi.Title(card.transform, "Карта локации", 17);
            mapExplanation = SoftUi.Paragraph(card.transform, "");
            mapButton = SoftUi.Button(card.transform, "Создать карту подземелья",
                () => { if (current != null) OnOpenDungeonRequested?.Invoke(current); }, SoftButtonKind.Primary);
            mapSectionLabel = mapButton.GetComponentInChildren<Text>();
        }

        /// <summary>Public hook so MapScreenController can refresh the «Карта локации» label after an
        /// interior is closed. The POI editor's own TAB was never closed, so it is still bound to the same
        /// POI and no re-Bind — the only other thing that computes this label — happens on that path.</summary>
        public void RefreshMapSection() => RefreshMapSectionLabel();

        /// <summary>Gates the «КАРТА ЛОКАЦИИ» row: visible only for a POI type that can open an interior
        /// (Tower/Temple/Fortress/Ruin/Dungeon), OR one that already has an interior saved (covers a POI
        /// whose type was since changed away from an interior-eligible type). Label adapts by kind — a
        /// Building POI reads "…карту здания" (N этажей), a Dungeon POI keeps the existing "…подземелья"
        /// wording (N уровней).</summary>
        void RefreshMapSectionLabel()
        {
            if (mapSectionLabel == null || current == null) return;
            var typeKind = Profiles.InteriorKindForPoiType(current.Type);
            bool hasInterior = dungeonManager != null && dungeonManager.HasDungeon(current.Id);
            bool show = typeKind != null || hasInterior;
            if (mapCaptionGO != null) mapCaptionGO.SetActive(show);
            if (mapRowGO != null) mapRowGO.SetActive(show);
            if (!show) return;

            var existing = hasInterior ? dungeonManager.GetByPoiId(current.Id) : null;
            // The POI's current type decides the label's wording; fall back to the saved interior's own
            // Kind only if the type no longer maps to an interior (edge case above) but one still exists.
            InteriorKind kind = typeKind ?? existing.Kind;
            int floors = existing != null ? existing.Floors.Count : 0;

            if (mapExplanation != null)
                mapExplanation.text = kind == InteriorKind.Building ? "У здания — план по этажам."
                    : kind == InteriorKind.Settlement ? "У поселения — улицы, дома и стена."
                    : "У подземелья — схема комнат по уровням.";

            mapSectionLabel.text = kind == InteriorKind.Building
                ? (floors > 0 ? $"Открыть карту здания ({floors} эт.)" : "Создать карту здания")
                : kind == InteriorKind.Settlement
                    ? (floors > 0 ? "Открыть карту поселения" : "Создать карту поселения")
                    : (floors > 0 ? $"Открыть карту подземелья ({floors} ур.)" : "Создать карту подземелья");
        }

        void BuildDeleteRow(Transform t)
        {
            var row = new GameObject("DeleteRow", typeof(RectTransform));
            row.transform.SetParent(t, false);
            var h = row.AddComponent<HorizontalLayoutGroup>();
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            SoftUi.Button(row.transform, "Удалить точку", () =>
            {
                if (current != null) poiManager.DeletePoi(current.Id);
                OnCloseRequested?.Invoke();
            }, SoftButtonKind.Danger);
        }

        // ── Small builder primitives ───────────────────────────────────────────────

        InputField BuildInputField(Transform parent, bool multiline)
        {
            // rw-field (e20): поле Panel2 со скруглением 10; имя — крупнее (42 / 18), описание — 96.
            var go = new GameObject("InputField", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var bg = SoftUi.Plate(go, ThemeRole.Panel2, SoftMetrics.ControlRadius);
            var field = go.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.transition = Selectable.Transition.None;
            field.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;

            int size = multiline ? SoftMetrics.BodySize : 18;
            var anchor = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            var text = MakeText(go.transform, "", size, ThemeRole.Txt, FontStyle.Normal, anchor);
            text.supportRichText = false;
            text.horizontalOverflow = multiline ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            var textRect = text.rectTransform;
            Stretch(textRect);
            textRect.offsetMin = new Vector2(12f, 8f);
            textRect.offsetMax = new Vector2(-12f, -8f);
            field.textComponent = text;

            var ph = MakeText(go.transform, multiline ? "Что здесь, кто внутри, чем опасно" : "", size, ThemeRole.Mut, FontStyle.Normal, anchor);
            var phRect = ph.rectTransform;
            Stretch(phRect);
            phRect.offsetMin = new Vector2(12f, 8f);
            phRect.offsetMax = new Vector2(-12f, -8f);
            field.placeholder = ph;

            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = multiline ? 96f : 42f;
            le.flexibleWidth = 1f;
            return field;
        }

        Slider AddScaleSliderRow(Transform parent, string label, float defaultValue, System.Action<float> onChanged)
        {
            var rowGO = new GameObject($"{label}ScaleRow");
            rowGO.transform.SetParent(parent, false);
            var hLayout = rowGO.AddComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 6f;
            hLayout.childControlWidth = false;
            hLayout.childControlHeight = false;
            hLayout.childAlignment = TextAnchor.MiddleLeft;
            rowGO.AddComponent<LayoutElement>().preferredHeight = 20f;

            var lbl = MakeText(rowGO.transform, label, 11, ThemeRole.Txt, FontStyle.Normal, TextAnchor.MiddleLeft);
            lbl.rectTransform.sizeDelta = new Vector2(68f, 20f);

            var sliderGO = new GameObject("Slider");
            sliderGO.transform.SetParent(rowGO.transform, false);
            var slider = sliderGO.AddComponent<Slider>();
            slider.minValue = 0.25f;
            slider.maxValue = 4f;
            slider.value = defaultValue;
            sliderGO.GetComponent<RectTransform>().sizeDelta = new Vector2(140f, 20f);

            var bg = new GameObject("Bg");
            bg.transform.SetParent(sliderGO.transform, false);
            var bgImg = bg.AddComponent<Image>();
            ThemeService.Tag(bgImg, ThemeRole.Elev);
            var bgRect = bg.GetComponent<RectTransform>();
            bgRect.anchorMin = new Vector2(0f, 0.42f);
            bgRect.anchorMax = new Vector2(1f, 0.58f);
            bgRect.sizeDelta = Vector2.zero;

            var fill = new GameObject("Fill");
            fill.transform.SetParent(sliderGO.transform, false);
            var fillImg = fill.AddComponent<Image>();
            ThemeService.Tag(fillImg, ThemeRole.Accent, 0.9f);
            var fillRect = fill.GetComponent<RectTransform>();
            fillRect.anchorMin = new Vector2(0f, 0.42f);
            fillRect.anchorMax = new Vector2(0f, 0.58f);
            fillRect.sizeDelta = Vector2.zero;
            slider.fillRect = fillRect;

            var handleArea = new GameObject("HandleArea");
            handleArea.transform.SetParent(sliderGO.transform, false);
            var haRect = handleArea.AddComponent<RectTransform>();
            haRect.anchorMin = new Vector2(0f, 0.25f);
            haRect.anchorMax = new Vector2(1f, 0.75f);
            haRect.sizeDelta = Vector2.zero;

            var handle = new GameObject("Handle");
            handle.transform.SetParent(handleArea.transform, false);
            var handleImg = handle.AddComponent<Image>();
            ThemeService.Tag(handleImg, ThemeRole.Accent);
            var handleRect = handle.GetComponent<RectTransform>();
            handleRect.sizeDelta = new Vector2(6f, 0f);
            slider.handleRect = handleRect;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;

            var valueText = MakeText(rowGO.transform, defaultValue.ToString("F2"), 11, ThemeRole.Txt, FontStyle.Normal, TextAnchor.MiddleRight);
            valueText.rectTransform.sizeDelta = new Vector2(40f, 20f);

            slider.onValueChanged.AddListener(v =>
            {
                valueText.text = v.ToString("F2");
                onChanged(v);
            });
            return slider;
        }

        Text AddCaption(Transform parent, string text)
        {
            // rw-label: обычный регистр, приглушённая, 14
            var label = MakeText(parent, text, SoftMetrics.BodySize, ThemeRole.Mut, FontStyle.Bold, TextAnchor.MiddleLeft);
            label.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;
            return label;
        }

        Text MakeText(Transform parent, string content, int size, ThemeRole role, FontStyle style, TextAnchor anchor)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<Text>();
            text.text = content;
            text.font = font;
            text.fontSize = size;
            text.fontStyle = style;
            ThemeService.Tag(text, role);
            text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.zero;
            r.offsetMax = Vector2.zero;
        }
    }
}
