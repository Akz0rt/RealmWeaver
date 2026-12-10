using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WorldGen.Generation.Mountains;
using L = WorldGen.Generation.Mountains.MountainAtlasLayout;

namespace MountainHarness
{
    /// <summary>
    /// Проверки перевода «горы v2 → прямоугольники с атласом» (шаг 3, MountainQuads). Шейдер и меш
    /// живут в Rendering, куда стенд не смотрит, — поэтому всё, в чём можно ошибиться, вынесено
    /// сюда: переворот оси, рамка, клетка атласа, глубина, тон, ширина индексов.
    /// </summary>
    static partial class Program
    {
        static void QuadChecks()
        {
            Console.WriteLine("── Прямоугольники гор v2 ──");
            FlipComesBackToTheSamePlace();
            FrameSitsOnTheFoot();
            UvPointsToTheVariantCell();
            NearerMountainIsCloserToTheCamera();
            ToneFollowsTheFillRule();
            IndexWidthSwitchesAtTheLimit();
            BoundsHoldEveryCorner();
        }

        /// <summary>Мир приложения: +Z — вверх по экрану. Массив у Z = +100 строится и возвращается
        /// туда же, и суша спрашивается в мировых координатах. Мутанты: забыть переворот на выходе
        /// (горы у Z = −100); забыть его в проверке суши (горы не там, где суша).</summary>
        static void FlipComesBackToTheSamePlace()
        {
            var p = PlacementParams.Default;
            var polys = new List<IReadOnlyList<Vector2>> { Disc(new Vector2(50f, 100f), 45f) };
            Func<Vector2, bool> land = q => q.Y > 95f;          // мир: суша только севернее Z = 95
            var mask = MountainPlacement.BuildMask(MountainQuads.ToPlacementSpace(polys), MountainQuads.LandInPlacementSpace(land));
            var placed = MountainPlacement.Place(mask, p);
            var data = new MountainQuadData();
            MountainQuads.Build(placed, -500f, 500f, data);

            double meanZ = 0; int wet = 0;
            for (int q = 0; q < data.Count; q++)
            {
                var c = data.Uv2[q * 4];
                meanZ += c.Y;
                if (c.Y <= 95f - 0.5f) wet++;
            }
            meanZ /= Math.Max(1, data.Count);
            Check("квады: массив с севера остаётся на севере", data.Count > 20 && meanZ > 95 && meanZ < 150,
                  $"гор {data.Count}, средняя Z {meanZ:F1}");
            Check("квады: суша спрашивается в мировых координатах", wet == 0, $"{wet} гор южнее берега");
        }

        /// <summary>Низ рамки — нижняя точка подошвы, высота рамки — высота горы, поле как в клетке
        /// атласа. Мутанты: рамка от вершины на плане (Y), а не от подошвы (BaseY); поле не
        /// пропорционально кадру.</summary>
        static void FrameSitsOnTheFoot()
        {
            var placed = SamplePlaced();
            var data = new MountainQuadData();
            MountainQuads.Build(placed, -500f, 500f, data);
            int bad = 0; string first = null;
            float k = L.Margin / (float)L.FramePx;
            for (int q = 0; q < data.Count; q++)
            {
                var m = placed[q];
                float x0 = data.Positions[q * 4].X, x1 = data.Positions[q * 4 + 1].X;
                float z0 = data.Positions[q * 4].Z, z1 = data.Positions[q * 4 + 2].Z;
                float mx = 2 * m.HalfWidth * k, mz = m.Height * k;
                bool ok = Near(z0 + mz, -m.BaseY, 1e-3f) && Near(z1 - mz, -m.BaseY + m.Height, 1e-3f)
                       && Near(x0 + mx, m.X - m.HalfWidth, 1e-3f) && Near(x1 - mx, m.X + m.HalfWidth, 1e-3f);
                if (!ok) { bad++; first ??= $"гора {q}: z {z0:F2}…{z1:F2}, подошва {-m.BaseY:F2}, высота {m.Height:F2}"; }
            }
            Check("квады: рамка стоит на подошве и равна горе", data.Count > 0 && bad == 0, $"{bad} гор; {first}");
        }

        /// <summary>Uv — клетка своего варианта; строки PNG идут вниз, а v в Unity — вверх.
        /// Мутант: не перевернуть v (гора возьмёт клетку из другого ряда и вверх ногами).</summary>
        static void UvPointsToTheVariantCell()
        {
            var placed = SamplePlaced();
            var data = new MountainQuadData();
            MountainQuads.Build(placed, -500f, 500f, data);
            int bad = 0; string first = null;
            for (int q = 0; q < data.Count; q++)
            {
                int v = L.Variant(placed[q].Kind, placed[q].VariantRoll);
                L.CellOrigin(v, out int cx, out int cy);
                float u0 = cx / (float)L.WidthPx, u1 = (cx + L.CellPx) / (float)L.WidthPx;
                float vBottom = 1f - (cy + L.CellPx) / (float)L.HeightPx, vTop = 1f - cy / (float)L.HeightPx;
                var bl = data.Uv0[q * 4]; var tr = data.Uv0[q * 4 + 3];
                bool ok = Near(bl.X, u0, 1e-6f) && Near(tr.X, u1, 1e-6f) && Near(bl.Y, vBottom, 1e-6f) && Near(tr.Y, vTop, 1e-6f)
                       && bl.Z == 0f && tr.Z == 1f;
                if (!ok) { bad++; first ??= $"гора {q}, вариант {v}: uv ({bl.X:F3},{bl.Y:F3})–({tr.X:F3},{tr.Y:F3})"; }
            }
            Check("квады: uv указывает на клетку своего варианта", data.Count > 0 && bad == 0, $"{bad} гор; {first}");
        }

