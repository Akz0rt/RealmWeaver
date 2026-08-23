using System.Collections.Generic;
using UnityEngine;

namespace WorldGen.Generation
{
    /// <summary>
    /// Стенд на геометрию выделения. Гоняется офлайн (Tools/f2-harness, `dotnet run -- selftests`)
    /// — SelectionGeometry не знает про UnityEngine именно ради этого.
    ///
    /// Каждая проверка названа мутантом, которого она убивает. Фикстуры подобраны так, чтобы
    /// верное и неверное правило РАСХОДИЛИСЬ: проверять «что-то выделилось» бесполезно, это
    /// верно и у сломанного лассо.
    /// </summary>
    public class SelectionGeometrySelfTests : MonoBehaviour
    {
        static SelectionGeometry.Pt P(float x, float y) => new SelectionGeometry.Pt(x, y);

        /// <summary>Мутант: «брать только клетки под мазком» — лассо без заливки внутренности.
        /// Фикстура: большая квадратная петля со стороной 100 и клетка ровно в центре, в 50
        /// единицах от любой линии. Правильное лассо её берёт, мутант — нет.</summary>
        [ContextMenu("Self-Test: Lasso Fills Interior")]
        public void SelfTestLassoFillsInterior()
        {
            var sites = new List<SelectionGeometry.Pt> { P(50, 50), P(200, 200) };
            var stroke = new List<SelectionGeometry.Pt> { P(0, 0), P(100, 0), P(100, 100), P(0, 100) };

            var got = SelectionGeometry.Lasso(sites, stroke, 1f);
            bool ok = got.Contains(0)      // центр петли — внутри
                   && !got.Contains(1);    // клетка вдали — снаружи
            Debug.Log(ok ? "Self-Test Lasso Interior: PASS" : "Self-Test Lasso Interior: FAIL");
        }

        /// <summary>Мутант: «брать всё в габаритном прямоугольнике». Фикстура: контур буквой П,
        /// клетка в вырезе. Она лежит в габаритах, но снаружи контура — правильное лассо её
        /// не берёт, мутант берёт.</summary>
        [ContextMenu("Self-Test: Lasso Concave")]
        public void SelfTestLassoConcave()
        {
            // П: две ножки шириной 30 и перемычка сверху; вырез между ножками — x∈(30,70), y<70.
            var stroke = new List<SelectionGeometry.Pt>
            {
                P(0, 0), P(30, 0), P(30, 70), P(70, 70), P(70, 0), P(100, 0), P(100, 100), P(0, 100)
            };
            var sites = new List<SelectionGeometry.Pt>
            {
                P(50, 30),   // 0: в вырезе — снаружи контура, но внутри габаритов
                P(15, 30),   // 1: в левой ножке — внутри
                P(50, 85),   // 2: в перемычке — внутри
            };

            var got = SelectionGeometry.Lasso(sites, stroke, 1f);
            bool ok = !got.Contains(0) && got.Contains(1) && got.Contains(2);
            Debug.Log(ok ? "Self-Test Lasso Concave: PASS" : "Self-Test Lasso Concave: FAIL");
        }

        /// <summary>Мутант: «толщина игнорируется». Фикстура: клетка в 3 единицах СНАРУЖИ контура.
        /// При толщине 10 (полполосы = 5) она обязана попасть, при толщине 1 — нет. Один и тот же
        /// набор клеток, разный ответ: мутанту, который толщину не читает, разойтись негде.</summary>
        [ContextMenu("Self-Test: Lasso Thickness")]
        public void SelfTestLassoThickness()
        {
            var stroke = new List<SelectionGeometry.Pt> { P(0, 0), P(100, 0), P(100, 100), P(0, 100) };
            var sites = new List<SelectionGeometry.Pt> { P(50, -3f) };   // снаружи, в 3 от нижней стороны

            var thin = SelectionGeometry.Lasso(sites, stroke, 1f);
            var thick = SelectionGeometry.Lasso(sites, stroke, 10f);
            bool ok = !thin.Contains(0) && thick.Contains(0);
            Debug.Log(ok ? "Self-Test Lasso Thickness: PASS" : "Self-Test Lasso Thickness: FAIL");
        }

        /// <summary>Мутант: «рамка считается от первого угла вправо-вверх» — то есть углы,
        /// заданные справа-снизу к слева-сверху, дали бы пустой набор. Фикстура: одна и та же
        /// рамка, заданная двумя способами, обязана дать один и тот же набор.</summary>
        [ContextMenu("Self-Test: Box Corners")]
        public void SelfTestBoxCorners()
        {
            var sites = new List<SelectionGeometry.Pt>
            {
                P(50, 50),    // 0: внутри
                P(150, 50),   // 1: правее рамки
                P(50, -10),   // 2: ниже рамки
            };

            var forward = SelectionGeometry.Box(sites, P(0, 0), P(100, 100));
            var backward = SelectionGeometry.Box(sites, P(100, 100), P(0, 0));

            bool ok = forward.Count == 1 && forward.Contains(0)
                   && backward.Count == 1 && backward.Contains(0);
            Debug.Log(ok ? "Self-Test Box Corners: PASS" : "Self-Test Box Corners: FAIL");
        }

        /// <summary>Мутант: «мазок из одной-двух точек считать контуром». Обводка короче трёх
        /// точек не ограничивает никакой площади, и заливать по ней нечего — остаётся только
        /// полоса вдоль линии. Фикстура: мазок из двух точек и клетка «внутри» отрезка сбоку:
        /// при толщине 1 она не берётся ничем.</summary>
        [ContextMenu("Self-Test: Lasso Degenerate")]
        public void SelfTestLassoDegenerate()
        {
            var sites = new List<SelectionGeometry.Pt> { P(50, 20), P(50, 0) };
            var stroke = new List<SelectionGeometry.Pt> { P(0, 0), P(100, 0) };

            var got = SelectionGeometry.Lasso(sites, stroke, 1f);
            bool ok = !got.Contains(0)   // сбоку от отрезка — не берётся
                   && got.Contains(1);   // прямо на отрезке — берётся полосой
            Debug.Log(ok ? "Self-Test Lasso Degenerate: PASS" : "Self-Test Lasso Degenerate: FAIL");
        }
    }
}
