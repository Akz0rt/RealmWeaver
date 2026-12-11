using System;
using System.Collections.Generic;
using System.Numerics;

namespace WorldGen.Generation.Mountains
{
    // Прежний путь гор: всё, что меряет тушь по MountainShape. Живёт только на стенде — им печётся
    // атлас v2 (PlaceGrit) и держатся старые проверки; приложение этой части не видит.
    public static partial class MountainInk
    {
        /// <summary>
        /// На каком r сидит метка крошки. Смещение вверх задаётся показателем «редеет вниз»: при
        /// нуле метки лежат равномерно по склону, чем больше — тем плотнее жмутся к гребню.
        /// u — равномерное число от 0 до 1.
        /// </summary>
        public static float MarkR(float u, float fall)
        {
            float p = 1f / (Math.Max(0f, fall) + 1f);
            float t = (float)Math.Pow(u < 0f ? 0f : (u > 1f ? 1f : u), p);
            return 1f - (1f - MountainProfile.ApexRadius) * t;
        }

        /// <summary>
        /// МЕРА ГОРЫ, от которой берётся толщина линии: меньшая из полуширины и высоты.
        ///
        /// Не общий радиус R. Горы одного массива разнятся втрое: на внешнем слое они низкие и
        /// широкие, на внутреннем — высокие и узкие. Линия в долях R у всех выходит одна, и на узкой
        /// горе два её склона смыкаются в чёрный столб, а цепь таких гор — в частокол (замер на
        /// фикстуре «Горная страна»: высота 31 при ширине подошвы 19 и линии 5.2).
        ///
        /// Берём МЕНЬШЕЕ из двух, потому что подвести может любое: на высокой и узкой линия упирается
        /// в ширину, на низкой и широкой — в высоту.
        /// </summary>
        public static float PenScale(MountainShape shape)
        {
            float half = 0.5f * Math.Max(0f, shape.SpanX);
            float height = Math.Max(0f, shape.Height);
            return Math.Min(half, height);
        }

        /// <summary>Полутолщина линии в точке контура, в мировых единицах. Ноль значит «здесь линию
        /// не вести»: либо мы у самого низа, либо полоса вышла тоньше пикселя (см. PenFloor).</summary>
        public static float HalfWidth(float rise, MountainShape shape, float radius, float density)
        {
            float full = PenWidth * PenScale(shape) * density;      // толщина у самой вершины
            float w = full * Taper(rise, PenTaper);
            return w < PenFloor * full ? 0f : 0.5f * w;
        }

        /// <summary>
        /// Ложится ли метка туши на землю: спрашиваем про место ПОДОШВЫ, а не про нарисованное.
        ///
        /// Тело горы — окно в карту и не красит ничего, поэтому от юбки, заехавшей в озеро,
        /// остаётся одна крошка: несколько зёрен посреди воды, ни к чему не прикреплённых. ДМ увидел
        /// это как грязь и как «линии заходят на водоёмы».
        ///
        /// Мерить надо именно подошву (см. MountainTriangulation.Foot): у прибрежной горы вершина
        /// НАРИСОВАНА над водой, что позади неё, и это правильно — гора возвышается. Отсекать по
        /// нарисованному месту значило бы срезать ей макушку.
        ///
        /// land = null — ограничения нет вовсе: так работает стенд, где никакой воды не существует.
        /// </summary>
        public static bool Grounded(Func<Vector2, bool> land, MountainShape shape, int index, float r)
            => land == null || land(MountainTriangulation.Foot(shape, index, r));

        /// <summary>Одна метка крошки: центр, сторона (высота — 0,7 стороны) и номер броска.</summary>
        public struct GritMark
        {
            public Vector2 P;
            public float Size;
            public int Id;
        }

        /// <summary>
        /// Метки крошки одной горы — ровно те, что кладёт MountainMeshBuilder.AddGrit: порог тени,
        /// а не вероятность; ярус со смещением вверх (крошка редеет к подошве); разброс вдоль кольца.
        /// Вынесено в чистый слой ради атласа v2: его выпечку проверяет стенд, а слой Rendering
        /// стенду не виден.
        ///
        /// Номера идут подряд от 1, и число меток растёт с густотой — поэтому метки горы с меньшей
        /// густотой суть ПРЕФИКС меток той же горы с большей. На этом стоит канал крошки в атласе:
        /// одна выпечка при наибольшей густоте, а слой отбирает свою долю по номеру.
        /// </summary>
        public static void PlaceGrit(MountainShape shape, LiftSamples profile, float radius, float density,
                                     Func<Vector2, bool> onLand, List<GritMark> marks)
        {
            marks.Clear();
            int total = MarkCount(shape.FootArea, radius, density, out _);
            if (total <= 0) return;
            var light = Light;
            int n = shape.Base.Length;

            for (int id = 1; id <= total; id++)
            {
                int i = (int)(Rand(shape.Seed, 7u, id) * n);
                if (i >= n) i = n - 1;
                if (!InShadow(shape.Normal[i], light)) continue;

                float r = MarkR(Rand(shape.Seed, 3u, id), GritFall);
                if (!Grounded(onLand, shape, i, r)) continue;
                Vector2 p = MountainTriangulation.Meridian(shape, i, r, profile);
                Vector2 q = MountainTriangulation.Meridian(shape, (i + 1) % n, r, profile);
                float u = Rand(shape.Seed, 211u, id);
                p = new Vector2(p.X + (q.X - p.X) * u, p.Y + (q.Y - p.Y) * u);

                marks.Add(new GritMark { P = p, Size = MarkSize(radius, Rand(shape.Seed, 307u, id)), Id = id });
            }
        }
    }
}
