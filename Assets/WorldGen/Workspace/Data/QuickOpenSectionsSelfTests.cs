using System.Collections.Generic;
using UnityEngine;
using WorldGen.Notes.Data;

namespace WorldGen.Workspace.Data
{
    /// <summary>
    /// Разделы окна быстрого открытия по макету d12: «Страницы», «Текст страниц», «Объекты мира» — в этом
    /// порядке, а внутри раздела — порядок поиска (ранг). И подсветка совпадения в строке.
    ///
    /// Мутанты: «сортировка неустойчива» (внутри раздела порядок поиска меняется — два попадания в текст
    /// стоят в обратном алфавиту порядке), «попадание в текст посчитано страницей» (у него Kind = имя
    /// страницы, не пусто — классификатор по Kind ошибся бы), «карта мира — страница» (World у неё null);
    /// подсветка: «регистр не сложен», «отмечено не первое вхождение», «разметка внутри текста с “<”».
    /// </summary>
    public class QuickOpenSectionsSelfTests : MonoBehaviour
    {
        [ContextMenu("Self-Test: Quick Open Sections")]
        public void SelfTestSections()
        {
            bool ok = true;
            QuickHit Page(string t) => new QuickHit { Target = new SurfaceRef { Kind = SurfaceKind.Page, Id = t }, Title = t, Kind = "" };
            QuickHit Text(string t) => new QuickHit { Target = new SurfaceRef { Kind = SurfaceKind.Page, Id = t }, Title = t, Kind = t, Snippet = "…" + t + "…" };
            QuickHit Poi(string t) => new QuickHit { Target = new SurfaceRef { Kind = SurfaceKind.Page, Id = "" }, World = new WorldRef { Id = t }, Title = t, Kind = "город" };
            var map = new QuickHit { Target = new SurfaceRef { Kind = SurfaceKind.WorldMap, Id = "" }, Title = "Карта мира", Kind = "карта" };

            var hits = new List<QuickHit> { Poi("Хольмград"), Text("Я-текст"), Page("Склеп"), map, Text("А-текст"), Page("Брод") };
            QuickOpen.OrderBySection(hits);
            string got = string.Join(",", hits.ConvertAll(h => h.Title));
            const string want = "Склеп,Брод,Я-текст,А-текст,Хольмград,Карта мира";
            if (got != want) { Debug.LogError($"FAIL sections: порядок [{got}], ждали [{want}]"); ok = false; }

            if (QuickOpen.SectionOf(map) != QuickSection.World) { Debug.LogError("FAIL sections: карта мира не в «Объектах мира»"); ok = false; }
            if (QuickOpen.SectionTitle(QuickSection.Text) != "Текст страниц") { Debug.LogError("FAIL sections: подпись раздела текста"); ok = false; }

            void Mark(string text, string needle, string want2)
            {
                string m = QuickOpen.MarkMatch(text, needle, "[", "]");
                if (m != want2) { Debug.LogError($"FAIL mark: «{text}»/«{needle}» → «{m}», ждали «{want2}»"); ok = false; }
            }
            Mark("Сессия 2 — Склеп", "скле", "Сессия 2 — [Скле]п");
            Mark("склеп и склеп", "скле", "[скле]п и склеп");
            Mark("a<b скле", "скле", "a<b скле");
            Mark("Брод", "скле", "Брод");
            Mark("Брод", "", "Брод");

            Debug.Log(ok ? "Self-Test Quick Open Sections: PASS" : "Self-Test Quick Open Sections: FAIL");
        }
    }
}
