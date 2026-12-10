using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг 1 «Класс»: карточки по группам ролей, раскрытие под рядом выбранной.</summary>
    public class StepClass : IWizardStep
    {
        static readonly (string role, string title)[] Groups =
            { ("martial", "Бойцы"), ("skirmisher", "Ловкачи"), ("caster", "Заклинатели"), (null, "Другие") };

        public void Build(Transform body, WizardContext ctx)
        {
            var r = ctx.Rules;
            foreach (var (role, title) in Groups)
            {
                var items = r.Classes.Where(c => role == null
                    ? c.Role != "martial" && c.Role != "skirmisher" && c.Role != "caster"
                    : c.Role == role).ToList();
                if (items.Count == 0) continue;
                SoftUi.FieldLabel(body, title);
                CardGrid.Build(body, items, 4, c => c.Id == ctx.File.ClassId,
                    (row, c) => SoftUi.Hint(SoftUi.ChoiceCard(row, c.Name, Subline(c), c.Id == ctx.File.ClassId,
                        () => Pick(ctx, c.Id), badge: c.HitDie), c.Blurb),
                    (detail, c) => Detail(detail, ctx, c));
            }
        }

        static string Subline(ClassDef c)
        {
            var key = string.Join("/", ChoiceOps.Safe(c.PrimaryAbilities).Select(CardGrid.Short));
            return $"{key} · {c.SkillPickCount} нав.";
        }

        static void Pick(WizardContext ctx, string classId)
        {
            var f = ctx.File;
            if (f.ClassId == classId) return;
            var losses = string.IsNullOrEmpty(f.ClassId)
                ? new List<string>()
                : WizardOps.DescribeClassChange(f, ctx.Rules, classId);
            void Apply()
            {
                WizardOps.ApplyClassChange(f, ctx.Rules, classId);
                WizardOps.ResetEquipment(f, ctx.Rules);
                ctx.Rebuild();
            }
            if (losses.Count == 0) { Apply(); return; }
            string name = ctx.Rules.Classes.FirstOrDefault(c => c.Id == classId)?.Name ?? classId;
            ctx.Confirm($"Сменить класс на «{name}»?", "Пропадёт:\n• " + string.Join("\n• ", losses), Apply);
        }

        static void Detail(Transform d, WizardContext ctx, ClassDef c)
        {
            var r = ctx.Rules;
            SoftUi.Title(d, c.Name, SoftMetrics.BodySize + 4);
            if (!string.IsNullOrEmpty(c.Blurb)) SoftUi.Paragraph(d, c.Blurb);
            CardGrid.Row(d, "Кость хитов", c.HitDie);
            CardGrid.Row(d, "Ключевая", string.Join(", ", ChoiceOps.Safe(c.PrimaryAbilities).Select(SheetMath.AbilityName)));
            CardGrid.Row(d, "Спасброски", string.Join(", ", ChoiceOps.Safe(c.SaveProficiencies).Select(SheetMath.AbilityName)));
            CardGrid.Row(d, "Доспехи", c.ArmorTraining);
            CardGrid.Row(d, "Оружие", c.WeaponTraining);
            if (c.SkillPickCount > 0)
                CardGrid.Row(d, $"Навыки на выбор — {c.SkillPickCount} из", CardGrid.SkillNames(r, ChoiceOps.Safe(c.SkillChoices)));

            var first = c.Levels.FirstOrDefault(l => l.Level == 1);
            if (first != null && first.Features.Count > 0)
            {
                SoftUi.FieldLabel(d, "Особенности 1 уровня");
                foreach (var feat in first.Features) CardGrid.Feature(d, feat.Name, feat.Text);
            }

            foreach (var def in ChoiceOps.Safe(c.Choices)) ChoiceWidget.Build(d, ctx, def);

            if (c.Subclasses.Count > 0)
            {
                SoftUi.FieldLabel(d, "Подкласс · откроется на 3 уровне");
                foreach (var s in c.Subclasses) CardGrid.Feature(d, s.Name, s.Text);
            }
        }
    }
}
