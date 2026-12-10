using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WorldGen.Generation.Mountains;
using L = WorldGen.Generation.Mountains.MountainAtlasLayout;

namespace MountainHarness
{
    /// <summary>
    /// Проверки выпечки атласа v2 (шаг 2). У каждой назван мутант, которого она ловит.
    /// Атлас печётся один раз на все проверки: это несколько секунд.
    /// </summary>
    static partial class Program
    {
        static AtlasBaker.VariantBake[] atlasVariants;
        static byte[] atlasRgba;

        static void AtlasChecks()
        {
            Console.WriteLine("── Атлас v2 ──");
            atlasVariants = AtlasBaker.Build();
            atlasRgba = AtlasBaker.Bake(atlasVariants);

            VariantNumbersFollowTheLayout();
            AtlasBakeRepeats();
            PngRoundTrips();
            CellsKeepTheirBorder();
            FootAndApexTouchTheFrame();
            LineIsThickAtApexAndAbsentAtFoot();
            GritStaysOnTheShadowSide();
            RidgesHaveSeveralPeaks();
            GritLevelsArePrefixes();
        }

        static byte Px(int x, int y, int ch) => atlasRgba[(y * L.WidthPx + x) * 4 + ch];

        /// <summary>Тушь в точке при наибольшей густоте (ядро) — самая широкая линия, какая бывает.</summary>
        static bool InkAt(int x, int y)
        {
            float a = Px(x, y, 3) / 255f, g = Px(x, y, 1) / 255f;
            return a > 0 && g <= a * MountainInk.Density(2, MountainSettings.Tiers) + 1f / L.DistanceRangePx;
        }

        static bool Plain(int v) => v < L.SingleStart + 8 || v >= L.GentleStart;

        /// <summary>Мутант: «start + roll·(count − 1)» или границы видов на единицу мимо.</summary>
        static void VariantNumbersFollowTheLayout()
        {
            bool ok = true;
            foreach (MountainKind k in Enum.GetValues(typeof(MountainKind)))
            {
                int lo = L.Variant(k, 0f), hi = L.Variant(k, 0.99999f);
                int count = k == MountainKind.Ridge ? L.RidgeCount : k == MountainKind.Gentle ? L.GentleCount : L.SingleCount;
                ok &= hi - lo + 1 == count && L.KindOf(lo) == k && L.KindOf(hi) == k;
            }
            var specs = AtlasBaker.Specs();
            ok &= specs.Length == L.VariantCount && L.Columns * L.Rows == L.VariantCount;
            for (int v = 0; v < specs.Length; v++) ok &= L.KindOf(v) == specs[v].Kind;
            Check("атлас: номера вариантов идут по раскладке видов", ok, "вид или диапазон варианта не сходится с раскладкой");
        }

        /// <summary>Мутант: случайность не от места горы, а от счётчика/времени.</summary>
        static void AtlasBakeRepeats()
        {
            var again = AtlasBaker.Bake(AtlasBaker.Build());
            Check("атлас: выпечка повторяется до байта", again.AsSpan().SequenceEqual(atlasRgba), "две выпечки разошлись");
        }

        /// <summary>Мутант: забытый байт фильтра строки или неверный порядок байтов размера.</summary>
        static void PngRoundTrips()
        {
            var back = Png.Decode(Png.Encode(atlasRgba, L.WidthPx, L.HeightPx), out int w, out int h);
            Check("атлас: PNG читается обратно тем же буфером", w == L.WidthPx && h == L.HeightPx && back.AsSpan().SequenceEqual(atlasRgba),
                  $"{w}×{h}, буфер {(back.AsSpan().SequenceEqual(atlasRgba) ? "тот же" : "другой")}");
        }

        /// <summary>Поле клетки: в 4 крайних точках нет ни тела, ни крошки, ни туши — иначе мипмап
        /// потянет краску соседнего варианта. Мутант: рамка горы во всю клетку (Margin забыт).</summary>
        static void CellsKeepTheirBorder()
        {
            int bad = 0; string first = null;
            foreach (var vb in atlasVariants)
                for (int y = 0; y < L.CellPx; y++)
                    for (int x = 0; x < L.CellPx; x++)
                    {
                        if (x >= 4 && y >= 4 && x < L.CellPx - 4 && y < L.CellPx - 4) continue;
                        int ax = vb.CellX + x, ay = vb.CellY + y;
                        if (Px(ax, ay, 0) > 0 || Px(ax, ay, 2) > 0 || InkAt(ax, ay)) { bad++; first ??= $"вариант {vb.Index} ({x},{y})"; }
                    }
            Check("атлас: поле клетки чистое", bad == 0, $"{bad} точек с краской у края; {first}");
        }

