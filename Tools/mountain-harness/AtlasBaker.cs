using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using WorldGen.Generation.Mountains;
using L = WorldGen.Generation.Mountains.MountainAtlasLayout;

namespace MountainHarness
{
    /// <summary>
    /// Выпечка атласа гор v2 (docs/mountains-v2-spec.txt, «Отрисовка»; договор —
    /// MountainAtlasLayout). Каждый вариант — одна или несколько нынешних гор MountainShape,
    /// построенных ТЕМ ЖЕ путём, что в приложении (звено → LinkOutline → MoundBuilder), с той же
    /// тушью: контур MountainOutline, толщина MountainInk.HalfWidth, крошка MountainInk.PlaceGrit.
    ///
    /// Звено гряды и гора с плечом — несколько гор рядом, по образцу шаблонов прототипа (PEAKS).
    /// Рисуются в порядке маляра: меньшие раньше, главная последней; тело поздней закрывает
    /// линию и крошку ранних — видна только верхняя граница, как на рисунке пером.
    ///
    /// Всё случайное — от зерна горы, а оно от её места (MoundBuilder.SeedAt): каждому варианту
    /// отведено своё место в мире, поэтому выпечка повторяется до байта.
    /// </summary>
    static class AtlasBaker
    {
        const float R = 7f;
        const int SS = 4;                       // подвыборка 4×4 на точку атласа
        const float AtlasWaist = 0.3f;

        /// <summary>Одна гора варианта: сдвиг вдоль гряды (в R), доля высоты, доля ширины.</summary>
        public readonly struct Lobe
        {
            public readonly float Offset, Height, Width;
            public Lobe(float offset, float height, float width) { Offset = offset; Height = height; Width = width; }
        }

        public sealed class Spec
        {
            public MountainKind Kind;
            public float Sharp, Jag;
            public Lobe[] Lobes;
        }

        public sealed class LobeBake
        {
            public MountainShape Shape;
            public List<Vector2> Line = new List<Vector2>();
            public List<float> Hw = new List<float>();
            public List<MountainInk.GritMark> Grit = new List<MountainInk.GritMark>();
            public List<int> GritTier = new List<int>();
            public List<Vector2> Verts = new List<Vector2>();
            public List<int> Tris = new List<int>();
        }

        public sealed class VariantBake
        {
            public int Index;
            public Spec Spec;
            /// <summary>Горы в порядке рисования; главная — последняя.</summary>
            public LobeBake[] Lobes;
            public LiftSamples Profile;
            public float MinX, MaxX, MinY, MaxY, Sx, Sy;
            public int CellX, CellY;

            /// <summary>Мир (y вверх) → точка атласа (строки вниз).</summary>
            public Vector2 ToPx(Vector2 w)
                => new Vector2(CellX + L.Margin + (w.X - MinX) * Sx, CellY + L.Margin + (MaxY - w.Y) * Sy);

            public Vector2 ToWorld(float px, float py)
                => new Vector2(MinX + (px - CellX - L.Margin) / Sx, MaxY - (py - CellY - L.Margin) / Sy);

            public LobeBake Main => Lobes[Lobes.Length - 1];
        }

        // ── варианты ───────────────────────────────────────────────────────────────────────────

