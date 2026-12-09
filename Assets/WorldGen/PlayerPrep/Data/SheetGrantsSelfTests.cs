using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>«Что персонаж получил и откуда» (SheetMath.Grants) и чистка выборов при смене класса,
    /// вида и предыстории (WizardOps.PruneChoices и зовущие).</summary>
    public class SheetGrantsSelfTests : MonoBehaviour
    {
        static RulesData World()
        {
            var r = new RulesData { Id = "t", Title = "т", Attribution = "CC" };
            foreach (var (id, name) in new[] { ("perception", "Восприятие"), ("athletics", "Атлетика"),
                                               ("insight", "Проницательность"), ("survival", "Выживание") })
                r.Skills.Add(new SkillDef { Id = id, Name = name, AbilityId = "wis" });
            r.Feats.Add(new FeatDef { Id = "defense", Name = "Оборона", Category = "fighting-style" });
            r.Feats.Add(new FeatDef { Id = "alert", Name = "Бдительный", Category = "origin" });
            r.Languages = new List<LanguageDef> { new LanguageDef { Id = "common", Name = "Общий" },
                                                  new LanguageDef { Id = "elvish", Name = "Эльфийский" } };
            r.Tools = new List<ToolDef> { new ToolDef { Id = "dice-set", Name = "Кости", Group = "gaming" } };
            r.Races.Add(new RaceDef { Id = "elf", Name = "Эльф", Speed = 30, Choices = {
                new ChoiceDef { Id = "elven-lineage", Name = "Эльфийская линия",
                    Options = { new ChoiceOption { Id = "wood-elf", Name = "Лесной эльф" } } },
                new ChoiceDef { Id = "keen-senses", Name = "Острые чувства", Grants = "skill",
                    FromSkills = { "perception", "survival", "athletics" } } } });
            r.Races.Add(new RaceDef { Id = "dwarf", Name = "Дварф", Speed = 30 });
            r.Classes.Add(new ClassDef { Id = "warrior", Name = "Воин", HitDie = "d10",
                ArmorTraining = "Все доспехи", WeaponTraining = "Всё оружие",
                SkillChoices = { "perception", "survival", "insight" }, SkillPickCount = 2,
                Choices = { new ChoiceDef { Id = "fighting-style", Name = "Боевой стиль", Grants = "feat",
                                            FromFeatCategory = "fighting-style" } } });
            r.Classes.Add(new ClassDef { Id = "rogue", Name = "Плут", HitDie = "d8",
                SkillChoices = { "perception", "insight" }, SkillPickCount = 2 });
            r.Backgrounds.Add(new BackgroundDef { Id = "soldier", Name = "Солдат", OriginFeatId = "alert",
                SkillIds = { "athletics", "insight" },
                Choices = { new ChoiceDef { Id = "soldier-gaming", Name = "Игровой набор", Grants = "tool",
                                            FromToolGroups = { "gaming" } } } });
            return r;
        }

        static CharacterFile Hero()
        {
            var f = new CharacterFile { RulesId = "t", RaceId = "elf", ClassId = "warrior", BackgroundId = "soldier" };
            f.Choices["elven-lineage"] = new List<string> { "wood-elf" };
            f.Choices["keen-senses"] = new List<string> { "perception" };
            f.Choices["fighting-style"] = new List<string> { "defense" };
            f.Choices["soldier-gaming"] = new List<string> { "dice-set" };
            f.SkillIds.Add("survival");
            f.Languages.Add("elvish");
            return f;
        }

        static string Dump(List<Grant> g) => string.Join("; ", g.Select(x => $"{x.Kind}:{x.Id}:{x.Name}:{x.Source}"));

        static bool Has(List<Grant> g, string kind, string id, string source)
            => g.Any(x => x.Kind == kind && x.Id == id && x.Source == source);

        [ContextMenu("Self-Test: получено — каждый источник подписан")]
        public void SelfTestGrantsSources()
        {
            var g = SheetMath.Grants(Hero(), World());
            bool ok = Has(g, "skill", "perception", "выбор: Острые чувства")
                   && Has(g, "skill", "athletics", "предыстория")
                   && Has(g, "skill", "survival", "класс")
                   && Has(g, "feat", "defense", "выбор: Боевой стиль")
                   && Has(g, "feat", "alert", "предыстория")
                   && Has(g, "language", "common", "все")
                   && Has(g, "language", "elvish", "выбор")
                   && Has(g, "tool", "dice-set", "выбор: Игровой набор")
                   && Has(g, "armor", "warrior", "класс")
                   && g.Any(x => x.Kind == "option" && x.Name.Contains("Эльфийская линия") && x.Name.Contains("Лесной эльф"));
            if (!ok) Debug.LogError("FAIL источники: " + Dump(g));
            Done(ok);
        }

        [ContextMenu("Self-Test: получено — совпадение двух источников — одна строка")]
        public void SelfTestGrantsDuplicateMerged()
        {
            var f = Hero();
            f.Choices["keen-senses"] = new List<string> { "athletics" };   // и у Солдата атлетика
            var g = SheetMath.Grants(f, World());
            var rows = g.Where(x => x.Kind == "skill" && x.Id == "athletics").ToList();
            bool ok = rows.Count == 1 && rows[0].Source == "предыстория и выбор: Острые чувства";
            if (!ok) Debug.LogError("FAIL дубль: " + Dump(rows));
            Done(ok);
        }

        [ContextMenu("Self-Test: навык из выбора — это владение")]
        public void SelfTestChoiceSkillIsProficient()
        {
            var prof = SheetMath.ProficientSkillIds(Hero(), World());
            bool ok = prof.Contains("perception") && prof.Contains("survival") && prof.Contains("athletics")
                   && prof.Count == prof.Distinct().Count();
            if (!ok) Debug.LogError("FAIL владение из выбора: " + string.Join(",", prof));
            Done(ok);
        }

        [ContextMenu("Self-Test: лист показывает навык из выбора владением")]
        public void SelfTestSheetShowsChoiceSkillProficient()
        {
            // Мутант: лист складывает владение сам из SkillIds и предыстории (как было), минуя выборы —
            // эльфийское «Восприятие» на листе без владения, хотя мастер его выдал.
            var r = World();
            for (int lv = 1; lv <= 20; lv++) r.Classes[0].Levels.Add(new ClassLevel { Level = lv });
            var d = SheetMath.Compute(Hero(), r);
            var line = d.Skills.FirstOrDefault(s => s.SkillId == "perception");
            bool ok = line != null && line.Proficient;
            if (!ok) Debug.LogError("FAIL лист: Восприятие из выбора без владения");
            Done(ok);
        }

        [ContextMenu("Self-Test: смена класса снимает боевой стиль")]
        public void SelfTestClassChangePrunesStyle()
        {
            var f = Hero(); var r = World();
            WizardOps.ApplyClassChange(f, r, "rogue");
            bool ok = !f.Choices.ContainsKey("fighting-style") && f.Choices.ContainsKey("keen-senses")
                   && f.Choices.ContainsKey("soldier-gaming");
            if (!ok) Debug.LogError("FAIL смена класса: ключи " + string.Join(",", f.Choices.Keys));
            Done(ok);
        }

        [ContextMenu("Self-Test: смена вида снимает выборы вида, языки не трогает")]
        public void SelfTestRaceChangePrunesLineage()
        {
            var f = Hero(); var r = World();
            WizardOps.ApplyRaceChange(f, r, "dwarf");
            bool ok = f.RaceId == "dwarf" && !f.Choices.ContainsKey("elven-lineage") && !f.Choices.ContainsKey("keen-senses")
                   && f.Choices.ContainsKey("fighting-style") && f.Languages.SequenceEqual(new[] { "elvish" });
            if (!ok) Debug.LogError("FAIL смена вида: ключи " + string.Join(",", f.Choices.Keys));
            Done(ok);
        }

        [ContextMenu("Self-Test: смена предыстории снимает её выбор")]
        public void SelfTestBackgroundChangePrunesChoice()
        {
            var f = Hero(); var r = World();
            r.Backgrounds.Add(new BackgroundDef { Id = "sage", Name = "Мудрец", OriginFeatId = "alert",
                SkillIds = { "insight", "survival" } });
            WizardOps.ApplyBackgroundChange(f, r, "sage");
            bool ok = !f.Choices.ContainsKey("soldier-gaming") && f.Choices.ContainsKey("fighting-style");
            if (!ok) Debug.LogError("FAIL смена предыстории: ключи " + string.Join(",", f.Choices.Keys));
            Done(ok);
        }

        [ContextMenu("Self-Test: чистка убирает несуществующий вариант и лишнее сверх числа")]
        public void SelfTestPruneDropsUnknownValue()
        {
            var f = Hero(); var r = World();
            f.Choices["fighting-style"] = new List<string> { "bogus" };
            f.Choices["keen-senses"] = new List<string> { "perception", "survival" };   // Count = 1
            WizardOps.PruneChoices(f, r);
            bool ok = !f.Choices.ContainsKey("fighting-style")
                   && f.Choices["keen-senses"].SequenceEqual(new[] { "perception" });
            if (!ok) Debug.LogError("FAIL чистка: " + string.Join("; ", f.Choices.Select(kv => kv.Key + "=" + string.Join(",", kv.Value))));
            Done(ok);
        }

        [ContextMenu("Self-Test: получено — справочник без данных мастера не роняет")]
        public void SelfTestGrantsNullTolerant()
        {
            var r = World();
            r.Languages = null; r.Tools = null;
            foreach (var c in r.Classes) { c.Choices = null; c.ToolIds = null; }
            foreach (var x in r.Races) { x.Choices = null; x.LanguageIds = null; }
            foreach (var b in r.Backgrounds) { b.Choices = null; b.ToolIds = null; }
            var f = Hero(); f.Choices = null; f.Languages = null;
            List<Grant> g;
            try { g = SheetMath.Grants(f, r); }
            catch (Exception e) { Debug.LogError("FAIL null: бросило " + e.GetType().Name + ": " + e.Message); return; }
            bool ok = Has(g, "language", "common", "все") && Has(g, "skill", "athletics", "предыстория");
            if (!ok) Debug.LogError("FAIL null: " + Dump(g));
            Done(ok);
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