        /// <summary>Подошва — на нижней строке рамки, вершина — на верхней. Мутант: не перевернуть y
        /// (строки атласа идут вниз) — гора встанет вверх ногами.</summary>
        static void FootAndApexTouchTheFrame()
        {
            int bad = 0; string first = null;
            int top = L.Margin, bottom = L.Margin + L.FramePx - 1;
            foreach (var vb in atlasVariants)
            {
                int hi = int.MaxValue, lo = -1;
                for (int y = 0; y < L.CellPx; y++)
                    for (int x = 0; x < L.CellPx; x++)
                        if (Px(vb.CellX + x, vb.CellY + y, 0) >= 128) { hi = Math.Min(hi, y); lo = Math.Max(lo, y); }
                // Вершина — острие: заливка на половину покрытия начинается на точку-другую ниже рамки.
                bool ok = hi >= top - 1 && hi <= top + 3 && lo >= bottom - 2 && lo <= bottom + 1;
                if (!ok) { bad++; first ??= $"вариант {vb.Index}: тело со строки {hi} по {lo}, рамка {top}…{bottom}"; }
            }
            Check("атлас: подошва на низу рамки, вершина наверху", bad == 0, $"{bad} вариантов; {first}");
        }

        /// <summary>У вершины линия толще всего, у нижних концов контура её нет. Мутанты: сход
        /// наоборот (Taper от 1 − подъём); без обрыва PenFloor — низ обведён.</summary>
        static void LineIsThickAtApexAndAbsentAtFoot()
        {
            int bad = 0; string first = null;
            foreach (var vb in atlasVariants.Where(v => Plain(v.Index)))
            {
                var line = vb.Main.Line;
                int apexK = 0;
                for (int k = 1; k < line.Count; k++) if (line[k].Y > line[apexK].Y) apexK = k;
                var ap = vb.ToPx(line[apexK]);
                int ax = (int)ap.X, ay = (int)ap.Y;
                int maxA = 0;
                for (int y = 0; y < L.CellPx; y++)
                    for (int x = 0; x < L.CellPx; x++) maxA = Math.Max(maxA, Px(vb.CellX + x, vb.CellY + y, 3));
                bool apexOk = InkAt(ax, ay) && Px(ax, ay, 3) >= 0.8 * maxA;

                // Низ — только у одиночных 0–7. У купола (пологие) бок у подошвы почти отвесный, и
                // порог обрыва PenFloor набирается в точке-другой от земли — так же, как в приложении
                // (правило проверено в чистом слое: InkRulesHoldAtTheEnds); пиксель конца там ничего
                // не различает.
                bool feetOk = true;
                if (vb.Index < 8)
                foreach (var end in new[] { line[0], line[line.Count - 1] })
                {
                    var e = vb.ToPx(end);
                    feetOk &= !InkAt((int)e.X, Math.Min(vb.CellY + L.CellPx - 1, (int)e.Y));
                }
                if (!apexOk || !feetOk) { bad++; first ??= $"вариант {vb.Index}: вершина {(apexOk ? "ок" : "без жирной линии")}, низ {(feetOk ? "чист" : "обведён")}"; }
            }
            Check("атлас: линия жирная у вершины и сходит на нет к подошве", bad == 0, $"{bad} вариантов; {first}");
        }

        /// <summary>Свет из 160° — сверху слева, тень справа. Вся крошка одиночных гор правее
        /// вершины. Мутант: порог тени перевёрнут (InShadow по освещённой стороне).</summary>
        static void GritStaysOnTheShadowSide()
        {
            int bad = 0, total = 0; string first = null;
            foreach (var vb in atlasVariants.Where(v => Plain(v.Index)))
            {
                var line = vb.Main.Line;
                int apexK = 0;
                for (int k = 1; k < line.Count; k++) if (line[k].Y > line[apexK].Y) apexK = k;
                float apexX = vb.ToPx(line[apexK]).X;
                for (int y = 0; y < L.CellPx; y++)
                    for (int x = 0; x < L.CellPx; x++)
                    {
                        if (Px(vb.CellX + x, vb.CellY + y, 2) == 0) continue;
                        total++;
                        if (vb.CellX + x < apexX - 2) { bad++; first ??= $"вариант {vb.Index}: крошка на {x} при вершине {apexX - vb.CellX:F0}"; }
                    }
            }
            Check("атлас: крошка только на теневом склоне", total > 200 && bad == 0, $"точек крошки {total}, на свету {bad}; {first}");
        }

