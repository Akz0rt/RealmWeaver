using System;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Математика скруглённой плашки «Мягкого» вида: из неё SoftSprites генерирует 9-slice-спрайт.
    /// Лежит в Generation, потому что только эту папку компилирует офлайн-стенд.
    ///
    /// Плашка — квадрат TextureSize(radius): две дуги и 2 px растягиваемой середины. Край 9-slice
    /// равен радиусу, поэтому при растяжке Image.Sliced дуги остаются нетронутыми.
    /// </summary>
    public static class RoundedRectMask
    {
        public static int TextureSize(int radius) => 2 * radius + 2;

        public static int Border(int radius) => radius;

        /// <summary>Доля пикселя (x, y) квадрата size×size внутри скруглённого квадрата радиуса
        /// radius, в [0, 1]. Считается по ЦЕНТРУ пикселя: расстояние до ближайшей точки «внутреннего»
        /// прямоугольника (центров дуг); вне угловых зон оно меряется по одной оси и даёт 1.
        /// Полоса сглаживания шириной в пиксель — иначе на радиусе 10 видна лесенка.</summary>
        public static float Coverage(int x, int y, int size, float radius)
        {
            float px = x + 0.5f, py = y + 0.5f;
            float cx = Math.Clamp(px, radius, size - radius);
            float cy = Math.Clamp(py, radius, size - radius);
            float dx = px - cx, dy = py - cy;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            return Math.Clamp(radius - d + 0.5f, 0f, 1f);
        }
    }
}
