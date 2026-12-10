using System.Collections.Generic;
using System.Linq;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Поток мастера «9 шагов»: имена шагов, что на шаге не выбрано (для строки
    /// «Осталось выбрать…» и выключенного «Далее») и куда пускает полоса шагов.</summary>
    public static class WizardFlow
    {
        public const int StepCount = 9;

        public static readonly string[] Names =
            { "Класс", "Вид", "Предыстория", "Характеристики", "Навыки", "Владения", "Снаряжение", "Биография", "Обзор" };

        public static readonly string[] Titles =
            { "Класс и уровень", "Выбор вида", "Выбор предыстории", "Распределение характеристик", "Выбор навыков",
              "Владения и языки", "Начальное снаряжение", "Биография", "Обзор персонажа" };

        public static readonly string[] Phrases =
        {
            "Класс решает, чем ты занят в бою и что умеешь между боями.",
            "Вид — это тело: размер, скорость, чувства. Прибавок к характеристикам по правилам 2024 года вид не даёт.",
            "Предыстория — кем ты был до приключений. От неё приходят прибавки к характеристикам, два навыка и черта.",
            "Шесть чисел, из которых считается почти всё остальное. Прибавки предыстории ставятся здесь же.",
            "Навыки — в чём ты хорош вне боя. Уже полученное показано отдельно.",
            "Языки и инструменты. Рядом с каждым — откуда он у тебя.",
            "С чем ты выходишь в первый поход: набор вещей или золото на покупки.",
            "Кто ты по характеру и как выглядишь. Шаг необязательный.",
            "Проверь лист и дай герою имя.",
        };

        static string Lower(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);

        static void ChoicesMissing(List<string> into, CharacterFile f, List<ChoiceDef> defs)
        {
            foreach (var def in ChoiceOps.Safe(defs))
            {
                int have = 0;
                if (f.Choices != null && f.Choices.TryGetValue(def.Id, out var vals) && vals != null) have = vals.Count;
                if (have < System.Math.Max(1, def.Count)) into.Add(Lower(def.Name));
            }
        }

        /// <summary>Имена недостающего на шаге, по-русски, с маленькой буквы. Пусто — шаг полон.
        /// Шаги 6 (снаряжение: наборы А по умолчанию) и 7 (биография) необязательны.</summary>
        public static List<string> Missing(CharacterFile f, RulesData r, int step)
        {
            var m = new List<string>();
            if (f == null || r == null) { m.Add("данные"); return m; }
            switch (step)
            {
                case 0:
                {
                    var cls = r.Classes.FirstOrDefault(c => c.Id == f.ClassId);
                    if (cls == null) { m.Add("класс"); break; }
                    ChoicesMissing(m, f, cls.Choices);
                    break;
                }
                case 1:
                {
                    var race = CharacterRules.RaceOf(f, r);
                    if (race == null) { m.Add("вид"); break; }
                    if (f.RaceId == CharacterRules.CustomId && string.IsNullOrWhiteSpace(f.CustomRace?.Name))
                        m.Add("название вида");
                    ChoicesMissing(m, f, race.Choices);
                    break;
                }
                case 2:
                {
                    var bg = CharacterRules.BackgroundOf(f, r);
                    if (bg == null) { m.Add("предыстория"); break; }
                    if (f.BackgroundId == CharacterRules.CustomId)
                    {
                        var c = f.CustomBackground ?? new CustomBackground();
                        if (string.IsNullOrWhiteSpace(c.Name)) m.Add("название предыстории");
                        var abil = ChoiceOps.Safe(c.AbilityChoices);
                        if (abil.Count != 3 || abil.Distinct().Count() != 3) m.Add("три характеристики");
                        var skills = ChoiceOps.Safe(c.SkillIds);
                        if (skills.Count != 2 || skills.Distinct().Count() != 2) m.Add("два навыка");
                        if (string.IsNullOrEmpty(c.ToolId)) m.Add("инструмент");
                        if (string.IsNullOrEmpty(c.OriginFeatId)) m.Add("черта происхождения");
                    }
                    ChoicesMissing(m, f, bg.Choices);
                    break;
                }
                case 3:
                {
                    if (SheetMath.AbilityOrder().Any(id => f.Base.Get(id) == 0)) m.Add("все шесть характеристик");
                    else if (AbilityOps.MethodOf(f) == AbilityOps.PointBuy && !WizardOps.IsPointBuyLegal(f.Base))
                        m.Add("очки сверх 27");
                    if (!AbilityOps.BackgroundBumpsComplete(f)) m.Add("прибавки предыстории");
                    break;
                }
                case 4:
                    if (StepRules.ClassSkillPicksLeft(f, r) > 0) m.Add("навыки класса");
                    if (StepRules.ExpertisePicksLeft(f, r) > 0) m.Add("компетентность");
                    break;
                case 5:
                    if (StepRules.LanguagePicksLeft(f, r) > 0) m.Add("языки");
                    break;
                case 8:
                    if (string.IsNullOrWhiteSpace(f.Name)) m.Add("имя");
                    break;
            }
            return m;
        }

        /// <summary>Первый шаг, где чего-то не хватает; всё полно — последний.</summary>
        public static int FirstIncomplete(CharacterFile f, RulesData r)
        {
            for (int i = 0; i < StepCount; i++)
                if (Missing(f, r, i).Count > 0) return i;
            return StepCount - 1;
        }

        /// <summary>Можно ли открыть шаг с полосы: не дальше первого незаполненного.</summary>
        public static bool CanOpen(CharacterFile f, RulesData r, int step)
            => step >= 0 && step < StepCount && step <= FirstIncomplete(f, r);
    }
}
