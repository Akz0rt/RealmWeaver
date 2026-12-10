using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using WorldGen.Generation;
using WorldGen.Notes.Data;
using WorldGen.Notes.Rendering;
using WorldGen.PlayerPrep.Data;
using WorldGen.PlayerPrep.Rendering;
using WorldGen.Rendering;
using WorldGen.Rendering.Theme;
using ThemeKind = WorldGen.Rendering.Theme.Theme;

namespace WorldGen.DebugTools
{
    /// <summary>Тур для конечной проверки дизайна: в режиме игры сам проходит экраны и снимает их в
    /// `Screenshots/tour` рядом с папкой Assets. Ничего не сохраняет на диск, кроме снимков: персонажи
    /// создаются в памяти, «Создать новый мир» отменяется, редакторы закрываются. Запуск — из меню
    /// «RealmWeaver → Тур скриншотов» (Assets/Editor/ScreenshotTourMenu.cs).
    ///
    /// Каждое действие обёрнуто в try: упавший шаг пишет ошибку в консоль и тур идёт дальше — снимок
    /// такого шага тоже полезен (видно, на чём остановилось).</summary>
    public class ScreenshotTour : MonoBehaviour
    {
        static void SwitchTo(MapScreenController msc, AppScreen screen)
        {
            var f = typeof(MapScreenController).GetField("switcher", BindingFlags.Instance | BindingFlags.NonPublic);
            (f?.GetValue(msc) as ScreenSwitcher)?.Show(screen);
        }

        public static string OutDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Screenshots", "tour"));

        static readonly ThemeKind[] AllThemes = { ThemeKind.Grimoire, ThemeKind.Kartograf, ThemeKind.Night };

        bool player, dm;
        ThemeKind startTheme;

        public static void Run(bool player, bool dm)
        {
            if (!Application.isPlaying) { Debug.LogWarning("[Тур] Нужен режим игры (Play)."); return; }
            var go = new GameObject("ScreenshotTour");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<ScreenshotTour>();
            t.player = player; t.dm = dm;
            t.StartCoroutine(t.Tour());
        }

        IEnumerator Tour()
        {
            Directory.CreateDirectory(OutDir);
            if (player) foreach (var f in Directory.GetFiles(OutDir, "p*.png")) File.Delete(f);
            if (dm) foreach (var f in Directory.GetFiles(OutDir, "d*.png")) File.Delete(f);
            startTheme = ThemeService.Current;
            Debug.Log($"[Тур] Начало. Снимки: {OutDir}");

            // ДМ первым: часть игрока грузит свои сцены, и открытый в программе проект пропадает
            if (dm) yield return DmPart();
            if (player) yield return PlayerPart();

            ThemeService.ApplyTheme(startTheme);
            Debug.Log($"[Тур] Готово. Снимков: {Directory.GetFiles(OutDir, "*.png").Length}. Папка: {OutDir}");
            Destroy(gameObject);
        }

        // ── Игрок ────────────────────────────────────────────────────────────────────────────────

