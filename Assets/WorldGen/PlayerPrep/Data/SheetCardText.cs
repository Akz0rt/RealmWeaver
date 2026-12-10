using System;
using System.Collections.Generic;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Подписи карточки листа на экране «Подготовка игрока» (макет p04): буква-аватар,
    /// строка «Плут 3 · полурослик · преступник» и когда лист меняли («вчера, 21:40», «3 декабря»).
    /// Чистые функции — экран только раскладывает готовые строки.</summary>
    public static class SheetCardText
    {
        static readonly string[] MonthsGenitive =
        {
            "января", "февраля", "марта", "апреля", "мая", "июня",
            "июля", "августа", "сентября", "октября", "ноября", "декабря",
        };

        /// <summary>Первая буква имени заглавной; для пустого имени — «?».</summary>
        public static string Initial(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "?";
            return char.ToUpperInvariant(name.Trim()[0]).ToString();
        }

        /// <summary>«Класс уровень · вид · предыстория»; вид и предыстория — строчными, как в макете.
        /// Пропущенные части выпадают вместе со своим «·».</summary>
        public static string Subline(string className, int level, string raceName, string backgroundName)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(className)) parts.Add($"{className} {level}");
            if (!string.IsNullOrWhiteSpace(raceName)) parts.Add(raceName.ToLowerInvariant());
            if (!string.IsNullOrWhiteSpace(backgroundName)) parts.Add(backgroundName.ToLowerInvariant());
            return string.Join(" · ", parts);
        }

        /// <summary>Сегодня и вчера — со временем («вчера, 21:40»); раньше — число и месяц
        /// («3 декабря»); другой год — с годом («3 декабря 2025»). Месяцы вписаны руками: культура
        /// ru-RU в сборке Unity есть не везде.</summary>
        public static string When(DateTime changed, DateTime now)
        {
            if (changed.Date == now.Date) return $"сегодня, {changed:HH:mm}";
            if (changed.Date == now.Date.AddDays(-1)) return $"вчера, {changed:HH:mm}";
            string day = $"{changed.Day} {MonthsGenitive[changed.Month - 1]}";
            return changed.Year == now.Year ? day : $"{day} {changed.Year}";
        }
    }
}
