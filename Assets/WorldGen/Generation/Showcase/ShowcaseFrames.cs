using System;
using System.Collections.Generic;

namespace WorldGen.Generation.Showcase
{
    /// <summary>Цвета листа (RGBA 0xRRGGBBAA). Заполняется в Rendering из MapPalette — сюда приходит
    /// готовыми числами, чтобы код оставался без Unity (поток генератора и стенд).</summary>
    public sealed class ShowcasePalette
    {
        public uint Sea, SeaDeep, Lake, Land, Grid, Ink, Cold, Warm, Dry, Wet;
        /// <summary>Индекс = (int)Biome.</summary>
        public uint[] Biome;
    }

    /// <summary>Чистые кадры показа: цвет клетки на этапе, растр «пиксель → клетка», береговые пиксели.</summary>
    public static class ShowcaseFrames
    {
        const float SeaDeepen = 0.35f;

        /// <summary>Цвет каждой клетки (по cell.Id) для этапа s при прогрессе t. prev — снимок
        /// предыдущего этапа (нужен «биомам», чтобы перетекать из цветов климата).</summary>
        public static void CellColors(ShowcaseSnapshot s, ShowcaseSnapshot prev, float t, bool waiting, float time,
            ShowcasePalette pal, uint[] outColors)
        {
            int n = Math.Min(s.Water.Length, outColors.Length);
            for (int id = 0; id < n; id++)
            {
                byte w = s.Water[id];
                uint c;
                if (s.Stage == ShowcaseStage.Land)
                    c = w == 0 && s.Reveal[id] <= t ? pal.Land : pal.Sea;
                else if (w != 0)
                {
                    float k = s.Stage == ShowcaseStage.Water ? t : 1f;
                    c = w == 2 ? Lerp(pal.Sea, pal.Lake, k) : Lerp(pal.Sea, pal.SeaDeep, SeaDeepen * k);
                }
                else if (s.Stage == ShowcaseStage.Water) c = pal.Land;
                else if (s.Stage == ShowcaseStage.Climate) c = Climate(pal, s.Warmth, s.Moisture, id, t);
                else
                {
                    float k = s.Stage == ShowcaseStage.Biomes ? t : 1f;
                    // горы темнеют, когда «проявились» (этап «горы») и дальше
                    uint from = prev != null && prev.Warmth != null && prev.Moisture != null ? Climate(pal, prev.Warmth, prev.Moisture, id, 1f) : pal.Land;
                    int b = (int)s.Biome[id];
                    uint to = b >= 0 && b < pal.Biome.Length ? pal.Biome[b] : pal.Land;
                    c = Mul(Lerp(from, to, k), 1f + (s.Relief[id] - 0.25f) * 0.4f * k);
                    if ((Marks(s, id, t) & MarkMountain) != 0) c = Mul(c, MountainShade);
                }
                if (waiting && w == 1)
                    c = Mul(c, 1f + 0.04f * (float)Math.Sin(time * 2f + (id * 2654435761u % 1000) * 0.00628f));
                outColors[id] = c;
            }
        }

        public const byte MarkMountain = 1, MarkForest = 2;
        public const float MountainShade = 0.72f;

        /// <summary>Какие знаки видны у клетки: горы — с этапа «горы» (по порядку MountainReveal ≤ t),
        /// леса — с этапа «леса»; на следующих этапах — все. Вода знаков не носит.</summary>
        public static byte Marks(ShowcaseSnapshot s, int id, float t)
        {
            if (s.Mountain == null || s.Water[id] != 0) return 0;
            byte m = 0;
            if (s.Mountain[id] && (s.Stage > ShowcaseStage.Mountains || (s.Stage == ShowcaseStage.Mountains && s.MountainReveal[id] <= t))) m |= MarkMountain;
            if (s.Forest[id] && (s.Stage > ShowcaseStage.Forests || (s.Stage == ShowcaseStage.Forests && s.ForestReveal[id] <= t))) m |= MarkForest;
            return m;
        }