        public static Spec[] Specs()
        {
            var s = new List<Spec>();
            // Одиночные 0–7: одна гора, разная острота и выщербленность.
            float[] sharp = { 0.6f, 0.7f, 0.8f, 0.85f, 0.9f, 0.95f, 0.75f, 0.65f };
            float[] jag = { 0.03f, 0.04f, 0.02f, 0.03f, 0.05f, 0.03f, 0.04f, 0.02f };
            for (int i = 0; i < 8; i++)
                s.Add(new Spec { Kind = MountainKind.Single, Sharp = sharp[i], Jag = jag[i], Lobes = new[] { new Lobe(0, 1, 1) } });
            // Одиночные с плечом 8–15: плечо то слева, то справа (зеркала нет — свет один).
            for (int i = 0; i < 8; i++)
            {
                float side = i % 2 == 0 ? -1 : 1;
                float off = side * (0.75f + 0.05f * (i / 2));
                s.Add(new Spec
                {
                    Kind = MountainKind.Single, Sharp = sharp[(i + 3) % 8], Jag = jag[(i + 5) % 8],
                    Lobes = new[] { new Lobe(off, 0.5f + 0.04f * (i / 2), 0.6f), new Lobe(0, 1, 1) },
                });
            }
            // Звенья гряды 16–25: две-три вершины, как PEAKS прототипа.
            var ridges = new[]
            {
                new[] { new Lobe(0.6f, 0.75f, 0.8f), new Lobe(-0.6f, 1f, 0.8f) },
                new[] { new Lobe(-0.6f, 0.8f, 0.8f), new Lobe(0.6f, 1f, 0.8f) },
                new[] { new Lobe(-1.0f, 0.7f, 0.7f), new Lobe(1.0f, 0.8f, 0.7f), new Lobe(0f, 1f, 0.75f) },
                new[] { new Lobe(0.8f, 0.55f, 0.6f), new Lobe(-0.5f, 1f, 0.9f) },
                new[] { new Lobe(-0.8f, 0.55f, 0.6f), new Lobe(0.4f, 1f, 0.9f) },
                new[] { new Lobe(0f, 0.6f, 0.6f), new Lobe(-0.9f, 0.85f, 0.7f), new Lobe(0.9f, 1f, 0.7f) },
                new[] { new Lobe(0.7f, 0.9f, 0.8f), new Lobe(-0.7f, 1f, 0.8f) },
                new[] { new Lobe(0f, 0.75f, 0.7f), new Lobe(-1.0f, 0.9f, 0.7f), new Lobe(1.0f, 1f, 0.7f) },
                new[] { new Lobe(0.55f, 0.7f, 0.75f), new Lobe(-0.55f, 0.9f, 0.8f) },
                new[] { new Lobe(-0.9f, 0.6f, 0.65f), new Lobe(0.9f, 0.65f, 0.65f), new Lobe(0f, 1f, 0.8f) },
            };
            for (int i = 0; i < ridges.Length; i++)
                s.Add(new Spec { Kind = MountainKind.Ridge, Sharp = sharp[(i + 1) % 8], Jag = jag[i % 8], Lobes = ridges[i] });
            // Пологие 26–31: купол и синусоида, одна гора.
            float[] soft = { 0.15f, 0.25f, 0.3f, 0.35f, 0.2f, 0.4f };
            for (int i = 0; i < soft.Length; i++)
                s.Add(new Spec { Kind = MountainKind.Gentle, Sharp = soft[i], Jag = jag[(i + 2) % 8], Lobes = new[] { new Lobe(0, 1, 1) } });
            return s.ToArray();
        }

        // ── построение ─────────────────────────────────────────────────────────────────────────

        public static VariantBake[] Build()
        {
            var specs = Specs();
            var result = new VariantBake[specs.Length];
            for (int v = 0; v < specs.Length; v++) result[v] = BuildVariant(v, specs[v]);
            return result;
        }

        static VariantBake BuildVariant(int index, Spec spec)
        {
            // Своё место в мире на каждый вариант: от места — зерно горы, а от зерна — выщербины и крошка.
            var origin = new Vector2(1000f + 613f * index, 400f + 97f * index);
            float target = L.Aspect(spec.Kind);
            float hf = 2.6f;
            VariantBake vb = null;
            // Высота подбирается под пропорции вида: подошва от неё не зависит, поэтому — несколько
            // приближений, а не одна пропорция.
            for (int iter = 0; iter < 10; iter++)
            {
                vb = Assemble(index, spec, origin, hf);
                float w = vb.MaxX - vb.MinX, h = vb.MaxY - vb.MinY;
                float want = w / target;
                if (Math.Abs(h - want) < 0.002f * want) break;
                float foot = vb.Main.Shape.Centre.Y - vb.MinY;
                hf *= Math.Max(0.2f, (want - foot) / Math.Max(1e-3f, h - foot));
            }
            return vb;
        }

