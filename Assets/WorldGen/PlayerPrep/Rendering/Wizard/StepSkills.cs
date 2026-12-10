using System.Linq;
using UnityEngine;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг 5 «Навыки»: уже полученные отдельно, выбор из списка класса, компетентность
    /// (Плут на 1 уровне). Правила — в StepRules.</summary>
    public class StepSkills : IWizardStep
    {
        public void Build(Transform body, WizardContext ctx)
        {
            var f = ctx.File;
            var r = ctx.Rules;
            var cls = r.Classes.FirstOrDefault(c => c.Id == f.ClassId);
            if (cls == null) { SoftUi.Paragraph(body, "Сначала выбери класс: навыки на выбор даёт он."); return; }

            var already = StepRules.GrantedExcept(f, r, "skill", "класс");
            if (already.Count > 0)
                SoftUi.InfoPlate(body, "Уже получено", already.Select(g => $"{g.Name} — {g.Source}"));

            int pick = cls.SkillPickCount;
            int done = pick - StepRules.ClassSkillPicksLeft(f, r);
            SoftUi.Title(body, $"Навыки класса — выбрано {done} / {pick}", SoftMetrics.BodySize + 2);
            SoftUi.Paragraph(body, "Владение навыком добавляет бонус мастерства к проверкам. Уже полученные навыки здесь не предлагаются.");

            var offer = cls.SkillChoices
                .Where(id => f.SkillIds.Contains(id) || !StepRules.SkillGrantedElsewhere(f, r, id))
                .Select(id => r.Skills.FirstOrDefault(s => s.Id == id)).Where(s => s != null).ToList();
            CardGrid.Build(body, offer, 4, _ => false, (row, s) =>
            {
                bool on = f.SkillIds.Contains(s.Id);
                bool wasted = on && StepRules.SkillGrantedElsewhere(f, r, s.Id);
                var card = SoftUi.ChoiceCard(row, s.Name, SheetMath.AbilityName(s.AbilityId), on,
                    () => { StepRules.ToggleClassSkill(f, r, s.Id); ctx.Rebuild(); },
                    badge: cls.RecommendedSkills.Contains(s.Id) ? "советуем" : null, struck: wasted);
                SoftUi.Hint(card, RulesText.Skill(r, s.Id));
            }, null);
            CardGrid.Chosen(body, f.SkillIds.Where(cls.SkillChoices.Contains)
                .Select(id => (CardGrid.SkillNames(r, new[] { id }), RulesText.Skill(r, id))));

            int expertise = cls.ExpertisePicksAt(f.Level);
            if (expertise <= 0) return;
            var eligible = SheetMath.ExpertiseEligibleIds(f, r, cls);
            int chosen = expertise - StepRules.ExpertisePicksLeft(f, r);
            SoftUi.Title(body, $"Компетентность — выбрано {chosen} / {expertise}", SoftMetrics.BodySize + 2);
            SoftUi.Paragraph(body, "В выбранных навыках бонус мастерства удваивается. Выбирать можно только из навыков, которыми уже владеешь.");
            if (eligible.Count == 0) { SoftUi.Paragraph(body, "Сначала выбери навыки выше."); return; }
            var skills = eligible.Select(id => r.Skills.FirstOrDefault(s => s.Id == id)).Where(s => s != null).ToList();
            CardGrid.Build(body, skills, 4, _ => false, (row, s) =>
            {
                var card = SoftUi.ChoiceCard(row, s.Name, SheetMath.AbilityName(s.AbilityId), f.ExpertiseIds.Contains(s.Id),
                    () => { StepRules.ToggleExpertise(f, r, s.Id); ctx.Rebuild(); });
                SoftUi.Hint(card, RulesText.Skill(r, s.Id));
            }, null);
        }
    }
}
