using UnityEngine;

namespace WorldGen.Rendering.Theme
{
    /// <summary>
    /// Стенд на палитру трёх тем (передача дизайна 2026-12, tokens/tokens.json). Гоняется офлайн
    /// (Tools/f2-harness).
    ///
    /// Мутанты, которые ловит:
    ///   • роль без значения в одной из тем (Dictionary бросил бы только в игре, на смене темы);
    ///   • ошибка переноса числа (сверка нескольких значений с tokens.json);
    ///   • «тёмное на тёмном»: текст Txt на новой тёмной заливке Selected — контраст 1:1, а
    ///     требование описи — 4.5:1 для каждой пары «текст / фон», которую реально кладут детали;
    ///   • неверный перенос старого выбора темы (тёмная → Ночной стол, светлая → Гримуар).
    /// </summary>
    public class ThemePaletteSelfTests : MonoBehaviour
    {
        // Пары «текст / фон», которые кладут детали SoftUi. Добавил деталь с новой парой — допиши сюда.
        static readonly (ThemeRole ink, ThemeRole fill)[] UsedPairs =
        {
            (ThemeRole.Txt, ThemeRole.Bg), (ThemeRole.Txt, ThemeRole.Panel), (ThemeRole.Txt, ThemeRole.Panel2),
            (ThemeRole.Mut, ThemeRole.Bg), (ThemeRole.Mut, ThemeRole.Panel), (ThemeRole.Mut, ThemeRole.Panel2),
            (ThemeRole.AccentInk, ThemeRole.Accent), (ThemeRole.AccentInk, ThemeRole.AccentHover),
            (ThemeRole.DangerInk, ThemeRole.Danger), (ThemeRole.Danger, ThemeRole.Panel),
            (ThemeRole.OnSelected, ThemeRole.Selected), (ThemeRole.SelectedMark, ThemeRole.Selected),
            (ThemeRole.AccentSoftText, ThemeRole.AccentSoft),
            (ThemeRole.SpineText, ThemeRole.Spine), (ThemeRole.SpineMuted, ThemeRole.Spine),
            (ThemeRole.SpineHeading, ThemeRole.Spine), (ThemeRole.OnToolActive, ThemeRole.ToolActive),
            (ThemeRole.SpineSelectedText, ThemeRole.SpineSelected),
        };

        [ContextMenu("Self-Test: Theme Palette")]
        public void SelfTestThemePalette()
        {
            bool ok = true;
            var themes = (Theme[])System.Enum.GetValues(typeof(Theme));
            ok &= Check(themes.Length == 3, "тем ровно три");

            // Каждая роль задана во всех темах и разбирается как цвет.
            foreach (ThemeRole role in System.Enum.GetValues(typeof(ThemeRole)))
                foreach (var t in themes)
                    ok &= Check(ThemePalette.TryRgba(role, t, out _), $"роль {role} задана в теме {t}");

            // Перенос чисел: по одному значению из разных групп токенов.
            ok &= Check(ThemePalette.HexOf(ThemeRole.Accent, Theme.Grimoire) == "#2A6E56", "accent / Гримуар");
            ok &= Check(ThemePalette.HexOf(ThemeRole.Accent, Theme.Kartograf) == "#A8402A", "accent / Картограф");
            ok &= Check(ThemePalette.HexOf(ThemeRole.Bg, Theme.Night) == "#111318", "ground / Ночной стол");
            ok &= Check(ThemePalette.HexOf(ThemeRole.Spine, Theme.Grimoire) == "#1C2620", "spine / Гримуар");
            ok &= Check(ThemePalette.HexOf(ThemeRole.Scrim, Theme.Kartograf) == "#2A241C73", "scrim / Картограф (rgba 0.45)");

            // Контраст пар деталей.
            foreach (var (ink, fill) in UsedPairs)
                foreach (var t in themes)
                {
                    float c = ThemePalette.Contrast(ink, fill, t);
                    ok &= Check(c >= 4.5f, $"контраст {ink} на {fill} в теме {t} = {c:0.00} ≥ 4.5");
                }
            // Сам измеритель: мутант «тёмное на тёмном» обязан провалиться.
            ok &= Check(ThemePalette.Contrast(ThemeRole.Txt, ThemeRole.Selected, Theme.Grimoire) < 1.1f,
                "Txt на Selected в Гримуаре — почти 1:1 (измеритель видит дефект)");
            ok &= Check(Mathf.Abs(ThemePalette.ContrastHex("#000000", "#FFFFFF") - 21f) < 0.01f, "чёрное на белом = 21");

            // Перенос старого выбора темы.
            ok &= Check(ThemePalette.ResolveStored(null, null) == Theme.Grimoire, "ничего не выбрано → Гримуар");
            ok &= Check(ThemePalette.ResolveStored(null, 0) == Theme.Night, "старая тёмная → Ночной стол");
            ok &= Check(ThemePalette.ResolveStored(null, 1) == Theme.Grimoire, "старая светлая → Гримуар");
            ok &= Check(ThemePalette.ResolveStored("kartograf", 0) == Theme.Kartograf, "новый выбор важнее старого");
            ok &= Check(ThemePalette.ResolveStored("мусор", null) == Theme.Grimoire, "непонятное → Гримуар");
            foreach (var t in themes)
                ok &= Check(ThemePalette.ResolveStored(ThemePalette.IdOf(t), null) == t, $"id темы {t} читается обратно");

            if (ok) Debug.Log("Self-Test Theme Palette: PASS");
            else Debug.LogError("Self-Test Theme Palette: FAIL");
        }

        static bool Check(bool condition, string what)
        {
            if (!condition) Debug.LogError("Theme Palette: не выполнено — " + what);
            return condition;
        }
    }
}