        static uint Climate(ShowcasePalette pal, float[] warmth, float[] moisture, int id, float t)
        {
            uint c = Lerp(pal.Land, Lerp(pal.Cold, pal.Warm, warmth[id]), 0.6f * t);
            return Lerp(c, Lerp(pal.Dry, pal.Wet, moisture[id]), 0.35f * t);
        }

        /// <summary>Пиксель → cell.Id (−1 вне клеток). Строка 0 = низ карты, как у Texture2D и
        /// CellIdTexture. Клетки Вороного выпуклые — заливка многоугольника по строкам.</summary>
        public static int[] RasterCellIds(IReadOnlyList<VoronoiCell> cells, float mapW, float mapH, int w, int h)
        {
            var ids = new int[w * h];
            for (int i = 0; i < ids.Length; i++) ids[i] = -1;
            float sx = w / mapW, sy = h / mapH;
            foreach (var c in cells)
            {
                var poly = c.Polygon;
                if (poly == null || poly.Count < 3) continue;
                float minY = float.MaxValue, maxY = float.MinValue;
                foreach (var v in poly) { minY = Math.Min(minY, v.Y * sy); maxY = Math.Max(maxY, v.Y * sy); }
                int y0 = Math.Max(0, (int)Math.Floor(minY - 0.5f)), y1 = Math.Min(h - 1, (int)Math.Ceiling(maxY - 0.5f));
                for (int y = y0; y <= y1; y++)
                {
                    float py = y + 0.5f, xl = float.MaxValue, xr = float.MinValue;
                    for (int i = 0; i < poly.Count; i++)
                    {
                        var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                        float ay = a.Y * sy, by = b.Y * sy;
                        if ((py < ay) == (py < by)) continue;   // ребро не пересекает строку
                        float x = a.X * sx + (py - ay) / (by - ay) * (b.X * sx - a.X * sx);
                        xl = Math.Min(xl, x); xr = Math.Max(xr, x);
                    }
                    if (xl > xr) continue;
                    int x0 = Math.Max(0, (int)Math.Ceiling(xl - 0.5f)), x1 = Math.Min(w - 1, (int)Math.Ceiling(xr - 0.5f) - 1);
                    for (int x = x0; x <= x1; x++) ids[y * w + x] = c.Id;
                }
            }
            return ids;
        }

        /// <summary>Пиксель суши, у которого 4-сосед — вода.</summary>
        public static bool[] CoastPixels(int[] ids, int w, int h, byte[] water)
        {
            var r = new bool[ids.Length];
            bool Wet(int x, int y)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) return false;
                int id = ids[y * w + x];
                return id >= 0 && id < water.Length && water[id] != 0;
            }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int id = ids[y * w + x];
                    if (id < 0 || id >= water.Length || water[id] != 0) continue;
                    r[y * w + x] = Wet(x - 1, y) || Wet(x + 1, y) || Wet(x, y - 1) || Wet(x, y + 1);
                }
            return r;
        }

        /// <summary>Хэш 0..1 точки сетки (рисунок точек леса на листе).</summary>
        public static float Hash01(int x, int y)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u;
                h = (h ^ (h >> 13)) * 1274126177u;
                return (h ^ (h >> 16)) / 4294967296f;
            }
        }

        public static uint Lerp(uint a, uint b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            uint r = 0;
            for (int sh = 24; sh >= 0; sh -= 8)
            {
                float ca = (a >> sh) & 0xFF, cb = (b >> sh) & 0xFF;
                r |= (uint)Math.Round(ca + (cb - ca) * t) << sh;
            }
            return r;
        }

        public static uint Mul(uint c, float f)
        {
            if (f == 1f) return c;
            uint r = c & 0xFF;
            for (int sh = 24; sh >= 8; sh -= 8)
                r |= (uint)Math.Min(255.0, Math.Round(((c >> sh) & 0xFF) * f)) << sh;
            return r;
        }
    }
}
