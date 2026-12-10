using System;
using WorldGen.Generation.Mountains;
using L = WorldGen.Generation.Mountains.MountainAtlasLayout;

namespace MountainHarness
{
    /// <summary>
    /// Атлас глазами шейдера (шаг 3), чтобы посмотреть до Unity. Формулы — из договора
    /// MountainAtlasLayout: w = A &gt; 0 ? max(A·Density, MinInkPx·fw) : 0,
    /// ink = 1 − smoothstep(w − fw, w + fw, G); крошка — B не ниже порога слоя.
    ///
    /// Три полосы вблизи (1 точка атласа = 1 точка экрана) — слои массы 0, 1, 2; четвёртая —
    /// слой 1 вдвое дальше: каналы усреднены 2×2, как мип-уровень.
    /// Тон тела: тон слоя (как в прототипе), к вершине светлее.
    /// </summary>
    static class AtlasLook
    {
        static readonly int[][] Tones = { new[] { 0x9a, 0x8f, 0x7b }, new[] { 0x77, 0x6d, 0x5c }, new[] { 0x54, 0x4b, 0x3e } };
        static readonly int[] Ink = { 0x16, 0x12, 0x0e };
        static readonly int[] Paper = { 0xd8, 0xcf, 0xb9 };

        public static byte[] Render(byte[] atlas)
        {
            int W = L.WidthPx, H = L.HeightPx;
            int outH = H * 3 + H / 2;
            var img = new byte[W * outH * 4];
            for (int t = 0; t < 3; t++)
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                        Shade(img, W, x, t * H + y, Fetch(atlas, x, y, 1), t, 1f, y % L.CellPx);

            for (int y = 0; y < H / 2; y++)
                for (int x = 0; x < W / 2; x++)
                    Shade(img, W, x, 3 * H + y, Fetch(atlas, 2 * x, 2 * y, 2), 1, 0.5f, (2 * y) % L.CellPx);
            // Правая половина дальней полосы — бумага.
            for (int y = 0; y < H / 2; y++)
                for (int x = W / 2; x < W; x++) Put(img, W, x, 3 * H + y, Paper);
            return Png.Encode(img, W, outH);
        }

        static float[] Fetch(byte[] a, int x, int y, int k)
        {
            var c = new float[5];
            for (int dy = 0; dy < k; dy++)
                for (int dx = 0; dx < k; dx++)
                {
                    int o = ((y + dy) * L.WidthPx + x + dx) * 4;
                    for (int i = 0; i < 4; i++) c[i] += a[o + i] / 255f;
                    c[4] += a[o + 2] / 255f;      // запас: среднее B без порога
                }
            for (int i = 0; i < 5; i++) c[i] /= k * k;
            return c;
        }

        static void Shade(byte[] img, int W, int x, int y, float[] c, int tier, float scale, int rowInCell)
        {
            float body = c[0], g = c[1], b = c[2], a = c[3];
            // fw: на сколько G меняется за точку экрана; G в точках атласа / диапазон.
            float fw = 1f / (scale * L.DistanceRangePx);
            float density = MountainInk.Density(tier, MountainSettings.Tiers);
            float w = a > 0 ? Math.Max(a * density, (float)PlacementParams.MinInkPx * fw) : 0f;
            float ink = w > 0 ? 1f - SmoothStep(w - fw, w + fw, g) : 0f;
            float thr = L.GritLevel(tier) / 255f - 0.01f;
            float gritOn = scale >= 1f ? (b >= thr ? 1f : 0f) : Math.Min(1f, b / Math.Max(0.01f, thr));
            float cover = Math.Max(body, ink);
            if (cover <= 0.01f) { Put(img, W, x, y, Paper); return; }

            float v = 1f - Math.Clamp((rowInCell - L.Margin) / (float)L.FramePx, 0f, 1f);  // 0 подошва, 1 вершина
            float lift = 0.85f + 0.3f * v;
            var col = new float[3];
            for (int i = 0; i < 3; i++)
            {
                float tone = Math.Min(255f, Tones[tier][i] * lift);
                float dark = Math.Max(ink, gritOn * body);
                float paint = tone + (Ink[i] - tone) * dark;
                col[i] = Paper[i] + (paint - Paper[i]) * cover;
            }
            Put(img, W, x, y, new[] { (int)col[0], (int)col[1], (int)col[2] });
        }

        static float SmoothStep(float e0, float e1, float x)
        {
            float t = Math.Clamp((x - e0) / Math.Max(1e-6f, e1 - e0), 0f, 1f);
            return t * t * (3 - 2 * t);
        }

        static void Put(byte[] img, int W, int x, int y, int[] c)
        {
            int o = (y * W + x) * 4;
            img[o] = (byte)Math.Clamp(c[0], 0, 255); img[o + 1] = (byte)Math.Clamp(c[1], 0, 255);
            img[o + 2] = (byte)Math.Clamp(c[2], 0, 255); img[o + 3] = 255;
        }
    }
}
