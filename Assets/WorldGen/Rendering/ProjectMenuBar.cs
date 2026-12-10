using System.Collections.Generic;
using System.IO;
using System.Linq;
using SFB;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using WorldGen.Generation;
using WorldGen.Notes.Data;
using WorldGen.Notes.Rendering;
using WorldGen.Persistence;
using WorldGen.Rendering.RegionLabels;
using WorldGen.Rendering.Theme;
using ThemeMode = WorldGen.Rendering.Theme.Theme; // "Theme" alone is ambiguous here: it names both the enum and its containing namespace, and namespace wins over the using-directive-imported type when referenced from the parent WorldGen.Rendering namespace.

namespace WorldGen.Rendering
{
    /// <summary>
    /// 40px application menu bar pinned to the top of the screen (Main-screen shell redesign,
    /// 2026-07-06). Left side shows a logo square + "REALMWEAVER" wordmark followed by the menu
    /// items ("Файл" — a real dropdown wired to ProjectSerializer — plus inert "Правка"/"Вид"
    /// placeholders); the right side shows the current project's file name. The 46px MapToolbarUI
    /// strip and the docked panels sit directly below this bar (they offset by 40 + 46).
    /// Assign mapRenderer/poiManager/notesRoot in the Inspector.
    /// </summary>
    public class ProjectMenuBar : MonoBehaviour
    {
        /// <summary>Public so the one layout that has to reserve this strip derives it instead of copying the
        /// number: WorkspaceBuilder.MenuBarInset. Same public-const-as-single-source rule as
        /// MapToolbarUI.BarHeightPixels, which the map panels already offset themselves by.</summary>
        /// <summary>Высота прежней верхней полосы меню. С 10.12.2026 (макет d09) полосы нет — 0: оболочка
        /// и рамки хрома больше ничего под неё не отступают. Константа оставлена ради читателей,
        /// которые выводят из неё свои отступы.</summary>
        public const float BarHeightPixels = 0f;

        [Header("Источники")]
        public WorldMapRenderer mapRenderer;
        public PoiManager poiManager;
        public NotesRootBuilder notesRoot;
        public RegionLabelManager regionLabelManager;
        public DungeonManager dungeonManager;

        static readonly ExtensionFilter[] ProjectFilters =
        {
            new ExtensionFilter("D&D Project", "dndproj")
        };

        string currentPath; // null = never saved yet this session

        /// <summary>The project the app currently has open, or null/empty for a session that has never been
        /// saved. Read by WorkspaceController.RestoreFromPrefs as a SECOND opinion on which stored layout to
        /// restore — see there for why one opinion was not enough. Deliberately a getter, not a settable
        /// property: LoadFrom and SaveTo are the only two things that decide this, and the workspace is told
        /// about both explicitly (BeginProjectSwitch/EndProjectSwitch/RekeyWorkspaceTo) rather than left to
        /// poll for changes.
        ///
        /// ITSELF WIPED BY A DOMAIN RELOAD — `currentPath` is a plain field, so this returns null after a
        /// Play-mode recompile even though the project is still open. That is a real (pre-existing) defect:
        /// «Файл → Сохранить» after a recompile opens the save dialog instead of writing to the open file.
        /// (There is no keyboard shortcut for it — this app binds no Ctrl+S; the menu row is the only way.)
        /// It is NOT worked around here, because the caller's own rule (an empty answer never overrides a
        /// non-empty stored key) already makes this harmless in that direction.</summary>
        public string CurrentProjectPath => currentPath;

        /// <summary>Forgets which project is open, so «Сохранить» stops meaning "overwrite that file".
        /// Called by MapScreenController.RunGeneration at the moment a generated world replaces the loaded
        /// one — see there for the loss this prevents.
        ///
        /// NO SAVE-SEMANTICS DECISION IS BEING MADE HERE, which is worth stating because it looks like one.
        /// DoSave already branches on `currentPath == null` into DoSaveAs; this only makes that existing
        /// branch reachable from a state it could never previously be reached from. Before this arc's
        /// «Создать новый мир…» (c14736f) the generation form was ONLY shown when no world existed
        /// (DesiredScreen's `!hasMap`), which implies nothing had ever been loaded or saved, which implies
        /// currentPath was already null — so "the open project outlives the world it describes" was
        /// unreachable by construction, and nothing had to clear anything.
        ///
        /// UpdateProjectNameText, not just the field: the bar's right-hand label is the only thing on screen
        /// telling the DM which file «Сохранить» would write to, and leaving it showing the old project's
        /// name while the field says otherwise is the same defect one layer up — the screen and the code
        /// disagreeing about which project is open.</summary>
        public void ForgetCurrentProject()
        {
            currentPath = null;
            UpdateProjectNameText();
        }

        Font builtinFont;
        Transform canvasTransform;
        GameObject backdropGO;
        GameObject actionsPopupGO;

        enum MenuKind { File, View }
        MenuKind openMenuKind;

