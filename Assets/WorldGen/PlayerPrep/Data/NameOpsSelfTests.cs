using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Случайное имя на шаге «Обзор».</summary>
    public class NameOpsSelfTests : MonoBehaviour
    {
        static RulesData World()
        {
            var r = new RulesData { Id = "t", Title = "т", Attribution = "CC" };
            r.Races.Add(new RaceDef { Id = "dwarf", Name = "Дварф", Speed = 30 });
            r.Races.Add(new RaceDef { Id = "elf", Name = "Эльф", Speed = 30 });
            r.NameLists.Add(new NameListDef { RaceId = "dwarf", Names = { "Брунна", "Торгар", "Хельда" } });
            r.NameLists.Add(new NameListDef { RaceId = "elf", Names = { "Аэлин", "Тирель" } });
            return r;
        }

        [ContextMenu("Self-Test: имя — из списка своего вида")]
        public void SelfTestRandomNameFromRaceList()
        {
            var r = World();
            var f = new CharacterFile { RulesId = "t", RaceId = "dwarf" };
            var rng = new System.Random(3);
            var names = Enumerable.Range(0, 50).Select(_ => NameOps.Random(r, f, rng)).ToList();
            var dwarf = r.NameLists[0].Names;
            bool ok = names.All(dwarf.Contains) && names.Distinct().Count() > 1;
            if (!ok) Debug.LogError("FAIL имена дварфа: " + string.Join(", ", names.Distinct()));
            Done(ok);
        }

        [ContextMenu("Self-Test: имя — свой вид и пустой справочник")]
        public void SelfTestRandomNameFallsBack()
        {
            var r = World();
            var custom = new CharacterFile { RulesId = "t", RaceId = CharacterRules.CustomId };
            var rng = new System.Random(5);
            var all = r.NameLists.SelectMany(n => n.Names).ToList();
            var got = Enumerable.Range(0, 80).Select(_ => NameOps.Random(r, custom, rng)).Distinct().ToList();
            var empty = new RulesData { Id = "e", Title = "е", Attribution = "CC" };
            string none = NameOps.Random(empty, new CharacterFile { RaceId = "dwarf" }, rng);
            bool ok = got.All(all.Contains) && got.Any(n => r.NameLists[1].Names.Contains(n)) && none == "Безымянный";
            if (!ok) Debug.LogError($"FAIL запасной путь: [{string.Join(", ", got)}] / «{none}»");
            Done(ok);
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
