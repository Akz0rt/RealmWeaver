using UnityEngine;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Стенд на скруглённую плашку «Мягкого» вида. Гоняется офлайн (Tools/f2-harness).
    ///
    /// Фикстуры выбраны так, чтобы верное и неверное правило РАСХОДИЛИСЬ: середина края против угла
    /// (мутант «скругляем всю сторону»), пиксель на дуге (мутант «жёсткий порог без сглаживания»),
    /// два радиуса в одной точке (мутант «радиус не учтён»), четыре угла (мутант «скруглён один»).
    /// </summary>
    public class RoundedRectMaskSelfTests : MonoBehaviour
    {
        [ContextMenu("Self-Test: Rounded Rect Mask")]
        public void SelfTestRoundedRectMask()
        {
            bool ok = true;

            // Размеры: две дуги плюс 2 px растягиваемой середины; край 9-slice равен радиусу.
            ok &= Check(RoundedRectMask.TextureSize(10) == 22, "TextureSize(10) == 22");
            ok &= Check(RoundedRectMask.Border(10) == 10, "Border(10) == 10");

            // Дальний пиксель угла — снаружи дуги.
            ok &= Check(RoundedRectMask.Coverage(0, 0, 22, 10) == 0f, "угол (0,0) пуст");
            // Середина края — целиком внутри: скругляются только углы, а не вся сторона.
            ok &= Check(RoundedRectMask.Coverage(11, 0, 22, 10) == 1f, "середина края (11,0) полна");
            // Центр дуги — внутри.
            ok &= Check(RoundedRectMask.Coverage(10, 10, 22, 10) == 1f, "центр дуги полон");

            // Сглаживание: в зоне угла есть пиксель с частичным покрытием. Ищем по всей зоне, а не по
            // диагонали: там расстояния идут шагом √2 и могут перескочить окно сглаживания шириной 1.
            bool partial = false;
            for (int y = 0; y < 10; y++)
                for (int x = 0; x < 10; x++)
                {
                    float c = RoundedRectMask.Coverage(x, y, 22, 10);
                    if (c > 0f && c < 1f) partial = true;
                }
            ok &= Check(partial, "в зоне угла есть полупрозрачный пиксель");

            // Радиус важен.
            ok &= Check(RoundedRectMask.Coverage(2, 2, 22, 10) != RoundedRectMask.Coverage(2, 2, 20, 9),
                "радиус 10 и 9 дают разное покрытие в (2,2)");

            // Все четыре угла одинаковы.
            float a = RoundedRectMask.Coverage(0, 5, 22, 10);
            ok &= Check(a == RoundedRectMask.Coverage(21, 5, 22, 10), "левый и правый угол равны");
            ok &= Check(a == RoundedRectMask.Coverage(5, 21, 22, 10), "нижний и верхний угол равны");
            ok &= Check(a < 1f, "пиксель (0,5) лежит в зоне скругления");

            // Кромка (поле, галка, недоступная карточка): рамка толщиной t по контуру той же плашки.
            // Мутанты: «залитая плашка» (середина непуста), «толщина не учтена» (t=1 и t=2 на y=1
            // совпали бы), «кромка не скруглена» (угол (0,0) непуст).
            ok &= Check(RoundedRectMask.RingCoverage(11, 0, 22, 10, 1f) == 1f, "кромка: середина края (11,0) полна");
            ok &= Check(RoundedRectMask.RingCoverage(11, 11, 22, 10, 1f) == 0f, "кромка: середина пуста");
            ok &= Check(RoundedRectMask.RingCoverage(11, 5, 22, 10, 2f) == 0f, "кромка: внутри дальше толщины пусто");
            ok &= Check(RoundedRectMask.RingCoverage(11, 1, 22, 10, 2f) == 1f, "кромка 2: второй ряд полон");
            ok &= Check(RoundedRectMask.RingCoverage(11, 1, 22, 10, 1f) == 0f, "кромка 1: второй ряд пуст");
            ok &= Check(RoundedRectMask.RingCoverage(0, 0, 22, 10, 1f) == 0f, "кромка: угол (0,0) пуст");
            float half = RoundedRectMask.RingCoverage(11, 1, 22, 10, 1.5f);
            ok &= Check(half > 0f && half < 1f, "кромка 1.5: второй ряд закрашен частично");
            ok &= Check(RoundedRectMask.RingCoverage(0, 11, 22, 10, 1f) == RoundedRectMask.RingCoverage(21, 11, 22, 10, 1f),
                "кромка: левый и правый край равны");

            // Нижняя кромка карточки (shadow-rest «0 1px 0»): плашка, сдвинутая на пиксель вниз, минус
            // сама плашка. Текстура на ряд выше квадрата. Мутанты: «кромка по всему контуру» (верх
            // непуст), «полоса залита» (середина непуста), «без сдвига» (низ пуст).
            ok &= Check(RoundedRectMask.BottomEdgeCoverage(11, 0, 22, 10) == 1f, "низ: середина нижнего ряда полна");
            ok &= Check(RoundedRectMask.BottomEdgeCoverage(11, 5, 22, 10) == 0f, "низ: середина пуста");
            ok &= Check(RoundedRectMask.BottomEdgeCoverage(11, 22, 22, 10) == 0f, "низ: верхний ряд пуст");
            ok &= Check(RoundedRectMask.BottomEdgeCoverage(0, 11, 22, 10) == 0f, "низ: боковой край пуст");

            // Рамка рабочей зоны (макет d09): поле margin слева, справа и снизу, сверху поля нет — там
            // полоса вкладок; в углах выреза — скругление radius. Текстура (size + 2m) × (size + m).
            // Мутанты: «поле и сверху» (верх середины закрашен), «рамка залита» (середина непуста),
            // «без скругления» (верхний угол выреза пуст), «нет поля» (левый край пуст).
            const int fm = 14, fr = 16, fs = 2 * fr + 2;
            ok &= Check(RoundedRectMask.FrameCoverage(fm + fs / 2, fm + fs / 2, fr, fm) == 0f, "рамка: середина пуста");
            ok &= Check(RoundedRectMask.FrameCoverage(fm + fs / 2, fm + fs - 1, fr, fm) == 0f, "рамка: верх середины пуст — сверху поля нет");
            ok &= Check(RoundedRectMask.FrameCoverage(fm + fs / 2, 0, fr, fm) == 1f, "рамка: нижнее поле полно");
            ok &= Check(RoundedRectMask.FrameCoverage(0, fm + fs / 2, fr, fm) == 1f, "рамка: левое поле полно");
            ok &= Check(RoundedRectMask.FrameCoverage(fm, fm + fs - 1, fr, fm) == 1f, "рамка: верхний угол выреза скруглён");
            ok &= Check(RoundedRectMask.FrameCoverage(fm, fm, fr, fm) == 1f, "рамка: нижний угол выреза скруглён");

            if (ok) Debug.Log("Self-Test Rounded Rect Mask: PASS");
            else Debug.LogError("Self-Test Rounded Rect Mask: FAIL");
        }

        static bool Check(bool condition, string what)
        {
            if (!condition) Debug.LogError("Rounded Rect Mask: не выполнено — " + what);
            return condition;
        }
    }
}
