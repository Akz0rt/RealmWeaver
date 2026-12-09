using System.Collections.Generic;
using System.Linq;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Одна полученная вещь: навык, язык, инструмент, черта, владение доспехами/оружием или
    /// описательный выбор («Эльфийская линия: Лесной эльф»). Kind: "skill" | "language" | "tool" |
    /// "feat" | "armor" | "weapon" | "option".</summary>
    public class Grant
    {
        public string Kind, Id, Name, Source;
    }

    public static partial class SheetMath
    {
        /// <summary>Сколько языков игрок выбирает сам, сверх Общего (правила 2024).</summary>
        public const int LanguagePicks = 2;

        /// <summary>Выборы особенностей, действующие СЕЙЧАС: выборы нынешних класса, вида и
        /// предыстории, по которым в файле что-то выбрано. Значения, которых в вариантах нет, и
        /// выборы, которых у персонажа больше нет, сюда не попадают — даже если чистка ещё не прошла.</summary>
        public static List<(ChoiceDef Def, List<string> Values)> ActiveChoices(CharacterFile file, RulesData rules)
        {
            var result = new List<(ChoiceDef, List<string>)>();
            if (file?.Choices == null || rules == null) return result;
            foreach (var def in ChoiceDefsOf(file, rules))
            {
                if (!file.Choices.TryGetValue(def.Id, out var values) || values == null) continue;
                var legal = new HashSet<string>(ChoiceOps.OptionsOf(def, rules).Select(o => o.Id));
                var kept = values.Where(legal.Contains).Distinct().Take(System.Math.Max(1, def.Count)).ToList();
                if (kept.Count > 0) result.Add((def, kept));
            }
            return result;
        }

        /// <summary>Все выборы нынешних класса, вида и предыстории — сделанные или нет.</summary>
        public static List<ChoiceDef> ChoiceDefsOf(CharacterFile file, RulesData rules)
        {
            var defs = new List<ChoiceDef>();
            if (file == null || rules == null) return defs;
            var race = ChoiceOps.Safe(rules.Races).FirstOrDefault(x => x.Id == file.RaceId);
            var cls = ChoiceOps.Safe(rules.Classes).FirstOrDefault(c => c.Id == file.ClassId);
            var bg = ChoiceOps.Safe(rules.Backgrounds).FirstOrDefault(b => b.Id == file.BackgroundId);
            if (race != null) defs.AddRange(ChoiceOps.Safe(race.Choices));
            if (cls != null) defs.AddRange(ChoiceOps.Safe(cls.Choices));
            if (bg != null) defs.AddRange(ChoiceOps.Safe(bg.Choices));
            return defs;
        }

        /// <summary>Что персонаж получил и откуда. Одна вещь из двух источников — одна строка,
        /// источники через « и » в порядке: предыстория, класс, вид, выборы. Порядок строк —
        /// порядок показа.</summary>
        public static List<Grant> Grants(CharacterFile file, RulesData rules)
        {
            var result = new List<Grant>();
            if (file == null || rules == null) return result;
            var race = ChoiceOps.Safe(rules.Races).FirstOrDefault(x => x.Id == file.RaceId);
            var cls = ChoiceOps.Safe(rules.Classes).FirstOrDefault(c => c.Id == file.ClassId);
            var bg = ChoiceOps.Safe(rules.Backgrounds).FirstOrDefault(b => b.Id == file.BackgroundId);

            string SkillName(string id) => ChoiceOps.Safe(rules.Skills).FirstOrDefault(s => s.Id == id)?.Name ?? id;
            string FeatName(string id) => ChoiceOps.Safe(rules.Feats).FirstOrDefault(f => f.Id == id)?.Name ?? id;
            string ToolName(string id) => ChoiceOps.Safe(rules.Tools).FirstOrDefault(t => t.Id == id)?.Name ?? id;
            string LangName(string id) => ChoiceOps.Safe(rules.Languages).FirstOrDefault(l => l.Id == id)?.Name ?? id;

            void Add(string kind, string id, string name, string source)
            {
                if (string.IsNullOrEmpty(id)) return;
                var same = result.FirstOrDefault(g => g.Kind == kind && g.Id == id);
                if (same != null)
                {
                    if (!same.Source.Split(new[] { " и " }, System.StringSplitOptions.None).Contains(source))
                        same.Source += " и " + source;
                    return;
                }
                result.Add(new Grant { Kind = kind, Id = id, Name = name, Source = source });
            }

            // Навыки
            if (bg != null) foreach (var id in ChoiceOps.Safe(bg.SkillIds)) Add("skill", id, SkillName(id), "предыстория");
            foreach (var id in ChoiceOps.Safe(file.SkillIds)) Add("skill", id, SkillName(id), "класс");

            // Языки
            Add("language", "common", LangName("common") == "common" ? "Общий" : LangName("common"), "все");
            if (race != null) foreach (var id in ChoiceOps.Safe(race.LanguageIds)) Add("language", id, LangName(id), "вид");
            foreach (var id in ChoiceOps.Safe(file.Languages)) Add("language", id, LangName(id), "выбор");

            // Инструменты
            if (bg != null) foreach (var id in ChoiceOps.Safe(bg.ToolIds)) Add("tool", id, ToolName(id), "предыстория");
            if (cls != null) foreach (var id in ChoiceOps.Safe(cls.ToolIds)) Add("tool", id, ToolName(id), "класс");

            // Черты и владения класса
            if (bg != null) Add("feat", bg.OriginFeatId, FeatName(bg.OriginFeatId), "предыстория");
            if (cls != null && !string.IsNullOrEmpty(cls.ArmorTraining)) Add("armor", cls.Id, cls.ArmorTraining, "класс");
            if (cls != null && !string.IsNullOrEmpty(cls.WeaponTraining)) Add("weapon", cls.Id, cls.WeaponTraining, "класс");

            // Выборы особенностей
            foreach (var (def, values) in ActiveChoices(file, rules))
            {
                string source = "выбор: " + def.Name;
                var options = ChoiceOps.OptionsOf(def, rules);
                foreach (var v in values)
                {
                    string name = options.FirstOrDefault(o => o.Id == v)?.Name ?? v;
                    switch (def.Grants)
                    {
                        case "skill": Add("skill", v, SkillName(v), source); break;
                        case "feat": Add("feat", v, FeatName(v), source); break;
                        case "tool": Add("tool", v, ToolName(v), source); break;
                        default: Add("option", def.Id + ":" + v, def.Name + ": " + name, "выбор"); break;
                    }
                }
            }
            return result;
        }

        /// <summary>Навыки, которыми персонаж владеет благодаря выборам особенностей (Grants == "skill").</summary>
        public static List<string> ChoiceSkillIds(CharacterFile file, RulesData rules)
            => ActiveChoices(file, rules).Where(c => c.Def.Grants == "skill").SelectMany(c => c.Values).ToList();
    }
}
