using System;
using System.Collections.Generic;
using System.IO;
using WorldGen.Generation.Forests;
using A = WorldGen.Generation.Forests.ForestTreeAtlas;

namespace MountainHarness
{
    /// <summary>
    /// Выпечка атласа деревьев — заготовка по формам прототипа леса (bakeAtlas, деревья):
    /// ель и круглая крона — многоугольник с заливкой середины цвета и тени, штриховкой справа и
    /// обводкой тушью; пальма — изогнутый ствол и пять листьев. Цвета — из ForestParams.Looks.
    ///
    /// Холст — свой крошечный: подвыборка 4×4, «рисование поверх» в sRGB-байтах, как canvas 2D.
    /// Повторяется до байта; ручную перерисовку без --force не трогает.
    /// </summary>
    static class ForestAtlasBaker
    {
        const int SS = 4;
        static readonly double[] Ink = { 0x26, 0x1c, 0x14 };

        public static string AtlasPath => Path.Combine(AtlasBaker.RepoRoot(), "Assets", "Resources", "Forests", "forest-trees.png");

        static readonly double[][] Fir =
        {
            new[] { -1.0, 0 }, new[] { -0.55, 0.35 }, new[] { -0.75, 0.36 }, new[] { -0.38, 0.62 }, new[] { -0.52, 0.63 }, new[] { 0.0, 1 },
            new[] { 0.52, 0.63 }, new[] { 0.38, 0.62 }, new[] { 0.75, 0.36 }, new[] { 0.55, 0.35 }, new[] { 1.0, 0 },
        };

        static double[][] Round()
        {
            var p = new List<double[]> { new[] { -0.8, 0 } };
            for (int k = 0; k <= 28; k++)
            {
                double a = Math.PI * (1 - k / 28.0), r = 1 + 0.07 * Math.Sin(a * 8);
                p.Add(new[] { Math.Cos(a) * 0.95 * r, 0.45 + Math.Sin(a) * 0.55 * r });
            }
            p.Add(new[] { 0.8, 0 });
            return p.ToArray();
        }

        /// <summary>Одна операция рисования: заливка многоугольника или линия по ломаной.</summary>
        sealed class Op
        {
            public List<(double x, double y)> Pts;
            public bool Fill, Closed;
            public double Width;
            public double R, G, B, Alpha = 1;
            public List<(double x, double y)> Clip;   // линия видна только внутри этого многоугольника
        }

        public static byte[] Bake()
        {
            int w = A.WidthPx, h = A.HeightPxAtlas;
            var p = ForestParams.Default;
            var ops = new List<Op>();
            for (int c = 0; c < p.Looks.Length; c++) Tree(ops, p.Looks[c], c);

            var rgba = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double ar = 0, ag = 0, ab = 0, aa = 0;
                    for (int sy = 0; sy < SS; sy++)
                        for (int sx = 0; sx < SS; sx++)
                        {
                            double px = x + (sx + 0.5) / SS, py = y + (sy + 0.5) / SS;
                            double r = 0, g = 0, b = 0, a = 0;          // предумноженные
                            foreach (var op in ops)
                            {
                                if (!Covers(op, px, py)) continue;
                                double s = op.Alpha;
                                r = op.R * s + r * (1 - s); g = op.G * s + g * (1 - s); b = op.B * s + b * (1 - s);
                                a = s + a * (1 - s);
                            }
                            ar += r; ag += g; ab += b; aa += a;
                        }
                    int n = SS * SS, o = (y * w + x) * 4;
                    double al = aa / n;
                    if (al <= 0) continue;
                    rgba[o] = Byte(ar / n / al); rgba[o + 1] = Byte(ag / n / al); rgba[o + 2] = Byte(ab / n / al);
                    rgba[o + 3] = Byte(al * 255);
                }
            return rgba;
        }

