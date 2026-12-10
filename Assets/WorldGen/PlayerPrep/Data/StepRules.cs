using System.Collections.Generic;
using System.Linq;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Правила шагов «Навыки» и «Владения и языки»: что уже получено, что можно выбрать,
    /// сколько осталось. Навык, который дал вид или предыстория, в выбор класса не засчитывается:
    /// второй раз владеть им нельзя, и такой выбор «пропал бы впустую».</summary>
    public static class StepRules
    {
        const string ClassSource = "класс";

        static List<string> Sources(Grant g) =>
            g.Source.Split(new[] { " и " }, System.StringSplitOptions.None).ToList();

        /// <summary>Grants вида kind, у которых после вычёркивания источника excludeSource что-то осталось.
        /// Source у результата — оставшиеся источники через ", ".</summary>
        public static List<Grant> GrantedExcept(CharacterFile f, RulesData r, string kind, string excludeSource)
        {
            var result = new List<Grant>();
            if (f == null || r == null) return result;
            foreach (var g in SheetMath.Grants(f, r).Where(g => g.Kind == kind))
            {
                var rest = Sources(g).Where(s => s != excludeSource).ToList();
                if (rest.Count > 0)
                    result.Add(new Grant { Kind = g.Kind, Id = g.Id, Name = g.Name, Source = string.Join(", ", rest) });
            }
            return result;
        }

        public static bool SkillGrantedElsewhere(CharacterFile f, RulesData r, string skillId)
            => GrantedExcept(f, r, "skill", ClassSource).Any(g => g.Id == skillId);

        static ClassDef ClassOf(CharacterFile f, RulesData r) => r?.Classes.FirstOrDefault(c => c.Id == f?.ClassId);

        static int CountedClassSkills(CharacterFile f, RulesData r, ClassDef cls)
        {
            var elsewhere = new HashSet<string>(GrantedExcept(f, r, "skill", ClassSource).Select(g => g.Id));
            return f.SkillIds.Count(id => cls.SkillChoices.Contains(id) && !elsewhere.Contains(id));
        }

        public static int ClassSkillPicksLeft(CharacterFile f, RulesData r)
        {
            var cls = ClassOf(f, r);
            if (cls == null) return 0;
            return System.Math.Max(0, cls.SkillPickCount - CountedClassSkills(f, r, cls));
        }

        /// <summary>Выбрать/снять навык класса. Снятый навык уносит компетентность на нём, если
        /// владеть им больше неоткуда.</summary>
        public static bool ToggleClassSkill(CharacterFile f, RulesData r, string skillId)
        {
            var cls = ClassOf(f, r);
            if (cls == null) return false;
            if (f.SkillIds.Contains(skillId))
            {
                f.SkillIds.Remove(skillId);
                if (!SheetMath.ProficientSkillIds(f, r).Contains(skillId)) f.ExpertiseIds.Remove(skillId);
                return true;
            }
            if (!cls.SkillChoices.Contains(skillId) || SkillGrantedElsewhere(f, r, skillId)) return false;
            if (ClassSkillPicksLeft(f, r) <= 0) return false;
            f.SkillIds.Add(skillId);
            return true;
        }

        public static int ExpertisePicksLeft(CharacterFile f, RulesData r)
        {
            var cls = ClassOf(f, r);
            if (cls == null) return 0;
            return System.Math.Max(0, cls.ExpertisePicksAt(f.Level) - SheetMath.ExpertiseChosenIds(f, r, cls).Count);
        }

        public static bool ToggleExpertise(CharacterFile f, RulesData r, string skillId)
        {
            var cls = ClassOf(f, r);
            if (cls == null) return false;
            if (f.ExpertiseIds.Contains(skillId)) { f.ExpertiseIds.Remove(skillId); return true; }
            if (!SheetMath.ExpertiseEligibleIds(f, r, cls).Contains(skillId)) return false;
            if (ExpertisePicksLeft(f, r) <= 0) return false;
            f.ExpertiseIds.Add(skillId);
            return true;
        }

        /// <summary>Языки на выбор: всё, кроме Общего (он у всех) и языков, которые даёт вид.</summary>
        public static List<LanguageDef> LanguageOffer(CharacterFile f, RulesData r)
        {
            var race = CharacterRules.RaceOf(f, r);
            var own = new HashSet<string>(ChoiceOps.Safe(race?.LanguageIds)) { "common" };
            return ChoiceOps.Safe(r?.Languages).Where(l => !own.Contains(l.Id)).ToList();
        }

        public static int LanguagePicksLeft(CharacterFile f, RulesData r)
        {
            if (f == null) return 0;
            var offer = new HashSet<string>(LanguageOffer(f, r).Select(l => l.Id));
            return System.Math.Max(0, SheetMath.LanguagePicks - f.Languages.Distinct().Count(offer.Contains));
        }

        public static bool ToggleLanguage(CharacterFile f, RulesData r, string languageId)
        {
            if (f == null) return false;
            if (f.Languages.Contains(languageId)) { f.Languages.Remove(languageId); return true; }
            if (LanguageOffer(f, r).All(l => l.Id != languageId) || LanguagePicksLeft(f, r) <= 0) return false;
            f.Languages.Add(languageId);
            return true;
        }
    }
}
