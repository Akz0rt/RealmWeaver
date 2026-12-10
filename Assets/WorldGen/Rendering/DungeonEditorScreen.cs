using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Generation;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>The interior editor (SurfaceKind.Settlement/BuildingInterior/Dungeon — three workspace
    /// SURFACES over this ONE object since Task 10c, hosted inside a pane by ScreenSurfaceHosts; it was a
    /// mutually-exclusive full-screen AppScreen until then), opened from the POI
    /// editor). Hosts the draggable room-graph canvas (DungeonViewController + DungeonFlatRenderer) in
    /// MapArea, with a toolbar (+ Комната / Связать / Удалить) below the top strip; the room inspector +
    /// validation panel (DungeonInspectorPanel, Task 5) is hosted in Sidebar. Built imperatively at Awake,
    /// own-canvas pattern (mirrors PoiEditorScreen).</summary>
    public class DungeonEditorScreen : MonoBehaviour
    {
        public System.Action OnCloseRequested;      // wired to MapScreenController.CloseDungeonEditor
        public System.Action<int> OnOpenBattleGridRequested;   // relayed from DungeonInspectorPanel; room id
        public System.Action<int> OnOpenBuildingRequested;     // relayed from a settlement double-click + the
                                                                 // inspector's «Карта здания» button; room id

        // Ц2 Task 6 (building-interior integrity): this screen has no DungeonManager reference (see
        // OnOpenBuildingRequested's doc for the same constraint), so the existence-check + cleanup for a
        // settlement building's own interior is routed through MapScreenController via these callbacks,
        // set in MapScreenController.Start() exactly like OnOpenBattleGridRequested/OnOpenBuildingRequested
        // above. All four are settlement-only in practice (MapScreenController's implementations return the
        // no-op default when editingDungeon isn't a settlement) — RequestDeleteSelected/RegenerateSettlement
        // still guard on current.Kind themselves so a null callback (an unwired screen, e.g. a future test)
        // degrades to "no interior, nothing to clean" rather than throwing.
        public System.Func<int, bool> SettlementBuildingHasInterior;   // roomId -> does it own an interior?
        public System.Action<int> RemoveBuildingInterior;              // roomId -> remove ONLY its interior
        public System.Func<bool> SettlementHasBuildingInteriors;       // does the OPEN town own any building interior?
        // Removes EVERY building interior of the open town and returns the fresh has-interior mark (always
        // empty right after, but recomputed through the same RoomsWithInteriorFor path Bind uses, rather
        // than this screen assuming that shape itself) — folds cleanup + DungeonFlatRenderer.RoomsWithInterior
        // refresh into one callback so DoRegenerateSettlement can apply it before SetLevel(0) rebuilds.
        public System.Func<HashSet<int>> RemoveAllBuildingInteriors;

        InteriorData current;
        // Set only when Bind is called for a building interior opened FROM an active settlement building
        // (MapScreenController.OpenBuildingInterior) — never for a plain top-level interior (dungeon,
        // stand-alone building, settlement town), where it stays null and the strip keeps its unchanged
        // profile-term title + «← Назад» label. Non-null is always non-empty (the caller falls back to
        // "Здание N" when the town room has no Title), so string.IsNullOrEmpty alone gates both.
        string headerOverride;
        public int CurrentLevelIndex { get; private set; }
        public InteriorFloor CurrentLevel =>
            current != null && CurrentLevelIndex >= 0 && CurrentLevelIndex < current.Floors.Count
                ? current.Floors[CurrentLevelIndex] : null;

        public RectTransform MapArea { get; private set; }     // graph canvas host (Task 4)
        public RectTransform Sidebar { get; private set; }     // inspector host (Task 5)
        Transform levelTabsRow;
        Text titleLabel;
        Text backLabel;   // "← Назад", or "← Город" while headerOverride is set (Ц2 building-from-town)

        DungeonViewController viewController;
        DungeonFlatRenderer flatRenderer;
        SettlementVolumeRenderer volumeRenderer;   // Task 8: the 2.5D town view; picked by Kind, not by a toggle
        DungeonInspectorPanel inspectorPanel;
        Image linkToggleImg;
        Text linkToggleLabel;
        int selectedRoomId;   // mirrors DungeonViewController.SelectedRoomId; drives inspectorPanel.ShowRoom

        // Toolbar swaps per floor: free-edit (dungeon / building floor 0) vs generate-only (building upper
        // floors — a room-count stepper + «Перегенерировать» + a failure message). Rebuilt on every SetLevel.
        Transform toolbarBar;
        Text upperCountLabel;
        Text regenMsgLabel;
        // «+ Здание» in its click-to-place form (Task 8b) — settlements only, so all three stay null on a
        // dungeon / building toolbar and every handler that touches them no-ops there. Re-captured on every
        // RefreshToolbar (which destroys and rebuilds the row), and nulled first so a stale reference to a
        // destroyed button can never be painted.
        Image addBuildingBtnImg;
        Text addBuildingBtnLabel;
        Text placementHintLabel;
        string addBuildingBtnBaseLabel = "";   // «+ Здание» — the profile term, restored when the mode disarms
        // «Кисть: здание» / «Кисть: дорога» / «Ластик» (the brush arc) — settlements only, same
        // re-capture-on-every-RefreshToolbar convention as the three fields above. One Image+Text pair per
        // brush (Task 5): RefreshBrushButton needs to flip the ARMED one's label and restore the other two,
        // which needs a handle on all three, not just the one that existed before Road/Erase shipped.
        Image brushBuildingBtnImg;
        Text brushBuildingBtnLabel;
        Image brushRoadBtnImg;
        Text brushRoadBtnLabel;
        Image brushEraseBtnImg;
        Text brushEraseBtnLabel;
        int upperRoomCount = DefaultRooms;   // desired room count for the generate-only «Перегенерировать»
        int currentUpperCap = DefaultRooms;  // probed packable max for the current upper floor (set in RefreshToolbar)
        int regenCounter = 0;   // DoRegenerateSettlement: bumped every press so a repeated press on the SAME
                                 // POI still yields a different seed than last time (see baseHash*101+regenCounter)

        Font font;
        bool built;

        const float StripHeight = 44f;
        const float ToolbarHeight = 36f;
        // Public so MapScreenController.OpenBuildingInterior can reuse the EXACT same generation config a
        // fresh building shell gets from Bind's Floors.Count==0 path (BuildingGenerator.Generate call
        // below), just with a deterministic InteriorOps.BuildingSeed instead of FreshSeed().
        public const int DefaultBuildingFloors = 2;
        public const int DefaultRooms = 6;
        const int MaxUpperRooms = 20;    // hard ceiling for the generate-only stepper (below the area cap when it's tighter)
        const int RegenAttempts = 24;    // seeds tried per «Перегенерировать»: with the conservative area cap, one press reliably packs

        void Awake() { if (isActiveAndEnabled) EnsureBuilt(); }

        void EnsureBuilt()
        {
            if (built) return;
            if (transform.childCount > 0) { built = true; return; }   // hot-reload guard
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildUI();
            built = true;
        }

        /// <summary>Bind a dungeon; ensure it has at least one level; show level 0. <paramref
        /// name="headerOverride"/> is set only for a building interior opened from an active settlement
        /// building (MapScreenController.OpenBuildingInterior passes the town room's Title, or a
        /// "Здание N" fallback) — it replaces the strip's profile-term title AND switches the back button
        /// to «← Город» for as long as this interior stays bound. Omitted (null) for every other Bind call
        /// site (a top-level dungeon/building/settlement, or the "back to town" rebind), which keeps the
        /// pre-Ц2 title + «← Назад» behaviour unchanged.
        ///
        /// <paramref name="roomsWithInterior"/> (Ц2, Task 5): the settlement building room ids that already
        /// have their own interior on file — MapScreenController computes it (InteriorOps.RoomsWithInterior
        /// over dungeonManager.GetAll()) on every settlement bind AND on the «← Город» rebind (the set may
        /// have grown while a building was open), so it is always fresh here, never a field left stale from
        /// a previous bind. Null for every non-settlement Bind call, same "omitted = old behaviour" shape as
        /// headerOverride — forwarded straight to the renderer (not threaded through RebuildView's fixed
        /// signature; see DungeonFlatRenderer.RoomsWithInterior's own doc) BEFORE SetLevel(0) below fires
        /// the first rebuild, so that first rebuild already sees it.</summary>
        public void Bind(InteriorData dungeon, string headerOverride = null, HashSet<int> roomsWithInterior = null)
        {
            EnsureBuilt();
            current = dungeon;
            this.headerOverride = headerOverride;
            SetRoomsWithInterior(roomsWithInterior);
            if (current.Floors.Count == 0)
            {
                if (current.Kind == InteriorKind.Building)
                    current.Floors.AddRange(BuildingGenerator.Generate(FreshSeed(), current.OwnerPoiId, DefaultRooms, DefaultBuildingFloors).Floors);
                else
                    current.Floors.Add(DungeonGraphGenerator.Generate(FreshSeed(), DefaultRooms));
            }
            SetLevel(0);
        }

        /// <summary>Publish the has-interior mark (Ц2) to EVERY renderer this screen owns, not just the active
        /// one. Both DungeonFlatRenderer and SettlementVolumeRenderer declare the property with the identical
        /// name and shape on purpose (see the volumetric renderer's own doc), but it is NOT on IDungeonRenderer
        /// and there is no shared assignment path — so this single funnel exists instead of repeating the
        /// null-coalesce at each call site. Assigning to BOTH rather than to the current one matters because
        /// the two call sites run at different moments in the swap: Bind sets this BEFORE SetLevel(0) fires the
        /// first rebuild, and at that instant the Kind-gate may not have swapped the renderer yet. The two
        /// renderers deliberately SHARE the one set instance — both only ever read it.</summary>
        void SetRoomsWithInterior(HashSet<int> rooms)
        {
            var set = rooms ?? new HashSet<int>();
            if (flatRenderer != null) flatRenderer.RoomsWithInterior = set;
            if (volumeRenderer != null) volumeRenderer.RoomsWithInterior = set;
        }

        public void SetLevel(int index)
        {
            if (current == null || current.Floors.Count == 0) return;
            CurrentLevelIndex = Mathf.Clamp(index, 0, current.Floors.Count - 1);
            // DungeonViewController.Bind resets ITS OWN SelectedRoomId to 0 on a level switch (different
            // bound InteriorFloor) but doesn't fire OnRoomSelected to say so — reset our mirror here too,
            // otherwise a stale id could coincidentally match an unrelated room on the new level and the
            // inspector would show the wrong room while the canvas shows no selection.
            selectedRoomId = 0;
            // The top-strip title is per-INTERIOR, not hard-coded: a building interior used to be labelled
            // «Подземелье» on screen. Set here (not in BuildTopStrip) because the strip is built at Awake,
            // long before Bind gives us an interior to read the profile from. A building-from-town
            // (headerOverride set by Bind) shows the town room's own name instead of the generic profile
            // term; both it and the back-button label are re-applied on every SetLevel (not just Bind) so
            // they survive a floor-tab switch within the SAME building.
            if (titleLabel != null)
                titleLabel.text = !string.IsNullOrEmpty(headerOverride) ? headerOverride : Profiles.ForRoom(current).TermInterior;
            if (backLabel != null)
                backLabel.text = !string.IsNullOrEmpty(headerOverride) ? "← Город" : "← Назад";
            RebuildLevelTabs();
            RefreshToolbar();   // free-edit vs generate-only, per the floor we just switched to
            RefreshBody();
            RevalidateAndRefresh();
        }

        public void AddLevel()
        {
            if (current == null) return;
            if (current.Kind == InteriorKind.Building)
            {
                // A new building floor is GENERATED around the shared stairwell column (spec 2026-07-19): a
                // Лестница of the column's footprint at the column (x,y) + rooms packed within floor 0's outline.
                // The column comes from floor 0 (user-placed; auto-designated if missing). The new floor's
                // Лестница is joined to the PREVIOUS top floor's Лестница by a Stairs portal up the column.
                var column = BuildingGenerator.EnsureFloorZeroColumn(current);
                if (column == null)
                {
                    // Floor 0 is empty or holds ONLY the entrance, so there is no room to designate as the
                    // stairwell column and nothing to build the new floor around. This used to return in
                    // silence, so «+ Этаж» simply did nothing and the DM had no way to know why.
                    WorldGen.Notes.Rendering.ConfirmDialog.ShowInfo(font, "Нельзя добавить этаж",
                        "На 1-м этаже нет комнаты под лестницу. Добавьте комнату на 1-й этаж и повторите.");
                    return;
                }
                var floor0 = current.Floors[0];
                int T = DungeonLayout.TilesPerAxis;
                var floor = BuildingGenerator.GenerateFloorAroundColumn(
                    new System.Random(FreshSeed()), DefaultRooms,
                    column.X * T, column.Y * T, column.SizeW, column.SizeH, floor0, out _);

                current.Floors.Add(floor);
                // Wire the vertical chain through the ONE method that owns it, exactly as a floor REMOVAL
                // does. This used to hand-add a single portal to the floor below, which had two ways to go
                // wrong: (a) when that floor had no Лестница it fell back to `lower.Rooms[0]`, stamping a
                // Stairs portal onto a NON-Лестница room that RewireStairChain could then never strip (it
                // only strips from the floor's Лестница), so the bogus portal survived every later repair;
                // and (b) an already-broken chain further down stayed broken. RewireStairChain rebuilds the
                // whole chain from the current floors, so both cases self-heal.
                BuildingGenerator.RewireStairChain(current);
            }
            else
                current.Floors.Add(DungeonGraphGenerator.Generate(FreshSeed(), DefaultRooms));
            SetLevel(current.Floors.Count - 1);
        }

        // A building can lose ANY floor except floor 0 (which defines the footprint and hosts the shared
        // stairwell column — never removable). Removing any OTHER floor used to sever the column (the floor
        // below loses its up-portal, since a Stairs portal targeting the removed floor is dropped), but
        // RemoveCurrentLevel now re-wires the whole chain from the surviving floors right after the removal
        // (BuildingGenerator.RewireStairChain), so the shaft never stays broken. Returns -1 — a value no
        // Floors index can be — as a defensive guard so a Building can never remove floor 0 even from an
        // unexpected call path; RebuildLevelTabs' canRemove already keeps the button off floor 0 in the normal
        // flow. Dungeons remove the currently-selected floor, unrestricted, as before.
        int FloorToRemove()
        {
            if (current != null && BuildingGenerator.IsFloorZeroLocked(current.Kind, CurrentLevelIndex)) return -1;
            return CurrentLevelIndex;
        }

        public void RemoveCurrentLevel()
        {
            if (current == null || current.Floors.Count <= 1) return;
            int idx = FloorToRemove();
            if (idx < 0) return;   // guarded: a Building's floor 0 is never removable
            DungeonOps.RemoveLevel(current, idx);
            // Re-wire the vertical Stairs chain from the surviving floors — removing a MIDDLE floor drops the
            // floor below's up-portal (RemoveLevel strips any Stairs portal that targeted the removed index),
            // so without this the shaft above the removal point would be stranded. A no-op when the removal
            // didn't touch the chain (e.g. the previously-supported top-floor case) or on a Dungeon.
            if (current.Kind == InteriorKind.Building) BuildingGenerator.RewireStairChain(current);
            SetLevel(Mathf.Min(CurrentLevelIndex, current.Floors.Count - 1));
        }

        /// <summary>Secret passages ON OTHER FLOORS that point AT floor <paramref name="floorIndex"/> — they
        /// do not live on that floor, so <see cref="DungeonOps.HasAuthoredContent"/> cannot see them, yet destroying or
        /// regenerating the floor takes them with it (their target room ceases to exist). Counted so the
        /// confirm dialog can name the loss instead of letting it happen off-screen.</summary>
        static int CountInboundSecrets(InteriorData d, int floorIndex)
        {
            int n = 0;
            if (d == null) return 0;
            for (int i = 0; i < d.Floors.Count; i++)
            {
                if (i == floorIndex) continue;
                foreach (var r in d.Floors[i].Rooms)
                    foreach (var p in r.Portals)
                        if (p.Kind == PortalKind.SecretDoor && p.TargetFloorIndex == floorIndex) n++;
            }
            return n;
        }

        /// <summary>«× Этаж» handler: if the level has authored content, confirm before discarding
        /// it (deleting a floor loses all its rooms/corridors/notes — irreversible once the project is
        /// saved); otherwise remove directly. ConfirmDialog.Show's «Удалить» is the correct label here.</summary>
        void RequestRemoveCurrentLevel()
        {
            if (current == null || current.Floors.Count <= 1) return;
            int idx = FloorToRemove();
            if (idx < 0) return;   // guarded: a Building's floor 0 is never removable
            var lvl = current.Floors[idx];   // the floor that will actually be removed — the SELECTED one
            int inbound = CountInboundSecrets(current, idx);
            if (DungeonOps.HasAuthoredContent(lvl) || inbound > 0)
            {
                string body = "Все комнаты, связи и заметки этого этажа будут потеряны.";
                if (inbound > 0) body += $"\nСекретные ходы с других этажей, ведущие сюда ({inbound}), будут удалены.";
                int maps = BattleGridGenerator.CountGrids(lvl);
                string mapWarning = maps > 0 ? $" Будет потеряно боевых карт: {maps}." : "";
                WorldGen.Notes.Rendering.ConfirmDialog.Show(font, "Удалить этаж?", body + mapWarning, "Удалить этаж",
                    ok => { if (ok) RemoveCurrentLevel(); });
            }
            else
                RemoveCurrentLevel();
        }

        // Body refresh — (re)binds the graph canvas and inspector to the current level. Called from
        // Bind/SetLevel (a real level switch); structural mutations after that go through the lighter
        // RevalidateAndRefresh instead (same level object, just its contents changed).
        void RefreshBody()
        {
            if (current == null) return;
            if (viewController != null) viewController.Bind(current, CurrentLevelIndex, font);
            if (inspectorPanel != null) inspectorPanel.Bind(current, () => CurrentLevelIndex, font);
        }

        // Re-runs validation and re-renders the graph + inspector in place (no rebind — the bound
        // InteriorFloor object is unchanged, only its Rooms/Links/Portals contents mutated via
        // DungeonOps). Wired as DungeonViewController.OnGraphMutated (fires on add/delete/link AND card
        // drag-end) and DungeonInspectorPanel.OnChanged (fires on any inspector edit, including the size
        // steppers), and called once at the end of SetLevel so a level switch also gets a fresh
        // validation pass. This is the SINGLE path that runs the cascade: viewController.BeginCascade()
        // owns the DungeonLayout.Separate call AND the (animated-or-skipped) redraw — it mutates Room.X/Y
        // and fires no callbacks of its own, so calling it here cannot loop back into RevalidateAndRefresh,
        // and both drag-release and a size-stepper edit converge on the same settle-then-redraw sequence.
        // Nothing else may call DungeonLayout.Separate directly — that would double-separate.
        void RevalidateAndRefresh()
        {
            // The vertical-shaft auto-realign USED TO RUN HERE, and that was the bug: BeginCascade's building
            // branch calls CompactLayout.NudgeRoomOffOverlaps on the room the DM just dropped, which on floor 0
            // can be the stairwell column itself — so a realign at this point synced the upper floors to the
            // DROPPED position and the nudge then slid the column out from under them by up to a neighbour's
            // half-width (~1-3 tiles, 10-30x DungeonValidator's ShaftTol). Nothing re-ran it, so the invariant
            // was violated at rest with no error shown (it self-healed only on the next SetLevel).
            // It now lives INSIDE BuildingGenerator.SettleDraggedRoom, after the nudge, which is both the only
            // correct order and the only place a headless test can pin that order (see
            // BuildingGeneratorSelfTests.SelfTestDragSettleOrdering). Every caller of this method reaches it:
            // BeginCascade below runs on every path, so the realign is not lost, only moved later.
            if (viewController != null) viewController.BeginCascade();
            if (inspectorPanel != null)
            {
                // This pass would otherwise run MID-FLIGHT. BeginCascade above has, by design, rolled the
                // VIEWED floor back to its pre-settle start so Update() can animate it — while the shaft
                // realign inside the settle has ALREADY moved the upper floors (which are not in the viewed
                // floor's snapshot and so are never rolled back) to their settled positions. For a BUILDING
                // whose stairwell column just moved, validating in that window compares floor 0's DROP
                // position against the upper floors' SETTLED one and reports «лестница не совпадает со
                // столбом» — an error that is purely an artefact of the animation, and one that advises the
                // DM to regenerate, which would destroy the upper floor's authored content.
                //
                // So for a building mid-cascade we hold the PREVIOUS validation on screen (stale for the
                // ~0.2 s the animation runs, never wrong) and let OnCascadeSettled → RevalidateOnly publish
                // the real result the moment the rooms land. Narrowed to Building on purpose: the shaft rule
                // is the validator's ONLY position-dependent rule, so for a DUNGEON this pass is unaffected
                // by the rollback and keeps its exact shipped timing — nothing about the dungeon path
                // changes (its extra settle pass is idempotent).
                bool midBuildingCascade = current != null && current.Kind == InteriorKind.Building
                                          && viewController != null && viewController.Cascading;
                if (!midBuildingCascade) inspectorPanel.ShowValidation(DungeonValidator.Validate(current));
                inspectorPanel.ShowRoom(selectedRoomId);
            }
        }

        /// <summary>Validation ONLY — no cascade, no rebind, no redraw. Wired as
        /// DungeonViewController.OnCascadeSettled, which fires when the room positions have reached their
        /// final resting values (end of the animation, or immediately when there was nothing to animate).
        ///
        /// This is deliberately NOT RevalidateAndRefresh: that method's first act is BeginCascade, which is
        /// what raised this callback, so wiring it here would re-enter the cascade from its own completion
        /// and loop. It is also deliberately not a redraw — Update() has just done a Clean reposition, and
        /// the graph is already showing the settled state.</summary>
        void RevalidateOnly()
        {
            if (inspectorPanel != null) inspectorPanel.ShowValidation(DungeonValidator.Validate(current));
        }

        int FreshSeed() => Random.Range(int.MinValue, int.MaxValue);

        void BuildUI()
        {
            var canvasGO = new GameObject("DungeonEditorCanvas");
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // 101 (not 100) so this full-screen editor draws ABOVE the persistent ProjectMenuBar
            // (sortingOrder 100). At an equal order the tie-break is hierarchy-dependent and the menu
            // bar was winning, occluding this screen's own top strip (← Назад / title / level tabs).
            // Dialogs/dropdowns live at 30000+, so ConfirmDialog still renders above this.
            canvas.sortingOrder = 101;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();

            var root = new GameObject("Root");
            root.transform.SetParent(canvasGO.transform, false);
            var rootImg = root.AddComponent<Image>();
            ThemeService.Tag(rootImg, ThemeRole.Bg);
            Stretch(root.GetComponent<RectTransform>());

            BuildTopStrip(root.transform);
            BuildToolbar(root.transform);
            BuildBody(root.transform);
        }

        void BuildTopStrip(Transform parent)
        {
            var strip = new GameObject("TopStrip", typeof(RectTransform));
            strip.transform.SetParent(parent, false);
            var sr = strip.GetComponent<RectTransform>();
            sr.anchorMin = new Vector2(0f, 1f); sr.anchorMax = new Vector2(1f, 1f);
            sr.pivot = new Vector2(0.5f, 1f); sr.sizeDelta = new Vector2(0f, StripHeight); sr.anchoredPosition = Vector2.zero;
            var stripBg = strip.AddComponent<Image>();
            ThemeService.Tag(stripBg, ThemeRole.Panel);
            AddBottomLine(strip.transform);

            var backGO = new GameObject("Back");
            backGO.transform.SetParent(strip.transform, false);
            var backImg = backGO.AddComponent<Image>();
            ThemeService.Tag(backImg, ThemeRole.Panel, 0f);   // тихая кнопка (e21)
            var backBtn = backGO.AddComponent<Button>();
            backBtn.targetGraphic = backImg;
            backBtn.onClick.AddListener(() => OnCloseRequested?.Invoke());
            var backRect = backGO.GetComponent<RectTransform>();
            backRect.anchorMin = new Vector2(0f, 0.5f); backRect.anchorMax = new Vector2(0f, 0.5f);
            backRect.pivot = new Vector2(0f, 0.5f); backRect.sizeDelta = new Vector2(110f, 28f); backRect.anchoredPosition = new Vector2(12f, 0f);
            backLabel = MakeText(backGO.transform, "← Назад", SoftMetrics.BodySize, ThemeRole.Txt, FontStyle.Bold, TextAnchor.MiddleLeft);
            Stretch(backLabel.rectTransform); backLabel.raycastTarget = false;

            // Placeholder text only — SetLevel replaces it with the bound interior's profile term.
            titleLabel = MakeText(strip.transform, "", 18, ThemeRole.Txt, FontStyle.Bold, TextAnchor.MiddleLeft);
            var tr = titleLabel.rectTransform;
            tr.anchorMin = new Vector2(0f, 0.5f); tr.anchorMax = new Vector2(0f, 0.5f);
            tr.pivot = new Vector2(0f, 0.5f); tr.anchoredPosition = new Vector2(134f, 0f); tr.sizeDelta = new Vector2(200f, 28f);

            var tabsGO = new GameObject("LevelTabs", typeof(RectTransform));
            tabsGO.transform.SetParent(strip.transform, false);
            var hlg = tabsGO.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4f; hlg.childControlWidth = true; hlg.childForceExpandWidth = false;
            hlg.childControlHeight = true; hlg.childForceExpandHeight = true; hlg.childAlignment = TextAnchor.MiddleLeft;
            var tabsRect = tabsGO.GetComponent<RectTransform>();
            tabsRect.anchorMin = new Vector2(0f, 0.5f); tabsRect.anchorMax = new Vector2(0f, 0.5f);
            tabsRect.pivot = new Vector2(0f, 0.5f); tabsRect.anchoredPosition = new Vector2(344f, 0f); tabsRect.sizeDelta = new Vector2(300f, 28f);
            levelTabsRow = tabsGO.transform;
        }

        /// <summary>Toolbar row below the top strip: add/link/delete controls for the graph canvas.
        /// «Связать» toggles DungeonViewController.LinkMode and highlights (AccentSoft) while active.</summary>
        void BuildToolbar(Transform parent)
        {
            var bar = new GameObject("Toolbar", typeof(RectTransform));
            bar.transform.SetParent(parent, false);
            var br = bar.GetComponent<RectTransform>();
            br.anchorMin = new Vector2(0f, 1f); br.anchorMax = new Vector2(1f, 1f);
            br.pivot = new Vector2(0.5f, 1f); br.sizeDelta = new Vector2(0f, ToolbarHeight);
            br.anchoredPosition = new Vector2(0f, -StripHeight);
            var bg = bar.AddComponent<Image>();
            ThemeService.Tag(bg, ThemeRole.Panel);
            // линия под полосой — у РОДИТЕЛЯ: RefreshToolbar сносит всех детей полосы
            var tbLine = new GameObject("ToolbarLine", typeof(RectTransform), typeof(Image));
            tbLine.transform.SetParent(parent, false);
            var tlr = (RectTransform)tbLine.transform;
            tlr.anchorMin = new Vector2(0f, 1f); tlr.anchorMax = new Vector2(1f, 1f); tlr.pivot = new Vector2(0.5f, 1f);
            tlr.sizeDelta = new Vector2(0f, 1f); tlr.anchoredPosition = new Vector2(0f, -(StripHeight + ToolbarHeight - 1f));
            tbLine.GetComponent<Image>().raycastTarget = false;
            ThemeService.Tag(tbLine.GetComponent<Image>(), ThemeRole.Border);

            var hlg = bar.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f; hlg.padding = new RectOffset(16, 16, 3, 4);
            hlg.childControlWidth = true; hlg.childForceExpandWidth = false;   // honour each item's preferredWidth
            hlg.childControlHeight = true; hlg.childForceExpandHeight = true;
            hlg.childAlignment = TextAnchor.MiddleLeft;

            toolbarBar = bar.transform;
            RefreshToolbar();   // fills in the buttons for the current floor (free-edit by default until Bind)
        }

        /// <summary>(Re)build the toolbar for the CURRENT floor. Dungeons and a building's ground floor get the
        /// free-edit controls (+ Комната / Связать / Удалить). A building's UPPER floor is GENERATE-ONLY (spec
        /// stairwell stage B): a room-count stepper + «Перегенерировать» + a failure message — no free editing.
        /// Called on every SetLevel (and once at build time). BuildToolbar can run before Bind sets `current`,
        /// so fall back to the dungeon profile (same profile a dungeon would resolve to).</summary>
        void RefreshToolbar()
        {
            if (toolbarBar == null) return;
            for (int i = toolbarBar.childCount - 1; i >= 0; i--) Destroy(toolbarBar.GetChild(i).gameObject);
            linkToggleImg = null; upperCountLabel = null; regenMsgLabel = null;
            addBuildingBtnImg = null; addBuildingBtnLabel = null; placementHintLabel = null;
            brushBuildingBtnImg = null; brushBuildingBtnLabel = null;
            brushRoadBtnImg = null; brushRoadBtnLabel = null;
            brushEraseBtnImg = null; brushEraseBtnLabel = null;
            viewController?.SetLinkMode(false);   // link mode is per-floor — a floor switch exits it
            // Placement mode is per-binding for the same reason, and disarming here is what makes the freshly
            // built button below correct BY CONSTRUCTION: it is created in its unarmed look, and the mode it
            // reflects has just been turned off. Deliberately AFTER the three fields are nulled — the disarm
            // raises OnPlacementArmedChanged → RefreshPlacementButton, which must find nothing to repaint
            // rather than reach into buttons that are already destroyed.
            viewController?.DisarmPlacement();

            bool generateOnly = current != null && current.Kind == InteriorKind.Building && CurrentLevelIndex > 0;
            if (generateOnly)
            {
                // Probe once per floor switch; +/- clamps against this cached value. With NO column on floor 0
                // there is no contour to size against and NOTHING can be generated (RegenerateUpperFloor bails
                // on the same condition), so we must not invent a number: the cap used to fall back to
                // MaxUpperRooms and the toolbar read «Комнаты: N из 20» with a stepper that walked to 20, while
                // every «Перегенерировать» bounced. Floor 0 is free-edit and its «Удалить» can remove the
                // Лестница, so this is a state the DM can reach at will. Show a dash, drop the stepper
                // entirely, and put the fix in the message line.
                bool hasColumn = TryGetColumnAndCap(out _, out int cap);
                currentUpperCap = hasColumn ? cap : 1;
                AddToolbarLabel(toolbarBar, "Комнаты:", 76f);
                if (hasColumn)
                {
                    upperRoomCount = Mathf.Clamp(CurrentLevel != null ? CurrentLevel.Rooms.Count : DefaultRooms, 1, cap);
                    AddToolbarButton(toolbarBar, "−", 32f, ThemeRole.Panel2, () => AdjustUpperRoomCount(-1));
                    upperCountLabel = AddToolbarLabel(toolbarBar, upperRoomCount.ToString(), 30f);
                    AddToolbarButton(toolbarBar, "+", 32f, ThemeRole.Panel2, () => AdjustUpperRoomCount(+1));
                    AddToolbarLabel(toolbarBar, $"из {cap}", 52f);   // the contour's deterministic packable capacity
                }
                else
                {
                    upperCountLabel = AddToolbarLabel(toolbarBar, "—", 30f);
                }
                AddToolbarButton(toolbarBar, "Перегенерировать", 185f, ThemeRole.Accent, RegenerateUpperFloor);
                // The layout is generate-only, but the DM may still author TRANSITIONS between rooms: «Связать»
                // adds a corridor (click two rooms); removal is in the inspector. Links don't move rooms, so the
                // generated layout is undisturbed. Drag stays locked (OnBeginDrag early-returns on upper floors).
                linkToggleImg = AddToolbarButton(toolbarBar, "Связать", 90f, ThemeRole.Panel2, ToggleLinkMode, out linkToggleLabel);
                regenMsgLabel = AddToolbarLabel(toolbarBar, "", 300f);
                ThemeService.Tag(regenMsgLabel, ThemeRole.Danger);
                if (!hasColumn) ShowRegenMsg("Добавьте лестницу на 1-м этаже");
            }
            else
            {
                var profile = current != null ? Profiles.ForRoom(current) : Profiles.For(InteriorKind.Dungeon);
                bool settlement = current != null && current.Kind == InteriorKind.Settlement;
                addBuildingBtnBaseLabel = "+ " + profile.TermRoom;
                if (settlement)
                {
                    // Task 8b: for a TOWN this button no longer creates anything on press — it ARMS
                    // click-to-place, exactly like «+ Добавить точку» on the world map (PoiToolPanel /
                    // PoiManager.TogglePlacement), down to the «Отмена (Esc)» label it takes while armed. The
                    // building is then created on the tile the DM clicks. Dungeons and building interiors keep
                    // the immediate AddRoomAtCenter below, unchanged.
                    addBuildingBtnImg = AddToolbarButton(toolbarBar, addBuildingBtnBaseLabel, 110f, ThemeRole.Panel2,
                                                         () => viewController?.TogglePlacement(), out addBuildingBtnLabel);
                    // Task 3 (settlement brushes): a drag-to-paint sibling of click-to-place «+ Здание». Captured
                    // via the out-overload, not the plain one, because RefreshBrushButton needs the same
                    // Image+Text handles RefreshPlacementButton uses for «+ Здание»'s own armed/unarmed repaint.
                    brushBuildingBtnImg = AddToolbarButton(toolbarBar, "Кисть: здание", 130f, ThemeRole.Panel2,
                                                            () => viewController?.ToggleBrush(DungeonViewController.SettlementBrush.Building),
                                                            out brushBuildingBtnLabel);
                    // Task 5: the Road and Erase brushes' own toolbar toggles, siblings of the Building one
                    // just above — same ToggleBrush entry point, same out-overload so RefreshBrushButton can
                    // repaint each one's armed/unarmed state independently.
                    brushRoadBtnImg = AddToolbarButton(toolbarBar, "Кисть: дорога", 130f, ThemeRole.Panel2,
                                                        () => viewController?.ToggleBrush(DungeonViewController.SettlementBrush.Road),
                                                        out brushRoadBtnLabel);
                    brushEraseBtnImg = AddToolbarButton(toolbarBar, "Ластик", 100f, ThemeRole.Panel2,
                                                         () => viewController?.ToggleBrush(DungeonViewController.SettlementBrush.Erase),
                                                         out brushEraseBtnLabel);
                }
                else
                    AddToolbarButton(toolbarBar, addBuildingBtnBaseLabel, 110f, ThemeRole.Panel2, () => viewController?.AddRoomAtCenter());
                // «Связать» is NOT offered for a TOWN (Task 5). A corridor between two rooms is a real, drawn
                // thing in a dungeon or a building interior; a town's connectivity is its street cells, and
                // houses do not link — the DM's own ruling. The controller refuses to arm the mode for a
                // settlement anyway (DungeonViewController.SupportsLinking), so this is the affordance half of
                // one decision, not a second opinion. linkToggleImg stays null on that branch and ToggleLinkMode
                // (its only reader) already null-checks it.
                if (!settlement)
                    linkToggleImg = AddToolbarButton(toolbarBar, "Связать", 90f, ThemeRole.Panel2, ToggleLinkMode, out linkToggleLabel);
                AddToolbarButton(toolbarBar, "Удалить", 90f, ThemeRole.Panel2, RequestDeleteSelected);
                // Settlement-only regenerate (spec §7): re-roll the WHOLE town from a new seed. A settlement
                // has no per-floor «Перегенерировать» (it is always free-edit, never generate-only), so this
                // is its equivalent — shown only when current is a settlement.
                if (settlement)
                {
                    AddToolbarButton(toolbarBar, "Сгенерировать заново", 190f, ThemeRole.Accent, RegenerateSettlement);
                    // The armed hint, mirroring PoiToolPanel's «Кликните по карте, чтобы добавить» — same
                    // affordance, worded for tiles because here the target is a specific cell and its colour
                    // is what says whether the click will take. Hidden (empty) until the mode arms.
                    placementHintLabel = AddToolbarLabel(toolbarBar, "", 340f);
                    ThemeService.Tag(placementHintLabel, ThemeRole.Accent);
                }
            }
        }

        /// <summary>Repaint «+ Здание» for the armed/unarmed state — wired to
        /// DungeonViewController.OnPlacementArmedChanged, so the button, the hint and the actual mode can
        /// never disagree no matter WHICH of the mode's many exits fired (Esc, a second press, a successful
        /// placement, a rebind, leaving the screen). Follows the world map's POI precedent exactly:
        /// PoiToolPanel.HandleArmedChanged swaps the label to «Отмена (Esc)» and flips the button to
        /// Accent/AccentInk. No-ops on a dungeon/building toolbar, where these fields are null.</summary>
        void RefreshPlacementButton(bool armed)
        {
            if (addBuildingBtnImg != null)
                ThemeService.Tag(addBuildingBtnImg, armed ? ThemeRole.Accent : ThemeRole.Panel2);
            if (addBuildingBtnLabel != null)
            {
                addBuildingBtnLabel.text = armed ? "Отмена (Esc)" : addBuildingBtnBaseLabel;
                ThemeService.Tag(addBuildingBtnLabel, armed ? ThemeRole.AccentInk : ThemeRole.Txt);
            }
            // «нельзя», not «занято» (Task 8b Minor 3 fix): a cell reads red either because it is genuinely
            // occupied (Building/Wall/Gate, or now another room's own cell — see AnyRoomAtCell) OR simply
            // because it falls outside the settlement's 0..1 field (SettlementVolumeRendererPlacement.OnFieldCell) — empty
            // ground, not занято. «нельзя» covers both truthfully without getting longer.
            if (placementHintLabel != null)
                placementHintLabel.text = armed ? "Кликните по тайлу: зелёный — свободно, красный — нельзя" : "";
        }

        /// <summary>Repaint all THREE brush toggles for the armed/unarmed state — wired to
        /// DungeonViewController.OnActiveBrushChanged, same shape as RefreshPlacementButton above for «+
        /// Здание». Written when there was exactly one brush button (Building); Task 5 added Road and Erase
        /// as siblings, so this now has to flip the label of whichever ONE is armed and restore the other
        /// TWO — never assume only one call site's fields need touching, since arming any brush disarms
        /// whatever else was armed (SettlementBrush is a single enum, not three independent bools) and this
        /// is the only place that state reaches the toolbar. No-ops per-button on a dungeon/building toolbar,
        /// where all three field pairs are null.</summary>
        void RefreshBrushButton(DungeonViewController.SettlementBrush brush)
        {
            SetBrushButtonArmed(brushBuildingBtnImg, brushBuildingBtnLabel, "Кисть: здание",
                                 brush == DungeonViewController.SettlementBrush.Building);
            SetBrushButtonArmed(brushRoadBtnImg, brushRoadBtnLabel, "Кисть: дорога",
                                 brush == DungeonViewController.SettlementBrush.Road);
            SetBrushButtonArmed(brushEraseBtnImg, brushEraseBtnLabel, "Ластик",
                                 brush == DungeonViewController.SettlementBrush.Erase);
        }

        /// <summary>One brush toggle's armed/unarmed paint — the shared body RefreshBrushButton applies to
        /// each of the three buttons, so the «Отмена (Esc)» convention can't drift between them.</summary>
        static void SetBrushButtonArmed(Image img, Text label, string baseLabel, bool armed)
        {
            if (img != null)
                ThemeService.Tag(img, armed ? ThemeRole.Accent : ThemeRole.Panel2);
            if (label != null)
            {
                label.text = armed ? "Отмена (Esc)" : baseLabel;
                ThemeService.Tag(label, armed ? ThemeRole.AccentInk : ThemeRole.Txt);
            }
        }

        /// <summary>«Удалить» handler: DungeonViewController.DeleteSelected removes the room with no
        /// confirmation of its own (referential integrity only — corridors/secrets). Rooms can now carry an
        /// expensive hand-painted battle map, and the spec's rule is explicit that painted work must never
        /// be lost silently — the same rule the floor-level «× Этаж» / «Перегенерировать» confirms already
        /// enforce for a whole floor's worth of maps. A room with no battle map deletes immediately; this
        /// must not add friction to the common (nothing to lose) case.
        ///
        /// Ц2 Task 6: an ACTIVE settlement building (TypeId==1) can ALSO own a full building interior one
        /// level down (MapScreenController.OpenBuildingInterior) — deleting the node must take that with
        /// it, same rule, composed into the SAME dialog as the battle-map warning rather than stacking a
        /// second confirm.</summary>
        void RequestDeleteSelected()
        {
            var room = CurrentLevel?.GetRoom(selectedRoomId);   // same mirror RevalidateAndRefresh reads — single source of truth
            bool hasMap = room != null && room.Grid != null;
            bool hasInterior = current != null && current.Kind == InteriorKind.Settlement
                && room != null && room.TypeId == 1
                && (SettlementBuildingHasInterior?.Invoke(selectedRoomId) ?? false);
            if (hasMap || hasInterior)
            {
                string body = hasMap ? "Боевая карта этой комнаты будет потеряна." : "";
                if (hasInterior)
                    body = string.IsNullOrEmpty(body)
                        ? "У здания есть карта — она будет удалена."
                        : body + "\nУ здания есть карта — она будет удалена.";
                int roomId = selectedRoomId;   // snapshot — the confirm's onResult fires later, after this frame
                WorldGen.Notes.Rendering.ConfirmDialog.Show(font, "Удалить комнату?", body, "Удалить комнату",
                    ok =>
                    {
                        if (!ok) return;
                        if (hasInterior) RemoveBuildingInterior?.Invoke(roomId);
                        viewController?.DeleteSelected();
                    });
            }
            else
                viewController?.DeleteSelected();
        }

        void AdjustUpperRoomCount(int delta)
        {
            upperRoomCount = Mathf.Clamp(upperRoomCount + delta, 1, currentUpperCap);   // cached cap — no re-probe per click
            if (upperCountLabel != null) upperCountLabel.text = upperRoomCount.ToString();
        }

        /// <summary>Floor 0's stairwell column + the deterministic area capacity (total rooms, incl. the column)
        /// for the current building, both NON-mutating. False (with a null column) when floor 0 has no Лестница —
        /// the caller shows "add a stair on floor 0" rather than silently designating one (that stays a +этаж
        /// action). Used by the toolbar readout, the pre-confirm check, and the regen itself so all three agree.</summary>
        bool TryGetColumnAndCap(out Room column, out int cap)
        {
            column = current != null ? BuildingGenerator.FindFloorZeroColumn(current) : null;
            cap = 1;
            if (column == null) return false;
            int T = DungeonLayout.TilesPerAxis;
            var contour = current.Floors[0];
            var key = CapKey(column, contour);
            if (ReferenceEquals(capMemoData, current) && ReferenceEquals(capMemoContour, contour)
                && SameCapKey(capMemoKey, key))
            { cap = capMemoCap; return true; }
            // The displayed max is the ACTUAL packable count (probed), not an area estimate — so «из N» is real and
            // any count ≤ N is guaranteed to generate.
            cap = Mathf.Clamp(BuildingGenerator.MaxRoomsPackable(column.X * T, column.Y * T, column.SizeW, column.SizeH, contour), 1, MaxUpperRooms);
            capMemoData = current; capMemoContour = contour; capMemoKey = key; capMemoCap = cap;
            return true;
        }

        // ---- Probed-cap memo ---------------------------------------------------------------------------------
        // MaxRoomsPackable is TEN real packs (12-26 ms on a realistic floor 0 since the F4 lateral slide), and it
        // is asked for on EVERY floor-tab click (RefreshToolbar -> UpperCap) and AGAIN inside
        // DoRegenerateUpperFloor — almost always for a floor 0 that has not changed at all. This memo returns the
        // previous answer when the probe's input is unchanged and recomputes otherwise.
        //
        // A STALE cap would be a CORRECTNESS bug, not just a wrong readout: the DM would be shown an «из N» the
        // packer can no longer build, and "any count <= N is guaranteed to generate" would become false. So the
        // key is not a cheap fingerprint or a mutation counter — it is the probe's COMPLETE input, compared
        // element by element:
        //   • the InteriorData and the floor-0 InteriorFloor OBJECT identities (a different building, or a
        //     replaced floor-0 object, can never hit the memo);
        //   • the column pin — X, Y, SizeW, SizeH, the four scalars passed alongside the contour; and
        //   • floor 0's whole room list, in list order: Id, TypeId, X, Y, SizeW, SizeH for every room.
        // That is exhaustive, not a guess: MaxRoomsPackable touches the contour only through MaxRoomsByArea and
        // GenerateFloorAroundColumn, and BOTH reach it only via FloorFootprint, which reads exactly room.X/Y and
        // DungeonProjection.EffectiveSize(room) (= SizeW/SizeH, falling back to RoomSizing.Default(TypeId) when a
        // side is <= 0). Nothing else about a floor-0 room is observable to the probe. So every way the DM can
        // move the cap — free-editing floor 0, dragging a room, the size steppers, add/delete room, and
        // RealignUpperFloorsToColumn resizing/moving the column on RevalidateAndRefresh — changes this key first.
        // (Room list ORDER is part of the key too, which is strictly finer than needed; that direction is safe.)
        //
        // M-6: the column pin (key[0..3]) and the room list are NOT two independent parts of the key that happen
        // to agree — TryGetColumnAndCap's `column` comes from FindFloorZeroColumn -> FindStairRoom, which can only
        // ever return a member of `contour.Rooms` (floor 0's own Лестница room). So key[0..3] is always a byte-for-
        // byte copy of that same room's tail entry (Id/TypeId/X/Y/SizeW/SizeH) already present later in the array.
        // Redundant by construction, kept anyway so the key stands alone (and this proof doesn't have to be
        // re-derived) if the column ever stops being a floor-0 room.
        InteriorData capMemoData;       // the interior the memo belongs to
        InteriorFloor capMemoContour;   // its floor-0 object
        float[] capMemoKey;
        int capMemoCap;

        // The probe's whole input, flattened: [colX, colY, colW, colH] then 6 numbers per floor-0 room.
        static float[] CapKey(Room column, InteriorFloor contour)
        {
            var key = new float[4 + contour.Rooms.Count * 6];
            key[0] = column.X; key[1] = column.Y; key[2] = column.SizeW; key[3] = column.SizeH;
            int i = 4;
            foreach (var r in contour.Rooms)
            {
                key[i++] = r.Id; key[i++] = r.TypeId;
                key[i++] = r.X; key[i++] = r.Y;
                key[i++] = r.SizeW; key[i++] = r.SizeH;
            }
            return key;
        }

        // EXACT equality on purpose (no epsilon): these are copied field values, not computed ones, so a bit that
        // differs means the DM changed something. NaN compares unequal, which recomputes — the safe direction.
        static bool SameCapKey(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>«Перегенерировать» for a building UPPER floor: rebuild it around the shared column with the
        /// requested room count. Atomic — if the count can't fit floor 0's contour, NOTHING changes and the DM
        /// is told the reason; otherwise the floor is replaced and its stairs re-linked up/down the column.</summary>
        void RegenerateUpperFloor()
        {
            if (current == null || current.Kind != InteriorKind.Building || CurrentLevelIndex <= 0) return;
            // Cheap pre-check BEFORE the confirm (no re-probe — reuse the cap cached at floor-switch): bail if
            // floor 0 lost its column, and reject an over-capacity count without asking the DM to discard a floor
            // that isn't going to change. DoRegenerateUpperFloor re-derives the cap authoritatively.
            if (BuildingGenerator.FindFloorZeroColumn(current) == null) { ShowRegenMsg("Добавьте лестницу на 1-м этаже"); return; }
            if (upperRoomCount > currentUpperCap) { ClampToCapWithMessage(currentUpperCap); return; }

            // Regenerate REPLACES the whole floor, discarding EVERYTHING authored on it — not just room
            // names/notes but the corridors «Связать» built and every secret passage, plus any secret passage
            // on ANOTHER floor that pointed AT this one (ReplaceCurrentUpperFloor drops those, since the room
            // they targeted stops existing). Mirror the floor-removal safeguard and confirm first; there is no
            // undo. Same predicate as «× Этаж» — the two must not disagree about what "authored" means.
            var lvl = CurrentLevel;
            int inbound = CountInboundSecrets(current, CurrentLevelIndex);
            if (DungeonOps.HasAuthoredContent(lvl) || inbound > 0)
            {
                string body = "Комнаты этого этажа, их связи, названия и заметки будут заменены.";
                if (inbound > 0) body += $"\nСекретные ходы с других этажей, ведущие сюда ({inbound}), будут удалены.";
                int maps = BattleGridGenerator.CountGrids(lvl);
                string mapWarning = maps > 0 ? $" Будет потеряно боевых карт: {maps}." : "";
                WorldGen.Notes.Rendering.ConfirmDialog.Show(font, "Перегенерировать этаж?", body + mapWarning, "Перегенерировать",
                    ok => { if (ok) DoRegenerateUpperFloor(); });
            }
            else
                DoRegenerateUpperFloor();
        }

        // Pin the stepper to the real limit and tell the DM. Called when the requested count exceeds the cap.
        // currentUpperCap is pinned TOO, not just upperRoomCount: it is what AdjustUpperRoomCount clamps
        // against between floor switches, so leaving the stale (larger) value here would let the very next «+»
        // walk straight back over the limit we just reported. Unreachable today (DoRegenerateUpperFloor's cap
        // comes from the same memoized probe RefreshToolbar cached), but this path exists precisely for the
        // case where those two disagree, and it should actually hold when it does.
        void ClampToCapWithMessage(int cap)
        {
            currentUpperCap = cap;
            upperRoomCount = cap;
            if (upperCountLabel != null) upperCountLabel.text = upperRoomCount.ToString();
            ShowRegenMsg($"В контур помещается не более {cap} комнат");
        }

        void DoRegenerateUpperFloor()
        {
            if (current == null || current.Kind != InteriorKind.Building || CurrentLevelIndex <= 0) return;
            // Re-read the column non-mutatingly (the DM could have edited floor 0 between the confirm and here);
            // never designate one on this path — that would mutate floor 0 on a run that may still reject.
            if (!TryGetColumnAndCap(out var column, out int cap)) { ShowRegenMsg("Добавьте лестницу на 1-м этаже"); return; }
            if (upperRoomCount > cap) { ClampToCapWithMessage(cap); return; }

            // GUARANTEED for an in-range count (upperRoomCount ≤ cap, and cap is a real packing result): search
            // fresh seeds for a natural layout, then fall back to the probe seeds that reach the packable max —
            // so «Перегенерировать» always finds a valid arrangement instead of a "won't fit" dead end.
            int T = DungeonLayout.TilesPerAxis;
            bool ok = BuildingGenerator.TryBuildUpperFloorExact(upperRoomCount, FreshSeed(), RegenAttempts,
                column.X * T, column.Y * T, column.SizeW, column.SizeH, current.Floors[0], out var newFloor, out _);
            if (!ok) { ShowRegenMsg($"Не удалось разместить {upperRoomCount} — уменьшите количество"); return; }

            ReplaceCurrentUpperFloor(newFloor);
            selectedRoomId = 0;   // old room ids are gone — clear the mirror so the inspector doesn't show a stale room
            ShowRegenMsg("");
            RefreshBody();
            RevalidateAndRefresh();
        }

        /// <summary>Swap the current upper floor for a freshly generated one, WITH referential integrity —
        /// the same duty <see cref="DungeonOps.RemoveLevel"/> and <see cref="DungeonOps.RemoveRoom"/> carry,
        /// and the one this method used to skip.
        ///
        /// Regeneration destroys every room on floor k just as surely as removing the floor would, so any
        /// SecretDoor ANYWHERE in the interior that pointed at a room on floor k is now stale. It could not
        /// even be caught later: BuildStairFloorGraph always issues ids 1..budget before trimming, so a
        /// pre-existing {TargetFloorIndex = k, TargetRoomId = 5} usually still RESOLVES — onto a completely
        /// unrelated new room — and DungeonValidator.TargetExists is satisfied, so nothing is ever reported.
        /// About half the time it instead dangles and IS flagged. We drop them, matching RemoveLevel (which
        /// removes inter-floor portals targeting the level it destroys) rather than leaving a portal silently
        /// re-pointed at a room the DM never chose. The loss is not silent: RegenerateUpperFloor counts them
        /// (CountInboundSecrets) and names them in the confirm dialog before we get here.
        ///
        /// The vertical Stairs chain is then rebuilt by the ONE method that owns it — floor k-1 re-targets the
        /// new Лестница and floor k+1 is re-attached — instead of the hand-rolled portal this used to spell
        /// out inline (a second copy of BuildingGenerator.MakeStairPortal's body, free to drift from it).
        ///
        /// WHY THE SWEEP BELOW IS NARROWER THAN RemoveLevel'S AND STILL EQUIVALENT. DungeonOps.RemoveLevel
        /// drops every portal whose Kind is IsInterFloor (SecretDoor, Stairs, Ladder, Trapdoor) that targeted
        /// the destroyed level; this drops only SecretDoor. That relies on two facts that hold today and are
        /// worth writing down, because the equivalence silently breaks if either changes:
        ///   (1) STAIRS need no sweep here — RewireStairChain on the very next line STRIPS every Лестница's
        ///       Stairs portals interior-wide and rebuilds the whole chain from the current floors, so a
        ///       stale one targeting k cannot survive this method whether we removed it or not. (Deleting
        ///       that call, or narrowing it to a subset of floors, would make this sweep insufficient.)
        ///   (2) LADDER and TRAPDOOR are never CONSTRUCTED anywhere under Assets/ — they exist in the
        ///       PortalKind enum only. Neither generator emits one and the inspector cannot create one, so
        ///       there is nothing of those kinds to sweep. The day a Ladder/Trapdoor authoring path lands,
        ///       this predicate must widen to DungeonOps' IsInterFloor rule (which would have to be made
        ///       public) — do not assume the narrow test is a deliberate exemption.</summary>
        void ReplaceCurrentUpperFloor(InteriorFloor newFloor)
        {
            int k = CurrentLevelIndex;
            current.Floors[k] = newFloor;
            foreach (var f in current.Floors)
                foreach (var r in f.Rooms)
                    r.Portals.RemoveAll(p => p.Kind == PortalKind.SecretDoor && p.TargetFloorIndex == k);
            BuildingGenerator.RewireStairChain(current);
        }

        /// <summary>«Сгенерировать заново» handler (spec §7): re-roll the whole town from a new seed. A
        /// settlement is a single floor with no vertical structure, so — unlike a building's per-floor
        /// «Перегенерировать» — there is nothing to select first; this always replaces Floors[0]. Mirrors
        /// RegenerateUpperFloor's confirm gate: HasAuthoredContent decides whether to ask first, same rule
        /// («Связать»-made links, room titles/notes, portals, battle-grid maps, building preview images) that
        /// already protects a floor from a silent «× Этаж» / «Перегенерировать».
        ///
        /// Ц2 Task 6: a building interior opened FROM one of this town's active buildings dies with the
        /// town too, so the gate now ALSO fires when the town owns at least one building interior — even on
        /// an otherwise un-authored floor — and the dialog names that loss alongside the existing one
        /// (composed into the SAME dialog, never a second one).</summary>
        void RegenerateSettlement()
        {
            if (current == null || current.Kind != InteriorKind.Settlement) return;
            var floor = current.Floors.Count > 0 ? current.Floors[0] : null;
            bool authored = floor != null && DungeonOps.HasAuthoredContent(floor);
            bool hasInteriors = SettlementHasBuildingInteriors?.Invoke() ?? false;
            if (authored || hasInteriors)
            {
                string body = "Весь город будет создан заново. Все правки, названия и изображения пропадут.";
                if (hasInteriors) body += "\nКарты зданий будут удалены.";
                WorldGen.Notes.Rendering.ConfirmDialog.Show(font, "Сгенерировать заново?", body, "Сгенерировать",
                    ok => { if (ok) DoRegenerateSettlement(); });
                return;
            }
            DoRegenerateSettlement();
        }

        void DoRegenerateSettlement()
        {
            // Ц2 Task 6: the town's building interiors die WITH it — remove them before the new floor
            // replaces the old one (the new floor's room ids can otherwise coincidentally collide with a
            // stale mark) and refresh flatRenderer.RoomsWithInterior from the SAME callback's return value.
            // This MUST run before SetLevel(0) below: Bind's own doc on RoomsWithInterior says the field is
            // set "BEFORE SetLevel(0) ... so that first rebuild already sees it" — SetLevel -> RefreshBody
            // is the rebuild that reads it, so refreshing AFTER SetLevel(0) would draw one frame of stale
            // marks that nothing then redraws.
            SetRoomsWithInterior(RemoveAllBuildingInteriors?.Invoke());

            // New seed each press so the DM gets a DIFFERENT town. A stable char-hash of the POI id (NOT
            // string.GetHashCode, which is randomized per process in modern .NET) plus a per-press counter:
            // varied between presses, and reproducible if the same counter is reached again in a session.
            int baseHash = 17;
            foreach (char c in current.OwnerPoiId) baseHash = unchecked(baseHash * 31 + c);
            int newSeed = unchecked(baseHash * 101 + regenCounter++);
            // Ц1.5 Task 7: read the DM's stored composition (the ПОСЕЛЕНИЕ controls in DungeonInspectorPanel)
            // instead of a hardcoded size/no-active-cap, so a re-roll keeps what the DM dialled in.
            // BuildFloor re-stores SettlementParams from cfg, so the regenerated town keeps them too.
            // The ?? fallbacks are for a floor that somehow carries no SettlementParams at all; Medium
            // matches MapScreenController.SettlementDefaults so a repaired town looks like a fresh one.
            var floor0 = current.Floors.Count > 0 ? current.Floors[0] : null;
            var size = floor0?.SettlementParams?.Size ?? SettlementSize.Medium;
            int activeN = floor0?.SettlementParams?.ActiveBuildings ?? 3;
            var cfg = new SettlementConfig { Seed = newSeed, Size = size, ActiveBuildings = activeN, HasWall = HasWallForCurrent() };
            var gen = SettlementGenerator.Generate(cfg, current.OwnerPoiId);
            current.Floors.Clear();
            current.Floors.AddRange(gen.Floors);
            SetLevel(0);   // re-bind the view (RebuildLevelTabs/RefreshToolbar/RefreshBody/RevalidateAndRefresh) to the new floor
        }

        /// <summary>Whether the CURRENT town has a wall, so a regenerate preserves that choice (the DM's
        /// «Со стеной» choice) instead of re-deriving it from the POI type this screen doesn't see.
        /// Reads the stored SettlementParams.HasWall flag: the wall itself is no longer stored (InteriorFloor.
        /// Wall was removed — the fence is derived), and the old `Floors[0].Wall != null` test this replaced
        /// was in fact ALWAYS false since nothing ever wrote that field.</summary>
        bool HasWallForCurrent() => current.Floors.Count > 0 && current.Floors[0].SettlementParams?.HasWall == true;

        void ShowRegenMsg(string msg) { if (regenMsgLabel != null) regenMsgLabel.text = msg; }

        Text AddToolbarLabel(Transform parent, string text, float width)
        {
            var lbl = MakeText(parent, text, 12, ThemeRole.Txt, FontStyle.Normal, TextAnchor.MiddleLeft);
            lbl.gameObject.AddComponent<LayoutElement>().preferredWidth = width;
            lbl.raycastTarget = false;
            return lbl;
        }

        void ToggleLinkMode()
        {
            if (viewController == null) return;
            viewController.SetLinkMode(!viewController.LinkMode);
            if (linkToggleImg != null) ThemeService.Tag(linkToggleImg, viewController.LinkMode ? ThemeRole.Selected : ThemeRole.Panel2);
            if (linkToggleLabel != null) ThemeService.Tag(linkToggleLabel, viewController.LinkMode ? ThemeRole.OnSelected : ThemeRole.Txt);
        }

        Image AddToolbarButton(Transform parent, string label, float width, ThemeRole bgRole, System.Action onClick)
            => AddToolbarButton(parent, label, width, bgRole, onClick, out _);

        /// <summary>As above, but also hands back the button's Text (Task 8b): «+ Здание» has to retitle
        /// itself to «Отмена (Esc)» while placement is armed, and fishing the label out with
        /// GetComponentInChildren later would depend on this method's internal child layout.</summary>
        Image AddToolbarButton(Transform parent, string label, float width, ThemeRole bgRole, System.Action onClick,
                               out Text labelText)
        {
            // rw-btn (e21): скругление 10; главная (Accent) — с тёмной надписью
            var go = new GameObject($"Tool_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            SoftUi.Plate(go, bgRole == ThemeRole.Panel2 ? ThemeRole.Panel2 : bgRole, SoftMetrics.ControlRadius);
            go.AddComponent<LayoutElement>().preferredWidth = width;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var lbl = MakeText(go.transform, label, SoftMetrics.SmallSize, bgRole == ThemeRole.Accent ? ThemeRole.AccentInk : ThemeRole.Txt,
                               FontStyle.Bold, TextAnchor.MiddleCenter);
            Stretch(lbl.rectTransform); lbl.raycastTarget = false;
            labelText = lbl;
            return img;
        }

        void BuildBody(Transform parent)
        {
            const float sidebarWidth = 320f;   // инспектор справа (e20–e23)

            var body = new GameObject("Body", typeof(RectTransform));
            body.transform.SetParent(parent, false);
            var br = body.GetComponent<RectTransform>();
            br.anchorMin = Vector2.zero; br.anchorMax = Vector2.one;
            br.offsetMin = Vector2.zero; br.offsetMax = new Vector2(0f, -(StripHeight + ToolbarHeight));

            var mapGO = new GameObject("MapArea", typeof(RectTransform));
            mapGO.transform.SetParent(body.transform, false);
            MapArea = mapGO.GetComponent<RectTransform>();
            MapArea.anchorMin = new Vector2(0f, 0f); MapArea.anchorMax = new Vector2(1f, 1f);
            MapArea.offsetMin = Vector2.zero; MapArea.offsetMax = new Vector2(-sidebarWidth, 0f);
            var mapBg = mapGO.AddComponent<Image>();
            ThemeService.Tag(mapBg, ThemeRole.Bg); mapBg.raycastTarget = true;
            // Clip the graph canvas to its own panel. For a BUILDING the projection is fit to floor 0's
            // CONTOUR bbox (DungeonViewController.FitBoundsFor), not to the current floor's content, so an
            // upper-floor room parked OUTSIDE the contour — a state C6 deliberately permits and red-flags
            // rather than auto-fixes — projects outside MapArea and used to draw over the sidebar. Nothing
            // under MapArea is supposed to overflow it: its only children are the full-area invisible
            // hit-plate and the renderer, whose room cards, corridors and badges are all meant to live inside
            // the panel. Dialogs are unaffected (ConfirmDialog is a separate canvas at sortingOrder 30000+,
            // not a descendant of this rect).
            mapGO.AddComponent<RectMask2D>();

            // One interaction host stretched over MapArea; the renderer is its child. The controller carries
            // a full-area invisible hit-plate (it IS the raycast target) and hit-tests in TILE space, so the
            // renderer needs no input handling of its own. A second renderer — SettlementVolumeRenderer, the
            // 2.5D town view — is built further down and plugs into this same host via SetRenderers, same as
            // flatRenderer below.
            var viewGO = new GameObject("DungeonView", typeof(RectTransform));
            viewGO.transform.SetParent(MapArea, false);
            Stretch(viewGO.GetComponent<RectTransform>());
            var hitImg = viewGO.AddComponent<Image>();
            hitImg.color = new Color(0f, 0f, 0f, 0f);   // invisible hit-plate (mirrors PoiEditorScreen's Viewport mask)
            hitImg.raycastTarget = true;
            viewController = viewGO.AddComponent<DungeonViewController>();
            viewController.OnRoomSelected = id => { selectedRoomId = id; inspectorPanel?.ShowRoom(id); };
            // Double-click on a room opens its battle map — the same relay the inspector's «Боевая карта»
            // button uses, so both entry points go through MapScreenController.OpenBattleGrid and its
            // room-resolves guard rather than duplicating the open logic.
            // Final-review fix C2: a settlement building has no direct battle map (see
            // DungeonInspectorPanel.Rebuild's matching gate) — its interior comes via building-interior
            // recursion, not a room-level grid over the whole town. SelectRoom(id) already ran inside
            // DungeonViewController.OnPointerClick before this callback fires, so the room is still
            // selected; only the battle-grid open itself is skipped.
            viewController.OnRoomDoubleClicked = id =>
            {
                if (current != null && current.Kind == InteriorKind.Settlement)
                {
                    // Ц2: a settlement's double-click no longer just no-ops. An ACTIVE building (the
                    // player-facing kind — TypeId 1, not a dummy) opens its own full building interior
                    // instead of a battle map; a gate (TypeId 0) or a dummy building stays a no-op exactly
                    // as before. SelectRoom(id) already ran inside DungeonViewController.OnPointerClick
                    // before this callback fires, same as the battle-grid path below.
                    var room = CurrentLevel?.GetRoom(id);
                    if (room != null && room.TypeId == 1 && !room.IsDummy)
                        OnOpenBuildingRequested?.Invoke(id);
                    return;
                }
                OnOpenBattleGridRequested?.Invoke(id);
            };
            viewController.OnGraphMutated = RevalidateAndRefresh;
            // Re-validate ONCE the settle has actually landed. RevalidateAndRefresh validates BEFORE the
            // cascade animation finishes (it has to — it is the thing that starts it), and during that window
            // the viewed floor is deliberately rolled back to its pre-settle drop position while the shaft
            // realign has ALREADY moved the upper floors to the settled one. Validating there reports a
            // «лестница не совпадает со столбом» error that is an artefact of the animation, and — since
            // nothing else re-validates — it stays on screen advising a regeneration that would destroy the
            // upper floor. Deliberately NOT wired to RevalidateAndRefresh: that would call BeginCascade again
            // and re-enter from its own completion callback.
            viewController.OnCascadeSettled = RevalidateOnly;
            viewController.OnJumpToLevel = SetLevel;
            // Task 8b: the ONE place the «+ Здание» button learns the mode changed. Wired here (once, at build
            // time) and not inside RefreshToolbar, because the mode can end for reasons the toolbar never sees
            // — Esc, a successful placement, or the screen closing.
            viewController.OnPlacementArmedChanged = RefreshPlacementButton;
            // Task 3: the ONE place «Кисть: здание» learns the brush changed — same rationale as the wiring
            // just above (Esc, a toggle-off, or a rebind can all end the mode without the toolbar seeing it).
            viewController.OnActiveBrushChanged = RefreshBrushButton;

            var flatGO = new GameObject("FlatRenderer", typeof(RectTransform));
            flatGO.transform.SetParent(viewGO.transform, false);
            Stretch(flatGO.GetComponent<RectTransform>());
            flatRenderer = flatGO.AddComponent<DungeonFlatRenderer>();

            // Task 8: the second renderer, built exactly like the first — its OWN GameObject under the same
            // interaction host, created WITH a RectTransform (its Area is `transform as RectTransform`, and a
            // bare container GameObject has none) and STRETCHED (an unlaid-out {0,0} rect makes
            // ResolveProjection refuse forever, i.e. a permanently blank view).
            var volumeGO = new GameObject("VolumeRenderer", typeof(RectTransform));
            volumeGO.transform.SetParent(viewGO.transform, false);
            Stretch(volumeGO.GetComponent<RectTransform>());
            volumeRenderer = volumeGO.AddComponent<SettlementVolumeRenderer>();

            // Both are INSTALLED here; which one is ACTIVE is the controller's Kind-gate (settlement → 2.5D,
            // dungeon/building → flat), re-applied on every Bind. SetRenderers also deactivates the host that
            // is not chosen — SetRenderer alone would leave both drawing.
            viewController.SetRenderers(flatRenderer, volumeRenderer);

            var sidebarGO = new GameObject("Sidebar", typeof(RectTransform));
            sidebarGO.transform.SetParent(body.transform, false);
            Sidebar = sidebarGO.GetComponent<RectTransform>();
            Sidebar.anchorMin = new Vector2(1f, 0f); Sidebar.anchorMax = new Vector2(1f, 1f);
            Sidebar.offsetMin = new Vector2(-sidebarWidth, 0f); Sidebar.offsetMax = Vector2.zero;
            var sidebarBg = sidebarGO.AddComponent<Image>();
            ThemeService.Tag(sidebarBg, ThemeRole.Panel); sidebarBg.raycastTarget = false;
            var edge = new GameObject("LeftLine", typeof(RectTransform), typeof(Image));
            edge.transform.SetParent(sidebarGO.transform, false);
            var er = (RectTransform)edge.transform;
            er.anchorMin = new Vector2(0f, 0f); er.anchorMax = new Vector2(0f, 1f); er.pivot = new Vector2(0f, 0.5f);
            er.sizeDelta = new Vector2(1f, 0f); er.anchoredPosition = Vector2.zero;
            edge.GetComponent<Image>().raycastTarget = false;
            ThemeService.Tag(edge.GetComponent<Image>(), ThemeRole.Border);

            var inspGO = new GameObject("InspectorPanel", typeof(RectTransform));
            inspGO.transform.SetParent(Sidebar, false);
            Stretch(inspGO.GetComponent<RectTransform>());
            inspectorPanel = inspGO.AddComponent<DungeonInspectorPanel>();
            inspectorPanel.OnChanged = RevalidateAndRefresh;
            inspectorPanel.OnOpenBattleGridRequested = id => OnOpenBattleGridRequested?.Invoke(id);
            inspectorPanel.OnOpenBuildingRequested = id => OnOpenBuildingRequested?.Invoke(id);
        }

        void RebuildLevelTabs()
        {
            if (levelTabsRow == null || current == null) return;
            for (int i = levelTabsRow.childCount - 1; i >= 0; i--) Destroy(levelTabsRow.GetChild(i).gameObject);
            // Floor-machinery gate for settlements (spec §7): a settlement has exactly one floor and no
            // vertical structure, so the per-floor tabs and the «+ Этаж» / «× Этаж» buttons all have nothing
            // to operate on — leave the row empty. Mirrors the Kind-based gating already used elsewhere in
            // this file (e.g. RefreshToolbar's `generateOnly`, RemoveCurrentLevel's Kind == Building check).
            if (current.Kind == InteriorKind.Settlement) return;
            var profile = Profiles.ForRoom(current);
            for (int i = 0; i < current.Floors.Count; i++)
            {
                int idx = i;
                // Profile term, like the +/× buttons below — the tabs used to read "Ур.N" (уровень) while the
                // two buttons beside them said «Этаж», so one strip disagreed with itself.
                AddLevelTabButton($"{profile.TermFloor} {i + 1}", 58f, idx == CurrentLevelIndex, () => SetLevel(idx));
            }
            AddLevelTabButton("+ " + profile.TermFloor, 64f, false, AddLevel);
            // A building can lose any SELECTED floor except floor 0 (it defines the footprint and hosts the
            // shared stairwell column) — RewireStairChain re-rebuilds the vertical Stairs chain from the
            // surviving floors right after a removal (see RemoveCurrentLevel), so removing a middle floor no
            // longer severs the shaft the way it used to. Dungeons remove the current floor, so show it always.
            bool canRemove = current.Kind == InteriorKind.Building
                ? current.Floors.Count > 1 && CurrentLevelIndex > 0
                : current.Floors.Count > 1;
            if (canRemove) AddLevelTabButton("× " + profile.TermFloor, 64f, false, RequestRemoveCurrentLevel);
        }

        void AddLevelTabButton(string label, float width, bool active, System.Action onClick)
        {
            var go = new GameObject($"Tab_{label}");
            go.transform.SetParent(levelTabsRow, false);
            var img = go.AddComponent<Image>();
            // сегмент этажей (e21): выбранный — Selected; «+ / ×» — тихие
            bool quiet = label.StartsWith("+") || label.StartsWith("×");
            SoftUi.Plate(go, active ? ThemeRole.Selected : ThemeRole.Panel2, SoftMetrics.SegmentRadius);
            if (quiet) ThemeService.Tag(img, ThemeRole.Panel2, 0f);
            go.AddComponent<LayoutElement>().preferredWidth = width;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var lbl = MakeText(go.transform, label, SoftMetrics.SmallSize, active ? ThemeRole.OnSelected : quiet ? ThemeRole.Mut : ThemeRole.Txt,
                               FontStyle.Bold, TextAnchor.MiddleCenter);
            Stretch(lbl.rectTransform); lbl.raycastTarget = false;
        }

        static void AddBottomLine(Transform host)
        {
            var line = new GameObject("BottomLine", typeof(RectTransform), typeof(Image));
            line.transform.SetParent(host, false);
            var le = line.AddComponent<LayoutElement>();
            le.ignoreLayout = true;
            var lr = (RectTransform)line.transform;
            lr.anchorMin = new Vector2(0f, 0f); lr.anchorMax = new Vector2(1f, 0f); lr.pivot = new Vector2(0.5f, 0f);
            lr.sizeDelta = new Vector2(0f, 1f); lr.anchoredPosition = Vector2.zero;
            var img = line.GetComponent<Image>();
            img.raycastTarget = false;
            ThemeService.Tag(img, ThemeRole.Border);
        }

        Text MakeText(Transform parent, string content, int size, ThemeRole role, FontStyle style, TextAnchor anchor)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<Text>();
            text.text = content; text.font = font; text.fontSize = size; text.fontStyle = style;
            ThemeService.Tag(text, role); text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Overflow; text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
        }
    }
}