        void Awake()
        {
            builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            DisplayModeService.ApplySaved(); // restore windowed/fullscreen preference at launch
            EnsureEventSystemExists();
            // Clears an opaque modal a Play-mode domain reload left covering the whole application — see
            // ConfirmDialog.DismissStranded for what it is and why nothing else can reach it.
            //
            // HERE, AND NOT beside the other two stranded-overlay cleanups in WorkspaceBuilder, because
            // ConfirmDialog is APP-WIDE where those are shell-owned: it is raised by this class's own
            // save/load errors and by «Создать новый мир?» — neither of which involves the workspace — so a
            // cleanup hung on a shell rebuild would miss it in any scene without a shell, and would tie the
            // lifetime of an application modal to a component that does not own it. This Awake is the app's
            // one always-present chrome, runs on every reload, and already carries the same shape of
            // repair in EnsureEventSystemExists above.
            //
            // A no-op on the launch path and on every reload that did not land on an open dialog, which is
            // nearly all of them.
            ConfirmDialog.DismissStranded();
            DemolishForRebuild();
            BuildUI();
        }

        /// <summary>Destroys the bar this Awake built LAST time, so BuildUI can build it again from scratch.
        /// The same demolish-and-rebuild shape WorkspaceBuilder.Awake argues for at length, applied to the
        /// one overlay in this project that had NO recovery of any kind.
        ///
        /// WHAT IT CLOSES, and this is the twelfth sighting of the arc's reload family rather than a new
        /// idea. OpenMenu builds the dropdown's outside-click catcher as a full-screen, alpha-0 Image+Button
        /// («MenuBackdrop») under this class's canvas, dismissed by a runtime onClick listener. A Play-mode
        /// domain reload wipes the listener and the only handle to it (`backdropGO`, a plain field) while the
        /// GameObject survives — active, stretched to the whole screen, and still raycasting, because alpha 0
        /// does not disable uGUI hit-testing. CloseActionsPopup's `backdropGO != null` guard then sees
        /// nothing to close, and re-opening the menu does not help either: ToggleMenu reads the same null
        /// field, takes its "nothing open" branch, and builds a FRESH pair that CloseActionsPopup later
        /// destroys instead. The strand is unreachable for the rest of the session.
        ///
        /// WHY THAT IS WORSE THAN THE THREE OVERLAYS TASK 11 ALREADY FIXED: this canvas sorts at 100, so
        /// everything below it dies to the mouse — the whole workspace shell (70), the docked tool
        /// panels (60), GenerationScreenUI and PoiInfoPopup (50), MapToolbarUI (40) and the
        /// map camera. And nothing is drawn or dimmed, so unlike ConfirmDialog's opaque backdrop there is no
        /// visible cause at all: the application simply stops responding. Reached by opening «Файл» and
        /// alt-tabbing to the Editor, which recompiles on regaining focus by default.
        ///
        /// PRE-EXISTING, not a regression — byte-identical at the merge-base, and Editor-only, since a player
        /// build has no domain reload. It is fixed here anyway because the DM meets it during the in-Editor
        /// checkpoint that gates this work, and "the app went dead and nothing looks wrong" is the worst
        /// possible thing to hand them.
        ///
        /// IT ALSO CLOSES THE DUPLICATE-BAR LEAK. BuildUI was previously unguarded, so a reload left TWO
        /// «ProjectMenuBarCanvas» objects at order 100, each with its own GraphicRaycaster and opaque 40px
        /// bar, with the old canvas's projectNameText still showing the serialized project name while the new
        /// one renders «Проект не сохранён» against the reload-wiped currentPath — two strings smeared over
        /// each other. A bare `childCount > 0` early-return would have fixed NEITHER: it preserves the old
        /// canvas AND leaves backdropGO null, i.e. the strand exactly as it was.
        ///
        /// DESTROYS EVERY CHILD rather than naming the canvas, matching WorkspaceBuilder.DemolishForRebuild —
        /// BuildUI's canvas is the only thing this class parents to `transform` (MenuBackdrop and MenuPopup
        /// hang off the canvas and die with it), so "all children" and "the canvas" are the same set today,
        /// and a future sibling is covered for free.
        ///
        /// DestroyImmediate rather than Destroy, but for a DIFFERENT reason than WorkspaceBuilder's: nothing
        /// looks this canvas up by name, so there is no Transform.Find ambiguity to avoid. What a deferred
        /// Destroy would leave is a frame in which two order-100 canvases both carry a GraphicRaycaster and
        /// the stranded backdrop is still live — i.e. one more frame of exactly the defect being fixed, at
        /// the moment the app is least able to explain itself.
        ///
        /// A no-op on the launch path: the ProjectMenuBar GameObject in SampleScene.unity has
        /// `m_Children: []`, so the first run destroys nothing.</summary>
        void DemolishForRebuild()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
                DestroyImmediate(transform.GetChild(i).gameObject);
        }

