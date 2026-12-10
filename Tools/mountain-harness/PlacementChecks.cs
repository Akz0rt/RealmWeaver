using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using WorldGen.Generation.Mountains;

namespace MountainHarness
{
    /// <summary>
    /// Проверки расстановки v2 (docs/mountains-v2-spec.txt, раздел «Проверки стенда»).
    ///
    /// Эталон формул — прототип docs/mountains-v2-prototype.html. Его ответ на пример sample()
    /// снят скриптом proto-golden.mjs в golden-v2.json; здесь C# считает то же и сверяется.
    /// У каждой проверки рядом назван мутант, которого она ловит.
    /// </summary>
    static partial class Program
    {
        static void PlacementV2Checks()
        {
            Console.WriteLine("── Расстановка v2 ──");
            HashMatchesPrototype();
            DistanceMatchesPrototype();
            CandidatesMatchPrototype();
            MountainsMatchPrototype();
            PlacementIsAnchoredToTheWorld();
            NoPairIsTooClose();
            StrokeChangesOnlyItsNeighbourhood();
            NoMountainsOnWaterOrShallows();
            VerticalRidgeKeepsItsFoothills();
            NarrowStrokeFallsOffToTheEdge();
            PeakFloorBarelyTouchesABlob();
        }

        // ── эталон ─────────────────────────────────────────────────────────────────────────────

        static JsonElement goldenRoot;
        static bool goldenLoaded;

        static JsonElement Golden()
        {
            if (goldenLoaded) return goldenRoot;
            string path = Path.Combine(AppContext.BaseDirectory, "golden-v2.json");
            if (!File.Exists(path)) path = Path.Combine(Directory.GetCurrentDirectory(), "Tools", "mountain-harness", "golden-v2.json");
            if (!File.Exists(path)) path = "golden-v2.json";
            goldenRoot = JsonDocument.Parse(File.ReadAllText(path)).RootElement;
            goldenLoaded = true;
            return goldenRoot;
        }

        /// <summary>Маска примера ровно такой, какой её видит computeD прототипа: рамка NP×NP,
        /// шаг 2, поле в одну ячейку (начало координат рамки = −1 ячейка мира).</summary>
        internal static MountainMask GoldenMask()
        {
            var g = Golden();
            int np = g.GetProperty("grid").GetProperty("np").GetInt32();
            float cell = g.GetProperty("grid").GetProperty("cell").GetSingle();
            int origin = g.GetProperty("grid").GetProperty("originCells").GetInt32();
            var bits = Convert.FromBase64String(g.GetProperty("maskBase64").GetString());
            var cells = new byte[np * np];
            for (int k = 0; k < cells.Length; k++) cells[k] = (byte)((bits[k >> 3] >> (k & 7)) & 1);
            return new MountainMask { W = np, H = np, Cell = cell, Ox = origin * cell, Oy = origin * cell, Cells = cells };
        }

        static int ProtoId(int i, int j) => i * 10000 + j;

        /// <summary>Номер варианта так, как его выбирает прототип: вид горы плюс бросок. В слое
        /// хранится вид и бросок, а не номер — номера появятся с атласом.</summary>
        static int ProtoVariant(PlacedMountain m)
        {
            switch (m.Kind)
            {
                case MountainKind.Ridge: return new[] { 3, 4, 5 }[(int)Math.Floor(m.VariantRoll * 3)];
                case MountainKind.Gentle: return 2;
                default: return new[] { 0, 1, 6, 7, 3 }[(int)Math.Floor(m.VariantRoll * 5)];
            }
        }

        static bool Close(double a, double b, double rel = 2e-5, double abs = 1e-4)
            => Math.Abs(a - b) <= Math.Max(abs, rel * Math.Max(Math.Abs(a), Math.Abs(b)));

