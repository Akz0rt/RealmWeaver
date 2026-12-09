using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    public enum MapSizePreset { Small, Medium, Large }
    public enum LandShapePreset { Continent, Archipelago, Islands }

    /// <summary>
    /// Empty-state screen shown when WorldMapRenderer.Cells == null. Collects seed/size/
    /// land-shape, then hands off to MapScreenController.StartGeneration.
    /// Laid out to match design_handoff_realmweaver_ui screens/*/02-generate.png (560px card,
    /// icon-plate header, description, tight field sections). Self-contained -- add to the scene,
    /// assign `controller` and `projectMenuBar` in the Inspector.
    /// </summary>
    public class GenerationScreenUI : MonoBehaviour
    {
        public MapScreenController controller;
        public ProjectMenuBar projectMenuBar;


        InputField seedField;
        MapSizePreset selectedSize = MapSizePreset.Medium;
        LandShapePreset selectedShape = LandShapePreset.Continent;

        RectTransform cardRect;
        RectTransform contentRect;
        float cardTargetWidth;

        void Awake()
        {
            EnsureEventSystemExists();
            BuildUI();
        }

        static void EnsureEventSystemExists()
        {
            if (EventSystem.current != null) return;
            var go = new GameObject("EventSystem (auto-created)");
            go.AddComponent<EventSystem>();
            go.AddComponent<InputSystemUIInputModule>();
        }

        public static int StableSeedHash(string s)
        {
            unchecked
            {
                int hash = 23;
                foreach (char c in s) hash = hash * 31 + c;
                return hash;
            }
        }

        static string RandomSeedString()
        {
            const string letters = "abcdefghijklmnopqrstuvwxyz";
            var rng = new System.Random();
            var chars = new char[8];
            for (int i = 0; i < chars.Length; i++) chars[i] = letters[rng.Next(letters.Length)];
            return new string(chars) + "-" + rng.Next(1000, 9999);
        }

        // ── Build ────────────────────────────────────────────────────────────────

        void BuildUI()
        {
            var canvasGO = new GameObject("GenerationScreenCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50; // below ProjectMenuBar's popups (100+)
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            var canvasTransform = canvasGO.transform;

            var bgGO = new GameObject("Backdrop");
            bgGO.transform.SetParent(canvasTransform, false);
            var bgImg = bgGO.AddComponent<Image>();
            ThemeService.Tag(bgImg, ThemeRole.Bg);
            var bgRect = bgGO.GetComponent<RectTransform>();
            bgRect.anchorMin = Vector2.zero;
            bgRect.anchorMax = Vector2.one;
            bgRect.sizeDelta = Vector2.zero;

            // «Мягкий» вид (макет A-v2): карточка уже прежних 560 — компактнее, без рамки и тени,
            // от фона её отделяет только оттенок Panel. Прокрутка осталась: на низком окне карточка
            // ужимается по высоте, и содержимое едет внутри неё.
            cardTargetWidth = Mathf.Min(420f, Screen.width - 40f);

            var cardGO = new GameObject("GenerationCard", typeof(RectTransform));
            cardGO.transform.SetParent(canvasTransform, false);
            SoftUi.Plate(cardGO, ThemeRole.Panel, SoftMetrics.CardRadius);
            cardRect = cardGO.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.5f, 0.5f);
            cardRect.anchorMax = new Vector2(0.5f, 0.5f);
            cardRect.sizeDelta = new Vector2(cardTargetWidth, 0f);
            cardRect.anchoredPosition = Vector2.zero;

            var scrollRect = cardGO.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;

            var viewportGO = new GameObject("Viewport");
            viewportGO.transform.SetParent(cardGO.transform, false);
            viewportGO.AddComponent<RectMask2D>();
            var viewportRect = viewportGO.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            scrollRect.viewport = viewportRect;

            var contentGO = new GameObject("Content");
            contentGO.transform.SetParent(viewportGO.transform, false);
            var layout = contentGO.AddComponent<VerticalLayoutGroup>();
            int pad = SoftMetrics.CardPadding;
            layout.padding = new RectOffset(pad, pad, pad, pad);
            layout.spacing = SoftMetrics.FieldGap;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            contentGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            contentRect = contentGO.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.sizeDelta = Vector2.zero;
            scrollRect.content = contentRect;

            var t = contentGO.transform;
            var head = Group(t, 2f);
            SoftUi.Title(head, "Создать карту мира", 16);
            SoftUi.Label(head, "Карта ещё не сгенерирована", SoftMetrics.SmallSize - 1, ThemeRole.Mut);
            SoftUi.Paragraph(t, "Высоты, биомы, климат и сезоны. " +
                                "Настройте параметры или начните со случайного сида.");

            var seed = Group(t, 6f);
            SoftUi.FieldLabel(seed, "Сид");
            var seedRow = SoftUi.Node("SeedRow", seed);
            var rowLayout = seedRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 8f;
            rowLayout.childControlWidth = true;
            rowLayout.childForceExpandWidth = false;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandHeight = true;
            seedField = SoftUi.Field(seedRow, RandomSeedString());
            SoftUi.Button(seedRow, "↻ Случайно", () => seedField.text = RandomSeedString());

            var size = Group(t, 6f);
            SoftUi.FieldLabel(size, "Размер карты");
            SoftUi.Segments(size, new[] { "Малый", "Средний", "Большой" }, (int)selectedSize,
                i => selectedSize = (MapSizePreset)i);

            var shape = Group(t, 6f);
            SoftUi.FieldLabel(shape, "Форма суши");
            SoftUi.Segments(shape, new[] { "Материк", "Архипелаг", "Острова" }, (int)selectedShape,
                i => selectedShape = (LandShapePreset)i);

            SoftUi.Button(t, "Сгенерировать карту", OnGenerateClicked, SoftButtonKind.Primary);
            SoftUi.Label(t, "или", SoftMetrics.SmallSize - 1, ThemeRole.Mut, anchor: TextAnchor.MiddleCenter);
            SoftUi.Button(t, "Открыть проект…", () => projectMenuBar?.TriggerOpenFromExternal());

            ApplyCardHeight();
        }

        void ApplyCardHeight()
        {
            Canvas.ForceUpdateCanvases();
            float contentHeight = LayoutUtility.GetPreferredHeight(contentRect);
            const float screenMargin = 40f;
            float maxHeight = Screen.height - screenMargin * 2f;
            cardRect.sizeDelta = new Vector2(cardTargetWidth, Mathf.Min(contentHeight, maxHeight));
        }

        /// <summary>Поле: подпись над деталью с тесным зазором, а между полями — шаг карточки.</summary>
        static Transform Group(Transform parent, float spacing)
        {
            var rt = SoftUi.Node("Group", parent);
            var vl = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.spacing = spacing;
            vl.childControlWidth = true;
            vl.childForceExpandWidth = true;
            vl.childControlHeight = true;
            vl.childForceExpandHeight = false;
            return rt;
        }

        void OnGenerateClicked()
        {
            var p = new GenerationRequest(seedField.text, selectedSize, selectedShape);
            controller?.StartGeneration(p);
        }
    }

    /// <summary>
    /// Plain data the Generation screen hands to MapScreenController.StartGeneration.
    /// Named GenerationRequest (not GenerationParams) to avoid colliding with
    /// WorldGen.Generation.GenerationParams: both WorldMapRenderer.cs and this file live in
    /// namespace WorldGen.Rendering, and a type declared directly in that namespace always
    /// wins over one pulled in by "using WorldGen.Generation;" -- an unqualified GenerationParams
    /// here would silently shadow the real one project-wide and break WorldMapRenderer.cs.
    /// </summary>
    public class GenerationRequest
    {
        public readonly string SeedText;
        public readonly MapSizePreset Size;
        public readonly LandShapePreset Shape;

        public GenerationRequest(string seedText, MapSizePreset size, LandShapePreset shape)
        {
            SeedText = seedText;
            Size = size;
            Shape = shape;
        }
    }
}