        static void EnsureEventSystemExists()
        {
            if (EventSystem.current != null) return;
            var go = new GameObject("EventSystem (auto-created)");
            go.AddComponent<EventSystem>();
            go.AddComponent<InputSystemUIInputModule>();
        }

        // ── File actions ──────────────────────────────────────────────────────

        void DoSave()
        {
            if (currentPath == null) { DoSaveAs(); return; }
            SaveTo(currentPath);
        }

        void DoSaveAs()
        {
            string path = StandaloneFileBrowser.SaveFilePanel("Сохранить проект", "", "project", ProjectFilters);
            if (string.IsNullOrEmpty(path)) return;
            SaveTo(path);
        }

        void SaveTo(string path)
        {
            if (mapRenderer == null)
            {
                Debug.LogWarning("ProjectMenuBar: mapRenderer не назначен в инспекторе.");
                return;
            }
            if (mapRenderer.Cells == null)
            {
                ConfirmDialog.ShowInfo(builtinFont, "Карта ещё не создана", "Сначала сгенерируйте карту.");
                return;
            }

            var pois = poiManager != null ? poiManager.GetAllPois() : new List<PoiData>();
            var notes = notesRoot != null ? notesRoot.DocumentController.Document : new NotesDocument();

            try
            {
                var regionLabels = regionLabelManager != null ? new List<RegionLabelData>(regionLabelManager.GetAll()) : new List<RegionLabelData>();
                var dungeons = dungeonManager != null ? new List<InteriorData>(dungeonManager.GetAll()) : new List<InteriorData>();
                var paintedRivers = new List<PaintedRiver>(mapRenderer.PaintedRivers);
                // Гор в списке аргументов нет намеренно: они производные от высоты клеток, которая
                // сохраняется вместе с mapRenderer.Cells (решение ДМ 2026-08-14).
                ProjectSerializer.Save(path, mapRenderer.LastGenParams, mapRenderer.Cells, pois, notes, regionLabels, dungeons, paintedRivers);
            }
            catch (System.Exception ex)
            {
                ConfirmDialog.ShowInfo(builtinFont, "Не удалось сохранить файл", ex.Message);
                return;
            }

            currentPath = path;
            UpdateProjectNameText();
            RecentProjectsList.Push(path);
            // Re-points the workspace's stored layout at the file just written, WITHOUT restoring
            // anything: the tabs on screen are the ones this file should have, and any OTHER project's
            // stored layout is deliberately left alone. See MapScreenController.RekeyWorkspaceTo.
            //
            // BOTH SAVE PATHS REACH HERE, not just «Сохранить как…»: DoSave calls SaveTo(currentPath) for a
            // plain «Сохранить» too, so on that path the key is normally already `path` and this is an
            // idempotent re-assignment plus one extra write. Harmless, not useful.
            //
            // AN EARLIER REVISION CLAIMED MORE THAN THAT — that a plain «Сохранить» would put the workspace
            // back on the right slot after a domain reload lost both copies of the key. It cannot, and the
            // contradiction was visible two screens up: with `currentPath` wiped, DoSave takes its OTHER
            // branch into DoSaveAs, so what reaches this method is whatever path the DM picks in the file
            // dialog. That is still a correct re-key — it is simply not a recovery, because the DM chose the
            // destination rather than the app remembering it. `currentPath`'s own declaration says «null =
            // never saved yet this session», which is exactly the state a reload counterfeits.
            // Placed after currentPath so this method has exactly one notion of "the project is now `path`".
            MapScreens()?.RekeyWorkspaceTo(path);
        }

        /// <summary>KNOWN, DOCUMENTED, NOT GUARDED: this is reachable WHILE A GENERATION IS RUNNING.
        /// ProjectMenuBar is not a member of any AppScreen in MapScreenController.EnsureSwitcher's table —
        /// deliberately, since the bar is the app's persistent chrome and «Вернуться к текущему миру» has to
        /// stay reachable over the generation form — so the switcher never deactivates it, and the Progress
        /// screen does not cover it (the bar's canvas sorts at 100, above Progress's 50).
        ///
        /// WHAT ACTUALLY HAPPENS, traced rather than assumed. StandaloneFileBrowser.OpenFilePanel is a
        /// BLOCKING native dialog, so the generation coroutine is frozen at whatever yield it had reached.
        /// LoadFrom then runs to completion atomically inside that freeze — Begin/EndProjectSwitch included,
        /// so the loaded project's layout is restored and its key installed correctly. The coroutine then
        /// resumes and finishes replacing the world with the GENERATED one, and its own
        /// RekeyTo("")/ForgetCurrentProject fire — so the DM ends on the generated world, correctly detached
        /// from the project they just opened, whose stored layout was never written to. Confusing, but not
        /// lossy: nothing is attributed to the wrong project in either direction.
        ///
        /// NOT GUARDED because every obvious guard is worse than the confusion. Disabling the row mid-
        /// generation would need the same «is generating» state ProjectMenuBar deliberately does not track;
        /// cancelling the generation on open would destroy work the DM did not ask to lose; and adding the
        /// bar to the switcher's Progress screen would take «Вернуться к текущему миру» with it. Р5 owns the
        /// menu-bar rework and is where a real answer belongs.</summary>
        void DoOpen()
        {
            var paths = StandaloneFileBrowser.OpenFilePanel("Открыть проект", "", ProjectFilters, false);
            if (paths == null || paths.Length == 0 || string.IsNullOrEmpty(paths[0])) return;
            LoadFrom(paths[0]);
        }

