using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Правила шагов «Навыки» и «Владения и языки».</summary>
    public class StepRulesSelfTests : MonoBehaviour
    {
        static RulesData World()
        {
            var r = new RulesData { Id = "t", Title = "т", Attribution = "CC" };
            foreach (var (id, ab) in new[] { ("perception", "wis"), ("stealth", "dex"), ("athletics", "str"), ("arcana", "int") })
                r.Skills.Add(new SkillDef { Id = id, Name = id, AbilityId = ab });
            r.Languages = new List<LanguageDef> {
                new LanguageDef { Id = "common", Name = "Общий" }, new LanguageDef { Id = "dwarvish", Name = "Дварфийский" },
                new LanguageDef { Id = "elvish", Name = "Эльфийский" }, new LanguageDef { Id = "giant", Name = "Великаний" },
                new LanguageDef { Id = "abyssal", Name = "Бездны", Rare = true } };
            ClassDef Cls(string id) { var c = new ClassDef { Id = id, Name = id, HitDie = "d8", SkillPickCount = 2,
                    SkillChoices = { "perception", "stealth", "athletics" } };
                for (int lv = 1; lv <= 20; lv++) c.Levels.Add(new ClassLevel { Level = lv }); return c; }
            var rogue = Cls("rogue");
            rogue.ExpertiseGrants.Add(new ExpertiseGrant { Level = 1, PickCount = 2 });
            r.Classes.Add(Cls("fighter")); r.Classes.Add(rogue);
            var elf = new RaceDef { Id = "elf", Name = "Эльф", Speed = 30, LanguageIds = { "elvish" } };
            elf.Choices.Add(new ChoiceDef { Id = "keen-senses", Name = "Острые чувства", Grants = "skill", FromSkills = { "perception" } });
            r.Races.Add(elf);
            r.Races.Add(new RaceDef { Id = "dwarf", Name = "Дварф", Speed = 30, LanguageIds = { "dwarvish" } });
            return r;
        }

        static string J(IEnumerable<string> l) => "[" + string.Join(", ", l) + "]";

        [ContextMenu("Self-Test: навыки — дубль с видом не засчитывается")]
        public void SelfTestDuplicateClassSkillNotCounted()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "fighter", RaceId = "elf" };
            f.Choices["keen-senses"] = new List<string> { "perception" };
            bool cannotPick = !StepRules.ToggleClassSkill(f, r, "perception");
            f.SkillIds.AddRange(new[] { "perception", "stealth" });   // дубль, выбранный до вида
            int left = StepRules.ClassSkillPicksLeft(f, r);
            bool ok = cannotPick && left == 1 && StepRules.SkillGrantedElsewhere(f, r, "perception");
            if (!ok) Debug.LogError($"FAIL дубль: нельзя взять {cannotPick}, осталось {left}");
            Done(ok);
        }

        [ContextMenu("Self-Test: навыки — сверх числа не берётся")]
        public void SelfTestClassSkillLimit()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "fighter", SkillIds = { "perception", "stealth" } };
            bool third = StepRules.ToggleClassSkill(f, r, "athletics");
            bool foreign = StepRules.ToggleClassSkill(f, r, "arcana");
            bool ok = !third && !foreign && f.SkillIds.SequenceEqual(new[] { "perception", "stealth" })
                   && StepRules.ClassSkillPicksLeft(f, r) == 0;
            if (!ok) Debug.LogError("FAIL предел: " + J(f.SkillIds));
            Done(ok);
        }

        [ContextMenu("Self-Test: компетентность — только во владении")]
        public void SelfTestExpertiseFollowsProficiency()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "rogue" };
            StepRules.ToggleClassSkill(f, r, "stealth");
            int before = StepRules.ExpertisePicksLeft(f, r);
            bool onStealth = StepRules.ToggleExpertise(f, r, "stealth");
            bool onArcana = StepRules.ToggleExpertise(f, r, "arcana");
            int mid = StepRules.ExpertisePicksLeft(f, r);
            StepRules.ToggleClassSkill(f, r, "stealth");   // снять навык — уходит и компетентность
            int after = StepRules.ExpertisePicksLeft(f, r);
            bool ok = before == 2 && onStealth && !onArcana && mid == 1 && after == 2 && !f.ExpertiseIds.Contains("stealth");
            if (!ok) Debug.LogError($"FAIL компетентность: {before}/{onStealth}/{onArcana}/{mid}/{after} {J(f.ExpertiseIds)}");
            Done(ok);
        }

        [ContextMenu("Self-Test: языки — без общего и без языка вида")]
        public void SelfTestLanguageOfferSkipsRaceAndCommon()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", RaceId = "dwarf" };
            var offer = StepRules.LanguageOffer(f, r).Select(l => l.Id).ToList();
            bool a = StepRules.ToggleLanguage(f, r, "elvish");
            bool b = StepRules.ToggleLanguage(f, r, "abyssal");
            bool c = StepRules.ToggleLanguage(f, r, "giant");
            bool d = StepRules.ToggleLanguage(f, r, "dwarvish");
            bool ok = !offer.Contains("common") && !offer.Contains("dwarvish") && offer.Contains("abyssal")
                   && a && b && !c && !d && StepRules.LanguagePicksLeft(f, r) == 0;
            if (!ok) Debug.LogError($"FAIL языки: {J(offer)} {a}{b}{c}{d} {J(f.Languages)}");
            Done(ok);
        }

        [ContextMenu("Self-Test: языки — смена вида снимает язык, который вид даёт сам")]
        public void SelfTestRaceLanguageDropsFromPicks()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", RaceId = "elf", Languages = { "dwarvish", "giant" } };
            WizardOps.ApplyRaceChange(f, r, "dwarf");
            bool ok = f.Languages.SequenceEqual(new[] { "giant" }) && StepRules.LanguagePicksLeft(f, r) == 1;
            if (!ok) Debug.LogError("FAIL смена вида: " + J(f.Languages));
            Done(ok);
        }

        [ContextMenu("Self-Test: уже получено — без указанного источника")]
        public void SelfTestGrantedExcept()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "fighter", RaceId = "elf", SkillIds = { "stealth", "perception" } };
            f.Choices["keen-senses"] = new List<string> { "perception" };
            var g = StepRules.GrantedExcept(f, r, "skill", "класс");
            bool ok = g.Count == 1 && g[0].Id == "perception" && !g[0].Source.Contains("класс");
            if (!ok) Debug.LogError("FAIL уже получено: " + J(g.Select(x => x.Id + "/" + x.Source)));
            Done(ok);
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
