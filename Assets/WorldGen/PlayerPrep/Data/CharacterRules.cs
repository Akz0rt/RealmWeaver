using System.Collections.Generic;
using System.Linq;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Вид и предыстория ПЕРСОНАЖА: справочные — из справочника, «Свой вариант» (Id ==
    /// "custom") — собранные из CustomRace/CustomBackground файла. Единственная дверь, через которую
    /// лист, мастер и «что получено» узнают вид и предысторию: иначе своя предыстория считалась бы
    /// пустой в одном месте и полной в другом.</summary>
    public static class CharacterRules
    {
        public const string CustomId = "custom";

        public static RaceDef RaceOf(CharacterFile f, RulesData r)
        {
            if (f == null) return null;
            if (f.RaceId == CustomId)
            {
                var c = f.CustomRace ?? new CustomRace();
                var race = new RaceDef
                {
                    Id = CustomId, Name = string.IsNullOrWhiteSpace(c.Name) ? "Свой вид" : c.Name,
                    Speed = c.Speed, Size = c.Size
                };
                if (!string.IsNullOrWhiteSpace(c.Traits))
                    race.Traits.Add(new FeatureRef { Id = "custom-traits", Name = "Особенности", Text = c.Traits });
                return race;
            }
            return r == null ? null : ChoiceOps.Safe(r.Races).FirstOrDefault(x => x.Id == f.RaceId);
        }

        public static BackgroundDef BackgroundOf(CharacterFile f, RulesData r)
            => f == null ? null : BackgroundById(f, r, f.BackgroundId);

        /// <summary>Предыстория по Id — для смены предыстории, когда в файле ещё старая.</summary>
        public static BackgroundDef BackgroundById(CharacterFile f, RulesData r, string id)
        {
            if (id == CustomId)
            {
                var c = f?.CustomBackground ?? new CustomBackground();
                return new BackgroundDef
                {
                    Id = CustomId, Name = string.IsNullOrWhiteSpace(c.Name) ? "Своя предыстория" : c.Name,
                    AbilityChoices = new List<string>(ChoiceOps.Safe(c.AbilityChoices)),
                    SkillIds = new List<string>(ChoiceOps.Safe(c.SkillIds)),
                    OriginFeatId = c.OriginFeatId,
                    ToolIds = string.IsNullOrEmpty(c.ToolId) ? new List<string>() : new List<string> { c.ToolId },
                    EquipmentOptions = new List<EquipmentOptionDef>
                    {
                        // Своей предыстории готового набора нет: единственный вариант — 50 зм на покупки.
                        // Он под id «A», потому что «A» выбран по умолчанию (EquipmentChoiceOf).
                        new EquipmentOptionDef { Id = "A", Gold = 50 },
                    }
                };
            }
            return r == null ? null : ChoiceOps.Safe(r.Backgrounds).FirstOrDefault(b => b.Id == id);
        }
    }
}