        static VariantBake Assemble(int index, Spec spec, Vector2 origin, float hf)
        {
            // Перехват 0,3, а не 0,95, как в гряде: там соседи закрывают бока подошвы, а у отдельного
            // спрайта почти прямоугольная подошва даёт отвесный «плинтус» и почти не имеет теневого склона.
            var settings = new MountainSettings { Radius = R, Sharp = spec.Sharp, Jag = spec.Jag, HeightFactor = hf, Waist = AtlasWaist };
            var profile = settings.Profile();
            var lobes = new LobeBake[spec.Lobes.Length];
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            float d0 = MountainInk.Density(0, MountainSettings.Tiers);
            float d1 = MountainInk.Density(1, MountainSettings.Tiers);
            float d2 = MountainInk.Density(2, MountainSettings.Tiers);

            for (int k = 0; k < spec.Lobes.Length; k++)
            {
                var lobe = spec.Lobes[k];
                var mid = origin + new Vector2(lobe.Offset * R, 0f);
                float half = R * lobe.Width, len = 1.6f * R * lobe.Width;
                var link = new AxisLink
                {
                    Mid = mid, Tan = new Vector2(1f, 0f), MidW = half, MidDepth = half, Length = len,
                    // Концы НЕ свободны — как у звена внутри гряды: подошва растянута (Stretch 1,9).
                    // Со свободными концами гора уже 1,6R, и под пропорции её пришлось бы сплющить.
                    FreeStart = false, FreeEnd = false, Tier = 1, TierScale = 1f, HeightJitter = lobe.Height,
                };
                for (int i = 0; i <= 8; i++)
                {
                    link.Pts.Add(mid + new Vector2(len * (i / 8f - 0.5f), 0f));
                    link.Ws.Add(half);
                }
                var shapes = MountainGeometry.Build(new List<AxisLink> { link }, settings);
                if (shapes.Count == 0) throw new InvalidOperationException($"вариант {index}: гора {k} не построилась");

                var lb = new LobeBake { Shape = shapes[0] };
                MountainTriangulation.Fill(lb.Shape, profile, lb.Verts, lb.Tris);
                var radii = new List<float>();
                var rise = new List<float>();
                MountainOutline.Build(lb.Shape, profile, lb.Line, radii);
                MountainOutline.Heights(lb.Line, rise);
                foreach (float r in rise) lb.Hw.Add(MountainInk.HalfWidth(r, lb.Shape, R, 1f));

                // Крошка — при наибольшей густоте (ядро); слой массы отбирает свою долю по номеру.
                MountainInk.PlaceGrit(lb.Shape, profile, R, d2, null, lb.Grit);
                int c0 = MountainInk.MarkCount(lb.Shape.FootArea, R, d0, out _);
                int c1 = MountainInk.MarkCount(lb.Shape.FootArea, R, d1, out _);
                foreach (var m in lb.Grit) lb.GritTier.Add(m.Id <= c0 ? 0 : m.Id <= c1 ? 1 : 2);

                foreach (var p in lb.Verts)
                {
                    minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                    minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
                }
                lobes[k] = lb;
            }

            // Порядок маляра внутри варианта: ниже — раньше, главная — последней.
            Array.Sort(lobes, (a, b) => a.Shape.Height.CompareTo(b.Shape.Height));

            L.CellOrigin(index, out int cx, out int cy);
            return new VariantBake
            {
                Index = index, Spec = spec, Lobes = lobes, Profile = profile,
                MinX = minX, MaxX = maxX, MinY = minY, MaxY = maxY,
                Sx = L.FramePx / (maxX - minX), Sy = L.FramePx / (maxY - minY),
                CellX = cx, CellY = cy,
            };
        }

        // ── растр ──────────────────────────────────────────────────────────────────────────────

        public static byte[] Bake(VariantBake[] variants)
        {
            var rgba = new byte[L.WidthPx * L.HeightPx * 4];
            foreach (var vb in variants) BakeCell(vb, rgba);
            return rgba;
        }

