using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг 7 «Снаряжение»: набор А или золото — отдельно от класса и от предыстории.</summary>
    public class StepEquipment : IWizardStep
    {
        public void Build(Transform body, WizardContext ctx)
        {
            var f = ctx.File;
            var r = ctx.Rules;
            var cls = r.Classes.FirstOrDefault(c => c.Id == f.ClassId);
            var bg = CharacterRules.BackgroundOf(f, r);
            Slot(body, ctx, "class", "От класса", ChoiceOps.EquipmentOptionsOf(cls));
            Slot(body, ctx, "background", "От предыстории", ChoiceOps.EquipmentOptionsOf(bg));

            var items = WizardOps.StartingEquipment(f, r);
            var total = SoftUi.Card(body, ThemeRole.Panel2);
            SoftUi.Title(total, $"Итого: вещей {items.Count} · золото {WizardOps.StartingGold(f, r)} зм", SoftMetrics.BodySize + 2);
            SoftUi.Paragraph(total, "Золото тратится на покупки до первого похода — договорись с ДМ, где и что можно купить.");
        }

        static void Slot(Transform body, WizardContext ctx, string slot, string title, List<EquipmentOptionDef> options)
        {
            if (options.Count == 0) return;
            var f = ctx.File;
            var r = ctx.Rules;
            string chosen = WizardOps.EquipmentChoiceOf(f, slot);
            SoftUi.Title(body, title, SoftMetrics.BodySize + 2);
            CardGrid.Build(body, options, 2, o => o.Id == chosen,
                (row, o) =>
                {
                    bool kit = o.Items.Count > 0;
                    string name = kit ? $"Набор {o.Id}" : "Золото";
                    string sub = kit ? $"{o.Items.Count} вещей + {o.Gold} зм" : $"{o.Gold} зм на покупки";
                    var card = SoftUi.ChoiceCard(row, name, sub, o.Id == chosen,
                        () => { WizardOps.SetEquipmentChoice(f, r, slot, o.Id); ctx.Rebuild(); },
                        badge: o.Id == "A" && options.Count > 1 ? "советуем" : null);
                    SoftUi.Hint(card, kit ? "Готовый набор вещей — проще для первой игры." : "Вместо вещей — золото: купишь всё сам.");
                },
                (detail, o) =>
                {
                    if (o.Items.Count == 0) { SoftUi.Paragraph(detail, $"{o.Gold} зм и никаких вещей."); return; }
                    foreach (var id in o.Items)
                        CardGrid.Feature(detail, r.Items.FirstOrDefault(i => i.Id == id)?.Name ?? id, RulesText.Item(r, id));
                    if (o.Gold > 0) CardGrid.Feature(detail, $"{o.Gold} зм", "Остаток денег в кошельке.");
                });
        }
    }
}
