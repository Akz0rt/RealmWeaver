using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг 2 «Вид»: девять видов и «Свой вариант» (по согласованию с ДМ).</summary>
    public class StepRace : IWizardStep
    {
        static RaceDef CustomCard => new RaceDef { Id = CharacterRules.CustomId, Name = "Свой вариант" };

        public static string SizeName(string size)
        {
            switch (size)
            {
                case "small": return "Маленький";
                case "medium": return "Средний";
                case "small-or-medium": return "Маленький или средний";
                default: return size ?? "";
            }
        }

        public void Build(Transform body, WizardContext ctx)
        {
            var items = new List<RaceDef>(ctx.Rules.Races) { CustomCard };
            CardGrid.Build(body, items, 4, x => x.Id == ctx.File.RaceId,
                (row, x) =>
                {
                    bool custom = x.Id == CharacterRules.CustomId;
                    string sub = custom ? "придумать самому" : $"{SizeName(x.Size)} · {x.Speed} фт";
                    var card = SoftUi.ChoiceCard(row, x.Name, sub, x.Id == ctx.File.RaceId, () => Pick(ctx, x.Id),
                        badge: custom ? "с ДМ" : null);
                    SoftUi.Hint(card, custom ? "Вид, которого нет в книге: опишешь сам и согласуешь с ДМ." : x.Blurb);
                },
                (detail, x) =>
                {
                    if (x.Id == CharacterRules.CustomId) CustomDetail(detail, ctx);
                    else Detail(detail, ctx, x);
                });
        }

        static void Pick(WizardContext ctx, string raceId)
        {
            if (ctx.File.RaceId == raceId) return;
            WizardOps.ApplyRaceChange(ctx.File, ctx.Rules, raceId);
            ctx.Rebuild();
        }

        static void Detail(Transform d, WizardContext ctx, RaceDef x)
        {
            SoftUi.Title(d, x.Name, SoftMetrics.BodySize + 4);
            if (!string.IsNullOrEmpty(x.Blurb)) SoftUi.Paragraph(d, x.Blurb);
            CardGrid.Row(d, "Размер", SizeName(x.Size));
            CardGrid.Row(d, "Скорость", $"{x.Speed} фт");
            if (x.Traits.Count > 0)
            {
                SoftUi.FieldLabel(d, "Особенности");
                foreach (var t in x.Traits) CardGrid.Feature(d, t.Name, t.Text);
            }
            foreach (var def in ChoiceOps.Safe(x.Choices)) ChoiceWidget.Build(d, ctx, def);
        }

        /// <summary>Поля не зовут Rebuild при наборе: пересборка убила бы каретку. Только onEndEdit.</summary>
        static void CustomDetail(Transform d, WizardContext ctx)
        {
            var f = ctx.File;
            if (f.CustomRace == null) f.CustomRace = new CustomRace();
            var c = f.CustomRace;

            SoftUi.Title(d, "Свой вариант", SoftMetrics.BodySize + 4);
            SoftUi.Chip(d, "по согласованию с ДМ");
            SoftUi.Paragraph(d, "Опиши вид сам. Покажи ДМ до игры: он решает, подходит ли такой вид его миру.");

            SoftUi.FieldLabel(d, "Название");
            var name = SoftUi.Field(d, c.Name);
            name.onValueChanged.AddListener(v => { c.Name = v.Trim(); ctx.RefreshFrame(); });

            SoftUi.FieldLabel(d, "Скорость, фт");
            SoftStepper stepper = null;
            stepper = SoftUi.Stepper(d, c.Speed, delta =>
            {
                c.Speed = Mathf.Clamp(c.Speed + 5 * delta, 20, 60);
                stepper.SetValue(c.Speed);
                stepper.SetLimits(c.Speed > 20, c.Speed < 60);
            });
            stepper.SetLimits(c.Speed > 20, c.Speed < 60);

            SoftUi.FieldLabel(d, "Размер");
            SoftUi.Segments(d, new[] { "Маленький", "Средний" }, c.Size == "small" ? 0 : 1,
                i => c.Size = i == 0 ? "small" : "medium");

            SoftUi.FieldLabel(d, "Особенности");
            var traits = SoftUi.Field(d, c.Traits, multiline: true);
            traits.lineType = UnityEngine.UI.InputField.LineType.MultiLineNewline;
            traits.onEndEdit.AddListener(v => c.Traits = v);
        }
    }
}
