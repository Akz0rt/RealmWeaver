using UnityEngine;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Стенд на «По размеру». Гоняется офлайн (Tools/f2-harness).
    ///
    /// Главное требование к фикстурам: карта НЕ квадратная и видоискатель НЕ квадратный. На
    /// квадрате прежнее правило (доля большей стороны) и новое (две оси порознь) дают одно и то
    /// же число, и мутант «забыли про форму вкладки» зеленел бы — ровно та пустая проверка,
    /// на которую этот проект наступал уже дважды.
    /// </summary>
    public class MapFitSelfTests : MonoBehaviour
    {
        /// <summary>Мутанты, которых убивает:
        /// — форма вкладки не учитывается вовсе (возврат к maxSide · k);
        /// — на aspect делят вместо умножения (или наоборот);
        /// — из двух осей всегда берётся одна, а не большая;
        /// — запас применён к одной оси, а не к итогу.</summary>
        [ContextMenu("Self-Test: Map Fit")]
        public void SelfTestMapFit()
        {
            bool ok = true;
            const float m = MapFit.FitMargin;

            // ── Широкая карта в широком видоискателе: упирается ШИРИНА ──────────────────────
            // 300 × 100 при aspect 2: по высоте хватило бы 50, по ширине нужно 300/(2·2) = 75.
            float wide = MapFit.NaturalSize(300f, 100f, 2f, m);
            ok &= Same(wide, 75f * m);
            // Прежнее правило дало бы max(300,100)·0,7 = 210 — расходится, мутант мёртв.
            ok &= !Same(wide, 210f);
            // «Делить вместо умножать» дало бы 300·0,5·2 = 300 — тоже расходится.
            ok &= !Same(wide, 300f * m);

            // ── Высокая карта в том же видоискателе: упирается ВЫСОТА ───────────────────────
            // 100 × 300 при aspect 2: по высоте 150, по ширине 100/(2·2) = 25.
            float tall = MapFit.NaturalSize(100f, 300f, 2f, m);
            ok &= Same(tall, 150f * m);
            // Две фикстуры связывают разные оси, поэтому «всегда одна ось» не выживает ни в одной.
            ok &= !Same(tall, 25f * m);

            // ── Карта влезает ЦЕЛИКОМ, и запас есть с обеих сторон ──────────────────────────
            // Свойство, а не пересчёт формулы: видно 2·size по высоте и 2·size·aspect по ширине.
            ok &= Fits(300f, 100f, 2f) && Fits(100f, 300f, 2f)
                  && Fits(300f, 100f, 0.5f) && Fits(256f, 256f, 1.77f);

            // ── Запас — на ОБЕ оси ──────────────────────────────────────────────────────────
            // margin = 1 значит край-в-край: по упирающейся оси карта занимает вид ровно целиком.
            float snug = MapFit.NaturalSize(300f, 100f, 2f, 1f);
            ok &= Same(2f * snug * 2f, 300f);     // ширина вида = ширина карты
            ok &= 2f * snug >= 100f;              // по высоте при этом не тесно

            // ── Вырожденная вкладка на первом кадре: не ноль и не деление на ноль ───────────
            float degenerate = MapFit.NaturalSize(300f, 100f, 0f, m);
            ok &= Same(degenerate, 50f * m) && degenerate > 0f;

            Debug.Log(ok ? "Self-Test Map Fit: PASS" : "Self-Test Map Fit: FAIL");
        }

        /// <summary>Карта целиком в кадре, и по упирающейся оси остался запас ровно в FitMargin.</summary>
        static bool Fits(float mapW, float mapH, float aspect)
        {
            float size = MapFit.NaturalSize(mapW, mapH, aspect, MapFit.FitMargin);
            float viewH = 2f * size;
            float viewW = viewH * aspect;
            if (viewW < mapW || viewH < mapH) return false;
            // Запас не вырос сверх заказанного: хотя бы одна ось прилегает с точностью до множителя.
            float slackW = viewW / mapW, slackH = viewH / mapH;
            return Same(Mathf.Min(slackW, slackH), MapFit.FitMargin);
        }

        static bool Same(float a, float b) => Mathf.Abs(a - b) < 0.001f;
    }
}
