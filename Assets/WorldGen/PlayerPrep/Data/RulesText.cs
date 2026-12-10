using System.Linq;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Тексты подсказок мастера: «что это вообще такое» для характеристики, навыка,
    /// инструмента и языка. Неизвестный id — пустая строка (подсказки просто не будет).</summary>
    public static class RulesText
    {
        public static string Ability(string abilityId)
        {
            switch (abilityId)
            {
                case "str": return "Сила — мощь тела. Атлетика, удары тяжёлым оружием, сколько унесёшь на себе.";
                case "dex": return "Ловкость — проворство и точность. Класс доспеха, инициатива, стрельба, скрытность.";
                case "con": return "Телосложение — здоровье и выносливость. Прибавляется к хитам на каждом уровне.";
                case "int": return "Интеллект — память и рассудок. Знания, поиск улик; заклинания волшебника.";
                case "wis": return "Мудрость — внимательность и чутьё. Внимательность, проницательность; заклинания жреца и друида.";
                case "cha": return "Харизма — сила личности. Убеждение, обман, выступление; заклинания барда, колдуна и чародея.";
                default: return "";
            }
        }

        public static string Skill(RulesData r, string id)
        {
            var s = r?.Skills?.FirstOrDefault(x => x.Id == id);
            if (s == null) return "";
            string ability = string.IsNullOrEmpty(s.AbilityId) ? "" : $" Характеристика: {SheetMath.AbilityName(s.AbilityId)}.";
            return (s.Text ?? "") + ability;
        }

        public static string Tool(RulesData r, string id) => r?.Tools?.FirstOrDefault(x => x.Id == id)?.Text ?? "";

        public static string Language(RulesData r, string id)
        {
            var l = r?.Languages?.FirstOrDefault(x => x.Id == id);
            if (l == null) return "";
            return (l.Text ?? "") + (l.Rare ? " Редкий язык." : "");
        }

        public static string Item(RulesData r, string id) => r?.Items?.FirstOrDefault(x => x.Id == id)?.Text ?? "";

        public static string Feat(RulesData r, string id) => r?.Feats?.FirstOrDefault(x => x.Id == id)?.Text ?? "";

        /// <summary>Строка под названием на карточке: первая фраза, не длиннее 90 знаков.
        /// Полный текст — в подсказке и под выбором.</summary>
        public static string FirstSentence(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            text = text.Trim();
            int dot = text.IndexOf(". ");
            string first = dot >= 0 ? text.Substring(0, dot + 1) : text;
            return first.Length <= 90 ? first : first.Substring(0, 89).TrimEnd() + "…";
        }
    }
}
