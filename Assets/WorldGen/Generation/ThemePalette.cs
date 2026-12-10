using System;
using System.Collections.Generic;
using System.Globalization;

namespace WorldGen.Rendering.Theme
{
    /// <summary>Роль цвета. Детали красятся ролью, а не числом: смена темы перекрашивает всё сразу.
    /// Новые роли — ТОЛЬКО В КОНЕЦ: роли ходят по коду именем, но перечисление могло бы лежать
    /// числом в сцене, и сдвиг значений уже однажды стоил отдельного разбора.</summary>
    public enum ThemeRole
    {
        // Роли описи 0.9.0. Соответствие токенам — в таблице ниже и в README передачи дизайна.
        Bg, Panel, Panel2, Elev, Border, Txt, Mut, Accent, AccentInk, AccentSoft,
        MapOcean, MapLand, MapCoast, Dot, Danger,
        RoomCommon, RoomSpecial,
        Disabled,    // text-disabled: знак «нельзя», а не текст для чтения
        DangerInk,   // on-danger: текст на заливке Danger
        Selected,    // selected: ТЁМНАЯ заливка выбранного во всех темах — текст на ней только OnSelected
        // Дописаны 10 декабря 2026 под передачу дизайна «C · Гримуар».
        AccentHover, AccentSoftText, OnSelected, SelectedMark,
        ToolActive, OnToolActive,
        Spine, SpineRaised, SpineSunken, SpineText, SpineMuted, SpineHeading, SpineLink,
        SpineSelected, SpineSelectedText,
        GroupFighter, GroupRogue, GroupCaster, GroupOther,
        Scrim,       // затемнение под окном вопроса (с прозрачностью)
        ShadowRest,  // нижняя кромка карточки на фоне
        ShadowFloat  // тень того, что парит над картой: окна, подсказки (с прозрачностью)
    }

    /// <summary>Тема оформления. Порядок = столбцы таблицы палитры.</summary>
    public enum Theme { Grimoire, Kartograf, Night }

    /// <summary>
    /// Палитра трёх тем — перенесена скриптом из tokens/tokens.json передачи дизайна, руками не
    /// правится: поменялся токен — перегенерируй строку. Лежит в Generation, чтобы её проверял
    /// офлайн-стенд (полнота, контраст 4.5:1 пар деталей); Unity-цвет из неё делает ThemeService.
    /// Столбцы: Гримуар, Картограф, Ночной стол. Восемь знаков — цвет с прозрачностью.
    /// </summary>
    public static class ThemePalette
    {
        static readonly Dictionary<ThemeRole, string[]> Table = new Dictionary<ThemeRole, string[]>
        {
            // Роли, которых нет в таблице README: Elev → surface-2 (в коде это почти всегда кнопка или поле
            // на панели; при surface они слились бы с панелью), Border и Dot → line,
            // MapCoast → map-ink, AccentInk → on-accent, RoomCommon → room-normal.
            { ThemeRole.Bg,                new[] { "#EDE6D6", "#F3EDE1", "#111318" } }, // ground
            { ThemeRole.Panel,             new[] { "#F7F2E6", "#FBF7EE", "#1E222B" } }, // surface
            { ThemeRole.Panel2,            new[] { "#E4DCC8", "#EAE2D3", "#252A35" } }, // surface-2
            { ThemeRole.Elev,              new[] { "#E4DCC8", "#EAE2D3", "#252A35" } }, // surface-2
            { ThemeRole.Border,            new[] { "#D6CCB6", "#D9CFBC", "#2C3240" } }, // line
            { ThemeRole.Txt,               new[] { "#1C2620", "#2A241C", "#E7E9EE" } }, // text
            { ThemeRole.Mut,               new[] { "#5C6359", "#6E6253", "#8B93A3" } }, // text-muted
            { ThemeRole.Accent,            new[] { "#2A6E56", "#A8402A", "#C9A45C" } }, // accent
            { ThemeRole.AccentInk,         new[] { "#F7F2E6", "#FBF7EE", "#1A1408" } }, // on-accent
            { ThemeRole.AccentSoft,        new[] { "#D3E6DC", "#F1DCD3", "#3A3222" } }, // accent-soft
            { ThemeRole.MapOcean,          new[] { "#BFD3CF", "#F6F0E4", "#0E141B" } }, // map-ocean
            { ThemeRole.MapLand,           new[] { "#E9E0C4", "#EFE6D3", "#1B2129" } }, // map-land
            { ThemeRole.MapCoast,          new[] { "#3E5247", "#2A241C", "#C3CAD6" } }, // map-ink
            { ThemeRole.Dot,               new[] { "#D6CCB6", "#D9CFBC", "#2C3240" } }, // line
            { ThemeRole.Danger,            new[] { "#9B3324", "#6B1F14", "#E0705C" } }, // danger
            { ThemeRole.RoomCommon,        new[] { "#F7F2E6", "#FBF7EE", "#252A35" } }, // room-normal
            { ThemeRole.RoomSpecial,       new[] { "#D9B862", "#F1DCD3", "#3A3222" } }, // room-special
            { ThemeRole.Disabled,          new[] { "#A9A08A", "#B3A690", "#4A5160" } }, // text-disabled
            { ThemeRole.DangerInk,         new[] { "#FBF7EE", "#FBF7EE", "#1A0A06" } }, // on-danger
            { ThemeRole.Selected,          new[] { "#1C2620", "#2A241C", "#2C3240" } }, // selected
            { ThemeRole.AccentHover,       new[] { "#235E49", "#8F3523", "#D8B672" } }, // accent-hover
            { ThemeRole.AccentSoftText,    new[] { "#1F5A46", "#7E2E1E", "#E2C383" } }, // accent-soft-text
            { ThemeRole.OnSelected,        new[] { "#E4DCC8", "#F3EDE1", "#E7E9EE" } }, // on-selected
            { ThemeRole.SelectedMark,      new[] { "#D9B862", "#E8B4A6", "#C9A45C" } }, // selected-mark
            { ThemeRole.ToolActive,        new[] { "#D9B862", "#2A241C", "#C9A45C" } }, // tool-active
            { ThemeRole.OnToolActive,      new[] { "#1C2620", "#F3EDE1", "#1A1408" } }, // on-tool-active
            { ThemeRole.Spine,             new[] { "#1C2620", "#E2D8C6", "#171A21" } }, // spine
            { ThemeRole.SpineRaised,       new[] { "#26332B", "#D6CBB5", "#1E222B" } }, // spine-raised
            { ThemeRole.SpineSunken,       new[] { "#141C17", "#F3EDE1", "#111318" } }, // spine-sunken
            { ThemeRole.SpineText,         new[] { "#E4DCC8", "#2A241C", "#E7E9EE" } }, // spine-text
            { ThemeRole.SpineMuted,        new[] { "#8E9A8F", "#5E5345", "#8B93A3" } }, // spine-muted
            { ThemeRole.SpineHeading,      new[] { "#D9B862", "#963826", "#C9A45C" } }, // spine-heading
            { ThemeRole.SpineLink,         new[] { "#7FC2A6", "#963826", "#C9A45C" } }, // spine-link
            { ThemeRole.SpineSelected,     new[] { "#E4DCC8", "#2A241C", "#2C3240" } }, // spine-selected
            { ThemeRole.SpineSelectedText, new[] { "#1C2620", "#F3EDE1", "#E7E9EE" } }, // spine-selected-text
            { ThemeRole.GroupFighter,      new[] { "#A0533A", "#8A4B2E", "#D07A5C" } }, // group-fighter
            { ThemeRole.GroupRogue,        new[] { "#6E6B22", "#5E6B3A", "#B8BE74" } }, // group-rogue
            { ThemeRole.GroupCaster,       new[] { "#3B6E8F", "#3B5E7A", "#6FA3C8" } }, // group-caster
            { ThemeRole.GroupOther,        new[] { "#7A4F86", "#6A4E7A", "#B08AC8" } }, // group-other
            { ThemeRole.Scrim,             new[] { "#141C178C", "#2A241C73", "#00000099" } }, // scrim
            { ThemeRole.ShadowRest,        new[] { "#D6CCB6", "#D9CFBC", "#0B0D11" } }, // shadow-rest
            { ThemeRole.ShadowFloat,       new[] { "#1C262040", "#2A241C2E", "#00000073" } }, // shadow-float
        };