        /// <summary>Мутант: перенести хэш со знаковыми сдвигами (JS «>>>» — беззнаковый). Совпадение
        /// побитное — иначе каждая случайность расстановки поедет.</summary>
        static void HashMatchesPrototype()
        {
            var g = Golden();
            int bad = 0;
            foreach (var h in g.GetProperty("hashes").EnumerateArray())
            {
                double v = WorldNoise.Hash(h.GetProperty("i").GetInt32(), h.GetProperty("j").GetInt32(), h.GetProperty("s").GetInt32());
                if (v != h.GetProperty("v").GetDouble()) bad++;
            }
            Check("v2: хэш мира совпадает с прототипом побитно", bad == 0, $"{bad} расхождений");

            bad = 0;
            var p = PlacementParams.Default;
            foreach (var n in g.GetProperty("noise").EnumerateArray())
            {
                double v = WorldNoise.PeakNoise(n.GetProperty("x").GetDouble(), n.GetProperty("y").GetDouble(), p);
                if (Math.Abs(v - n.GetProperty("v").GetDouble()) > 1e-12) bad++;
            }
            Check("v2: шум вершин совпадает с прототипом", bad == 0, $"{bad} расхождений");
        }

        /// <summary>Мутант: поле в ячейках, а не в единицах мира (×cell забыт) — maxD вдвое меньше.</summary>
        static void DistanceMatchesPrototype()
        {
            var field = MountainPlacement.BuildField(GoldenMask());
            double want = Golden().GetProperty("maxD").GetDouble();
            Check("v2: поле D совпадает с прототипом (maxD)", Close(field.MaxD, want, 1e-6, 1e-4),
                  $"maxD {field.MaxD:F4}, у прототипа {want:F4}");
        }

        /// <summary>Каждый кандидат прототипа есть и здесь, с теми же полями. Мутанты — любая
        /// формула шага 4: забытый шум, «пол» без спада, tx от ∇D, а не поперёк него.</summary>
        static void CandidatesMatchPrototype()
        {
            var p = PlacementParams.Default;
            var field = MountainPlacement.BuildField(GoldenMask());
            var mine = MountainPlacement.Candidates(field, p).ToDictionary(c => ProtoId(c.I, c.J));
            var want = Golden().GetProperty("candidates");

            int missing = 0, wrong = 0, total = 0;
            string first = null;
            foreach (var w in want.EnumerateArray())
            {
                total++;
                int id = w.GetProperty("id").GetInt32();
                if (!mine.TryGetValue(id, out var c)) { missing++; first ??= $"нет кандидата {id}"; continue; }
                var cap = w.GetProperty("hwCap");
                double wantCap = cap.ValueKind == JsonValueKind.Null ? double.PositiveInfinity : cap.GetDouble();
                bool ok = Close(c.X, w.GetProperty("x").GetDouble()) && Close(c.Y, w.GetProperty("y").GetDouble())
                       && Close(c.R, w.GetProperty("r").GetDouble()) && Close(c.D, w.GetProperty("d").GetDouble())
                       && Close(c.Tx, w.GetProperty("tx").GetDouble(), 1e-4, 1e-4)
                       && Close(c.Pr, w.GetProperty("pr").GetDouble())
                       && (double.IsInfinity(wantCap) ? double.IsInfinity(c.HwCap) : Close(c.HwCap, wantCap, 1e-4))
                       && Close(c.Pri, w.GetProperty("pri").GetDouble());
                if (!ok) { wrong++; first ??= $"кандидат {id}: r {c.R:F5} / {w.GetProperty("r").GetDouble():F5}"; }
            }
            int extra = mine.Count - (total - missing);
            Check("v2: кандидаты совпадают с прототипом", missing == 0 && extra == 0 && wrong <= total / 1000,
                  $"из {total}: нет {missing}, лишних {extra}, с другими полями {wrong}; {first}");
        }