        static byte Byte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 255));

        static bool Covers(Op op, double x, double y)
        {
            if (op.Clip != null && !Inside(op.Clip, x, y)) return false;
            if (op.Fill) return Inside(op.Pts, x, y);
            double hw = op.Width / 2, best = double.MaxValue;
            int n = op.Pts.Count, segs = op.Closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                var a = op.Pts[i]; var b = op.Pts[(i + 1) % n];
                best = Math.Min(best, SegDist(a.x, a.y, b.x, b.y, x, y));
            }
            return best <= hw;
        }

        static double SegDist(double ax, double ay, double bx, double by, double x, double y)
        {
            double dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy;
            double t = l2 > 0 ? Math.Clamp(((x - ax) * dx + (y - ay) * dy) / l2, 0, 1) : 0;
            double ex = ax + t * dx - x, ey = ay + t * dy - y;
            return Math.Sqrt(ex * ex + ey * ey);
        }

        /// <summary>Чёт-нечет, как заливка canvas по умолчанию (nonzero) для простых контуров.</summary>
        static bool Inside(List<(double x, double y)> poly, double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var a = poly[i]; var b = poly[j];
                if ((a.y > y) != (b.y > y) && x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        static void Quadratic(List<(double x, double y)> pts, double x0, double y0, double cx, double cy, double x1, double y1)
        {
            for (int k = 1; k <= 24; k++)
            {
                double t = k / 24.0, u = 1 - t;
                pts.Add((u * u * x0 + 2 * u * t * cx + t * t * x1, u * u * y0 + 2 * u * t * cy + t * t * y1));
            }
        }

        static void Tree(List<Op> ops, ForestLook look, int cell)
        {
            double bx = cell * A.CellPx + A.CellPx / 2.0, by = A.BasePx, H = A.HeightPx, W = H * A.Ratio(look.Tree);
            double lw = Math.Max(2, 0.05 * W * 2);
            if (look.Tree == TreeShape.Fir || look.Tree == TreeShape.Round)
            {
                var shape = look.Tree == TreeShape.Fir ? Fir : Round();
                var path = new List<(double x, double y)>();
                foreach (var s in shape) path.Add((bx + s[0] * W, by - s[1] * H));
                ops.Add(new Op
                {
                    Pts = path, Fill = true,
                    R = (int)((look.FillR + look.ShadeR) / 2), G = (int)((look.FillG + look.ShadeG) / 2), B = (int)((look.FillB + look.ShadeB) / 2),
                });
                for (int k = 0; k < 5; k++)
                {
                    double x0 = bx + W * (0.05 + k * 0.2);
                    ops.Add(new Op
                    {
                        Pts = new List<(double, double)> { (x0, by - H * 0.95), (x0 + W * 0.5, by - H * 0.25) },
                        Width = lw * 0.55, R = 38, G = 28, B = 20, Alpha = 0.75, Clip = path,
                    });
                }
                ops.Add(new Op { Pts = path, Closed = true, Width = lw, R = Ink[0], G = Ink[1], B = Ink[2] });
                return;
            }
            // Пальма.
            double tx = bx + 0.12 * W, ty = by - 0.86 * H;
            var trunk = new List<(double x, double y)> { (bx, by) };
            Quadratic(trunk, bx, by, bx - 0.2 * W, by - 0.5 * H, tx, ty);
            ops.Add(new Op { Pts = trunk, Width = lw * 1.4, R = Ink[0], G = Ink[1], B = Ink[2] });
            for (int k = 0; k < 5; k++)
            {
                double a = (-165 + k * 37 + 7) * Math.PI / 180, L = 1.35 * W * (k == 2 ? 0.75 : 1);
                double ex = tx + Math.Cos(a) * L, ey = ty + Math.Sin(a) * L * 0.6 + Math.Abs(Math.Cos(a)) * 0.25 * H;
                var leaf = new List<(double x, double y)> { (tx, ty) };
                Quadratic(leaf, tx, ty, tx + Math.Cos(a) * L * 0.55, ty + Math.Sin(a) * L * 0.8 - 0.1 * H, ex, ey);
                Quadratic(leaf, ex, ey, tx + Math.Cos(a) * L * 0.45, ty + Math.Sin(a) * L * 0.4, tx, ty);
                ops.Add(new Op
                {
                    Pts = leaf, Fill = true,
                    R = Math.Min(255, (int)(look.ShadeR * 1.1)), G = Math.Min(255, (int)(look.ShadeG * 1.1)), B = Math.Min(255, (int)(look.ShadeB * 1.1)),
                });
                ops.Add(new Op { Pts = leaf, Closed = true, Width = lw * 0.8, R = Ink[0], G = Ink[1], B = Ink[2] });
            }
        }

        /// <summary>Режим forest-atlas: выпечка и файл (ручную работу без --force не трогает).</summary>
        public static int Run(bool force)
        {
            var rgba = Bake();
            var png = Png.Encode(rgba, A.WidthPx, A.HeightPxAtlas);
            string path = AtlasPath;
            if (File.Exists(path) && !force)
            {
                if (File.ReadAllBytes(path).AsSpan().SequenceEqual(png)) { Console.WriteLine($"{path}: без изменений"); return 0; }
                Console.WriteLine($"{path} уже есть и отличается от выпечки — не перезаписываю (возможно, перерисован руками). Перезаписать: forest-atlas --force");
                return 1;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, png);
            Console.WriteLine($"{path}: {A.Cells} дерева, {png.Length / 1024} КБ");
            return 0;
        }
    }
}
