using System.Collections.Generic;
using SFB;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Generation;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Sidebar room inspector + validation panel (Task 5 of the room-graph rework). Hosted as a child
    /// of DungeonEditorScreen.Sidebar; owns a single vertical ScrollRect (mirrors the pre-Task-1
    /// DungeonEditorScreen.BuildKeySidebar recipe: ScrollRect + Viewport(RectMask2D) + Content
    /// (VerticalLayoutGroup + ContentSizeFitter)) built directly on this component's own transform,
    /// which the host stretches to fill Sidebar — the same self-contained composition DungeonViewController
    /// uses for MapArea.
    ///
    /// ShowRoom/ShowValidation both funnel into one Rebuild() that destroys and reconstructs the whole
    /// content tree from (roomId, lastIssues). This is safe against losing in-progress text edits only
    /// because every InputField commits on `onEndEdit` (not per-keystroke) — by the time a rebuild can
    /// happen (triggered by OnChanged, which only fires after a commit), there is no pending edit to lose.
    ///
    /// Deviation from the original brief: the type-change confirm for a singleton demote (second
    /// Вход/Босс) does NOT use ConfirmDialog. ConfirmDialog only ships two shapes — a destructive
    /// «Отмена»/«Удалить» confirm and a single-«Ок» info dialog — neither reads correctly for a neutral
    /// "change type?" prompt («Удалить» would misleadingly suggest deletion). DungeonOps.SetRoomType is
    /// called directly; it auto-demotes the prior holder to Normal, and the demoted room's card recolors
    /// immediately on the next viewController.Refresh() (via OnChanged), which is clear feedback on its own.
    /// </summary>
    public class DungeonInspectorPanel : MonoBehaviour
    {
        public System.Action OnChanged;   // fires after any edit; screen re-runs validation + view.BeginCascade()
        public System.Action<int> OnOpenBattleGridRequested;   // room id
        public System.Action<int> OnOpenBuildingRequested;     // room id — «Карта здания» (Ц2)

        InteriorData dungeon;
        System.Func<int> currentLevelIndex;
        Font font;

        int roomId;                                        // 0 = no selection
        List<DungeonIssue> lastIssues = new List<DungeonIssue>();

        RectTransform content;
        bool built;
        bool committingActiveBuildings;   // re-entrancy latch for CommitActiveBuildingsTyped; plain runtime
                                           // flag, never [SerializeField] — must not be scene-restored

        // Task 6 (settlement brushes): the floor's ACHIEVED building count, cached from the last
        // BuildSettlementCompositionSection so CommitActiveBuildingsTyped/SetSettlementSize/StepActiveBuildings
        // below — which take only `sp`, no floor — can compute SettlementSizing.ActiveBuildingsCap without a
        // fresh lookup chain to the dungeon. INTRODUCES NO NEW STALENESS CLASS: those three methods are only
        // ever invoked from a closure built inside BuildSettlementCompositionSection, capturing the SAME `sp`
        // (== lvl.SettlementParams) that this field is set alongside, in that same call. So `lastBuildingCount`
        // and the `sp` a handler mutates can only ever be stale TOGETHER — and `sp` staying current between a
        // Rebuild() and the next click is a contract this panel already relied on before Task 6 (every button
        // here closes over state from its own last Rebuild()). A brush stroke that changes the actual count
        // fires DungeonViewController.OnGraphMutated -> DungeonEditorScreen.RevalidateAndRefresh ->
        // inspectorPanel.ShowRoom(selectedRoomId) -> Rebuild() -> BuildSettlementCompositionSection (when
        // nothing is selected, which is the only state that shows this section) before the DM can click again,
        // so both the count and the closures over `sp` are refreshed together, every time.
        int lastBuildingCount;

        InteriorFloor CurrentLevel
        {
            get
            {
                if (dungeon == null || currentLevelIndex == null) return null;
                int idx = currentLevelIndex();
                return idx >= 0 && idx < dungeon.Floors.Count ? dungeon.Floors[idx] : null;
            }
        }

        void Awake() { if (isActiveAndEnabled) EnsureBuilt(); }

        void EnsureBuilt()
        {
            if (built) return;
            if (transform.childCount > 0) { built = true; return; }   // hot-reload guard
            BuildScroll();
            built = true;
        }

        public void Bind(InteriorData dungeon, System.Func<int> currentLevelIndex, Font font)
        {
            EnsureBuilt();
            this.dungeon = dungeon;
            this.currentLevelIndex = currentLevelIndex;
            this.font = font;
        }

        /// <summary>Render the inspector for a room; 0 clears to a muted hint. Falls back to the hint if
        /// the id no longer resolves on the current level (e.g. stale selection after a level switch or
        /// a delete elsewhere).</summary>
        public void ShowRoom(int id)
        {
            EnsureBuilt();
            roomId = id;
            Rebuild();
        }

        public void ShowValidation(List<DungeonIssue> issues)
        {
            EnsureBuilt();
            lastIssues = issues ?? new List<DungeonIssue>();
            Rebuild();
        }

        // ── Rebuild ──────────────────────────────────────────────────────────────

        void Rebuild()
        {
            if (content == null) return;
            for (int i = content.childCount - 1; i >= 0; i--) Destroy(content.GetChild(i).gameObject);

            var lvl = CurrentLevel;
            Room room = (lvl != null && roomId != 0) ? lvl.GetRoom(roomId) : null;
            if (room == null) roomId = 0;

            if (room == null)
            {
                AddInfoText(content, "Выберите комнату", 12, ThemeRole.Mut, FontStyle.Italic);
                // Ц1.5 Task 7: the composition steppers only make sense with nothing selected (they act on
                // the WHOLE town, not a room) and only for a settlement that actually has a floor to store
                // params on (a freshly created settlement is generated immediately by MapScreenController,
                // but this guard keeps the section from throwing on a still-empty one).
                if (dungeon != null && dungeon.Kind == InteriorKind.Settlement && lvl != null)
                    BuildSettlementCompositionSection(content, lvl);
            }
            else
            {
                // Settlement building (Ц1.5 Task 6): a dummy is decorative filler, not authorable — it gets
                // ONLY the minimal BuildDummySection (info line + toggle button) and NOTHING else: no room/
                // name/description, no preview, no battle-map/secrets/corridors controls either (a dummy has
                // no gameplay content to route to). Gated on Kind == Settlement && TypeId == 1 so gates
                // (TypeId 0) and every dungeon/building room fall through to the unchanged else-branch below,
                // byte-identical to pre-Task-6 behaviour.
                bool isSettlementBuilding = dungeon != null && dungeon.Kind == InteriorKind.Settlement && room.TypeId == 1;
                if (isSettlementBuilding && room.IsDummy)
                {
                    BuildDummySection(content, room);
                }
                else
                {
                    // On a generated upper floor the ROOM (type/size) is locked, but TRANSITIONS stay editable — the
                    // DM authors which rooms connect. So corridors + secret passages are always shown; only
                    // BuildRoomSection hides the layout-affecting type/size controls when locked.
                    BuildRoomSection(content, lvl, room, StructureLocked);
                    if (isSettlementBuilding)
                    {
                        BuildPreviewSection(content, room);
                        BuildDummyToggleSection(content, room);
                    }
                    // Final-review fix C2: a settlement building gets no direct battle map — its interior comes
                    // via building-interior recursion (Ц2), not a room-level grid over the WHOLE town's ~40-node
                    // graph (BattleGridGenerator.ProjectDoors routes RoutingMode.Clean, a multi-second hang at
                    // settlement scale). Gate at the room-graph level (Kind), not room.TypeId, so it also covers
                    // non-building rooms on a settlement floor (e.g. the gate room).
                    if (dungeon == null || dungeon.Kind != InteriorKind.Settlement)
                        BuildBattleGridSection(content, room);
                    BuildSecretsSection(content, room);
                    BuildCorridorsSection(content, lvl, room);
                }
                AddDivider(content);
            }
            BuildValidationSection(content);
        }

        /// <summary>A building's GENERATED upper floors are machine-maintained (DungeonEditorScreen's generate-only
        /// toolbar): the LAYOUT-affecting controls — room type and size — are not hand-edited here, because a
        /// type change could break the shared stairwell and a resize would overlap neighbours with no re-pack.
        /// Transitions (corridors, secret passages) and Title/Body stay editable — they don't move rooms. Floor 0
        /// and dungeons are fully editable.</summary>
        bool StructureLocked =>
            dungeon != null && dungeon.Kind == InteriorKind.Building && currentLevelIndex != null && currentLevelIndex() > 0;

        // ── Комната ──────────────────────────────────────────────────────────────

        void BuildRoomSection(Transform parent, InteriorFloor lvl, Room room, bool locked)
        {
            var sec = AddSection(parent, "RoomSection");
            AddInfoText(sec.transform, "Комната", SoftMetrics.SmallSize, ThemeRole.Mut, FontStyle.Bold);

            if (locked)
            {
                // Generated upper floor: type + size are locked (layout is machine-maintained). Transitions and
                // notes below stay editable; a hint explains why type/size are absent.
                AddInfoText(sec.transform, "Раскладка этажа генерируется («Перегенерировать»). Тип и размер не меняются; переходы и заметки — редактируются.",
                    10, ThemeRole.Mut, FontStyle.Italic);
            }
            else
            {
                // Ц1.6 (spec §1): a settlement's node types are GENERATED-ONLY — Ворота come from the
                // generator, everything else is Здание — so the picker is not built at all. Building it
                // let the DM retype a building→Ворота, and DungeonOps.SetRoomType's dungeon singleton
                // rule (TypeId 0 = the ONE entrance) then silently demoted another gate to Здание.
                if (dungeon == null || dungeon.Kind != InteriorKind.Settlement)
                {
                    var typeRow = AddRow(sec.transform, "TypeRow", 26f, 4f);
                    var profile = Profiles.ForRoom(dungeon);
                    for (int i = 0; i < profile.RoomTypes.Length; i++)
                    {
                        int typeId = i;   // capture for the closure
                        AddChoiceButton(typeRow.transform, profile.RoomTypes[i].Label, room.TypeId == typeId, () => SetType(lvl, room, typeId));
                    }
                }

                // Размер: [W-] W [W+]  ×  [H-] H [H+] — two nested BuildStepper rows inside one outer row,
                // same nesting precedent as the secret-passage «Эт./Ком.» steppers below (targetRow). Each
                // stepper clamps into RoomSizing's 1..MaxSide range and fires OnChanged, which runs
                // RevalidateAndRefresh → viewController.BeginCascade(), so the room resizes and the cascade
                // animates the whole floor to its re-settled positions.
                //
                // Task E (absorbing plan Task 8): gated OFF for a settlement BUILDING specifically
                // (TypeId == 1), not every settlement room. DungeonLayout.LinkNodeFor only takes the
                // footprint path when settlement && TypeId == 1 — a building's SizeW/SizeH is provably
                // dead there, since the footprint (not this stepper) drives its drawn fit and the fence.
                // A gate room falls through to DungeonProjection.EffectiveSize instead, which DOES read
                // SizeW/SizeH.
                //
                // AT HEAD IT IS DEAD FOR A GATE TOO, and more completely than before (Task 5). The gate's
                // EffectiveSize rect used to feed the road router's obstacle mask and, through the routed
                // segments, the FIT — so W+/H+ on a gate at least zoomed the town out. There is no router
                // now, the fit reads rooms + stored street cells only, and the one remaining consumer of a
                // gate node (SettlementFence) rasterizes a gate as a bare centre POINT regardless of its
                // W/H. So the stepper is inert for a gate as well. Left VISIBLE anyway, because whether to
                // hide it is the DM's call at the in-Editor checkpoint, not a decision to make here.
                if (dungeon == null || dungeon.Kind != InteriorKind.Settlement || room.TypeId != 1)
                {
                    var sizeRow = AddRow(sec.transform, "SizeRow", 22f, 4f);
                    var sizeCap = MakeText(sizeRow.transform, "Размер:", 10, ThemeRole.Mut, FontStyle.Normal, TextAnchor.MiddleLeft);
                    sizeCap.gameObject.AddComponent<LayoutElement>().preferredWidth = 48f;
                    sizeCap.raycastTarget = false;
                    BuildStepper(sizeRow.transform, "W", room.SizeW.ToString(),
                        () => ResizeRoom(room, -1, 0), () => ResizeRoom(room, 1, 0), true);
                    var sizeX = MakeText(sizeRow.transform, "×", 11, ThemeRole.Mut, FontStyle.Normal, TextAnchor.MiddleCenter);
                    sizeX.gameObject.AddComponent<LayoutElement>().preferredWidth = 12f;
                    sizeX.raycastTarget = false;
                    BuildStepper(sizeRow.transform, "H", room.SizeH.ToString(),
                        () => ResizeRoom(room, 0, -1), () => ResizeRoom(room, 0, 1), true);
                }
            }

            var titleField = BuildInputField(sec.transform, false, "Название комнаты");
            titleField.text = room.Title;
            titleField.onEndEdit.AddListener(v => { room.Title = v; OnChanged?.Invoke(); });

            var bodyField = BuildInputField(sec.transform, true, "Заметки: что здесь, ловушки, добыча…");
            bodyField.text = room.Body;
            bodyField.onEndEdit.AddListener(v => { room.Body = v; OnChanged?.Invoke(); });
        }

        // Singleton demote is silent (see class doc) — SetRoomType handles the auto-demote itself.
        void SetType(InteriorFloor lvl, Room room, int type)
        {
            DungeonOps.SetRoomType(lvl, room.Id, type);
            Rebuild();
            OnChanged?.Invoke();
        }

        // dw/dh are ±1 (or 0) nudges to SizeW/SizeH; RoomSizing.Clamp keeps the result in 1..MaxSide even
        // at the range edges (no explicit bounds check needed — mirrors StepFloor/StepRoom's own style).
        void ResizeRoom(Room room, int dw, int dh)
        {
            if (dw != 0) room.SizeW = RoomSizing.Clamp(room.SizeW + dw);
            if (dh != 0) room.SizeH = RoomSizing.Clamp(room.SizeH + dh);
            Rebuild();
            OnChanged?.Invoke();
        }

        // ── Превью здания ────────────────────────────────────────────────────────

        // Same image-extension filters PoiEditorScreen.IconFilters uses — this is the same "pick a
        // picture file" gesture, just landing in Room.Preview instead of PoiData.CustomIconBytes.
        static readonly ExtensionFilter[] PreviewImageFilters =
        {
            new ExtensionFilter("Images", "png", "jpg", "jpeg", "gif"),
        };

        // Settlement-building-only section (Task 11 of the settlements arc): an optional picture the DM
        // attaches to a building room, modelled on PoiEditorScreen's icon controls (OnPickIconClicked /
        // BuildIconRow, :246-255 / :578-609) — pick a file, shrink it, assign, notify. Callers gate this
        // on dungeon.Kind == Settlement && room.TypeId == 1 (buildings only; never gates or dungeons/
        // stand-alone buildings). Both edits below call Rebuild() (so the thumbnail/«Убрать» button
        // appear or disappear immediately in THIS panel) and OnChanged?.Invoke() (so the room-graph view's
        // per-card has-image indicator — Task 10 — gets rebuilt too; see DungeonEditorScreen.
        // RevalidateAndRefresh -> DungeonViewController.BeginCascade -> Refresh -> renderer.RebuildView).
        void BuildPreviewSection(Transform parent, Room room)
        {
            var sec = AddSection(parent, "PreviewSection");
            AddInfoText(sec.transform, "Превью здания", SoftMetrics.SmallSize, ThemeRole.Mut, FontStyle.Bold);

            if (room.Preview != null)
            {
                var tex = new Texture2D(2, 2);
                if (tex.LoadImage(room.Preview))
                {
                    var thumbGO = new GameObject("Thumb", typeof(RectTransform));
                    thumbGO.transform.SetParent(sec.transform, false);
                    var img = thumbGO.AddComponent<Image>();
                    img.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                    img.preserveAspect = true;
                    img.raycastTarget = false;
                    thumbGO.AddComponent<LayoutElement>().preferredHeight = 100f;
                }
            }

            AddFullWidthButton(sec.transform, "Добавить изображение", ThemeRole.Panel2, () => PickPreviewImage(room));

            if (room.Preview != null)
                AddFullWidthButton(sec.transform, "Убрать", ThemeRole.Danger, () =>
                {
                    room.Preview = null;
                    Rebuild();
                    OnChanged?.Invoke();
                });
        }

        // StandaloneFileBrowser.OpenFilePanel -> ImageImport.LoadAndShrink(path, 512) -> Room.Preview.
        // LoadAndShrink bounds the longest side to 512px so a 60-building town's saved images stay small
        // (spec §9) and re-encodes to PNG regardless of the source format. A null result (unreadable file,
        // undecodable image) is silently ignored per the brief — no assignment, no Rebuild/OnChanged, same
        // as a cancelled file-picker.
        void PickPreviewImage(Room room)
        {
            var paths = StandaloneFileBrowser.OpenFilePanel("Выбрать изображение", "", PreviewImageFilters, false);
            if (paths == null || paths.Length == 0 || string.IsNullOrEmpty(paths[0])) return;
            byte[] shrunk = ImageImport.LoadAndShrink(paths[0], 512);
            if (shrunk == null) return;
            room.Preview = shrunk;
            Rebuild();
            OnChanged?.Invoke();
        }

        // ── Пустышка (активно/пустышка) ─────────────────────────────────────────

        // Active-state addendum (Ц1.5 Task 6): appended after BuildPreviewSection for an active settlement
        // building. The handler ONLY flips IsDummy and calls OnChanged — same minimal shape as the
        // Title/Body onEndEdit handlers above (no local Rebuild(): OnChanged already reaches
        // RevalidateAndRefresh -> inspectorPanel.ShowRoom(selectedRoomId) -> Rebuild(), which redraws this
        // panel into the dummy's minimal view). Non-destructive: Title/Body/Preview are left untouched,
        // just hidden while the room is a dummy — toggling back restores them unchanged.
        void BuildDummyToggleSection(Transform parent, Room room)
        {
            var sec = AddSection(parent, "DummyToggleSection");
            // Ц2: an active building's own full interior, one level down. Same PRIMARY styling as
            // BuildBattleGridSection's «Боевая карта» below — the one other control in this panel that
            // opens a whole other screen — placed first/above the dummy toggle per the task brief
            // ("beside the Ц1.5 dummy toggle").
            AddFullWidthButton(sec.transform, "Карта здания", ThemeRole.Accent,
                               () => OnOpenBuildingRequested?.Invoke(room.Id),
                               labelRole: ThemeRole.AccentInk, height: 30f, fontSize: 13);
            AddFullWidthButton(sec.transform, "Сделать пустышкой", ThemeRole.Panel2, () =>
            {
                room.IsDummy = true;
                OnChanged?.Invoke();
            });
        }

        // Dummy-state minimal panel (Ц1.5 Task 6): a dummy is decorative filler, not authorable — callers
        // build ONLY this section instead of BuildRoomSection/BuildPreviewSection (no name/description/
        // preview controls). The toggle-back handler mirrors BuildDummyToggleSection's shape exactly.
        void BuildDummySection(Transform parent, Room room)
        {
            var sec = AddSection(parent, "DummySection");
            AddInfoText(sec.transform, "Пустышка — декоративное здание, игрок не взаимодействует", 11, ThemeRole.Mut, FontStyle.Italic);
            AddFullWidthButton(sec.transform, "Сделать активным", ThemeRole.Panel2, () =>
            {
                room.IsDummy = false;
                OnChanged?.Invoke();
            });
        }

        // ── Боевая карта ─────────────────────────────────────────────────────────

        // Own section — it used to be appended to СЕКРЕТНЫЕ ХОДЫ below, where it rendered directly beneath
        // «+ Секретный ход» and read as a secret-passage control. A battle map is a property of the ROOM
        // itself. Deliberately NOT gated by `locked` the way BuildRoomSection's type/size controls are:
        // battle maps are available on every floor, including a building's generated upper floors — unlike
        // room type/size they are never machine-maintained, so the structure lock does not apply to them.
        void BuildBattleGridSection(Transform parent, Room room)
        {
            var sec = AddSection(parent, "BattleGridSection");
            // PRIMARY styling (accent fill, AccentInk label, taller, larger type): this is the one control
            // in the inspector that opens a whole other screen, and as a plain Elev button it read as just
            // another minor action. Same accent the toolbar's active tab uses, so both themes follow along.
            AddFullWidthButton(sec.transform, "Боевая карта", ThemeRole.Accent,
                               () => OnOpenBattleGridRequested?.Invoke(room.Id),
                               labelRole: ThemeRole.AccentInk, height: 30f, fontSize: 13);
        }

        // ── Секретные ходы ───────────────────────────────────────────────────────

        // No InteriorFloor param needed — secret targets are resolved against dungeon.Floors directly
        // (SafeLevelIndex/StepFloor/StepRoom), not the current room's own level.
        void BuildSecretsSection(Transform parent, Room room)
        {
            var sec = AddSection(parent, "SecretsSection");
            AddInfoText(sec.transform, "Секретные ходы", SoftMetrics.SmallSize, ThemeRole.Mut, FontStyle.Bold);

            // Snapshot: BuildSecretRow only registers click callbacks during this loop, it never mutates
            // room.Portals while iterating — a defensive copy costs nothing and rules the concern out.
            foreach (var s in new List<Portal>(room.Portals))
                BuildSecretRow(sec.transform, room, s);

            AddFullWidthButton(sec.transform, "+ Секретный ход", ThemeRole.Panel2, () =>
            {
                DungeonOps.AddSecret(room);
                Rebuild();
                OnChanged?.Invoke();
            });
        }

        void BuildSecretRow(Transform parent, Room room, Portal s)
        {
            var row = AddSection(parent, "SecretRow", 4f, new RectOffset(6, 6, 4, 4));
            SoftUi.Plate(row.gameObject, ThemeRole.Panel2, SoftMetrics.SegmentRadius);

            var header = AddRow(row.transform, "Header", 24f, 4f);
            AddChoiceButton(header.transform, "Комната", s.Kind == PortalKind.SecretDoor,
                () => { s.Kind = PortalKind.SecretDoor; Rebuild(); OnChanged?.Invoke(); });
            AddChoiceButton(header.transform, "Выход", s.Kind == PortalKind.DungeonExit,
                () => { s.Kind = PortalKind.DungeonExit; Rebuild(); OnChanged?.Invoke(); });
            AddRemoveButton(header.transform, () => { DungeonOps.RemoveSecret(room, s); Rebuild(); OnChanged?.Invoke(); });

            if (s.Kind == PortalKind.SecretDoor)
            {
                var targetRow = AddRow(row.transform, "Target", 22f, 4f);
                bool floorEnabled = dungeon != null && dungeon.Floors.Count > 1;
                BuildStepper(targetRow.transform, "Эт.", FloorLabel(s), () => StepFloor(s, -1), () => StepFloor(s, 1), floorEnabled);
                bool roomEnabled = dungeon != null && dungeon.Floors.Count > 0 && dungeon.Floors[SafeLevelIndex(s)].Rooms.Count > 0;
                BuildStepper(targetRow.transform, "Ком.", RoomLabel(s), () => StepRoom(s, -1), () => StepRoom(s, 1), roomEnabled);
            }

            var biRow = AddRow(row.transform, "Bi", 22f, 0f);
            AddBoolToggle(biRow.transform, "Двусторонний", s.Bidirectional, v => { s.Bidirectional = v; Rebuild(); OnChanged?.Invoke(); });

            var labelField = BuildInputField(row.transform, false, "Подпись хода");
            labelField.text = s.Label;
            labelField.onEndEdit.AddListener(v => { s.Label = v; OnChanged?.Invoke(); });
        }

        // Target level, safely wrapped into 0..Floors.Count-1 even if serialized data drifted out of range.
        int SafeLevelIndex(Portal s)
        {
            if (dungeon == null || dungeon.Floors.Count == 0) return 0;
            int n = dungeon.Floors.Count;
            return ((s.TargetFloorIndex % n) + n) % n;
        }

        string FloorLabel(Portal s) =>
            dungeon != null && dungeon.Floors.Count > 0 ? $"Эт.{SafeLevelIndex(s) + 1}" : "-";

        // Invalid target (TargetRoomId not present on the target level) is shown, not hidden — the
        // validator already raises a hard error for it; the stepper still recovers it (jumps to the
        // list's first room) on the next click.
        string RoomLabel(Portal s)
        {
            if (dungeon == null || dungeon.Floors.Count == 0) return "-";
            var targetLvl = dungeon.Floors[SafeLevelIndex(s)];
            return targetLvl.GetRoom(s.TargetRoomId) != null ? s.TargetRoomId.ToString() : $"{s.TargetRoomId}⚠";
        }

        void StepFloor(Portal s, int dir)
        {
            if (dungeon == null || dungeon.Floors.Count == 0) return;
            int n = dungeon.Floors.Count;
            s.TargetFloorIndex = ((SafeLevelIndex(s) + dir) % n + n) % n;
            Rebuild();
            OnChanged?.Invoke();
        }

        void StepRoom(Portal s, int dir)
        {
            if (dungeon == null || dungeon.Floors.Count == 0) return;
            var targetLvl = dungeon.Floors[SafeLevelIndex(s)];
            if (targetLvl.Rooms.Count == 0) return;
            int idx = targetLvl.Rooms.FindIndex(r => r.Id == s.TargetRoomId);
            idx = idx < 0 ? 0 : ((idx + dir) % targetLvl.Rooms.Count + targetLvl.Rooms.Count) % targetLvl.Rooms.Count;
            s.TargetRoomId = targetLvl.Rooms[idx].Id;
            Rebuild();
            OnChanged?.Invoke();
        }

        // ── Коридоры ─────────────────────────────────────────────────────────────

        void BuildCorridorsSection(Transform parent, InteriorFloor lvl, Room room)
        {
            var sec = AddSection(parent, "CorridorsSection");
            AddInfoText(sec.transform, "Коридоры", SoftMetrics.SmallSize, ThemeRole.Mut, FontStyle.Bold);

            bool any = false;
            foreach (var c in lvl.Links)
            {
                if (c.RoomA != room.Id && c.RoomB != room.Id) continue;
                any = true;
                int otherId = c.RoomA == room.Id ? c.RoomB : c.RoomA;
                var row = AddRow(sec.transform, $"Corridor_{otherId}", 24f, 4f);
                var lbl = MakeText(row.transform, $"↔ Комната {otherId}", 11, ThemeRole.Txt, FontStyle.Normal, TextAnchor.MiddleLeft);
                lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                lbl.raycastTarget = false;
                AddRemoveButton(row.transform, () => { DungeonOps.RemoveCorridor(lvl, room.Id, otherId); Rebuild(); OnChanged?.Invoke(); });
            }
            if (!any) AddInfoText(sec.transform, "Нет коридоров", 11, ThemeRole.Mut, FontStyle.Italic);
        }

        // ── Поселение (композиция) ──────────────────────────────────────────────

        // Ц1.5 Task 7 / Task E (size-and-frontage-streets plan, absorbing plan Task 8): the DM's
        // settlement composition, edited with nothing selected (the section acts on the whole town, not
        // a room) and only shown for Kind==Settlement (see the isSettlementBuilding-style gate in
        // Rebuild()). Writes ONLY floor.SettlementParams — no Rebuild-triggering regeneration and no
        // Authored flag (DungeonOps.HasAuthoredContent never looks at SettlementParams), matching
        // BuildDummyToggleSection's "OnChanged only" shape above. «Сгенерировать заново»
        // (DungeonEditorScreen.DoRegenerateSettlement) reads these same stored values (Size, HasWall,
        // ActiveBuildings), so a DM who dials any of them in before regenerating gets it honoured —
        // DungeonEditorScreen.HasWallForCurrent already reads SettlementParams.HasWall, so the wall
        // toggle below needs no further wiring there.
        //
        // A SIZE CLASS, NOT A COUNT (v11), now a 3-WAY CHOICE (Task E) rather than a ◄►-stepped word —
        // the same AddChoiceButton row the room-type picker uses (TypeRow, above), because a size class
        // has exactly three values and a picker shows its state at a glance instead of asking the DM to
        // step through it blind. SettlementSizing.GuaranteedMinBuildings is now MEASURED (Task D: 200
        // fixed seeds per size, floor(0.9 x observed minimum) over the real generation path — see
        // SettlementSizing's own class doc) and is shown below in the active-count caption: it was kept
        // out of the UI pre-Task-D only because it was unproven (a Large town then achieved 61..94
        // against a declared minimum of 90); that reason is gone now that a Large town measures
        // 98..151, median 120, against a declared guarantee of 88.
        /// <summary>How many BUILDINGS this floor has. TypeId 1 only: gates (TypeId 0) are rooms too and must
        /// not inflate the active-buildings cap.</summary>
        static int BuildingCount(InteriorFloor lvl)
        {
            if (lvl == null) return 0;
            int n = 0;
            foreach (var r in lvl.Rooms) if (r != null && r.TypeId == 1) n++;
            return n;
        }

        void BuildSettlementCompositionSection(Transform parent, InteriorFloor lvl)
        {
            if (lvl.SettlementParams == null)
                lvl.SettlementParams = new SettlementParams { Size = SettlementSize.Medium, ActiveBuildings = 3 };
            var sp = lvl.SettlementParams;

            // Task E: a save from before this task can carry an ActiveBuildings above the size's
            // measured guarantee (the pre-Task-E stepper clamped to the higher, unreliable
            // TargetBuildings instead). Bring it into range on display so the row never shows a
            // value above its own «макс.» caption before the DM has touched the stepper even once.
            // Maintainer's note: this silently rewrites floor.SettlementParams from a RENDER path
            // (Rebuild(), not a user action) and deliberately does NOT call OnChanged — same
            // "OnChanged only fires after a commit" contract the rest of this panel follows, and
            // there is no new commit here, just a value coming back into its own declared range.
            //
            // Task 6 (settlement brushes): the cap is now Max(table, actual) — a FLOOR, never a ceiling
            // (SettlementSizing.ActiveBuildingsCap's own doc). lastBuildingCount is refreshed here, before
            // any control below is (re)built, so CommitActiveBuildingsTyped/SetSettlementSize/
            // StepActiveBuildings — which have no floor in scope — always read this stroke's real count.
            int buildingCount = BuildingCount(lvl);
            lastBuildingCount = buildingCount;
            int guarantee = SettlementSizing.ActiveBuildingsCap(sp.Size, buildingCount);
            if (sp.ActiveBuildings > guarantee) sp.ActiveBuildings = guarantee;

            var sec = AddSection(parent, "SettlementSection");
            AddInfoText(sec.transform, "Поселение", SoftMetrics.SmallSize, ThemeRole.Mut, FontStyle.Bold);

            AddInfoText(sec.transform, "Размер города", 11, ThemeRole.Mut, FontStyle.Normal);
            var sizeRow = AddRow(sec.transform, "SizeChoiceRow", 26f, 4f);
            var sizes = new[] { SettlementSize.Small, SettlementSize.Medium, SettlementSize.Large };
            foreach (var size in sizes)
                AddChoiceButton(sizeRow.transform, SettlementSizing.Label(size), sp.Size == size, () => SetSettlementSize(sp, size));
            AddInfoText(sec.transform, $"≈ {SettlementSizing.TargetBuildings(sp.Size)} зданий",
                10, ThemeRole.Mut, FontStyle.Italic);

            // Defect fix: AddBoolToggle's LayoutElement only sets flexibleWidth (no height) — its ONE
            // other call site (BuildSecretRow's "Bi" row, above) always parents it into an AddRow of
            // fixed height, which is where its height comes from. Parented straight into this section's
            // VerticalLayoutGroup (childControlHeight=true, childForceExpandHeight=false) it rendered as
            // a zero-height, unclickable strip. Same "Bi" row recipe (22f, 0f spacing) fixes it here.
            var wallRow = AddRow(sec.transform, "WallRow", 22f, 0f);
            AddBoolToggle(wallRow.transform, "Со стеной", sp.HasWall, v => { sp.HasWall = v; Rebuild(); OnChanged?.Invoke(); });

            // The honest active row: the caption states the size's MEASURED cap, and every path into
            // ActiveBuildings — arrows AND typed entry — refuses to go above it (`guarantee`, computed
            // once above, is the exact same expression the caption shows, so the two can never drift).
            BuildActiveBuildingsRow(sec.transform, sp, guarantee);

            // The ACHIEVED count for the town actually open right now — a readout, not an input, so it
            // is counted straight off lvl.Rooms rather than trusted from ActiveBuildings/TargetBuildings
            // (both of those are generation INPUTS, not what generation produced). Task 6: this is the exact
            // same count BuildingCount(lvl) computed above (nothing between the two touches lvl.Rooms), so it
            // now reuses that local instead of a second hand-rolled loop — the brief's own reason for adding
            // BuildingCount ("so the sites cannot drift apart") applies here too.
            AddInfoText(sec.transform, $"в городе {buildingCount} зданий", 10, ThemeRole.Mut, FontStyle.Italic);
        }

        // A labelled ◄ [typed field] ► row for the active-buildings count. Same caption-flexibleWidth /
        // AddStepBtn recipe BuildStepper uses, but the middle value is now an editable field instead of
        // a static label, so the DM can type an exact number (DM request) as well as nudge it with the
        // arrows. The field itself is built with BuildInputField — the SAME recipe the room Title/Body
        // editors above (:221-227) use (Image bg + Text + Placeholder + onEndEdit commit) — just narrowed
        // from BuildInputField's default flexibleWidth=1f to a fixed 64px column so it drops into the row
        // where BuildCompositionStepperRow's old static value label used to sit.
        void BuildActiveBuildingsRow(Transform parent, SettlementParams sp, int guarantee)
        {
            var row = AddRow(parent, "ActiveRow", 22f, 4f);
            var capLbl = MakeText(row.transform, $"Из них активных (макс. {guarantee})", 11, ThemeRole.Txt, FontStyle.Normal, TextAnchor.MiddleLeft);
            capLbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            capLbl.raycastTarget = false;
            AddStepBtn(row.transform, "◄", () => StepActiveBuildings(sp, -1), true);

            var field = BuildInputField(row.transform, false, "");
            var fieldLayout = field.GetComponent<LayoutElement>();
            fieldLayout.flexibleWidth = 0f;
            fieldLayout.preferredWidth = 64f;
            // Centred (DM request): this field shows a single number in a narrow fixed-width column, the
            // same presentation BuildStepper's centred valTxt uses for a stepper's value elsewhere in this
            // panel — a left-top anchor reads oddly for a short number in a box this size. BuildInputField's
            // own default (UpperLeft) is left alone since it is shared with the room Title/Body/label text
            // fields, which want left-aligned prose, not a number.
            field.textComponent.alignment = TextAnchor.MiddleCenter;
            field.text = sp.ActiveBuildings.ToString();
            field.onEndEdit.AddListener(v => CommitActiveBuildingsTyped(sp, v));

            AddStepBtn(row.transform, "►", () => StepActiveBuildings(sp, 1), true);
        }

        // Typed-entry commit: parses on end-edit and clamps into the same 0..guarantee range
        // StepActiveBuildings enforces, reading the same SettlementSizing.ActiveBuildingsCap
        // expression the caption shows — the shown cap and the enforced cap can never drift. Unparseable
        // or empty input leaves sp.ActiveBuildings untouched (restores, doesn't zero). Parses as a long
        // (not int) so an oversized paste like "99999999999999" still clamps down to the size's
        // guarantee instead of overflowing int.TryParse into "unparseable" and wrongly restoring the old
        // value. Either way this ends in the exact Rebuild()+OnChanged shape StepActiveBuildings already
        // uses — Rebuild() is also what redraws the field back to whatever the canonical value now is
        // (same "InputField commits on onEndEdit, so a rebuild never loses a pending edit" contract the
        // class doc states).
        //
        // committingActiveBuildings is defensive re-entrancy insurance, not a fix for a confirmed bug:
        // tracing InputField's own commit path shows DeactivateInputField() sets m_AllowInput = false
        // BEFORE invoking SendOnEndEdit(), so the deferred Destroy() this method triggers (via Rebuild())
        // hits that same guard on its own later OnDisable → DeactivateInputField and does not re-fire
        // onEndEdit through this specific path. The latch stays anyway as cheap insurance against any
        // OTHER synchronous re-entrant call Rebuild()/OnChanged might one day trigger, and is wrapped in
        // try/finally so a throw from either can never leave it stuck true — an unreleased latch would
        // silently freeze the field: keystrokes still register, but every commit returns early at the
        // guard and never writes sp.ActiveBuildings or redraws again for the rest of the session.
        void CommitActiveBuildingsTyped(SettlementParams sp, string typed)
        {
            if (committingActiveBuildings) return;
            committingActiveBuildings = true;
            try
            {
                long parsed;
                if (long.TryParse(typed, out parsed))
                {
                    long cap = SettlementSizing.ActiveBuildingsCap(sp.Size, lastBuildingCount);
                    long clamped = parsed < 0 ? 0 : (parsed > cap ? cap : parsed);
                    sp.ActiveBuildings = (int)clamped;
                }
                Rebuild();
                OnChanged?.Invoke();
            }
            finally
            {
                committingActiveBuildings = false;
            }
        }

        // Task E: choice-button handler for the 3-way size picker. Unlike the old StepSize's ±1 nudge,
        // there is no "current index" to step from — the DM taps the class they want, so this sets
        // sp.Size outright. Clamps ActiveBuildings to the NEW size's cap (Task 6: Max(table, actual) —
        // lastBuildingCount is the floor's real count, unaffected by the size change itself): a resized town
        // cannot promise more active buildings than every seed at that size can actually deliver, but a town
        // that already has more than the new size's table promise keeps them all active.
        void SetSettlementSize(SettlementParams sp, SettlementSize size)
        {
            sp.Size = size;
            int cap = SettlementSizing.ActiveBuildingsCap(size, lastBuildingCount);
            if (sp.ActiveBuildings > cap) sp.ActiveBuildings = cap;
            Rebuild();
            OnChanged?.Invoke();
        }

        // Clamped 0..ActiveBuildingsCap (Task 6; was 0..GuaranteedMinBuildings, and before Task E,
        // 0..TargetBuildings) — every seed at this size delivers at least the table's floor of
        // active-eligible buildings, and a town the DM has painted past it can go higher still, so the
        // stepper can no longer author a count the town cannot actually back. Still can't go negative
        // (SettlementGenerator already floors a negative ActiveBuildings to 0 defensively, but the stepper
        // itself should never author an out-of-range value in the first place).
        void StepActiveBuildings(SettlementParams sp, int dir)
        {
            sp.ActiveBuildings = Mathf.Clamp(sp.ActiveBuildings + dir, 0, SettlementSizing.ActiveBuildingsCap(sp.Size, lastBuildingCount));
            Rebuild();
            OnChanged?.Invoke();
        }

        // ── Проверки ─────────────────────────────────────────────────────────────

        void BuildValidationSection(Transform parent)
        {
            var sec = AddSection(parent, "ValidationSection");
            AddInfoText(sec.transform, "Проверки", SoftMetrics.SmallSize, ThemeRole.Mut, FontStyle.Bold);

            int curLvl = currentLevelIndex != null ? currentLevelIndex() : -1;
            var relevant = lastIssues.FindAll(i => i.LevelIndex == curLvl);
            if (relevant.Count == 0)
                AddInfoText(sec.transform, "Проверки пройдены", 11, ThemeRole.Mut, FontStyle.Italic);
            else
                foreach (var issue in relevant)
                {
                    var role = issue.Severity == IssueSeverity.Error ? ThemeRole.Danger : ThemeRole.Mut;
                    string prefix = issue.Severity == IssueSeverity.Error ? "⚠ " : "• ";
                    AddInfoText(sec.transform, prefix + issue.Message, 11, role, FontStyle.Normal);
                }
        }

        // ── Small builder primitives (self-contained, mirrors DungeonEditorScreen/DungeonViewController) ──

        void BuildScroll()
        {
            var scrollGO = new GameObject("Scroll", typeof(RectTransform));
            scrollGO.transform.SetParent(transform, false);
            Stretch(scrollGO.GetComponent<RectTransform>());
            var scroll = scrollGO.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 30f;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            var viewportGO = new GameObject("Viewport", typeof(RectTransform));
            viewportGO.transform.SetParent(scrollGO.transform, false);
            viewportGO.AddComponent<RectMask2D>();
            var vpImg = viewportGO.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0f);
            Stretch(viewportGO.GetComponent<RectTransform>());
            scroll.viewport = viewportGO.GetComponent<RectTransform>();

            var contentGO = new GameObject("Content", typeof(RectTransform));
            contentGO.transform.SetParent(viewportGO.transform, false);
            var vlg = contentGO.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;                          // e21: инспектор 320, отступ 16
            vlg.padding = new RectOffset(16, 16, 16, 16);
            vlg.childControlWidth = true; vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true; vlg.childForceExpandHeight = false;
            contentGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            content = contentGO.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            content.anchoredPosition = Vector2.zero;
            scroll.content = content;
        }

        // A vertical block (caption + rows) that stretches to full sidebar width; height is
        // content-driven (sum of its own children), matching the old BuildKeySidebar row recipe.
        VerticalLayoutGroup AddSection(Transform parent, string name, float spacing = 4f, RectOffset padding = null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var vlg = go.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.padding = padding ?? new RectOffset(0, 0, 0, 0);
            vlg.childControlWidth = true; vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true; vlg.childForceExpandHeight = false;
            return vlg;
        }

        // A single horizontal row of fixed height. childControlWidth=true + per-child LayoutElement
        // (fixed preferredWidth or flexibleWidth) mirrors the old BuildKeyRow header recipe — the one
        // proven way in this codebase to mix fixed-width controls with a width that fills remaining space.
        RectTransform AddRow(Transform parent, string name, float height, float spacing)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childControlWidth = true; hlg.childForceExpandWidth = false;
            hlg.childControlHeight = true; hlg.childForceExpandHeight = true;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            go.AddComponent<LayoutElement>().preferredHeight = height;
            return go.GetComponent<RectTransform>();
        }

        // Auto-height informational text (caption/hint/validation line) — no LayoutElement.preferredHeight
        // so the row's own ancestor VerticalLayoutGroup(childControlHeight=true) measures it from its
        // wrapped content, same idiom as ConfirmDialog's message Body text.
        Text AddInfoText(Transform parent, string message, int size, ThemeRole role, FontStyle style)
        {
            var t = MakeText(parent, message, size, role, style, TextAnchor.UpperLeft);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.raycastTarget = false;
            return t;
        }

        void AddDivider(Transform parent)
        {
            var go = new GameObject("Divider", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Border);
            img.raycastTarget = false;
            go.AddComponent<LayoutElement>().preferredHeight = 1f;
        }

        // Shares remaining row width equally with sibling choice buttons (flexibleWidth=1) — used for
        // both the 3-way type row and the 2-way secret-kind toggle.
        void AddChoiceButton(Transform parent, string label, bool active, System.Action onClick)
        {
            var go = new GameObject($"Choice_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            SoftUi.Plate(go, active ? ThemeRole.Selected : ThemeRole.Panel2, SoftMetrics.SegmentRadius);
            go.AddComponent<LayoutElement>().flexibleWidth = 1f;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick());
            var lbl = MakeText(go.transform, label, 12, active ? ThemeRole.OnSelected : ThemeRole.Txt, FontStyle.Bold, TextAnchor.MiddleCenter);
            Stretch(lbl.rectTransform); lbl.raycastTarget = false;
        }

        void AddRemoveButton(Transform parent, System.Action onClick)
        {
            var go = new GameObject("Remove");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            SoftUi.Plate(go, ThemeRole.Danger, 6);
            ThemeService.Tag(img, ThemeRole.Danger, 0.15f);
            go.AddComponent<LayoutElement>().preferredWidth = 22f;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick());
            var lbl = MakeText(go.transform, "✕", 12, ThemeRole.Danger, FontStyle.Bold, TextAnchor.MiddleCenter);
            Stretch(lbl.rectTransform); lbl.raycastTarget = false;
        }

        /// <summary>A full-width button. The label role, height and font size are parameters so a PRIMARY
        /// button can be built from the same recipe as a secondary one: an accent fill needs
        /// ThemeRole.AccentInk text (dark on gold in the dark theme, white on indigo in the light one),
        /// because the default Txt colour is unreadable on an accent background in both themes.</summary>
        void AddFullWidthButton(Transform parent, string label, ThemeRole bgRole, System.Action onClick,
                                ThemeRole labelRole = ThemeRole.Txt, float height = 32f, int fontSize = 13)
        {
            // rw-btn (e21): скругление 10; обычная — Panel2, главная — Accent с тёмной надписью,
            // опасная — Danger с белой (AccentInk читается и на ней во всех трёх темах).
            if (bgRole == ThemeRole.Panel2) bgRole = ThemeRole.Panel2;
            if ((bgRole == ThemeRole.Accent || bgRole == ThemeRole.Danger) && labelRole == ThemeRole.Txt) labelRole = ThemeRole.AccentInk;
            var go = new GameObject($"Btn_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            SoftUi.Plate(go, bgRole, SoftMetrics.ControlRadius);
            go.AddComponent<LayoutElement>().preferredHeight = height;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick());
            var lbl = MakeText(go.transform, label, fontSize, labelRole, FontStyle.Bold, TextAnchor.MiddleCenter);
            Stretch(lbl.rectTransform); lbl.raycastTarget = false;
        }

        void AddBoolToggle(Transform parent, string label, bool value, System.Action<bool> onToggle)
        {
            var go = new GameObject($"Bool_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            SoftUi.Plate(go, value ? ThemeRole.Selected : ThemeRole.Panel2, SoftMetrics.SegmentRadius);
            go.AddComponent<LayoutElement>().flexibleWidth = 1f;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onToggle(!value));
            var lbl = MakeText(go.transform, $"{(value ? "✓" : "✗")} {label}", 12,
                value ? ThemeRole.OnSelected : ThemeRole.Txt, FontStyle.Normal, TextAnchor.MiddleCenter);
            Stretch(lbl.rectTransform); lbl.raycastTarget = false;
        }

        // ◄ value ► stepper (used for the secret-passage floor/room targets — simpler and more robust
        // than a Dropdown per the task brief). `interactable` disables both arrow buttons (e.g. only one
        // floor exists, or the target floor has zero rooms) without hiding the row.
        void BuildStepper(Transform parent, string caption, string valueLabel, System.Action onPrev, System.Action onNext, bool interactable)
        {
            var row = AddRow(parent, $"Step_{caption}", 20f, 2f);
            var capLbl = MakeText(row.transform, caption, 10, ThemeRole.Mut, FontStyle.Normal, TextAnchor.MiddleLeft);
            capLbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 24f;
            capLbl.raycastTarget = false;
            AddStepBtn(row.transform, "◄", onPrev, interactable);
            var valTxt = MakeText(row.transform, valueLabel, 11, ThemeRole.Txt, FontStyle.Bold, TextAnchor.MiddleCenter);
            valTxt.gameObject.AddComponent<LayoutElement>().preferredWidth = 40f;
            valTxt.raycastTarget = false;
            AddStepBtn(row.transform, "►", onNext, interactable);
        }

        void AddStepBtn(Transform parent, string label, System.Action onClick, bool interactable)
        {
            var go = new GameObject($"Step_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            SoftUi.Plate(go, ThemeRole.Panel2, 6);
            go.AddComponent<LayoutElement>().preferredWidth = 22f;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.interactable = interactable;
            btn.onClick.AddListener(() => onClick());
            var lbl = MakeText(go.transform, label, 11, ThemeRole.Txt, FontStyle.Bold, TextAnchor.MiddleCenter);
            Stretch(lbl.rectTransform); lbl.raycastTarget = false;
        }

        /// <summary>Self-contained InputField builder — copied from the pre-Task-1 DungeonEditorScreen's
        /// BuildInputField (removed in Task 1's gut) since this panel needs the same recipe.</summary>
        InputField BuildInputField(Transform parent, bool multiline, string placeholder)
        {
            var go = new GameObject("InputField");
            go.transform.SetParent(parent, false);
            var bg = go.AddComponent<Image>();
            SoftUi.Plate(go, ThemeRole.Panel2, SoftMetrics.ControlRadius);
            var field = go.AddComponent<InputField>();
            field.transition = Selectable.Transition.None;
            field.targetGraphic = bg;
            field.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;

            var anchor = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            var text = MakeText(go.transform, "", SoftMetrics.SmallSize, ThemeRole.Txt, FontStyle.Normal, anchor);
            text.supportRichText = false;
            if (multiline) text.horizontalOverflow = HorizontalWrapMode.Wrap;
            var textRect = text.rectTransform;
            Stretch(textRect);
            textRect.offsetMin = new Vector2(10f, 6f);
            textRect.offsetMax = new Vector2(-10f, -6f);
            field.textComponent = text;

            var ph = MakeText(go.transform, placeholder, SoftMetrics.SmallSize, ThemeRole.Mut, FontStyle.Normal, anchor);
            var phRect = ph.rectTransform;
            Stretch(phRect);
            phRect.offsetMin = new Vector2(10f, 6f);
            phRect.offsetMax = new Vector2(-10f, -6f);
            field.placeholder = ph;

            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = multiline ? 70f : 32f;
            le.flexibleWidth = 1f;
            return field;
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