        /// <summary>Отбор жадный и разрывный: сдвиг в последнем знаке может перевернуть одно решение,
        /// поэтому требуется не полное совпадение, а почти полное. Мутанты — метрика без анизотропии,
        /// «≤» вместо «&lt;», сортировка по возрастанию приоритета — дают сотни расхождений.</summary>
        static void MountainsMatchPrototype()
        {
            var p = PlacementParams.Default;
            var mine = MountainPlacement.Place(GoldenMask(), p);
            var want = Golden().GetProperty("mountains");
            var byId = mine.ToDictionary(m => ProtoId(m.I, m.J));

            int total = 0, missing = 0, wrong = 0, orderBad = 0, k = 0;
            string first = null;
            foreach (var w in want.EnumerateArray())
            {
                total++;
                int id = w.GetProperty("id").GetInt32();
                if (!byId.TryGetValue(id, out var m)) { missing++; first ??= $"нет горы {id}"; continue; }
                bool ok = m.Tier == w.GetProperty("tier").GetInt32() && ProtoVariant(m) == w.GetProperty("v").GetInt32()
                       && Close(m.HalfWidth, w.GetProperty("hw").GetDouble()) && Close(m.Height, w.GetProperty("hh").GetDouble())
                       && Close(m.BaseY, w.GetProperty("by").GetDouble()) && Close(m.R, w.GetProperty("r").GetDouble());
                if (!ok) { wrong++; first ??= $"гора {id}: слой {m.Tier}/{w.GetProperty("tier").GetInt32()}, hw {m.HalfWidth:F4}/{w.GetProperty("hw").GetDouble():F4}"; }
            }
            int extra = mine.Count - (total - missing);

            // Порядок маляра — среди ОБЩИХ гор: одна пропавшая не должна сдвигать все остальные.
            var wantIds = new HashSet<int>(want.EnumerateArray().Select(w => w.GetProperty("id").GetInt32()));
            var mineOrder = mine.Select(m => ProtoId(m.I, m.J)).Where(wantIds.Contains).ToList();
            var common = new HashSet<int>(mineOrder);
            var wantOrder = want.EnumerateArray().Select(w => w.GetProperty("id").GetInt32()).Where(common.Contains).ToList();
            for (k = 0; k < mineOrder.Count; k++) if (mineOrder[k] != wantOrder[k]) orderBad++;

            int limit = Math.Max(2, total / 200);
            Check("v2: горы совпадают с прототипом", missing + extra <= limit && wrong <= limit && orderBad <= 2 * limit,
                  $"у прототипа {total}, здесь {mine.Count}: нет {missing}, лишних {extra}, с другими атрибутами {wrong}, не на своём месте в порядке маляра {orderBad}; {first}");
            Console.WriteLine($"        (гор {mine.Count}; расхождений: нет {missing}, лишних {extra}, атрибутов {wrong})");
        }

        // ── свойства ───────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Детерминизм «рельеф → горы» не зависит от рамки массива. Тот же хребет строится один и
        /// вместе с далёким посторонним кусочком (рамка растёт, начало сетки сдвигается) — горы
        /// хребта обязаны совпасть до бита. Мутант: сетка маски от габаритов (как в FromPolygons),
        /// а не от начала мира — поле съезжает на долю ячейки, и горы плывут.
        /// </summary>
        static void PlacementIsAnchoredToTheWorld()
        {
            var p = PlacementParams.Default;
            var ridge = new List<IReadOnlyList<Vector2>> { Capsule(new Vector2(31.3f, 47.9f), new Vector2(190.7f, 101.1f), 17.3f) };
            var withFar = new List<IReadOnlyList<Vector2>>(ridge) { Disc(new Vector2(-403.7f, 611.9f), 12.1f) };

            var a = MountainPlacement.Place(MountainPlacement.BuildMask(ridge, null), p);
            var b = MountainPlacement.Place(MountainPlacement.BuildMask(withFar, null), p)
                                     .Where(m => m.X > 0 && m.Y < 300).ToList();
            var again = MountainPlacement.Place(MountainPlacement.BuildMask(ridge, null), p);

            Check("v2: детерминизм — тот же рельеф даёт тот же список", SameList(a, again), "повторный счёт разошёлся");
            Check("v2: горы привязаны к миру, а не к рамке массива", a.Count > 10 && SameList(a, b),
                  $"гор {a.Count} и {b.Count}; первое расхождение: {FirstDiff(a, b)}");
        }

