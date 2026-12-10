using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Один «выбор особенности» (боевой стиль, линия, инструменты…): заголовок со счётчиком
    /// «Выбрано k / n», пояснение и карточки вариантов; советуемый помечен «советуем».</summary>
    public static class ChoiceWidget
    {
        public static void Build(Transform parent, WizardContext ctx, ChoiceDef def)
        {
            var f = ctx.File;
            int count = Mathf.Max(1, def.Count);
            f.Choices.TryGetValue(def.Id, out var current);
            current = current ?? new List<string>();

            var head = new GameObject("ChoiceHead", typeof(RectTransform)).transform;
            head.SetParent(parent, false);
            var h = head.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            h.spacing = 8f;
            var title = SoftUi.Title(head, def.Name, SoftMetrics.BodySize + 2);
            SoftUi.LayoutOf(title.gameObject).flexibleWidth = 1f;
            bool full = current.Count >= count;
            // Счётчик — пилюля макета; пока не набрано — нейтральная, набрано — в мягком акценте.
            if (full) SoftUi.Chip(head, $"Выбрано {current.Count} / {count}");
            else SoftUi.Chip(head, $"Выбрано {current.Count} / {count}", ThemeRole.Panel2, ThemeRole.Mut);
            if (!string.IsNullOrEmpty(def.Text)) SoftUi.Paragraph(parent, def.Text);

            var options = ChoiceOps.OptionsOf(def, ctx.Rules);
            int columns = options.Count > 6 ? 4 : 3;
            CardGrid.Build(parent, options, columns, _ => false, (row, o) =>
            {
                bool on = current.Contains(o.Id);
                var card = SoftUi.ChoiceCard(row, o.Name, RulesText.FirstSentence(o.Text), on, () => Pick(ctx, def, o.Id),
                    badge: o.Id == def.Recommended ? "советуем" : null);
                SoftUi.Hint(card, o.Text);
            }, null);

            // Выбранное — с полным описанием: прочитать, что взял, можно и без наведения.
            var chosen = options.Where(o => current.Contains(o.Id) && !string.IsNullOrWhiteSpace(o.Text)).ToList();
            if (chosen.Count > 0) CardGrid.Chosen(parent, chosen.Select(o => (o.Name, o.Text)));
        }

        static void Pick(WizardContext ctx, ChoiceDef def, string optionId)
        {
            var f = ctx.File;
            int count = Mathf.Max(1, def.Count);
            if (!f.Choices.TryGetValue(def.Id, out var list) || list == null)
                f.Choices[def.Id] = list = new List<string>();
            if (count == 1)
            {
                list.Clear();
                list.Add(optionId);
            }
            else if (list.Contains(optionId)) list.Remove(optionId);
            else if (list.Count < count) list.Add(optionId);
            ctx.Rebuild();
        }
    }
}
