using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using WorldGen.Generation.Mountains;

namespace MountainHarness
{
    /// <summary>
    /// SVG-превью расстановки v2 на примере из прототипа (sample()) — той же маске, что в
    /// golden-v2.json. Картинку можно положить рядом с прототипом в браузере и сравнить.
    ///
    /// Гора нарисована заменителем атласа — треугольником (x ± hw по подошве, вершина на hh выше),
    /// залитым тоном своего слоя и обведённым тушью, в порядке маляра. Это смотрит РАССТАНОВКУ,
    /// а не будущий рисунок: рисунок придёт с атласом на шаге 2.
    /// </summary>
    static class PlacementPreview
    {
        static readonly string[] Tones = { "#9a8f7b", "#776d5c", "#544b3e" };
        const string Ink = "#16120e";
        const float Scale = 2f;

        public static void Write(string path)
        {
            var mask = Program.GoldenMask();
            var ms = MountainPlacement.Place(mask, PlacementParams.Default);
            var inv = CultureInfo.InvariantCulture;
            string F(double v) => v.ToString("0.##", inv);

            float worldW = (mask.W - 2) * mask.Cell, worldH = (mask.H - 2) * mask.Cell;
            var sb = new StringBuilder();
            sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{F(worldW * Scale)}' height='{F(worldH * Scale + 28)}' ")
              .Append($"viewBox='0 -14 {F(worldW)} {F(worldH + 14)}'>\n");
            sb.Append($"<rect x='0' y='-14' width='{F(worldW)}' height='{F(worldH + 14)}' fill='#d8cfb9'/>\n");

            // Маска — горизонтальными отрезками по строкам, чуть темнее бумаги.
            sb.Append("<g fill='#c9bea4'>");
            for (int y = 0; y < mask.H; y++)
            {
                int x = 0;
                while (x < mask.W)
                {
                    if (mask.Cells[y * mask.W + x] == 0) { x++; continue; }
                    int x0 = x;
                    while (x < mask.W && mask.Cells[y * mask.W + x] != 0) x++;
                    var a = mask.GridToWorld(x0 - 0.5f, y - 0.5f);
                    sb.Append($"<rect x='{F(a.X)}' y='{F(a.Y)}' width='{F((x - x0) * mask.Cell)}' height='{F(mask.Cell)}'/>");
                }
            }
            sb.Append("</g>\n");

            int[] perTier = new int[3];
            sb.Append($"<g stroke='{Ink}' stroke-width='0.35' stroke-linejoin='round'>\n");
            foreach (var m in ms)
            {
                perTier[Math.Min(2, m.Tier)]++;
                sb.Append($"<path d='M{F(m.X - m.HalfWidth)} {F(m.BaseY)}L{F(m.X)} {F(m.BaseY - m.Height)}L{F(m.X + m.HalfWidth)} {F(m.BaseY)}' ")
                  .Append($"fill='{Tones[Math.Min(2, m.Tier)]}'/>\n");
            }
            sb.Append("</g>\n");
            sb.Append($"<text x='4' y='-4' font-family='sans-serif' font-size='8' fill='{Ink}'>")
              .Append($"Расстановка v2 · пример прототипа · гор {ms.Count} (край {perTier[0]}, середина {perTier[1]}, ядро {perTier[2]})</text>\n");
            sb.Append("</svg>\n");
            File.WriteAllText(path, sb.ToString());
            Console.WriteLine($"{path}: гор {ms.Count}");
        }
    }
}
