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

        Text draftLine;
        GameObject returnButton;
        readonly Image[] sizeTiles = new Image[3];
        readonly Text[][] sizeTexts = new Text[3][];
        readonly Image[] shapeTiles = new Image[3];
        readonly Text[][] shapeTexts = new Text[3][];

        static readonly string[] SizeNames = { "Малый", "Средний", "Большой" };
        static readonly string[] SizeSubs = { "≈ 2 000 клеток", "≈ 8 000 клеток", "≈ 20 000 клеток" };
        static readonly string[] ShapeNames = { "Материк", "Архипелаг", "Острова" };
        static readonly string[] ShapeSubs = { "одна большая земля", "несколько крупных", "россыпь малых" };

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

        /// <summary>«Стол картографа» (s02): слева тёмная колонка 400 с настройками, справа лист-черновик
        /// и строка с главной кнопкой. Своих «назад» у формы два: на главный экран и — если мир уже
        /// есть — обратно к нему (раньше это жило только в меню «Файл», а его на этом экране не видно:
        /// столбец ДМ выключен вместе с рабочим пространством).</summary>
        void BuildUI()
        {
            var canvasGO = new GameObject("GenerationScreenCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50; // below ProjectMenuBar's popups (100+)
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            var root = canvasGO.transform;

            var bgGO = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
            bgGO.transform.SetParent(root, false);
            Fill((RectTransform)bgGO.transform);
            ThemeService.Tag(bgGO.GetComponent<Image>(), ThemeRole.Spine);

            // ── слева: настройки ──
            var aside = SoftUi.Node("Aside", root);
            aside.anchorMin = new Vector2(0f, 0f); aside.anchorMax = new Vector2(0f, 1f); aside.pivot = new Vector2(0f, 0.5f);
            aside.sizeDelta = new Vector2(AsideWidth, 0f); aside.anchoredPosition = Vector2.zero;
            var av = aside.gameObject.AddComponent<VerticalLayoutGroup>();
            av.padding = new RectOffset(32, 32, 28, 28);
            av.spacing = 26f;
            av.childControlWidth = true; av.childControlHeight = true;
            av.childForceExpandWidth = true; av.childForceExpandHeight = false;

            var nav = SoftUi.Node("Nav", aside);
            var nh = nav.gameObject.AddComponent<HorizontalLayoutGroup>();
            nh.spacing = 16f; nh.childAlignment = TextAnchor.MiddleLeft;
            nh.childControlWidth = true; nh.childControlHeight = true;
            nh.childForceExpandWidth = false; nh.childForceExpandHeight = false;
            var home = SoftUi.Button(nav, "← Главный экран", AskGoHome, SoftButtonKind.Ghost);
            SoftUi.SetInk(home, ThemeRole.SpineMuted);
            var back = SoftUi.Button(nav, "Вернуться к текущему миру", () => controller?.CancelNewWorldRequest(), SoftButtonKind.Ghost);
            SoftUi.SetInk(back, ThemeRole.SpineMuted);
            returnButton = back.gameObject;

            var head = Group(aside, 6f);
            SoftUi.Label(head, "Стол картографа", 16, ThemeRole.SpineHeading, bold: true);
            SoftUi.Label(head, "Новый мир", 40, ThemeRole.SpineText, bold: true);
            SoftUi.Label(head, "Задайте форму и размер — генератор поднимет горы, проложит реки, рассчитает климат и сезоны.",
                15, ThemeRole.SpineMuted);

            var size = Group(aside, 8f);
            SoftUi.Label(size, "Размер карты", 15, ThemeRole.SpineMuted, bold: true);
            TileRow(size, SizeNames, SizeSubs, sizeTiles, sizeTexts, i => { selectedSize = (MapSizePreset)i; RefreshChoices(); });

            var shape = Group(aside, 8f);
            SoftUi.Label(shape, "Форма суши", 15, ThemeRole.SpineMuted, bold: true);
            TileRow(shape, ShapeNames, ShapeSubs, shapeTiles, shapeTexts, i => { selectedShape = (LandShapePreset)i; RefreshChoices(); });

            var seed = Group(aside, 8f);
            SoftUi.Label(seed, "Сид — номер мира", 15, ThemeRole.SpineMuted, bold: true);
            var seedRow = SoftUi.Node("SeedRow", seed);
            var rowLayout = seedRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 8f;
            rowLayout.childControlWidth = true; rowLayout.childForceExpandWidth = false;
            rowLayout.childControlHeight = true; rowLayout.childForceExpandHeight = true;
            SoftUi.LayoutOf(seedRow.gameObject).preferredHeight = 44f;
            seedField = BuildSeedField(seedRow);
            var dice = SoftUi.Button(seedRow, "Бросить кости", () => seedField.text = RandomSeedString());
            SoftUi.SetFill(dice, ThemeRole.SpineRaised);
            SoftUi.SetInk(dice, ThemeRole.SpineText);
            SoftUi.Label(seed, "Один и тот же сид с теми же настройками всегда даёт тот же мир.", 12, ThemeRole.SpineMuted);
            // забирает остаток высоты колонки: без него плитки и строка сида растягивались (тур, 10.12.2026)
            var tail = SoftUi.Node("Tail", aside);
            SoftUi.LayoutOf(tail.gameObject).flexibleHeight = 10000f;

            // ── справа: лист-черновик и строка действий ──
            var main = SoftUi.Node("Main", root);
            main.anchorMin = Vector2.zero; main.anchorMax = Vector2.one;
            main.offsetMin = new Vector2(AsideWidth, 28f); main.offsetMax = new Vector2(-32f, -28f);

            var sheet = SoftUi.Node("Sheet", main);
            sheet.anchorMin = Vector2.zero; sheet.anchorMax = Vector2.one;
            sheet.offsetMin = new Vector2(0f, 52f + 20f); sheet.offsetMax = Vector2.zero;
            SoftUi.Plate(sheet.gameObject, ThemeRole.MapOcean, 18).raycastTarget = false;
            InsetRing(sheet, 14f, 8, 1.5f, 0.55f);
            InsetRing(sheet, 20f, 6, 1f, 0.35f);
            var caption = SoftUi.Node("Caption", sheet);
            caption.anchorMin = caption.anchorMax = new Vector2(0f, 1f); caption.pivot = new Vector2(0f, 1f);
            caption.anchoredPosition = new Vector2(40f, -36f); caption.sizeDelta = new Vector2(700f, 60f);
            var cv = caption.gameObject.AddComponent<VerticalLayoutGroup>();
            cv.spacing = 2f; cv.childControlWidth = true; cv.childControlHeight = true;
            cv.childForceExpandWidth = true; cv.childForceExpandHeight = false;
            SoftUi.Label(caption, "Карта ещё не сгенерирована", 22, ThemeRole.Txt, bold: true);
            draftLine = SoftUi.Label(caption, "", SoftMetrics.SmallSize, ThemeRole.Mut);

            var actions = SoftUi.Node("Actions", main);
            actions.anchorMin = new Vector2(0f, 0f); actions.anchorMax = new Vector2(1f, 0f); actions.pivot = new Vector2(0.5f, 0f);
            actions.sizeDelta = new Vector2(0f, 52f); actions.anchoredPosition = Vector2.zero;
            var ah = actions.gameObject.AddComponent<HorizontalLayoutGroup>();
            ah.spacing = 16f; ah.childAlignment = TextAnchor.MiddleLeft;
            ah.childControlWidth = true; ah.childControlHeight = true;
            ah.childForceExpandWidth = false; ah.childForceExpandHeight = false;
            var hint = SoftUi.Label(actions, "Высоты, биомы, климат и сезоны. Генерация займёт несколько секунд.",
                SoftMetrics.SmallSize, ThemeRole.SpineMuted);
            SoftUi.LayoutOf(hint.gameObject).flexibleWidth = 1f;
            var open = SoftUi.Button(actions, "или Открыть проект…", () => projectMenuBar?.TriggerOpenFromExternal());
            SoftUi.SetFill(open, ThemeRole.SpineRaised);
            SoftUi.SetInk(open, ThemeRole.SpineText);
            SoftUi.LayoutOf(open.gameObject).preferredHeight = 48f;
            var go = SoftUi.Button(actions, "Сгенерировать карту", OnGenerateClicked, SoftButtonKind.Primary);
            SoftUi.MakeLarge(go);
            SoftUi.LayoutOf(go.gameObject).preferredHeight = 52f;

            seedField.onValueChanged.AddListener(_ => RefreshDraftLine());
            RefreshChoices();
        }

        const float AsideWidth = 400f;

        void OnEnable()
        {
            // «Вернуться к текущему миру» — только когда мир есть (форму открыли через «Создать новый мир»).
            if (returnButton != null) returnButton.SetActive(controller != null && controller.HasWorld);
        }

        void AskGoHome()
        {
            WorldGen.Notes.Rendering.ConfirmDialog.Show(SoftUi.Font, "Выйти на главный экран?",
                "Несохранённые изменения проекта будут потеряны.", "Выйти",
                ok => { if (ok) UnityEngine.SceneManagement.SceneManager.LoadScene("Home"); }, danger: false);
        }

        void TileRow(Transform parent, string[] names, string[] subs, Image[] tiles, Text[][] texts, Action<int> pick)
        {
            var row = SoftUi.Node("Tiles", parent);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 8f;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = true; h.childForceExpandHeight = true;
            SoftUi.LayoutOf(row.gameObject).preferredHeight = 64f;
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                var tile = SoftUi.Node("Tile_" + names[i], row);
                var img = SoftUi.Plate(tile.gameObject, ThemeRole.SpineRaised, SoftMetrics.ChoiceRadius);
                var btn = tile.gameObject.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() => pick(idx));
                var v = tile.gameObject.AddComponent<VerticalLayoutGroup>();
                v.padding = new RectOffset(10, 10, 10, 10);
                v.spacing = 2f; v.childAlignment = TextAnchor.MiddleLeft;
                v.childControlWidth = true; v.childControlHeight = true;
                v.childForceExpandWidth = true; v.childForceExpandHeight = false;
                var title = SoftUi.Label(tile, names[i], 16, ThemeRole.SpineText, bold: true);
                var sub = SoftUi.Label(tile, subs[i], 12, ThemeRole.SpineMuted);
                tiles[i] = img;
                texts[i] = new[] { title, sub };
            }
        }

        void RefreshChoices()
        {
            Paint(sizeTiles, sizeTexts, (int)selectedSize);
            Paint(shapeTiles, shapeTexts, (int)selectedShape);
            RefreshDraftLine();
        }

        /// <summary>Выбранная плитка — tool-active (как выбранный инструмент на тёмном), прочие — spine-raised.</summary>
        static void Paint(Image[] tiles, Text[][] texts, int chosen)
        {
            for (int i = 0; i < tiles.Length; i++)
            {
                if (tiles[i] == null) continue;
                bool on = i == chosen;
                ThemeService.Tag(tiles[i], on ? ThemeRole.ToolActive : ThemeRole.SpineRaised);
                ThemeService.Tag(texts[i][0], on ? ThemeRole.OnToolActive : ThemeRole.SpineText);
                ThemeService.Tag(texts[i][1], on ? ThemeRole.OnToolActive : ThemeRole.SpineMuted, on ? 0.8f : 1f);
            }
        }

        /// <summary>«Сид … · форма · размер» — надзаголовок экрана прогресса (s03).</summary>
        public static string Describe(GenerationRequest r)
        {
            if (r == null) return "";
            return "Сид " + r.SeedText + " · " + ShapeNames[(int)r.Shape].ToLowerInvariant()
                 + " · " + SizeNames[(int)r.Size].ToLowerInvariant();
        }

        void RefreshDraftLine()
        {
            if (draftLine == null) return;
            string seedText = seedField != null ? seedField.text : "";
            draftLine.text = "Черновик · " + ShapeNames[(int)selectedShape].ToLowerInvariant() + " · "
                           + SizeNames[(int)selectedSize].ToLowerInvariant() + " · сид " + seedText;
        }

        InputField BuildSeedField(Transform parent)
        {
            var rt = SoftUi.Node("SeedField", parent);
            var bg = SoftUi.Plate(rt.gameObject, ThemeRole.SpineSunken, 12);
            SoftUi.LayoutOf(rt.gameObject).flexibleWidth = 1f;
            var field = rt.gameObject.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.transition = Selectable.Transition.None;
            var text = SoftUi.Label(rt, "", 20, ThemeRole.SpineText, bold: true);
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.raycastTarget = false;
            Fill(text.rectTransform);
            text.rectTransform.offsetMin = new Vector2(14f, 0f);
            text.rectTransform.offsetMax = new Vector2(-14f, 0f);
            field.textComponent = text;
            field.text = RandomSeedString();
            return field;
        }

        /// <summary>Тонкая рамка листа (двойная линия в макете), чернилами текста с прозрачностью.</summary>
        static void InsetRing(RectTransform host, float inset, int radius, float width, float alpha)
        {
            var ring = SoftUi.Layer(host, "Frame", SoftSprites.Ring(radius, width), ThemeRole.Txt);
            ring.rectTransform.offsetMin = new Vector2(inset, inset);
            ring.rectTransform.offsetMax = new Vector2(-inset, -inset);
            ThemeService.Tag(ring, ThemeRole.Txt, alpha);
        }

        static void Fill(RectTransform r)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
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