        IEnumerator PlayerPart()
        {
            foreach (var th in AllThemes)
            {
                Do(() => ThemeService.ApplyTheme(th));
                SceneManager.LoadScene("Home");
                yield return Settle(1.0f);
                yield return Shot($"p01-home-{Key(th)}");
            }

            Do(() => ThemeService.ApplyTheme(ThemeKind.Grimoire));
            SceneManager.LoadScene("PlayerPrep");
            yield return Settle(1.0f);
            yield return Shot("p10-sheets-list");

            var ctrl = FindFirstObjectByType<PlayerPrepScreenController>();
            var rules = SheetRulesSource.Rules;
            if (ctrl == null || rules == null) { Debug.LogError("[Тур] Нет экрана игрока или справочника."); yield break; }

            // мастер: пустой персонаж, все девять шагов
            Do(() => ctrl.OpenWizard(new CharacterFile()));
            yield return Settle(0.5f);
            for (int i = 0; i < 9; i++)
            {
                int step = i;
                Do(() => WizardGoTo(step));
                yield return Settle(0.4f);
                yield return Shot($"p2{i}-wizard-empty-step{i + 1}");
            }

            // мастер с готовым героем (быстрый старт) — шаги, где видно выбранное
            var hero = new CharacterFile();
            Do(() => { if (rules.Presets.Count > 0) PresetOps.Apply(hero, rules, rules.Presets[0].Id); });
            Do(() => ctrl.OpenWizard(hero));
            yield return Settle(0.5f);
            foreach (int i in new[] { 0, 1, 3, 4, 6, 8 })
            {
                int step = i;
                Do(() => WizardGoTo(step));
                yield return Settle(0.4f);
                yield return Shot($"p3{i}-wizard-hero-step{i + 1}");
            }

            // лист в трёх темах, план прокачки
            foreach (var th in AllThemes)
            {
                Do(() => ThemeService.ApplyTheme(th));
                Do(() => ctrl.OpenSheet(hero));
                yield return Settle(0.6f);
                yield return Shot($"p40-sheet-{Key(th)}");
            }
            Do(() => ThemeService.ApplyTheme(ThemeKind.Grimoire));
            Do(() => ctrl.OpenSheet(hero));
            yield return Settle(0.5f);
            Do(() => LevelPlanView.Open(hero, rules, 2, null));
            yield return Settle(0.6f);
            yield return Shot("p41-level-plan");

            Do(() => ctrl.BackToList());
            yield return Settle(0.3f);
        }

        static void WizardGoTo(int step)
        {
            var shell = FindFirstObjectByType<WorldGen.PlayerPrep.Rendering.Wizard.WizardShell>();
            if (shell == null) throw new Exception("мастер не найден");
            var m = shell.GetType().GetMethod("GoTo", BindingFlags.Instance | BindingFlags.NonPublic);
            m.Invoke(shell, new object[] { step });
        }

        // ── ДМ ───────────────────────────────────────────────────────────────────────────────────

