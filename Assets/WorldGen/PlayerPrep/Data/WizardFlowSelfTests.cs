using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Поток мастера: что не выбрано на шаге и куда пускает полоса шагов.</summary>
    public class WizardFlowSelfTests : MonoBehaviour
    {
        static RulesData World()
        {
            var r = new RulesData { Id = "t", Title = "т", Attribution = "CC" };
            r.Skills.Add(new SkillDef { Id = "athletics", Name = "Атлетика", AbilityId = "str" });
            r.Skills.Add(new SkillDef { Id = "stealth", Name = "Скрытность", AbilityId = "dex" });
            r.Feats.Add(new FeatDef { Id = "defense", Name = "Оборона", Category = "fighting-style" });
            r.Feats.Add(new FeatDef { Id = "alert", Name = "Бдительный", Category = "origin" });
            r.Tools = new List<ToolDef> {
                new ToolDef { Id = "lute", Name = "Лютня", Group = "music" },
                new ToolDef { Id = "flute", Name = "Флейта", Group = "music" },
                new ToolDef { Id = "drum", Name = "Барабан", Group = "music" } };
            ClassDef Cls(string id, string name) { var c = new ClassDef { Id = id, Name = name, HitDie = "d8" };
                for (int lv = 1; lv <= 20; lv++) c.Levels.Add(new ClassLevel { Level = lv }); return c; }
            var fighter = Cls("fighter", "Воин");
            fighter.Choices.Add(new ChoiceDef { Id = "fighting-style", Name = "Боевой стиль", Grants = "feat",
                FromFeatCategory = "fighting-style" });
            var bard = Cls("bard", "Бард");
            bard.Choices.Add(new ChoiceDef { Id = "bard-instruments", Name = "Музыкальные инструменты",
                Grants = "tool", Count = 3, FromToolGroups = { "music" } });
            r.Classes.Add(fighter); r.Classes.Add(bard); r.Classes.Add(Cls("rogue", "Плут"));
            r.Races.Add(new RaceDef { Id = "dwarf", Name = "Дварф", Speed = 30 });
            r.Backgrounds.Add(new BackgroundDef { Id = "soldier", Name = "Солдат", OriginFeatId = "alert",
                AbilityChoices = { "str", "dex", "con" }, SkillIds = { "athletics", "stealth" } });
            return r;
        }

        static string J(List<string> l) => "[" + string.Join(", ", l) + "]";

        [ContextMenu("Self-Test: поток — выбранный класс без стиля неполон")]
        public void SelfTestMissingClassChoice()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "fighter" };
            var before = WizardFlow.Missing(f, r, 0);
            f.Choices["fighting-style"] = new List<string> { "defense" };
            var after = WizardFlow.Missing(f, r, 0);
            var none = WizardFlow.Missing(new CharacterFile { RulesId = "t" }, r, 0);
            bool ok = before.SequenceEqual(new[] { "боевой стиль" }) && after.Count == 0 && none.SequenceEqual(new[] { "класс" });
            if (!ok) Debug.LogError($"FAIL класс: до {J(before)}, после {J(after)}, без класса {J(none)}");
            Done(ok);
        }

        [ContextMenu("Self-Test: поток — выбор на несколько считается по числу")]
        public void SelfTestMissingCountedChoice()
        {
            var f = new CharacterFile { RulesId = "t", ClassId = "bard" };
            f.Choices["bard-instruments"] = new List<string> { "lute", "flute" };
            var m = WizardFlow.Missing(f, World(), 0);
            bool ok = m.Contains("музыкальные инструменты");
            if (!ok) Debug.LogError("FAIL выбор на 3: " + J(m));
            Done(ok);
        }

        [ContextMenu("Self-Test: поток — своя предыстория перечисляет пустые поля")]
        public void SelfTestMissingCustomBackgroundFields()
        {
            var f = new CharacterFile { RulesId = "t", BackgroundId = CharacterRules.CustomId,
                CustomBackground = new CustomBackground { Name = "Пастух", SkillIds = { "athletics" } } };
            var m = WizardFlow.Missing(f, World(), 2);
            var expected = new[] { "три характеристики", "два навыка", "инструмент", "черта происхождения" };
            bool ok = expected.All(m.Contains) && !m.Contains("название предыстории") && !m.Contains("предыстория");
            if (!ok) Debug.LogError("FAIL своя предыстория: " + J(m));
            Done(ok);
        }

        [ContextMenu("Self-Test: поток — характеристики и прибавки")]
        public void SelfTestMissingAbilities()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", BackgroundId = "soldier",
                Base = new AbilityScores { Str = 15, Dex = 14, Con = 13, Int = 12, Wis = 10, Cha = 0 } };
            var m1 = WizardFlow.Missing(f, r, 3);
            f.Base.Cha = 8;
            f.Bumps.Add(new AbilityBump { Source = "background", AbilityId = "str", Amount = 2 });
            var m2 = WizardFlow.Missing(f, r, 3);
            bool ok = m1.Contains("все шесть характеристик") && m2.SequenceEqual(new[] { "прибавки предыстории" });
            if (!ok) Debug.LogError($"FAIL характеристики: {J(m1)} / {J(m2)}");
            Done(ok);
        }

        [ContextMenu("Self-Test: поток — дальше первого незаполненного шага не пускает")]
        public void SelfTestFirstIncompleteBlocksJump()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "rogue" };
            bool ok = WizardFlow.FirstIncomplete(f, r) == 1 && !WizardFlow.CanOpen(f, r, 3)
                   && WizardFlow.CanOpen(f, r, 0) && WizardFlow.CanOpen(f, r, 1);
            if (!ok) Debug.LogError($"FAIL прыжок: первый незаполненный {WizardFlow.FirstIncomplete(f, r)}");
            Done(ok);
        }

        [ContextMenu("Self-Test: смена класса называет снимаемый боевой стиль")]
        public void SelfTestDescribeClassChangeNamesStyle()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "fighter" };
            f.Choices["fighting-style"] = new List<string> { "defense" };
            var losses = WizardOps.DescribeClassChange(f, r, "rogue");
            bool ok = losses.Any(l => l.Contains("Боевой стиль") && l.Contains("Оборона"));
            if (!ok) Debug.LogError("FAIL потери: " + J(losses));
            Done(ok);
        }

        [ContextMenu("Self-Test: поток — шаги 5–9")]
        public void SelfTestMissingLaterSteps()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "rogue" };
            r.Classes.First(c => c.Id == "rogue").SkillPickCount = 1;
            r.Classes.First(c => c.Id == "rogue").SkillChoices.Add("stealth");
            r.Languages = new List<LanguageDef> { new LanguageDef { Id = "common", Name = "Общий" },
                new LanguageDef { Id = "elvish", Name = "Эльфийский" }, new LanguageDef { Id = "giant", Name = "Великаний" } };
            var m4 = WizardFlow.Missing(f, r, 4); var m5 = WizardFlow.Missing(f, r, 5);
            var m6 = WizardFlow.Missing(f, r, 6); var m7 = WizardFlow.Missing(f, r, 7); var m8 = WizardFlow.Missing(f, r, 8);
            f.SkillIds.Add("stealth"); f.Languages.AddRange(new[] { "elvish", "giant" }); f.Name = "Ива";
            bool ok = m4.Contains("навыки класса") && m5.Contains("языки") && m6.Count == 0 && m7.Count == 0
                   && m8.Contains("имя") && WizardFlow.Missing(f, r, 4).Count == 0 && WizardFlow.Missing(f, r, 5).Count == 0
                   && WizardFlow.Missing(f, r, 8).Count == 0;
            if (!ok) Debug.LogError($"FAIL шаги 5–9: {J(m4)} {J(m5)} {J(m6)} {J(m7)} {J(m8)}");
            Done(ok);
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
