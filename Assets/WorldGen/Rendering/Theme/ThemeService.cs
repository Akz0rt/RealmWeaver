using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace WorldGen.Rendering.Theme
{
    public enum ThemeRole
    {
        Bg, Panel, Panel2, Elev, Border, Txt, Mut, Accent, AccentInk, AccentSoft,
        MapOcean, MapLand, MapCoast, Dot, Danger,
        RoomCommon, RoomSpecial,
        // Дописаны 23 августа 2026 под раскладку 3a редактора карты. В КОНЕЦ, а не по смыслу:
        // роли ходят по коду именем, но перечисление могло бы лежать числом в сцене, и сдвиг
        // значений уже однажды стоил отдельного разбора (см. историю режимов карты).
        //
        // Заведены потому, что в макете эти два цвета стояли голыми hex посреди таблицы ролей.
        // Голый hex не переживает смену темы: в светлой он остался бы тёмным.
        Disabled,    // текст выключенной кнопки и заглушка поля поиска
        DangerInk,   // текст опасной кнопки — по заливке AccentSoft
        // Дописана 9 декабря 2026 под «Мягкий» вид (SoftUi). Тоже В КОНЕЦ, по той же причине.
        Selected     // плашка выбранного варианта: светло-серая, а не золото (решение ДМ)
    }

    public enum Theme { Dark, Light }

    /// <summary>
    /// Global Dark/Light theme. Every runtime-built Image/Text that should repaint on a
    /// theme switch calls ThemeService.Tag(graphic, role) once, right after construction --
    /// no prefabs, matches this project's existing runtime-UI convention.
    /// </summary>
    public static class ThemeService
    {
        const string PrefsKey = "Theme.Current";

        public static Theme Current { get; private set; } = Theme.Dark;

        /// <summary>Тема сменилась. Для того, что Tag не умеет: цвета, лежащие не в Graphic.color
        /// (каретка и выделение InputField). Всё, что можно пометить ролью, помечается ролью.</summary>
        public static event System.Action ThemeChanged;

        static readonly List<ThemedGraphic> registered = new List<ThemedGraphic>();
        static bool loadedFromPrefs;

        static readonly Dictionary<ThemeRole, Color> Dark = new Dictionary<ThemeRole, Color>
        {
            { ThemeRole.Bg,         Hex("#141419") },
            { ThemeRole.Panel,      Hex("#1C1C22") },
            { ThemeRole.Panel2,     Hex("#23232B") },
            { ThemeRole.Elev,       Hex("#2B2B34") },
            { ThemeRole.Border,     Hex("#34343F") },
            { ThemeRole.Txt,        Hex("#E9E9EE") },
            { ThemeRole.Mut,        Hex("#8E929E") },
            { ThemeRole.Accent,     Hex("#C9A24B") },
            { ThemeRole.AccentInk,  Hex("#1A1710") },
            { ThemeRole.AccentSoft, Hex("#2B2617") },
            { ThemeRole.MapOcean,   Hex("#122A40") },
            { ThemeRole.MapLand,    Hex("#26352A") },
            { ThemeRole.MapCoast,   Hex("#3C5A44") },
            { ThemeRole.Dot,        Hex("#2A2A33") },
            { ThemeRole.Danger,     Hex("#C9605A") },
            { ThemeRole.RoomCommon,  Hex("#3A3128") },
            { ThemeRole.RoomSpecial,Hex("#3B2E48") },
            { ThemeRole.Disabled,   Hex("#5A5D66") },
            { ThemeRole.DangerInk,  Hex("#E8908A") },
            { ThemeRole.Selected,   Hex("#3A3A45") },
        };

        static readonly Dictionary<ThemeRole, Color> Light = new Dictionary<ThemeRole, Color>
        {
            { ThemeRole.Bg,         Hex("#E7E1D3") },
            { ThemeRole.Panel,      Hex("#F4F0E7") },
            { ThemeRole.Panel2,     Hex("#FBF8F1") },
            { ThemeRole.Elev,       Hex("#FFFFFF") },
            { ThemeRole.Border,     Hex("#D5CCB8") },
            { ThemeRole.Txt,        Hex("#2B2822") },
            { ThemeRole.Mut,        Hex("#736A59") },
            { ThemeRole.Accent,     Hex("#4E4E93") },
            { ThemeRole.AccentInk,  Hex("#FFFFFF") },
            { ThemeRole.AccentSoft, Hex("#E4E2F1") },
            { ThemeRole.MapOcean,   Hex("#BFD0D8") },
            { ThemeRole.MapLand,    Hex("#D6DBC2") },
            { ThemeRole.MapCoast,   Hex("#A9B58C") },
            { ThemeRole.Dot,        Hex("#D3CCBB") },
            { ThemeRole.Danger,     Hex("#C9605A") },
            { ThemeRole.RoomCommon,  Hex("#EDE3D0") },
            { ThemeRole.RoomSpecial,Hex("#E9DEF2") },
            // Светлых значений макет не даёт — он нарисован в тёмной теме. Выведены из соседей:
            // Disabled — между Mut (#736A59) и Border (#D5CCB8), то есть заметно бледнее обычного
            // приглушённого текста, но ещё различим; DangerInk — тёмно-красный, читается на светлой
            // заливке AccentSoft (#E4E2F1), тогда как тёмный #E8908A на ней бы поплыл.
            { ThemeRole.Disabled,   Hex("#A49B8B") },
            { ThemeRole.DangerInk,  Hex("#9B3A34") },
            // Selected в светлой — белая плашка на бежевой дорожке Bg (#E7E1D3): светлее дорожки,
            // как тёмная #3A3A45 светлее своей. Проверяется глазом на чекпоинте.
            { ThemeRole.Selected,   Hex("#FFFFFF") },
        };

        static Color Hex(string hex)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out var c))
                Debug.LogError($"ThemeService: invalid hex color literal '{hex}' — check the palette table.");
            return c;
        }

        static Dictionary<ThemeRole, Color> Palette => Current == Theme.Dark ? Dark : Light;

        static void EnsureLoaded()
        {
            if (loadedFromPrefs) return;
            loadedFromPrefs = true;
            Current = PlayerPrefs.GetInt(PrefsKey, 0) == 1 ? Theme.Light : Theme.Dark;
        }

        public static Color Get(ThemeRole role)
        {
            EnsureLoaded();
            return Palette[role];
        }

        public static void ApplyTheme(Theme theme)
        {
            EnsureLoaded();
            Current = theme;
            PlayerPrefs.SetInt(PrefsKey, theme == Theme.Light ? 1 : 0);

            for (int i = registered.Count - 1; i >= 0; i--)
            {
                var tg = registered[i];
                if (tg == null) { registered.RemoveAt(i); continue; }
                tg.Repaint();
            }
            ThemeChanged?.Invoke();
        }

        public static void Tag(Graphic graphic, ThemeRole role, float? alphaOverride = null)
        {
            EnsureLoaded();
            var tg = graphic.GetComponent<ThemedGraphic>();
            if (tg == null) tg = graphic.gameObject.AddComponent<ThemedGraphic>();
            tg.Configure(graphic, role, alphaOverride);
            Register(tg);
            tg.Repaint();
        }

        internal static Color Resolve(ThemeRole role, float? alphaOverride)
        {
            var c = Get(role);
            if (alphaOverride.HasValue) c.a = alphaOverride.Value;
            return c;
        }

        static void Register(ThemedGraphic tg)
        {
            if (!registered.Contains(tg)) registered.Add(tg);
        }

        internal static void Unregister(ThemedGraphic tg)
        {
            registered.Remove(tg);
        }

