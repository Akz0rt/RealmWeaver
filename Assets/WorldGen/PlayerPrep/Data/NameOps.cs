using System.Collections.Generic;
using System.Linq;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Кнопка «Случайное» у имени: имя из списка вида; у своего вида и у вида без
    /// списка — из всех списков сразу; справочник совсем без имён — «Безымянный».</summary>
    public static class NameOps
    {
        public static string Random(RulesData r, CharacterFile f, System.Random rng)
        {
            var lists = ChoiceOps.Safe(r?.NameLists);
            var own = lists.FirstOrDefault(n => n.RaceId == f?.RaceId);
            var pool = own != null && ChoiceOps.Safe(own.Names).Count > 0
                ? own.Names
                : lists.SelectMany(n => ChoiceOps.Safe(n.Names)).ToList();
            return pool.Count == 0 ? "Безымянный" : pool[rng.Next(pool.Count)];
        }
    }
}
