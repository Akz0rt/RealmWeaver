using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг 4 «Характеристики»: четыре способа, назначение «фишка → ячейка», совет для класса
    /// и прибавки предыстории. Все правила — в AbilityOps; здесь только показ.</summary>
    public class StepAbilities : IWizardStep
    {
        static readonly string[] MethodIds = { AbilityOps.Array, AbilityOps.PointBuy, AbilityOps.Roll, AbilityOps.Manual };
        static readonly string[] MethodLabels = { "Набор", "Очки", "Бросок", "Ввод" };

        // Экземпляр шага живёт, пока жива рамка: «взятая фишка» и режим прибавок переживают перестройку.
        int heldValue;          // 0 — фишка не взята
        bool? spreadMode;       // null — угадать по файлу

        public void Build(Transform body, WizardContext ctx)
        {
            var f = ctx.File;
            var r = ctx.Rules;
            var cls = r.Classes.FirstOrDefault(c => c.Id == f.ClassId);
            string method = AbilityOps.MethodOf(f);
            if (!AbilityOps.FreeValues(f).Contains(heldValue)) heldValue = 0;

            SoftUi.FieldLabel(body, "Способ");
            SoftUi.Segments(body, MethodLabels, System.Array.IndexOf(MethodIds, method), i =>
            {
                string next = MethodIds[i];
                if (next == method) return;
                void Apply() { AbilityOps.SetMethod(f, next, ctx.Rng); heldValue = 0; ctx.Rebuild(); }
                if (!AbilityOps.WouldLoseScores(f, next)) { Apply(); return; }
                ctx.Confirm("Сменить способ?", "Нынешние числа заменятся. Вернуть их будет нечем.", "Сменить способ", Apply);
                // Сегменты уже переключились сами; при «Нет» перестройка вернёт прежний способ на место.
                ctx.Rebuild();
            });
            SoftUi.Paragraph(body, Explain(method));

            bool pooled = method == AbilityOps.Array || method == AbilityOps.Roll;
            if (pooled) BuildPool(body, ctx, method, cls);

            BuildCells(body, ctx, method, cls);

            if (pooled && cls != null)
                SoftUi.Button(body, "Совет для класса", () => { AbilityOps.ApplySuggestion(f, cls); heldValue = 0; ctx.Rebuild(); });
            if (method == AbilityOps.PointBuy)
                SoftUi.Label(body, $"Осталось очков {WizardOps.PointBuyBudget - WizardOps.PointBuySpent(f.Base)} / {WizardOps.PointBuyBudget}",
                    SoftMetrics.BodySize, ThemeRole.Txt, bold: true);

            BuildBumps(body, ctx, cls);
        }

        static string Explain(string method)
        {
            switch (method)
            {
                case AbilityOps.Array: return "Шесть готовых чисел: 15, 14, 13, 12, 10, 8. Нажми число, потом характеристику.";
                case AbilityOps.PointBuy: return "Все начинают с 8. Подними нужные за 27 очков; 14 и 15 стоят дороже.";
                case AbilityOps.Roll: return "Шесть бросков 4к6 без наименьшего кубика. Нажми число, потом характеристику.";
                default: return "Впиши числа, которые выпали за столом или назвал ДМ (от 3 до 20).";
            }
        }

        // ── Фишки пула ───────────────────────────────────────────────────────────────────────

        void BuildPool(Transform body, WizardContext ctx, string method, ClassDef cls)
        {
            var f = ctx.File;
            var row = new GameObject("Pool", typeof(RectTransform)).transform;
            row.SetParent(body, false);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 6f;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;

            var free = AbilityOps.FreeValues(f);
            if (free.Count == 0) SoftUi.Label(row, "Все числа расставлены.", SoftMetrics.SmallSize, ThemeRole.Mut);
            bool heldShown = false;
            foreach (var v in free)
            {
                int value = v;
                bool held = !heldShown && value == heldValue;
                if (held) heldShown = true;
                var b = SoftUi.Pill(row, value.ToString(), held, () => { heldValue = heldValue == value ? 0 : value; ctx.Rebuild(); });
                SoftUi.LayoutOf(b.gameObject).minWidth = 44f;
            }

            if (method == AbilityOps.Roll)
            {
                var spacer = new GameObject("Spacer", typeof(RectTransform)).transform;
                spacer.SetParent(row, false);
                SoftUi.LayoutOf(spacer.gameObject).flexibleWidth = 1f;
                SoftUi.Button(row, "Перебросить", () =>
                {
                    void Reroll() { AbilityOps.Reroll(f, ctx.Rng); heldValue = 0; ctx.Rebuild(); }
                    if (AbilityOps.AbilitiesBlank(f)) Reroll();
                    else ctx.Confirm("Перебросить?", "Расставленные числа пропадут. Вернуть их будет нечем.", "Перебросить", Reroll);
                });
            }
        }

        // ── Шесть ячеек ──────────────────────────────────────────────────────────────────────

        void BuildCells(Transform body, WizardContext ctx, string method, ClassDef cls)
        {
            var f = ctx.File;
            var ids = SheetMath.AbilityOrder().ToList();
            var primary = ChoiceOps.Safe(cls?.PrimaryAbilities);

            for (int start = 0; start < ids.Count; start += 3)
            {
                var row = new GameObject("Row", typeof(RectTransform)).transform;
                row.SetParent(body, false);
                var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                h.spacing = 8f;
                h.childControlWidth = true; h.childControlHeight = true;
                h.childForceExpandWidth = true; h.childForceExpandHeight = true;
                for (int i = start; i < start + 3 && i < ids.Count; i++) Cell(row, ctx, method, ids[i], primary.Contains(ids[i]));
            }
        }

        void Cell(Transform row, WizardContext ctx, string method, string id, bool recommended)
        {
            var f = ctx.File;
            int baseValue = f.Base.Get(id);
            int bump = f.Bumps.Where(b => b.AbilityId == id).Sum(b => b.Amount);
            int total = baseValue + bump;
            bool pooled = method == AbilityOps.Array || method == AbilityOps.Roll;

            var card = SoftUi.Card(row, ThemeRole.Panel2);
            card.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(12, 12, 10, 10);
            card.GetComponent<VerticalLayoutGroup>().spacing = 4f;
            var le = SoftUi.LayoutOf(card.gameObject);
            le.flexibleWidth = 1f; le.minWidth = 0f;

            var head = new GameObject("Head", typeof(RectTransform)).transform;
            head.SetParent(card, false);
            var hh = head.gameObject.AddComponent<HorizontalLayoutGroup>();
            hh.childControlWidth = true; hh.childControlHeight = true;
            hh.childForceExpandWidth = false; hh.childForceExpandHeight = false;
            var name = SoftUi.Label(head, SheetMath.AbilityName(id), SoftMetrics.BodySize, ThemeRole.Txt, bold: true);
            SoftUi.LayoutOf(name.gameObject).flexibleWidth = 1f;
            if (recommended) SoftUi.Chip(head, "советуем");
            SoftUi.Hint(card, RulesText.Ability(id));

            SoftUi.Label(card, baseValue == 0 ? "—" : SheetMath.Signed(SheetMath.Modifier(total)), 28, ThemeRole.Txt, bold: true,
                anchor: TextAnchor.MiddleCenter);
            string line = baseValue == 0 ? "не назначено"
                : bump != 0 ? $"{baseValue} {SheetMath.Signed(bump)} = {total}" : $"{baseValue}";
            SoftUi.Label(card, line, SoftMetrics.SmallSize, ThemeRole.Mut, anchor: TextAnchor.MiddleCenter);

            if (pooled)
            {
                // Вся ячейка — кнопка: с фишкой ставит число, без фишки снимает стоящее.
                var img = card.GetComponent<Image>();
                var btn = card.gameObject.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.transition = Selectable.Transition.None;
                // С взятой фишкой ячейки подсвечены: «теперь нажми сюда».
                var normal = heldValue != 0 ? ThemeRole.AccentSoft : ThemeRole.Panel2;
                ThemeService.Tag(img, normal);
                // Наведение — мягкий акцент («сюда можно»), а не Selected: тот теперь тёмный, и Txt на нём не читается.
                card.gameObject.AddComponent<SoftHover>().Init(btn, img, normal,
                    heldValue != 0 ? ThemeRole.Panel : ThemeRole.AccentSoft);
                btn.onClick.AddListener(() =>
                {
                    if (heldValue != 0) { if (AbilityOps.Assign(f, id, heldValue)) heldValue = 0; }
                    else if (baseValue != 0) AbilityOps.Clear(f, id);
                    ctx.Rebuild();
                });
            }
            else if (method == AbilityOps.PointBuy)
            {
                SoftStepper st = null;
                st = SoftUi.Stepper(card, baseValue, delta =>
                {
                    bool ok = delta > 0 ? WizardOps.CanRaiseByPointBuy(f.Base, id) : WizardOps.CanLowerByPointBuy(f.Base, id);
                    if (!ok) return;
                    f.Base.Add(id, delta);
                    ctx.Rebuild();
                });
                st.SetLimits(WizardOps.CanLowerByPointBuy(f.Base, id), WizardOps.CanRaiseByPointBuy(f.Base, id));
            }
            else
            {
                SoftStepper st = null;
                st = SoftUi.Stepper(card, baseValue, delta =>
                {
                    int next = Mathf.Clamp(f.Base.Get(id) + delta, 3, 20);
                    f.Base.Add(id, next - f.Base.Get(id));
                    ctx.Rebuild();
                });
                st.SetLimits(baseValue > 3, baseValue < 20);
            }
        }

        // ── Прибавки предыстории ─────────────────────────────────────────────────────────────

        void BuildBumps(Transform body, WizardContext ctx, ClassDef cls)
        {
            var f = ctx.File;
            var bg = CharacterRules.BackgroundOf(f, ctx.Rules);
            var card = SoftUi.Card(body, ThemeRole.Panel);
            SoftUi.Title(card, "Прибавки предыстории", SoftMetrics.BodySize + 2);
            var choices = ChoiceOps.Safe(bg?.AbilityChoices);
            if (bg == null || choices.Count != 3)
            {
                SoftUi.Paragraph(card, "Сначала выбери предысторию: прибавки ставятся в пределах её трёх характеристик.");
                return;
            }
            SoftUi.Paragraph(card, "По правилам 2024 года прибавки даёт предыстория: +2 и +1 на две разные из трёх, или +1 на все три.");

            var mine = f.Bumps.Where(b => b.Source == "background").ToList();
            if (spreadMode == null) spreadMode = mine.Count == 3;
            bool spread = spreadMode.Value;
            SoftUi.Segments(card, new[] { "+2 / +1", "+1 / +1 / +1" }, spread ? 1 : 0, i =>
            {
                spreadMode = i == 1;
                if (i == 1) AbilityOps.SetBackgroundBumpsSpread(f, bg);
                else f.Bumps.RemoveAll(b => b.Source == "background");
                ctx.Rebuild();
            });

            if (!spread)
            {
                string plus2 = mine.FirstOrDefault(b => b.Amount == 2)?.AbilityId;
                string plus1 = mine.FirstOrDefault(b => b.Amount == 1)?.AbilityId;
                BumpRow(card, "+2", choices, plus2, id => { AbilityOps.SetBackgroundBumps(f, bg, id, plus1 == id ? null : plus1); ctx.Rebuild(); });
                BumpRow(card, "+1", choices, plus1, id => { AbilityOps.SetBackgroundBumps(f, bg, plus2 == id ? null : plus2, id); ctx.Rebuild(); });
                if (cls != null)
                    SoftUi.Button(card, "Совет", () => { AbilityOps.SuggestBackgroundBumps(f, bg, cls); ctx.Rebuild(); });
            }
        }

        static void BumpRow(Transform parent, string label, System.Collections.Generic.List<string> ids, string current,
                            System.Action<string> onPick)
        {
            var row = new GameObject("Bump" + label, typeof(RectTransform)).transform;
            row.SetParent(parent, false);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 6f;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            var l = SoftUi.Label(row, label, SoftMetrics.BodySize, ThemeRole.Txt, bold: true);
            SoftUi.LayoutOf(l.gameObject).minWidth = 36f;
            foreach (var id in ids)
            {
                string a = id;
                SoftUi.Hint(SoftUi.Pill(row, SheetMath.AbilityName(a), a == current, () => onPick(a)), RulesText.Ability(a));
            }
        }
    }
}