        /// <summary>У звена гряды на верхней кромке не меньше двух вершин, у простой одиночной и
        /// пологой — одна. Мутант: из звена рисуется только главная гора.</summary>
        static void RidgesHaveSeveralPeaks()
        {
            int bad = 0; string first = null;
            foreach (var vb in atlasVariants)
            {
                if (!(Plain(vb.Index) || vb.Spec.Kind == MountainKind.Ridge)) continue;
                var topRow = new List<int>();
                for (int x = 0; x < L.CellPx; x++)
                {
                    int t = -1;
                    for (int y = 0; y < L.CellPx; y++) if (Px(vb.CellX + x, vb.CellY + y, 0) >= 128) { t = y; break; }
                    if (t >= 0) topRow.Add(L.CellPx - t);   // высота: больше — выше
                }
                int peaks = CountPeaks(topRow, 3);
                bool ok = vb.Spec.Kind == MountainKind.Ridge ? peaks >= 2 : peaks == 1;
                if (!ok) { bad++; first ??= $"вариант {vb.Index} ({vb.Spec.Kind}): вершин {peaks}"; }
            }
            Check("атлас: у гряды несколько вершин, у одиночной одна", bad == 0, $"{bad} вариантов; {first}");
        }

        /// <summary>Вершины с перепадом не меньше prom точек до ближайшей более высокой.</summary>
        static int CountPeaks(List<int> h, int prom)
        {
            int peaks = 0;
            for (int i = 0; i < h.Count; i++)
            {
                if ((i > 0 && h[i - 1] > h[i]) || (i + 1 < h.Count && h[i + 1] > h[i])) continue;
                if (i > 0 && h[i - 1] == h[i]) continue;   // плато считаем по первой точке
                int leftMin = h[i], rightMin = h[i];
                bool leftHigher = false, rightHigher = false;
                for (int j = i - 1; j >= 0; j--) { leftMin = Math.Min(leftMin, h[j]); if (h[j] > h[i]) { leftHigher = true; break; } }
                for (int j = i + 1; j < h.Count; j++) { rightMin = Math.Min(rightMin, h[j]); if (h[j] > h[i]) { rightHigher = true; break; } }
                int key = Math.Max(leftHigher ? leftMin : 0, rightHigher ? rightMin : 0);
                if (!leftHigher && !rightHigher) key = 0;
                if (h[i] - key >= prom) peaks++;
            }
            return peaks;
        }

        /// <summary>Метки края (густота слоя 0) лежат в канале со значением 255 — видны на всех
        /// слоях. Мутант: уровни перевёрнуты (метки края получили 85 — видны только в ядре).</summary>
        static void GritLevelsArePrefixes()
        {
            int bad = 0, checkedMarks = 0, coreOnly = 0; string first = null;
            float d0 = MountainInk.Density(0, MountainSettings.Tiers);
            var marks = new List<MountainInk.GritMark>();
            foreach (var vb in atlasVariants.Where(v => v.Lobes.Length == 1))
            {
                var lb = vb.Main;
                MountainInk.PlaceGrit(lb.Shape, vb.Profile, 7f, d0, null, marks);
                foreach (var m in marks)
                {
                    var c = vb.ToPx(m.P);
                    checkedMarks++;
                    if (Px((int)c.X, (int)c.Y, 2) != 255) { bad++; first ??= $"вариант {vb.Index}, метка {m.Id}: B = {Px((int)c.X, (int)c.Y, 2)}"; }
                }
                for (int y = 0; y < L.CellPx; y++)
                    for (int x = 0; x < L.CellPx; x++) if (Px(vb.CellX + x, vb.CellY + y, 2) == 85) coreOnly++;
            }
            Check("атлас: метки края видны на всех слоях, ядро добавляет свои", checkedMarks > 50 && bad == 0 && coreOnly > 0,
                  $"меток края {checkedMarks}, не 255: {bad}; точек «только ядро» {coreOnly}; {first}");
        }
    }
}
