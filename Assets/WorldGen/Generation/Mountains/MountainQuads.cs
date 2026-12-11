using System;
using System.Collections.Generic;
using System.Numerics;
using L = WorldGen.Generation.Mountains.MountainAtlasLayout;

namespace WorldGen.Generation.Mountains
{
    /// <summary>
    /// Буферы меша гор v2: по четыре вершины на гору (низ-лево, низ-право, верх-лево, верх-право)
    /// и шесть индексов. Чистые массивы — слой Rendering только переливает их в Mesh.
    /// </summary>
    public sealed class MountainQuadData
    {
        public int Count;
        /// <summary>Мир: x, высота (она же глубина), z.</summary>
        public readonly List<Vector3> Positions = new List<Vector3>();
        /// <summary>u, v атласа (v вверх, как в Unity) и доля высоты прямоугольника (0 низ, 1 верх).</summary>
        public readonly List<Vector3> Uv0 = new List<Vector3>();
        /// <summary>Тон у подошвы, тон у вершины, густота туши, порог крошки — всё своего слоя массы.</summary>
        public readonly List<Vector4> Uv1 = new List<Vector4>();
        /// <summary>Вершина горы на плане (x, z) и высота рамки — для гашения мелочи вдали.</summary>
        public readonly List<Vector3> Uv2 = new List<Vector3>();
        public readonly List<int> Indices = new List<int>();
        /// <summary>Рамка всех углов. Unity по ней решает, в кадре ли меш, — сам он её для такого
        /// меша не считает надёжно, и без неё массив при приближении пропадал.</summary>
        public Vector3 BoundsMin, BoundsMax;

        /// <summary>Больше 65 536 вершин 16-битным индексом не достать.</summary>
        public bool NeedsUInt32 => Positions.Count > 65536;

        public void Clear()
        {
            Count = 0;
            BoundsMin = new Vector3(float.MaxValue); BoundsMax = new Vector3(float.MinValue);
            Positions.Clear(); Uv0.Clear(); Uv1.Clear(); Uv2.Clear(); Indices.Clear();
        }
    }

    /// <summary>
    /// Горы v2 → прямоугольники с картинкой из атласа (шаг 3). Здесь всё, в чём можно ошибиться,
    /// чтобы это видел стенд: переворот оси, рамка на подошве, клетка атласа, глубина, тон.
    ///
    /// ОСИ. Расстановка, как и прототип, считает y ВНИЗ: «дальше» — меньше y, нижняя точка подошвы —
    /// y + …. Мир приложения — плоскость X–Z, и экранный верх там +Z. Поэтому клетки рельефа
    /// отражаются на входе (ToPlacementSpace), проверка суши получает точку уже мировую
    /// (LandInPlacementSpace), а горы возвращаются отражением на выходе (Build).
    ///
    /// ГЛУБИНА. Тело пишет глубину; ближняя гора (ниже по экрану, меньше Z подошвы) стоит выше над
    /// картой, то есть ближе к камере сверху. Высоты — в полосе DepthLow…DepthHigh: ниже значков
    /// точек (0,5) и превью реки (0,45), выше берега (0,3). В меше горы идут от дальних к ближним,
    /// поэтому при равной глубине ближняя всё равно рисуется последней.
    /// </summary>
    public static class MountainQuads
    {
        public const float DepthLow = 0.32f;
        public const float DepthHigh = 0.44f;

        public static List<IReadOnlyList<Vector2>> ToPlacementSpace(IReadOnlyList<IReadOnlyList<Vector2>> worldPolygons)
        {
            var result = new List<IReadOnlyList<Vector2>>(worldPolygons.Count);
            foreach (var poly in worldPolygons)
            {
                if (poly == null) continue;
                var flipped = new Vector2[poly.Count];
                for (int i = 0; i < poly.Count; i++) flipped[i] = new Vector2(poly[i].X, -poly[i].Y);
                result.Add(flipped);
            }
            return result;
        }

        public static Func<Vector2, bool> LandInPlacementSpace(Func<Vector2, bool> worldIsLand)
            => worldIsLand == null ? null : q => worldIsLand(new Vector2(q.X, -q.Y));

        /// <summary>Высота над картой по Z подошвы: ниже по экрану — ближе к камере.</summary>
        public static float Depth(float baseZ, float minZ, float maxZ)
        {
            float span = Math.Max(1e-3f, maxZ - minZ);
            float t = Math.Clamp((maxZ - baseZ) / span, 0f, 1f);
            return DepthLow + (DepthHigh - DepthLow) * t;
        }

        /// <summary>
        /// Горы (в осях расстановки, уже в порядке маляра) → вершины. minZ/maxZ — мировые границы
        /// карты по Z: от них, а не от самих гор, чтобы правка в одном углу не сдвигала глубину всех.
        /// </summary>
        public static void Build(IReadOnlyList<PlacedMountain> placed, float minZ, float maxZ, MountainQuadData data)
        {
            data.Clear();
            float k = L.Margin / (float)L.FramePx;
            float invW = 1f / L.WidthPx, invH = 1f / L.HeightPx;
            int tiers = MountainSettings.Tiers;

            for (int q = 0; q < placed.Count; q++)   // не foreach: перечислитель интерфейса — мусор
            {
                var m = placed[q];
                float baseZ = -m.BaseY;
                float mx = 2f * m.HalfWidth * k, mz = m.Height * k;
                float x0 = m.X - m.HalfWidth - mx, x1 = m.X + m.HalfWidth + mx;
                float z0 = baseZ - mz, z1 = baseZ + m.Height + mz;
                float y = Depth(baseZ, minZ, maxZ);

                int v = L.Variant(m.Kind, m.VariantRoll);
                L.CellOrigin(v, out int cx, out int cy);
                float u0 = cx * invW, u1 = (cx + L.CellPx) * invW;
                float vb = 1f - (cy + L.CellPx) * invH, vt = 1f - cy * invH;

                var shade = new Vector4(MountainFill.Tone(m.Tier, tiers, 0f), MountainFill.Tone(m.Tier, tiers, 1f),
                                        MountainInk.Density(m.Tier, tiers), L.GritLevel(m.Tier) / 255f);
                var centre = new Vector3(m.X, -m.Y, m.Height);

                int start = data.Positions.Count;
                data.Positions.Add(new Vector3(x0, y, z0)); data.Uv0.Add(new Vector3(u0, vb, 0f));
                data.Positions.Add(new Vector3(x1, y, z0)); data.Uv0.Add(new Vector3(u1, vb, 0f));
                data.Positions.Add(new Vector3(x0, y, z1)); data.Uv0.Add(new Vector3(u0, vt, 1f));
                data.Positions.Add(new Vector3(x1, y, z1)); data.Uv0.Add(new Vector3(u1, vt, 1f));
                for (int c = 0; c < 4; c++) { data.Uv1.Add(shade); data.Uv2.Add(centre); }
                data.BoundsMin = Vector3.Min(data.BoundsMin, new Vector3(x0, y, z0));
                data.BoundsMax = Vector3.Max(data.BoundsMax, new Vector3(x1, y, z1));
                // Обход по часовой, если смотреть сверху (камера над картой, −Y): лицом к камере.
                data.Indices.Add(start); data.Indices.Add(start + 2); data.Indices.Add(start + 1);
                data.Indices.Add(start + 1); data.Indices.Add(start + 2); data.Indices.Add(start + 3);
                data.Count++;
            }
        }
    }
}
