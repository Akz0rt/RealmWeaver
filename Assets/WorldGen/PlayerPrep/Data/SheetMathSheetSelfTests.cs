using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Мелочи одноэкранного листа (макет p07): короткие имена и пассивная Внимательность.</summary>
    public class SheetMathSheetSelfTests : MonoBehaviour
    {
        [ContextMenu("Self-Test: лист — пассивная Внимательность")]
        public void SelfTestPassivePerception()
        {
            var d = new DerivedSheet();
            d.Skills.Add(new SkillLine { SkillId = "stealth", Bonus = 7 });
            d.Skills.Add(new SkillLine { SkillId = "perception", Bonus = 3 });
            bool ok = SheetMath.PassivePerception(d) == 13;          // не 17 (скрытность) и не 10
            var none = new DerivedSheet();
            none.Skills.Add(new SkillLine { SkillId = "stealth", Bonus = 7 });
            ok &= SheetMath.PassivePerception(none) == null;
            if (!ok) Debug.LogError($"FAIL пассивная: {SheetMath.PassivePerception(d)} / {SheetMath.PassivePerception(none)}");
            Done(ok);
        }

        [ContextMenu("Self-Test: лист — короткие имена характеристик")]
        public void SelfTestAbilityShort()
        {
            bool ok = SheetMath.AbilityShort("dex") == "ЛОВ" && SheetMath.AbilityShort("wis") == "МДР"
                   && SheetMath.AbilityShort("xyz") == "xyz";
            if (!ok) Debug.LogError("FAIL короткие имена");
            Done(ok);
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
