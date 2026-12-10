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

        /// <summary>Кромка толщиной thickness по контуру плашки (поле, галка, недоступная карточка):
        /// плашка минус та же плашка, утопленная на thickness с радиусом radius − thickness. На
        /// плашке того же радиуса кромка ложится ровно по краю заливки.</summary>
        public static float RingCoverage(int x, int y, int size, float radius, float thickness)
        {
            float outer = Coverage(x, y, size, radius);
            float inner = Inset(x + 0.5f, y + 0.5f, thickness, size - thickness, Math.Max(0f, radius - thickness));
            return Math.Clamp(outer - inner, 0f, 1f);
        }

        /// <summary>Нижняя кромка в пиксель под плашкой (тень «0 1px 0»). Текстура size × (size + 1):
        /// плашка в рядах 0..size−1 минус та же плашка рядом выше. Видна только снизу и на дугах углов.</summary>
        public static float BottomEdgeCoverage(int x, int y, int size, float radius) =>
            Math.Clamp(Coverage(x, y, size, radius) - Coverage(x, y - 1, size, radius), 0f, 1f);

        /// <summary>Рамка рабочей зоны: поле margin слева, справа и снизу (сверху его нет — там полоса
        /// вкладок) и вырез со скруглёнными углами radius. Текстура (TextureSize + 2·margin) ×
        /// (TextureSize + margin); вне выреза — 1, внутри — 0.</summary>
        public static float FrameCoverage(int x, int y, int radius, int margin) =>
            1f - Coverage(x - margin, y - margin, TextureSize(radius), radius);

        // Покрытие скруглённого прямоугольника [lo, hi]² радиуса r в точке (px, py). Прямые края —
        // тоже со сглаживанием в пиксель: дробная толщина (1.5) должна давать полупрозрачный ряд.
        static float Inset(float px, float py, float lo, float hi, float r)
        {
            float cx = Math.Clamp(px, lo + r, hi - r);
            float cy = Math.Clamp(py, lo + r, hi - r);
            float dx = px - cx, dy = py - cy;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            return Math.Clamp(r - d + 0.5f, 0f, 1f);
        }
    }
}
