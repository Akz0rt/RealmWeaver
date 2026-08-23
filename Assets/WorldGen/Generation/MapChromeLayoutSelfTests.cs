using UnityEngine;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Стенд на пороги сужения. Гоняется офлайн (Tools/f2-harness).
    ///
    /// Проверяются именно ГРАНИЦЫ, а не середины полос: ошибка в этом правиле почти всегда
    /// «сдвинуто на единицу», и фикстура из середин полос её не заметит.
    /// </summary>
    public class MapChromeLayoutSelfTests : MonoBehaviour
    {
        /// <summary>Мутанты, которых убивает: `>` вместо `>=` у ярлыков (на 1000 они бы пропали)
        /// и `<` вместо `<=` у докера (на 800 он бы остался раскрытым).</summary>
        [ContextMenu("Self-Test: Chrome Breakpoints")]
        public void SelfTestBreakpoints()
        {
            bool ok = true;

            var wide = MapChromeLayout.For(1280f);
            ok &= wide.ShowSliderCaptions && wide.SliderWidth == MapChromeLayout.SliderWide
                  && !wide.DockerCollapsed;

            // Ровно на пороге ярлыки ЕЩЁ есть: в задании написано «пропадают ниже 1000».
            var atLabels = MapChromeLayout.For(1000f);
            ok &= atLabels.ShowSliderCaptions && atLabels.SliderWidth == MapChromeLayout.SliderWide;

            // На единицу ниже — уже нет, и ползунок укорочен ТЕМ ЖЕ порогом.
            var belowLabels = MapChromeLayout.For(999f);
            ok &= !belowLabels.ShowSliderCaptions && belowLabels.SliderWidth == MapChromeLayout.SliderNarrow
                  && !belowLabels.DockerCollapsed;

            // Докер держится до 801 включительно...
            ok &= !MapChromeLayout.For(801f).DockerCollapsed;
            // ...и складывается НА 800, а не под ней.
            ok &= MapChromeLayout.For(800f).DockerCollapsed;
            ok &= MapChromeLayout.For(620f).DockerCollapsed;

            // Свёрнутый докер не отменяет правил полосы: ярлыков там нет, ползунок короткий.
            var narrow = MapChromeLayout.For(620f);
            ok &= !narrow.ShowSliderCaptions && narrow.SliderWidth == MapChromeLayout.SliderNarrow;

            Debug.Log(ok ? "Self-Test Chrome Breakpoints: PASS" : "Self-Test Chrome Breakpoints: FAIL");
        }
    }
}
