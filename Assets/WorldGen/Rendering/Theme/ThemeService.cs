using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace WorldGen.Rendering.Theme
{
    /// <summary>
    /// Global theme (Гримуар / Картограф / Ночной стол). Every runtime-built Image/Text that should repaint on a
    /// theme switch calls ThemeService.Tag(graphic, role) once, right after construction --
    /// no prefabs, matches this project's existing runtime-UI convention.
    /// </summary>
    public static class ThemeService
    {
        const string PrefsKey = "Theme.Id";            // id темы: grimoire / kartograf / night
        const string LegacyPrefsKey = "Theme.Current"; // до 10.12.2026: 0 тёмная, 1 светлая

        public static Theme Current { get; private set; } = Theme.Grimoire;

        /// <summary>Тема сменилась. Для того, что Tag не умеет: цвета, лежащие не в Graphic.color
        /// (каретка и выделение InputField). Всё, что можно пометить ролью, помечается ролью.</summary>
        public static event System.Action ThemeChanged;

        static readonly List<ThemedGraphic> registered = new List<ThemedGraphic>();
        static readonly Dictionary<(Theme, ThemeRole), Color> cache = new Dictionary<(Theme, ThemeRole), Color>();
        static bool loadedFromPrefs;

        /// <summary>Тёмный ли фон рабочей зоны (не столбца): у Гримуара столбец тёмный, а фон светлый.</summary>
        public static bool IsDarkGround => ThemePalette.IsDarkGround(Current);

        static void EnsureLoaded()
        {
            if (loadedFromPrefs) return;
            loadedFromPrefs = true;
            string id = PlayerPrefs.HasKey(PrefsKey) ? PlayerPrefs.GetString(PrefsKey) : null;
            int? legacy = PlayerPrefs.HasKey(LegacyPrefsKey) ? PlayerPrefs.GetInt(LegacyPrefsKey) : (int?)null;
            Current = ThemePalette.ResolveStored(id, legacy);
        }

        public static Color Get(ThemeRole role)
        {
            EnsureLoaded();
            return ColorOf(role, Current);
        }

        public static Color ColorOf(ThemeRole role, Theme theme)
        {
            if (cache.TryGetValue((theme, role), out var c)) return c;
            if (!ThemePalette.TryRgba(role, theme, out var v))
            {
                Debug.LogError($"ThemeService: роли {role} нет в палитре темы {theme}.");
                v = new[] { 1f, 0f, 1f, 1f };
            }
            c = new Color(v[0], v[1], v[2], v[3]);
            cache[(theme, role)] = c;
            return c;
        }

        public static void ApplyTheme(Theme theme)
        {
            EnsureLoaded();
            Current = theme;
            PlayerPrefs.SetString(PrefsKey, ThemePalette.IdOf(theme));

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

            var was = Current;
            bool ok = true;
            foreach (Theme t in System.Enum.GetValues(typeof(Theme)))
            {
                ApplyTheme(t);
                ok &= img.color == ColorOf(ThemeRole.Accent, t);
            }
            ApplyTheme(was);
            Object.DestroyImmediate(probeGO);
            message = ok ? "Self-Test Theme Apply: PASS" : "Self-Test Theme Apply: FAIL";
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