        public static string IdOf(Theme t) =>
            t == Theme.Kartograf ? "kartograf" : t == Theme.Night ? "night" : "grimoire";

        public static string DisplayName(Theme t) =>
            t == Theme.Kartograf ? "Картограф" : t == Theme.Night ? "Ночной стол" : "Гримуар";

        public static bool IsDarkGround(Theme t) => t == Theme.Night;

        public static string HexOf(ThemeRole role, Theme theme) =>
            Table.TryGetValue(role, out var row) && (int)theme < row.Length ? row[(int)theme] : null;

        /// <summary>Цвет роли как r, g, b, a в [0, 1]. false — роли нет в таблице или число кривое.</summary>
        public static bool TryRgba(ThemeRole role, Theme theme, out float[] rgba) =>
            TryParse(HexOf(role, theme), out rgba);

        public static bool TryParse(string hex, out float[] rgba)
        {
            rgba = null;
            if (hex == null || hex.Length != 7 && hex.Length != 9 || hex[0] != '#') return false;
            var c = new float[] { 0, 0, 0, 1 };
            for (int i = 0; i < (hex.Length - 1) / 2; i++)
            {
                if (!int.TryParse(hex.Substring(1 + 2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v))
                    return false;
                c[i] = v / 255f;
            }
            rgba = c;
            return true;
        }

        /// <summary>Контраст по WCAG 2: (L1 + 0.05) / (L2 + 0.05). Прозрачность не учитывается.</summary>
        public static float Contrast(ThemeRole ink, ThemeRole fill, Theme theme) =>
            ContrastHex(HexOf(ink, theme), HexOf(fill, theme));

        public static float ContrastHex(string a, string b)
        {
            if (!TryParse(a, out var ca) || !TryParse(b, out var cb)) return 0f;
            float la = Luminance(ca), lb = Luminance(cb);
            return (Math.Max(la, lb) + 0.05f) / (Math.Min(la, lb) + 0.05f);
        }

        static float Luminance(float[] c)
        {
            float Lin(float x) => x <= 0.03928f ? x / 12.92f : (float)Math.Pow((x + 0.055f) / 1.055f, 2.4f);
            return 0.2126f * Lin(c[0]) + 0.7152f * Lin(c[1]) + 0.0722f * Lin(c[2]);
        }

        /// <summary>Тема из сохранённого. storedId — новый ключ (id темы); legacy — прежний ключ
        /// «0 тёмная / 1 светлая». Прежняя тёмная — Ночной стол, светлая — Гримуар; без выбора — Гримуар.</summary>
        public static Theme ResolveStored(string storedId, int? legacy)
        {
            if (storedId != null)
            {
                foreach (Theme t in Enum.GetValues(typeof(Theme)))
                    if (IdOf(t) == storedId) return t;
                return Theme.Grimoire;
            }
            if (legacy == 0) return Theme.Night;
            return Theme.Grimoire;
        }
    }
}
