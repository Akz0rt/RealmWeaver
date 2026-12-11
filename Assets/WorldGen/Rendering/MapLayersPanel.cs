using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Докер видимости слоёв — постоянная панель 240 px у правого края карты (раскладка 3a,
    /// design_handoff_map_toolbar). До 23 августа 2026 была выпадашкой по кнопке «Слои», а ещё
    /// раньше — содержимым вкладки «Карта».
    ///
    /// Докер держит ТОЛЬКО слои — одни галки видимости. Списки и правка сюда не кладутся:
    /// списки живут во всплывашках из полосы опций, а правка названий областей уехала в
    /// инструмент «Подпись» (её включает сам выбор инструмента, отдельной галки нет).
    ///
    /// НАЗВАНИЙ в этом списке нет и не будет (решение ДМ 23 августа 2026): раз подпись
    /// поставлена, она видна всегда. Гасить её незачем — а дальше подписи и вовсе перестанут
    /// быть отдельным слоем и станут свойством объекта, биома или участка рельефа, которое
    /// задаётся в настройках самого объекта.
    ///
    /// Слоёв «Вода», «Реки» и «Сетка клеток», нарисованных в макете, в движке не существует —
    /// пустых галок здесь нет намеренно.
    /// </summary>
    public class MapLayersPanel : MonoBehaviour, IMapChromeResponsive
    {
        public WorldMapRenderer mapRenderer;

        Font builtinFont;
        GameObject panelGO;
        GameObject spineGO;
        RectTransform panelRect;
        /// <summary>Свёрнута правилом ширины (MapChromeLayout, узкая вкладка).</summary>
        bool collapsed;
        /// <summary>Свёрнута самим ДМ кнопкой «›» (макет m15).</summary>
        bool userCollapsed;
        /// <summary>На узкой вкладке раскрыта нажатием язычка — поверх карты, до следующего «›».</summary>
        bool openFromSpine;
        readonly List<(Toggle toggle, bool defaultOn)> toggles = new List<(Toggle, bool)>();

        void Awake()
        {
            builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
        }

        /// <summary>Карточка «Слои» (макеты m14/m15): плавает справа сверху с отступом FloatInset,
        /// surface со скруглением 14 и тенью, высота — по содержимому. Свёрнутая — язычок «С» 28 × 120.</summary>
        void BuildUI()
        {
            var canvasGO = new GameObject("MapLayersCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = MapChromeMetrics.SortDocker;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            var canvasTransform = canvasGO.transform;

            panelRect = SoftUi.Node("LayersPanel", canvasTransform);
            panelGO = panelRect.gameObject;
            panelRect.anchorMin = panelRect.anchorMax = new Vector2(1f, 1f);
            panelRect.pivot = new Vector2(1f, 1f);
            panelRect.anchoredPosition = new Vector2(-MapChromeMetrics.FloatInset, -MapChromeMetrics.FloatInset);
            panelRect.sizeDelta = new Vector2(MapChromeMetrics.DockerWidth, 0f);
            Float(panelRect, ThemeRole.Panel);

            var layout = panelGO.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(14, 14, 12, 12);
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            panelGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var t = panelGO.transform;
            BuildHeaderRow(t);

            AddLayerToggleRow(t, "Рельеф",          true, on => mapRenderer?.SetShowReliefLayer(on));
            AddLayerToggleRow(t, "Биомы",           true, on => mapRenderer?.SetShowBiomeLayer(on));
            AddLayerToggleRow(t, "Береговая линия", false, on => mapRenderer?.SetShowCoastlineLayer(on));
            AddLayerToggleRow(t, "Горы", mapRenderer == null || mapRenderer.MountainLayer == null
                                         || mapRenderer.MountainLayer.visible,
                on => mapRenderer?.SetShowMountains(on));
            AddLayerToggleRow(t, "Лес", mapRenderer == null || mapRenderer.ForestLayer == null
                                        || mapRenderer.ForestLayer.visible,
                on => mapRenderer?.SetShowForest(on));

            BuildSpine(canvasTransform);
            Apply();
        }

        /// <summary>Тень и заливка плавающей плашки; заливка ловит луч — клик по карточке не рисует
        /// на карте под ней.</summary>
        static void Float(RectTransform rt, ThemeRole fill)
        {
            const int blur = 18;
            var shadow = SoftUi.Layer(rt, "Shadow", SoftSprites.Shadow(MapChromeMetrics.DockerRadius, blur), ThemeRole.ShadowFloat);
            shadow.rectTransform.offsetMin = new Vector2(-blur, -blur - 6f);
            shadow.rectTransform.offsetMax = new Vector2(blur, blur - 6f);
            SoftUi.Layer(rt, "Fill", SoftSprites.Rounded(MapChromeMetrics.DockerRadius), fill).raycastTarget = true;
        }

        void BuildSpine(Transform canvasTransform)
        {
            var rect = SoftUi.Node("LayersSpine", canvasTransform);
            spineGO = rect.gameObject;
            rect.anchorMin = rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-MapChromeMetrics.FloatInset, -MapChromeMetrics.FloatInset);
            rect.sizeDelta = new Vector2(MapChromeMetrics.DockerSpineWidth, MapChromeMetrics.DockerSpineHeight);
            const int blur = 18;
            var shadow = SoftUi.Layer(rect, "Shadow", SoftSprites.Shadow(SoftMetrics.ControlRadius, blur), ThemeRole.ShadowFloat);
            shadow.rectTransform.offsetMin = new Vector2(-blur, -blur - 6f);
            shadow.rectTransform.offsetMax = new Vector2(blur, blur - 6f);
            var bg = SoftUi.Plate(spineGO, ThemeRole.Panel, SoftMetrics.ControlRadius);
            var btn = spineGO.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(Expand);
            var label = SoftUi.Label(rect, "С", 16, ThemeRole.Txt, bold: true, anchor: TextAnchor.MiddleCenter);
            label.raycastTarget = false;
            SoftUi.Stretch(label.rectTransform);
            SoftUi.Hint(rect, "Слои", "Показать карточку слоёв карты");
        }

        public void ApplyChrome(ChromeLayout layout)
        {
            if (collapsed == layout.DockerCollapsed) return;
            collapsed = layout.DockerCollapsed;
            if (!collapsed) openFromSpine = false;   // расширение вкладки забывает «раскрыта ли поверх»
            Apply();
        }

        bool CardShown => collapsed ? openFromSpine : !userCollapsed;

        void Apply()
        {
            if (panelGO != null) panelGO.SetActive(CardShown);
            if (spineGO != null) spineGO.SetActive(!CardShown);
        }

        void Expand()
        {
            if (collapsed) openFromSpine = true;
            else userCollapsed = false;
            Apply();
        }

        void Collapse()
        {
            if (collapsed) openFromSpine = false;
            else userCollapsed = true;
            Apply();
        }

        void BuildHeaderRow(Transform parent)
        {
            var row = SoftUi.Node("Header", parent);
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 24f;
            var hl = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = 10f;
            hl.childControlWidth = true;
            hl.childForceExpandWidth = false;
            hl.childControlHeight = true;
            hl.childForceExpandHeight = true;
            hl.childAlignment = TextAnchor.MiddleLeft;

            var title = SoftUi.Label(row, "Слои", 16, ThemeRole.Txt, bold: true);
            SoftUi.LayoutOf(title.gameObject).flexibleWidth = 1f;

            var reset = SoftUi.Label(row, "Сбросить", SoftMetrics.SmallSize, ThemeRole.Accent, anchor: TextAnchor.MiddleRight);
            reset.raycastTarget = true;
            var resetBtn = reset.gameObject.AddComponent<Button>();
            resetBtn.targetGraphic = reset;
            resetBtn.transition = Selectable.Transition.None;
            resetBtn.onClick.AddListener(ResetLayers);
            SoftUi.Hint(reset.rectTransform, "Сбросить", "Вернуть видимость слоёв как при открытии карты");

            var fold = SoftUi.Label(row, "›", 18, ThemeRole.Mut, anchor: TextAnchor.MiddleCenter);
            fold.raycastTarget = true;
            SoftUi.LayoutOf(fold.gameObject).preferredWidth = 16f;
            var foldBtn = fold.gameObject.AddComponent<Button>();
            foldBtn.targetGraphic = fold;
            foldBtn.transition = Selectable.Transition.None;
            foldBtn.onClick.AddListener(Collapse);
            SoftUi.Hint(fold.rectTransform, "Свернуть", "Убрать карточку в язычок «С» у края карты");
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
        Toggle AddLayerToggleRow(Transform parent, string label, bool defaultOn, System.Action<bool> onChanged,
                                 bool countAsLayer = true)
        {
            var toggle = SoftUi.Check(parent, label, defaultOn, on => onChanged?.Invoke(on));
            if (countAsLayer) toggles.Add((toggle, defaultOn));
            onChanged?.Invoke(defaultOn);   // слой на старте — как галка
            return toggle;
        }
    }
}
