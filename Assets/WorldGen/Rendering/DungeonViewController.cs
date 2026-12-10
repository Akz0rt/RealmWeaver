using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using WorldGen.Generation;
using WorldGen.Notes.Rendering;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Owns ALL dungeon-floor editing mechanics: binding, selection, link mode, drag, delete/add, and the
    /// animated cascade. Draws NOTHING — it delegates every visual to an IDungeonRenderer, which the host
    /// installs through SetRenderer (spec R5).
    ///
    /// THE REAL SPLIT (arc C.1). There is no Граф/Изо toggle — that iso renderer was built and dropped in
    /// sub-project 3. The two renderers that exist are chosen by what is being EDITED, not by a view switch,
    /// and a given bind only ever has one right answer: DungeonFlatRenderer draws dungeons and building
    /// interiors as the flat schematic; SettlementVolumeRenderer draws settlements as the 2.5D volumetric
    /// tile view. The host only INSTALLS both (SetRenderers); the Kind-gate itself lives here, in
    /// RendererForKind, so no caller has to remember which interior gets which view.
    ///
    /// The key move that makes one controller drive both: pointer input is resolved down to an AREA-LOCAL
    /// point against the active renderer's own RectTransform, and the renderer maps that point to a room id /
    /// normalized position in ITS OWN coordinate space (IDungeonRenderer.HitRoomId / TryAreaToNorm — Task 6).
    /// The flat renderer does that in DungeonProjection TILE space; the volumetric one inverts the same
    /// projection down to a building-lattice CELL and snaps to it. Neither needs a second editing code path
    /// here, which is exactly why the mapping was pushed behind the interface.
    ///
    /// Sits on the same GameObject hierarchy as before (a child of DungeonEditorScreen.MapArea) and
    /// carries the same rect gotcha: never read a rect at Bind time (it is {0,0} pre-activation) —
    /// ResolveProjection is retried from LateUpdate until it succeeds.
    /// </summary>
    public class DungeonViewController : MonoBehaviour,
        IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public System.Action<int> OnRoomSelected;   // fires with a room id, or 0 when selection clears
        public System.Action<int> OnRoomDoubleClicked;  // fires with a room id — opens its battle map
        public System.Action OnGraphMutated;        // fires after add/delete/link/drag-end (structural change)
        public System.Action<int> OnJumpToLevel;    // fires with a target level index (badge click)
        // Fires when the room positions have reached their FINAL resting values — either at the end of the
        // animation (Update's completion branch) or immediately from BeginCascade's !anyMoved early return.
        // The host uses it to re-run VALIDATION only: between BeginCascade and this callback the rooms are
        // deliberately rolled back to their pre-settle start positions so they can be animated, so anything
        // that inspects geometry in that window sees a state that is about to be thrown away. Must NOT be
        // wired to anything that mutates the graph or calls BeginCascade again — that would re-enter and loop.
        // BeginCascade's `if (cascading) LandRunningCascade` guard does NOT cover that case and is not meant
        // to: both paths that raise this callback clear `cascading` BEFORE invoking it, so a BeginCascade from
        // here sees no running cascade, starts a fresh one, and raises this callback again. The guard covers
        // the OTHER re-entry — an ordinary edit landing mid-animation (see BeginCascade's own doc).
        public System.Action OnCascadeSettled;
        // Fires whenever «+ Здание» placement mode arms/disarms (Task 8b). The host uses it ONLY to repaint
        // the toolbar button (active look + «Отмена (Esc)» label) — exactly PoiManager.OnPlacementArmedChanged's
        // role on the world map. Must not mutate the graph: DisarmPlacement raises it from inside the commit
        // path, one line before the room is created.
        public System.Action<bool> OnPlacementArmedChanged;

        public int SelectedRoomId { get; private set; }
        public bool LinkMode { get; private set; }
        /// <summary>True while «+ Здание» is armed and the next click on a free tile will create a building
        /// there (Task 8b). Transient UI state — never stored, never serialized, never saved.</summary>
        public bool PlacementArmed { get; private set; }
        /// <summary>Which brush is armed, if any (DM findings ·1, ·7, ·8). A SIBLING of PlacementArmed rather
        /// than a replacement: arming either disarms the other, and they never coexist. Folding them into one
        /// mode would be tidier and would touch far more of a layer the offline harness cannot compile.</summary>
        public enum SettlementBrush { None, Building, Road, Erase }
        public SettlementBrush ActiveBrush { get; private set; } = SettlementBrush.None;
        public System.Action<SettlementBrush> OnActiveBrushChanged;

        readonly SettlementUndo undo = new SettlementUndo();
        List<(int i, int j)> strokeCells;    // non-null only between OnBeginDrag and OnEndDrag of a brush stroke
        (int i, int j) strokeLastCell;
        // ── Eraser live preview (Task 8) ────────────────────────────────────────────────────────────────────
        // A SCRATCH CLONE of the floor, live only for the duration an Erase stroke — never the real floor, and
        // never written back. Erase refuses SEQUENTIALLY (CanErase re-asked after every removal), so the
        // preview cannot be "the cells the stroke covered": two cells that are each safe alone can be fatal
        // together, and a preview built from the raw stroke would promise removals the release then refuses.
        // The honest construction instead runs Erase on THIS clone one new cell at a time and previews exactly
        // the cells it actually removed — erasePreview. Task 7 made Erase honour gesture order precisely so
        // this incremental run and OnEndDrag's release-time batch (SettlementBrushOps.Erase(lvlE, strokeCells))
        // are the SAME computation; without that, the preview and the commit could disagree.
        // Non-null only between OnBeginDrag and OnEndDrag of an ERASE stroke specifically — null for every
        // other brush, exactly like strokeCells' own non-null window but narrower (Building/Road strokes never
        // touch either field). Cleared everywhere strokeCells is cleared (SetBrush, OnEndDrag's brush branch).
        InteriorFloor eraseScratch;
        List<(int i, int j)> erasePreview;
        // ── Deferred erase confirm (Task 9) ─────────────────────────────────────────────────────────────────
        // True from the moment an erase-confirm dialog is shown (DabBrush's one-cell gate, or OnEndDrag's
        // whole-stroke gate) until ResolveEraseConfirm's callback resolves it — unconditionally false again on
        // EITHER answer. Freezes UpdatePlacement ENTIRELY while true (see its own doc): the undo snapshot the
        // dialog is deciding the fate of is already on the stack (pushed either right before the dialog, or
        // earlier at OnBeginDrag), and strokeCells/eraseScratch are already nulled for the callback's own
        // capture — so without this, Ctrl+Z's gate below (`strokeCells == null`) is satisfied the moment the
        // dialog appears, and a Ctrl+Z pressed while it is still up would pop that exact pending snapshot with
        // nothing yet committed to undo. The later commit would then land with NO snapshot behind it, silently
        // breaking the DM's next real Ctrl+Z. Pointer input cannot start a second stroke either way —
        // ConfirmDialog's own doc: "a click-swallowing backdrop that does NOT dismiss on outside-click", built
        // as a full-screen Image + Button on the topmost canvas (sortingOrder 32000), so it is a raycast target
        // over the WHOLE screen and no click reaches this controller's hit-plate while it stands — but the
        // keyboard shortcuts UpdatePlacement reads directly (Ctrl+Z, Esc) go through no raycasting at all, so
        // this field is what actually closes that gap.
        //
        // ASSUMES ConfirmDialog.Show is never called a SECOND time while this is true: BuildBase destroys the
        // PRIOR dialog's GameObject without ever invoking its callback, so a second Show here would leave this
        // flag stuck true forever. Nothing in this class calls Show except the two erase-confirm sites, and
        // both are gated on this same flag (DabBrush's own early check; OnEndDrag's brush arm can only run once
        // per gesture and the pointer block above keeps a second gesture from starting), so that case does not
        // arise today.
        bool eraseConfirmPending;
        /// <summary>True between BeginCascade and OnCascadeSettled — i.e. while the rooms are animating and
        /// their positions are deliberately NOT the settled ones. A host that reads room geometry (the shaft
        /// check is the only such rule today) must wait for OnCascadeSettled instead of reading it now.</summary>
        public bool Cascading => cascading;

        InteriorData dungeon;
        int levelIndex;
        InteriorFloor boundLevel;   // last-bound level OBJECT (not just index) — see Bind's sameBinding check
        Font font;
        IDungeonRenderer renderer;
        // The two renderers the host installs once (SetRenderers, Task 8). The ACTIVE one is `renderer` above
        // and is re-picked from the bound interior's Kind on every Bind — there is no user-facing view toggle.
        // Both may be null in a host that installs only one (SetRenderer still works standalone).
        IDungeonRenderer flatRenderer;
        IDungeonRenderer volumeRenderer;
        int pendingLinkId;

        // ── The pending fit, and WHAT IT COSTS TO APPLY (Task B4 review fix) ────────────────────────────────
        // ONE field, not a bool plus a "needs a rebuild" companion, and that is the point: two bools can latch
        // out of step — clear the first without the second and every later resize silently takes the expensive
        // path again for the rest of the session, restoring the very defect this enum exists to remove. With a
        // single value the stale state is unrepresentable.
        //
        //   Rebuild   — the CONTENT changed (a bind, a renderer swap, «+ Здание», a containment overflow), so
        //               the fit must be applied through Refresh: a new graph, a new fit, a full RebuildView.
        //   FromCache — only the RECT changed (a window/dock resize). The drawn layout is still exactly right;
        //               only the SCALE is wrong. Resolve the projection and repaint the renderer's own cached
        //               level+graph through IDungeonRenderer.SetProjection, routing NOTHING. See LateUpdate.
        //
        // Rebuild always wins a race: a resize arriving while a Rebuild is pending must not downgrade it (the
        // content really did change), which is why OnRectTransformDimensionsChange only writes over None.
        enum PendingFit { None, FromCache, Rebuild }
        PendingFit pendingFit;
        // The bounds the LIVE projection was actually fitted to — written only where a fit is APPLIED, so it
        // can never describe a fit that ResolveProjection refused (a {0,0} rect). RefitIfContentOverflows
        // compares the freshly drawn extent against these; see its doc for why containment, and not mutation,
        // is what re-arms the fit.
        (float minX, float minY, float maxX, float maxY) fittedBounds;
        bool hasFittedBounds;
        int draggingRoomId;
        // The room the current settle should treat as the "just-moved" one: the last room the DM dragged
        // (OnEndDrag) or a freshly added room (AddRoomAtCenter). For a BUILDING it's the room BeginCascade
        // nudges off overlaps; for a DUNGEON it's the leash/Separate anchor. Held here because OnEndDrag has
        // already cleared draggingRoomId by the time OnGraphMutated → BeginCascade runs.
        int lastAnchorRoomId;

        // ── Footprint-drag state (Task 7) ───────────────────────────────────────────────────────────────────
        // A settlement drag TRANSLATES A FOOTPRINT by a whole number of cells; it does not move a point. These
        // three fields are the gesture's whole memory, written together in OnBeginDrag and cleared together in
        // OnEndDrag. All three are assigned unconditionally at the start of every OnBeginDrag rather than
        // relying on their declared defaults — this repo's recorded gotcha is that Unity scene deserialization
        // silently overrides C# field initializers, and a stale `true` here would translate the WRONG room.
        //
        // WHY THE ORIGIN IS SNAPSHOT AND THE DELTA IS ABSOLUTE (measured from the press, never from the last
        // sample). A rejected translation must not accumulate: with an incremental delta a building that stalls
        // against an obstacle would still be "moving" in the controller's book, and would resume from the wrong
        // offset once past it — or, worse, drift a cell every time a sample was refused. Measuring every sample
        // against the ORIGINAL footprint and the ORIGINAL press cell makes the proposed position a pure
        // function of where the cursor is now, so a building stalls at an obstacle, and the moment the cursor
        // clears it the building jumps to exactly the offset the cursor is at. That is also what makes the
        // gesture idempotent: OnEndDrag can re-evaluate the same expression on the release point and either
        // change nothing or apply the one translation the last OnDrag sample had not yet seen.
        bool dragFootprint;                          // this gesture translates cells, not a point
        (int i, int j) dragAnchorCell;               // the lattice cell the press landed in
        List<(int i, int j)> dragOriginCells;        // the dragged room's footprint AT THE PRESS
        // The delta already applied to the model, so a sample that resolves to the same cell delta (the common
        // case — a cell is ~4 tiles wide, so most pointer moves stay inside one) skips the verdict, the write
        // and the whole tile-grid rebuild. NOT updated on a rejection, deliberately: the model still holds the
        // last ACCEPTED delta, and that is what this must keep describing.
        (int i, int j) dragAppliedDelta;

        // The road the drag WOULD carve, recomputed every sample from the floor's UNTOUCHED stored streets.
        // Null except during a settlement footprint drag. Never written to the floor — see OnEndDrag, which
        // commits through CommitSettlementStreets instead.
        System.Collections.Generic.List<(int i, int j)> dragStreetPreview;

        // ── «+ Здание» click-to-place (Task 8b) ─────────────────────────────────────────────────────────
        // THE WHOLE STATE MACHINE, and deliberately no bigger: one bool for "armed", and one cell under the
        // cursor. Everything else about the mode is derived.
        //   • not armed  — the shipped behaviour, untouched (click = select, background click = clear).
        //   • armed      — pressing the settlement toolbar's «+ Здание». Every frame, UpdatePlacement re-reads
        //                  the cell under the pointer into hoverValid/hoverNx/hoverNy/hoverPlaceable and paints
        //                  it green (free) or red (taken). A click COMMITS THAT STORED CELL — see
        //                  PlaceHoveredBuilding for why the click must not re-sample the pointer itself.
        // Ways out (all of them): a successful placement, Esc, pressing the button again, the toolbar being
        // rebuilt (floor/interior switch), the binding ceasing to be a settlement, and OnDisable (leaving the
        // screen). ArmPlacement itself refuses for anything but a settlement drawn by the volumetric renderer,
        // so a dungeon or a building interior can never enter this state at all.
        bool hoverValid;          // false = no cell under the pointer (off the map, or nothing drawn yet)
        float hoverNx, hoverNy;   // the hovered cell's CENTRE, normalized — what a commit writes verbatim
        bool hoverPlaceable;      // the colour currently on screen: true = green, false = red

        // Reflex-double-click guard (Task 8b Minor 2 fix). PlaceHoveredBuilding disarms the mode but does NOT
        // consume the click sequence, so a DM's ordinary reflex double-click lands its second click on the
        // now-disarmed mode, hitting the just-created room with clickCount == 2 — which would immediately fire
        // OnRoomDoubleClicked and open the new building's interior, navigating away from the town the DM only
        // just clicked into. Set the moment a building is placed; the clickCount == 2 branch in OnPointerClick
        // swallows exactly that one pairing when the id matches, and EVERY non-double-click click clears it —
        // the plain fallthrough for a click that hit a room, the id == 0 branch for a click on empty space — so
        // a LATER, deliberate double-click on the same room (necessarily preceded by its own single click,
        // which reaches one of those two first) still opens it normally. Transient only.
        int lastPlacedRoomId;

        // Animated cascade state — moved verbatim from DungeonGraphView (Checkpoint-B tuning, user-approved
        // "мне нравится"). cascadeTargets holds the resolved end position per room id (computed once by
        // DungeonLayout.Separate at cascade start); cascadeVel is SmoothDamp's per-room velocity
        // accumulator. Both null when not cascading. DO NOT retune without a user checkpoint.
        bool cascading;
        Dictionary<int, (float x, float y)> cascadeTargets;
        Dictionary<int, Vector2> cascadeVel;
        const float CascadeSmoothTime = 0.18f;
        const float CascadeDoneEpsilon = 5e-4f;

        // Drag clamp in NORMALIZED space — same 0.04..0.96 margin the old DungeonGraphView.OnCardDragged
        // used, so a room can never be dragged fully off the board.
        const float DragClampMin = 0.04f;
        const float DragClampMax = 0.96f;

        /// <summary>The settlement CELL LATTICE to snap a room position onto, or null when the bound interior
        /// is not a settlement (dungeons and building interiors keep their free, continuous positions).
        ///
        /// WHY THE CONTROLLER RE-SNAPS AT ALL. SettlementVolumeRenderer.TryAreaToNorm already answers with a
        /// cell CENTRE, so a position that came straight out of it is on the lattice. The hazard is every
        /// controller-side write that then MODIFIES that answer — the drag-settle nudge and «+ Здание»'s fixed
        /// (0.5, 0.5). (The DRAG CLAMP was the third such write and is no longer one of them: since Task 7 a
        /// settlement drag never reaches TryAreaToNorm or the clamp at all — it translates cells and derives
        /// the point from them — so both of this method's remaining settlement call sites are handed a point
        /// that is already a cell centre. Which is why SnapToLattice is now an exact no-op for a town; see
        /// BeginCascade.) One object = one cell is the whole model of this view, and a room
        /// parked between cells would keep its stored position half a cell off the tile it draws on, so
        /// anything that measures from the stored point (street routing, the fence, nearest-neighbour) and
        /// anything that measures from the drawn cell would quietly disagree.
        ///
        /// ORDER NO LONGER MATTERS (it used to, badly). The lattice is now the ABSOLUTE one —
        /// SettlementFootprint's fixed origin, cell (0,0) spanning normalized [0,Pitch) — so
        /// SettlementTileGrid.Allocate derives the same mapping whatever rooms it is handed. Before that,
        /// Allocate anchored on the min-X/min-Y building, which made this method order-critical: a lattice
        /// derived AFTER an off-lattice write was anchored on the very room that needed correcting, so
        /// SnapX/SnapY became an exact no-op against a lattice that had already shifted. That whole failure
        /// mode is gone; the call sites here still capture the lattice first, which is now merely tidy rather
        /// than load-bearing.</summary>
        SettlementTileGrid LatticeFor(InteriorFloor lvl)
            => dungeon != null && dungeon.Kind == InteriorKind.Settlement && lvl != null
                 ? SettlementTileGrid.Allocate(lvl.Rooms)
                 : null;

        /// <summary>Snap one room onto a lattice captured BEFORE it was written. No-op for a null lattice
        /// (non-settlement) or a room that has since vanished.</summary>
        static void SnapToLattice(SettlementTileGrid lattice, Room room)
        {
            if (lattice == null || room == null) return;
            room.X = lattice.SnapX(room.X);
            room.Y = lattice.SnapY(room.Y);
        }

        InteriorFloor BoundLevel =>
            dungeon != null && levelIndex >= 0 && levelIndex < dungeon.Floors.Count
                ? dungeon.Floors[levelIndex] : null;

        // Extra breathing room (tiles) fit around the contour so the blue outline isn't flush against the
        // canvas edge. Beyond ContourMargin (which sets how far the outline sits from the rooms).
        const float ContourViewPad = 2f;

        // ── What a settlement tile actually DRAWS past its own cell (Task B4) ───────────────────────────────
        // The fit describes the GROUND LATTICE and already budgets half a cell around the outermost cell
        // CENTRE — i.e. exactly the cell boundary. How much further the PIXELS reach is a property of the
        // RENDERER, not a constant here: it is a function of `tileOverdraw`, one of the sliders the DM dials
        // live at the Task 9 checkpoint (Range 1.00-1.25). Baking its default in under-budgets by up to ~1.6
        // tiles the moment the slider moves, so both terms are read off the renderer exactly the way
        // ExtrusionHeadroomTiles below already is — see SettlementVolumeRenderer.TileOverhangMin/MaxCells for
        // the derivation and for why a FLAT (Road/Void) tile needs no term at all.
        //   • MIN — west (min-X) and north (min-Y): the tile's own faces. 0.02 cell, 0.125 cell at 1.25.
        //   • MAX — east (max-X) and south (max-Y): the drop shadow, which is offset right and DOWN the screen
        //     (+Y in TILE space, since DungeonProjection inverts Y once). 0.238 cell, 0.359 cell at 1.25.
        // One cell = SettlementGenerator.BuildingCell x DungeonLayout.TilesPerAxis = 3.84 tiles at the v11
        // pitch (8.96 before it). Every term above is stated in CELLS and multiplied by that product at the
        // point of use, so the pitch change moved all of them together and none of these numbers is a
        // hardcoded tile count that could go stale.

        /// <summary>Tile-space bounds to fit the projection to for `lvl`. For a BUILDING the fit is CONSTANT
        /// across floors — floor 0's footprint bbox expanded by the contour margin + a little pad — so every
        /// floor renders at the IDENTICAL scale and position, and the stairwell column (and every room) looks
        /// absolutely the same on every floor (user 2026-07-19). The current floor is NOT unioned in: upper
        /// floors are generated within this outline (nothing is clipped), and floor 0's own rooms ARE the
        /// outline, so a per-floor union would only make the fit jitter between floors.
        ///
        /// SETTLEMENT (Task 8 — this now fits the 2.5D TILE GRID, not the fence polyline). What is drawn for a
        /// town is SettlementTileGrid's cell lattice, and it reaches MUCH further out than the fence polyline
        /// the old fit unioned in, so that fit clipped the wall ring off-screen. The numbers, all in CELLS
        /// (one lattice cell = SettlementGenerator.BuildingCell × TilesPerAxis = 3.84 tiles at the v11 pitch,
        /// 8.96 before it — the derivation is in cells so the pitch change does not invalidate it):
        ///   • the wall ring sits CourtyardCells+1 = 2 cells beyond the occupied seed (SettlementTileGrid.
        ///     BuildWallRing's dilation radius), and that seed is footprints ∪ STORED STREET CELLS — the ring
        ///     street runs a full cell outside the outermost house, and the gates sit on it;
        ///   • each drawn tile extends half a cell past its own centre.
        /// 2 + 0.5 cells past the outermost occupied CELL — which is inside what SettlementTileGrid.Allocate
        /// already allocates (its MarginCells is 3) taken ±half a cell. So the fit is read straight off
        /// Allocate rather than re-deriving a margin here, and NOTHING is routed on the fit path.
        ///
        /// A WALL-LESS settlement (village/camp) keeps its room-bounds fit, widened by a full cell: it draws no
        /// ring, so the allocated grid's 3-cell margin would shrink it for nothing, but its building tiles are
        /// still a full cell wide where a room footprint is 6 tiles.
        ///
        /// BOTH settlement cases add ExtrusionHeadroomTiles at the NORTH (min-Y) edge: bounds describe the
        /// GROUND plane only and every box is drawn upward out of it, so without it the back row's roofs are
        /// clipped off the top of the panel. The SOUTH edge needs no headroom — a box's front face bottom sits
        /// exactly on its ground footprint edge — but it does need the drop shadow, which hangs below it; that
        /// and the tile overdraw are the TileOverhangMin/MaxCells terms applied at the end.
        ///
        /// Dungeons: the current floor's own bounds — byte-identical to the pre-contour per-floor fit.
        ///
        /// THE FIT IS THE STORED-STREETS GRID, not a superset built from routed roads (Task 5). This method
        /// used to take the render graph and hand Allocate its ROUTED ROAD ENDPOINTS, a Task-B4 device for
        /// matching a renderer that folded routed roads into its own grid. That renderer stopped doing so at
        /// arc A task 2 — SettlementTileGrid.Build calls Allocate(floor.Rooms, streets) — and this task
        /// deleted the router that produced the roads. So the fit passes `null` roads and the SAME stored
        /// street cells Build uses.
        ///
        /// NO LONGER IDENTICAL TO BUILD'S OWN Allocate CALL, though (settlement-street-access, sub-project
        /// B): Build may additionally fold in a drag's PREVIEW streets, which this fit deliberately never
        /// sees — see the call site below for why. Still a pure O(rooms + streets) pass; still routes
        /// nothing.</summary>
        (float minX, float minY, float maxX, float maxY) FitBoundsFor(InteriorFloor lvl)
        {
            if (dungeon != null && dungeon.Kind == InteriorKind.Building && dungeon.Floors.Count > 0)
            {
                var c = DungeonProjection.ContentBoundsTiles(dungeon.Floors[0]);
                float pad = FloorFootprint.ContourMargin + ContourViewPad;
                return (c.minX - pad, c.minY - pad, c.maxX + pad, c.maxY + pad);
            }
            if (dungeon != null && dungeon.Kind == InteriorKind.Settlement && lvl != null)
            {
                var (minX, minY, maxX, maxY) = DungeonProjection.ContentBoundsTiles(lvl);
                const float T = DungeonLayout.TilesPerAxis;
                float halfCell = SettlementGenerator.BuildingCell * 0.5f * T;   // 1.92 tiles at the v11 pitch

                // Allocate ONLY — cheap (two passes over the rooms plus one over the street cells, no
                // dilate/flood-fill) — with the STORED street cells only, deliberately not the extras a live
                // drag preview may add: SettlementTileGrid.Build folds those in before its own Allocate call,
                // so during a drag the drawn extent is a strict superset of this fitted one. That gap is
                // bounded and intended, not a bug — RefitIfContentOverflows (below) is gated off for the
                // whole drag, exactly as it must be for a footprint drag or a cascade, so the panel is never
                // rescaled under the cursor; the preview lane and any wall it grows may run past the fitted
                // panel until the next rebuild, the same way a dragged building already can. The union with
                // the room bounds is kept for the same reason the pre-Task-8 fit unioned the fence in — a
                // room can never be clipped — and it is what carries the degenerate case below.
                //
                // THE STREET CELLS ARE THAT CONTRACT (arc C.1 Task 3): the ring street rings the whole
                // interior, a full cell OUTSIDE the outermost building, so a fit that ignored them would be
                // narrower than the drawn grid and the town would clip against the panel edge on every side.
                // Decoding here costs one pass over a few dozen ints, on a path that already walks every room.
                //
                // AND IT RUNS FOR A VILLAGE TOO — that is not scope creep, it is where the bug actually
                // bites hardest: MapScreenController sets HasWall for a City only, so EVERY village takes
                // the wall-less path, and a village stores exactly the same street cells (only the gates are
                // suppressed). The wall-less branch used to pad the ROOM bounds by one whole cell, a margin
                // derived when the only thing reaching past the buildings was a routed road. Street cells
                // reach further than that and by an amount no fixed pad can bound —
                // a lopsided town's ring can run several cells past its outermost house — so the pad is
                // replaced by the same extent-derived union the walled path uses. That union is strictly
                // wider than the old pad it replaces (Allocate's own MarginCells is 3 cells against the pad's
                // 1), so nothing that used to fit can start clipping.
                var streetsForFit = SettlementFootprint.Decode(lvl.SettlementParams?.StreetCells);
                var g = SettlementTileGrid.Allocate(lvl.Rooms, streetsForFit);
                // W == H == 1 is Allocate's documented "no buildings at all" grid, anchored at (0,0) and
                // NOT at the town: unioning that box in would drag the fit to the corner of the field.
                // Nothing is drawn in that state anyway, so fall through to the rooms' own bounds.
                if (g.W > 1 || g.H > 1)
                {
                    minX = System.Math.Min(minX, g.CenterX(g.OriginI) * T - halfCell);
                    minY = System.Math.Min(minY, g.CenterY(g.OriginJ) * T - halfCell);
                    maxX = System.Math.Max(maxX, g.CenterX(g.OriginI + g.W - 1) * T + halfCell);
                    maxY = System.Math.Max(maxY, g.CenterY(g.OriginJ + g.H - 1) * T + halfCell);
                }

                // The active renderer IS the volumetric one whenever Kind == Settlement: SetRenderers/Bind
                // apply RendererForKind BEFORE anything can call this (Bind writes `dungeon` first, then
                // gates, and SetRenderer assigns `renderer` before its own Refresh). The ?? 0f is therefore
                // unreachable in practice and exists so a host that installed only the flat renderer still
                // fits to something sane instead of throwing.
                var vol = renderer as SettlementVolumeRenderer;
                float headroom = vol?.ExtrusionHeadroomTiles ?? 0f;

                // Everything above budgets the GROUND PLANE out to the cell boundary; these two budget the
                // pixels that hang past it (see the TileOverhang note above the method, and the renderer's own
                // properties, for the derivation). Applied to BOTH settlement cases: a village draws the same
                // extruded, shadow-casting houses a city does, its whole-cell margin merely happens to absorb
                // most of them already. min-Y takes the overhang on TOP of the extrusion headroom rather than
                // instead of it — headroom carries the roof's CENTRE up to h, the overhang covers the extra
                // half-height the roof quad itself adds there.
                float overhangMin = (vol?.TileOverhangMinCells ?? 0f) * SettlementGenerator.BuildingCell * T;
                float overhangMax = (vol?.TileOverhangMaxCells ?? 0f) * SettlementGenerator.BuildingCell * T;
                return (minX - overhangMin, minY - overhangMin - headroom,
                        maxX + overhangMax, maxY + overhangMax);
            }
            return DungeonProjection.ContentBoundsTiles(lvl);
        }

        /// <summary>Re-arm the fit when what is now drawn no longer sits inside what the projection was
        /// actually fitted to. CONTAINMENT is the trigger, never "something changed": re-scaling on every edit
        /// would make the town jump under the cursor, which spec R6 forbids outright. Accepted, and intended:
        /// the view never zooms back IN when a town shrinks — only a rebind or a panel resize does that.
        ///
        /// COST: one SettlementTileGrid.Allocate (two O(rooms) passes, one O(streets) pass and a W×H enum
        /// array — a few hundred cells for a real town) plus four float compares, ONCE PER REBUILD. It routes
        /// NOTHING. It is deliberately not on the per-frame path at all — drag samples and cascade frames go
        /// through RepositionNow, which never reaches Refresh.
        ///
        /// NEVER MID-DRAG. draggingRoomId != 0 is the exact flag OnDrag/OnEndDrag gate on, and `cascading` is
        /// the settle animation's own — together they cover the whole window in which room positions are
        /// transient. Refresh IS reached during a cascade (BeginCascade ends in one), so this guard is live,
        /// not defensive.
        ///
        /// AND BECAUSE IT IS LIVE, Update's completion branch must call this too (review fix). BeginCascade
        /// sets `cascading` BEFORE its own Refresh, so on the anyMoved path this guard rejects that call; the
        /// animation then lands through RepositionNow, not Refresh, and OnCascadeSettled → RevalidateOnly
        /// redraws nothing — so without the second call site the overflow would never be tested at all and the
        /// town would stay clipped until some later rebuild. Not a corner case: this file's own BeginCascade
        /// calls an exact-centre collision "a NORMAL outcome" for a settlement, i.e. dropping a building onto
        /// an occupied cell takes precisely the anyMoved branch. (The !anyMoved branch was always safe — it
        /// clears `cascading` before its Refresh.)
        ///
        /// SETTLEMENTS ONLY — a deliberate narrowing of Task B4's brief, which did not scope it. The brief's
        /// own hard constraint is that dungeons, building interiors and battle grids must behave IDENTICALLY,
        /// and an unscoped check would not leave them so: a dungeon's fit is simply
        /// DungeonProjection.ContentBoundsTiles(lvl), which GROWS the moment any room is dragged outward, and
        /// the drag clamp lets a room travel out to 0.96 normalized — so every outward drag would rescale the
        /// dungeon on settle, where today it fits once per bind and holds (spec R6). A settlement, by
        /// contrast, is the case the DM actually hit, and its content can grow without any drag at all («+
        /// Здание» and the wall ring re-derived around it). Panel resize is NOT narrowed
        /// this way: OnRectTransformDimensionsChange fixes a genuine clipping bug for every view, and it fires
        /// only when the rect really changed.</summary>
        void RefitIfContentOverflows(InteriorFloor lvl)
        {
            if (!hasFittedBounds || pendingFit != PendingFit.None || lvl == null) return;
            if (dungeon == null || dungeon.Kind != InteriorKind.Settlement) return;
            if (draggingRoomId != 0 || cascading) return;
            const float eps = 1e-3f;
            var b = FitBoundsFor(lvl);
            if (b.minX < fittedBounds.minX - eps || b.minY < fittedBounds.minY - eps ||
                b.maxX > fittedBounds.maxX + eps || b.maxY > fittedBounds.maxY + eps)
                pendingFit = PendingFit.Rebuild;   // the CONTENT grew — a repaint at a new scale is not enough
        }

        /// <summary>Unity sends this on ANY dimension change of THIS component's own RectTransform. That is the
        /// right rect: DungeonEditorScreen creates «DungeonView» with a RectTransform and Stretch()es it
        /// (anchors 0..1, zero offsets) inside MapArea, which is itself stretched inside Body inside the
        /// screen's Root — and the editor canvas is a bare AddComponent&lt;CanvasScaler&gt;(), i.e.
        /// ConstantPixelSize, so that chain tracks the Unity window 1:1. A window resize, a dock/undock, a
        /// maximize-on-play therefore all land here. Both renderers are Stretch()ed children of this same
        /// object, so the rect ResolveProjection measures is congruent to this one by construction.
        ///
        /// The scale used to be computed ONCE per binding with no layout hook anywhere under Assets/WorldGen,
        /// so a resized panel kept a scale fitted to the OLD rect — oversized tiles, the town clipped on three
        /// edges. Re-arming here is the fix.
        ///
        /// ONE LINE, ON PURPOSE. Unity can send this DURING layout; doing work here (a fit, a rebuild) would
        /// re-enter it. Setting the flag cannot — LateUpdate consumes it on the next frame, off the layout
        /// pass, and holds it while a drag or cascade is live.
        ///
        /// FromCache, AND ONLY OVER None (review fix — the Critical one). A resize changes the RECT and
        /// nothing else, so the layout the renderer already holds is still correct at the new scale and
        /// LateUpdate can repaint it without routing; arming Rebuild here would pay one BuildRenderGraph per
        /// RESIZED FRAME — a Clean route for a dungeon or building interior, measured at 106 ms median /
        /// 221 ms max for 20 rooms (.superpowers/sdd/town-scale-measurement.md), i.e. ~5-9 fps while the DM
        /// drags a window edge. Writing only over None is what stops a resize DOWNGRADING a Rebuild that a
        /// real content change armed: N of these in one frame still cost one consume, and a resize during a
        /// pending rebuild keeps the rebuild.</summary>
        void OnRectTransformDimensionsChange()
        {
            if (pendingFit == PendingFit.None) pendingFit = PendingFit.FromCache;
        }

        /// <summary>Install BOTH renderers at once (Task 8) and activate the one the CURRENT binding calls for.
        /// The host builds them; the KIND-GATE lives here, so no caller has to remember which interior gets
        /// which view (spec: "the host does the Kind-gating" was revised to "the host installs, the controller
        /// gates" — one rule, one place, and Bind can re-apply it when the Kind changes under a live screen).
        ///
        /// The explicit deactivation is LOAD-BEARING and not something SetRenderer can do for us: SetRenderer
        /// only ever deactivates the OUTGOING renderer, and at install time there is none — so the renderer we
        /// are not choosing would stay active and draw its own visuals straight on top of the chosen one (flat
        /// room cards over the 2.5D tiles). The `!ReferenceEquals(..., want)` guard matters just as much in the
        /// other direction: SetRenderer early-returns when the wanted renderer is already active, so
        /// deactivating it here unconditionally would leave the view permanently blank.</summary>
        public void SetRenderers(IDungeonRenderer flat, IDungeonRenderer volume)
        {
            flatRenderer = flat;
            volumeRenderer = volume;
            var want = RendererForKind();
            if (flat != null && flat.Host != null && !ReferenceEquals(flat, want)) flat.Host.SetActive(false);
            if (volume != null && volume.Host != null && !ReferenceEquals(volume, want)) volume.Host.SetActive(false);
            SetRenderer(want);
        }

        /// <summary>The renderer the CURRENT binding calls for: a settlement (town/city) draws 2.5D volumetric
        /// tiles, everything else — dungeons and building interiors — keeps the flat schematic. Falls back to
        /// the flat renderer whenever the volumetric one was never installed, so a host that wires only one
        /// (or a headless/test host) degrades to the pre-Task-8 behaviour instead of drawing nothing.</summary>
        IDungeonRenderer RendererForKind()
            => dungeon != null && dungeon.Kind == InteriorKind.Settlement && volumeRenderer != null
                 ? volumeRenderer
                 : flatRenderer;

        /// <summary>Swap the active renderer (Граф ⇄ Изо). Deactivates the old host, activates the new,
        /// re-fits the new renderer's projection to the bound level and rebuilds it. Selection, link mode
        /// and cascade state all survive the swap — they live here, not in the renderer.</summary>
        public void SetRenderer(IDungeonRenderer next)
        {
            if (next == null || ReferenceEquals(next, renderer)) return;
            if (renderer != null && renderer.Host != null) renderer.Host.SetActive(false);
            renderer = next;
            if (renderer.Host != null) renderer.Host.SetActive(true);
            // Rebuild, not FromCache: the INCOMING renderer has drawn nothing yet, so it has no cache to
            // repaint. Its rect may also not have laid out — LateUpdate retries.
            pendingFit = PendingFit.Rebuild;
            Refresh();
        }

        /// <summary>(Re)bind to a level and rebuild. Selection/link state resets only when the dungeon or
        /// the bound InteriorFloor OBJECT actually changes — a same-level re-Bind (DungeonEditorScreen
        /// re-Binds on every refresh) preserves the current selection instead of stomping it. Keying on the
        /// OBJECT, not the index: RemoveCurrentLevel re-binds the same index to a DIFFERENT level, and
        /// keying on the index alone would let a stale SelectedRoomId match an unrelated room.</summary>
        public void Bind(InteriorData dungeon, int levelIndex, Font font)
        {
            var newLevel = (dungeon != null && levelIndex >= 0 && levelIndex < dungeon.Floors.Count)
                ? dungeon.Floors[levelIndex] : null;
            bool sameBinding = this.dungeon == dungeon && this.levelIndex == levelIndex && newLevel == boundLevel;
            this.dungeon = dungeon;
            // An undo stack that survived a bind to a different interior would let Ctrl+Z restore rooms into
            // the wrong town (DM findings ·1, ·7, ·8). Verified by grep this is the ONLY writer of `dungeon`.
            undo.Clear();
            // eraseConfirmPending is RESET HERE TOO, and it belongs in this list for the same reason every
            // other line in it does: it is state that can outlive its owner (whole-branch re-review). It is
            // cleared in exactly ONE other place — ResolveEraseConfirm, the dialog's callback — so if that
            // callback ever fails to run, the flag latches TRUE and UpdatePlacement returns on its first line
            // forever: no hover quad, no Esc, no Ctrl+Z, for any brush, for the rest of the session, with
            // nothing on screen to explain it. ConfirmDialog.BuildBase destroys a prior dialog without
            // invoking its callback, and a screen teardown can take the dialog with it, so "the callback
            // always runs" is an assumption, not a guarantee. Bind is where this controller already drops
            // every other piece of cross-binding state, and it is reached on every screen entry — which makes
            // it the one place that can un-wedge this without anyone knowing it was wedged.
            eraseConfirmPending = false;
            // UNCONDITIONAL, same reason as undo.Clear() just above: SetBrush(SettlementBrush.None) below
            // early-returns the instant ActiveBrush is ALREADY None (its very first line), which is the common
            // case for a Bind — so it cannot be trusted alone to drop a stale PreviewBuildings/PreviewStreets
            // left on the renderer. DEFENSIVE: no live path was found where this actually fires with a stale
            // non-null preview (ActiveBrush only ever changes through SetBrush, which — given its own
            // unconditional clear — already drops both on every transition away from a brush).
            // `renderer` here is whichever of the flat/volume pair is CURRENTLY ACTIVE (SetRenderer can swap
            // it mid-lifetime, and neither renderer is per-floor — SetRenderers installs the pair once for
            // this controller's whole lifetime), so this line reaches the volume renderer only while it is the
            // active one — which is exactly when a stale preview would matter, since a flat renderer never
            // reads either property at all. Kept unconditional per the task brief, belt-and-suspenders
            // alongside SetBrush's own clear rather than in place of it.
            //
            // EVERY CHANNEL, TOGETHER, THROUGH ClearPreviews() (Task 8, Step 4) — PreviewStreets used to be
            // left out of a hand-rolled pre-clear here, which was safe only as long as SetBrush's own
            // `hadPreview` gate downstream read PreviewBuildings alone: Bind's PreviewBuildings-only pre-clear
            // made that half of the gate provably false by the time SetBrush(None) ran below, so the
            // belt-and-suspenders RepositionNow it guards could never fire against this method's
            // mismatched-binding window (`this.dungeon` already reassigned to the new interior,
            // `this.levelIndex`/`boundLevel` not yet). Task 5 widened the gate to `PreviewBuildings != null ||
            // PreviewStreets != null` without widening THIS pre-clear, which silently re-opened that window for
            // a Road stroke's PreviewStreets — the THIRD time this sub-project shipped "one channel cleared,
            // its twin left out". ClearPreviews() makes a fourth channel (PreviewErased) inherit the fix by
            // construction instead of needing this call site touched a fourth time.
            //
            // NO REPAINT HERE, deliberately, unlike every other ClearPreviews() call site: the level is
            // MID-REASSIGNMENT (`this.dungeon` already the NEW interior, `this.levelIndex`/`boundLevel` not yet
            // — see the paragraph above), so BoundLevel computed right now would be `newDungeon.Floors[oldIndex]`,
            // genuinely the wrong floor or out of range. Bind always reaches Refresh() synchronously afterward
            // (RefreshBody unconditionally follows this call), so the correct repaint is coming regardless —
            // this call's only job is to make sure nothing stale survives into it.
            if (renderer is SettlementVolumeRenderer volBind) volBind.ClearPreviews();
            // A brush armed in one interior must not survive into another (task review Critical): without
            // this, dragging into a building interior with a settlement brush still armed would make
            // OnBeginDrag's brush branch fire there, fail its own settlement guard, and return BEFORE
            // draggingRoomId is assigned — silently killing room dragging on that screen, with no brush
            // button there to explain why. BEFORE SetRenderer below (same reason as undo.Clear() above isn't
            // enough alone): SetBrush's HidePlacementHighlight() must still reach the renderer that is
            // CURRENTLY on screen, not the one about to replace it. Raising OnActiveBrushChanged here is
            // safe — DungeonEditorScreen.RefreshBody (which calls this Bind) runs AFTER RefreshToolbar in
            // SetLevel, so the button fields it repaints already exist for this floor.
            SetBrush(SettlementBrush.None);
            this.levelIndex = levelIndex;
            this.font = font;
            boundLevel = newLevel;
            if (!sameBinding)
            {
                SelectedRoomId = 0;
                pendingLinkId = 0;
                // Same stale-id-across-bind hazard as SelectedRoomId: a leftover anchor from the previous
                // level may coincidentally match a room here, making this level's first cascade depend on
                // what was dragged before the switch. Fall back to the leash's own deterministic root.
                lastAnchorRoomId = 0;
                // A stale cascade from the PREVIOUS level must not keep running against the new one
                // (wrong ids, wrong targets) — cancel outright on a genuine level switch.
                cascading = false;
                cascadeTargets = null;
                cascadeVel = null;
                // Re-fit the scale to the new level's content (spec R6: fit once per bind, then hold). Rebuild:
                // the content is a DIFFERENT level, so the renderer's cached layout is the wrong one to repaint.
                pendingFit = PendingFit.Rebuild;
            }
            // Kind-gate the renderer (Task 8). Deliberately AFTER the field writes above: SetRenderer calls
            // Refresh() itself, and Refresh reads `dungeon` / `boundLevel` — gating before the writes would
            // paint the PREVIOUS binding into the new renderer for one frame, and FitBoundsFor would fit it to
            // the previous interior's bounds. When the right renderer is already active this is a no-op
            // (SetRenderer early-returns on ReferenceEquals), which is the normal case: the Kind only changes
            // when the DM opens a different interior in the same screen (town ⇄ its building's own interior).
            var want = RendererForKind();
            bool swapped = want != null && !ReferenceEquals(want, renderer);
            SetRenderer(want);
            // SetRenderer already rebuilt through Refresh() when it actually swapped; a second Refresh here
            // would tear down and rebuild the whole view for nothing on every town open.
            if (!swapped) Refresh();
        }

        /// <summary>Full visual rebuild from the bound level — and THE one place a fit is applied (Task B4).
        ///
        /// The render graph is built BEFORE the fit. That ordering was load-bearing while the fit read the
        /// graph's routed road segments (Task B4); Task 5 removed that read, so it is now merely the natural
        /// order — BuildRenderGraph is pure in `lvl` (it reads room positions and links and nothing about the
        /// projection), and it is built EXACTLY ONCE either way — the one instance feeds RebuildView.
        ///
        /// THIS IS THE EXPENSIVE PATH, and only content changes should reach it: BuildRenderGraph is the
        /// 106 ms-at-20-rooms Clean route for a dungeon or building interior. A pure RESIZE goes through
        /// RefitFromCache instead — see PendingFit.</summary>
        public void Refresh()
        {
            if (renderer == null) return;
            var lvl = BoundLevel;
            if (lvl == null)
            {
                renderer.RebuildView(dungeon, levelIndex, null, new RenderGraph(), font, OnJumpToLevel);
                return;
            }

            var rg = DungeonLayout.BuildRenderGraph(lvl, RouteMode(RoomLinkGeometry.RoutingMode.Clean));

            bool justFitted = false;
            if (pendingFit != PendingFit.None)
            {
                var b = FitBoundsFor(lvl);
                if (renderer.ResolveProjection(b.minX, b.minY, b.maxX, b.maxY))
                {
                    // A Refresh satisfies EITHER kind of pending fit — it rebuilds as well as re-fits — so the
                    // whole state clears here, in one write. (That single write is the reason PendingFit is one
                    // field: a separate "needs a rebuild" bool left un-cleared beside this line would latch, and
                    // every resize for the rest of the session would take the routing path again.)
                    pendingFit = PendingFit.None;
                    // Record what the LIVE projection is fitted to, at the only moment it is known to have
                    // been accepted. A refused fit (rect still {0,0}) deliberately leaves both untouched.
                    fittedBounds = b;
                    hasFittedBounds = true;
                    justFitted = true;
                }
            }

            if (SelectedRoomId != 0 && lvl.GetRoom(SelectedRoomId) == null) SelectedRoomId = 0;
            renderer.RebuildView(dungeon, levelIndex, lvl, rg, font, OnJumpToLevel);
            RefreshHighlights();
            // Skipped when this call just fitted: the bounds were computed from this very floor, so the check
            // could only re-derive them and find them equal to themselves.
            if (!justFitted) RefitIfContentOverflows(lvl);
        }

        /// <summary>Consumes a pending fit, one frame after whatever armed it — down ONE of two paths, chosen
        /// by what armed it (review fix — the Critical one).
        ///
        ///   Rebuild (a bind, a renderer swap, «+ Здание», a containment overflow) → Refresh, i.e. a fresh
        ///     BuildRenderGraph, a fit computed from it, and a full RebuildView. Unchanged, and it must stay
        ///     that way: the content really did change, so there is nothing correct to repaint from.
        ///   FromCache (a window/dock resize) → RefitFromCache: resolve the projection and repaint the
        ///     renderer's cached layout, routing NOTHING.
        ///
        /// The split exists because a resize is the one arming site that fires ONCE PER CHANGED FRAME for as
        /// long as the DM holds the window edge. Sending that down Refresh costs one BuildRenderGraph per
        /// frame — Clean for a dungeon or a building interior (settlements alone are forced Fast by RouteMode),
        /// measured at 106 ms median / 221 ms max at 20 rooms and 2.9 s at 40
        /// (.superpowers/sdd/town-scale-measurement.md), with DungeonEditorScreen's upper-floor stepper capped
        /// at exactly 20 and a hand-grown dungeon not capped at all. That is a hang, not a jank. Deferring by a
        /// frame would not help: it still pays a full route at the end of every resize.
        ///
        /// A settlement is the same shape and milder: it no longer routes anything at all (Task 5 retired the
        /// road A* it used to pay per rebuild), but Refresh still tears down and rebuilds the whole tile view
        /// per resized frame. Same fix, same path.
        ///
        /// The rect pre-check is what the removed ResolveProjection call used to give us for free, and it is
        /// kept for the same reason: while the panel is still {0,0} (the bind-time rect gotcha) there is
        /// nothing to fit to, and falling through would rebuild every
        /// frame until layout catches up. It gates BOTH paths, since the cheap one cannot fit to a {0,0} rect
        /// either; RefitFromCache's own refusal branch is then only ever reached on a rect that changed
        /// between this check and the resolve.
        ///
        /// IT IS THE UNION OF BOTH RENDERERS' OWN READINESS TESTS, and it has to be at least that strict or
        /// this becomes an editor hang rather than a fix. DungeonFlatRenderer.ResolveProjection tests
        /// `rect.width &lt;= 0f || rect.height &lt;= 0f` (its Area is a hard cast, so no null branch);
        /// SettlementVolumeRenderer.ResolveProjection tests `area == null` as well. This tests both, so it can
        /// only ever be STRICTER than the renderer it is gating — and a stricter pre-check merely defers a fit
        /// by a frame. The dangerous direction is the other one: were this LOOSER, a ResolveProjection that
        /// refused would leave pendingFit armed while this method kept calling Refresh — a full card teardown
        /// plus a Clean corridor route — every frame, forever. Widen this, never narrow it.
        ///
        /// HOLDS THE SCALE while a drag or a settle animation is live: the flag simply stays armed and the
        /// next frame after the cursor lifts consumes it.</summary>
        void LateUpdate()
        {
            if (pendingFit == PendingFit.None || renderer == null) return;
            if (draggingRoomId != 0 || cascading) return;
            var lvl = BoundLevel;
            if (lvl == null) return;
            var area = renderer.Area;
            if (area == null || area.rect.width <= 0f || area.rect.height <= 0f) return;   // retry next frame
            if (pendingFit == PendingFit.Rebuild) { Refresh(); return; }
            RefitFromCache(lvl);
        }

        /// <summary>Apply a RESIZE-armed fit: re-scale the projection, then repaint what the renderer already
        /// holds. NO ROUTING HAPPENS ANYWHERE ON THIS PATH — that is its entire reason to exist, and it is
        /// verifiable by inspection: there is no BuildRenderGraph call here, none in FitBoundsFor (which reads
        /// rooms and stored street cells only), and none in IDungeonRenderer.SetProjection, which repaints
        /// from the renderer's own cached lvl/rg.
        ///
        /// ResolveProjection THEN SetProjection, and the apparent redundancy is deliberate. ResolveProjection
        /// is the only thing that knows how to turn tile-space bounds + this renderer's rect into a projection
        /// (the volumetric one folds in its own serialized tiltSquash, which is private to it), and it writes
        /// the result straight onto Projection — but it does not repaint. SetProjection is the repaint-from-
        /// cache primitive. Handing it back the projection ResolveProjection just stored is therefore a no-op
        /// assignment followed by exactly the redraw we want, and it needs no new interface member.
        ///
        /// THE FIT NO LONGER READS A RENDER GRAPH AT ALL (Task 5): FitBoundsFor derives a settlement's extent
        /// from the floor's rooms and STORED street cells, which is exactly what the renderer draws, so there
        /// is no fit/draw cache to keep in step and no "is this graph settle-equivalent" question to answer.
        /// (It used to read a controller-held `lastBuiltRg` for the routed road endpoints; a Fast drag frame's
        /// road-less graph reaching this method was the hazard, held off by LateUpdate's
        /// `draggingRoomId != 0 || cascading` guard. That field is gone with the read.)
        ///
        /// A REFUSED fit (rect still {0,0}) leaves pendingFit armed and repaints nothing — LateUpdate's own
        /// pre-check makes that near-unreachable, and a retry next frame is the correct fallback either way.
        /// No containment check follows: the bounds were just derived from the very graph that is being
        /// repainted, so it could only compare them with themselves.</summary>
        void RefitFromCache(InteriorFloor lvl)
        {
            var b = FitBoundsFor(lvl);
            if (!renderer.ResolveProjection(b.minX, b.minY, b.maxX, b.maxY)) return;
            pendingFit = PendingFit.None;
            fittedBounds = b;
            hasFittedBounds = true;
            renderer.SetProjection(renderer.Projection);   // repaint from the renderer's cache — routes nothing
        }

        // ── Cascade (moved verbatim from DungeonGraphView.cs:151-241) ────────────

        /// <summary>Entry point for the room-cascade separation. Snapshots current positions, resolves the
        /// target layout via Separate (which mutates rooms to their end positions), then either self-skips
        /// (nothing moved — a link/delete edit that never overlapped) with one static redraw, or restores
        /// the start positions and animates to the captured targets in Update() via SmoothDamp.
        ///
        /// RE-ENTRANT DURING AN ANIMATION (final-review fix). This is genuinely reachable — the cascade runs
        /// ~0.18 s and any OnChanged edit in that window (an inspector field, a size stepper) routes through
        /// DungeonEditorScreen.RevalidateAndRefresh straight back to here. Room X/Y are then MID-FLIGHT
        /// SmoothDamp values, which used to be snapshotted as both `start` and (via Separate, which mostly
        /// no-ops on an already-separated floor) `targets` — freezing the rooms wherever the animation happened
        /// to be. Worse for a settlement: LatticeFor would be anchored on a min-X/min-Y building that is itself
        /// off-lattice mid-flight, and SnapToLattice would then be an exact no-op against a shifted lattice —
        /// the precise hazard LatticeFor's own doc warns about, leaving a room permanently between cells and
        /// sliding the whole town's cell indices by up to half a cell.</summary>
        public void BeginCascade()
        {
            var lvl = BoundLevel;
            if (lvl == null) return;

            // Snapshot FIRST, land SECOND — the order is the whole point. `start` keeps the mid-flight
            // positions, so the animation resumes visually from where it is instead of jumping; the landing
            // below then puts the ROOM DATA on the settled positions the in-flight run was converging to, so
            // everything the resolve step reads (Separate's overlaps, LatticeFor's anchor) sees settled,
            // on-lattice geometry.
            var start = new Dictionary<int, (float x, float y)>();
            foreach (var r in lvl.Rooms) start[r.Id] = (r.X, r.Y);

            // RESTART, NOT IGNORE. Ignoring a re-entrant call would silently drop the new edit's resolve — a
            // dungeon's Separate, a building's anti-overlap nudge — and leave the old cascade converging on
            // targets computed before that edit existed. Restarting from the landed state costs one extra
            // resolve and keeps the invariant that every BeginCascade produces a resolve for the state it was
            // called on. (A SETTLEMENT has no resolve to drop any more — see its branch below — so for a town
            // this is purely about landing the in-flight animation before the next snapshot.)
            if (cascading) LandRunningCascade(lvl);

            if (dungeon != null && (dungeon.Kind == InteriorKind.Building || dungeon.Kind == InteriorKind.Settlement))
            {
                // BUILDING (spec C4, revised 2026-07-19): a dragged room STAYS exactly where the DM dropped
                // it — NO floor re-pack, NO cascade of other rooms (the user's hard rule: dragging a room
                // must never move another). The sole correction is anti-overlap on the just-moved room itself
                // (lastAnchorRoomId): if it landed on top of another room, IT ALONE is shoved clear. A room
                // parked outside floor 0's contour is LEFT there (C2' red-flags it) — out-of-contour is a
                // deliberate choice, not auto-fixed. This mutates at most that one room's X/Y, so the shared
                // snapshot→rollback→SmoothDamp path below animates only its small nudge (every other room has
                // start==target and does not move). Floor 0 and upper floors behave identically now (no
                // per-floor contour containment).
                //
                // SETTLEMENT (final-review fix I3): a settlement's buildings are placed non-overlapping BY
                // CONSTRUCTION (SettlementBlocks) and its "corridors" are trunk/branch streets spanning up to
                // ~80 tiles — far past DungeonLayout.MaxCorridorTiles (8). Falling into the DUNGEON branch
                // below (Separate → EnforceCorridorLeash → Separate) violently yanked every linked building
                // toward the dragged one and collapsed the whole town on the FIRST BeginCascade, which fires
                // on drag-end AND on any OnChanged edit (e.g. attaching a building preview image) — so this
                // could fire before the DM ever dragged anything. A settlement shares the BUILDING branch for
                // what it does NOT do: no re-pack, no cascade of other rooms, never leashed. It differs in
                // one thing, and the guard below is the whole difference — it does not SETTLE. See there.
                //
                // The shaft auto-realign (commit e61473a) is PART of this step and lives inside
                // SettleDraggedRoom, not at the RevalidateAndRefresh call site above it: the nudge can move
                // floor 0's stairwell column (the DM may drag the Лестница itself), so a realign that ran
                // BEFORE it would sync the upper floors to a position the column is about to leave. The
                // ordering is pinned headlessly by BuildingGeneratorSelfTests.SelfTestDragSettleOrdering.
                //
                // Realigning here — before the target snapshot below — puts the shaft back in sync as part of
                // the same settle. NOTE what it does NOT do: the snapshot/rollback/animate machinery below
                // only ever sees `lvl.Rooms`, i.e. the CURRENTLY VIEWED floor. When the viewed floor is floor
                // 0 (the usual case — only floor 0 is draggable), the upper-floor rooms this realign
                // translates are in NO snapshot: they are neither rolled back nor animated, they simply jump
                // to their settled positions immediately. That is fine visually (they are off-screen) but it
                // means the viewed floor and the rest of the building are momentarily inconsistent — floor 0
                // sits at its rolled-back DROP position while the upper floors already sit at the SETTLED
                // one. Any shaft check run in that window sees a mismatch of the nudge distance and reports a
                // false «лестница не совпадает со столбом». Hence OnCascadeSettled: the host re-validates only
                // once the animation has landed. Do not move validation back before the animation.
                //
                // A SETTLEMENT DOES NOT SETTLE (v11 pitch; Task 5 step 4, pulled forward by the final review).
                // A dragged building stays EXACTLY on the cell the DM dropped it on, and the guard below is
                // what makes that true.
                //
                // WHY THE NUDGE HAD TO GO, and it is arithmetic rather than taste. CompactLayout
                // .NudgeRoomOffOverlaps measures in DungeonProjection.EffectiveSize TILES — 6x6 for a
                // settlement building — while a lattice cell went from 8.96 tiles at the old 0.07 pitch to
                // 3.84 at 0.03. Two FLUSH buildings, the shape this whole arc exists to produce, sit exactly
                // one cell apart: they used to read as clearly separated (8.96 > 6.1) and now read as
                // OVERLAPPING (3.84 < 6.1). CompactLayout's IsFree then demands ~1.56 cells of clearance from
                // every other room, which NO position inside a block satisfies, so PlaceOutwardFromPoint
                // walked cardinal rays until one cleared and the building was ALWAYS relocated — never left
                // where it was dropped. A tile-space repair simply cannot express a one-cell street lane.
                //
                // OVERLAP IS PREVENTED AT THE EDIT, NOT REPAIRED AFTER IT. That is the model for a footprint
                // town, and BOTH edits now honour it: «+ Здание» (PlaceHoveredBuilding) commits only onto a
                // verified-free cell, and a drag (TranslateFootprintTo, Task 7) REJECTS a translation whose
                // proposed footprint touches another room's cells or leaves the field — it moves nothing
                // rather than moving into a collision. Anything that still slips through is the VALIDATOR's to
                // report, not this method's to silently undo.
                //
                // THE ACCEPTED TRADE IS CLOSED (Task 7). It read, until that task landed: "a DM can now drag
                // one building onto another and nothing repairs it — and cell snapping makes an EXACT-centre
                // collision the normal outcome, so HitRoomId's tie-break returns the SAME room forever and the
                // other can no longer be selected or dragged." A drag can no longer produce that state at all.
                // The note is kept in the past tense rather than deleted because it is WHY the repair is gone:
                // the answer was never to bring back a tile-space nudge, it was to make the edit refuse.
                //
                // NOTHING ELSE ON THE SETTLEMENT PATH REPAIRS OVERLAP (grep-verified): DungeonLayout.Separate
                // and EnforceCorridorLeash are in the dungeon-only else branch and OnDrag's non-settlement
                // guard, and CompactLayout.AttachNewRoom in AddRoomAtCenter is gated on Kind == Building
                // (settlements do not reach that method at all). The guard below is the last one.
                //
                // WHAT ACTUALLY HAPPENS NOW, end to end: nothing moves, so `anyMoved` below stays false and
                // the !anyMoved branch does ONE static Refresh and fires OnCascadeSettled — the host still
                // re-validates, exactly as it did after an animated settle.
                //
                // SnapToLattice IS AN EXACT NO-OP FOR A SETTLEMENT, and that is now provable rather than
                // incidental: TranslateFootprintTo writes X = SettlementFootprint.CenterOf(rep.i), and
                // SnapX(x) is CenterX(CellI(x)) = CenterOf(CellOf(x)), whose round trip through a cell CENTRE
                // is the identity (the centre sits half a cell clear of both half-open boundaries). It matters
                // that it cannot move the point: this call writes X/Y WITHOUT touching Room.Cells, so a
                // hypothetical non-zero snap would desync a 1x1's point from its cell and FootprintOf's rule
                // (b) would relocate the building behind the DM's back on the next rebuild. The line stays for
                // the same two reasons as before — it is the correct guard for any future controller-side
                // write, and for a BUILDING LatticeFor is null and it is byte-identical to what shipped.
                //
                // KNOWN, MASKED, NOT THIS TASK'S: the cascade ANIMATION below writes r.X/r.Y per frame and
                // likewise never touches Cells, so it would desync a settlement room the same way. It cannot
                // fire today — the settlement branch moves nothing, so `anyMoved` stays false and the animation
                // is never entered — but a future edit that made a settlement move here would need to carry
                // cells too.
                var lattice = LatticeFor(lvl);   // null for a Building — captured BEFORE anything moves
                if (dungeon.Kind != InteriorKind.Settlement)
                    BuildingGenerator.SettleDraggedRoom(dungeon, lvl, lastAnchorRoomId);
                // Only lastAnchorRoomId can ever have moved here: on the BUILDING branch above,
                // NudgeRoomOffOverlaps moves that room alone; on the SETTLEMENT branch nothing moves at all.
                // (RealignUpperFloorsToColumn, the settle's other half, early-returns for a settlement's
                // single floor anyway — it was always a no-op for a town.) One room to re-snap either way.
                SnapToLattice(lattice, lvl.GetRoom(lastAnchorRoomId));
            }
            else
            {
                // DUNGEON — byte-identical to the pre-C4 cascade; do not touch (user re-verifies at the
                // checkpoint that dungeon drag/settle is unchanged).
                //
                // Separate → leash → Separate. Separate resolves overlap but knows nothing about corridors, so
                // on its own it can leave a corridor stretched past the leash with nothing to pull it back
                // (the leash otherwise only runs during a drag). The leash pass then re-pulls, and the second
                // Separate cleans up any overlap that pull introduced.
                //
                // Best-effort, NOT a proven joint fixpoint: the final Separate could in principle re-stretch a
                // corridor a little. Both passes are convergent and cheap, and any residual is small and
                // cosmetic — the alternative is a combined solver, which this does not need.
                DungeonLayout.Separate(lvl);
                DungeonLayout.EnforceCorridorLeash(lvl, lastAnchorRoomId);
                DungeonLayout.Separate(lvl);   // mutates rooms to resolved target positions
            }

            const float eps = 1e-4f;
            var targets = new Dictionary<int, (float x, float y)>();
            bool anyMoved = false;
            foreach (var r in lvl.Rooms)
            {
                targets[r.Id] = (r.X, r.Y);
                if (start.TryGetValue(r.Id, out var s) &&
                    (Mathf.Abs(s.x - r.X) > eps || Mathf.Abs(s.y - r.Y) > eps))
                    anyMoved = true;
            }

            if (!anyMoved)
            {
                cascading = false;
                cascadeTargets = null;
                cascadeVel = null;
                Refresh();
                // Nothing to animate — the settled state IS the current state, so the "settled" moment is
                // now. Fires here too so the host has ONE re-validation hook that covers every path out of
                // BeginCascade (an upper floor can still have been realigned even when the viewed floor
                // itself did not move).
                OnCascadeSettled?.Invoke();
                return;
            }

            // Roll rooms back to their pre-Separate start so Update() can animate start → target.
            foreach (var r in lvl.Rooms)
                if (start.TryGetValue(r.Id, out var s)) { r.X = s.x; r.Y = s.y; }

            cascadeTargets = targets;
            cascadeVel = new Dictionary<int, Vector2>();
            foreach (var r in lvl.Rooms) cascadeVel[r.Id] = Vector2.zero;
            cascading = true;

            Refresh();   // draw the restored start state now; Update() takes over from here
        }

        /// <summary>End an in-flight cascade IMMEDIATELY by writing every room onto the target it was
        /// converging to, then clearing the cascade state. Exactly Update()'s completion branch minus the two
        /// things that would be wrong here: no redraw (the BeginCascade this serves ends in a Refresh of its
        /// own either way) and NO OnCascadeSettled — that callback means "the rooms have reached their final
        /// resting values", which is not true yet, since the caller is about to resolve a new layout. The new
        /// cascade fires it on its own completion (or straight away via the !anyMoved path), so every
        /// BeginCascade still ends in exactly one settled signal.
        ///
        /// A room ADDED since the cascade began has no entry in cascadeTargets and simply keeps its position —
        /// it was never animating.</summary>
        void LandRunningCascade(InteriorFloor lvl)
        {
            if (cascadeTargets != null)
                foreach (var r in lvl.Rooms)
                    if (cascadeTargets.TryGetValue(r.Id, out var target)) { r.X = target.x; r.Y = target.y; }
            cascading = false;
            cascadeTargets = null;
            cascadeVel = null;
        }

        void Update()
        {
            // Task 8b — unconditionally first, and self-gated on PlacementArmed. Update() early-returns just
            // below when nothing is animating, which is the normal state while the DM is placing a building,
            // so the hover MUST be sampled before that return or the preview would only track the cursor
            // during a cascade.
            UpdatePlacement();
            if (!cascading) return;
            var lvl = BoundLevel;
            if (lvl == null || cascadeTargets == null || renderer == null)
            {
                cascading = false; cascadeTargets = null; cascadeVel = null;
                return;
            }

            float maxRemaining = 0f;
            foreach (var r in lvl.Rooms)
            {
                if (!cascadeTargets.TryGetValue(r.Id, out var target)) continue;
                Vector2 cur = new Vector2(r.X, r.Y);
                Vector2 tgt = new Vector2(target.x, target.y);
                Vector2 vel = cascadeVel.TryGetValue(r.Id, out var v) ? v : Vector2.zero;
                Vector2 next = Vector2.SmoothDamp(cur, tgt, ref vel, CascadeSmoothTime);
                cascadeVel[r.Id] = vel;

                r.X = Mathf.Clamp01(next.x);
                r.Y = Mathf.Clamp01(next.y);
                maxRemaining = Mathf.Max(maxRemaining, (tgt - next).magnitude);
            }
            RepositionNow(lvl, RoomLinkGeometry.RoutingMode.Fast);

            if (maxRemaining < CascadeDoneEpsilon)
            {
                // Snap exactly to target (SmoothDamp asymptotically approaches but never reaches it).
                foreach (var r in lvl.Rooms)
                {
                    if (!cascadeTargets.TryGetValue(r.Id, out var target)) continue;
                    r.X = target.x; r.Y = target.y;
                }
                RepositionNow(lvl, RoomLinkGeometry.RoutingMode.Clean);
                cascading = false;
                cascadeTargets = null;
                cascadeVel = null;
                // THE OVERFLOW TEST FOR THE ANIMATED PATH (review fix). This is the only place it can run for a
                // settle that actually moved something: BeginCascade's own Refresh happens with `cascading`
                // already true, so RefitIfContentOverflows rejects it there, and nothing else redraws before
                // the animation lands here. Deliberately AFTER the three clears above — the check guards on
                // `cascading` too — and BEFORE OnCascadeSettled, so a host handler that rebuilds sees the fit
                // already armed. The check routes nothing.
                RefitIfContentOverflows(lvl);
                // Rooms are now EXACTLY on their targets — the first moment the whole interior is
                // self-consistent again (see BeginCascade's building branch). Fire last, after the state is
                // cleared, so a handler that somehow re-enters cannot see a half-torn-down cascade.
                OnCascadeSettled?.Invoke();
            }
        }

        void RepositionNow(InteriorFloor lvl, RoomLinkGeometry.RoutingMode mode)
        {
            if (renderer == null || lvl == null) return;
            // A LOCAL, not a field. The controller used to cache the last-built graph (lastBuiltRg) because the
            // FIT read it for the routed road endpoints; Task 5 removed that read, and the renderer keeps its
            // own copy (`lastRg`) for the resize repaint — so there was nothing left for a controller-side
            // cache to answer.
            var rg = DungeonLayout.BuildRenderGraph(lvl, RouteMode(mode));
            renderer.RepositionRooms(lvl, rg);
        }

        // A settlement's link graph is large (40–80 nodes); BuildRenderGraph's Clean mode measured 20–34 s
        // at 60 nodes (see .superpowers/sdd/town-scale-measurement.md), so a settlement ALWAYS routes Fast
        // (6 ms). Dungeons/buildings keep their requested mode.
        RoomLinkGeometry.RoutingMode RouteMode(RoomLinkGeometry.RoutingMode requested)
            => dungeon != null && dungeon.Kind == InteriorKind.Settlement
                 ? RoomLinkGeometry.RoutingMode.Fast
                 : requested;

        // THE TWO-TIER ROAD SIGNAL IS GONE (Task 5). It read: a settlement routes ROADS
        // (SettlementRoads' grid A*) on the settle path and skips them on drag frames, because that A* cost
        // ~12.5–18 ms per build. There is no road router any more and a generated town has no links to route
        // — streets are stored cells the tile grid draws directly — so there is no tier left to pick and
        // nothing per-frame to keep the expensive one off. RouteMode just above stays: it is a different
        // guard, on RoomLinkGeometry's non-scaling Clean mode.

        // ── Commands ─────────────────────────────────────────────────────────────

        /// <summary>Can this binding hand-link two rooms at all — i.e. should «Связать» exist? EVERYTHING
        /// EXCEPT A SETTLEMENT (Task 5, second pass). A dungeon corridor and a building-interior corridor are
        /// real, drawn things the DM authors; a town's connectivity is its STREET CELLS, and the DM's own
        /// ruling is that houses do not link ("direct links between houses — which are real for corridors in
        /// buildings and dungeons — are not needed in towns; you can get from any house to any other").
        ///
        /// GATED HERE, not only in the toolbar, and deliberately so: DungeonEditorScreen no longer builds the
        /// button for a settlement, but SetLinkMode is public and RefreshBody calls it (with false) on every
        /// floor switch. Refusing to ARM here means no future caller — a shortcut key, a context menu, a host
        /// that rebuilds its own toolbar — can reintroduce town links behind this decision's back. Turning the
        /// mode OFF is always honoured, so the floor-switch reset still works for every Kind.</summary>
        public bool SupportsLinking
            => dungeon == null || dungeon.Kind != InteriorKind.Settlement;

        public void SetLinkMode(bool on)
        {
            LinkMode = on && SupportsLinking;
            pendingLinkId = 0;
            RefreshHighlights();
        }

        // ── «+ Здание» placement mode (Task 8b) ─────────────────────────────────────────────────────────

        /// <summary>Can this binding place buildings by click at all? SETTLEMENTS ONLY, and only while the
        /// volumetric renderer is the active one — that renderer is what owns the cell lattice, the tile types
        /// the green/red test reads, and the preview quad. A dungeon or a building interior fails this and can
        /// therefore never arm, which is the single gate that keeps their «+ Комната» behaviour (including
        /// AttachNewRoom's "placement is FINAL" rule) byte-identical to what shipped.</summary>
        public bool SupportsClickPlacement
            => dungeon != null && dungeon.Kind == InteriorKind.Settlement
               && renderer is SettlementVolumeRenderer;

        public void ArmPlacement()
        {
            if (PlacementArmed || !SupportsClickPlacement) return;
            SetBrush(SettlementBrush.None);
            PlacementArmed = true;
            hoverValid = false;   // no cell sampled yet — a click before the first Update places nothing
            OnPlacementArmedChanged?.Invoke(true);
        }

        public void DisarmPlacement()
        {
            if (!PlacementArmed) return;
            PlacementArmed = false;
            hoverValid = false;
            (renderer as SettlementVolumeRenderer)?.HidePlacementHighlight();
            OnPlacementArmedChanged?.Invoke(false);
        }

        /// <summary>The «+ Здание» button's whole job — arm, or cancel if already armed. Same shape as
        /// PoiManager.TogglePlacement on the world map, so the two screens behave identically.</summary>
        public void TogglePlacement()
        {
            if (PlacementArmed) DisarmPlacement();
            else ArmPlacement();
        }

        public void ToggleBrush(SettlementBrush brush)
        {
            if (brush == SettlementBrush.None) return;
            if (ActiveBrush == brush) { SetBrush(SettlementBrush.None); return; }
            // Same gate ArmPlacement has (task review Minor): unreachable through today's UI (the brush
            // button only exists on a settlement's toolbar), but this is a public method, and without this a
            // future caller could arm a settlement-only brush on a dungeon or building interior.
            if (!SupportsClickPlacement) return;
            if (PlacementArmed) DisarmPlacement();
            SetBrush(brush);
        }

        void SetBrush(SettlementBrush brush)
        {
            if (ActiveBrush == brush) return;
            ActiveBrush = brush;
            hoverValid = false;
            // Captured BEFORE strokeCells is nulled below (review Important 3): strokeCells != null here means
            // OnBeginDrag's brush branch DID push a snapshot for this exact gesture — it always calls
            // undo.PushSnapshot immediately before creating strokeCells, with no path between them that could
            // skip the push, and strokeCells is written non-null nowhere else in this class. A stroke abandoned
            // HERE (Esc, or switching straight from one brush to another) never commits through OnEndDrag —
            // ActiveBrush is already something else by the time the release arrives — so if one was pushed it
            // must be discarded, or the DM's next Ctrl+Z silently restores an identical state and appears to do
            // nothing (Task 3a's own comment below named this symptom before Discard existed to fix it).
            bool hadStroke = strokeCells != null;
            // An in-flight stroke (press, drag, then Esc/toggle-off before release) must not survive the
            // brush changing (task review Important): OnEndDrag never runs its commit for it (ActiveBrush is
            // already something else by the time the release arrives), so without this strokeCells and its
            // already-pushed undo snapshot would be orphaned — the next Ctrl+Z would silently restore an
            // identical state, and a LATER stroke whose own OnBeginDrag guard fails would see strokeCells
            // still non-null and append from the stale strokeLastCell, painting from an abandoned stroke's
            // end with no snapshot behind it.
            strokeCells = null;
            // The eraser's scratch clone and its accumulated preview are ABANDONED-STROKE state exactly like
            // strokeCells above — cleared everywhere strokeCells is (here and OnEndDrag's brush branch) so a
            // later Erase stroke never resumes running against a stale scratch left over from this one.
            eraseScratch = null;
            erasePreview = null;
            if (hadStroke) undo.Discard();
            // Clearing only strokeCells above would be INERT (sub-project B's exact bug, in the same shape):
            // the renderer holds its OWN reference (PreviewBuildings/PreviewStreets/PreviewErased, set
            // directly from strokeCells/erasePreview at OnBeginDrag/OnDrag) and keeps drawing the abandoned
            // stroke's cells until something else rebuilds it. Unconditional like strokeCells just above — not
            // gated on `brush == SettlementBrush.None` the way HidePlacementHighlight below is — because
            // switching straight from one brush to ANOTHER (not through None) must drop it too. Captured as
            // hadPreview BEFORE clearing (review Important 2, extended Task 5, Task 8): ANY channel non-null
            // here means a stroke was actually DRAWING — PreviewBuildings for the Building brush, PreviewStreets
            // for the Road brush, PreviewErased for the Erase brush (Task 8 — no longer the additive-only pair
            // this comment used to name; the eraser now has its own live channel, and clearing it here with
            // nothing else ever repainting afterward would otherwise leave the abandoned stroke's cells drawn
            // as if still standing to be removed). Missing this for PreviewStreets specifically would mean Esc
            // mid-road-stroke leaves the lane drawn with nothing left to repaint it away.
            //
            // THROUGH ClearPreviews() (Task 8, Step 4): the SAME "clear + report whether anything was live"
            // contract every other call site now uses, so hadPreview can never drift out of sync with what was
            // actually cleared the way three independent hand-rolled clears already did in this sub-project.
            bool hadPreview = renderer is SettlementVolumeRenderer volSb && volSb.ClearPreviews();
            if (brush == SettlementBrush.None && renderer is SettlementVolumeRenderer v) v.HidePlacementHighlight();
            // Review Important 2: clearing PreviewBuildings above is not enough by itself — nothing else
            // repaints afterward. Update is `UpdatePlacement(); if (!cascading) return;`, so an unrelated
            // cascade is the only other thing that could rebuild; OnActiveBrushChanged below only refreshes
            // the toolbar button (DungeonEditorScreen.RefreshBrushButton); and OnEndDrag's own brush branch is
            // skipped from here on, since ActiveBrush is no longer non-None by the time the release arrives.
            // So without this, an abandoned stroke's cells — and the wall ring re-derived around them — would
            // stay drawn until some unrelated edit happened to rebuild.
            //
            // Gated on hadPreview, and the gate is NOT cosmetic — it matters on the ONE path that calls
            // SetBrush with a MISMATCHED binding: Bind's `SetBrush(SettlementBrush.None)` runs AFTER
            // `this.dungeon` is reassigned to the NEW dungeon but BEFORE `this.levelIndex` is reassigned
            // (traced in Bind: `this.dungeon = dungeon;` near its top, `this.levelIndex = levelIndex;` only
            // after this call), so BoundLevel computed here in that one case is `newDungeon.Floors[oldIndex]`
            // — genuinely the wrong floor, or out of range. Bind's own preview pre-clear (beside undo.Clear(),
            // unconditional, before this call) now nulls BOTH PreviewBuildings and PreviewStreets on the SAME
            // renderer first (fix round 1, Important 1 — it used to clear only PreviewBuildings, which quietly
            // stopped being enough the moment this gate below was widened to read PreviewStreets too), so by
            // the time this line reads it here hadPreview is already false for either brush and the repaint
            // below cannot fire against that mismatched pair. Every OTHER caller of SetBrush (ToggleBrush, the
            // Esc branch in UpdatePlacement) leaves dungeon/levelIndex/boundLevel all mutually consistent, so
            // BoundLevel there is simply the floor on screen and this whole paragraph does not apply.
            if (hadPreview && BoundLevel != null) RepositionNow(BoundLevel, RoomLinkGeometry.RoutingMode.Fast);
            OnActiveBrushChanged?.Invoke(brush);
        }

        /// <summary>Leaving the screen cancels placement. ScreenSwitcher deactivates the whole
        /// DungeonEditorScreen GameObject, and this controller is a descendant of it, so this is the one hook
        /// that catches EVERY exit — «← Назад», opening a building interior, a battle map, the POI editor —
        /// without each of them having to remember. Mirrors PoiToolPanel.OnDisable's own DisarmPlacement.
        /// Also the reason no highlight can leak: a disarm always hides the quad.</summary>
        void OnDisable() => DisarmPlacement();

        /// <summary>ONE frame of the armed mode: cancel key, then re-sample the cell under the cursor and
        /// repaint the preview. Runs from Update (see the call site) — i.e. before this frame is rendered, so
        /// the quad the DM sees is always THIS frame's cursor position, never last frame's.
        ///
        /// Input System throughout (Keyboard.current / Mouse.current): legacy UnityEngine.Input compiles but
        /// THROWS at runtime in this project — BrushToolController.HandleUndo is the template, including its
        /// "no device, do nothing" guard.
        ///
        /// Containment is RectangleContainsScreenPoint against the renderer's own rect, NOT
        /// EventSystem.IsPointerOverGameObject(): the controller's own hit-plate IS a raycast target covering
        /// the whole map area, so that test is true everywhere it matters and would suppress the preview
        /// entirely.</summary>
        void UpdatePlacement()
        {
            // TASK 9: frozen while an erase confirm is pending — see eraseConfirmPending's own doc for why
            // this specifically closes the Ctrl+Z hazard the dialog's pointer-blocking backdrop cannot touch.
            // Placed before every other check in this method, including the armed-mode guard just below: while
            // the dialog is up, ActiveBrush is still Erase (nothing here changes it), so without this line the
            // method would still enter and read Esc/Ctrl+Z/the hover sample as if nothing were pending.
            if (eraseConfirmPending) return;
            if (!PlacementArmed && ActiveBrush == SettlementBrush.None) return;

            // Brush Esc MUST be checked before the placement Esc below: that check is not itself gated on
            // PlacementArmed, so while only a brush is armed (PlacementArmed false) it would otherwise fire
            // first, no-op through DisarmPlacement, and return — leaving the brush armed with Esc swallowed.
            if (ActiveBrush != SettlementBrush.None && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) { SetBrush(SettlementBrush.None); return; }

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) { DisarmPlacement(); return; }

            // Ctrl+Z (DM findings ·1, ·7, ·8), following BrushToolController.HandleUndo exactly — Input System
            // only, never legacy UnityEngine.Input, which compiles but throws here. Gated by nothing of its
            // own beyond `strokeCells == null`, same as HandleUndo itself: this whole method already returned
            // above unless PlacementArmed or a brush is armed, exactly mirroring BrushToolController.Update's
            // own `if (!brushModeActive) return;` gating its call to HandleUndo. The `strokeCells == null`
            // half (task review Minor) keeps a Ctrl+Z pressed mid-stroke from popping THAT stroke's own
            // snapshot before OnEndDrag ever commits it — without it the stroke would land unsnapshotted and
            // the next Ctrl+Z would rewind two strokes at once.
            if (Keyboard.current != null && strokeCells == null)
            {
                bool ctrl = Keyboard.current.leftCtrlKey.isPressed || Keyboard.current.rightCtrlKey.isPressed;
                if (ctrl && Keyboard.current.zKey.wasPressedThisFrame)
                {
                    var lvlU = BoundLevel;
                    if (lvlU != null && undo.TryUndo(lvlU)) { Refresh(); OnGraphMutated?.Invoke(); }
                }
            }

            // A LIVE STROKE OWNS THE FEEDBACK. The stroke's own preview cells are already in the renderer's
            // grid (see SettlementVolumeRenderer.PreviewBuildings), so AreCellsPlaceable below would paint the
            // cell under the cursor RED over the DM's own drawing — a refusal that is not real, since the
            // commit re-derives the grid WITHOUT the preview. The preview shows what is being drawn; a second,
            // contradictory affordance on top of it can only confuse.
            //
            // Placed AFTER both Esc checks above rather than immediately beside the armed-mode gate at the top
            // of this method: Esc is read ONLY here (OnDrag carries no keyboard check of its own), including
            // on a frame where the pointer does not move at all, so an early return ahead of the brush-Esc
            // check would silently swallow Esc for the whole duration of a held-but-motionless stroke. Placed
            // after it instead, this changes nothing about Esc: SetBrush(None) above already returns first
            // whenever Esc actually fires, and clears strokeCells itself (see SetBrush) before this line could
            // ever run again with it still set.
            //
            // hoverValid = false FIRST, matching the "Invalidate FIRST" rule below (both Esc exits above honor
            // it too, via SetBrush/DisarmPlacement's own hoverValid = false) — without it, a stroke stranded
            // by something other than a clean OnEndDrag (ScreenSwitcher deactivating this object mid-drag:
            // OnDisable is `=> DisarmPlacement();`, which does not touch strokeCells) would freeze hover at
            // the stroke's START cell while this guard keeps returning early every frame, and a later plain
            // click would commit that frozen, never-shown cell through TryHoveredCell/DabBrush — exactly what
            // TryHoveredCell's own doc promises never happens.
            if (strokeCells != null)
            {
                hoverValid = false;
                if (renderer is SettlementVolumeRenderer hideV) hideV.HidePlacementHighlight();
                return;
            }

            // The binding can change under an armed mode (a rebind to a different interior, a renderer swap).
            // One guard covers every such case, and disarming is the honest answer: the cell lattice the mode
            // is about no longer exists.
            var vol = renderer as SettlementVolumeRenderer;
            var lvl = BoundLevel;
            if (!SupportsClickPlacement || vol == null || lvl == null) { DisarmPlacement(); return; }

            // Invalidate FIRST. Every early return below therefore leaves the mode armed but with NO cell to
            // commit, which is exactly right: pointer off the map, no mouse, or nothing drawn yet all mean
            // "there is no highlighted cell", and a click must then do nothing rather than fall back to a
            // stale one.
            hoverValid = false;

            var area = vol.Area;
            if (Mouse.current == null || area == null) { vol.HidePlacementHighlight(); return; }
            Vector2 screen = Mouse.current.position.ReadValue();
            if (!RectTransformUtility.RectangleContainsScreenPoint(area, screen, null)
                || !TryScreenToAreaLocal(screen, out var local)
                || !vol.TryPlacementCell(local, lvl, out float nx, out float ny, out bool placeable))
            {
                vol.HidePlacementHighlight();
                return;
            }

            // THE ERASER ASKS A DIFFERENT QUESTION. TryPlacementCell answered "may a building be FOUNDED
            // here"; for the eraser, green must mean "this cell can GO" — red means the street repair would
            // put it straight back, or the building would fall into two disconnected pieces. Overridden here
            // rather than inside TryPlacementCell because founding is that method's whole contract and three
            // other callers depend on it.
            //
            // KNOWN AND DELIBERATE, do not "fix" it: CanErase also returns false for a cell holding nothing at
            // all, so the eraser shows RED over empty ground. That is truthful ("this dab will do nothing")
            // but it reads as "forbidden", and whether it should instead show no quad at all is a matter of
            // feel — it is on the checkpoint-2 walk as a question for the DM, not a defect to invent a third
            // affordance for.
            //
            // NEITHER OVERRIDE CAN LEAVE `placeable` STALE when its own TryAreaToCell call is skipped or
            // fails, and that is provable rather than assumed. We only reach this point because
            // `vol.TryPlacementCell(local, lvl, out nx, out ny, out placeable)` above returned true, and that
            // method's own FIRST statement is `if (!TryAreaToCell(areaLocalPoint, out int i, out int j)) return
            // false;` (SettlementVolumeRenderer.TryPlacementCell) — so a successful TryPlacementCell on `local`
            // already proves `vol.TryAreaToCell(local, ...)` succeeds on that exact same, unchanged `local`
            // (TryAreaToCell is pure — same projection, same grid, same input). So re-calling it below for
            // whichever brush is active can never fail, and `placeable` is always overwritten with that
            // brush's own verdict, never left holding the founding one by accident.
            if (ActiveBrush == SettlementBrush.Erase && vol.TryAreaToCell(local, out int ei, out int ej))
                placeable = SettlementBrushOps.CanErase(lvl, (ei, ej));

            // THE ROAD BRUSH ASKS ITS OWN QUESTION TOO (fix round 1, Important 2). TryPlacementCell answered
            // "may a BUILDING be founded here", which is the wrong question for a lane: a road may legally
            // cross a courtyard, a wall, a gate — everything except a cell off the field. Left on the founding
            // verdict, the quad went red over a building's cell and the stroke committed there regardless
            // (PaintRoad does not itself refuse a building's cell — a street cell under a house is inert, the
            // grid gives Building precedence and MarkRoads skips Building cells — so the data is merely untidy,
            // not broken), which is worse than no affordance at all: a refusal the DM believes and the code
            // ignores. `PaintRoad` refusing an OFF-FIELD cell is a separate, `Generation`-side fix (ledgered
            // for the whole-branch review, not this task) — this override only has to make the quad tell the
            // truth about the question PaintRoad actually answers today: "is this cell on the field at all".
            if (ActiveBrush == SettlementBrush.Road && vol.TryAreaToCell(local, out int ri, out int rj))
                placeable = SettlementVolumeRendererPlacement.OnFieldCell(ri, rj);

            hoverValid = true; hoverNx = nx; hoverNy = ny; hoverPlaceable = placeable;
            vol.ShowPlacementHighlight(nx, ny, placeable);
        }

        /// <summary>Commit «+ Здание» onto the cell the preview is CURRENTLY showing — the stored hover cell,
        /// never a fresh sample of the pointer. That distinction is the feature's whole contract ("the building
        /// lands exactly on the cell that was highlighted"), and it is not merely stylistic: EventSystem's
        /// update runs at an UNDEFINED order relative to this component's Update, so a click handler that
        /// re-derived the cell could resolve a pointer sample the DM never saw painted. Committing the stored
        /// value commits the cell that was actually on screen when they pressed.
        ///
        /// A red (occupied) cell, or no cell at all, does NOTHING and leaves the mode armed — the DM simply
        /// clicks somewhere else (user decision 2).
        ///
        /// NO ANTI-OVERLAP NUDGE ON THIS PATH, and provably so rather than incidentally: the cell was verified
        /// free, so there is nothing to resolve, and a nudge would move the building off the very cell that was
        /// clicked. This is now guaranteed TWICE OVER. BeginCascade's settlement branch no longer calls
        /// BuildingGenerator.SettleDraggedRoom at all (a settlement does not settle — see the rationale there),
        /// so no tile-space repair runs on a settlement from any path. And independently of that,
        /// lastAnchorRoomId is still pinned to 0 before OnGraphMutated fires, so even if a future edit brought a
        /// settle back it would be handed an id that resolves to no room; SnapToLattice in the same branch is
        /// likewise handed that null room and no-ops. So nothing moves the new building after it is written —
        /// the DM's cell is final.
        ///
        /// NO AUTO-LINK ANY MORE, AND THE RATIONALE IT HAD IS RETIRED RATHER THAN DROPPED (Task 5, second
        /// pass). The line used to read `if (neighbourId != 0) DungeonOps.AddCorridor(lvl, room.Id,
        /// neighbourId);`, added by the 2.5D arc's final review to merge a placed building's own wall ring
        /// back into the town's. Its stated mechanism was "the road that link produces rasterizes into the
        /// ring seed" — and that died at arc A task 2, when SettlementTileGrid.Build dropped its `roads`
        /// parameter and the seed became Building ∪ StreetCells, which NO editor path writes. Task 5 finished
        /// the job: there is no road router, so the link produced no road at all. It was therefore creating
        /// a graph edge that nothing read, in a model where the DM has explicitly said edges do not belong
        /// («direct links between houses are not needed in towns; you can get from any house to any other»).
        /// A town's connectivity is its STREET CELLS, not its Link list.
        ///
        /// WHAT THE REMOVAL DOES NOT FIX, stated plainly so the gap is not lost with the line: «+ Здание» on
        /// an empty cell well clear of town still reads GREEN (TryAreaToCell has no bounds check;
        /// SettlementTileGrid.At returns None out of bounds; IsPlaceable(None) is true) and still produces a
        /// house sealed in its own private 5x5 wall ring, permanent across save/reload — and a migrated v9
        /// town, which has ZERO StreetCells, can grow such a ring around a rim building on LOAD with no DM
        /// action. Those were already the state of the world before this line went (the merge it promised had
        /// not worked since arc A task 2). Closing them means an EDITOR-SIDE StreetCells writer — a placed
        /// building carving or extending a stored street the way SettlementBlocks does at generation time —
        /// and choosing that rule (straight line to the nearest street? a local rerun of the frontage fill?)
        /// is the next arc's design decision, not something a link could ever have stood in for.
        ///
        /// The write itself is already on the lattice: nx/ny are SettlementTileGrid.CenterX/CenterY of the
        /// target cell. The lattice cannot shift under it either — it is SettlementFootprint's ABSOLUTE one
        /// (cell (0,0) spans normalized [0,Pitch)), so adding a building cannot renumber or move any other
        /// building's cell, wherever the new one lands.</summary>
        void PlaceHoveredBuilding()
        {
            var lvl = BoundLevel;
            if (lvl == null || !hoverValid || !hoverPlaceable) return;   // stay armed, change nothing

            // The room and NOTHING else — no link (see the doc above).
            var room = DungeonOps.AddRoom(lvl, hoverNx, hoverNy);
            lastAnchorRoomId = 0;
            lastPlacedRoomId = room.Id;   // guards the reflex double-click — see the field's own doc
            DisarmPlacement();
            CommitSettlementStreets();
            // REFIT (final-review fix). The grid just grew — by the new building's own cell and by the 2-cell
            // ring SettlementTileGrid.Build re-derives around it (CourtyardCells + 1), which per the auto-link
            // doc above may be the new building's OWN separate ring rather than a merge into the town's — and
            // FitBoundsFor reads that extent straight off SettlementTileGrid.Allocate, so without this the new
            // house (or its stretch of wall) can land outside the fitted panel. Set BEFORE Refresh deliberately: Refresh
            // resolves a pending fit itself, so the rebuild below already draws at the new scale instead of
            // drawing once at the old one and being rebuilt again by LateUpdate. PLACEMENT ONLY — drag and
            // drag-end must NOT refit (the spec forbids rescaling under the cursor), which is why this lives
            // here and not in OnDrag/OnEndDrag.
            // Rebuild, not FromCache: a building was ADDED, so the cached graph no longer describes the town.
            pendingFit = PendingFit.Rebuild;
            // Same order AddRoomAtCenter uses, and it matters: RebuildView clears the renderer's highlight set,
            // so SelectRoom must come AFTER Refresh or the new building would be created unselected.
            Refresh();
            SelectRoom(room.Id);
            OnGraphMutated?.Invoke();
        }

        /// <summary>The cell a brush's hover highlight is showing RIGHT NOW — the same (hoverNx, hoverNy,
        /// hoverValid) UpdatePlacement already resolves and stores every frame while a brush is armed (its gate
        /// admits ActiveBrush != None, not just PlacementArmed), converted back to a cell index through
        /// <see cref="SettlementFootprint.CellOf"/> — the exact inverse of the CenterOf round trip
        /// TryPlacementCell relies on (grid.CellI/CellJ ARE SettlementFootprint.CellOf; see their own one-line
        /// bodies), so this recovers precisely the cell TryAreaToCell resolved this same frame, without ever
        /// re-deriving it from Mouse.current.
        ///
        /// NOT gated on hoverPlaceable, unlike PlaceHoveredBuilding's own check — DELIBERATELY: DabBrush must
        /// see the cell whether it is painted green OR red, because a dab on a red (occupied) cell painting
        /// nothing is the exact case Discard exists for (see SettlementUndo.Discard's own doc). Filtering here
        /// would make DabBrush return before ever pushing a snapshot, so that path would never exercise
        /// Discard at all.</summary>
        bool TryHoveredCell(out int i, out int j)
        {
            i = 0; j = 0;
            if (!hoverValid) return false;
            i = SettlementFootprint.CellOf(hoverNx);
            j = SettlementFootprint.CellOf(hoverNy);
            return true;
        }

        /// <summary>A single press-and-release with a brush armed paints ONE cell (DM ruling, checkpoint 1):
        /// the green quad under the cursor promised it, and a dab that painted nothing was the one thing the
        /// walk's section D asked about.
        ///
        /// It reads the STORED hover cell — the cell that is painted green or red right now — not a fresh
        /// sample of this event's position, exactly as PlaceHoveredBuilding does and for the same reason: the
        /// DM commits what they are looking at.
        ///
        /// The snapshot is pushed BEFORE the mutation and DISCARDED when there was none. A dab on an occupied
        /// cell must not cost a Ctrl+Z, and the second click of a double-click always lands on a cell the
        /// first click just filled — so the no-op path is the common one, not the exotic one.
        ///
        /// Road and Erase reach here too (ActiveBrush != None routes every brush's click through this method),
        /// each through its OWN op on the same single-cell list (Task 5) — the same shape OnEndDrag's brush
        /// arm now uses for a whole stroke, so a tap and a drag can never disagree about what counts as
        /// "changed" for the same brush.</summary>
        void DabBrush()
        {
            // TASK 9, defence in depth: a dab is routed here from OnPointerClick, which the confirm dialog's
            // backdrop already blocks while eraseConfirmPending is true (same reasoning as OnBeginDrag's own
            // guard) — this line does not depend on that holding, it just costs nothing to keep.
            if (eraseConfirmPending) return;
            var lvl = BoundLevel;
            var vol = renderer as SettlementVolumeRenderer;
            if (lvl?.SettlementParams == null || vol == null) return;
            if (!TryHoveredCell(out int i, out int j)) return;
            var one = new List<(int i, int j)> { (i, j) };

            // TASK 9: ask before destroying an authored building or one carrying an interior — same rule
            // OnEndDrag's whole-stroke gate uses below, just over a single cell. DabBrush has no incremental
            // scratch the way a drag stroke does (eraseScratch only exists across OnBeginDrag/OnDrag samples),
            // so it builds a ONE-OFF clone through SettlementUndo.CloneFloor (made public by Task 8) and runs
            // this one cell's Erase against IT — a dry run that touches nothing real and pushes no snapshot —
            // rather than special-casing this path.
            if (ActiveBrush == SettlementBrush.Erase)
            {
                var dry = SettlementUndo.CloneFloor(lvl);
                SettlementBrushOps.Erase(dry, one);
                var named = NamedLoss(SettlementBrushOps.RoomsDestroyedBy(lvl, dry));
                if (named.Count > 0)
                {
                    undo.PushSnapshot(lvl);          // BEFORE anything mutates — same contract as every push
                    eraseConfirmPending = true;
                    var confirmLevel = lvl;
                    ConfirmDialog.Show(font, "Стереть?", EraseConfirmBody(named), "Стереть",
                        ok => ResolveEraseConfirm(ok, confirmLevel, one));
                    return;
                }
                // named.Count == 0: nothing authored is at risk — fall through to the UNCHANGED shape below,
                // exactly as before this task. The dry run above touched no real state and pushed no snapshot,
                // so falling through here costs only a second (identical) Erase call over one cell.
            }

            undo.PushSnapshot(lvl);
            bool changed = false;
            switch (ActiveBrush)
            {
                case SettlementBrush.Building: changed = SettlementBrushOps.PaintBuilding(lvl, one) != null; break;
                case SettlementBrush.Road:     changed = SettlementBrushOps.PaintRoad(lvl, one) > 0; break;
                case SettlementBrush.Erase:    changed = SettlementBrushOps.Erase(lvl, one) > 0; break;
            }
            if (!changed) { undo.Discard(); return; }
            CommitSettlementStreets();
            Refresh();
            OnGraphMutated?.Invoke();
        }

        // ── Task 9: the eraser's confirm-before-destroy gate ────────────────────────────────────────────────
        // Shared by DabBrush's one-cell gate and OnEndDrag's whole-stroke gate below, so the wording and the
        // commit/rollback shape can never drift apart between a click and a drag.

        /// <summary>Which of `doomed` are worth NAMING in a confirm dialog — a room the DM will actually miss.
        /// Two independent reasons: DungeonOps.RoomHasAuthoredContent (title/notes/battle map/preview/a
        /// non-Stairs portal) and membership in RoomsWithInterior (an authored BUILDING INTERIOR, which
        /// `Generation` cannot see at all — see RoomsWithInterior's own doc on SettlementVolumeRenderer/
        /// DungeonFlatRenderer). This is why that second half of the eraser's confirm rule lives here, in the
        /// controller, rather than folded into RoomsDestroyedBy itself.</summary>
        List<Room> NamedLoss(List<Room> doomed)
        {
            var named = new List<Room>();
            var volInteriors = renderer as SettlementVolumeRenderer;
            foreach (var r in doomed)
                if (DungeonOps.RoomHasAuthoredContent(r)
                 || (volInteriors?.RoomsWithInterior != null && volInteriors.RoomsWithInterior.Contains(r.Id)))
                    named.Add(r);
            return named;
        }

        static string EraseConfirmBody(List<Room> named) => named.Count == 1
            ? $"«{BuildingLabel(named[0])}» будет удалён вместе с заметками и картой."
            : $"Будет удалено домов с заполненными данными: {named.Count}.\n{NamesOf(named)}";

        // Named BuildingLabel/NamesOf, not Title/Names — Room.Title is a FIELD, and this project has been
        // bitten by same-name shadowing before (type/namespace, not methods, but the caution carries over
        // cheaply here too).
        static string BuildingLabel(Room r) => string.IsNullOrEmpty(r.Title) ? $"Здание {r.Id}" : r.Title;

        static string NamesOf(List<Room> rooms)
        {
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < rooms.Count; k++)
            {
                if (k > 0) sb.Append("\n");
                sb.Append("• ").Append(BuildingLabel(rooms[k]));
            }
            return sb.ToString();
        }

        /// <summary>Resolves a deferred erase confirm's callback — «Удалить» commits, «Отмена» rolls back the
        /// snapshot already pushed before the dialog was shown (DabBrush right before Show; OnEndDrag's brush
        /// arm earlier still, at OnBeginDrag). Same three-way shape the synchronous (non-confirm) commit path
        /// already used for every brush, just deferred: ClearPreviews() first on EITHER answer (Task 9's own
        /// rule — the DM was reading the dialog while looking at exactly these cells, and the preview must
        /// come down whichever button they press), then commit-and-repaint, or discard-and-reposition.
        ///
        /// DELIBERATELY NEVER CALLS InteriorOps.RemoveOwnedInteriors HERE. Erasing a building leaves its
        /// interior orphaned in the project — no owner room references it any more — and that looks like
        /// something to clean up. It is not: undo restores the room with its id UNCHANGED (SettlementUndo is a
        /// whole-floor snapshot; TryUndo replaces Rooms wholesale but every Id survives), and an unchanged id
        /// is exactly what lets the interior re-attach itself the next time something reads it. Deleting the
        /// orphan here would make Ctrl+Z silently LOSSY — the DM's authored interior traded for a few
        /// kilobytes of save file — to fix a leak a prior review already confirmed can never re-attach to a
        /// DIFFERENT building (the only writer of OwnerRoomId clears the undo stack on the same path, and
        /// regeneration deletes interiors before minting new ids). Leave it, and leave this comment, so the
        /// next reader does not "fix" it.</summary>
        void ResolveEraseConfirm(bool ok, InteriorFloor floor, List<(int i, int j)> cells)
        {
            eraseConfirmPending = false;
            bool hadPreview = renderer is SettlementVolumeRenderer volConfirm && volConfirm.ClearPreviews();
            // THE BINDING MAY HAVE MOVED WHILE THE DIALOG STOOD (whole-branch re-review). This callback holds
            // a CAPTURED floor, and Bind can run between Show and the answer — the host re-Binds on its own
            // refreshes, and nothing about a modal dialog prevents that. Committing into a floor that is no
            // longer on screen would edit a town the DM is not looking at, and `undo` has been Clear()ed by
            // that same Bind, so the snapshot this dialog was deciding the fate of is already gone: neither
            // branch below can do anything honest. Treat it as a cancel that has nothing left to roll back —
            // the preview is already down (above), which is the only visible state still owed.
            if (floor != null && !ReferenceEquals(floor, BoundLevel)) return;
            bool committed = ok && floor != null && SettlementBrushOps.Erase(floor, cells) > 0;
            if (committed)
            {
                CommitSettlementStreets();
                Refresh();
                OnGraphMutated?.Invoke();
            }
            else
            {
                undo.Discard();
                if (hadPreview) RepositionNow(floor, RoomLinkGeometry.RoutingMode.Fast);
            }
        }

        /// <summary>Removes the selected room (DungeonOps also strips its corridors and any secrets
        /// anywhere in the dungeon that targeted it), clears selection, rebuilds.</summary>
        public void DeleteSelected()
        {
            if (SelectedRoomId == 0 || dungeon == null) return;
            DungeonOps.RemoveRoom(dungeon, levelIndex, SelectedRoomId);
            CommitSettlementStreets();
            SelectRoom(0);   // clears via the same path as a background click — fires OnRoomSelected(0) so
                             // the host drops the deleted id too
            Refresh();
            OnGraphMutated?.Invoke();
        }

        /// <summary>Repair the town's street invariant after an edit that could have broken it — a placed,
        /// moved or deleted building (DM findings ·4 and ·9). ONE expression, three callers, so the rule
        /// cannot drift between them; sub-project C's brush strokes get the same entry point.
        ///
        /// No-ops on anything that is not a settlement, and on a settlement with no SettlementParams. The
        /// repair itself is SettlementStreetOps.EnsureAccess, which is idempotent — calling this after an
        /// edit that changed nothing costs one pass and writes nothing, PROVIDED the floor already satisfied
        /// the invariant. That proviso matters here specifically: a migrated v9 town carries ZERO stored
        /// street cells, so the FIRST time any of these three sites fires on it, this is not a no-op at
        /// all — it bootstraps and writes a whole street network (see MissingAccess's bootstrap). Load
        /// already ran this once by the time the DM can reach these sites, so in practice they see the
        /// already-repaired floor, but a caller must not assume "changed nothing" implies "writes
        /// nothing" from this doc alone.</summary>
        void CommitSettlementStreets()
        {
            if (dungeon == null || dungeon.Kind != InteriorKind.Settlement) return;
            var lvl = BoundLevel;
            if (lvl?.SettlementParams == null) return;
            SettlementStreetOps.EnsureAccess(lvl);
        }

        /// <summary>Adds a Normal room at the canvas center, selects it, rebuilds.</summary>
        public Room AddRoomAtCenter()
        {
            var lvl = BoundLevel;
            if (lvl == null) return null;
            // SETTLEMENT (Task 8, handoff b — the THIRD write of that class, beyond the two the handoff named):
            // «+ Здание» is on the settlement toolbar (DungeonEditorScreen.RefreshToolbar's free-edit branch),
            // and DungeonOps.AddRoom writes a TypeId 1 room — a BUILDING, which Allocate's anchor pass counts —
            // at the fixed canvas centre (0.5, 0.5), which is not a cell centre. Captured before the add for
            // the usual reason: the new room could itself be the min-X/min-Y building.
            var lattice = LatticeFor(lvl);
            var room = DungeonOps.AddRoom(lvl, 0.5f, 0.5f);
            SnapToLattice(lattice, room);
            // BUILDING (spec C6 / user 2026-07-19): a + room must become PART of the building, never float in
            // empty space outside the contour — attach it flush to the nearest room, so the footprint grows to
            // wrap it. The placement is FINAL — we do NOT set lastAnchorRoomId, so BeginCascade's anti-overlap
            // nudge does not drag the new room off its chosen spot. Dungeons keep their previous behaviour
            // (Separate cascade handles a new room as before).
            //
            // Only the GROUND floor is reachable here for a building: a building's UPPER floors are
            // GENERATE-ONLY, and RefreshToolbar builds them a stepper + «Перегенерировать» toolbar with NO
            // «+ Комната» button at all (DungeonEditorScreen.RefreshToolbar). The upper-floor branch this used
            // to carry — CompactLayout.PlaceNewRoomInContour, placing the room at the freest spot inside floor
            // 0's contour — was therefore dead, and its comment described a button that no longer exists. That
            // primitive is still in CompactLayout, self-tested, for the day an upper-floor «+» comes back.
            if (dungeon != null && dungeon.Kind == InteriorKind.Building)
                CompactLayout.AttachNewRoom(lvl, room.Id);
            // SETTLEMENTS NO LONGER REACH THIS METHOD (Task 8b). «+ Здание» now ARMS click-to-place
            // (DungeonEditorScreen.RefreshToolbar routes a settlement to TogglePlacement) and the building is
            // created by PlaceHoveredBuilding on the cell the DM clicked, so the fixed (0.5, 0.5) centre that
            // made this path a problem is gone at the root. This is the ONLY call site of AddRoomAtCenter —
            // verified by grep — so nothing else can bring a settlement back here.
            //
            // The `lastAnchorRoomId = room.Id` that commit 31193f1 set here for a settlement was REMOVED with
            // that change. Its sole job was to let BeginCascade's anti-overlap nudge shove the new building off
            // whichever occupied cell (0.5, 0.5) happened to snap onto — a workaround for a placement the DM
            // did not choose. Nothing else read it: the field's only other writer is OnEndDrag, and its only
            // readers are BeginCascade's two branches, neither of which needs an add to have set it (the
            // nudge/leash simply no-op on an id that resolves to no room).
            //
            // SnapToLattice above is kept: it is correct and free if a future caller ever does add a
            // settlement room here, and it is what stops an off-lattice room from re-anchoring the whole grid.
            Refresh();
            SelectRoom(room.Id);
            OnGraphMutated?.Invoke();
            return room;
        }

        // ── Input → area-local point; hit-test and screen→norm now live on the active renderer (Task 6) ──

        /// <summary>Pointer screen position → this renderer's local px. False if the renderer is missing or
        /// its rect has not laid out (never act on a garbage sample). Everything past this point — local →
        /// tile, tile → room id / tile → normalized — is the renderer's own job (HitRoomId,
        /// TryAreaToNorm), so a non-projection renderer (Task 7) can hit-test and map in its own space.</summary>
        bool TryPointerToAreaLocal(PointerEventData data, out Vector2 local)
            => TryScreenToAreaLocal(data.position, out local);

        /// <summary>The screen→area-local step itself, split out of TryPointerToAreaLocal (Task 8b) so the
        /// EVENT path (click/drag, which has a PointerEventData) and the POLLED path (the placement hover,
        /// which reads Mouse.current) share ONE copy of the readiness gates. Two copies would be free to drift,
        /// and hover/click disagreeing about whether a point is usable is precisely the failure this feature
        /// must not have.</summary>
        bool TryScreenToAreaLocal(Vector2 screenPos, out Vector2 local)
        {
            local = default;
            if (renderer == null || renderer.Area == null) return false;
            // An unfitted projection (PxPerTile == 0, before the first ResolveProjection) makes
            // LocalToTile return (0,0) by design. Acting on that would clamp a dragged room to the
            // corner. The rect can be valid a frame before LateUpdate fits — reject that window.
            if (renderer.Projection.PxPerTile <= 0f) return false;
            var area = renderer.Area;
            if (area.rect.width <= 0f || area.rect.height <= 0f) return false;
            // ScreenPointToLocalPointInRectangle returns pivot-relative coords; the projection's local
            // space is CENTRE-relative. area is stretched with a 0.5 pivot, so they already coincide —
            // this is the same assumption DungeonGraphView.PointCenter made.
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screenPos, null, out local);
        }

        public void OnPointerClick(PointerEventData data)
        {
            var lvl = BoundLevel;
            if (lvl == null) return;
            // Release of a drag — not a click. Read data.dragging; do NOT consume draggingRoomId here.
            // Unity's release order is pointerUp → pointerCLICK → endDrag, so this handler runs BEFORE
            // OnEndDrag. Clearing draggingRoomId here would make OnEndDrag's guard swallow the
            // OnGraphMutated that drives the cascade — a silent no-settle-after-drag regression. And
            // because pointerPress == pointerDrag (this component is both handlers on one GameObject),
            // eligibleForClick is never cleared, so this click DOES fire on every in-place release.
            // data.dragging is still true here; the input module clears it only after endDrag.
            if (data.dragging) return;

            // «+ Здание» armed (Task 8b): the click is CONSUMED by placement mode either way — it never
            // selects a room and never clears the selection. Deliberately before the pointer is mapped: the
            // commit uses the STORED hover cell (the one currently painted green/red), not a fresh sample of
            // this event's position. See PlaceHoveredBuilding.
            //
            // LEFT BUTTON ONLY (Task 8b Minor 4 fix): armed placement is a left-click gesture, matching the
            // POI-placement precedent on the world map (PoiInteractionController.Update gates its own press on
            // Mouse.current.leftButton). Scoped to the ARMED branch only — an unarmed right-click still selects
            // exactly as before; this must not touch that path.
            //
            // A BRUSH CONSUMES THE CLICK TOO (task review Important): the brush owns the DRAG
            // (OnBeginDrag/OnDrag/OnEndDrag), not the click, so a press-release below the drag threshold must
            // not fall through to select a room or — worse, on a double-click — navigate into a building's
            // interior mid-painting. DM ruling, checkpoint 1: a single dab paints ONE cell — see DabBrush.
            if (PlacementArmed || ActiveBrush != SettlementBrush.None)
            {
                if (data.button != PointerEventData.InputButton.Left) return;
                if (ActiveBrush != SettlementBrush.None) { DabBrush(); return; }
                PlaceHoveredBuilding();
                return;
            }

            if (!TryPointerToAreaLocal(data, out var local)) return;
            int id = renderer.HitRoomId(local, lvl);
            // Background → clear selection. Clears lastPlacedRoomId too (final-review fix): this branch
            // returns before the plain fallthrough at the bottom, so without it the field's doc ("the plain
            // fallthrough clears it") would be true only for clicks that hit a room. Harmless either way —
            // the guard below also requires an id MATCH — but code and comment now say the same thing.
            if (id == 0) { lastPlacedRoomId = 0; SelectRoom(0); return; }

            // Double-click opens the room's battle map — the same shortcut a POI already has on the world
            // map. clickCount == 2 matches Notes' DoubleClickHandler, the project's existing convention.
            // Gated on !LinkMode on purpose: while «Связать» is armed both clicks are link picks, and
            // hijacking the second one would silently swallow half of a linking gesture. The first click
            // of the pair has already selected the room, so the inspector is on the right room either way.
            if (data.clickCount == 2 && !LinkMode)
            {
                SelectRoom(id);
                // Reflex-double-click guard (Task 8b Minor 2 fix): click 1 of this pair was
                // PlaceHoveredBuilding, which disarms the mode but does not consume the click sequence, so
                // this second click reaches here as an ordinary double-click ON THE ROOM JUST PLACED — which
                // would immediately open its interior and navigate away from the town. Swallow exactly that
                // one pairing; lastPlacedRoomId is cleared below on the next plain click, so a later,
                // deliberate double-click on the same room still opens it.
                if (id == lastPlacedRoomId) return;
                OnRoomDoubleClicked?.Invoke(id);
                return;
            }
            lastPlacedRoomId = 0;
            OnRoomActivated(id);
        }

        public void OnBeginDrag(PointerEventData data)
        {
            // TASK 9, defence in depth: ConfirmDialog's full-screen backdrop already keeps this event from
            // ever firing while an erase confirm is pending (see eraseConfirmPending's own doc) — confirmed at
            // the source, not assumed — but a guard here costs nothing and does not depend on that assumption
            // holding forever.
            if (eraseConfirmPending) return;
            var lvl = BoundLevel;
            if (lvl == null) return;
            // «+ Здание» ARMED = no dragging (final-review fix). OnPointerClick already routes the whole click
            // into placement, so a press-and-drag while armed used to place nothing yet still pick up and MOVE
            // a house — with the green preview quad tracking the cursor over it. Confusing, and the DM will hit
            // it: "press on the cell I want" and "press and slide a little" are the same gesture on a trackpad.
            // Leaving draggingRoomId at 0 is the whole suppression — OnDrag and OnEndDrag both early-return on
            // it, so no house moves and no settle fires. The gesture places NOTHING either, exactly as before
            // this fix: OnPointerClick's `data.dragging` gate swallows any drag-release. The mode stays armed
            // with the preview live, so the DM just clicks again — a drag is deliberately not a placement
            // gesture, and turning it into one would mean reordering that gate ahead of the shipped drag path.
            if (PlacementArmed) return;
            // Building UPPER floors are GENERATE-ONLY (spec stairwell stage B): rooms can't be dragged — the
            // floor is (re)generated around the column. Leaving draggingRoomId at 0 makes OnDrag a no-op.
            if (dungeon != null && dungeon.Kind == InteriorKind.Building && levelIndex > 0) return;

            // A BRUSH CLAIMS THE GESTURE. While one is armed a drag paints; it never moves a building. The
            // existing `if (PlacementArmed) return;` in OnDrag is the precedent for an armed mode owning the
            // pointer, and this is the same rule for a sibling mode.
            if (ActiveBrush != SettlementBrush.None)
            {
                var lvlB = BoundLevel;
                var volB = renderer as SettlementVolumeRenderer;
                // Same containment guard UpdatePlacement uses before storing a hover cell (task review
                // Minor): TryAreaToCell is documented unbounded, so without this a press outside the
                // renderer's own rect (the hit-plate covers the whole map area, not just the drawn panel —
                // see UpdatePlacement's own doc) would still resolve to SOME cell instead of refusing.
                if (lvlB?.SettlementParams == null || volB == null || volB.Area == null
                    || !RectTransformUtility.RectangleContainsScreenPoint(volB.Area, data.position, null)
                    || !TryPointerToAreaLocal(data, out var localB) || !volB.TryAreaToCell(localB, out int bi, out int bj))
                    return;
                undo.PushSnapshot(lvlB);                 // BEFORE anything mutates
                strokeCells = new List<(int i, int j)>();
                strokeLastCell = (bi, bj);
                SettlementBrushOps.AppendSegment(strokeCells, strokeLastCell, strokeLastCell);
                // The live preview (task 3b): drawn as Building, never written to the floor until the release
                // commits it. BY REFERENCE, like dragStreetPreview — strokeCells keeps growing and the
                // renderer re-reads it on every rebuild, so no copy is made. Road's own live channel is fed the
                // same way (Task 5). Building's own preview must not still be showing once the DM has switched
                // brushes mid-drag (this is the FIRST sample of a brand new stroke, so there is nothing stale
                // to inherit either way).
                volB.PreviewBuildings = ActiveBrush == SettlementBrush.Building ? strokeCells : null;
                // The Road brush's own live channel (Task 5) — sub-project B's PreviewStreets, fed the same
                // way PreviewBuildings is: BY REFERENCE, so the renderer re-reads the growing list on every
                // rebuild. Safe alongside dragStreetPreview's own writes to the same property: a brush stroke
                // and a footprint drag can never overlap, because this branch RETURNS before draggingRoomId is
                // ever assigned, so ArmFootprintDrag (the only other writer) never runs for this gesture.
                volB.PreviewStreets = ActiveBrush == SettlementBrush.Road ? strokeCells : null;
                // THE ERASER'S OWN LIVE CHANNEL (Task 8) — the subtractive twin of the two above, and it cannot
                // be fed `strokeCells` by reference the same way: a removal is not expressible as "draw these
                // cells", and Erase refuses SEQUENTIALLY (CanErase re-asked after every removal), so what the
                // preview must show is "the cells Erase has ACTUALLY removed so far", not "the cells the stroke
                // has covered so far". eraseScratch is a throwaway CLONE of the floor, run one new cell at a
                // time as the stroke grows; erasePreview collects exactly the cells that scratch run removed.
                // See the two fields' own doc for why a clone (not the real floor) and why incremental (not a
                // re-run of the whole stroke every sample, which would just be this same loop done more work).
                if (ActiveBrush == SettlementBrush.Erase)
                {
                    eraseScratch = SettlementUndo.CloneFloor(lvlB);
                    erasePreview = new List<(int i, int j)>();
                    var one = new List<(int i, int j)> { strokeLastCell };
                    if (SettlementBrushOps.Erase(eraseScratch, one) == 1) erasePreview.Add(strokeLastCell);
                    volB.PreviewErased = erasePreview;
                }
                else
                {
                    eraseScratch = null;
                    erasePreview = null;
                    volB.PreviewErased = null;
                }
                RepositionNow(lvlB, RoomLinkGeometry.RoutingMode.Fast);
                return;
            }

            if (!TryPointerToAreaLocal(data, out var local)) return;
            draggingRoomId = renderer.HitRoomId(local, lvl);
            ArmFootprintDrag(lvl, local);
        }

        /// <summary>Decide whether this gesture is a FOOTPRINT drag, and if so snapshot what it needs.
        ///
        /// A footprint drag needs three things to exist and it takes all three or none: a settlement bound, the
        /// volumetric renderer active (it owns the cell lattice), and a resolvable press cell. Anything short
        /// of that leaves dragFootprint false — and for a SETTLEMENT that means the drag does nothing at all
        /// (see OnDrag), which is the right degradation: writing a point into a footprint town would move the
        /// room's mark without moving its tiles, exactly the defect this task exists to remove.
        ///
        /// The footprint is read through SettlementTileGrid.FootprintOf, the canonical read — the SAME call
        /// that decided which tiles were drawn and which room HitRoomId just returned. So a room with no cells
        /// (rule a) or a stale single cell (rule b) is snapshot as the one cell it VISIBLY occupies, and the
        /// first accepted translation writes that back as real data: the drag self-heals such a room instead of
        /// inheriting its inconsistency.
        ///
        /// A DUNGEON OR BUILDING INTERIOR NEVER ARMS THIS. Their drags stay free and continuous, byte-identical
        /// to before — the Kind test below is the whole gate.</summary>
        void ArmFootprintDrag(InteriorFloor lvl, Vector2 areaLocal)
        {
            dragFootprint = false;
            dragAnchorCell = (0, 0);
            dragAppliedDelta = (0, 0);
            dragOriginCells = null;
            // Same clear OnEndDrag does on the teardown side (final-review fix), now THROUGH ClearPreviews()
            // (Task 8, Step 4). A drag interrupted before OnEndDrag — the pointer leaving this hit-plate
            // mid-gesture, same shape as the draggingRoomId-stranding case OnEndDrag's own comment names — used
            // to leave the LAST drag's preview road on a renderer this controller shares across every interior
            // it binds to, so an unrelated town's next repaint would still draw a phantom street. Not in
            // OnDisable: that is `=> DisarmPlacement();`, which early-returns on `!PlacementArmed` and so would
            // never run on this path at all.
            //
            // REPAINT WHEN SOMETHING WAS ACTUALLY LIVE, same contract as every other ClearPreviews() call site
            // but Bind: this runs at the tail of every plain (non-brush) OnBeginDrag, which otherwise never
            // repaints on this path, so a leftover channel from an interrupted gesture would stay drawn with
            // nothing else to clean it up.
            dragStreetPreview = null;
            if (renderer is SettlementVolumeRenderer volReset && volReset.ClearPreviews())
                RepositionNow(lvl, RoomLinkGeometry.RoutingMode.Fast);
            if (draggingRoomId == 0) return;
            if (dungeon == null || dungeon.Kind != InteriorKind.Settlement) return;
            var vol = renderer as SettlementVolumeRenderer;
            if (vol == null || !vol.TryAreaToCell(areaLocal, out int ai, out int aj)) return;
            var room = lvl.GetRoom(draggingRoomId);
            if (room == null) return;
            dragOriginCells = SettlementTileGrid.FootprintOf(room);
            if (dragOriginCells.Count == 0) return;   // nothing to translate — leave the room alone
            // A GATE anchors on its OWN cell, not on the pressed one. Every other room type translates by
            // "the press cell follows the pointer", which needs the press cell as the anchor; a gate instead
            // LANDS ON the wall cell nearest the pointer (see TranslateFootprintTo), and that is only the
            // right cell if the delta is measured from the gate's own cell.
            dragAnchorCell = room.TypeId == 0 ? dragOriginCells[0] : (ai, aj);
            dragFootprint = true;
        }

        /// <summary>Translate the dragged footprint so the press cell follows the pointer — or refuse, and move
        /// nothing at all. THE one expression that decides a settlement drag, called from exactly two places:
        /// OnDrag (every sample, which is what the DM watches) and OnEndDrag (the release point). The preview
        /// the DM sees and the accept/reject the drop applies are therefore the same code, not two rules kept
        /// in agreement by hand.
        ///
        /// WHAT REJECTION LOOKS LIKE, and it is deliberately silent: the building simply stops following the
        /// cursor and stays on the last cells that were accepted. There is no snap-back to where the gesture
        /// started (the DM would lose a move they had already watched succeed) and no ghost outline (a
        /// multi-cell red preview is arc 2's drag-to-draw machinery, not this task's). Releasing over a blocked
        /// cell commits exactly what is already on screen — the drop cannot surprise, because the drop applies
        /// the same verdict the last sample did.
        ///
        /// CELLS ARE THE SOURCE OF TRUTH; THE POINT IS DERIVED FROM THEM. Room.X/Y is rewritten from the
        /// translated cells, never carried along independently, because SettlementTileGrid.FootprintOf's rule
        /// (b) treats a SINGLE-cell footprint that disagrees with its room's point as stale and re-derives the
        /// footprint FROM the point — so a 1x1 whose cells moved but whose point did not would be dragged right
        /// back on the very next rebuild. The point is the REPRESENTATIVE cell's centre, matching
        /// SettlementGenerator.BuildFloor (the only producer of multi-cell footprints) rather than
        /// SettlementMigration.RederivePositions' bbox centre; the two agree exactly for one cell, and for many
        /// cells this one keeps a generated building's stored point unchanged under a zero-delta drag instead
        /// of shifting it to a different convention the first time it is touched. Representative commutes with
        /// Translate (the row-major minimum of a translated set is the translated minimum), so the derived
        /// point moves by exactly the same delta as the cells.</summary>
        void TranslateFootprintTo(InteriorFloor lvl, Room room, Vector2 areaLocal)
        {
            var vol = renderer as SettlementVolumeRenderer;
            if (vol == null || !vol.TryAreaToCell(areaLocal, out int ci, out int cj)) return;
            // A GATE NEVER LEAVES THE WALL (DM finding ·10). The pointer names a cell anywhere in the town;
            // the gate goes to the wall cell nearest it, so the gesture SLIDES the gate along the ring. When
            // there is no wall to slide along the gate simply does not move — the same silent refusal every
            // other blocked translation gets.
            if (room.TypeId == 0)
            {
                if (!vol.TryNearestWallCell(ci, cj, out int wi, out int wj)) return;
                ci = wi; cj = wj;
            }
            var delta = (i: ci - dragAnchorCell.i, j: cj - dragAnchorCell.j);
            if (delta == dragAppliedDelta) return;   // same cell as last time — nothing to re-decide
            var moved = SettlementFootprint.Translate(dragOriginCells, delta.i, delta.j);
            if (!vol.AreCellsFree(moved, room.Id)) return;   // REJECTED — the building does not move

            room.Cells = SettlementFootprint.Encode(moved);
            var rep = SettlementFootprint.Representative(moved);
            room.X = SettlementFootprint.CenterOf(rep.i);
            room.Y = SettlementFootprint.CenterOf(rep.j);
            dragAppliedDelta = delta;
            // The building has just moved, so the road it needs may have changed. PURE — MissingAccess writes
            // nothing, so nothing accumulates across samples: each one starts from the same stored streets.
            dragStreetPreview = SettlementStreetOps.MissingAccess(lvl);
            vol.PreviewStreets = dragStreetPreview;
            RepositionNow(lvl, RoomLinkGeometry.RoutingMode.Fast);
        }

        public void OnDrag(PointerEventData data)
        {
            if (ActiveBrush != SettlementBrush.None)
            {
                if (strokeCells == null) return;
                var volD = renderer as SettlementVolumeRenderer;
                // Same containment guard as OnBeginDrag's brush branch (task review Minor): without it a
                // stroke dragged off the panel keeps appending cells (TryAreaToCell is unbounded and
                // IsPlaceable(None) is true off-grid), trailing a house off the map and forcing a
                // whole-town rescale.
                if (volD == null || volD.Area == null
                    || !RectTransformUtility.RectangleContainsScreenPoint(volD.Area, data.position, null)
                    || !TryPointerToAreaLocal(data, out var localD)
                    || !volD.TryAreaToCell(localD, out int di2, out int dj2)) return;
                if ((di2, dj2) == strokeLastCell) return;
                // BEFORE appending (Task 8): AppendSegment INTERPOLATES, so one sample of a fast drag can add
                // several cells, not just (di2, dj2) itself. The scratch run below has to see every one of
                // them, in order, or the preview would show fewer removed cells than the release actually
                // removes on a fast flick — exactly the lie this whole feature exists to kill.
                int strokeCountBefore = strokeCells.Count;
                SettlementBrushOps.AppendSegment(strokeCells, strokeLastCell, (di2, dj2));
                strokeLastCell = (di2, dj2);
                // Same live preview as OnBeginDrag's brush branch above, sampled again on every drag frame:
                // strokeCells is handed over BY REFERENCE and keeps growing, and strokeLastCell is an ABSOLUTE
                // lattice index (SettlementFootprint's lattice, not an array offset), so the grid's extent
                // growing mid-stroke cannot corrupt interpolation — no re-anchoring needed, the same property
                // PreviewStreets already relies on during a footprint drag.
                volD.PreviewBuildings = ActiveBrush == SettlementBrush.Building ? strokeCells : null;
                volD.PreviewStreets = ActiveBrush == SettlementBrush.Road ? strokeCells : null;
                // THE ERASER'S OWN LIVE CHANNEL (Task 8), same construction as OnBeginDrag's first cell: run
                // Erase on the SAME scratch clone for every cell AppendSegment just added (NOT deduped — a
                // self-crossing stroke lists a cell twice, and the release-time batch (OnEndDrag) processes the
                // duplicate too, per Erase's own gesture-order doc, so skipping it here would desynchronise the
                // incremental preview from the batch commit for that one shape). eraseScratch is null for every
                // brush but Erase (OnBeginDrag only sets it for Erase), so this loop is a no-op then.
                int erasedCountBefore = erasePreview?.Count ?? 0;
                if (eraseScratch != null)
                    for (int k = strokeCountBefore; k < strokeCells.Count; k++)
                    {
                        var one = new List<(int i, int j)> { strokeCells[k] };
                        if (SettlementBrushOps.Erase(eraseScratch, one) == 1) erasePreview.Add(strokeCells[k]);
                    }
                volD.PreviewErased = erasePreview;
                // Building/Road always repaint here — every new sample changes what is drawn. The Erase brush
                // only needs it when the scratch run actually removed something new: a sample whose newly
                // appended cells were ALL refused (a stroke reversing back over ground it just crossed, or
                // cells CanErase never allowed in the first place) changes nothing drawn, and skipping the
                // rebuild then is a real saving — this path runs on every mouse-move sample of a drag, not once
                // per stroke — never an approximation that could leave the preview stale.
                bool eraseGrew = (erasePreview?.Count ?? 0) != erasedCountBefore;
                if (ActiveBrush != SettlementBrush.Erase || eraseGrew)
                    RepositionNow(BoundLevel, RoomLinkGeometry.RoutingMode.Fast);
                return;
            }

            if (draggingRoomId == 0) return;
            // Second half of the "armed = no dragging" rule above. OnBeginDrag is the LIVE gate (nothing can
            // arm placement mid-gesture today — TogglePlacement is only reachable from the toolbar button);
            // this one keeps the rule true if a drag ever does survive into an armed mode, rather than letting
            // a half-suppressed gesture move a house.
            if (PlacementArmed) return;
            var lvl = BoundLevel;
            var room = lvl?.GetRoom(draggingRoomId);
            if (room == null) return;
            if (!TryPointerToAreaLocal(data, out var local)) return;

            // SETTLEMENT (Task 7): a whole FOOTPRINT translates by a cell delta, or nothing moves. This is the
            // early return that retires the old snap-a-point-and-repair-later machinery for a town — the
            // TryAreaToNorm → clamp → SnapToLattice sequence below no longer runs for a settlement at all, and
            // with it goes the last consumer of the anti-overlap repair that BeginCascade had already dropped.
            // Nothing after this point in the method applies to a town: the corridor leash is already excluded
            // for a settlement (see below), and TranslateFootprintTo does its own RepositionNow only when the
            // model actually changed.
            //
            // NOT REACHED WHEN dragFootprint IS FALSE ON A SETTLEMENT — that combination means ArmFootprintDrag
            // could not resolve a lattice, and a settlement must then move NOTHING rather than fall through to
            // the point path. See ArmFootprintDrag.
            if (dungeon != null && dungeon.Kind == InteriorKind.Settlement)
            {
                if (dragFootprint) TranslateFootprintTo(lvl, room, local);
                return;
            }

            // FALSE means the renderer genuinely cannot place this point (no tile grid drawn yet, degenerate
            // projection) — nx/ny are meaningless then, so bail rather than write a corner position.
            if (!renderer.TryAreaToNorm(local, out float nx, out float ny)) return;

            // A DUNGEON or BUILDING interior only: LatticeFor is null for both, so SnapToLattice is a no-op and
            // the clamp stands alone, byte-identical to what shipped. The pair is kept rather than collapsed
            // because it is the correct guard the moment any other Kind reaches here.
            var lattice = LatticeFor(lvl);
            room.X = Mathf.Clamp(nx, DragClampMin, DragClampMax);
            room.Y = Mathf.Clamp(ny, DragClampMin, DragClampMax);
            SnapToLattice(lattice, room);

            // BUILDING (spec C4): the room moves FREELY with the cursor — NO corridor leash — so the DM can
            // pull it right out of the contour and watch C2' flag it live (RepositionRooms re-tests the
            // contour every sample). On release (BeginCascade) the ONLY correction is anti-overlap on THIS
            // room; it otherwise stays exactly where dropped and no other room ever moves.
            // DUNGEON: stitched-together feel — a corridor may not stretch past MaxCorridorTiles, so dragging
            // this room drags its linked rooms along, and they drag theirs. Runs per drag sample (live),
            // unlike the cascade — the pull must be felt while moving, not on release. The dragged room is the
            // anchor and never yields.
            // Settlements skip the leash too (final-review fix I3, same rationale as BeginCascade's Building
            // branch above): a settlement's streets can be far longer than MaxCorridorTiles, so leashing this
            // LIVE per-drag-sample pull would yank the whole town toward the cursor while dragging, not just
            // on release.
            if (dungeon == null || (dungeon.Kind != InteriorKind.Building && dungeon.Kind != InteriorKind.Settlement))
                DungeonLayout.EnforceCorridorLeash(lvl, draggingRoomId);
            RepositionNow(lvl, RoomLinkGeometry.RoutingMode.Fast);
        }

        public void OnEndDrag(PointerEventData data)
        {
            // Placed BEFORE the draggingRoomId guard below, deliberately: a brush stroke never sets
            // draggingRoomId (OnBeginDrag's brush branch returns before that assignment), so it stays 0 for
            // the whole gesture. Reaching this after the guard would let it swallow every brush stroke's
            // commit, leaking strokeCells and stranding the snapshot OnBeginDrag already pushed.
            if (ActiveBrush != SettlementBrush.None)
            {
                // HOISTED ABOVE the commit block below (review Important 1), now THROUGH ClearPreviews()
                // (Task 8, Step 4): Refresh()/OnGraphMutated there rebuild the grid — through RepositionRooms ->
                // SettlementTileGrid.Build(lvl, PreviewStreets, PreviewBuildings, PreviewErased) — while any of
                // the three still aliases strokeCells/erasePreview, so every cell the commit REFUSED (dropped
                // by the 4-connectivity repair, by gate ownership, by the off-field bound, or simply never
                // reached by the scratch run) would draw as a live tile, wall ring included, until some
                // unrelated edit repaints. This branch RETURNS before ever reaching the general clear further
                // down (see the doc at the top of this method), so it cannot be relied on to clean this up
                // either. Cleared here, ALL THREE on the same line, for the same reason — Task 3b's review
                // found this exact defect for PreviewBuildings alone, PreviewStreets was the twin channel with
                // the twin hazard, and PreviewErased is the third instance of the identical shape. strokeCells
                // itself stays exactly where it was below — PaintBuilding/PaintRoad/Erase still need it.
                //
                // CAPTURED as hadPreview, not discarded: clearing is not enough by itself (the whole-branch
                // review's fourth finding, and the reason Step 4 exists) — ONLY the `changed` path below
                // repaints, so a stroke that commits nothing would otherwise leave its already-cleared preview
                // cells still drawn on screen (the renderer's `grid` field is stale until something rebuilds
                // it), AND poison the next hover verdict: a Building-brush hover reads that stale `grid` as
                // still missing a house the eraser only PREVIEWED removing, paints the cell green, and a dab
                // there founds a room on top of one that was never actually erased. See the repaint line below
                // the commit block, which exists for exactly this case.
                var lvlE = BoundLevel;

                // TASK 9: ask before destroying an authored building or one carrying an interior — BEFORE
                // touching hadPreview/ClearPreviews below and before strokeCells/eraseScratch are nulled for
                // the ordinary (non-confirm) path. The preview MUST stay drawn while the dialog is up (the DM
                // reads it while looking at exactly these cells), so this whole block runs ahead of the
                // ClearPreviews() call that every other path takes.
                //
                // eraseScratch REUSED, not re-run: OnBeginDrag/OnDrag already ran the whole stroke against it,
                // one new cell at a time, for the live preview (erasePreview) — the exact same computation
                // OnEndDrag's own commit below performs in one batch (Task 7's gesture order is what makes the
                // two agree, cell for cell; see eraseScratch's own doc). RoomsDestroyedBy is therefore a pure
                // diff over two floors that already exist, not a second run of the stroke.
                if (ActiveBrush == SettlementBrush.Erase && strokeCells != null && strokeCells.Count > 0
                 && lvlE != null && eraseScratch != null)
                {
                    var named = NamedLoss(SettlementBrushOps.RoomsDestroyedBy(lvlE, eraseScratch));
                    if (named.Count > 0)
                    {
                        // CAPTURED for the callback (this branch's own known trap): strokeCells/eraseScratch
                        // are nulled right here, exactly where the ordinary path always nulled them at the
                        // tail of this method, so a callback that read the FIELDS instead of these locals would
                        // commit nothing and look like a dead button.
                        var capturedCells = strokeCells;
                        var capturedLevel = lvlE;
                        strokeCells = null;
                        eraseScratch = null;
                        erasePreview = null;    // the CONTROLLER's own reference only. The renderer's
                                                 // PreviewErased (and PreviewBuildings/PreviewStreets) keep
                                                 // drawing by THEIR OWN reference until ResolveEraseConfirm's
                                                 // ClearPreviews() call, on either answer — see requirement 1.
                        eraseConfirmPending = true;   // freezes UpdatePlacement's Ctrl+Z/Esc — see its own doc.
                        ConfirmDialog.Show(font, "Стереть?", EraseConfirmBody(named), "Стереть",
                            ok => ResolveEraseConfirm(ok, capturedLevel, capturedCells));
                        return;
                    }
                }

                // HOISTED ABOVE the commit block below (review Important 1), now THROUGH ClearPreviews()
                // (Task 8, Step 4): Refresh()/OnGraphMutated there rebuild the grid — through RepositionRooms ->
                // SettlementTileGrid.Build(lvl, PreviewStreets, PreviewBuildings, PreviewErased) — while any of
                // the three still aliases strokeCells/erasePreview, so every cell the commit REFUSED (dropped
                // by the 4-connectivity repair, by gate ownership, by the off-field bound, or simply never
                // reached by the scratch run) would draw as a live tile, wall ring included, until some
                // unrelated edit repaints. This branch RETURNS before ever reaching the general clear further
                // down (see the doc at the top of this method), so it cannot be relied on to clean this up
                // either. Cleared here, ALL THREE on the same line, for the same reason — Task 3b's review
                // found this exact defect for PreviewBuildings alone, PreviewStreets was the twin channel with
                // the twin hazard, and PreviewErased is the third instance of the identical shape. strokeCells
                // itself stays exactly where it was below — PaintBuilding/PaintRoad/Erase still need it.
                //
                // CAPTURED as hadPreview, not discarded: clearing is not enough by itself (the whole-branch
                // review's fourth finding, and the reason Step 4 exists) — ONLY the `changed` path below
                // repaints, so a stroke that commits nothing would otherwise leave its already-cleared preview
                // cells still drawn on screen (the renderer's `grid` field is stale until something rebuilds
                // it), AND poison the next hover verdict: a Building-brush hover reads that stale `grid` as
                // still missing a house the eraser only PREVIEWED removing, paints the cell green, and a dab
                // there founds a room on top of one that was never actually erased. See the repaint line below
                // the commit block, which exists for exactly this case.
                bool hadPreview = renderer is SettlementVolumeRenderer volEndBrush && volEndBrush.ClearPreviews();
                // A snapshot was pushed for THIS stroke iff strokeCells is non-null here: OnBeginDrag's brush
                // branch always calls undo.PushSnapshot immediately before creating strokeCells, with no path
                // between them that could skip the push, and nothing else in this class ever assigns
                // strokeCells a non-null value. Captured BEFORE strokeCells is nulled below.
                bool pushedSnapshot = strokeCells != null;
                bool changed = false;
                if (strokeCells != null && strokeCells.Count > 0 && lvlE != null)
                {
                    // `changed` must be true EXACTLY when the floor was mutated, because it now drives three
                    // separate things: the commit/repaint block below, OnGraphMutated, and the undo discard
                    // further down. A Road stroke that painted cells but reported false would leave the town
                    // unrepainted AND drop its own snapshot — the road would appear only after some unrelated
                    // edit, and Ctrl+Z would refuse to take it back. So each arm's verdict is the op's OWN
                    // report of what it did, never a re-derivation: PaintBuilding returns the room or null,
                    // PaintRoad returns how many NEW street cells it added, Erase returns how many it removed.
                    // Gating the WHOLE commit block on it — not just the discard below — means a refused/no-op
                    // stroke costs no wasted CommitSettlementStreets/Refresh/OnGraphMutated either, the same
                    // shape DabBrush already established for a single dab.
                    switch (ActiveBrush)
                    {
                        case SettlementBrush.Building:
                            changed = SettlementBrushOps.PaintBuilding(lvlE, strokeCells) != null;
                            break;
                        case SettlementBrush.Road:
                            changed = SettlementBrushOps.PaintRoad(lvlE, strokeCells) > 0;
                            break;
                        case SettlementBrush.Erase:
                            // Task 7's gesture order is what makes this batch equal the incremental scratch run
                            // above, cell for cell — see eraseScratch's own doc.
                            changed = SettlementBrushOps.Erase(lvlE, strokeCells) > 0;
                            break;
                    }
                    if (changed)
                    {
                        CommitSettlementStreets();
                        Refresh();
                        OnGraphMutated?.Invoke();
                    }
                }
                // THE OTHER HALF OF THE CONTRACT (Step 4): `changed`'s own block just above already repaints
                // through Refresh() when something committed. When it did NOT — the whole stroke refused,
                // lvlE null, or the outer `if` above never even ran — but a preview WAS live (hadPreview),
                // nothing else in this branch will ever repaint it away, so this is the one place that must.
                // Deliberately OUTSIDE the outer `if (strokeCells != null && ...)` block above (not an `else`
                // nested inside it): hadPreview can be true even when that block's own condition is false
                // (lvlE null, or an empty stroke), and nesting the repaint inside would miss exactly those
                // cases — the ones most likely to strand a preview with nothing left to clean it up.
                if (!changed && hadPreview && lvlE != null) RepositionNow(lvlE, RoomLinkGeometry.RoutingMode.Fast);
                // A stroke that changed nothing must not leave its snapshot on the stack (review Important 3):
                // Esc/brush-switch abandonment is handled by SetBrush's own Discard below, but a stroke that
                // reaches HERE with nothing committed — the whole stroke refused, lvlE null, or a Road/Erase
                // drag — must discard too, or the DM's next Ctrl+Z silently restores an identical state and
                // appears to do nothing. Gated on pushedSnapshot, NOT on `!changed` alone: if OnBeginDrag's own
                // guard failed (no press cell resolved), no snapshot was ever pushed for this gesture, and an
                // unconditional Discard here would drop an unrelated, earlier snapshot instead.
                if (pushedSnapshot && !changed) undo.Discard();
                strokeCells = null;
                eraseScratch = null;
                erasePreview = null;
                return;
            }

            if (draggingRoomId == 0) return;
            // THE DROP'S VERDICT — the same expression the live drag evaluates, on the release point (Task 7).
            // Not decoration: OnEndDrag carries its own pointer position, and Unity does not guarantee that an
            // OnDrag sample was delivered for it, so the release can genuinely name a cell no sample saw. When
            // it names one that was already applied, the delta test inside makes this an exact no-op; when it
            // names a blocked one, the refusal is the same refusal and the building keeps the cells the DM has
            // been looking at. Either way the drop can never commit a translation the drag would have refused,
            // because there is only one place that decision is made.
            if (dragFootprint && TryPointerToAreaLocal(data, out var local))
            {
                var lvl = BoundLevel;
                var room = lvl?.GetRoom(draggingRoomId);
                if (room != null) TranslateFootprintTo(lvl, room, local);
            }
            CommitSettlementStreets();
            // Clear on EVERY drag path, here and nowhere else. If the release lands outside this
            // hit-plate (over the toolbar, or a badge Button), no click fires at all — leaving the clear
            // to OnPointerClick would strand draggingRoomId set and swallow the next click.
            lastAnchorRoomId = draggingRoomId;
            draggingRoomId = 0;
            dragFootprint = false;
            dragOriginCells = null;
            dragStreetPreview = null;
            // Renderer-held preview state is EXTERNAL to this controller (same convention as
            // RoomsWithInterior) and nothing else clears it — without this the last drag's preview cells
            // would keep drawing as phantom streets on every subsequent RepositionRooms. EVERY channel dropped
            // alongside it now, through ClearPreviews() (Task 8, Step 4), even though this path is a ROOM drag
            // (a brush stroke never reaches here — see the brush branch's own return, above): defensive,
            // matching ArmFootprintDrag's identical reset on the OTHER gesture-start side. Repainted only when
            // something was actually live — the same contract every ClearPreviews() call site now shares.
            if (renderer is SettlementVolumeRenderer v && v.ClearPreviews())
                RepositionNow(BoundLevel, RoomLinkGeometry.RoutingMode.Fast);
            OnGraphMutated?.Invoke();
        }

        void OnRoomActivated(int id)
        {
            if (!LinkMode) { SelectRoom(id); return; }

            if (pendingLinkId == 0) { pendingLinkId = id; RefreshHighlights(); return; }

            int a = pendingLinkId;
            pendingLinkId = 0;
            if (a == id) { RefreshHighlights(); return; }   // same room twice — cancel silently, no dialog

            var lvl = BoundLevel;
            if (lvl == null) return;
            // authored: true — this IS the «Связать» action, the only path that hand-links two rooms
            // (see DungeonOps.HasAuthoredContent, which the regen/floor-delete confirm gates on).
            string reason = DungeonOps.AddCorridor(lvl, a, id, authored: true);
            if (reason != null)
            {
                RefreshHighlights();
                ConfirmDialog.ShowInfo(font, "Нельзя связать", reason);
            }
            else
            {
                Refresh();
                OnGraphMutated?.Invoke();
            }
        }

        void SelectRoom(int id)
        {
            SelectedRoomId = id;
            RefreshHighlights();
            OnRoomSelected?.Invoke(id);
        }

        void RefreshHighlights()
        {
            if (renderer == null) return;
            var lvl = BoundLevel;
            if (lvl == null) return;
            foreach (var r in lvl.Rooms)
                renderer.SetHighlight(r.Id, r.Id == SelectedRoomId || (LinkMode && r.Id == pendingLinkId));
        }
    }
}