        /// <summary>Lets other screens (e.g. GenerationScreenUI's "Открыть проект…") trigger the same Open flow.</summary>
        public void TriggerOpenFromExternal() => DoOpen();

        /// <summary>The screen controller «Создать новый мир…» routes to (Task 10c Step 4), and — since
        /// Task 11 — the workspace's project-switch seam as well (see LoadFrom/SaveTo). DISCOVERED rather
        /// than added as an Inspector field: when this was written a new serialized field would have needed
        /// SampleScene.unity edited, which only Task 11 was allowed to do, and it stayed discovered because
        /// re-searching on every miss also recovers the reference after a Play-mode domain reload wipes it
        /// while the component itself survives — this arc's recurring defect family.
        /// FindObjectsInactive.Include because nothing guarantees the controller's GameObject is active.
        ///
        /// Null in a scene without one. Every caller treats that as "do nothing": the two world rows are not
        /// offered (see OpenMenu's offerNewWorld/offerReturnToWorld), and the project switch simply does not
        /// happen — which is correct, because a scene with no MapScreenController has no workspace to switch
        /// either.</summary>
        MapScreenController MapScreens()
        {
            if (mapScreens != null) return mapScreens;
            mapScreens = FindFirstObjectByType<MapScreenController>(FindObjectsInactive.Include);
            return mapScreens;
        }

        MapScreenController mapScreens;

        void LoadFrom(string path)
        {
            if (mapRenderer == null)
            {
                Debug.LogWarning("ProjectMenuBar: mapRenderer не назначен в инспекторе.");
                return;
            }

            var result = ProjectSerializer.Load(path);
            if (!result.Success)
            {
                ConfirmDialog.ShowInfo(builtinFont, "Ошибка", result.ErrorMessage);
                return;
            }
            if (!string.IsNullOrEmpty(result.WarningMessage))
                ConfirmDialog.ShowInfo(builtinFont, "Предупреждение", result.WarningMessage);

            // THE WORKSPACE'S PROJECT SWITCH BRACKETS EVERY LINE THAT REPLACES WORLD STATE (Task 11), and
            // this is the earliest point it can open: both early returns above are refusals that change
            // nothing, so a switch begun before them would have to be unwound. From here on the world is
            // being replaced, and the very first line of it — LoadFromCells — raises OnWorldRegenerated,
            // which prunes the workspace's tabs and would otherwise SAVE that pruned layout under the
            // OUTGOING project's key. See WorkspaceController.BeginProjectSwitch for the full collision.
            //
            // try/finally, not two straight-line calls: if any loader below throws, the workspace must not be
            // left permanently unable to persist.
            //
            // `completed` IS WHAT STOPS THE finally FROM PROMOTING A FAILED LOAD INTO A SUCCESSFUL SWITCH.
            // It is set on the same line region as currentPath, so "the switch completed" and "this method
            // now calls `path` current" are one fact rather than two that could drift. A finally that always
            // called EndProjectSwitch would re-key to a project that never opened and prune against the
            // PREVIOUS project's still-live document — see WorkspaceController.AbortProjectSwitch, which
            // spells out why each of those is worse than doing nothing.
            var screens = MapScreens();
            bool completed = false;
            screens?.BeginProjectSwitch();
            try
            {
                mapRenderer.LoadFromCells(result.Cells, result.GenerationParams);
                // Строго ПОСЛЕ LoadFromCells: та снимает реки предыдущего проекта (см. её код),
                // так что порядок наоборот оставил бы карту без только что загруженных рек.
                mapRenderer.LoadPaintedRivers(result.Rivers);
                poiManager?.LoadPois(result.Pois);
                dungeonManager?.LoadDungeons(result.Dungeons);
                regionLabelManager?.LoadLabels(result.RegionLabels);
                notesRoot?.DocumentController.LoadDocument(result.Notes);

                currentPath = path;
                UpdateProjectNameText();
                RecentProjectsList.Push(path);
                completed = true;
            }
            finally
            {
                // LAST, deliberately: the restore inside EndProjectSwitch prunes against what exists, and
                // every loader above has to have run for that question to have an answer. It is also what
                // makes the ordering structural instead of incidental — the tabs are restored after the
                // mid-load prune because the restore is the LOAD'S LAST ACT, not because two statements
                // happen to be in that order.
                if (completed) screens?.EndProjectSwitch(path);
                else screens?.AbortProjectSwitch();
            }
        }

