using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>«Свой вариант» вида и предыстории: лист считает их так же, как справочные.</summary>
    public class CharacterRulesSelfTests : MonoBehaviour
    {
        // Плут из Fixtures с предысторией «своя»: навыки, которых нет у справочного Солдата фикстуры.
        static CharacterFile WithCustomBackground()
        {
            var f = Fixtures.Character();
            f.BackgroundId = CharacterRules.CustomId;
            f.CustomBackground = new CustomBackground
            {
                Name = "Пастух", AbilityChoices = { "str", "con", "wis" },
                SkillIds = { "athletics", "arcana" }, ToolId = "flute", OriginFeatId = "alert"
            };
            return f;
        }

        [ContextMenu("Self-Test: своя предыстория — её навыки во владении")]
        public void SelfTestCustomBackgroundSkillsAreProficient()
        {
            var f = WithCustomBackground(); f.SkillIds.Clear();
            var prof = SheetMath.ProficientSkillIds(f, Fixtures.Rules());
            bool ok = prof.Contains("athletics") && prof.Contains("arcana");
            if (!ok) Debug.LogError("FAIL своя предыстория, навыки: " + string.Join(",", prof));
            Done(ok);
        }

        [ContextMenu("Self-Test: своя предыстория — прибавки проверяются по её трём характеристикам")]
        public void SelfTestCustomBackgroundBumpsValid()
        {
            var f = WithCustomBackground();          // прибавки фикстуры: +2 str, +1 con — обе разрешены
            var d = SheetMath.Compute(f, Fixtures.Rules());
            bool cleanOk = !d.Missing.Any(m => m.Contains("Прибавка положена")) && !d.Missing.Any(m => m.Contains("Предыстория не выбрана"));
            var bad = WithCustomBackground();
            bad.Bumps[0].AbilityId = "cha";
            var d2 = SheetMath.Compute(bad, Fixtures.Rules());
            bool badOk = d2.Missing.Any(m => m.Contains("Прибавка положена") && m.Contains("cha"));
            if (!cleanOk) Debug.LogError("FAIL своя предыстория, законные прибавки: " + string.Join("; ", d.Missing));
            if (!badOk) Debug.LogError("FAIL своя предыстория, прибавка в cha не поймана: " + string.Join("; ", d2.Missing));
            Done(cleanOk && badOk);
        }

        [ContextMenu("Self-Test: свой вид — скорость на листе")]
        public void SelfTestCustomRaceSpeedOnSheet()
        {
            var f = Fixtures.Character();
            f.RaceId = CharacterRules.CustomId;
            f.CustomRace = new CustomRace { Name = "Кентавр", Speed = 40, Size = "medium" };
            var d = SheetMath.Compute(f, Fixtures.Rules());
            bool ok = d.Speed == 40 && !d.Missing.Any(m => m.Contains("Вид не выбран"))
                   && !d.UnknownIds.Any(u => u.Contains("вид"));
            if (!ok) Debug.LogError($"FAIL свой вид: скорость {d.Speed}; {string.Join("; ", d.Missing)}; {string.Join("; ", d.UnknownIds)}");
            Done(ok);
        }

        [ContextMenu("Self-Test: своя предыстория — инструмент и черта в «получено»")]
        public void SelfTestCustomBackgroundGrants()
        {
            var g = SheetMath.Grants(WithCustomBackground(), Fixtures.Rules());
            bool ok = g.Any(x => x.Kind == "tool" && x.Id == "flute" && x.Source == "предыстория")
                   && g.Any(x => x.Kind == "feat" && x.Id == "alert" && x.Source == "предыстория");
            if (!ok) Debug.LogError("FAIL своя предыстория, получено: " + string.Join("; ", g.Select(x => $"{x.Kind}:{x.Id}:{x.Source}")));
            Done(ok);
        }

        [ContextMenu("Self-Test: свои вид и предыстория без заполненного объекта не падают")]
        public void SelfTestCustomNullObjects()
        {
            var f = Fixtures.Character();
            f.RaceId = CharacterRules.CustomId; f.CustomRace = null;
            f.BackgroundId = CharacterRules.CustomId; f.CustomBackground = null;
            var race = CharacterRules.RaceOf(f, Fixtures.Rules());
            var bg = CharacterRules.BackgroundOf(f, Fixtures.Rules());
            bool ok = race != null && race.Name == "Свой вид" && bg != null && bg.Name == "Своя предыстория"
                   && SheetMath.Compute(f, Fixtures.Rules()) != null;
            if (!ok) Debug.LogError("FAIL пустые свои вид/предыстория");
            Done(ok);
        }

        [ContextMenu("Self-Test: своя предыстория по умолчанию даёт 50 зм")]
        public void SelfTestCustomBackgroundDefaultGold()
        {
            var r = new RulesData { Id = "t", Title = "т", Attribution = "CC" };
            var f = new CharacterFile { RulesId = "t", BackgroundId = CharacterRules.CustomId,
                CustomBackground = new CustomBackground { Name = "Пастух" } };
            int gold = WizardOps.StartingGold(f, r);
            var options = ChoiceOps.EquipmentOptionsOf(CharacterRules.BackgroundOf(f, r));
            bool ok = gold == 50 && options.All(o => o.Items.Count > 0 || o.Gold > 0);
            if (!ok) Debug.LogError($"FAIL своя предыстория: золото {gold}, вариантов {options.Count}");
            Done(ok);
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
