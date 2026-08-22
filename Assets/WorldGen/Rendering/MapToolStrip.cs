using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>Чем ДМ сейчас действует по карте. Ровно один инструмент активен всегда.
    ///
    /// Раньше это решение было размазано по трём местам: вкладка «Редактор» против вкладки «Точки»
    /// в верхней полосе, ссылка «Кисть ↔ Точное выделение» в шапке панели кисти и сетка из семи
    /// пилюль «что редактируем» внутри неё. Три переключателя на одно решение — ДМ 22 августа 2026
    /// попросил свести их в один.</summary>
    public enum MapTool
    {
        Selection,     // ничего не меняет: щелчок выбирает клетки, правки — через явные поля
        Elevation, Temperature, Moisture, Biome, Water, River, Mountain,
        Poi            // постановка точки интереса + её список
    }

    /// <summary>
    /// Вертикальный столбик инструментов у левого края карты.
    ///
    /// НЕ MonoBehaviour и НЕ отдельный объект сцены — намеренно. Столбик строится внутри канваса
    /// верхней полосы (MapToolbarUI), и это не экономия на объекте, а обход целого класса возни:
    /// оболочка рабочего пространства обрезает карту рамкой вкладки, и каждый ОТДЕЛЬНЫЙ канвас
    /// приходится отдельно находить и отдельно вписывать в эту рамку (см. SurfaceRegistry.Rewire).
    /// Живя в чужом канвасе, столбик получает рамку даром.
    ///
    /// Подписи пока СЛОВАМИ, а не значками: рисованных иконок в проекте нет, а нарисованные
    /// «на глазок» символы из встроенного шрифта читаются хуже слова. Когда ДМ нарисует значки,
    /// они встанут на то же место — размер кнопки под квадратный значок уже заложен.
    /// </summary>
    public sealed class MapToolStrip
    {
        /// <summary>Ширина столбика. Панели настроек отступают на неё вправо (см. EditorBrushPanel,
        /// PoiToolPanel) — иначе они легли бы поверх него.</summary>
        public const float WidthPixels = 84f;

        const float ButtonHeight = 32f;
        const float SeparatorHeight = 9f;

        readonly Dictionary<MapTool, Image> buttonBg = new Dictionary<MapTool, Image>();
        readonly Dictionary<MapTool, Text> buttonTxt = new Dictionary<MapTool, Text>();
        readonly Action<MapTool> onPick;
        readonly Font font;

        public GameObject Root { get; }

        /// <summary>Порядок столбика: сперва семь кистей (они меняют карту), потом черта, потом два
        /// инструмента, которые карту не красят. Порядок кистей — от самого частого к редкому.</summary>
        static readonly (MapTool tool, string label)[] Brushes =
        {
            (MapTool.Elevation,    "Высота"),
            (MapTool.Temperature,  "Тепло"),
            (MapTool.Moisture,     "Влага"),
            (MapTool.Biome,        "Биом"),
            (MapTool.Water,        "Вода"),
            (MapTool.River,        "Реки"),
            (MapTool.Mountain,     "Горы"),
        };

        static readonly (MapTool tool, string label)[] Others =
        {
            (MapTool.Selection,    "Выбор"),
            (MapTool.Poi,          "Точка"),
        };

        public MapToolStrip(Transform parent, Font font, Action<MapTool> onPick)
        {
            this.font = font;
            this.onPick = onPick;

            Root = new GameObject("MapToolStrip");
            Root.transform.SetParent(parent, false);
            var bg = Root.AddComponent<Image>();
            ThemeService.Tag(bg, ThemeRole.Panel);

            var rect = Root.GetComponent<RectTransform>();
            // Прижат к левому краю, от низа полосы до низа области. anchorMax.y = 1 и растяжка по
            // высоте НЕ используются: столбику нужна высота ПО СОДЕРЖИМОМУ, иначе полоса фона
            // тянется до самого низа карты и закрывает её без всякой пользы.
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(0f, -MapToolbarUI.BarHeightPixels);
            rect.sizeDelta = new Vector2(WidthPixels, 0f);

            var layout = Root.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(6, 6, 8, 8);
            layout.spacing = 4f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            Root.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            // Тени (UiShadow) здесь НЕТ намеренно: ДМ убрал размытую кайму у панелей карты
            // 22 августа 2026. Не восстанавливать «для единообразия» — единообразие как раз в том,
            // что её нет ни у столбика, ни у настроек инструмента, ни у точек, ни у слоёв.

            foreach (var (tool, label) in Brushes) AddButton(tool, label);
            AddSeparator();
            foreach (var (tool, label) in Others) AddButton(tool, label);
        }

        /// <summary>Подсветить выбранный инструмент. Зовёт владелец ПОСЛЕ того, как переключил
        /// панели: подсветка обязана показывать то, что уже произошло, а не то, что вот-вот
        /// произойдёт — иначе неудавшееся переключение оставит столбик врущим.</summary>
        public void Highlight(MapTool tool)
        {
            foreach (var kvp in buttonBg)
            {
                bool on = kvp.Key == tool;
                ThemeService.Tag(kvp.Value, on ? ThemeRole.Accent : ThemeRole.Elev);
                ThemeService.Tag(buttonTxt[kvp.Key], on ? ThemeRole.AccentInk : ThemeRole.Txt);
            }
        }

        void AddButton(MapTool tool, string label)
        {
            var go = new GameObject($"Tool_{tool}");
            go.transform.SetParent(Root.transform, false);
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Elev);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onPick?.Invoke(tool));
            go.AddComponent<LayoutElement>().preferredHeight = ButtonHeight;

            var textGO = new GameObject("Text");
            textGO.transform.SetParent(go.transform, false);
            var text = textGO.AddComponent<Text>();
            text.text = label;
            text.font = font;
            text.fontSize = 11;
            text.alignment = TextAnchor.MiddleCenter;
            ThemeService.Tag(text, ThemeRole.Txt);
            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.sizeDelta = Vector2.zero;

            buttonBg[tool] = img;
            buttonTxt[tool] = text;
        }

        /// <summary>Черта между кистями и остальным. Не кнопка и не текст — тонкая полоска,
        /// чтобы группы читались как группы, а не как один длинный список.</summary>
        void AddSeparator()
        {
            var go = new GameObject("Separator");
            go.transform.SetParent(Root.transform, false);
            go.AddComponent<LayoutElement>().preferredHeight = SeparatorHeight;

            var lineGO = new GameObject("Line");
            lineGO.transform.SetParent(go.transform, false);
            var img = lineGO.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Border);
            var tr = lineGO.GetComponent<RectTransform>();
            tr.anchorMin = new Vector2(0f, 0.5f);
            tr.anchorMax = new Vector2(1f, 0.5f);
            tr.pivot = new Vector2(0.5f, 0.5f);
            tr.sizeDelta = new Vector2(0f, 1f);
            tr.anchoredPosition = Vector2.zero;
        }
    }
}