        RawImage logoMark;

        void ApplyLogoMark()
        {
            if (logoMark == null) return;
            var cur = ThemeService.Current;
            string key = cur == WorldGen.Rendering.Theme.Theme.Kartograf ? "kartograf" : cur == WorldGen.Rendering.Theme.Theme.Night ? "night" : "grimoire";
            logoMark.texture = Resources.Load<Texture2D>("Logo/small-" + key);
            logoMark.enabled = logoMark.texture != null;
        }

        void OnDestroy() => ThemeService.ThemeChanged -= ApplyLogoMark;

        // ── UI construction ──────────────────────────────────────────────────

        void BuildUI()
        {
            var canvasGO = new GameObject("ProjectMenuBarCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100; // above the map/notes UI, below dropdown/dialog overlays (30000+)
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            canvasTransform = canvasGO.transform;
            // Полосы меню больше нет (макет d09, 10.12.2026): логотип и «Файл / Правка / Вид» живут в шапке
            // левого столбца — её строит BuildSpineHeader по просьбе NavigatorView. Здесь, на своём холсте,
            // остаются только выпадающие меню: им нужно лечь поверх всего.
            UpdateProjectNameText();
        }

        /// <summary>Высота шапки левого столбца: строка логотипа (52) + строка меню (28 + 10 снизу).</summary>
        public const float SpineHeaderHeight = 52f + 38f;

        RectTransform fileButtonRect, viewButtonRect;
        Image fileButtonImg, viewButtonImg;
        Text fileButtonText, viewButtonText;

        /// <summary>Строит логотип и кнопки меню в слоте шапки столбца. Зовётся NavigatorView при каждой
        /// сборке оболочки: слот принадлежит столбцу и умирает вместе с ним, а меню — этому объекту.</summary>
        public void BuildSpineHeader(RectTransform slot)
        {
            if (slot == null) return;
            for (int i = slot.childCount - 1; i >= 0; i--) Destroy(slot.GetChild(i).gameObject);
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var logoRow = SoftUi.Node("LogoRow", slot);
            logoRow.anchorMin = new Vector2(0f, 1f); logoRow.anchorMax = Vector2.one;
            logoRow.pivot = new Vector2(0.5f, 1f);
            logoRow.sizeDelta = new Vector2(0f, 52f);
            logoRow.anchoredPosition = Vector2.zero;

            // Малый знак из передачи (logo/RealmWeaver-small-<тема>.svg → PNG 128 в Resources/Logo):
            // свой на каждую тему, меняется вместе с ней.
            var mark = SoftUi.Node("Mark", logoRow);
            mark.anchorMin = mark.anchorMax = new Vector2(0f, 0.5f);
            mark.sizeDelta = new Vector2(26f, 26f);
            mark.anchoredPosition = new Vector2(16f + 12f, 0f);
            logoMark = mark.gameObject.AddComponent<RawImage>();
            logoMark.raycastTarget = false;
            ApplyLogoMark();
            ThemeService.ThemeChanged -= ApplyLogoMark;
            ThemeService.ThemeChanged += ApplyLogoMark;

            var word = SoftUi.Label(logoRow, "RealmWeaver", 19, ThemeRole.SpineText, bold: true);
            var wrt = word.rectTransform;
            wrt.anchorMin = Vector2.zero; wrt.anchorMax = Vector2.one;
            wrt.offsetMin = new Vector2(16f + 24f + 10f, 0f); wrt.offsetMax = new Vector2(-8f, 0f);

            var menuRow = SoftUi.Node("MenuRow", slot);
            menuRow.anchorMin = new Vector2(0f, 1f); menuRow.anchorMax = Vector2.one;
            menuRow.pivot = new Vector2(0.5f, 1f);
            menuRow.offsetMin = new Vector2(10f, -52f - 28f);
            menuRow.offsetMax = new Vector2(-10f, -52f);
            var h = menuRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 2f;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = true; h.childForceExpandHeight = true;

            (fileButtonRect, fileButtonImg, fileButtonText) = SpineMenuButton(menuRow, "Файл", () => ToggleMenu(MenuKind.File));
            SpineMenuButton(menuRow, "Правка", null);   // пункта пока нет — кнопка тихая, как и раньше
            (viewButtonRect, viewButtonImg, viewButtonText) = SpineMenuButton(menuRow, "Вид", () => ToggleMenu(MenuKind.View));
            PaintMenuButtons();
        }

        (RectTransform, Image, Text) SpineMenuButton(Transform parent, string label, System.Action onClick)
        {
            var rt = SoftUi.Node("Menu_" + label, parent);
            var img = SoftUi.Plate(rt.gameObject, ThemeRole.SpineRaised, SoftMetrics.SegmentRadius);
            var text = SoftUi.Label(rt, label, SoftMetrics.BodySize, onClick != null ? ThemeRole.SpineText : ThemeRole.SpineMuted,
                anchor: TextAnchor.MiddleCenter);
            SoftUi.Stretch(text.rectTransform);
            if (onClick != null)
            {
                var btn = rt.gameObject.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() => onClick());
                var shade = SoftUi.Shade(rt, SoftMetrics.SegmentRadius);
                shade.transform.SetSiblingIndex(0);
                rt.gameObject.AddComponent<SoftHover>().Init(btn, img, ThemeRole.SpineRaised, null, shade);
            }
            return (rt, img, text);
        }

