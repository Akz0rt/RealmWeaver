using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг 9 «Обзор»: имя, главные числа листа и блоки по шагам — клик ведёт на свой шаг.
    /// Числа считает SheetMath.Compute — та же функция, что у листа, поэтому разойтись им не с чего.</summary>
    public class StepReview : IWizardStep
    {
        public void Build(Transform body, WizardContext ctx)
        {
            var f = ctx.File;
            var r = ctx.Rules;

            SoftUi.FieldLabel(body, "Имя");
            var row = new GameObject("NameRow", typeof(RectTransform)).transform;
            row.SetParent(body, false);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 8f;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            var name = SoftUi.Field(row, f.Name, placeholder: "Как зовут героя?");
            name.onValueChanged.AddListener(v => { f.Name = v.Trim(); ctx.RefreshFrame(); });
            SoftUi.Hint(SoftUi.Button(row, "Случайное", () => { f.Name = NameOps.Random(r, f, ctx.Rng); ctx.Rebuild(); }),
                "Имя из списка твоего вида. Жми, пока не понравится.");

            var d = SheetMath.Compute(f, r);
            var stats = Grid(body, 6);
            Stat(stats, "Хиты", d.MaxHp.ToString(), d.MaxHpExplain);
            Stat(stats, "КД", d.ArmorClass.ToString(), d.ArmorClassExplain);
            Stat(stats, "Инициатива", SheetMath.Signed(d.Initiative), d.InitiativeExplain);
            Stat(stats, "Мастерство", SheetMath.Signed(d.ProficiencyBonus), d.ProficiencyExplain);
            Stat(stats, "Кость хитов", d.HitDie, "Бросается при отдыхе, чтобы восстановить хиты.");
            Stat(stats, "Скорость", $"{d.Speed} фт", d.SpeedExplain);

            var abil = Grid(body, 6);
            foreach (var id in SheetMath.AbilityOrder())
            {
                d.AbilityExplain.TryGetValue(id, out var explain);
                Stat(abil, CardGrid.Short(id), SheetMath.Signed(d.Modifiers.Get(id)),
                    $"{SheetMath.AbilityName(id)} {d.Total.Get(id)}. {explain}");
            }

            string RaceName() => CharacterRules.RaceOf(f, r)?.Name ?? "—";
            string ClassName() => r.Classes.FirstOrDefault(c => c.Id == f.ClassId)?.Name ?? "—";
            string BgName() => CharacterRules.BackgroundOf(f, r)?.Name ?? "—";
            Block(body, ctx, 0, "Класс, вид, предыстория", $"{ClassName()} · {RaceName()} · {BgName()}");
            Block(body, ctx, 3, "Характеристики", string.Join("   ",
                SheetMath.AbilityOrder().Select(id => $"{CardGrid.Short(id)} {d.Total.Get(id)}")));
            Block(body, ctx, 4, "Навыки", Join(d.Skills.Where(s => s.Proficient)
                .Select(s => s.Expertise ? s.Name + " (компетентность)" : s.Name)));
            Block(body, ctx, 5, "Владения и языки", Join(SheetMath.Grants(f, r)
                .Where(g => g.Kind == "language" || g.Kind == "tool").Select(g => g.Name)));
            var choices = SheetMath.ActiveChoices(f, r);
            if (choices.Count > 0)
                Block(body, ctx, 0, "Выборы особенностей", Join(choices.Select(c =>
                {
                    var opts = ChoiceOps.OptionsOf(c.Def, r);
                    return $"{c.Def.Name}: " + string.Join(", ", c.Values.Select(v => opts.FirstOrDefault(o => o.Id == v)?.Name ?? v));
                })));
            Block(body, ctx, 6, "Снаряжение", Join(WizardOps.StartingEquipment(f, r).Select(e => e.Name))
                + $" · {WizardOps.StartingGold(f, r)} зм");
            Block(body, ctx, 7, "Биография", string.IsNullOrWhiteSpace(f.Backstory) && string.IsNullOrEmpty(f.Alignment)
                ? "не заполнена — можно и потом" : "заполнена");
        }

        static string Join(IEnumerable<string> items)
        {
            var list = items.ToList();
            return list.Count == 0 ? "—" : string.Join(", ", list);
        }

        static Transform Grid(Transform body, int columns)
        {
            var row = new GameObject("Stats", typeof(RectTransform)).transform;
            row.SetParent(body, false);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 8f;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = true; h.childForceExpandHeight = true;
            return row;
        }

        static void Stat(Transform row, string label, string value, string hint)
        {
            var card = SoftUi.Card(row, ThemeRole.Panel2);
            var v = card.GetComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(8, 8, 8, 8);
            v.spacing = 2f;
            var le = SoftUi.LayoutOf(card.gameObject);
            le.flexibleWidth = 1f; le.minWidth = 0f;
            SoftUi.Label(card, label, SoftMetrics.CaptionSize, ThemeRole.Mut, bold: true, anchor: TextAnchor.MiddleCenter);
            SoftUi.Label(card, value, 22, ThemeRole.Txt, bold: true, anchor: TextAnchor.MiddleCenter);
            // Карточка — не кнопка; подсказке нужен приёмник лучей.
            var img = card.GetComponent<Image>();
            if (img != null) img.raycastTarget = true;
            SoftUi.Hint(card, hint);
        }

        static void Block(Transform body, WizardContext ctx, int step, string title, string text)
        {
            var b = SoftUi.ListRow(body, title, text, () => ctx.GoTo(step));
            SoftUi.Hint(b, $"Изменить — шаг «{WizardFlow.Names[step]}»");
        }
    }
}
