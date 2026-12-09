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