        /// <summary>Открытое меню — его кнопка в цвете выбранной строки (spine-selected), как в макете.</summary>
        void PaintMenuButtons()
        {
            bool fileOpen = actionsPopupGO != null && openMenuKind == MenuKind.File;
            bool viewOpen = actionsPopupGO != null && openMenuKind == MenuKind.View;
            void Paint(Image img, Text text, bool open)
            {
                if (img == null) return;
                var hover = img.GetComponent<SoftHover>();
                if (hover != null) hover.SetNormal(open ? ThemeRole.SpineSelected : ThemeRole.SpineRaised);
                else ThemeService.Tag(img, open ? ThemeRole.SpineSelected : ThemeRole.SpineRaised);
                ThemeService.Tag(text, open ? ThemeRole.SpineSelectedText : ThemeRole.SpineText);
            }
            Paint(fileButtonImg, fileButtonText, fileOpen);
            Paint(viewButtonImg, viewButtonText, viewOpen);
        }

        /// <summary>Имя файла проекта для полосы вкладок (справа, макет d09): null — проект не сохранён.</summary>
        public static string CurrentFileLabel { get; private set; }

        /// <summary>Имя файла сменилось — полоса вкладок перерисовывает подпись.</summary>
        public static event System.Action FileLabelChanged;

        void UpdateProjectNameText()
        {
            CurrentFileLabel = string.IsNullOrEmpty(currentPath) ? null : System.IO.Path.GetFileName(currentPath);
            FileLabelChanged?.Invoke();
        }

        void ToggleMenu(MenuKind kind)
        {
            if (actionsPopupGO != null && openMenuKind == kind) { CloseActionsPopup(); return; }
            if (actionsPopupGO != null) CloseActionsPopup();
            openMenuKind = kind;
            OpenMenu(kind);
        }

        const float PopupPad = 6f, PopupRowHeight = 30f;

