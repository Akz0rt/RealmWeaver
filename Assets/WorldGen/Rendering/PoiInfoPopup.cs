using UnityEngine;
using UnityEngine.UI;
using WorldGen.Generation;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Lightweight read-only info card shown on a SINGLE click of a POI (world map). Displays the
    /// POI's icon, name, type and a truncated description, plus an «Редактировать»
    /// button. The button invokes <see cref="OnEditRequested"/>, which MapScreenController.Start wires
    /// to its own OpenPoiEditor, so the popup stays decoupled from the editor it opens.
    /// Positions itself near the marker's screen position each frame. Built entirely in code,
    /// following the PoiEditPanel conventions (ThemeService.Tag + LegacyRuntime font + VLG).
    /// </summary>
    public class PoiInfoPopup : MonoBehaviour
    {
        [Header("Источники")]
        public PoiManager poiManager;
        public WorldMapRenderer mapRenderer;
        [Tooltip("Камера, через которую позиция маркера проецируется на экран. Пусто — Camera.main.")]
        public Camera worldCamera;

        [Header("Вид")]
        public float cardWidth = 240f;
        [Tooltip("Смещение карточки вверх от экранной позиции маркера, в пикселях.")]
        public float screenYOffset = 24f;

        /// <summary>Invoked when «Редактировать» is pressed; carries the shown POI. Wired externally, by
        /// MapScreenController.Start, to MapScreenController.OpenPoiEditor. Null = button is a no-op.</summary>
        public System.Action<PoiData> OnEditRequested;

        GameObject cardGO;
        RectTransform cardRect;
        Image iconImage;
        Text nameText;
        Text typeText;
        Image previewImage;
        GameObject previewImageGO;
        LayoutElement previewImageLE;
        Text descText;
        Font font;
        PoiData current;

        void Awake()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
            cardGO.SetActive(false);
        }

        void OnDisable() => Hide();

        public void Show(PoiData poi)
        {
            if (poi == null) { Hide(); return; }
            current = poi;
            Populate(poi);
            cardGO.SetActive(true);
            Reposition();
        }

        public void Hide()
        {
            current = null;
            if (cardGO != null) cardGO.SetActive(false);
        }

        void LateUpdate()
        {
            if (current == null || cardGO == null || !cardGO.activeSelf) return;
            // POI deleted out from under us → close.
            if (poiManager != null && poiManager.GetPoiById(current.Id) == null) { Hide(); return; }
            Reposition();
        }

        void Populate(PoiData poi)
        {
            iconImage.sprite = IconSpriteFor(poi);
            nameText.text = string.IsNullOrEmpty(poi.Name) ? "Без названия" : poi.Name;
            typeText.text = TypeLabel(poi.Type);


            ApplyPreviewImage(poi);

            descText.text = Truncate(poi.Description, 160);
        }

        // Content-driven layout gotcha (this card's height comes from ContentSizeFitter summing every
        // child's preferred height — see BuildUI): the image row's LayoutElement.preferredHeight must be
        // computed from the texture's own aspect at the card's content width (cardWidth minus the VLG's
        // left+right padding), or the block over/under-reports its size and the layout overlaps the
        // description below it. Texture2D created fresh per Populate — no caching, same convention as
        // IconSpriteFor above.
        void ApplyPreviewImage(PoiData poi)
        {
            if (poi.Preview == null) { previewImageGO.SetActive(false); return; }
            var tex = new Texture2D(2, 2);
            if (!tex.LoadImage(poi.Preview)) { previewImageGO.SetActive(false); return; }
            previewImage.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            float contentWidth = cardWidth - 20f; // vlg.padding = (10, 10, 8, 8) in BuildUI — left+right = 20
            previewImageLE.preferredHeight = contentWidth * tex.height / (float)tex.width;
            previewImageGO.SetActive(true);
        }

        Sprite IconSpriteFor(PoiData poi)
        {
            if (poi.CustomIconBytes != null && poi.CustomIconBytes.Length > 0)
            {
                var tex = new Texture2D(2, 2);
                if (tex.LoadImage(poi.CustomIconBytes))
                    return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            return PoiPlaceholderFactory.GetPlaceholder(poi.Type);
        }

        void Reposition()
        {
            var cam = worldCamera != null ? worldCamera : Camera.main;
            if (cam == null || current == null) return;

            float y = poiManager != null ? poiManager.poiYOffset : 0f;
            Vector3 world = mapRenderer != null
                ? mapRenderer.transform.TransformPoint(new Vector3(current.WorldPosition.X, y, current.WorldPosition.Y))
                : new Vector3(current.WorldPosition.X, y, current.WorldPosition.Y);

            Vector3 screen = cam.WorldToScreenPoint(world);
            if (screen.z < 0f) { cardGO.SetActive(false); return; } // marker behind camera

            float half = cardWidth * 0.5f;
            float h = cardRect.sizeDelta.y;
            float x = Mathf.Clamp(screen.x, half + 4f, Screen.width - half - 4f);
            float yPos = Mathf.Clamp(screen.y + screenYOffset, 4f, Screen.height - h - 4f);
            cardRect.anchoredPosition = new Vector2(x, yPos);
        }

        static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max).TrimEnd() + "…";
        }

        /// <summary>Public so QuickOpenPopup (Task 10b) can label a POI's Ctrl+K row with the exact same
        /// Russian word this popup's own type line shows, rather than a second switch that could drift from
        /// this one — the caller maps its own PoiType into a WorldObjectRef.KindLabel; QuickOpen itself
        /// never sees PoiType (see WorldObjectRef's own doc for why).</summary>
        public static string TypeLabel(PoiType t) => t switch
        {
            PoiType.City => "Город",
            PoiType.Fortress => "Крепость",
            PoiType.Tower => "Башня",
            PoiType.Temple => "Храм",
            PoiType.Ruin => "Руины",
            PoiType.Dungeon => "Подземелье",
            PoiType.Encounter => "Встреча",
            PoiType.Port => "Порт",
            _ => "Точка",
        };

        // ── UI construction ──────────────────────────────────────────────────────

        void BuildUI()
        {
            var canvasGO = new GameObject("PoiInfoPopupCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50; // above the map UI, below the POI editor (100)
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();

            // Карточка места rw-poi (макет m17): surface со скруглением 14, тень, полоса акцента 6 сверху.
            cardGO = new GameObject("Card", typeof(RectTransform));
            cardGO.transform.SetParent(canvasGO.transform, false);
            cardRect = cardGO.GetComponent<RectTransform>();
            const int blur = 18;
            var shadow = SoftUi.Layer(cardRect, "Shadow", SoftSprites.Shadow(SoftMetrics.CardRadius, blur), ThemeRole.ShadowFloat);
            shadow.rectTransform.offsetMin = new Vector2(-blur, -blur - 6f);
            shadow.rectTransform.offsetMax = new Vector2(blur, blur - 6f);
            SoftUi.Layer(cardRect, "Fill", SoftSprites.Rounded(SoftMetrics.CardRadius), ThemeRole.Panel).raycastTarget = true;
            var band = SoftUi.Layer(cardRect, "Band", SoftSprites.BandTop(SoftMetrics.CardRadius, 6), ThemeRole.Accent);
            band.rectTransform.anchorMin = new Vector2(0f, 1f);
            band.rectTransform.pivot = new Vector2(0.5f, 1f);
            band.rectTransform.offsetMin = new Vector2(0f, -6f);
            band.rectTransform.offsetMax = Vector2.zero;
            cardRect.anchorMin = new Vector2(0f, 0f);
            cardRect.anchorMax = new Vector2(0f, 0f);
            cardRect.pivot = new Vector2(0.5f, 0f);
            cardRect.sizeDelta = new Vector2(cardWidth, 10f);

            var vlg = cardGO.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(14, 14, 16, 12);
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            var fitter = cardGO.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var t = cardGO.transform;
            BuildHeader(t);
            BuildPreviewImageRow(t);
            descText = BuildBodyText(t, wrap: true, size: SoftMetrics.SmallSize, role: ThemeRole.Mut);
            BuildEditButton(t);
        }

        void BuildHeader(Transform t)
        {
            var rowGO = new GameObject("Header");
            rowGO.transform.SetParent(t, false);
            var hlg = rowGO.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            rowGO.AddComponent<LayoutElement>().minHeight = 24f;

            var iconGO = new GameObject("Icon");
            iconGO.transform.SetParent(rowGO.transform, false);
            iconImage = iconGO.AddComponent<Image>();
            iconImage.preserveAspect = true;
            iconImage.raycastTarget = false;
            iconGO.AddComponent<LayoutElement>().preferredWidth = 24f;
            iconGO.GetComponent<LayoutElement>().preferredHeight = 24f;

            var textCol = new GameObject("Text");
            textCol.transform.SetParent(rowGO.transform, false);
            var colVlg = textCol.AddComponent<VerticalLayoutGroup>();
            colVlg.spacing = 0f;
            colVlg.childControlWidth = true;
            colVlg.childControlHeight = true;
            colVlg.childForceExpandWidth = true;
            textCol.AddComponent<LayoutElement>().flexibleWidth = 1f;

            nameText = MakeText(textCol.transform, "", SoftMetrics.TitleM, ThemeRole.Txt, FontStyle.Bold, TextAnchor.LowerLeft);
            typeText = MakeText(textCol.transform, "", SoftMetrics.SmallSize, ThemeRole.Mut, FontStyle.Normal, TextAnchor.UpperLeft);
        }


        // Aspect-fit image between the header and the description (only when the POI has one — see
        // ApplyPreviewImage for the height computation). Starts hidden; SetActive(false) here is a plain
        // toggle so ContentSizeFitter simply excludes it while there's no preview to show.
        void BuildPreviewImageRow(Transform t)
        {
            previewImageGO = new GameObject("PreviewImage");
            previewImageGO.transform.SetParent(t, false);
            previewImage = previewImageGO.AddComponent<Image>();
            previewImage.preserveAspect = true;
            previewImage.raycastTarget = false;
            previewImageLE = previewImageGO.AddComponent<LayoutElement>();
            previewImageGO.SetActive(false);
        }

        Text BuildBodyText(Transform t, bool wrap, int size, ThemeRole role)
        {
            var go = new GameObject("Body");
            go.transform.SetParent(t, false);
            var text = go.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            ThemeService.Tag(text, role);
            text.alignment = TextAnchor.UpperLeft;
            text.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            var le = go.AddComponent<LayoutElement>();
            le.flexibleWidth = 1f;
            return text;
        }

        /// <summary>«Редактировать» — обычная кнопка набора по левому краю (макет m17), а не золотая
        /// во всю ширину: главная кнопка на экране одна.</summary>
        void BuildEditButton(Transform t)
        {
            var row = SoftUi.Node("EditRow", t);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(0, 0, 6, 0);
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            SoftUi.Button(row, "Редактировать", () =>
            {
                var poi = current;
                Hide();
                if (poi != null) OnEditRequested?.Invoke(poi);
            }).gameObject.name = "EditButton";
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
    }
}