        static void BakeCell(VariantBake vb, byte[] rgba)
        {
            int n = L.CellPx;
            var union = new bool[n * n * SS * SS];
            var bestScore = new float[n * n];
            var bestD = new float[n * n];
            var bestHw = new float[n * n];
            var grit = new byte[n * n];
            for (int i = 0; i < bestScore.Length; i++) { bestScore[i] = float.MaxValue; bestD[i] = float.MaxValue; }
            float reach = L.DistanceRangePx / vb.Sx;   // дальше этого расстояние всё равно упрётся в 255

            foreach (var lb in vb.Lobes)
            {
                // Тело этой горы: подвыборка; что оно закрыло — линии и крошка прежних гор не видны.
                var own = new bool[n * n * SS * SS];
                for (int t = 0; t + 2 < lb.Tris.Count; t += 3)
                    FillTriangle(vb, lb.Verts[lb.Tris[t]], lb.Verts[lb.Tris[t + 1]], lb.Verts[lb.Tris[t + 2]], own);
                for (int p = 0; p < n * n; p++)
                {
                    int cnt = 0;
                    for (int s = 0; s < SS * SS; s++) if (own[p * SS * SS + s]) { cnt++; union[p * SS * SS + s] = true; }
                    if (cnt * 2 >= SS * SS) { bestScore[p] = float.MaxValue; bestD[p] = float.MaxValue; bestHw[p] = 0; grit[p] = 0; }
                }

                // Линия: ближайший край штриха — по наименьшему (расстояние − полутолщина).
                for (int i = 0; i + 1 < lb.Line.Count; i++)
                {
                    float h0 = lb.Hw[i], h1 = lb.Hw[i + 1];
                    if (h0 <= 0 && h1 <= 0) continue;
                    Vector2 a = lb.Line[i], b = lb.Line[i + 1];
                    var pa = vb.ToPx(a); var pb = vb.ToPx(b);
                    float padPx = L.DistanceRangePx;
                    int x0 = Clamp((int)Math.Floor(Math.Min(pa.X, pb.X) - padPx) - vb.CellX, n), x1 = Clamp((int)Math.Ceiling(Math.Max(pa.X, pb.X) + padPx) - vb.CellX, n);
                    int y0 = Clamp((int)Math.Floor(Math.Min(pa.Y, pb.Y) - padPx * vb.Sy / vb.Sx) - vb.CellY, n), y1 = Clamp((int)Math.Ceiling(Math.Max(pa.Y, pb.Y) + padPx * vb.Sy / vb.Sx) - vb.CellY, n);
                    Vector2 ab = b - a;
                    float ll = Math.Max(1e-12f, ab.LengthSquared());
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            var w = vb.ToWorld(vb.CellX + x + 0.5f, vb.CellY + y + 0.5f);
                            float t = Math.Clamp(Vector2.Dot(w - a, ab) / ll, 0f, 1f);
                            float d = Vector2.Distance(w, a + ab * t);
                            if (d > reach) continue;
                            float hw = h0 + (h1 - h0) * t;
                            float score = d - hw;
                            int p = y * n + x;
                            if (score < bestScore[p]) { bestScore[p] = score; bestD[p] = d; bestHw[p] = hw; }
                        }
                }

                // Крошка: прямоугольник 1 × 0,7 стороны, покрытие не меньше половины.
                for (int g = 0; g < lb.Grit.Count; g++)
                {
                    var m = lb.Grit[g];
                    byte level = L.GritLevel(lb.GritTier[g]);
                    var c = vb.ToPx(m.P);
                    float hx = 0.5f * m.Size * vb.Sx, hy = 0.35f * m.Size * vb.Sy;
                    int x0 = Clamp((int)Math.Floor(c.X - hx) - vb.CellX, n), x1 = Clamp((int)Math.Ceiling(c.X + hx) - vb.CellX, n);
                    int y0 = Clamp((int)Math.Floor(c.Y - hy) - vb.CellY, n), y1 = Clamp((int)Math.Ceiling(c.Y + hy) - vb.CellY, n);
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            int cnt = 0;
                            for (int sy = 0; sy < SS; sy++)
                                for (int sx = 0; sx < SS; sx++)
                                {
                                    float px = vb.CellX + x + (sx + 0.5f) / SS, py = vb.CellY + y + (sy + 0.5f) / SS;
                                    if (Math.Abs(px - c.X) <= hx && Math.Abs(py - c.Y) <= hy) cnt++;
                                }
                            int p = y * n + x;
                            if (cnt * 2 >= SS * SS && level > grit[p]) grit[p] = level;
                        }
                }
            }

            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int p = y * n + x;
                    int cnt = 0;
                    for (int s = 0; s < SS * SS; s++) if (union[p * SS * SS + s]) cnt++;
                    int o = ((vb.CellY + y) * L.WidthPx + vb.CellX + x) * 4;
                    rgba[o] = (byte)Math.Round(255.0 * cnt / (SS * SS));
                    rgba[o + 1] = Unit(bestD[p] * vb.Sx / L.DistanceRangePx);
                    rgba[o + 2] = grit[p];
                    rgba[o + 3] = bestHw[p] > 0 ? Math.Max((byte)1, Unit(bestHw[p] * vb.Sx / L.DistanceRangePx)) : (byte)0;
                }
        }

        static void FillTriangle(VariantBake vb, Vector2 wa, Vector2 wb, Vector2 wc, bool[] cov)
        {
            int n = L.CellPx;
            Vector2 a = vb.ToPx(wa) - new Vector2(vb.CellX, vb.CellY);
            Vector2 b = vb.ToPx(wb) - new Vector2(vb.CellX, vb.CellY);
            Vector2 c = vb.ToPx(wc) - new Vector2(vb.CellX, vb.CellY);
            float area = Cross(b - a, c - a);
            if (Math.Abs(area) < 1e-9f) return;
            int x0 = Clamp((int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)) * SS), n * SS);
            int x1 = Clamp((int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X)) * SS) + 1, n * SS);
            int y0 = Clamp((int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)) * SS), n * SS);
            int y1 = Clamp((int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y)) * SS) + 1, n * SS);
            for (int sy = y0; sy < y1; sy++)
                for (int sx = x0; sx < x1; sx++)
                {
                    var q = new Vector2((sx + 0.5f) / SS, (sy + 0.5f) / SS);
                    float e0 = Cross(b - a, q - a), e1 = Cross(c - b, q - b), e2 = Cross(a - c, q - c);
                    bool inside = area > 0 ? e0 >= 0 && e1 >= 0 && e2 >= 0 : e0 <= 0 && e1 <= 0 && e2 <= 0;
                    if (!inside) continue;
                    int px = sx / SS, py = sy / SS;
                    cov[(py * n + px) * SS * SS + (sy % SS) * SS + (sx % SS)] = true;
                }
        }

        static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
        static int Clamp(int v, int n) => v < 0 ? 0 : v > n ? n : v;
        static byte Unit(float v) => (byte)Math.Round(255.0 * Math.Clamp(v, 0f, 1f));

        // ── файлы ──────────────────────────────────────────────────────────────────────────────

        public static string RepoRoot()
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Assets"))) dir = dir.Parent;
            return dir?.FullName ?? Directory.GetCurrentDirectory();
        }

        /// <summary>В Resources — чтобы слой грузил атлас сам (Resources.Load), без связи в сцене.</summary>
        public static string AtlasPath => Path.Combine(RepoRoot(), "Assets", "Resources", "Mountains", "mountain-atlas.png");

        /// <summary>Режим atlas: выпечка, файл атласа (не поверх ручной работы без --force) и превью.</summary>
        public static int Run(bool force)
        {
            var variants = Build();
            var rgba = Bake(variants);
            var png = Png.Encode(rgba, L.WidthPx, L.HeightPx);

            string path = AtlasPath;
            if (File.Exists(path) && !force)
            {
                if (File.ReadAllBytes(path).AsSpan().SequenceEqual(png))
                    Console.WriteLine($"{path}: без изменений");
                else
                {
                    Console.WriteLine($"{path} уже есть и отличается от выпечки — не перезаписываю (возможно, дорисован руками). Перезаписать: atlas --force");
                    return 1;
                }
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, png);
                Console.WriteLine($"{path}: {L.VariantCount} вариантов, {png.Length / 1024} КБ");
            }

            string look = Path.Combine(RepoRoot(), "Tools", "mountain-harness", "atlas-look.png");
            File.WriteAllBytes(look, AtlasLook.Render(rgba));
            Console.WriteLine($"{look}: превью как в шейдере (слои 0, 1, 2 вблизи; слой 1 вдвое дальше)");
            return 0;
        }
    }
}
