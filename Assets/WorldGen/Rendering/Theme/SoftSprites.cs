using System.Collections.Generic;
using UnityEngine;

namespace WorldGen.Rendering.Theme
{
    /// <summary>
    /// Скруглённые плашки «Мягкого» вида, сгенерированные кодом: рисовать ничего не нужно.
    ///
    /// Одна плашка на РАДИУС, а не на деталь: белый квадрат 2r+2 с альфой из RoundedRectMask и краем
    /// 9-slice в r. Цвет даёт Image.color (роль темы), растяжку — Image.Sliced, поэтому одна плашка
    /// годится на кнопку любой ширины и высоты. PPU 100 при канве 100: один пиксель плашки = одна
    /// единица канвы, и радиус 10 остаётся 10 при любом размере окна (CanvasScaler масштабирует всё
    /// вместе).
    /// </summary>
    public static class SoftSprites
    {
        static readonly Dictionary<int, Sprite> cache = new Dictionary<int, Sprite>();

        public static Sprite Rounded(int radius)
        {
            // Проверка на уничтоженный объект, а не только на наличие ключа: спрайт может пережить
            // словарь (статик) и умереть вместе со сценой.
            if (cache.TryGetValue(radius, out var cached) && cached != null) return cached;

            int size = RoundedRectMask.TextureSize(radius);
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "SoftRounded" + radius,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    byte a = (byte)Mathf.RoundToInt(RoundedRectMask.Coverage(x, y, size, radius) * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);

            float b = RoundedRectMask.Border(radius);
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(b, b, b, b));
            sprite.name = tex.name;
            sprite.hideFlags = HideFlags.DontSave;
            cache[radius] = sprite;
            return sprite;
        }
    }
}
