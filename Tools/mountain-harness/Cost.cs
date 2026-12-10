using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using WorldGen.Generation.Mountains;

namespace MountainHarness
{
    /// <summary>
    /// Во что обходится рисунок. Мера, а не догадка: ДМ попросил, чтобы рисование и отмена мазка не
    /// вызывали заминок, а «сколько там треугольников» на глаз не определить.
    ///
    /// Считается по НАСТОЯЩЕЙ маске из клеток — той же, что строит приложение по рельефу: клетки
    /// стоят через 15 единиц, гора радиусом 10. Размер массива берётся такой, какой ДМ может
    /// нарисовать одним хребтом, и ещё вчетверо больший — чтобы видеть, как растёт.
    ///
    /// Тушь в мешах живёт в слое Rendering, куда стенд не смотрит; здесь считаются те же формулы по
    /// чистому слою (MountainInk, MountainTriangulation.FillSize) — то есть ровно те числа, по
    /// которым рендер и раскладывает вершины.
    /// </summary>
    static class Cost
    {
        public static void Report()
        {
            Console.WriteLine("Цена рисунка. Маска из клеток по 15 единиц, гора R = 10.");
            Console.WriteLine();
            Console.WriteLine("  массив              гор   вершин  треугольников   счёт, мс");

            Measure("гряда 120×30", Band(120f, 30f));
            Measure("хребет 300×60", Band(300f, 60f));
            Measure("массив 240×240", Disc(120f));
            Measure("страна 480×480", Disc(240f));
        }

        static void Measure(string name, List<IReadOnlyList<Vector2>> polys)
        {
            var settings = new MountainSettings { Radius = 10f };

            var watch = Stopwatch.StartNew();
            var mask = MountainMask.FromPolygons(polys, MountainMask.ChooseCell(10f, 10f));
            if (mask == null) { Console.WriteLine($"  {name}: маска не построена"); return; }
            mask.Smooth((int)Math.Round(MountainSettings.MaskSmoothing / mask.Cell));
            var shapes = MountainGeometry.BuildFromMask(mask, settings, out _);

            var profile = settings.Profile();
            long verts = 0, tris = 0, marks = 0;
            bool capped = false;
            var line = new System.Collections.Generic.List<System.Numerics.Vector2>();
            var radii = new System.Collections.Generic.List<float>();
            var rise = new System.Collections.Generic.List<float>();
            foreach (var shape in shapes)
            {
                MountainTriangulation.FillSize(shape, out int bodyVerts, out int bodyTris);
                verts += bodyVerts;
                tris += bodyTris / 3;

                // Контур: одна лента вдоль ломаной — по две вершины и два треугольника на звено.
                float density = MountainInk.Density(shape.Tier, MountainSettings.Tiers);
                MountainOutline.Build(shape, profile, line, radii);
                MountainOutline.Heights(line, rise);
                int drawn = 0;
                for (int i = 0; i < rise.Count; i++)
                    if (MountainInk.HalfWidth(rise[i], shape, settings.Radius, density) > 0f) drawn++;
                verts += drawn * 2;
                tris += Math.Max(0, drawn - 1) * 2;

                // Крошка: четырёхугольник на метку. Промоин больше нет вовсе.
                int grit = MountainInk.MarkCount(shape.FootArea, settings.Radius, density, out bool hit);
                capped |= hit;
                marks += grit;
                verts += grit * 4;
                tris += grit * 2;
            }
            // Секундомер закрывается ЗДЕСЬ, а не после геометрии: контур считается по горе, и его
            // цена — такая же часть «не зависает ли», как и поле расстояний. Первая редакция мерила
            // только геометрию и молчала о половине работы.
            watch.Stop();

            Console.WriteLine($"  {name,-18} {shapes.Count,5} {verts,8} {tris,14} {watch.ElapsedMilliseconds,10}"
                            + (capped ? "   (крошка упёрлась в потолок)" : ""));
        }

        /// <summary>
        /// «Было / стало» для расстановки v2 (техзадание, «Проверки стенда»): старая геометрия
        /// (маска → сглаживание → оси → звенья → горы) против новой расстановки на ТЕХ ЖЕ клетках и
        /// при ТОМ ЖЕ R = 7. Медиана пяти прогонов после разогрева: первый прогон платит за JIT.
        /// Тушь и меш не входят ни туда, ни сюда — сравнивается только то, что заменяется.
        /// </summary>
        public static void ReportV2()
        {
            Console.WriteLine("Было / стало. Маска из клеток по 15 единиц, гора R = 7, медиана 5 прогонов, мс.");
            Console.WriteLine();
            Console.WriteLine("  массив              было: гор    мс  | стало: гор   маска  поле D+T  кандидаты  отбор  всего");
            MeasureV2("гряда 120×30", Band(120f, 30f));
            MeasureV2("хребет 300×60", Band(300f, 60f));
            MeasureV2("массив 240×240", Disc(120f));
            MeasureV2("страна 480×480", Disc(240f));
        }

