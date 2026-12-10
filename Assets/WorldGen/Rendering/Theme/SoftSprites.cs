using System;
using System.Collections.Generic;
using UnityEngine;

namespace WorldGen.Rendering.Theme
{
    /// <summary>
    /// Скруглённые плашки вида SoftUi, сгенерированные кодом: рисовать ничего не нужно.
    ///
    /// Одна плашка на РАДИУС, а не на деталь: белый квадрат 2r+2 с альфой из RoundedRectMask и краем
    /// 9-slice в r. Цвет даёт Image.color (роль темы), растяжку — Image.Sliced, поэтому одна плашка
    /// годится на кнопку любой ширины и высоты. PPU 100 при канве 100: один пиксель плашки = одна
    /// единица канвы, и радиус 10 остаётся 10 при любом размере окна (CanvasScaler масштабирует всё
    /// вместе).
    ///
    /// Рядом — производные той же формы: кромка (Ring) вместо рамки, нижняя кромка карточки
    /// (BottomEdge, тень «0 1px 0»), цветная полоса сверху карточки (BandTop) и мягкая тень (Shadow).
    /// </summary>
    public static class SoftSprites
    {
        static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

        public static Sprite Rounded(int radius)
        {
            int size = RoundedRectMask.TextureSize(radius);
            return Make("SoftRounded" + radius, size, size, radius, radius, radius, radius,
                (x, y) => RoundedRectMask.Coverage(x, y, size, radius));
        }

        /// <summary>Кромка толщиной thickness по контуру плашки радиуса radius.</summary>
        public static Sprite Ring(int radius, float thickness)
        {
            int size = RoundedRectMask.TextureSize(radius);
            return Make($"SoftRing{radius}_{thickness:0.#}", size, size, radius, radius, radius, radius,
                (x, y) => RoundedRectMask.RingCoverage(x, y, size, radius, thickness));
        }

        /// <summary>Нижняя кромка в пиксель. Image ставится на весь прямоугольник плашки и
        /// растягивается на пиксель вниз (offsetMin.y = −1).</summary>
        public static Sprite BottomEdge(int radius)
        {
            int size = RoundedRectMask.TextureSize(radius);
            return Make("SoftEdge" + radius, size, size + 1, radius, radius + 1, radius, radius,
                (x, y) => RoundedRectMask.BottomEdgeCoverage(x, y, size, radius));
        }

        /// <summary>Полоса высотой height по верху плашки радиуса radius: верхние ряды скруглённого
        /// квадрата. Тянется только вширь (край 9-slice лишь слева и справа).</summary>
        public static Sprite BandTop(int radius, int height)
        {
            int size = RoundedRectMask.TextureSize(radius);
            return Make($"SoftBand{radius}_{height}", size, height, radius, 0, radius, 0,
                (x, y) => RoundedRectMask.Coverage(x, size - height + y, size, radius));
        }

        /// <summary>Рамка рабочей зоны (макет d09): поле margin слева, справа и снизу и скруглённый вырез
        /// radius. Image.Sliced без середины ставится на ContentArea, расширенную на margin в три стороны.</summary>
        public static Sprite Frame(int radius, int margin)
        {
            int size = RoundedRectMask.TextureSize(radius);
            return Make($"SoftFrame{radius}_{margin}", size + 2 * margin, size + margin,
                margin + radius, margin + radius, margin + radius, radius,
                (x, y) => RoundedRectMask.FrameCoverage(x, y, radius, margin));
        }

        /// <summary>Мягкая тень: плашка радиуса radius, размытая на blur во все стороны. Image ставится
        /// на прямоугольник плашки, расширенный на blur (offset ±blur).</summary>
        public static Sprite Shadow(int radius, int blur)
        {
            int r = radius + blur;
            int size = 2 * r + 2;
            return Make($"SoftShadow{radius}_{blur}", size, size, r, r, r, r, (x, y) =>
            {
                float px = x + 0.5f, py = y + 0.5f;
                float cx = Mathf.Clamp(px, r, size - r), cy = Mathf.Clamp(py, r, size - r);
                float d = Mathf.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy)); // 0 внутри ядра
                // Край плашки — на d = radius; тень полная до radius − blur и гаснет к radius + blur.
                float t = Mathf.Clamp01((d - (radius - blur)) / (2f * blur));
                return 1f - Mathf.SmoothStep(0f, 1f, t);
            });
        }

        static Sprite Make(string name, int w, int h, float left, float bottom, float right, float top,
                           Func<int, int, float> alpha)
        {
            // Проверка на уничтоженный объект, а не только на наличие ключа: спрайт может пережить
            // словарь (статик) и умереть вместе со сценой.
            if (cache.TryGetValue(name, out var cached) && cached != null) return cached;

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    pixels[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha(x, y)) * 255f));
            tex.SetPixels32(pixels);
            tex.Apply(false, true);

            var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(left, bottom, right, top));
            sprite.name = name;
            sprite.hideFlags = HideFlags.DontSave;
            cache[name] = sprite;
            return sprite;
        }
    }
}
