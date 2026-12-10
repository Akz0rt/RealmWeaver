using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Подсказки мастера: у всего, что можно выбрать, есть описание.</summary>
    public class RulesTextSelfTests : MonoBehaviour
    {
        [ContextMenu("Self-Test: подсказки — у каждого навыка, инструмента и языка есть описание")]
        public void SelfTestShippedEverythingHasText()
        {
            if (RulesTextSource.Provider == null) { Debug.LogError("FAIL подсказки: RulesTextSource.Provider не задан"); Done(false); return; }
            var r = RulesLoader.FromJson(RulesTextSource.Provider());
            var empty = r.Skills.Where(s => string.IsNullOrWhiteSpace(s.Text)).Select(s => "навык " + s.Id)
                .Concat(r.Tools.Where(t => string.IsNullOrWhiteSpace(t.Text)).Select(t => "инструмент " + t.Id))
                .Concat(r.Languages.Where(l => string.IsNullOrWhiteSpace(l.Text)).Select(l => "язык " + l.Id))
                .Concat(r.Feats.Where(f => string.IsNullOrWhiteSpace(f.Text)).Select(f => "черта " + f.Id))
                .Concat(r.Items.Where(i => string.IsNullOrWhiteSpace(i.Text)).Select(i => "предмет " + i.Id))
                .ToList();
            bool ok = empty.Count == 0 && r.Skills.Count > 0 && r.Tools.Count > 0 && r.Languages.Count > 0;
            if (!ok) Debug.LogError("FAIL без описания: " + string.Join(", ", empty));
            Done(ok);
        }

        [ContextMenu("Self-Test: имена — у каждого вида свой список")]
        public void SelfTestShippedNameLists()
        {
            if (RulesTextSource.Provider == null) { Debug.LogError("FAIL имена: RulesTextSource.Provider не задан"); Done(false); return; }
            var r = RulesLoader.FromJson(RulesTextSource.Provider());
            var poor = r.Races.Where(x => (r.NameLists.FirstOrDefault(n => n.RaceId == x.Id)?.Names.Count ?? 0) < 10)
                .Select(x => x.Id).ToList();
            bool ok = poor.Count == 0 && r.Races.Count == 9;
            if (!ok) Debug.LogError("FAIL виды без списка имён: " + string.Join(", ", poor));
            Done(ok);
        }

        static RulesData World()
        {
            var r = new RulesData { Id = "t", Title = "т", Attribution = "CC" };
            r.Skills.Add(new SkillDef { Id = "stealth", Name = "Скрытность", AbilityId = "dex", Text = "Прятаться." });
            r.Tools = new List<ToolDef> { new ToolDef { Id = "lute", Name = "Лютня", Group = "music", Text = "Играть баллады." } };
            r.Languages = new List<LanguageDef> { new LanguageDef { Id = "elvish", Name = "Эльфийский", Text = "Певучий." } };
            return r;
        }

        [ContextMenu("Self-Test: подсказки — варианты выбора несут описание")]
        public void SelfTestOptionsCarryText()
        {
            var r = World();
            var tools = ChoiceOps.OptionsOf(new ChoiceDef { Id = "x", Grants = "tool", FromToolGroups = { "music" } }, r);
            var listed = ChoiceOps.OptionsOf(new ChoiceDef { Id = "y", Grants = "skill", FromSkills = { "stealth" } }, r);
            var any = ChoiceOps.OptionsOf(new ChoiceDef { Id = "z", Grants = "skill" }, r);
            bool ok = tools.Single().Text == "Играть баллады."
                   && listed.Single().Text.Contains("Прятаться.") && any.Single().Text.Contains("Прятаться.");
            if (!ok) Debug.LogError($"FAIL тексты вариантов: «{tools.Single().Text}» / «{listed.Single().Text}» / «{any.Single().Text}»");
            Done(ok);
        }

        [ContextMenu("Self-Test: подсказки — навык называет свою характеристику")]
        public void SelfTestSkillHintNamesAbility()
        {
            var r = World();
            string s = RulesText.Skill(r, "stealth");
            string a = RulesText.Ability("dex");
            string unknown = RulesText.Skill(r, "nope");
            bool ok = s.Contains("Прятаться.") && s.Contains("Ловкость") && a.Length > 20 && unknown == "";
            if (!ok) Debug.LogError($"FAIL подсказка навыка: «{s}» / «{a}» / «{unknown}»");
            Done(ok);
        }

        [ContextMenu("Self-Test: подсказки — короткая строка карточки")]
        public void SelfTestShortLine()
        {
            string longText = "Первая фраза короткая. Вторая фраза уже лишняя для карточки.";
            string veryLong = new string('а', 200);
            bool ok = RulesText.FirstSentence(longText) == "Первая фраза короткая."
                   && RulesText.FirstSentence(veryLong).Length <= 91 && RulesText.FirstSentence(veryLong).EndsWith("…")
                   && RulesText.FirstSentence(null) == "";
            if (!ok) Debug.LogError($"FAIL короткая строка: «{RulesText.FirstSentence(longText)}»");
            Done(ok);
        }

        static void Done(bool ok, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        { if (ok) Debug.Log($"PASS {name}"); }
    }
}