        /// <summary>Левый нижний угол элемента столбца в координатах холста меню. Оба холста — экранные
        /// без масштаба, но перевод через экранную точку не зависит и от этого.</summary>
        Vector2 BelowInCanvas(RectTransform anchor, float gap)
        {
            var corners = new Vector3[4];
            anchor.GetWorldCorners(corners);   // [0] — левый нижний
            var canvasRt = (RectTransform)canvasTransform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt,
                RectTransformUtility.WorldToScreenPoint(null, corners[0]), null, out var local);
            // Локальная точка — от центра холста; меню привязано к левому верхнему углу.
            return local + new Vector2(canvasRt.rect.width / 2f, -canvasRt.rect.height / 2f) + new Vector2(0f, -gap);
        }

        RectTransform NewPopup(string name, float width, Vector2 topLeft)
        {
            var rt = SoftUi.Node(name, canvasTransform);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = topLeft;
            rt.sizeDelta = new Vector2(width, 0f);
            const int blur = 18;
            var shadow = SoftUi.Layer(rt, "Shadow", SoftSprites.Shadow(12, blur), ThemeRole.ShadowFloat);
            shadow.rectTransform.offsetMin = new Vector2(-blur, -blur - 6f);
            shadow.rectTransform.offsetMax = new Vector2(blur, blur - 6f);
            SoftUi.Layer(rt, "Fill", SoftSprites.Rounded(12), ThemeRole.Panel).raycastTarget = true;
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            int p = (int)PopupPad;
            v.padding = new RectOffset(p, p, p, p);
            v.spacing = 0f;
            v.childControlWidth = true; v.childForceExpandWidth = true;
            v.childControlHeight = true; v.childForceExpandHeight = false;
            rt.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return rt;
        }

        GameObject recentPopupGO;

        void OpenMenu(MenuKind kind)
        {
            backdropGO = new GameObject("MenuBackdrop", typeof(RectTransform));
            backdropGO.transform.SetParent(canvasTransform, false);
            var backdropImg = backdropGO.AddComponent<Image>();
            backdropImg.color = new Color(0f, 0f, 0f, 0f);
            var backdropBtn = backdropGO.AddComponent<Button>();
            backdropBtn.targetGraphic = backdropImg;
            backdropBtn.onClick.AddListener(() => CloseActionsPopup());
            SoftUi.Stretch((RectTransform)backdropGO.transform);

            var anchor = kind == MenuKind.File ? fileButtonRect : viewButtonRect;
            Vector2 topLeft = anchor != null ? BelowInCanvas(anchor, 6f) : new Vector2(10f, -SpineHeaderHeight);
            var popup = NewPopup("MenuPopup", kind == MenuKind.File ? 290f : 260f, topLeft);
            actionsPopupGO = popup.gameObject;

            if (kind == MenuKind.View)
            {
                // Как в макете d13: подпись «Тема», три темы с отметкой у текущей, затем режим окна.
                PopupCaption(popup, "Тема");
                foreach (ThemeMode theme in System.Enum.GetValues(typeof(ThemeMode)))
                {
                    var t = theme;
                    AddPopupAction(popup, ThemePalette.DisplayName(t), () =>
                    {
                        CloseActionsPopup();
                        ThemeService.ApplyTheme(t);
                    }, ticked: ThemeService.Current == t);
                }
                PopupSeparator(popup);
                AddPopupAction(popup, DisplayModeService.IsWindowed ? "Полноэкранный режим" : "Оконный режим", () =>
                {
                    CloseActionsPopup();
                    DisplayModeService.Toggle();
                });
                PaintMenuButtons();
                return;
            }

            var screens = MapScreens();
            bool offerNewWorld = screens != null && screens.HasWorld && !screens.NewWorldRequested;
            bool offerReturnToWorld = screens != null && screens.NewWorldRequested;

            if (offerNewWorld)
            {
                AddPopupAction(popup, "Создать новый мир…", () =>
                {
                    CloseActionsPopup();
                    ConfirmDialog.Show(builtinFont, "Создать новый мир?",
                        "Текущий мир будет заменён сгенерированным. Несохранённые изменения будут потеряны.", "Создать",
                        confirmed => { if (confirmed) MapScreens()?.RequestNewWorld(); }, danger: false);
                });
            }
            else if (offerReturnToWorld)
            {
                AddPopupAction(popup, "Вернуться к текущему миру", () =>
                {
                    CloseActionsPopup();
                    MapScreens()?.CancelNewWorldRequest();
                });
            }
            AddPopupAction(popup, "Открыть…", () => { CloseActionsPopup(); DoOpen(); });
            RectTransform recentRow = null;
            recentRow = AddPopupAction(popup, "Открыть последние", () =>
            {
                if (recentPopupGO != null) { Destroy(recentPopupGO); recentPopupGO = null; return; }
                OpenRecentSubmenu(recentRow);
            }, meta: "▸");
            PopupSeparator(popup);
            AddPopupAction(popup, "Сохранить", () => { CloseActionsPopup(); DoSave(); });
            AddPopupAction(popup, "Сохранить как…", () => { CloseActionsPopup(); DoSaveAs(); });
            PopupSeparator(popup);
            AddPopupAction(popup, "← Главный экран", () =>
            {
                CloseActionsPopup();
                ConfirmDialog.Show(builtinFont, "Выйти на главный экран?",
                    "Несохранённые изменения проекта будут потеряны.", "Выйти",
                    confirmed =>
                    {
                        if (confirmed) UnityEngine.SceneManagement.SceneManager.LoadScene("Home");
                    }, danger: false);
            });
            PaintMenuButtons();
        }

        /// <summary>«Открыть последние» — подменю справа от своей строки (макет d09): имя файла и когда
        /// он менялся.</summary>
        void OpenRecentSubmenu(RectTransform row)
        {
            if (row == null) return;
            var corners = new Vector3[4];
            row.GetWorldCorners(corners);   // [2] — правый верхний
            var canvasRt = (RectTransform)canvasTransform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt,
                RectTransformUtility.WorldToScreenPoint(null, corners[2]), null, out var local);
            var topLeft = local + new Vector2(canvasRt.rect.width / 2f + 10f, -canvasRt.rect.height / 2f + PopupPad);
            var sub = NewPopup("RecentPopup", 260f, topLeft);
            recentPopupGO = sub.gameObject;

            var recentPaths = RecentProjectsList.Get().Where(File.Exists).ToList();
            if (recentPaths.Count == 0)
            {
                PopupCaption(sub, "Пока пусто — здесь появятся открытые проекты");
                return;
            }
            foreach (var path in recentPaths)
            {
                string capturedPath = path;
                AddPopupAction(sub, Path.GetFileName(path), () => { CloseActionsPopup(); LoadFrom(capturedPath); },
                    meta: WhenChanged(path));
            }
        }

        static string WhenChanged(string path)
        {
            try
            {
                var t = File.GetLastWriteTime(path);
                if (t.Date == System.DateTime.Today) return "сегодня";
                if (t.Date == System.DateTime.Today.AddDays(-1)) return "вчера";
                return t.ToString("d MMM", new System.Globalization.CultureInfo("ru-RU"));
            }
            catch { return ""; }
        }

        void CloseActionsPopup(bool keepExpandedFlag = false)
        {
            if (backdropGO != null) Destroy(backdropGO);
            backdropGO = null;
            if (recentPopupGO != null) Destroy(recentPopupGO);
            recentPopupGO = null;
            if (actionsPopupGO != null) Destroy(actionsPopupGO);
            actionsPopupGO = null;
            PaintMenuButtons();
        }

        /// <summary>Строка меню (rw-row): прозрачная, наведение — surface-2, справа приглушённая метка
        /// (стрелка подменю, дата). ticked — отмечена галочкой (текущая тема).</summary>
        RectTransform AddPopupAction(Transform parent, string label, System.Action onClick, string meta = null,
                                     bool ticked = false)
        {
            var rt = SoftUi.Node("Action_" + label, parent);
            var img = SoftUi.Plate(rt.gameObject, ThemeRole.Panel2, SoftMetrics.SegmentRadius);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => onClick?.Invoke());
            // Отмеченная строка (текущая тема) — тёмная, как выбранная строка d13.
            var hover = rt.gameObject.AddComponent<SoftHover>();
            if (ticked) hover.Init(btn, img, ThemeRole.Selected, null);
            else
            {
                hover.Init(btn, img, ThemeRole.Panel2, ThemeRole.Panel2);
                hover.SetNormalAlpha(0f);
            }
            SoftUi.LayoutOf(rt.gameObject).preferredHeight = PopupRowHeight;

            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(10, 10, 0, 0);
            h.spacing = 8f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = true;

            var tickBox = SoftUi.Tick(rt, ticked ? ThemeRole.OnSelected : ThemeRole.Accent, 1f);
            var tle = tickBox.GetComponent<LayoutElement>();
            tle.minWidth = tle.preferredWidth = 14f;
            if (!ticked) tickBox.GetComponentsInChildren<Image>().ToList().ForEach(i => i.enabled = false);

            var text = SoftUi.Label(rt, label, SoftMetrics.BodySize, ticked ? ThemeRole.OnSelected : ThemeRole.Txt);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            SoftUi.LayoutOf(text.gameObject).flexibleWidth = 1f;
            if (!string.IsNullOrEmpty(meta))
                SoftUi.Label(rt, meta, SoftMetrics.SmallSize, ThemeRole.Mut, anchor: TextAnchor.MiddleRight);
            return rt;
        }

        void PopupSeparator(Transform parent)
        {
            var rt = SoftUi.Node("Separator", parent);
            SoftUi.LayoutOf(rt.gameObject).preferredHeight = 9f;
            var line = SoftUi.Node("Line", rt);
            line.anchorMin = new Vector2(0f, 0.5f); line.anchorMax = new Vector2(1f, 0.5f);
            line.offsetMin = new Vector2(8f, -0.5f); line.offsetMax = new Vector2(-8f, 0.5f);
            var img = line.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            ThemeService.Tag(img, ThemeRole.Border);
        }

        void PopupCaption(Transform parent, string text)
        {
            var rt = SoftUi.Node("Caption", parent);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(10, 10, 4, 4);
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = true; h.childForceExpandHeight = false;
            SoftUi.Label(rt, text, SoftMetrics.SmallSize, ThemeRole.Mut);
        }


        [ContextMenu("Self-Test: Recent Projects List")]
        public void SelfTestRecentProjectsList()
        {
            string prefsBackup = PlayerPrefs.GetString("Project.RecentPaths", "");
            PlayerPrefs.SetString("Project.RecentPaths", ""); // start from empty, not whatever the real recent list currently holds

            RecentProjectsList.Push("a.dndproj");
            RecentProjectsList.Push("b.dndproj");
            RecentProjectsList.Push("c.dndproj");
            RecentProjectsList.Push("a.dndproj"); // re-push moves it back to front, no duplicate

            var list = RecentProjectsList.Get();
            bool dedupOk = list.Count == 3
                && list[0] == "a.dndproj"
                && list[1] == "c.dndproj"
                && list[2] == "b.dndproj";

            RecentProjectsList.Push("d.dndproj");
            RecentProjectsList.Push("e.dndproj");
            RecentProjectsList.Push("f.dndproj"); // 6th distinct entry — list should cap at 5, dropping the oldest ("b.dndproj")

            var cappedList = RecentProjectsList.Get();
            bool capOk = cappedList.Count == 5
                && cappedList[0] == "f.dndproj"
                && !cappedList.Contains("b.dndproj");

            PlayerPrefs.SetString("Project.RecentPaths", prefsBackup); // restore whatever was there before the test

            bool ok = dedupOk && capOk;
            Debug.Log(ok
                ? "Self-Test Recent Projects List: PASS"
                : $"Self-Test Recent Projects List: FAIL (dedupOk={dedupOk}, list=[{string.Join(", ", list)}], capOk={capOk}, cappedList=[{string.Join(", ", cappedList)}])");
        }
    }
}
