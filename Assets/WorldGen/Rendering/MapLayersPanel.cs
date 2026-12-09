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
        Image spineButtonBg;
        Text spineButtonTxt;
        RectTransform panelRect;
        bool collapsed;
        bool openFromSpine;
        /// <summary>Галки слоёв и то, какими они были по умолчанию. Значение помним, потому что
        /// «Сбросить» возвращает ИМЕННО его: «Береговая линия» по умолчанию выключена, и сброс,
        /// включающий всё подряд, зажигал бы слой, которого в свежем мире не бывает.</summary>
        readonly List<(Toggle toggle, bool defaultOn)> toggles = new List<(Toggle, bool)>();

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

            panelGO = new GameObject("LayersPanel");
            panelGO.transform.SetParent(canvasTransform, false);
            var panelImg = panelGO.AddComponent<Image>();
            ThemeService.Tag(panelImg, ThemeRole.Panel);
            MapOptionBarWidgets.Edge(panelGO, RectTransform.Edge.Left);
            panelRect = panelGO.GetComponent<RectTransform>();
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

            BuildSpine(canvasTransform);
            // ИМЕННО collapsed, а не false: правило сужения могло прийти РАНЬШЕ, чем панель
            // построилась (полоса рассылает его из своего Update, а наш Awake ждёт, пока объект
            // включат). Поставь мы здесь false — на узкой вкладке докер развернулся бы обратно
            // и остался бы таким до первого движения края.
            SetCollapsed(collapsed);
        }

        /// <summary>Корешок свёрнутого докера: полоска 28 px у правого края с одной кнопкой.
        /// Появляется, когда вкладку сузили до 800 px и уже, — панель в 240 px там съедала бы
        /// треть карты. Раскрытая по корешку панель ложится ПОВЕРХ карты, а не раздвигает её.</summary>
        void BuildSpine(Transform canvasTransform)
        {
            spineGO = new GameObject("LayersSpine");
            spineGO.transform.SetParent(canvasTransform, false);
            var bg = spineGO.AddComponent<Image>();
            ThemeService.Tag(bg, ThemeRole.Panel);
            MapOptionBarWidgets.Edge(spineGO, RectTransform.Edge.Left);

            var rect = spineGO.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(0f, -MapChromeMetrics.OptionBarHeight);
            rect.sizeDelta = new Vector2(MapChromeMetrics.DockerSpineWidth,
                -(MapChromeMetrics.OptionBarHeight + MapChromeMetrics.StatusBarHeight));

            var buttonGO = new GameObject("SpineButton");
            buttonGO.transform.SetParent(spineGO.transform, false);
            spineButtonBg = buttonGO.AddComponent<Image>();
            var btn = buttonGO.AddComponent<Button>();
            btn.targetGraphic = spineButtonBg;
            btn.onClick.AddListener(() => SetOpenFromSpine(!openFromSpine));
            var brect = buttonGO.GetComponent<RectTransform>();
            brect.anchorMin = new Vector2(0f, 1f);
            brect.anchorMax = new Vector2(1f, 1f);
            brect.pivot = new Vector2(0.5f, 1f);
            brect.anchoredPosition = new Vector2(0f, -3f);
            brect.offsetMin = new Vector2(4f, brect.offsetMin.y);
            brect.offsetMax = new Vector2(-4f, brect.offsetMax.y);
            brect.sizeDelta = new Vector2(brect.sizeDelta.x, 22f);

            // Буква вместо значка «три ромба» — по той же причине, что и в столбике инструментов:
            // рисованных значков в проекте нет, а слот под них уже нужного размера.
            var textGO = new GameObject("Text");
            textGO.transform.SetParent(buttonGO.transform, false);
            spineButtonTxt = textGO.AddComponent<Text>();
            spineButtonTxt.text = "С";
            spineButtonTxt.font = builtinFont;
            spineButtonTxt.fontSize = 11;
            spineButtonTxt.alignment = TextAnchor.MiddleCenter;
            spineButtonTxt.raycastTarget = false;
            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.sizeDelta = Vector2.zero;
        }

        /// <summary>Применить правило сужения. Свернувшись, докер НЕ теряет своего содержимого —
        /// он лишь прячется за корешок; раскрытый им же и остаётся, пока вкладку не расширят.
        ///
        /// Может прийти до того, как панель построена: тогда запомнится одно поле, а разложится
        /// оно в конце BuildUI.</summary>
        public void ApplyChrome(ChromeLayout layout) => SetCollapsed(layout.DockerCollapsed);

        void SetCollapsed(bool value)
        {
            collapsed = value;
            if (spineGO != null) spineGO.SetActive(collapsed);

            // Расширили вкладку — панель снова обычная, и «раскрыт ли корешок» забывается:
            // иначе, сузив вкладку снова, ДМ получил бы панель, раскрытую сама собой.
            if (!collapsed) openFromSpine = false;

            if (panelGO != null) panelGO.SetActive(!collapsed || openFromSpine);
            if (panelRect != null)
            {
                // Свёрнутый докер отодвигает раскрытую панель влево на ширину корешка: иначе
                // панель накрыла бы кнопку, которой её закрывают.
                float x = collapsed ? -MapChromeMetrics.DockerSpineWidth : 0f;
                panelRect.anchoredPosition = new Vector2(x, -MapChromeMetrics.OptionBarHeight);
            }
            PaintSpine();
        }

        void SetOpenFromSpine(bool open)
        {
            openFromSpine = open;
            if (panelGO != null) panelGO.SetActive(!collapsed || openFromSpine);
            PaintSpine();
        }

        void PaintSpine()
        {
            if (spineButtonBg == null) return;
            bool shown = collapsed && openFromSpine;
            ThemeService.Tag(spineButtonBg, shown ? ThemeRole.Accent : ThemeRole.Elev);
            ThemeService.Tag(spineButtonTxt, shown ? ThemeRole.AccentInk : ThemeRole.Mut);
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
            // Ноль ЯВНО, а не «не задано»: внутренний HorizontalLayoutGroup с childForceExpandHeight
            // сам объявляет flexibleHeight = 1, и докер отдавал заголовку ВЕСЬ остаток высоты —
            // «СЛОИ · Сбросить» растягивались почти на всю вкладку. Остаток должен уйти в пустоту под галками.
            le.flexibleHeight = 0f;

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
        Toggle AddLayerToggleRow(Transform parent, string label, bool defaultOn, System.Action<bool> onChanged,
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
            return toggle;
        }

        // ── Widget helpers ──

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

    }
}