        /// <summary>Мутанты: метрика без ×anisotropy по y; ячейка хэш-сетки меньше 2·rMax·σ (соседи
        /// за 3×3 не видны); «≤» вместо «&lt;». Проверка — перебором всех пар, без сетки.</summary>
        static void NoPairIsTooClose()
        {
            var p = PlacementParams.Default;
            var sets = new[]
            {
                ("пример", MountainPlacement.Place(GoldenMask(), p)),
                ("клякса", MountainPlacement.Place(MountainPlacement.BuildMask(new List<IReadOnlyList<Vector2>> { Disc(new Vector2(0, 0), 90f) }, null), p)),
            };
            foreach (var (name, ms) in sets)
            {
                int bad = 0;
                for (int i = 0; i < ms.Count; i++)
                    for (int j = i + 1; j < ms.Count; j++)
                    {
                        double dx = ms[i].X - ms[j].X, dy = (ms[i].Y - ms[j].Y) * p.Anisotropy;
                        double lim = p.Sigma * (ms[i].R + ms[j].R);
                        if (dx * dx + dy * dy < lim * lim * (1 - 1e-6)) bad++;
                    }
                Check($"v2: мин. шаг σ·(rᵢ+rⱼ) в анизотропной метрике — {name}", ms.Count > 50 && bad == 0,
                      $"гор {ms.Count}, пар ближе допуска {bad}");
            }
        }

        /// <summary>
        /// Мазок в углу массива меняет горы только рядом с собой: дальше maxD + 2·rMax от мазка —
        /// ни одной изменённой. Сравниваются ДВА ПОЛНЫХ пересчёта, до и после, поэтому ловится
        /// и каскад жадного отбора. Мутант: зерно от массива (число гор, рамка) — меняется всё.
        /// </summary>
        static void StrokeChangesOnlyItsNeighbourhood()
        {
            var p = PlacementParams.Default;
            var massif = Rect(-150f, -60f, 150f, 60f);
            var strokeC = new Vector2(140f, 55f);
            float strokeR = 14f;
            var before = MountainPlacement.Place(MountainPlacement.BuildMask(new List<IReadOnlyList<Vector2>> { massif }, null), p);
            var afterMask = MountainPlacement.BuildMask(new List<IReadOnlyList<Vector2>> { massif, Disc(strokeC, strokeR) }, null);
            var field = MountainPlacement.BuildField(afterMask);
            var after = MountainPlacement.Place(afterMask, p);

            double zone = field.MaxD + 2 * p.RMaxR * p.R;
            var old = before.ToDictionary(m => (m.I, m.J));
            var now = after.ToDictionary(m => (m.I, m.J));
            double far = 0;
            int changed = 0;
            foreach (var kv in old)
                if (!now.TryGetValue(kv.Key, out var m) || !Same(m, kv.Value)) { changed++; far = Math.Max(far, Dist(kv.Value, strokeC, strokeR)); }
            foreach (var kv in now)
                if (!old.ContainsKey(kv.Key)) { changed++; far = Math.Max(far, Dist(kv.Value, strokeC, strokeR)); }

            Check("v2: локальность — мазок не трогает горы дальше maxD + 2·rMax", changed > 0 && far <= zone,
                  $"изменено {changed}, дальнее изменение в {far:F1} ед. от мазка при зоне {zone:F1}");
            Console.WriteLine($"        (изменено {changed} из {before.Count}; дальнее — {far:F1} ед., зона {zone:F1})");
        }

