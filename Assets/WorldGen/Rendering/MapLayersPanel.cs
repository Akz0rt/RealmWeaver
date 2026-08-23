using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Rendering.RegionLabels;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Докер видимости слоёв — постоянная панель 240 px у правого края карты (раскладка 3a,
    /// design_handoff_map_toolbar). До 23 августа 2026 была выпадашкой по кнопке «Слои», а ещё
    /// раньше — содержимым вкладки «Карта».
    ///
    /// Докер держит ТОЛЬКО слои: списки инструментов в него не кладутся, они живут во всплывашках
    /// из полосы опций. Исключение на время — правка названий областей внизу под чертой: она
    /// уедет в отдельный инструмент «Подпись» (чекпоинт B арки), а выкинуть её раньше нельзя,
    /// потому что инструмента ещё нет, а функция живая.
    ///
    /// Слоёв «Вода», «Реки» и «Сетка клеток», нарисованных в макете, в движке не существует —
    /// пустых галок здесь нет намеренно.
    /// </summary>
    public class MapLayersPanel : MonoBehaviour
    {
        public WorldMapRenderer mapRenderer;
        public RegionLabelOverlay regionLabelOverlay;
        public RegionLabelManager regionLabelManager;

        Font builtinFont;
        /// <summary>Галки слоёв и то, какими они были по умолчанию. Значение помним, потому что
        /// «Сбросить» возвращает ИМЕННО его: «Береговая линия» по умолчанию выключена, и сброс,
        /// включающий всё подряд, зажигал бы слой, которого в свежем мире не бывает.</summary>
        readonly List<(Toggle toggle, bool defaultOn)> toggles = new List<(Toggle, bool)>();

        GameObject labelColorRow;   // "Цвет названий" swatches; shown only when edit mode is on
        static readonly Color[] LabelColorSwatches =
        {
            new Color(0.97f, 0.96f, 0.92f), // near-white
            new Color(0.92f, 0.84f, 0.58f), // warm gold
            new Color(0.85f, 0.80f, 0.68f), // parchment
            new Color(0.78f, 0.87f, 0.96f), // pale blue
            new Color(0.66f, 0.20f, 0.16f), // deep red
            new Color(0.10f, 0.11f, 0.13f), // dark ink
        };

        void Awake()
        {
            builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
        }

        void BuildUI()
        {
            var canvasGO = new GameObject("MapLayersCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // НИЖЕ панелей опций (SortOptions): всплывашка из полосы опций обязана лечь поверх
            // докера — они пересекаются в правом верхнем углу. Пока слои были выпадашкой, порядок
            // был обратный: выпадашка должна была накрывать настройки инструмента.
            canvas.sortingOrder = MapChromeMetrics.SortDocker;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            var canvasTransform = canvasGO.transform;

            var panelGO = new GameObject("LayersPanel");
            panelGO.transform.SetParent(canvasTransform, false);
            var panelImg = panelGO.AddComponent<Image>();
            ThemeService.Tag(panelImg, ThemeRole.Panel);
            MapOptionBarWidgets.Edge(panelGO, RectTransform.Edge.Left);
            var panelRect = panelGO.GetComponent<RectTransform>();
            // Докер прижат к ПРАВОМУ краю и растянут по высоте между полосой опций и строкой
            // состояния. Прежняя привязка была к левому верхнему углу и высота по содержимому:
            // выпадашке она годилась, панели — нет, у неё есть низ.
            //
            // Отступов от меню-бара здесь нет и не должно быть: оболочка вписывает эту канву в
            // ContentArea вкладки (PaneChromeFrame из MapSurfaceHost), а он уже ниже меню-бара
            // дважды — WorkspaceBuilder отступает на MenuBarInset до всяких вкладок, и сам
            // ContentArea лежит под полосой вкладок. Прежний терм считал эти 40 px второй раз.
            panelRect.anchorMin = new Vector2(1f, 0f);
            panelRect.anchorMax = new Vector2(1f, 1f);
            panelRect.pivot = new Vector2(1f, 1f);
            panelRect.anchoredPosition = new Vector2(0f, -MapChromeMetrics.OptionBarHeight);
            panelRect.sizeDelta = new Vector2(MapChromeMetrics.DockerWidth,
                -(MapChromeMetrics.OptionBarHeight + MapChromeMetrics.StatusBarHeight));

            var layout = panelGO.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.spacing = 0f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            // ContentSizeFitter'а по высоте здесь НЕТ: докер держит свою высоту сам, а подгонка
            // под содержимое схлопнула бы его до высоты списка.
            // Тени нет — см. MapToolStrip: ДМ убрал размытую кайму у всех панелей карты.

            var t = panelGO.transform;
            BuildHeaderRow(t);

            // Слои — только настоящие слои движка. «Воды», «Рек» и «Сетки клеток» из макета в
            // движке нет, и выдумывать под них пустые галки нельзя: галка, которая ничего не
            // переключает, врёт громче, чем её отсутствие.
            AddLayerToggleRow(t, "Рельеф",          true, on => mapRenderer?.SetShowReliefLayer(on));
            AddLayerToggleRow(t, "Биомы",           true, on => mapRenderer?.SetShowBiomeLayer(on));
            AddLayerToggleRow(t, "Береговая линия", false, on => mapRenderer?.SetShowCoastlineLayer(on));
            // Прячет только РИСУНОК гор: рельеф под ним остаётся горным (в режиме «Рельеф» полоса
            // видна). Значение по умолчанию берём у самого слоя, а не константой — иначе строка
            // соврала бы про снятую в инспекторе галку.
            AddLayerToggleRow(t, "Горы", mapRenderer == null || mapRenderer.MountainLayer == null
                                         || mapRenderer.MountainLayer.visible,
                on => mapRenderer?.SetShowMountains(on));
            AddLayerToggleRow(t, "Названия",        true, on => regionLabelOverlay?.SetVisible(on));

            BuildLabelSection(t);
        }

        /// <summary>Правка названий областей. ВРЕМЕННО живёт внизу докера под чертой: по решению
        /// ДМ она уезжает в отдельный инструмент «Подпись» (чекпоинт B арки 3a), а докер обязан
        /// держать только галки видимости. Выкинуть её раньше, чем появится инструмент, значит
        /// на время лишить ДМ живой функции.</summary>
        void BuildLabelSection(Transform parent)
        {
            var lineGO = new GameObject("LabelSectionLine");
            lineGO.transform.SetParent(parent, false);
            var lineImg = lineGO.AddComponent<Image>();
            lineImg.raycastTarget = false;
            ThemeService.Tag(lineImg, ThemeRole.Border);
            var lineLE = lineGO.AddComponent<LayoutElement>();
            lineLE.preferredHeight = MapChromeMetrics.BorderPx;
            lineLE.minHeight = MapChromeMetrics.BorderPx;

            var groupGO = new GameObject("LabelSection");
            groupGO.transform.SetParent(parent, false);
            var vlg = groupGO.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 8);
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;
            groupGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var gt = groupGO.transform;

            AddLayerToggleRow(gt, "Редактировать названия", false, on =>
            {
                regionLabelOverlay?.SetEditMode(on);
                if (labelColorRow != null) labelColorRow.SetActive(on);   // цвета видны только в правке
            }, countAsLayer: false);
            AddSliderRow(gt, "Плотность названий", 0f, 1f,
                mapRenderer != null ? mapRenderer.labelDensity : 0.4f,
                v => { if (mapRenderer != null) mapRenderer.labelDensity = v; });
            AddActionButtonRow(gt, "Пересоздать названия", () => regionLabelManager?.RerollNames(),
                "+ Название", () => regionLabelOverlay?.ToggleAddMode());
            AddColorSwatchRow(gt);   // "Цвет названий" — hidden until edit mode is on
        }

        /// <summary>Заголовок докера: полоса 26 px фоном Panel2 с линией снизу, «СЛОИ» цветом
        /// Accent капсом. Разрядки, что стоит в макете, движок не умеет — набираем без неё.
        /// Ссылка «Сбросить» оставлена справа: макет её не рисует, но она рабочая, а убирать
        /// живую функцию без просьбы ДМ незачем.</summary>
        void BuildHeaderRow(Transform parent)
        {
            var rowGO = new GameObject("Header");
            rowGO.transform.SetParent(parent, false);
            var bg = rowGO.AddComponent<Image>();
            ThemeService.Tag(bg, ThemeRole.Panel2);
            MapOptionBarWidgets.Edge(rowGO, RectTransform.Edge.Bottom);
            var le = rowGO.AddComponent<LayoutElement>();
            le.preferredHeight = MapChromeMetrics.DockerHeaderHeight;
            le.minHeight = MapChromeMetrics.DockerHeaderHeight;

            var hl = rowGO.AddComponent<HorizontalLayoutGroup>();
            hl.padding = new RectOffset(10, 10, 0, 0);
            hl.childControlWidth = true;
            hl.childForceExpandWidth = false;
            hl.childControlHeight = true;
            hl.childForceExpandHeight = true;
            hl.childAlignment = TextAnchor.MiddleLeft;

            var titleGO = new GameObject("Title");
            titleGO.transform.SetParent(rowGO.transform, false);
            var title = titleGO.AddComponent<Text>();
            title.text = "СЛОИ";
            title.font = builtinFont;
            title.fontSize = 11;
            title.alignment = TextAnchor.MiddleLeft;
            ThemeService.Tag(title, ThemeRole.Accent);
            titleGO.AddComponent<LayoutElement>().flexibleWidth = 1f;

            var resetGO = new GameObject("Reset");
            resetGO.transform.SetParent(rowGO.transform, false);
            var reset = resetGO.AddComponent<Text>();
            reset.text = "Сбросить";
            reset.font = builtinFont;
            reset.fontSize = 11;
            reset.alignment = TextAnchor.MiddleRight;
            ThemeService.Tag(reset, ThemeRole.Mut);
            resetGO.AddComponent<LayoutElement>().preferredWidth = 64f;
            var resetBtn = resetGO.AddComponent<Button>();
            resetBtn.targetGraphic = reset;
            resetBtn.transition = Selectable.Transition.None;
            resetBtn.onClick.AddListener(ResetLayers);
        }

        void ResetLayers()
        {
            // Присвоение поднимает onValueChanged — тот и покажет/спрячет слой, и перекрасит строку.
            foreach (var (toggle, defaultOn) in toggles)
                toggle.isOn = defaultOn;
        }

        /// <param name="countAsLayer">Считать ли строку слоем. «Сбросить» включает все слои разом,
        /// и правка названий в этот набор не входит: сброс видимости не должен молча включать
        /// режим редактирования.</param>
        void AddLayerToggleRow(Transform parent, string label, bool defaultOn, System.Action<bool> onChanged,
                               bool countAsLayer = true)
        {
            var rowGO = new GameObject($"{label}LayerRow");
            rowGO.transform.SetParent(parent, false);
            rowGO.AddComponent<LayoutElement>().preferredHeight = 24f;
            var hLayout = rowGO.AddComponent<HorizontalLayoutGroup>();
            hLayout.padding = new RectOffset(10, 10, 0, 0);
            hLayout.spacing = 10f;
            hLayout.childControlWidth = true;
            hLayout.childForceExpandWidth = false;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandHeight = false;
            hLayout.childAlignment = TextAnchor.MiddleLeft;

            var toggle = AddCheckbox(rowGO.transform, defaultOn);
            if (countAsLayer) toggles.Add((toggle, defaultOn));
            var text = AddLabel(rowGO.transform, label);

            void ApplyRow(bool on)
            {
                onChanged?.Invoke(on);
                // Выключенный слой — приглушённый текст строки. Прежней подкраски строки целиком
                // (AccentSoft на включённой) больше нет: в макете включённость показывает только
                // галка, а полоса заливки в списке из шести строк читалась как выделение.
                ThemeService.Tag(text, on ? ThemeRole.Txt : ThemeRole.Mut);
            }
            toggle.onValueChanged.AddListener(v => ApplyRow(v));
            ApplyRow(defaultOn);
        }

        /// <summary>Two small text-buttons side by side (mirrors the "Сбросить" link-button in
        /// BuildHeaderRow: a Text component doubling as its own Button.targetGraphic).</summary>
        void AddActionButtonRow(Transform parent, string label1, System.Action onClick1, string label2, System.Action onClick2)
        {
            var rowGO = new GameObject("RegionLabelActionsRow");
            rowGO.transform.SetParent(parent, false);
            rowGO.AddComponent<LayoutElement>().preferredHeight = 22f;
            var hLayout = rowGO.AddComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 6f;
            hLayout.childControlWidth = true;
            hLayout.childForceExpandWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandHeight = true;
            hLayout.childAlignment = TextAnchor.MiddleCenter;

            AddActionButton(rowGO.transform, label1, onClick1);
            AddActionButton(rowGO.transform, label2, onClick2);
        }

        void AddActionButton(Transform parent, string label, System.Action onClick)
        {
            var go = new GameObject($"Btn_{label}");
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<Text>();
            text.text = label;
            text.font = builtinFont;
            text.fontSize = 10;
            text.alignment = TextAnchor.MiddleCenter;
            ThemeService.Tag(text, ThemeRole.Accent);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = text;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => onClick?.Invoke());
        }

        /// <summary>"Цвет названий" label + a strip of color-swatch buttons; each sets the shared label
        /// text color via RegionLabelOverlay.SetLabelColor. Built hidden; shown only in edit mode.</summary>
        void AddColorSwatchRow(Transform parent)
        {
            var groupGO = new GameObject("LabelColorGroup");
            groupGO.transform.SetParent(parent, false);
            var gvlg = groupGO.AddComponent<VerticalLayoutGroup>();
            gvlg.spacing = 3f;
            gvlg.childControlWidth = true;  gvlg.childForceExpandWidth = true;
            gvlg.childControlHeight = true; gvlg.childForceExpandHeight = false;
            groupGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var labelGO = new GameObject("Label");
            labelGO.transform.SetParent(groupGO.transform, false);
            var labelText = labelGO.AddComponent<Text>();
            labelText.text = "Цвет названий";
            labelText.font = builtinFont;
            labelText.fontSize = 12;
            ThemeService.Tag(labelText, ThemeRole.Txt);
            labelText.alignment = TextAnchor.MiddleLeft;
            labelGO.AddComponent<LayoutElement>().preferredHeight = 16f;

            var swGO = new GameObject("Swatches");
            swGO.transform.SetParent(groupGO.transform, false);
            swGO.AddComponent<LayoutElement>().preferredHeight = 22f;
            var h = swGO.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 4f;
            h.childControlWidth = true;  h.childForceExpandWidth = true;
            h.childControlHeight = true; h.childForceExpandHeight = true;
            foreach (var col in LabelColorSwatches) AddColorSwatch(swGO.transform, col);

            labelColorRow = groupGO;
            labelColorRow.SetActive(false);   // shown only when "Редактировать названия" is on
        }

        void AddColorSwatch(Transform parent, Color color)
        {
            var go = new GameObject("Swatch");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = color;
            AddBorder(go, ThemeRole.Border);   // border so light swatches read against the panel
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;   // keep the true swatch color (no hover tint)
            btn.onClick.AddListener(() => regionLabelOverlay?.SetLabelColor(color));
        }

        // ── Widget helpers ──

        /// <summary>Labeled 0..1 slider row (label + %-value above, slider below), mirroring
        /// EditorBrushPanel's BuildLabeledSlider/BuildSlider (same Slider/fill/handle setup + theming).</summary>
        void AddSliderRow(Transform parent, string label, float min, float max, float def, System.Action<float> onChanged)
        {
            var groupGO = new GameObject($"{label}Group");
            groupGO.transform.SetParent(parent, false);
            var gvlg = groupGO.AddComponent<VerticalLayoutGroup>();
            gvlg.spacing = 3f;
            gvlg.childControlWidth = true;
            gvlg.childForceExpandWidth = true;
            gvlg.childControlHeight = true;
            gvlg.childForceExpandHeight = false;
            groupGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var headGO = new GameObject($"{label}Head");
            headGO.transform.SetParent(groupGO.transform, false);
            headGO.AddComponent<LayoutElement>().preferredHeight = 16f;

            var labelGO = new GameObject("Label");
            labelGO.transform.SetParent(headGO.transform, false);
            var labelText = labelGO.AddComponent<Text>();
            labelText.text = label;
            labelText.font = builtinFont;
            labelText.fontSize = 12;
            ThemeService.Tag(labelText, ThemeRole.Txt);
            labelText.alignment = TextAnchor.MiddleLeft;
            var labelRect = labelGO.GetComponent<RectTransform>();
            labelRect.anchorMin = new Vector2(0f, 0f);
            labelRect.anchorMax = new Vector2(0.6f, 1f);
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;

            var valGO = new GameObject("Value");
            valGO.transform.SetParent(headGO.transform, false);
            var valueLabel = valGO.AddComponent<Text>();
            valueLabel.font = builtinFont;
            valueLabel.fontSize = 11;
            ThemeService.Tag(valueLabel, ThemeRole.Accent);
            valueLabel.alignment = TextAnchor.MiddleRight;
            var valRect = valGO.GetComponent<RectTransform>();
            valRect.anchorMin = new Vector2(0.4f, 0f);
            valRect.anchorMax = new Vector2(1f, 1f);
            valRect.offsetMin = Vector2.zero;
            valRect.offsetMax = Vector2.zero;

            var sliderGO = new GameObject($"{label}Slider");
            sliderGO.transform.SetParent(groupGO.transform, false);
            var slider = BuildSlider(sliderGO, def, min, max);
            sliderGO.AddComponent<LayoutElement>().preferredHeight = 14f;

            void Refresh(float v) => valueLabel.text = $"{Mathf.RoundToInt(v * 100f)}%";
            Refresh(def);
            slider.onValueChanged.AddListener(v => { Refresh(v); onChanged?.Invoke(v); });
        }

        /// <summary>Ported from EditorBrushPanel.BuildSlider: standard Background/Fill/HandleArea/Handle
        /// slider construction with the same theming so it matches the rest of the app.</summary>
        Slider BuildSlider(GameObject sliderGO, float defaultValue, float min, float max)
        {
            var slider = sliderGO.AddComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = defaultValue;

            var bg = new GameObject("Bg");
            bg.transform.SetParent(sliderGO.transform, false);
            var bgImg = bg.AddComponent<Image>();
            ThemeService.Tag(bgImg, ThemeRole.Elev);
            var bgRect = bg.GetComponent<RectTransform>();
            bgRect.anchorMin = new Vector2(0f, 0.25f);
            bgRect.anchorMax = new Vector2(1f, 0.75f);
            bgRect.sizeDelta = Vector2.zero;

            var fill = new GameObject("Fill");
            fill.transform.SetParent(sliderGO.transform, false);
            var fillImg = fill.AddComponent<Image>();
            ThemeService.Tag(fillImg, ThemeRole.Accent);
            var fillRect = fill.GetComponent<RectTransform>();
            fillRect.anchorMin = new Vector2(0f, 0.2f);
            fillRect.anchorMax = new Vector2(0f, 0.8f);
            fillRect.sizeDelta = Vector2.zero;
            slider.fillRect = fillRect;

            var handleArea = new GameObject("HandleArea");
            handleArea.transform.SetParent(sliderGO.transform, false);
            var haRect = handleArea.AddComponent<RectTransform>();
            haRect.anchorMin = Vector2.zero;
            haRect.anchorMax = Vector2.one;
            haRect.sizeDelta = Vector2.zero;

            var handle = new GameObject("Handle");
            handle.transform.SetParent(handleArea.transform, false);
            var handleImg = handle.AddComponent<Image>();
            ThemeService.Tag(handleImg, ThemeRole.Accent);
            var handleRect = handle.GetComponent<RectTransform>();
            handleRect.sizeDelta = new Vector2(12f, 18f);
            slider.handleRect = handleRect;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            return slider;
        }

        Text AddLabel(Transform parent, string text)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            var label = go.AddComponent<Text>();
            label.text = text;
            label.font = builtinFont;
            label.fontSize = 12;
            ThemeService.Tag(label, ThemeRole.Txt);
            label.alignment = TextAnchor.MiddleLeft;
            var le = go.AddComponent<LayoutElement>();
            le.flexibleWidth = 1f;      // fill the remaining row width
            le.preferredHeight = 20f;
            return label;
        }

        Toggle AddCheckbox(Transform parent, bool defaultOn)
        {
            var go = new GameObject("Checkbox");
            go.transform.SetParent(parent, false);
            var toggle = go.AddComponent<Toggle>();
            var bg = go.AddComponent<Image>();
            // Выключенная галка в макете ПРОЗРАЧНАЯ, с одной обводкой: заливка Elev делала её
            // похожей на маленькую кнопку.
            ThemeService.Tag(bg, ThemeRole.Panel);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Top);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Bottom);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Left);
            MapOptionBarWidgets.Edge(go, RectTransform.Edge.Right);
            toggle.targetGraphic = bg;
            toggle.isOn = defaultOn;
            var le = go.AddComponent<LayoutElement>();
            // 10 × 10 из макета. Квадрат маленький, поэтому «включено» — заливка ЦЕЛИКОМ, а не
            // точка внутри: на десяти пикселях внутренняя метка сливается с обводкой.
            le.preferredWidth = 10f;
            le.preferredHeight = 10f;

            var checkGO = new GameObject("Check");
            checkGO.transform.SetParent(go.transform, false);
            var checkImg = checkGO.AddComponent<Image>();
            ThemeService.Tag(checkImg, ThemeRole.Accent);
            var checkRect = checkGO.GetComponent<RectTransform>();
            checkRect.anchorMin = Vector2.zero;
            checkRect.anchorMax = Vector2.one;
            checkRect.sizeDelta = Vector2.zero;
            toggle.graphic = checkImg;
            return toggle;
        }

        void AddBorder(GameObject go, ThemeRole role)
        {
            var outline = go.AddComponent<Outline>();
            outline.effectColor = ThemeService.Get(role);
            outline.effectDistance = new Vector2(1f, -1f);
        }
    }
}
