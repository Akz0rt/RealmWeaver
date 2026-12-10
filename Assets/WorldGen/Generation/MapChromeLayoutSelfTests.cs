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

            // Совсем узкая вкладка (вторая панель): ниже 720 — компактная полоса (ползунки, масштаб и
            // сведения о карте прячутся, иначе подписи наезжают — тур, 10.12.2026). На 720 — ещё нет.
            // Мутанты: `<=` вместо `<`, перепутанный порог с докером (800).
            ok &= !MapChromeLayout.For(720f).Compact;
            ok &= MapChromeLayout.For(719f).Compact;
            ok &= !MapChromeLayout.For(780f).Compact;
            ok &= !MapChromeLayout.For(1280f).Compact;

            Debug.Log(ok ? "Self-Test Chrome Breakpoints: PASS" : "Self-Test Chrome Breakpoints: FAIL");
        }

        /// <summary>Вырезание прямоугольника карты из прямоугольника вкладки.
        ///
        /// Мутанты, которых убивает:
        /// — правый отступ вычитается из ЛЕВОГО края (xMin) вместо правого;
        /// — верхний и нижний отступы перепутаны между собой;
        /// — у вкладки, которая уже самого чрома, пропал зажим Max(0, …) и размер уехал в минус.
        ///
        /// Фикстура устроена так, чтобы верное и неверное РАСХОДИЛИСЬ: отступы попарно разные
        /// (40 слева против 240 справа, 34 сверху против 24 снизу), а начало координат вкладки
        /// НЕ в нуле. На симметричных отступах или вкладке из нуля первые два мутанта зеленели бы.</summary>
        [ContextMenu("Self-Test: Carve Viewport")]
        public void SelfTestCarveViewport()
        {
            bool ok = true;

            // Вкладка 1000 × 600 с началом в (100, 50). Чром: 40 слева, 34 сверху, 240 справа, 24 снизу.
            var pane = new PixelRect(100f, 50f, 1000f, 600f);
            var carved = MapChromeLayout.CarveViewport(pane, left: 40f, top: 34f, right: 240f, bottom: 24f);

            ok &= Same(carved.X, 140f);                 // 100 + 40
            ok &= Same(carved.Y, 74f);                  // 50 + 24 — СНИЗУ строка состояния, Y растёт вверх
            ok &= Same(carved.Width, 720f);             // 1000 − 40 − 240
            ok &= Same(carved.Height, 542f);            // 600 − 34 − 24
            // Правый и верхний края — там же, где край вкладки минус отступ.
            ok &= Same(carved.XMax, 860f) && Same(carved.YMax, 616f);

            // Вкладка уже и ниже собственного чрома: нулевой размер, а не отрицательный.
            var tiny = MapChromeLayout.CarveViewport(new PixelRect(0f, 0f, 200f, 40f),
                left: 40f, top: 34f, right: 240f, bottom: 24f);
            ok &= Same(tiny.Width, 0f) && Same(tiny.Height, 0f);
            ok &= tiny.Width >= 0f && tiny.Height >= 0f;

            // Свёрнутый докер (корешок 28) отдаёт карте те самые 212 px, и ровно их.
            var spine = MapChromeLayout.CarveViewport(pane, left: 40f, top: 34f, right: 28f, bottom: 24f);
            ok &= Same(spine.Width - carved.Width, 212f);

            // Чрома нет вовсе (карта без панелей) — прямоугольник вкладки возвращается как есть.
            var bare = MapChromeLayout.CarveViewport(pane, 0f, 0f, 0f, 0f);
            ok &= Same(bare.X, pane.X) && Same(bare.Y, pane.Y)
                  && Same(bare.Width, pane.Width) && Same(bare.Height, pane.Height);

            Debug.Log(ok ? "Self-Test Carve Viewport: PASS" : "Self-Test Carve Viewport: FAIL");
        }

        static bool Same(float a, float b) => Mathf.Abs(a - b) < 0.001f;
    }
}