        /// <summary>Чем ниже гора по экрану (меньше Z подошвы), тем выше её глубина — ближе к камере;
        /// все глубины в полосе; в меше — от дальних к ближним. Мутант: знак глубины перевёрнут.</summary>
        static void NearerMountainIsCloserToTheCamera()
        {
            var placed = SamplePlaced();
            var data = new MountainQuadData();
            MountainQuads.Build(placed, -500f, 500f, data);
            int badDepth = 0, badOrder = 0, outOfBand = 0;
            for (int q = 0; q < data.Count; q++)
            {
                float y = data.Positions[q * 4].Y;
                if (y < MountainQuads.DepthLow || y > MountainQuads.DepthHigh) outOfBand++;
                for (int c = 1; c < 4; c++) if (data.Positions[q * 4 + c].Y != y) badDepth++;
                if (q > 0)
                {
                    float zPrev = -placed[q - 1].BaseY, z = -placed[q].BaseY, yPrev = data.Positions[(q - 1) * 4].Y;
                    if (z > zPrev + 1e-4f) badOrder++;
                    if (z < zPrev - 1e-4f && y <= yPrev) badDepth++;
                }
            }
            Check("квады: ближняя гора ближе к камере, порядок от дальних к ближним",
                  data.Count > 50 && badDepth == 0 && badOrder == 0 && outOfBand == 0,
                  $"глубина не та {badDepth}, порядок {badOrder}, вне полосы {outOfBand}");
        }

        /// <summary>Тон у подошвы и у вершины — по правилу заливки MountainFill.Tone; густота и порог
        /// крошки — своего слоя. Мутант: тона подошвы и вершины перепутаны.</summary>
        static void ToneFollowsTheFillRule()
        {
            var placed = SamplePlaced();
            var data = new MountainQuadData();
            MountainQuads.Build(placed, -500f, 500f, data);
            int bad = 0; var tiers = new HashSet<int>();
            for (int q = 0; q < data.Count; q++)
            {
                int t = placed[q].Tier; tiers.Add(t);
                var a = data.Uv1[q * 4];
                bool ok = a.X == MountainFill.Tone(t, MountainSettings.Tiers, 0f) && a.Y == MountainFill.Tone(t, MountainSettings.Tiers, 1f)
                       && a.Z == MountainInk.Density(t, MountainSettings.Tiers) && a.W == L.GritLevel(t) / 255f;
                if (!ok) bad++;
            }
            Check("квады: тон, густота и порог крошки — своего слоя", tiers.Count == 3 && bad == 0,
                  $"слоёв {tiers.Count}, расхождений {bad}");
        }

        /// <summary>16 384 горы — ровно 65 536 вершин, ещё 16-битные индексы; 16 385 — уже нет.
        /// Мутант: граница «≥ 65535» или по числу гор, а не вершин.</summary>
        static void IndexWidthSwitchesAtTheLimit()
        {
            var one = SamplePlaced()[0];
            var data = new MountainQuadData();
            MountainQuads.Build(Enumerable.Repeat(one, 16384).ToList(), -500f, 500f, data);
            bool at = !data.NeedsUInt32;
            MountainQuads.Build(Enumerable.Repeat(one, 16385).ToList(), -500f, 500f, data);
            Check("квады: 32-битные индексы ровно с 16 385 гор", at && data.NeedsUInt32 && data.Indices.Count == 16385 * 6,
                  $"16 384 → {(at ? "16" : "32")} бит, 16 385 → {(data.NeedsUInt32 ? "32" : "16")} бит");
        }

        /// <summary>Рамка меша обязана охватывать все углы: по ней Unity решает, в кадре ли массив.
        /// Без неё (ошибка ДМ 2026-12-11) при приближении массив «выпадал из кадра» и пропадал.
        /// Мутанты: рамка не считается; считается только по первой горе.</summary>
        static void BoundsHoldEveryCorner()
        {
            var placed = SamplePlaced();
            var data = new MountainQuadData();
            MountainQuads.Build(placed, -500f, 500f, data);
            var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
            foreach (var v in data.Positions) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
            bool ok = data.Count > 0 && data.BoundsMin == lo && data.BoundsMax == hi;
            Check("квады: рамка меша охватывает все горы", ok,
                  $"рамка {data.BoundsMin}–{data.BoundsMax}, углы {lo}–{hi}");
        }

        static List<PlacedMountain> samplePlaced;
        static List<PlacedMountain> SamplePlaced()
            => samplePlaced ??= MountainPlacement.Place(GoldenMask(), PlacementParams.Default);
    }
}