        /// <summary>Мутанты: не подрезать по суше; не уменьшать r до D/0,35 у мелкого края.</summary>
        static void NoMountainsOnWaterOrShallows()
        {
            var p = PlacementParams.Default;
            Func<Vector2, bool> isLand = q => q.X < 40f;   // восточнее x = 40 — море
            var mask = MountainPlacement.BuildMask(new List<IReadOnlyList<Vector2>> { Rect(-120f, -50f, 120f, 50f) }, isLand);
            var field = MountainPlacement.BuildField(mask);
            var ms = MountainPlacement.Place(mask, p);

            int wet = ms.Count(m => !isLand(new Vector2(m.X, m.Y)));
            int shallow = ms.Count(m => !m.FromPeak && field.SampleD(m.X, m.Y) < 0.35 * m.R - 1e-9);
            // Мутант «не уменьшать r до D/0,35» при шаге растра 2 ЭКВИВАЛЕНТЕН (проверено): внутри
            // массы D не меньше одной ячейки — 2 ед., и правило срабатывает лишь при r > 5,7, а у
            // кромки r ≈ rMin. Проверка — страховка на случай другого шага или чисел; прогон без
            // «пола» добавлен потому, что с полом правило выключено и формально (peak > k·D).
            var flat = MountainPlacement.Place(mask, p.With(floor: 0));
            int shallowFlat = flat.Count(m => field.SampleD(m.X, m.Y) < 0.35 * m.R - 1e-9);
            Check("v2: нет гор на воде", ms.Count > 20 && wet == 0, $"гор {ms.Count}, на воде {wet}");
            Check("v2: нет гор с D < 0,35·r (кроме гор от «пола»)", shallow == 0 && shallowFlat == 0,
                  $"{shallow} гор у самой кромки, без «пола» — {shallowFlat}");
        }

        /// <summary>
        /// Вертикальная гряда: главная вершина не шире своей доли гряды, и по бокам гребня видны
        /// предгорья. Мутант: без ограничения hw ≤ Pw·T/|n.x| — широкие вершины закрывают бока.
        /// </summary>
        static void VerticalRidgeKeepsItsFoothills()
        {
            var p = PlacementParams.Default;
            double R = p.R;
            float cx = 0f;
            var mask = MountainPlacement.BuildMask(new List<IReadOnlyList<Vector2>> { Rect(cx - 2f * 7f, -150f, cx + 2f * 7f, 150f) }, null);
            var ms = MountainPlacement.Place(mask, p).Where(m => Math.Abs(m.Y) < 120).ToList();

            var crest = ms.Where(m => m.FromPeak && Math.Abs(m.X - cx) < 0.5 * R).ToList();
            int wide = crest.Count(m => m.HalfWidth > p.PeakWidthPerHalfWidth * m.Thickness * 1.05);
            int left = ms.Count(m => m.X < cx - 1.2 * R), right = ms.Count(m => m.X > cx + 1.2 * R);
            Check("v2: вертикальная гряда — вершины гребня не шире Pw·T", crest.Count > 5 && wide == 0,
                  $"на гребне {crest.Count}, шире допуска {wide}");
            // Предгорий по каждую сторону — хотя бы по одной на 4R длины гряды (240 ед. → 8).
            Check("v2: вертикальная гряда — предгорья по обе стороны", left >= 8 && right >= 8,
                  $"слева {left}, справа {right}");
        }

        /// <summary>
        /// Перепад: прямой мазок полушириной 2R — на гребне крупные горы от «пола», к краю — мелкие.
        /// Мутанты: «пол» без спада (γ = 0) — у края тоже крупные; «пол» выключен — на гребне мелкие.
        /// </summary>
        static void NarrowStrokeFallsOffToTheEdge()
        {
            var p = PlacementParams.Default;
            double R = p.R;
            var mask = MountainPlacement.BuildMask(new List<IReadOnlyList<Vector2>> { Rect(-150f, -2f * 7f, 150f, 2f * 7f) }, null);
            var field = MountainPlacement.BuildField(mask);
            var ms = MountainPlacement.Place(mask, p).Where(m => Math.Abs(m.X) < 120).ToList();

            var crest = ms.Where(m => field.SampleD(m.X, m.Y) >= 0.85 * m.Thickness).Select(m => (double)m.R).OrderBy(r => r).ToList();
            var edge = ms.Where(m => field.SampleD(m.X, m.Y) <= 0.15 * m.Thickness).Select(m => (double)m.R).ToList();
            double crestMedian = crest.Count > 0 ? crest[crest.Count / 2] : 0;
            double edgeMax = edge.Count > 0 ? edge.Max() : double.PositiveInfinity;
            Check("v2: перепад — на гребне r ≥ 0,8·Pk·R", crest.Count >= 5 && crestMedian >= 0.8 * p.PeakFloorR * R,
                  $"гор на гребне {crest.Count}, медиана r {crestMedian:F2}, порог {0.8 * p.PeakFloorR * R:F2}");
            Check("v2: перепад — у края r ≤ 2·rMin", edge.Count >= 5 && edgeMax <= 2 * p.RMinR * R,
                  $"гор у края {edge.Count}, наибольшая r {edgeMax:F2}, порог {2 * p.RMinR * R:F2}");
        }