#if UNITY_EDITOR
        /// <summary>Self-test, invoked via a temporary caller (see plan) -- not a MonoBehaviour context menu, since ThemeService is static.</summary>
        public static bool SelfTestApplyTheme(out string message)
        {
            var probeGO = new GameObject("ThemeSelfTestProbe");
            var img = probeGO.AddComponent<Image>();
            Tag(img, ThemeRole.Accent);

            ApplyTheme(Theme.Dark);
            bool darkOk = img.color == Dark[ThemeRole.Accent];

            ApplyTheme(Theme.Light);
            bool lightOk = img.color == Light[ThemeRole.Accent];

            Object.DestroyImmediate(probeGO);

            bool ok = darkOk && lightOk;
            message = ok ? "Self-Test Theme Apply: PASS" : $"Self-Test Theme Apply: FAIL (darkOk={darkOk}, lightOk={lightOk})";
            return ok;
        }
#endif
    }

    /// <summary>Marker placed on a themed Graphic by ThemeService.Tag(); repaints on ApplyTheme.</summary>
    public class ThemedGraphic : MonoBehaviour
    {
        Graphic graphic;
        ThemeRole role;
        float? alphaOverride;

        public void Configure(Graphic g, ThemeRole r, float? alpha)
        {
            graphic = g;
            role = r;
            alphaOverride = alpha;
        }

        public void Repaint()
        {
            if (graphic != null) graphic.color = ThemeService.Resolve(role, alphaOverride);
        }

        void OnDestroy()
        {
            ThemeService.Unregister(this);
        }
    }
}
