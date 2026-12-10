using System.Collections.Generic;
using System.Linq;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>«Быстрый старт»: применить готового героя. Механика (класс, вид, предыстория,
    /// характеристики, навыки, языки, выборы, снаряжение) заменяется целиком — без хвостов прежнего;
    /// личность (имя, портрет, внешность, характер, история, мировоззрение) и уровень не трогаются.</summary>
    public static class PresetOps
    {
        public static bool IsBlank(CharacterFile f)
            => f == null || (string.IsNullOrEmpty(f.ClassId) && string.IsNullOrEmpty(f.RaceId) && string.IsNullOrEmpty(f.BackgroundId));

        public static bool Apply(CharacterFile f, RulesData r, string presetId)
        {
            var p = ChoiceOps.Safe(r?.Presets).FirstOrDefault(x => x.Id == presetId);
            if (f == null || p == null) return false;

            f.CustomRace = null;
            f.CustomBackground = null;
            WizardOps.ApplyClassChange(f, r, p.ClassId);
            WizardOps.ApplyRaceChange(f, r, p.RaceId);
            WizardOps.ApplyBackgroundChange(f, r, p.BackgroundId);

            f.Choices = new Dictionary<string, List<string>>();
            foreach (var kv in p.Choices ?? new Dictionary<string, List<string>>())
                f.Choices[kv.Key] = new List<string>(ChoiceOps.Safe(kv.Value));
            f.SkillIds = new List<string>(ChoiceOps.Safe(p.SkillIds));
            f.ExpertiseIds = new List<string>(ChoiceOps.Safe(p.ExpertiseIds));
            f.Languages = new List<string>(ChoiceOps.Safe(p.Languages));

            f.AbilityMethod = AbilityOps.Array;
            f.RolledValues = new List<int>();
            foreach (var id in SheetMath.AbilityOrder())
            {
                int v = p.Abilities != null && p.Abilities.TryGetValue(id, out var x) ? x : 0;
                f.Base.Add(id, v - f.Base.Get(id));
            }
            AbilityOps.SetBackgroundBumps(f, CharacterRules.BackgroundOf(f, r), p.Plus2, p.Plus1);

            f.EquipmentChoice = new Dictionary<string, string>();
            f.Equipment = new List<string>();
            WizardOps.ResetEquipment(f, r);
            return true;
        }
    }
}
