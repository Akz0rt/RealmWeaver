using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг 3 «Предыстория»: «Уже получено» сверху, четыре предыстории и «Своя».
    /// Навык, который уже есть от класса или вида, на карточке приглушён: он пропадёт впустую.</summary>
    public class StepBackground : IWizardStep
    {
        public void Build(Transform body, WizardContext ctx)
        {
            var r = ctx.Rules;
            var f = ctx.File;
            var already = AlreadyHave(f, r);
            if (already.Count > 0)
                SoftUi.InfoPlate(body, "Уже получено на прошлых шагах", already.Select(g => $"{g.Value} ({g.Key})"));
            var alreadyIds = new HashSet<string>(already.Keys);

            var items = new List<BackgroundDef>(r.Backgrounds)
                { new BackgroundDef { Id = CharacterRules.CustomId, Name = "Своя предыстория" } };
            CardGrid.Build(body, items, 4, b => b.Id == f.BackgroundId,
                (row, b) =>
                {
                    bool custom = b.Id == CharacterRules.CustomId;
                    var skills = ChoiceOps.Safe(b.SkillIds);
                    string sub = custom ? "придумать самому" : CardGrid.SkillNames(r, skills);
                    bool struck = !custom && skills.Any(alreadyIds.Contains);
                    var card = SoftUi.ChoiceCard(row, b.Name, sub, b.Id == f.BackgroundId, () => Pick(ctx, b.Id),
                        badge: custom ? "с ДМ" : null, struck: struck);
                    SoftUi.Hint(card, custom ? "Предыстория, которой нет в книге: собираешь её по правилам 2024 года и согласуешь с ДМ." : b.Text);
                },
                (detail, b) =>
                {
                    if (b.Id == CharacterRules.CustomId) CustomDetail(detail, ctx);
                    else Detail(detail, ctx, CharacterRules.BackgroundOf(f, r) ?? b, alreadyIds);
                });
        }

        /// <summary>Навыки персонажа НЕ от предыстории: id → имя (по ключу — источник ниже не нужен,
        /// но имя показывается с источником).</summary>
        static Dictionary<string, string> AlreadyHave(CharacterFile f, RulesData r)
        {
            var result = new Dictionary<string, string>();
            foreach (var g in SheetMath.Grants(f, r).Where(g => g.Kind == "skill"))
            {
                var sources = g.Source.Split(new[] { " и " }, System.StringSplitOptions.None)
                    .Where(s => s != "предыстория").ToList();
                if (sources.Count == 0) continue;
                result[g.Id] = $"{g.Name} — {string.Join(", ", sources)}";
            }
            return result;
        }

        static void Pick(WizardContext ctx, string id)
        {
            if (ctx.File.BackgroundId == id) return;
            WizardOps.ApplyBackgroundChange(ctx.File, ctx.Rules, id);
            WizardOps.ResetEquipment(ctx.File, ctx.Rules);
            ctx.Rebuild();
        }

        static void Detail(Transform d, WizardContext ctx, BackgroundDef b, HashSet<string> alreadyIds)
        {
            var r = ctx.Rules;
            SoftUi.Title(d, b.Name, SoftMetrics.BodySize + 4);
            if (!string.IsNullOrEmpty(b.Text)) SoftUi.Paragraph(d, b.Text);
            CardGrid.Row(d, "Прибавки — к одной из",
                string.Join(", ", ChoiceOps.Safe(b.AbilityChoices).Select(SheetMath.AbilityName)) + " (ставятся на шаге «Характеристики»)");
            SoftUi.FieldLabel(d, "Навыки");
            foreach (var id in ChoiceOps.Safe(b.SkillIds))
                CardGrid.Feature(d, CardGrid.SkillNames(r, new[] { id }) + (alreadyIds.Contains(id) ? " — уже есть, пропадёт впустую" : ""),
                    RulesText.Skill(r, id));
            if (ChoiceOps.Safe(b.ToolIds).Count > 0)
            {
                SoftUi.FieldLabel(d, "Инструмент");
                foreach (var id in ChoiceOps.Safe(b.ToolIds))
                    CardGrid.Feature(d, r.Tools.FirstOrDefault(t => t.Id == id)?.Name ?? id, RulesText.Tool(r, id));
            }
            var feat = r.Feats.FirstOrDefault(x => x.Id == b.OriginFeatId);
            if (feat != null)
            {
                SoftUi.FieldLabel(d, "Черта происхождения");
                CardGrid.Feature(d, feat.Name, feat.Text);
            }
            var kit = ChoiceOps.EquipmentOptionsOf(b).FirstOrDefault();
            if (kit != null)
            {
                var parts = ChoiceOps.Safe(kit.Items).ToList();
                if (kit.Gold > 0) parts.Add($"{kit.Gold} зм");
                CardGrid.Row(d, "Снаряжение (набор А)", string.Join(", ", parts));
            }
            foreach (var def in ChoiceOps.Safe(b.Choices)) ChoiceWidget.Build(d, ctx, def);
        }

        // ── Своя предыстория ─────────────────────────────────────────────────────────────────

        static void CustomDetail(Transform d, WizardContext ctx)
        {
            var f = ctx.File;
            var r = ctx.Rules;
            if (f.CustomBackground == null) f.CustomBackground = new CustomBackground();
            var c = f.CustomBackground;

            SoftUi.Title(d, "Своя предыстория", SoftMetrics.BodySize + 4);
            SoftUi.Chip(d, "по согласованию с ДМ");
            SoftUi.Paragraph(d, "Собери предысторию по правилам 2024 года: три характеристики, два навыка, инструмент и черта происхождения.");

            SoftUi.FieldLabel(d, "Название");
            var name = SoftUi.Field(d, c.Name);
            name.onEndEdit.AddListener(v => { c.Name = v.Trim(); ctx.Rebuild(); });

            SoftUi.FieldLabel(d, $"Три характеристики — выбрано {c.AbilityChoices.Count} / 3");
            var abil = PillRow(d);
            foreach (var id in SheetMath.AbilityOrder())
            {
                string a = id;
                SoftUi.Hint(SoftUi.Pill(abil, SheetMath.AbilityName(a), c.AbilityChoices.Contains(a), () =>
                {
                    Toggle(c.AbilityChoices, a, 3);
                    AbilityOps.DropForeignBackgroundBumps(f, CharacterRules.BackgroundOf(f, r));
                    ctx.Rebuild();
                }), RulesText.Ability(a));
            }

            SoftUi.FieldLabel(d, $"Два навыка — выбрано {c.SkillIds.Count} / 2");
            var skills = PillRow(d);
            foreach (var s in r.Skills)
            {
                string id = s.Id;
                SoftUi.Hint(SoftUi.Pill(skills, s.Name, c.SkillIds.Contains(id), () => { Toggle(c.SkillIds, id, 2); ctx.Rebuild(); }),
                    RulesText.Skill(r, id));
            }
            CardGrid.Chosen(d, c.SkillIds.Select(id => (CardGrid.SkillNames(r, new[] { id }), RulesText.Skill(r, id))));

            SoftUi.FieldLabel(d, "Инструмент");
            var tools = PillRow(d);
            foreach (var t in r.Tools)
            {
                string id = t.Id;
                SoftUi.Hint(SoftUi.Pill(tools, t.Name, c.ToolId == id, () => { c.ToolId = c.ToolId == id ? null : id; ctx.Rebuild(); }),
                    t.Text);
            }
            var tool = r.Tools.FirstOrDefault(t => t.Id == c.ToolId);
            if (tool != null) CardGrid.Chosen(d, new[] { (tool.Name, tool.Text) });

            SoftUi.FieldLabel(d, "Черта происхождения");
            var feats = r.Feats.Where(x => x.Category == "origin").ToList();
            CardGrid.Build(d, feats, 3, _ => false,
                (row, x) => SoftUi.Hint(SoftUi.ChoiceCard(row, x.Name, RulesText.FirstSentence(x.Text), c.OriginFeatId == x.Id,
                    () => { c.OriginFeatId = x.Id; ctx.Rebuild(); }), x.Text),
                null);
            var chosen = feats.FirstOrDefault(x => x.Id == c.OriginFeatId);
            if (chosen != null) CardGrid.Chosen(d, new[] { (chosen.Name, chosen.Text) });
        }

        static void Toggle(List<string> list, string id, int max)
        {
            if (list.Contains(id)) list.Remove(id);
            else if (list.Count < max) list.Add(id);
        }

        /// <summary>Ряд пилюль с переносом. Своей раскладки «потоком» в uGUI нет — GridLayoutGroup с
        /// клетками фиксированной ширины переносит по строкам и держит подписи читаемыми.</summary>
        public static Transform PillRow(Transform parent)
        {
            var go = new GameObject("Pills", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var g = go.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(150f, 28f);
            g.spacing = new Vector2(6f, 6f);
            g.constraint = GridLayoutGroup.Constraint.Flexible;
            g.childAlignment = TextAnchor.UpperLeft;
            return go.transform;
        }
    }
}
