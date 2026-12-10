using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>«Быстрый старт»: готовый герой заменяет механику и не трогает личность.</summary>
    public class PresetOpsSelfTests : MonoBehaviour
    {
        static RulesData World()
        {
            var r = new RulesData { Id = "t", Title = "т", Attribution = "CC" };
            foreach (var (id, ab) in new[] { ("athletics", "str"), ("perception", "wis"), ("stealth", "dex"), ("history", "int") })
                r.Skills.Add(new SkillDef { Id = id, Name = id, AbilityId = ab });
            r.Feats.Add(new FeatDef { Id = "defense", Name = "Оборона", Category = "fighting-style" });
            r.Feats.Add(new FeatDef { Id = "alert", Name = "Бдительный", Category = "origin" });
            r.Languages = new List<LanguageDef> { new LanguageDef { Id = "common", Name = "Общий" },
                new LanguageDef { Id = "elvish", Name = "Эльфийский" }, new LanguageDef { Id = "giant", Name = "Великаний" },
                new LanguageDef { Id = "orc", Name = "Орочий" } };
            ClassDef Cls(string id) { var c = new ClassDef { Id = id, Name = id, HitDie = "d10", SkillPickCount = 2,
                    SkillChoices = { "athletics", "perception", "stealth" }, PrimaryAbilities = { "str" } };
                for (int lv = 1; lv <= 20; lv++) c.Levels.Add(new ClassLevel { Level = lv }); return c; }
            var fighter = Cls("fighter");
            fighter.Choices.Add(new ChoiceDef { Id = "fighting-style", Name = "Боевой стиль", Grants = "feat", FromFeatCategory = "fighting-style" });
            r.Classes.Add(fighter);
            var rogue = Cls("rogue");
            rogue.Choices.Add(new ChoiceDef { Id = "old-choice", Name = "Старый выбор", Options = { new ChoiceOption { Id = "x", Name = "x" } } });
            r.Classes.Add(rogue);
            r.Races.Add(new RaceDef { Id = "dwarf", Name = "Дварф", Speed = 30 });
            r.Races.Add(new RaceDef { Id = "elf", Name = "Эльф", Speed = 30, LanguageIds = { "elvish" } });
            r.Backgrounds.Add(new BackgroundDef { Id = "soldier", Name = "Солдат", OriginFeatId = "alert",
                AbilityChoices = { "str", "dex", "con" }, SkillIds = { "history", "stealth" } });
            r.Presets.Add(new PresetDef
            {
                Id = "p", Name = "Дварф-воин", Text = "Для первого ряда.", ClassId = "fighter", RaceId = "dwarf", BackgroundId = "soldier",
                Abilities = new Dictionary<string, int> { { "str", 15 }, { "con", 14 }, { "dex", 13 }, { "wis", 12 }, { "int", 10 }, { "cha", 8 } },
                Plus2 = "str", Plus1 = "con",
                SkillIds = { "athletics", "perception" }, Languages = { "giant", "orc" },
                Choices = new Dictionary<string, List<string>> { { "fighting-style", new List<string> { "defense" } } },
            });
            return r;
        }

        static string J(IEnumerable<string> l) => "[" + string.Join(", ", l) + "]";

        [ContextMenu("Self-Test: пресет — все шаги заполнены, кроме имени")]
        public void SelfTestApplyFillsEverything()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t" };
            bool applied = PresetOps.Apply(f, r, "p");
            var gaps = Enumerable.Range(0, 8).SelectMany(i => WizardFlow.Missing(f, r, i).Select(m => $"{i}:{m}")).ToList();
            bool ok = applied && gaps.Count == 0 && WizardFlow.Missing(f, r, 8).SequenceEqual(new[] { "имя" });
            if (!ok) Debug.LogError($"FAIL пресет на пустом: {applied} {J(gaps)}");
            Done(ok);
        }

        [ContextMenu("Self-Test: пресет — заменяет механику, не трогает личность")]
        public void SelfTestApplyReplacesMechanics()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "rogue", RaceId = "custom", BackgroundId = "soldier",
                CustomRace = new CustomRace { Name = "Кто-то" }, Name = "Ива", Backstory = "Сирота с юга.", Alignment = "cg",
                Languages = { "elvish" }, ExpertiseIds = { "stealth" } };
            f.Choices["old-choice"] = new List<string> { "x" };
            f.Bumps.Add(new AbilityBump { Source = "background", AbilityId = "cha", Amount = 2 });
            PresetOps.Apply(f, r, "p");
            var bumps = f.Bumps.Where(b => b.Source == "background").Select(b => b.AbilityId + b.Amount).OrderBy(x => x).ToList();
            bool ok = !f.Choices.ContainsKey("old-choice") && f.Choices["fighting-style"].SequenceEqual(new[] { "defense" })
                   && f.Languages.SequenceEqual(new[] { "giant", "orc" }) && f.ExpertiseIds.Count == 0
                   && f.CustomRace == null && f.RaceId == "dwarf" && bumps.SequenceEqual(new[] { "con1", "str2" })
                   && f.Name == "Ива" && f.Backstory == "Сирота с юга." && f.Alignment == "cg" && f.Base.Str == 15;
            if (!ok) Debug.LogError($"FAIL замена: выборы {J(f.Choices.Keys)}, языки {J(f.Languages)}, прибавки {J(bumps)}, имя {f.Name}");
            Done(ok);
        }

        [ContextMenu("Self-Test: пресет — неизвестный id не трогает файл")]
        public void SelfTestUnknownPresetNoop()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", ClassId = "rogue", Name = "Ива" };
            string before = CharacterSerializer.ToJson(f);
            bool applied = PresetOps.Apply(f, r, "nope");
            bool ok = !applied && CharacterSerializer.ToJson(f) == before && !PresetOps.IsBlank(f)
                   && PresetOps.IsBlank(new CharacterFile { Name = "Только имя" });
            if (!ok) Debug.LogError("FAIL неизвестный пресет изменил файл");
            Done(ok);
        }

        [ContextMenu("Self-Test: поставляемые герои — все 12 полные и честные")]
        public void SelfTestShippedPresetsAreComplete()
        {
            if (RulesTextSource.Provider == null) { Debug.LogError("FAIL пресеты: RulesTextSource.Provider не задан"); Done(false); return; }
            var r = RulesLoader.FromJson(RulesTextSource.Provider());
            var problems = new List<string>();
            var standard = string.Join(",", WizardOps.StandardArray.OrderBy(v => v));
            foreach (var p in r.Presets)
            {
                var f = new CharacterFile { RulesId = r.Id };
                if (!PresetOps.Apply(f, r, p.Id)) { problems.Add(p.Id + ": не применился"); continue; }
                for (int i = 0; i < 8; i++)
                    foreach (var m in WizardFlow.Missing(f, r, i)) problems.Add($"{p.Id}: шаг {i + 1} — {m}");
                var d = SheetMath.Compute(f, r);
                if (d.UnknownIds.Count > 0) problems.Add($"{p.Id}: неизвестно {J(d.UnknownIds)}");
                var values = string.Join(",", SheetMath.AbilityOrder().Select(id => f.Base.Get(id)).OrderBy(v => v));
                if (values != standard) problems.Add($"{p.Id}: числа {values}");
                if (string.IsNullOrWhiteSpace(p.Name) || string.IsNullOrWhiteSpace(p.Text)) problems.Add($"{p.Id}: нет названия или описания");
            }
            var classes = r.Presets.Select(p => p.ClassId).Distinct().Count();
            bool ok = problems.Count == 0 && r.Presets.Count == 12 && classes == 12 && r.Classes.Count == 12;
            if (!ok) Debug.LogError($"FAIL пресеты ({r.Presets.Count}, классов {classes}): " + string.Join("; ", problems));
            Done(ok);
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
