using System.Collections.Generic;
using UnityEngine;
using WorldGen.Notes.Data;

namespace WorldGen.Workspace.Data
{
    /// <summary>
    /// Стенд на данные левого столбца по макету d09 (передача дизайна, этап 2а). Гоняется офлайн
    /// (Tools/notes-harness).
    ///
    /// Мутанты: «тип места не перенесён» (Meta пуст), «тип взят не у своего места» (у двух мест разные
    /// типы — перепутанные дали бы чужой), «типом стало имя»; «ширина 252 только у нового макета, а
    /// сохранённая прежняя по умолчанию осталась 236»; «в 252 переводится любая ширина меньше 252»
    /// (251 — не прежняя по умолчанию, её тянули руками) и «любая сохранённая ширина сброшена».
    /// </summary>
    public class NavigatorSpineSelfTests : MonoBehaviour
    {
        [ContextMenu("Self-Test: Navigator World Row Meta")]
        public void SelfTestWorldRowMeta()
        {
            bool ok = true;
            var world = new List<WorldObjectRef>
            {
                new WorldObjectRef { Kind = WorldRefKind.Poi, Id = "p1", Name = "Хольмград", KindLabel = "город" },
                new WorldObjectRef { Kind = WorldRefKind.Poi, Id = "p2", Name = "Склеп Вейра", KindLabel = "подземелье" },
            };
            var groups = NavigatorTree.Build(null, world, "");
            NavGroup w = null;
            foreach (var g in groups) if (g.Kind == NavGroupKind.World) w = g;
            if (w == null) { Debug.LogError("FAIL meta: нет раздела «Мир»"); ok = false; }
            else
            {
                foreach (var n in w.Nodes)
                {
                    string want = n.Title == "Хольмград" ? "город" : n.Title == "Склеп Вейра" ? "подземелье" : "";
                    if ((n.Meta ?? "") != want)
                    { Debug.LogError($"FAIL meta: «{n.Title}» — метка «{n.Meta}», ждали «{want}»"); ok = false; }
                }
            }
            Debug.Log(ok ? "Self-Test Navigator World Row Meta: PASS" : "Self-Test Navigator World Row Meta: FAIL");
        }

        [ContextMenu("Self-Test: Navigator Width 252")]
        public void SelfTestNavigatorWidth()
        {
            bool ok = true;
            if (System.Math.Abs(WorkspaceOps.NewDefault().NavigatorWidth - 252f) > 0.001f)
            { Debug.LogError($"FAIL width: новый макет {WorkspaceOps.NewDefault().NavigatorWidth}, ждали 252"); ok = false; }

            foreach (var (stored, want) in new[] { (236f, 252f), (251f, 251f), (300f, 300f) })
            {
                var l = WorkspaceOps.NewDefault();
                l.NavigatorWidth = stored;
                if (!WorkspaceOps.TryDeserialize(WorkspaceOps.Serialize(l), out var back))
                { Debug.LogError($"FAIL width: не прочиталось при {stored}"); ok = false; continue; }
                if (System.Math.Abs(back.NavigatorWidth - want) > 0.001f)
                { Debug.LogError($"FAIL width: сохранено {stored}, прочитано {back.NavigatorWidth}, ждали {want}"); ok = false; }
            }
            Debug.Log(ok ? "Self-Test Navigator Width 252: PASS" : "Self-Test Navigator Width 252: FAIL");
        }
    }
}