        /// <summary>
        /// В широкой кляксе «пол» почти ничего не меняет: k·D там больше пола. Мера — доля гор,
        /// которых нет в другой расстановке или у которых другой радиус. Мутант: «пол» без
        /// спада к краю (γ = 0) — меняется вся кайма.
        /// </summary>
        static void PeakFloorBarelyTouchesABlob()
        {
            var with = PlacementParams.Default;
            var without = PlacementParams.Default.With(floor: 0);
            var mask = MountainPlacement.BuildMask(new List<IReadOnlyList<Vector2>> { Disc(new Vector2(0, 0), 120f) }, null);
            var a = MountainPlacement.Place(mask, without).ToDictionary(m => (m.I, m.J));
            var b = MountainPlacement.Place(mask, with).ToDictionary(m => (m.I, m.J));
            int differ = a.Count(kv => !b.TryGetValue(kv.Key, out var m) || Math.Abs(m.R - kv.Value.R) > 1e-4)
                       + b.Count(kv => !a.ContainsKey(kv.Key));
            double share = differ / (double)Math.Max(1, a.Count);
            Check("v2: клякса — «пол» меняет не больше 10 % гор", a.Count > 100 && share <= 0.10,
                  $"гор {a.Count}, отличаются {differ} ({share:P1})");
        }

        // ── фикстуры и сравнение ───────────────────────────────────────────────────────────────

        static double Dist(PlacedMountain m, Vector2 c, float r)
            => Math.Max(0, Math.Sqrt((m.X - c.X) * (m.X - c.X) + (m.Y - c.Y) * (m.Y - c.Y)) - r);

        static bool Same(PlacedMountain a, PlacedMountain b)
            => a.I == b.I && a.J == b.J && a.X == b.X && a.Y == b.Y && a.R == b.R && a.Tier == b.Tier
            && a.Kind == b.Kind && a.HalfWidth == b.HalfWidth && a.Height == b.Height;

        static bool SameList(List<PlacedMountain> a, List<PlacedMountain> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (!Same(a[i], b[i])) return false;
            return true;
        }

        static string FirstDiff(List<PlacedMountain> a, List<PlacedMountain> b)
        {
            for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
                if (!Same(a[i], b[i])) return $"№{i}: ({a[i].X:F3},{a[i].Y:F3}) r {a[i].R:F4} / ({b[i].X:F3},{b[i].Y:F3}) r {b[i].R:F4}";
            return a.Count == b.Count ? "нет" : "разная длина";
        }

        internal static IReadOnlyList<Vector2> Rect(float x0, float y0, float x1, float y1)
            => new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) };

        internal static IReadOnlyList<Vector2> Disc(Vector2 c, float r, int n = 64)
        {
            var pts = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                pts[i] = new Vector2(c.X + r * (float)Math.Cos(a), c.Y + r * (float)Math.Sin(a));
            }
            return pts;
        }

        /// <summary>Отрезок с круглыми концами — как мазок кисти.</summary>
        internal static IReadOnlyList<Vector2> Capsule(Vector2 a, Vector2 b, float r, int half = 24)
        {
            var d = Vector2.Normalize(b - a);
            double baseAngle = Math.Atan2(d.Y, d.X);
            var pts = new List<Vector2>();
            for (int i = 0; i <= half; i++)
            {
                double t = baseAngle - Math.PI / 2 + Math.PI * i / half;
                pts.Add(new Vector2(b.X + r * (float)Math.Cos(t), b.Y + r * (float)Math.Sin(t)));
            }
            for (int i = 0; i <= half; i++)
            {
                double t = baseAngle + Math.PI / 2 + Math.PI * i / half;
                pts.Add(new Vector2(a.X + r * (float)Math.Cos(t), a.Y + r * (float)Math.Sin(t)));
            }
            return pts;
        }
    }
}
