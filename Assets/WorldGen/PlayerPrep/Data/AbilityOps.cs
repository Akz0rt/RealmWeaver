using System.Collections.Generic;
using System.Linq;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Правила шага «Характеристики»: способы (набор, очки, бросок, ввод), пул значений,
    /// назначение «число → ячейка», совет для класса и прибавки предыстории по правилам 2024.
    /// Чистый слой: мастер только рисует то, что здесь решено.</summary>
    public static class AbilityOps
    {
        public const string Array = "array", PointBuy = "pointbuy", Roll = "roll", Manual = "manual";

        static void Set(AbilityScores s, string id, int value) => s.Add(id, value - s.Get(id));

        public static bool AbilitiesBlank(CharacterFile f)
            => f == null || SheetMath.AbilityOrder().All(id => f.Base.Get(id) == 0);

        /// <summary>Способ из файла; у файла без него (старый мастер) — угадывается по числам:
        /// пусто или ровно стандартный набор — «Набор», иначе «Ввод» (числа сохраняются как есть).</summary>
        public static string MethodOf(CharacterFile f)
        {
            if (f == null) return Array;
            if (!string.IsNullOrEmpty(f.AbilityMethod)) return f.AbilityMethod;
            if (AbilitiesBlank(f)) return Array;
            var values = SheetMath.AbilityOrder().Select(id => f.Base.Get(id)).OrderBy(v => v);
            return values.SequenceEqual(WizardOps.StandardArray.OrderBy(v => v)) ? Array : Manual;
        }

        public static List<int> Pool(CharacterFile f)
        {
            switch (MethodOf(f))
            {
                case Array: return new List<int>(WizardOps.StandardArray);
                case Roll: return new List<int>(f?.RolledValues ?? new List<int>());
                default: return new List<int>();
            }
        }

        /// <summary>Пул минус занятые ячейками значения — МУЛЬТИМНОЖЕСТВОМ (две 12 в пуле, одна занята —
        /// одна свободна). Порядок пула сохраняется.</summary>
        public static List<int> FreeValues(CharacterFile f)
        {
            var free = Pool(f);
            if (f == null) return free;
            foreach (var id in SheetMath.AbilityOrder())
            {
                int v = f.Base.Get(id);
                if (v != 0) free.Remove(v);
            }
            return free;
        }

        /// <summary>Ставит значение пула в ячейку. Прежнее значение ячейки возвращается в пул.
        /// Значение, которого среди свободных нет, не ставится (false).</summary>
        public static bool Assign(CharacterFile f, string abilityId, int value)
        {
            if (f == null) return false;
            var available = FreeValues(f);
            int current = f.Base.Get(abilityId);
            if (current != 0) available.Add(current);
            if (!available.Contains(value)) return false;
            Set(f.Base, abilityId, value);
            return true;
        }

        public static void Clear(CharacterFile f, string abilityId)
        {
            if (f != null) Set(f.Base, abilityId, 0);
        }

        /// <summary>Шесть бросков 4к6 без наименьшего кубика.</summary>
        public static List<int> Roll4d6DropLowest(System.Random rng)
        {
            var result = new List<int>();
            for (int i = 0; i < 6; i++)
            {
                var dice = Enumerable.Range(0, 4).Select(_ => rng.Next(1, 7)).OrderBy(d => d).ToList();
                result.Add(dice.Skip(1).Sum());
            }
            return result;
        }

        /// <summary>Сменить способ. «Набор» и «Бросок» начинают с пустых ячеек (у «Броска» — новый
        /// пул, если прежнего нет); «Очки» — с восьмёрок; «Ввод» числа не трогает, пустые становятся 10.</summary>
        public static void SetMethod(CharacterFile f, string method, System.Random rng)
        {
            if (f == null) return;
            f.AbilityMethod = method;
            switch (method)
            {
                case Array:
                    foreach (var id in SheetMath.AbilityOrder()) Set(f.Base, id, 0);
                    break;
                case Roll:
                    if (f.RolledValues == null || f.RolledValues.Count != 6)
                        f.RolledValues = Roll4d6DropLowest(rng);
                    foreach (var id in SheetMath.AbilityOrder()) Set(f.Base, id, 0);
                    break;
                case PointBuy:
                    WizardOps.ApplyPointBuyStart(f.Base);
                    break;
                case Manual:
                    foreach (var id in SheetMath.AbilityOrder())
                        if (f.Base.Get(id) == 0) Set(f.Base, id, 10);
                    break;
            }
        }

        /// <summary>Перебросить: новый пул, ячейки пустеют.</summary>
        public static void Reroll(CharacterFile f, System.Random rng)
        {
            if (f == null) return;
            f.AbilityMethod = Roll;
            f.RolledValues = Roll4d6DropLowest(rng);
            foreach (var id in SheetMath.AbilityOrder()) Set(f.Base, id, 0);
        }

        /// <summary>Потеряет ли игрок нынешние числа при смене на method — повод спросить.</summary>
        public static bool WouldLoseScores(CharacterFile f, string method)
        {
            if (AbilitiesBlank(f)) return false;
            switch (method)
            {
                case Manual: return false;
                case PointBuy: return !WizardOps.IsPointBuyLegal(f.Base);
                default: return true;
            }
        }

        /// <summary>Пул по убыванию — на ключевые характеристики класса (WizardOps.SuggestedAssignment).</summary>
        public static void ApplySuggestion(CharacterFile f, ClassDef cls)
        {
            if (f == null) return;
            var pool = Pool(f).OrderByDescending(v => v).ToList();
            if (pool.Count != 6) return;
            var order = WizardOps.SuggestedAssignment(cls);
            for (int i = 0; i < 6; i++) Set(f.Base, order[i], pool[i]);
        }

        // ── Прибавки предыстории (Source "background") ─────────────────────────────────────────

        /// <summary>+2 и +1 на две РАЗНЫЕ характеристики из трёх, что даёт предыстория. Переписывает
        /// прежние прибавки предыстории начисто: дописывание дало бы «6 из 3».</summary>
        public static void SetBackgroundBumps(CharacterFile f, BackgroundDef bg, string plus2, string plus1)
        {
            if (f == null) return;
            f.Bumps.RemoveAll(b => b.Source == "background");
            var allowed = ChoiceOps.Safe(bg?.AbilityChoices);
            if (plus2 != null && allowed.Contains(plus2))
                f.Bumps.Add(new AbilityBump { Source = "background", AbilityId = plus2, Amount = 2 });
            if (plus1 != null && plus1 != plus2 && allowed.Contains(plus1))
                f.Bumps.Add(new AbilityBump { Source = "background", AbilityId = plus1, Amount = 1 });
        }

        /// <summary>+1 / +1 / +1 на все три.</summary>
        public static void SetBackgroundBumpsSpread(CharacterFile f, BackgroundDef bg)
        {
            if (f == null) return;
            f.Bumps.RemoveAll(b => b.Source == "background");
            foreach (var id in ChoiceOps.Safe(bg?.AbilityChoices).Distinct())
                f.Bumps.Add(new AbilityBump { Source = "background", AbilityId = id, Amount = 1 });
        }

        /// <summary>Совет: +2 — в первую по раскладке класса из трёх, +1 — в следующую.</summary>
        public static void SuggestBackgroundBumps(CharacterFile f, BackgroundDef bg, ClassDef cls)
        {
            var allowed = ChoiceOps.Safe(bg?.AbilityChoices);
            var ranked = WizardOps.SuggestedAssignment(cls).Where(allowed.Contains).ToList();
            if (ranked.Count < 2) return;
            SetBackgroundBumps(f, bg, ranked[0], ranked[1]);
        }

        public static bool BackgroundBumpsComplete(CharacterFile f)
            => f != null && f.Bumps.Where(b => b.Source == "background").Sum(b => b.Amount) == 3;

        /// <summary>Снимает прибавки предыстории с характеристик, которых новая предыстория не даёт.</summary>
        public static void DropForeignBackgroundBumps(CharacterFile f, BackgroundDef bg)
        {
            if (f == null) return;
            var allowed = ChoiceOps.Safe(bg?.AbilityChoices);
            f.Bumps.RemoveAll(b => b.Source == "background" && !allowed.Contains(b.AbilityId));
        }
    }
}
