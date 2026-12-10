using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Сетка карточек мастера: ряды по columns штук, равной ширины; под рядом с выбранной
    /// карточкой — панель подробностей на всю ширину (приём dice20 «нажал — раскрылось под рядом»).</summary>
    public static class CardGrid
    {
        public static void Build<T>(Transform parent, IList<T> items, int columns, Func<T, bool> isSelected,
                                    Action<Transform, T> buildCard, Action<Transform, T> buildDetail)
        {
            for (int start = 0; start < items.Count; start += columns)
            {
                var row = Node(parent, "Row");
                var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                h.spacing = 8f;
                h.childControlWidth = true; h.childControlHeight = true;
                h.childForceExpandWidth = true; h.childForceExpandHeight = true;

                T selected = default; bool any = false;
                for (int i = start; i < start + columns; i++)
                {
                    if (i >= items.Count)
                    {
                        // Пустая ячейка держит ширину соседей одинаковой в неполном ряду.
                        SoftUi.LayoutOf(Node(row, "Empty").gameObject).flexibleWidth = 1f;
                        continue;
                    }
                    int before = row.childCount;
                    buildCard(row, items[i]);
                    for (int c = before; c < row.childCount; c++)
                    {
                        var le = SoftUi.LayoutOf(row.GetChild(c).gameObject);
                        le.flexibleWidth = 1f;
                        le.preferredWidth = 0f;
                        le.minWidth = 0f;
                    }
                    if (isSelected(items[i])) { selected = items[i]; any = true; }
                }

                if (any && buildDetail != null)
                {
                    var detail = SoftUi.Card(parent, ThemeRole.Panel);
                    buildDetail(detail, selected);
                }
            }
        }

        static RectTransform Node(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        // ── Общие подписи шагов ───────────────────────────────────────────────────────────────

        static readonly Dictionary<string, string> ShortAbility = new Dictionary<string, string>
        { { "str", "СИЛ" }, { "dex", "ЛОВ" }, { "con", "ТЕЛ" }, { "int", "ИНТ" }, { "wis", "МДР" }, { "cha", "ХАР" } };

        public static string Short(string abilityId)
            => abilityId != null && ShortAbility.TryGetValue(abilityId, out var s) ? s : abilityId;

        /// <summary>Строка «Ключ: значение» внутри панели подробностей.</summary>
        public static void Row(Transform parent, string key, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            var t = SoftUi.Label(parent, $"<b>{key}:</b> {value}", SoftMetrics.SmallSize, ThemeRole.Txt);
            t.supportRichText = true;
        }

        /// <summary>Особенность: имя жирным, текст приглушённо.</summary>
        public static void Feature(Transform parent, string name, string text)
        {
            SoftUi.Label(parent, name, SoftMetrics.BodySize, ThemeRole.Txt, bold: true);
            if (!string.IsNullOrEmpty(text)) SoftUi.Paragraph(parent, text);
        }

        /// <summary>Плашка «Выбрано»: имя жирным и полное описание каждого выбранного.</summary>
        public static void Chosen(Transform parent, IEnumerable<(string name, string text)> items)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            var plate = SoftUi.Card(parent, ThemeRole.Panel2);
            plate.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(12, 12, 10, 10);
            plate.GetComponent<VerticalLayoutGroup>().spacing = 4f;
            SoftUi.FieldLabel(plate, "Выбрано");
            foreach (var (name, text) in list) Feature(plate, name, text);
        }

        public static string SkillNames(RulesData r, IEnumerable<string> ids)
            => string.Join(", ", ids.Select(id => r.Skills.FirstOrDefault(s => s.Id == id)?.Name ?? id));
    }
}
