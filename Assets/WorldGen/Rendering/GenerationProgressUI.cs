using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Shown while WorldGenerator.GenerateWorldStepped runs. Self-contained -- add to the
    /// scene, no Inspector wiring needed beyond what MapScreenController assigns at runtime.
    /// </summary>
    public class GenerationProgressUI : MonoBehaviour
    {
        public event Action OnCancelRequested;

        /// <summary>Лист справа: показ стадий создания мира (заполняет MapScreenController.RunGeneration).</summary>
        public GenerationSheetView Sheet { get; private set; }

        /// <summary>Этапы столбика — по одному на этап листа (индекс = ShowcaseStage).</summary>
        public static readonly string[] StepLabels =
        {
            "Суша", "Океаны и озёра", "Температура и влажность",
            "Биомы", "Горы", "Леса", "Отрисовка карты"
        };

        Font builtinFont;
        Text stepLineLabel;
        Text percentLabel;
        Image progressFill;
        RectTransform progressFillRect;
        readonly List<Text> checklistLabels = new List<Text>();
        readonly List<Image> checklistDots = new List<Image>();
        int currentStepIndex = -1;

        Text kickerLabel;
        readonly List<Image> checklistLinks = new List<Image>();
        readonly List<Text> checklistGlyphs = new List<Text>();
        readonly List<Text> checklistSubs = new List<Text>();

        static readonly string[] StepSubs =
        {
            "материки поднимаются из моря", "где кончается суша", "ветра, течения, дожди",
            "степи, пустыни, тундра", "хребты и вершины", "чащи и рощи", "тушь, подписи, береговая линия"
        };

        const float AsideWidth = 400f;

        void Awake()
        {
            builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
        }






        /// <summary>Тот же «стол картографа» (s03): слева тёмная колонка — надзаголовок с параметрами,
        /// «Создание мира…», этапы цепочкой (готовые — ✓, текущий — номер на tool-active), общий
        /// прогресс и «Отмена»; справа лист-черновик.</summary>
        void BuildUI()
        {
            var canvasGO = new GameObject("GenerationProgressCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            var root = canvasGO.transform;

            var bgGO = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
            bgGO.transform.SetParent(root, false);
            Fill((RectTransform)bgGO.transform);
            ThemeService.Tag(bgGO.GetComponent<Image>(), ThemeRole.Spine);

            var aside = SoftUi.Node("Aside", root);
            aside.anchorMin = new Vector2(0f, 0f); aside.anchorMax = new Vector2(0f, 1f); aside.pivot = new Vector2(0f, 0.5f);
            aside.sizeDelta = new Vector2(AsideWidth, 0f); aside.anchoredPosition = Vector2.zero;
            var av = aside.gameObject.AddComponent<VerticalLayoutGroup>();
            av.padding = new RectOffset(32, 32, 70, 28);
            av.spacing = 24f;
            av.childControlWidth = true; av.childControlHeight = true;
            av.childForceExpandWidth = true; av.childForceExpandHeight = false;

            var head = Column(aside, 6f);
            kickerLabel = SoftUi.Label(head, "", 16, ThemeRole.SpineHeading, bold: true);
            SoftUi.Label(head, "Создание мира…", 40, ThemeRole.SpineText, bold: true);
            SoftUi.Label(head, "Карта проявляется на листе по мере расчёта.", 15, ThemeRole.SpineMuted);

            var list = Column(aside, 4f);
            for (int i = 0; i < StepLabels.Length; i++) BuildStepRow(list, i);

            var spacer = SoftUi.Node("Spacer", aside);
            // огромная гибкость: остаток высоты уходит сюда, а не делится с плитками, чьи раскладки
            // тоже сообщают «гибкость 1» (тур скриншотов, 10.12.2026)
            SoftUi.LayoutOf(spacer.gameObject).flexibleHeight = 10000f;

            var barRow = SoftUi.Node("BarRow", aside);
            var bh = barRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            bh.spacing = 12f; bh.childAlignment = TextAnchor.MiddleLeft;
            bh.childControlWidth = true; bh.childControlHeight = true;
            bh.childForceExpandWidth = false; bh.childForceExpandHeight = false;
            var track = SoftUi.Node("Track", barRow);
            SoftUi.Plate(track.gameObject, ThemeRole.SpineSunken, 3).raycastTarget = false;
            var tle = SoftUi.LayoutOf(track.gameObject);
            tle.flexibleWidth = 1f; tle.preferredHeight = 6f; tle.minHeight = 6f;
            var fill = SoftUi.Node("Fill", track);
            progressFill = SoftUi.Plate(fill.gameObject, ThemeRole.ToolActive, 3);
            progressFill.raycastTarget = false;
            progressFillRect = fill;
            progressFillRect.anchorMin = Vector2.zero; progressFillRect.anchorMax = new Vector2(0f, 1f);
            progressFillRect.pivot = new Vector2(0f, 0.5f);
            progressFillRect.offsetMin = Vector2.zero; progressFillRect.offsetMax = Vector2.zero;
            percentLabel = SoftUi.Label(barRow, "0%", SoftMetrics.SmallSize, ThemeRole.SpineText, bold: true);
            percentLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            SoftUi.LayoutOf(percentLabel.gameObject).preferredWidth = 44f;
            stepLineLabel = percentLabel;   // строка «этап» ушла в цепочку; поле оставлено одно — процент

            var cancelRow = SoftUi.Node("CancelRow", aside);
            var ch = cancelRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            ch.childAlignment = TextAnchor.MiddleLeft;
            ch.childControlWidth = true; ch.childControlHeight = true;
            ch.childForceExpandWidth = false; ch.childForceExpandHeight = false;
            var cancel = SoftUi.Button(cancelRow, "Отмена", () => OnCancelRequested?.Invoke());
            SoftUi.SetFill(cancel, ThemeRole.SpineRaised);
            SoftUi.SetInk(cancel, ThemeRole.SpineText);

            // лист-черновик справа — тот же, что на форме создания
            var sheet = SoftUi.Node("Sheet", root);
            sheet.anchorMin = Vector2.zero; sheet.anchorMax = Vector2.one;
            sheet.offsetMin = new Vector2(AsideWidth, 28f); sheet.offsetMax = new Vector2(-32f, -28f);
            SoftUi.Plate(sheet.gameObject, ThemeRole.MapOcean, 18).raycastTarget = false;
            InsetRing(sheet, 14f, 8, 1.5f, 0.55f);
            InsetRing(sheet, 20f, 6, 1f, 0.35f);
            Sheet = new GenerationSheetView(sheet);   // живая картинка стадий создания мира

            SetStep(StepLabels[0], 0f);
        }

        void BuildStepRow(Transform parent, int i)
        {
            var row = SoftUi.Node("Step_" + StepLabels[i], parent);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 14f; h.childAlignment = TextAnchor.UpperLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            SoftUi.LayoutOf(row.gameObject).minHeight = 62f;

            var dot = SoftUi.Node("Dot", row);
            var dotImg = SoftUi.Plate(dot.gameObject, ThemeRole.SpineRaised, 14);
            dotImg.raycastTarget = false;
            var dle = SoftUi.LayoutOf(dot.gameObject);
            dle.preferredWidth = dle.minWidth = 28f; dle.preferredHeight = dle.minHeight = 28f;
            var glyph = SoftUi.Label(dot, (i + 1).ToString(), SoftMetrics.SmallSize, ThemeRole.SpineText, bold: true,
                                     anchor: TextAnchor.MiddleCenter);
            Fill(glyph.rectTransform);
            SoftUi.LayoutOf(glyph.gameObject).ignoreLayout = true;

            if (i < StepLabels.Length - 1)
            {
                var link = SoftUi.Node("Link", dot);
                SoftUi.LayoutOf(link.gameObject).ignoreLayout = true;
                link.anchorMin = link.anchorMax = new Vector2(0.5f, 0f); link.pivot = new Vector2(0.5f, 1f);
                link.sizeDelta = new Vector2(2f, 30f); link.anchoredPosition = new Vector2(0f, -4f);
                var linkImg = link.gameObject.AddComponent<Image>();
                linkImg.raycastTarget = false;
                ThemeService.Tag(linkImg, ThemeRole.SpineRaised);
                checklistLinks.Add(linkImg);
            }
            else checklistLinks.Add(null);

            var text = Column(row, 2f);
            SoftUi.LayoutOf(text.gameObject).flexibleWidth = 1f;
            var title = SoftUi.Label(text, StepLabels[i], 17, ThemeRole.SpineText, bold: true);
            var sub = SoftUi.Label(text, StepSubs[i], SoftMetrics.SmallSize, ThemeRole.SpineMuted);

            checklistDots.Add(dotImg);
            checklistGlyphs.Add(glyph);
            checklistLabels.Add(title);
            checklistSubs.Add(sub);
        }

        /// <summary>Надзаголовок экрана: «Сид … · форма · размер». Зовёт MapScreenController перед запуском.</summary>
        public void SetContext(string kicker)
        {
            if (kickerLabel != null) kickerLabel.text = kicker ?? "";
        }

        public void SetStep(string label, float fraction)
        {
            if (percentLabel != null) percentLabel.text = $"{Mathf.RoundToInt(fraction * 100f)}%";
            if (progressFillRect != null) progressFillRect.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);

            int stepIndex = Array.IndexOf(StepLabels, label);
            if (label == "Готово") stepIndex = StepLabels.Length;   // всё сделано — все ✓
            if (stepIndex < 0) return;
            currentStepIndex = stepIndex;

            for (int i = 0; i < checklistLabels.Count; i++)
            {
                bool done = i < currentStepIndex, now = i == currentStepIndex;
                ThemeService.Tag(checklistDots[i], now ? ThemeRole.ToolActive : done ? ThemeRole.SpineRaised : ThemeRole.Spine);
                checklistGlyphs[i].text = done ? "✓" : (i + 1).ToString();
                ThemeService.Tag(checklistGlyphs[i], now ? ThemeRole.OnToolActive : done ? ThemeRole.SpineText : ThemeRole.SpineMuted);
                checklistLabels[i].fontSize = now ? 19 : 17;
                ThemeService.Tag(checklistLabels[i], ThemeRole.SpineText, done || now ? 1f : 0.6f);
                ThemeService.Tag(checklistSubs[i], ThemeRole.SpineMuted, done || now ? 1f : 0.6f);
                if (checklistLinks[i] != null)
                    ThemeService.Tag(checklistLinks[i], done ? ThemeRole.SpineHeading : ThemeRole.SpineRaised);
            }
        }

        static RectTransform Column(Transform parent, float spacing)
        {
            var rt = SoftUi.Node("Column", parent);
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            return rt;
        }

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
    }
}
