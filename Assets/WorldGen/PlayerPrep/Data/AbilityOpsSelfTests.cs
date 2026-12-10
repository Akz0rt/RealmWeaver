using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Шаг «Характеристики»: пул значений, бросок, способ, прибавки предыстории.</summary>
    public class AbilityOpsSelfTests : MonoBehaviour
    {
        static CharacterFile Blank(string method)
        {
            var f = new CharacterFile { RulesId = "t" };
            f.AbilityMethod = method;
            return f;
        }

        static BackgroundDef Soldier() => new BackgroundDef { Id = "soldier", Name = "Солдат",
            AbilityChoices = { "str", "dex", "con" } };

        static int Bump(CharacterFile f, string id)
            => f.Bumps.Where(b => b.Source == "background" && b.AbilityId == id).Sum(b => b.Amount);

        [ContextMenu("Self-Test: характеристики — свободные значения считаются мультимножеством")]
        public void SelfTestFreeValuesIsMultiset()
        {
            var f = Blank(AbilityOps.Roll);
            f.RolledValues.AddRange(new[] { 12, 12, 9, 15, 10, 8 });
            f.Base.Str = 12;
            var free = AbilityOps.FreeValues(f);
            bool ok = free.SequenceEqual(new[] { 12, 9, 15, 10, 8 });
            if (!ok) Debug.LogError("FAIL мультимножество: " + string.Join(",", free));
            Done(ok);
        }

        [ContextMenu("Self-Test: характеристики — назначение освобождает прежнее значение ячейки")]
        public void SelfTestAssignReleasesPrevious()
        {
            var f = Blank(AbilityOps.Array);
            bool a = AbilityOps.Assign(f, "str", 15);
            bool b = AbilityOps.Assign(f, "str", 14);
            var free = AbilityOps.FreeValues(f);
            bool ok = a && b && f.Base.Str == 14 && free.Contains(15) && !free.Contains(14);
            if (!ok) Debug.LogError($"FAIL переназначение: Str {f.Base.Str}, свободны {string.Join(",", free)}");
            Done(ok);
        }

        [ContextMenu("Self-Test: характеристики — занятое значение второй раз не ставится")]
        public void SelfTestAssignRejectsTaken()
        {
            var f = Blank(AbilityOps.Array);
            AbilityOps.Assign(f, "str", 15);
            bool second = AbilityOps.Assign(f, "dex", 15);
            bool ok = !second && f.Base.Dex == 0;
            if (!ok) Debug.LogError($"FAIL занятое: вернуло {second}, Dex {f.Base.Dex}");
            Done(ok);
        }

        [ContextMenu("Self-Test: характеристики — бросок 4к6 без наименьшего")]
        public void SelfTestRollRange()
        {
            var rng = new System.Random(7);
            var all = new List<int>();
            bool sixEach = true;
            for (int i = 0; i < 200; i++)
            {
                var roll = AbilityOps.Roll4d6DropLowest(rng);
                sixEach &= roll.Count == 6;
                all.AddRange(roll);
            }
            // 4к6 без наименьшего в среднем ≈12.24, 3к6 — 10.5: среднее > 12.0 отличает одно от другого.
            bool ok = sixEach && all.All(v => v >= 3 && v <= 18) && all.Contains(18) && all.Any(v => v < 8)
                   && all.Average() > 12.0;
            if (!ok) Debug.LogError($"FAIL бросок: шесть {sixEach}, мин {all.Min()}, макс {all.Max()}, среднее {all.Average():F2}");
            Done(ok);
        }

        [ContextMenu("Self-Test: характеристики — пул броска переживает сохранение")]
        public void SelfTestRolledPoolSurvivesReopen()
        {
            var f = new CharacterFile { RulesId = "t" };
            AbilityOps.SetMethod(f, AbilityOps.Roll, new System.Random(3));
            var pool = AbilityOps.Pool(f).ToList();
            AbilityOps.Assign(f, "str", pool[0]);
            AbilityOps.Assign(f, "dex", pool[1]);
            var freeBefore = AbilityOps.FreeValues(f).ToList();
            var g = CharacterSerializer.FromJson(CharacterSerializer.ToJson(f));
            bool ok = AbilityOps.MethodOf(g) == AbilityOps.Roll && AbilityOps.Pool(g).SequenceEqual(pool)
                   && AbilityOps.FreeValues(g).SequenceEqual(freeBefore);
            if (!ok) Debug.LogError("FAIL пул после сохранения");
            Done(ok);
        }

        [ContextMenu("Self-Test: характеристики — смена на «Набор» обнуляет числа")]
        public void SelfTestSetMethodArrayClearsScores()
        {
            var f = new CharacterFile { RulesId = "t", Base = new AbilityScores { Str = 17, Dex = 9, Con = 11, Int = 13, Wis = 4, Cha = 16 } };
            bool warn = AbilityOps.WouldLoseScores(f, AbilityOps.Array);
            AbilityOps.SetMethod(f, AbilityOps.Array, new System.Random(1));
            bool ok = warn && AbilityOps.AbilitiesBlank(f) && AbilityOps.MethodOf(f) == AbilityOps.Array;
            if (!ok) Debug.LogError($"FAIL набор: предупреждение {warn}, Str {f.Base.Str}");
            Done(ok);
        }

        [ContextMenu("Self-Test: характеристики — «Ввод» числа не трогает")]
        public void SelfTestManualKeepsScores()
        {
            var f = new CharacterFile { RulesId = "t", Base = new AbilityScores { Str = 17, Dex = 9, Con = 11, Int = 13, Wis = 4, Cha = 16 } };
            bool warn = AbilityOps.WouldLoseScores(f, AbilityOps.Manual);
            AbilityOps.SetMethod(f, AbilityOps.Manual, new System.Random(1));
            bool ok = !warn && f.Base.Str == 17 && f.Base.Wis == 4;
            if (!ok) Debug.LogError($"FAIL ввод: предупреждение {warn}, Str {f.Base.Str}");
            Done(ok);
        }

        [ContextMenu("Self-Test: характеристики — совет ставит 15 в ключевую")]
        public void SelfTestSuggestionUsesPrimary()
        {
            var f = Blank(AbilityOps.Array);
            AbilityOps.ApplySuggestion(f, new ClassDef { Id = "rogue", PrimaryAbilities = { "dex" } });
            bool ok = f.Base.Dex == 15 && AbilityOps.FreeValues(f).Count == 0;
            if (!ok) Debug.LogError($"FAIL совет: Dex {f.Base.Dex}");
            Done(ok);
        }

        [ContextMenu("Self-Test: прибавки +2/+1 — переписываются, а не дописываются")]
        public void SelfTestBumpsPlus2Plus1()
        {
            var f = Blank(AbilityOps.Array); var bg = Soldier();
            AbilityOps.SetBackgroundBumps(f, bg, "str", "con");
            AbilityOps.SetBackgroundBumps(f, bg, "str", "con");
            bool ok1 = Bump(f, "str") == 2 && Bump(f, "con") == 1 && AbilityOps.BackgroundBumpsComplete(f);
            AbilityOps.SetBackgroundBumps(f, bg, "dex", "dex");
            bool ok2 = Bump(f, "dex") == 2 && !AbilityOps.BackgroundBumpsComplete(f);
            if (!ok1 || !ok2) Debug.LogError($"FAIL +2/+1: str {Bump(f, "str")} con {Bump(f, "con")} dex {Bump(f, "dex")}");
            Done(ok1 && ok2);
        }

        [ContextMenu("Self-Test: прибавки — вне трёх характеристик не ставятся")]
        public void SelfTestBumpOutsideChoicesRejected()
        {
            var f = Blank(AbilityOps.Array);
            AbilityOps.SetBackgroundBumps(f, Soldier(), "cha", "str");
            bool ok = Bump(f, "cha") == 0 && Bump(f, "str") == 1;
            if (!ok) Debug.LogError($"FAIL чужая характеристика: cha {Bump(f, "cha")}");
            Done(ok);
        }

        [ContextMenu("Self-Test: смена предыстории снимает прибавки, которых у новой нет")]
        public void SelfTestBackgroundChangeDropsForeignBumps()
        {
            var r = new RulesData { Id = "t", Title = "т", Attribution = "CC" };
            r.Backgrounds.Add(Soldier());
            r.Backgrounds.Add(new BackgroundDef { Id = "sage", Name = "Мудрец", AbilityChoices = { "con", "int", "wis" } });
            var f = new CharacterFile { RulesId = "t", BackgroundId = "soldier" };
            AbilityOps.SetBackgroundBumps(f, Soldier(), "str", "con");
            WizardOps.ApplyBackgroundChange(f, r, "sage");
            bool ok = Bump(f, "str") == 0 && Bump(f, "con") == 1;
            if (!ok) Debug.LogError($"FAIL смена предыстории: str {Bump(f, "str")} con {Bump(f, "con")}");
            Done(ok);
        }

        [ContextMenu("Self-Test: совет прибавок — +2 в ключевую, +1 в следующую по раскладке")]
        public void SelfTestSuggestBumps()
        {
            var f = Blank(AbilityOps.Array);
            var cls = new ClassDef { Id = "fighter", PrimaryAbilities = { "str" } };
            AbilityOps.SuggestBackgroundBumps(f, Soldier(), cls);
            // SuggestedAssignment: str → con → dex … — следующая после str из {dex, con} — con.
            var order = WizardOps.SuggestedAssignment(cls);
            string expectedPlus1 = order.First(a => a != "str" && Soldier().AbilityChoices.Contains(a));
            bool ok = Bump(f, "str") == 2 && Bump(f, expectedPlus1) == 1 && AbilityOps.BackgroundBumpsComplete(f);
            if (!ok) Debug.LogError($"FAIL совет прибавок: str {Bump(f, "str")} {expectedPlus1} {Bump(f, expectedPlus1)}");
            Done(ok);
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
