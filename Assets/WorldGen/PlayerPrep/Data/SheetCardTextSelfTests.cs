using System;
using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Подписи карточки листа (макет p04).</summary>
    public class SheetCardTextSelfTests : MonoBehaviour
    {
        [ContextMenu("Self-Test: карточка листа — дата")]
        public void SelfTestWhen()
        {
            var now = new DateTime(2026, 12, 10, 9, 5, 0);
            bool ok = true;
            ok &= Check(SheetCardText.When(new DateTime(2026, 12, 10, 8, 7, 0), now), "сегодня, 08:07");
            ok &= Check(SheetCardText.When(new DateTime(2026, 12, 9, 21, 40, 0), now), "вчера, 21:40");
            // позавчера — уже без времени; месяц в родительном падеже
            ok &= Check(SheetCardText.When(new DateTime(2026, 12, 8, 21, 40, 0), now), "8 декабря");
            ok &= Check(SheetCardText.When(new DateTime(2026, 3, 3, 1, 0, 0), now), "3 марта");
            ok &= Check(SheetCardText.When(new DateTime(2025, 12, 9, 1, 0, 0), now), "9 декабря 2025");
            // «вчера» через границу месяца
            ok &= Check(SheetCardText.When(new DateTime(2026, 11, 30, 23, 0, 0), new DateTime(2026, 12, 1, 0, 30, 0)), "вчера, 23:00");
            Done(ok);
        }

        [ContextMenu("Self-Test: карточка листа — строка и буква")]
        public void SelfTestSublineAndInitial()
        {
            bool ok = true;
            ok &= Check(SheetCardText.Subline("Плут", 3, "Полурослик", "Преступник"), "Плут 3 · полурослик · преступник");
            ok &= Check(SheetCardText.Subline("Воин", 1, null, "Солдат"), "Воин 1 · солдат");
            ok &= Check(SheetCardText.Subline(null, 1, "Эльф", ""), "эльф");
            ok &= Check(SheetCardText.Initial("  ведра"), "В");
            ok &= Check(SheetCardText.Initial(""), "?");
            Done(ok);
        }

        static bool Check(string got, string want)
        {
            if (got == want) return true;
            Debug.LogError($"FAIL: «{got}» вместо «{want}»");
            return false;
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