        IEnumerator DmPart()
        {
            if (FindFirstObjectByType<MapScreenController>() == null)
            {
                SceneManager.LoadScene("SampleScene");
                yield return Settle(3.0f);
            }
            var msc = FindFirstObjectByType<MapScreenController>();
            if (msc == null) { Debug.LogError("[Тур] Нет MapScreenController."); yield break; }

            foreach (var th in AllThemes)
            {
                Do(() => ThemeService.ApplyTheme(th));
                yield return Settle(0.6f);
                yield return Shot($"d01-workspace-{Key(th)}");
            }
            Do(() => ThemeService.ApplyTheme(ThemeKind.Grimoire));

            if (!msc.HasWorld)
            {
                yield return Shot("d10-world-create-noworld");
                Debug.LogWarning("[Тур] Мир не открыт — остальная часть ДМ пропущена. Откройте проект и запустите «ДМ» ещё раз.");
                yield break;
            }

            // создание мира и прогресс — без настоящей генерации
            Do(() => msc.RequestNewWorld());
            yield return Settle(0.6f);
            yield return Shot("d10-world-create");
            Do(() => ThemeService.ApplyTheme(ThemeKind.Night));
            yield return Settle(0.4f);
            yield return Shot("d11-world-create-night");
            Do(() => ThemeService.ApplyTheme(ThemeKind.Grimoire));
            Do(() => msc.CancelNewWorldRequest());
            yield return Settle(0.5f);

            Do(() =>
            {
                // через переключатель экранов: просто включённый экран прогресса оставался под рабочим
                SwitchTo(msc, AppScreen.Progress);
                msc.progressScreen.SetContext("Сид тур-1234 · материк · средний");
                msc.progressScreen.SetStep("Расчёт биомов", 0.62f);
            });
            yield return Settle(0.4f);
            yield return Shot("d12-progress");
            Do(() => SwitchTo(msc, AppScreen.Workspace));
            yield return Settle(0.4f);

            // заметки: обычная страница (+ поиск), доска, персонаж
            var doc = FindFirstObjectByType<NotesDocumentController>(FindObjectsInactive.Include)?.Document;
            var pages = doc != null ? doc.Groups.SelectMany(g => g.Pages).ToList() : new System.Collections.Generic.List<NotesPage>();
            var textPage = pages.Where(p => p.Character == null && p.Blocks.All(b => b.Kind != BlockKind.Canvas))
                                .OrderByDescending(p => p.Blocks.Count).FirstOrDefault();
            var boardPage = pages.FirstOrDefault(p => p.Blocks.Any(b => b.Kind == BlockKind.Canvas));
            var npcPage = pages.FirstOrDefault(p => p.Character != null);

            if (textPage != null)
            {
                Do(() => msc.OpenPageTab(textPage.Id, textPage.Name));
                yield return Settle(0.8f);
                yield return Shot("d20-page");
                Do(() => FindFirstObjectByType<PageSearchBar>()?.Open());
                yield return Settle(0.4f);
                yield return Shot("d21-page-search");
                Do(() => ThemeService.ApplyTheme(ThemeKind.Night));
                yield return Settle(0.4f);
                yield return Shot("d22-page-night");
                Do(() => ThemeService.ApplyTheme(ThemeKind.Grimoire));
            }
            else Debug.LogWarning("[Тур] Нет обычной страницы.");
            if (boardPage != null)
            {
                Do(() => msc.OpenPageTab(boardPage.Id, boardPage.Name));
                yield return Settle(0.8f);
                yield return Shot("d23-board");
            }
            else Debug.LogWarning("[Тур] Нет страницы с доской.");
            if (npcPage != null)
            {
                Do(() => msc.OpenPageTab(npcPage.Id, npcPage.Name));
                yield return Settle(0.8f);
                yield return Shot("d24-npc");
            }
            else Debug.LogWarning("[Тур] Нет страницы персонажа.");

            // места
            var pois = FindFirstObjectByType<PoiManager>(FindObjectsInactive.Include)?.GetAllPois();
            var dmgr = FindFirstObjectByType<DungeonManager>(FindObjectsInactive.Include);
            if (pois == null || pois.Count == 0) { Debug.LogWarning("[Тур] На карте нет точек."); yield break; }

            var first = pois[0];
            Do(() => msc.OpenPoiEditor(first));
            yield return Settle(0.8f);
            yield return Shot("d30-poi-editor");
            Do(() => ThemeService.ApplyTheme(ThemeKind.Night));
            yield return Settle(0.4f);
            yield return Shot("d31-poi-editor-night");
            Do(() => ThemeService.ApplyTheme(ThemeKind.Grimoire));
            Do(() => msc.ClosePoiEditor());
            yield return Settle(0.4f);

            foreach (var kind in new[] { InteriorKind.Dungeon, InteriorKind.Settlement, InteriorKind.Building })
            {
                var poi = dmgr == null ? null : pois.FirstOrDefault(p => dmgr.GetByPoiId(p.Id)?.Kind == kind);
                if (poi == null) { Debug.LogWarning($"[Тур] Нет точки с картой вида {kind}."); continue; }
                var interior = dmgr.GetByPoiId(poi.Id);
                string k = kind.ToString().ToLowerInvariant();
                Do(() => msc.OpenDungeonEditor(poi));
                yield return Settle(1.0f);
                yield return Shot($"d4{(int)kind}-{k}-editor");

                if (kind == InteriorKind.Dungeon && interior.Floors.Count > 0 && interior.Floors[0].Rooms.Count > 0)
                {
                    int roomId = interior.Floors[0].Rooms[0].Id;
                    Do(() => msc.OpenBattleGrid(roomId));
                    yield return Settle(1.0f);
                    yield return Shot("d50-battle-grid");
                    Do(() => msc.CloseBattleGrid());
                    yield return Settle(0.4f);
                }
                Do(() => msc.CloseDungeonEditor());
                yield return Settle(0.4f);
            }
        }

        // ── общее ────────────────────────────────────────────────────────────────────────────────

        static string Key(ThemeKind t) => t == ThemeKind.Kartograf ? "kartograf" : t == ThemeKind.Night ? "night" : "grimoire";

        static void Do(Action a)
        {
            try { a(); }
            catch (Exception e) { Debug.LogError("[Тур] Шаг упал: " + (e.InnerException ?? e)); }
        }

        static IEnumerator Settle(float seconds)
        {
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return new WaitForSecondsRealtime(seconds);
        }

        static IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(OutDir, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            yield return null;
            yield return null;
            Debug.Log("[Тур] " + name);
        }
    }
}
