using System.Linq;
using UnityEngine;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг 6 «Владения и языки»: всё полученное с источником и выбор двух языков.
    /// Выборы инструментов живут на шагах класса и предыстории (там их ChoiceWidget) — здесь видны.</summary>
    public class StepProficiencies : IWizardStep
    {
        static readonly (string kind, string title)[] Kinds =
            { ("language", "Языки"), ("tool", "Инструменты"), ("armor", "Доспехи"), ("weapon", "Оружие") };

        public void Build(Transform body, WizardContext ctx)
        {
            var f = ctx.File;
            var r = ctx.Rules;
            var grants = SheetMath.Grants(f, r);
            foreach (var (kind, title) in Kinds)
            {
                var g = grants.Where(x => x.Kind == kind).ToList();
                if (g.Count > 0) SoftUi.InfoPlate(body, title, g.Select(x => $"{x.Name} — {x.Source}"));
            }

            int left = StepRules.LanguagePicksLeft(f, r);
            SoftUi.Title(body, $"Языки на выбор — выбрано {SheetMath.LanguagePicks - left} / {SheetMath.LanguagePicks}", SoftMetrics.BodySize + 2);
            SoftUi.Paragraph(body, "Общий знают все. Ещё два — на выбор. Редкие языки (демонов, небожителей, фей…) — по согласованию с ДМ.");
            var offer = StepRules.LanguageOffer(f, r);
            CardGrid.Build(body, offer, 4, _ => false, (row, l) =>
            {
                var card = SoftUi.ChoiceCard(row, l.Name, RulesText.FirstSentence(l.Text), f.Languages.Contains(l.Id),
                    () => { StepRules.ToggleLanguage(f, r, l.Id); ctx.Rebuild(); }, badge: l.Rare ? "с ДМ" : null);
                SoftUi.Hint(card, RulesText.Language(r, l.Id));
            }, null);
            CardGrid.Chosen(body, offer.Where(l => f.Languages.Contains(l.Id)).Select(l => (l.Name, RulesText.Language(r, l.Id))));
        }
    }
}