        /// <summary>Вся цепочка слоя v2 на один массив (как MountainLayer.ComputeV2): переворот,
        /// маска с сушей, расстановка, прямоугольники — время и мусор на один пересчёт.</summary>
        public static void ReportLayer()
        {
            Console.WriteLine("Слой v2 на один пересчёт массива: медиана 5 прогонов.");
            foreach (var (name, polys) in new[] { ("массив 240×240", Disc(120f)), ("страна 480×480", Disc(240f)) })
            {
                var ms = new List<double>(); long bytes = 0; int count = 0;
                var data = new MountainQuadData();
                for (int run = 0; run < 6; run++)
                {
                    GC.Collect();
                    long a0 = GC.GetTotalAllocatedBytes(true);
                    var w = Stopwatch.StartNew();
                    var land = MountainQuads.LandInPlacementSpace(q => true);
                    var mask = MountainPlacement.BuildMask(MountainQuads.ToPlacementSpace(polys), land);
                    var placed = MountainPlacement.Place(mask, PlacementParams.Default);
                    data = new MountainQuadData();
                    MountainQuads.Build(placed, 0f, 500f, data);
                    w.Stop();
                    if (run > 0) { ms.Add(w.Elapsed.TotalMilliseconds); bytes = GC.GetTotalAllocatedBytes(true) - a0; }
                    count = data.Count;
                }
                ms.Sort();
                Console.WriteLine($"  {name,-18} гор {count,6}  {ms[ms.Count / 2],7:F1} мс  мусор {bytes / 1048576.0,6:F1} МБ");
            }
        }

        static void MeasureV2(string name, List<IReadOnlyList<Vector2>> polys)
        {
            var settings = new MountainSettings { Radius = 7f };
            var p = PlacementParams.Default;
            int oldCount = 0, newCount = 0;
            var oldMs = new List<double>();
            var parts = new List<double[]>();
            bool oldFailed = false;
            for (int run = 0; run < 6; run++)
            {
                // Старый путь — трижды (разогрев + 2): при R = 7 его растр мелкий, и шесть прогонов
                // подряд на «стране» не помещаются в память.
                if (run < 3 && !oldFailed)
                {
                    GC.Collect();
                    try
                    {
                        var ow = Stopwatch.StartNew();
                        var mask = MountainMask.FromPolygons(polys, MountainMask.ChooseCell(7f, 7f));
                        mask.Smooth((int)Math.Round(MountainSettings.MaskSmoothing / mask.Cell));
                        oldCount = MountainGeometry.BuildFromMask(mask, settings, out _).Count;
                        ow.Stop();
                        if (run > 0) oldMs.Add(ow.Elapsed.TotalMilliseconds);
                    }
                    catch (OutOfMemoryException) { oldFailed = true; }
                    GC.Collect();
                }
                Stopwatch w;

                var t = new double[5];
                w = Stopwatch.StartNew();
                var m2 = MountainPlacement.BuildMask(polys, null);
                t[0] = w.Elapsed.TotalMilliseconds;
                var field = MountainPlacement.BuildField(m2);
                t[1] = w.Elapsed.TotalMilliseconds;
                var cands = MountainPlacement.Candidates(field, p);
                t[2] = w.Elapsed.TotalMilliseconds;
                newCount = MountainPlacement.Select(cands, p).Count;
                t[3] = w.Elapsed.TotalMilliseconds;
                t[4] = t[3];
                t[3] -= t[2]; t[2] -= t[1]; t[1] -= t[0];
                if (run > 0) parts.Add(t);
            }
            double Med(IEnumerable<double> xs) { var l = new List<double>(xs); l.Sort(); return l[l.Count / 2]; }
            double P(int k) => Med(parts.ConvertAll(a => a[k]));
            string oldCol = oldFailed ? "    нет памяти" : $"{oldCount,9} {Med(oldMs),6:F0}";
            Console.WriteLine($"  {name,-18} {oldCol}  | {newCount,10} {P(0),7:F1} {P(1),9:F1} {P(2),10:F1} {P(3),6:F1} {P(4),6:F1}");
        }

        /// <summary>Полоса клеток — гряда.</summary>
        static List<IReadOnlyList<Vector2>> Band(float length, float width)
        {
            var polys = new List<IReadOnlyList<Vector2>>();
            for (float x = 0f; x <= length; x += 15f)
                for (float y = 0f; y <= width; y += 15f)
                    polys.Add(Cell(new Vector2(300f + x, 300f + y)));
            return polys;
        }

        /// <summary>Круг клеток — массив.</summary>
        static List<IReadOnlyList<Vector2>> Disc(float radius)
        {
            var polys = new List<IReadOnlyList<Vector2>>();
            var centre = new Vector2(600f, 600f);
            for (float x = -radius; x <= radius; x += 15f)
                for (float y = -radius; y <= radius; y += 15f)
                {
                    var q = new Vector2(centre.X + x, centre.Y + y);
                    if ((q - centre).Length() > radius) continue;
                    polys.Add(Cell(q));
                }
            return polys;
        }

        static IReadOnlyList<Vector2> Cell(Vector2 c) => new List<Vector2>
        {
            new Vector2(c.X - 7.5f, c.Y - 7.5f), new Vector2(c.X + 7.5f, c.Y - 7.5f),
            new Vector2(c.X + 7.5f, c.Y + 7.5f), new Vector2(c.X - 7.5f, c.Y + 7.5f),
        };
    }
}
