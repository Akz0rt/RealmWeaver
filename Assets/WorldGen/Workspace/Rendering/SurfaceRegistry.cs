using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Notes.Data;
using WorldGen.Notes.Rendering;
using WorldGen.Rendering;
using WorldGen.Rendering.Theme;
using WorldGen.Workspace.Data;

namespace WorldGen.Workspace.Rendering
{
    /// <summary>What a tab's content actually is, once WorkspaceController decides which SurfaceRef is
    /// active in a pane. One host instance serves EVERY tab of its Kind — there is no per-tab copy — but
    /// Show/Hide now carry the PANE INDEX that is asking, which is what lets a host serve BOTH panes at
    /// once behind the same interface: a multi-pane host keeps one slot per pane index (the shape Tasks 4
    /// and 6 give Page and Canvas), while a single-instance host records which pane it landed in and
    /// returns without acting when Hide names the other one.
    ///
    /// ALL FOUR IMPLEMENTATIONS NOW HONOUR THE INDEX, and the last one to start was CanvasSurfaceHost
    /// (Task 6): it keeps one expanded board PER PANE, the same shape Task 4 gave PageSurfaceHost. Through
    /// Task 5 it accepted the index and ignored it entirely — no per-pane slot, no memory of which pane it
    /// landed in — and WorkspaceController.SyncSurfaces carried a first-claim-wins guard to keep that from
    /// showing. Both are gone; nothing in this file is transitional any more. MapSurfaceHost and
    /// ScreenSurfaceHosts, whose single instance is permanent, record which pane they landed in instead and
    /// decline a Hide meant for the other one.
    ///
    /// "Parent yourself here" (Show's own parameter doc) is load-bearing, not a suggestion:
    /// WorkspaceOps.NormalizeSplit can promote Secondary into Primary's slot, and WorkspaceController.
    /// PaneContent(int) keeps naming the same PHYSICAL container per index regardless — so a host that
    /// only re-reads PaneContent(0) once would still point at the OLD container after a promotion. Every
    /// Show() call re-parents unconditionally, every time, so recomputing PaneContent(pane) fresh on each
    /// call (which WorkspaceController.SyncSurfaces does) makes promotion handled automatically.
    ///
    /// HOW MANY PANES A KIND ALLOWS IS NOT DECIDED HERE ANY MORE. It used to be, through a `ShareGroup`
    /// property every host returned and WorkspaceController.SyncSurfaces claimed focused-pane-first. That
    /// property is gone: SurfaceKindRules (Workspace/Data/SurfaceClaims.cs) is now the single place that
    /// answers both questions ShareGroup had fused into one object identity — "does this Kind allow more
    /// than one pane" (AllowsMultiplePanes) and "which PHYSICAL screen does it drive" (ScreenKeyOf, the
    /// reason Settlement/BuildingInterior/Dungeon cannot both be shown). SurfaceClaims.Resolve applies
    /// those rules away from UnityEngine, where the offline harness can test them, and hands SyncSurfaces
    /// a list of claims in priority order with the focused pane first; SyncSurfaces only APPLIES it. So a
    /// host is never asked to arbitrate a contest it cannot see, and never receives a Show for a pane the
    /// rules already ruled out.</summary>
    public interface ISurfaceHost
    {
        SurfaceKind Kind { get; }

        /// <summary>Show the surface identified by `id` inside `paneContent`, on behalf of pane `pane`. Must
        /// re-parent every call — see the class doc above. `pane` is the PHYSICAL pane index, the same index
        /// WorkspaceController.PaneContent(int) takes, and is what a later Hide(pane) is matched against.</summary>
        void Show(int pane, RectTransform paneContent, string id);

        /// <summary>Called when pane `pane` no longer shows this Kind — which is NOT the same as "nobody
        /// does". SyncSurfaces calls this for every registered host crossed with BOTH pane indices, so a
        /// host currently shown in the OTHER pane must return without touching anything. Through Task 5
        /// CanvasSurfaceHost was the one exception — it could not tell the panes apart at all and hid
        /// unconditionally, which was survivable only while it had nothing per-pane to lose. It has one
        /// board per pane now, and hiding both on a Hide meant for one of them would blank the pane the DM
        /// is still looking at.
        ///
        /// A host that does NOT know where it is shown must hide anyway, whichever pane asks. That case is
        /// not hypothetical: a Play-mode domain reload wipes every plain field while leaving whatever the
        /// host had made visible on screen (this arc's recurring defect family — see
        /// WorkspaceController.shellSuppressed's doc), and a host that declined to hide because it no longer
        /// remembered owning anything could never be retired again for the rest of the session.
        ///
        /// Must leave nothing visible behind — a host that only reparents on Show and never hides would
        /// linger in whatever pane it was last shown in, drawing over/behind whatever that pane shows
        /// next.</summary>
        void Hide(int pane);

        /// <summary>The display title for `id`, looked up fresh (not cached) — e.g. a page's current Name.
        /// Not yet wired to any call site as of Task 9; kept correct now so a future title-refresh path
        /// (a tab's title going stale after a rename) has something real to call.</summary>
        string TitleFor(string id);
    }

    /// <summary>Surface kind -> the one host object that shows/hides it. Task 9 registered Page and WorldMap;
    /// Task 10c adds the remaining five (PoiEditor/Settlement/BuildingInterior/Dungeon/BattleGrid) via
    /// ScreenSurfaceHosts below, so For() now returns a host for every SurfaceKind in a fully-built scene.
    /// It still returns null for a Kind whose backing screen was not found (a bare/partial scene), and
    /// WorkspaceController.SyncSurfaces still treats "no host for this Kind" as "nothing to show", not an
    /// error.</summary>
    public class SurfaceRegistry
    {
        readonly Dictionary<SurfaceKind, ISurfaceHost> hosts = new Dictionary<SurfaceKind, ISurfaceHost>();

        public void Register(ISurfaceHost host)
        {
            if (host == null) return;
            hosts[host.Kind] = host;
        }

        public ISurfaceHost For(SurfaceKind k) => hosts.TryGetValue(k, out var host) ? host : null;

        /// <summary>Every registered host, regardless of Kind — WorkspaceController.SyncSurfaces walks this
        /// CROSSED WITH both pane indices, and Hide(pane)s every pair no claim covers, without needing to
        /// track "what was shown last frame" itself.</summary>
        public IEnumerable<ISurfaceHost> All => hosts.Values;
    }

    /// <summary>Hosts the Page surface: ONE DocumentPageView PER PANE, each built inside that pane's own
    /// content area and never moved out of it. Not a MonoBehaviour — it has no per-frame work, unlike
    /// MapSurfaceHost below.
    ///
    /// THE SINGLE-INSTANCE LIMITATION IS GONE, and this class is where it was. Until the two-panes arc's
    /// Task 4 there was exactly one DocumentPageView in the project (NotesRootBuilder AddComponent-ed it onto
    /// its own GameObject and parked its root under a bare holding transform), and this host re-parented that
    /// one root into whichever pane's content area currently showed a Page tab. Two panes both showing a Page
    /// tab — an ordinary sequence: open a page, «Открыть рядом» a DIFFERENT one — therefore could not both
    /// render, and the only thing keeping the FOCUSED pane's page on screen was the transitional
    /// first-claim-wins guard in WorkspaceController.SyncSurfaces. Task 4 built the second view and narrowed
    /// that guard to Canvas, and Task 6 REMOVED IT OUTRIGHT once the board became per-pane too — there is no
    /// guard left anywhere, and SyncSurfaces now serves every claim (see its own doc's «EVERY CLAIM IS SERVED»
    /// paragraph, which names the symptom of anyone reintroducing one: everything compiles and the second pane
    /// silently stays empty). SurfaceKindRules.AllowsMultiplePanes had already answered TRUE for Page since
    /// Task 1, in anticipation of exactly this.
    ///
    /// THE KEY IS THE PHYSICAL PANE INDEX, NOT THE TAB AND NOT THE PAGE. `views[0]` is the view living in
    /// WorkspaceController.PaneContent(0) (always `primaryContent`) and `views[1]` the one in PaneContent(1)
    /// (always `secondaryContent`) — those two answers never swap, not even when WorkspaceOps.NormalizeSplit
    /// PROMOTES Secondary into Primary's slot. A promotion changes the CLAIM, not the container: the surface
    /// claimed for pane 1 is claimed for pane 0 on the next sync, so pane 0's view is simply told to
    /// ShowPage(the other id) and pane 1's view is Hidden. Nothing is carried across, which is why this class
    /// has no "move a view between panes" path at all — see the report for the step-by-step.
    ///
    /// NO RECOMPILE GAP, AND NOTHING LEFT TO REPAIR. Every view is a child of its pane's ContentArea, i.e. of
    /// WorkspaceCanvas, which WorkspaceBuilder.DemolishForRebuild DestroyImmediate-s at the top of every
    /// Play-mode shell rebuild; the fresh host built moments later starts with an empty `views` array and
    /// builds new ones. This is the same argument CanvasSurfaceHost's own NO RECOMPILE GAP paragraph makes
    /// for ExpandedCanvas, and it is what let DocumentPageView.EnsureWired/RecoverBuiltObjects — a whole
    /// post-reload repair mechanism, needed only because the old single view hung off a GameObject that
    /// SURVIVED the reload — be deleted rather than carried forward. DestroyImmediate runs each view's
    /// OnDestroy synchronously, so its `documentController.OnDocumentChanged -= RefreshLinks` fires before
    /// the rebuild re-subscribes: no destroyed view is left in the surviving controller's invocation
    /// list.</summary>
    public class PageSurfaceHost : ISurfaceHost
    {
        readonly NotesDocumentController documentController;
        readonly Font font;

        /// <summary>By PHYSICAL pane index — see the class doc. Length 2 because the workspace has exactly
        /// two panes (WorkspaceController.PaneContent takes the same 0/1), and an entry stays null until that
        /// pane first actually shows a Page.</summary>
        readonly DocumentPageView[] views = new DocumentPageView[2];

        /// <summary>Raised ONCE per view, immediately after Initialize, with the pane it was built for.
        ///
        /// EVERY per-view wiring the workspace owns has to go through here, and that is not a convenience:
        /// `CanvasRouter`, `WorldSource`, `LinkRouter` and `LinkPicker` are plain fields ON THE VIEW, and
        /// until Task 4 they were set once on the one view that existed. A second view built later would
        /// otherwise render prose and nothing else — no «↗» to expand a board, no «Ссылка» button, and links
        /// frozen as their stored names because nothing ever called RefreshLinks on it.
        ///
        /// ASSIGN IT BEFORE WorkspaceController.SetSurfaceRegistry: the first SyncSurfaces runs inside that
        /// call, so a hook attached afterwards silently misses every view the first sync creates — which is
        /// nearly always both of them.</summary>
        public System.Action<int, DocumentPageView> OnViewCreated;

        public PageSurfaceHost(NotesDocumentController documentController, Font font)
        {
            this.documentController = documentController;
            this.font = font;
        }

        public SurfaceKind Kind => SurfaceKind.Page;

        /// <summary>The view living in pane `pane`, or null if that pane has never shown a Page. Task 5 asks
        /// this which view owns the caret.</summary>
        public DocumentPageView ViewFor(int pane) =>
            pane >= 0 && pane < views.Length && views[pane] != null ? views[pane] : null;

        /// <summary>Every view built so far, in pane order — for callers that must reach all of them
        /// (PageLinkBridge refreshing links after a POI rename) rather than one particular one.</summary>
        public IEnumerable<DocumentPageView> Views
        {
            get
            {
                for (int pane = 0; pane < views.Length; pane++)
                    if (views[pane] != null) yield return views[pane];
            }
        }

        /// <summary>Builds pane `pane`'s view on first use, then points it at `id`.
        ///
        /// THE VIEW IS BUILT INSIDE `paneContent`, which is the whole point: that makes the pane's own
        /// hierarchy the owner of its lifetime (see the class doc's NO RECOMPILE GAP paragraph), and it makes
        /// the wrapper GameObject below — not NotesRootBuilder — the thing a rebuild destroys. The wrapper
        /// exists because DocumentPageView is a MonoBehaviour that needs a GameObject of its own, and because
        /// Initialize takes the RectTransform it should build `root` under.
        ///
        /// The re-parent + stretch still runs on EVERY call, per ISurfaceHost's own contract, even though a
        /// per-pane view has nowhere else to be: it costs two assignments, and it is what keeps this class
        /// honest if a later change ever does re-home a view.</summary>
        public void Show(int pane, RectTransform paneContent, string id)
        {
            if (paneContent == null || pane < 0 || pane >= views.Length) return;

            var view = views[pane];
            if (view == null)
            {
                var go = new GameObject("PageSurface", typeof(RectTransform));
                go.transform.SetParent(paneContent, false);
                view = go.AddComponent<DocumentPageView>();
                view.Initialize(documentController, (RectTransform)go.transform, font);
                views[pane] = view;
                OnViewCreated?.Invoke(pane, view);
            }

            var host = (RectTransform)view.transform;
            host.SetParent(paneContent, false);
            Stretch(host);
            var root = view.Root;
            if (root != null)
            {
                root.SetParent(host, false);
                Stretch(root);
            }

            // TWO AXES, IN THIS ORDER (see DocumentPageView.surfaceVisible's own doc). The first says "this
            // pane's active tab points here", the second says WHICH PAGE — and only the second can cost the
            // DM their undo history, so it is the one that carries the id. Visibility first, because ShowPage
            // applies both at once: reversed, a Show of a page that is not currently visible would draw it,
            // then re-assert visibility with no rebuild behind it.
            //
            // The page is NAMED here, not looked up from a document-wide "active page" — the whole point of
            // Task 3. `id` comes from the tab in `pane`, and each pane now has its own view to name it on,
            // which is «две страницы рядом» in one line.
            view.SetSurfaceVisible(true);
            view.ShowPage(id);
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        /// <summary>Hides pane `pane`'s view and NO other — the pane-aware Hide ISurfaceHost's own doc asks
        /// for, which this host could not provide while it had one view to hide. A pane with no view yet is
        /// nothing to hide, so the null case is a no-op rather than a miss.
        ///
        /// WHY THIS IS NOT ShowPage(null), which would read as the tidier symmetry with Show. Binding a
        /// different page — null included — clears the undo history, because a snapshot is one page's whole
        /// block list. SyncSurfaces calls Hide for every host crossed with BOTH pane indices on every sync, so
        /// expressing it that way would erase the DM's undo on every tab click, divider commit and pane focus
        /// change. Hiding therefore touches VISIBILITY only and leaves `Page` where it is;
        /// DocumentPageView.surfaceVisible's own doc states the two-axis rule.</summary>
        public void Hide(int pane)
        {
            ViewFor(pane)?.SetSurfaceVisible(false);
        }

        public string TitleFor(string id)
        {
            if (documentController?.Document?.Groups == null) return "";
            foreach (var group in documentController.Document.Groups)
                foreach (var page in group.Pages)
                    if (page.Id == id) return page.Name;
            return "";
        }
    }

    /// <summary>Hosts the Canvas surface: a board opened FULL-PANE, addressed by its DocBlock.Id — the other
    /// half of Р4, whose first half is the same board drawn inline in the page's flow (DocumentPageView
    /// .BuildInlineCanvas).
    ///
    /// BOTH COPIES ARE LIVE, and neither owns the data. The same DocBlock is drawn by two different
    /// NotesCanvasControllers, both reading it; what one changes, the other shows on its next rebuild. That is
    /// why AfterMutation asks the PAGE to rebuild rather than either side pushing state at the other — there
    /// is no "the real one" to push from. The reverse direction (a card dragged INLINE while this tab is open)
    /// is covered by Show() re-Initialize-ing unconditionally; see its own comment.
    ///
    /// ONE EXPANDED BOARD PER PANE (Task 6), each built inside that pane's own content area and never moved
    /// out of it — the same shape, and for the same reasons, as PageSurfaceHost's one view per pane. The key
    /// is the PHYSICAL pane index: `boards[0]` lives in WorkspaceController.PaneContent(0) and `boards[1]` in
    /// PaneContent(1), and a WorkspaceOps.NormalizeSplit promotion changes the CLAIM rather than the
    /// container, so nothing is ever carried across.
    ///
    /// TWO EXPANDED BOARDS ARE AN ORDINARY STATE, not a corner case: «↗» deliberately opens a board in the
    /// OTHER pane (WorkspaceBuilder's CanvasRouter passes inOtherPane: true), so expanding a second board
    /// from the page that board landed beside is two clicks. Until Task 6 the second claim was eaten by a
    /// first-claim-wins guard in WorkspaceController.SyncSurfaces and the second pane simply stayed empty.
    ///
    /// THE TOOLBAR IS BUILT HERE AND ONLY HERE — once per BOARD now, not once per project. Five tools, pan,
    /// zoom, links and drawing exist in the expanded view alone, which is precisely what lets the inline
    /// block have no gesture that fights the page's scroll. NotesToolbar has no other caller (verified by
    /// grep, Task 10 step 3), and every bar is AddComponent-ed onto the board's OWN root and registered as
    /// chrome on the board's OWN CanvasInteractionController — see EnsureBuilt, where getting that pairing
    /// wrong would send a click on one board's tool into the other board's canvas.
    ///
    /// NO RECOMPILE GAP, and the plan for this task predicted one — worth recording, because the reasoning
    /// that makes it not apply is the same reasoning that makes it apply everywhere else. `boards` is a plain
    /// non-[SerializeField] field on a non-MonoBehaviour, and WorkspaceBuilder.Awake constructs a FRESH host on
    /// every Play-mode rebuild, so EnsureBuilt would indeed build a SECOND ExpandedCanvas — except that the
    /// first one no longer exists by then. ExpandedCanvas lives under a pane's ContentArea, i.e. under
    /// WorkspaceCanvas, and WorkspaceBuilder.DemolishForRebuild DestroyImmediate-s that whole subtree before
    /// Awake rebuilds it. The fresh host therefore starts with an empty `boards` array and is correct by
    /// construction. PageSurfaceHost used to be the counter-example — its single DocumentPageView hung off
    /// NotesRootBuilder, a GameObject the demolition does not touch, so it needed a post-reload repair
    /// (EnsureWired) this one never did. Task 4 moved the page views into the panes as well, so both hosts
    /// now rest on the same argument and that repair mechanism is deleted.
    ///
    /// NOTHING OF A BOARD SURVIVES CROSSING THE DIVIDER, and that is accepted rather than unnoticed. Zoom,
    /// pan and the selected object live in the per-pane NotesCanvasController/CanvasInteractionController, so
    /// dragging a board tab into the other pane — or NormalizeSplit promoting Secondary when the last tab of
    /// Primary closes — shows the same board at its default zoom with nothing selected. PageSurfaceHost has
    /// exactly the same property (its views do not travel either); on a board it is simply more visible.
    /// The DOCUMENT is untouched: both boards draw the same DocBlock.
    ///
    /// WHICH PAGE VIEW THIS BOARD TALKS TO, now that there is more than one. Two of the three couplings are
    /// gone: the font comes straight from the constructor (one namer of the asset, NotesRootBuilder
    /// .BuiltinFont) instead of through `pageView.BodyFont`, and undo/redraw are aimed at the view that is
    /// actually SHOWING the board's owner page — found through PageSurfaceHost.Views, filtered by
    /// DocumentPageView.SurfaceVisible as well as by the page binding, because a hidden view stays BOUND to
    /// the page it last showed. Read ViewShowing's own doc before touching that filter: dropping it compiles,
    /// passes everything, and quietly sends the DM's undo to a pane they cannot see.</summary>
    public class CanvasSurfaceHost : ISurfaceHost
    {
        readonly NotesDocumentController documentController;
        readonly PageSurfaceHost pageHost;
        readonly Font font;

        /// <summary>One expanded board — everything that belongs to the board living in ONE pane. A plain
        /// class rather than a struct because it is mutated in place through the array slot, and NOT a
        /// positional record because .NET Standard 2.1 does not compile one (SurfaceClaim says the same).</summary>
        class PaneBoard
        {
            public RectTransform Root;
            public NotesCanvasController Controller;
            public CanvasInteractionController Interaction;

            /// <summary>The DocBlock.Id this board is CURRENTLY drawing, or null when it is drawing nothing
            /// (hidden, or pointed at a block that no longer resolves). This is what lets the focus router ask
            /// «whose page does the board in pane N belong to» without the router knowing anything about
            /// blocks.
            ///
            /// CLEARED BY Hide, and the asymmetry with PageSurfaceHost.Hide — which deliberately does NOT
            /// clear the page a hidden view is bound to — is the right way round rather than an oversight.
            /// That binding is what the DM's undo history belongs to, so dropping it would erase the history;
            /// a board owns no history at all (it pushes into the page view showing its owner page), so this
            /// field has nothing to lose and every reason to say «nothing» the moment the board stops being
            /// shown.</summary>
            public string BlockId;
        }

        /// <summary>By PHYSICAL pane index — see the class doc. Length 2 because the workspace has exactly two
        /// panes, and an entry stays null until that pane first actually shows a board.</summary>
        readonly PaneBoard[] boards = new PaneBoard[2];

        /// <summary>«Do pane N's board's keys belong to it right now» — wired by WorkspaceBuilder to
        /// PageFocusRouter, the one place that answers whose focus it is. Handed to each board's
        /// CanvasInteractionController as its KeyboardTargetProbe: with two expanded boards side by side,
        /// every key each of them polls for itself (Ctrl+V, Delete, Esc) otherwise has TWO owners and one
        /// press acts twice.
        ///
        /// READ INSIDE THE LAMBDA, never captured into it: this field is assigned after construction (the
        /// router needs this host, and this host needs the router), and the boards are built later still, on
        /// the first Show. A captured value would freeze whatever was there at build time.</summary>
        public System.Func<int, bool> PaneOwnsKeys;

        public CanvasSurfaceHost(NotesDocumentController documentController, PageSurfaceHost pageHost, Font font)
        {
            this.documentController = documentController;
            this.pageHost = pageHost;
            this.font = font;
        }

        public SurfaceKind Kind => SurfaceKind.Canvas;

        PaneBoard BoardFor(int pane) =>
            pane >= 0 && pane < boards.Length ? boards[pane] : null;

        /// <summary>Is pane `pane` showing an expanded board RIGHT NOW — i.e. is its board root built, alive
        /// and on screen. `activeInHierarchy` rather than `activeSelf`, because a collapsed secondary pane is
        /// deactivated wholesale by ReflowPanes and a board inside it is no more visible than a hidden
        /// one.</summary>
        public bool ShowsBoard(int pane)
        {
            var board = BoardFor(pane);
            return board != null && board.Root != null && board.Root.gameObject.activeInHierarchy
                   && board.BlockId != null;
        }

        /// <summary>Which pane's expanded board `t` lies inside, or −1 for anything else on screen. This is
        /// how PageFocusRouter turns «the caret is in THIS GameObject» into «the DM is working in the board of
        /// pane N» — the board's own hierarchy is the only honest evidence of that, since a card's TMP field
        /// belongs to no DocumentPageView and the EventSystem knows nothing about panes.</summary>
        public int PaneOfBoardContaining(Transform t)
        {
            if (t == null) return -1;
            for (int pane = 0; pane < boards.Length; pane++)
            {
                var board = boards[pane];
                if (board?.Root == null || !board.Root.gameObject.activeInHierarchy) continue;
                if (t.IsChildOf(board.Root)) return pane;
            }
            return -1;
        }

        /// <summary>The page view that pane `pane`'s board writes its undo history INTO, or null when there is
        /// none — the same answer BeforeMutation/AfterMutation resolve for themselves, exposed so that Ctrl+Z
        /// over a board can be aimed at exactly the stack the board pushes onto and never at another.
        ///
        /// Null is a real answer and must stay one: when no pane shows the board's owner page, the board's
        /// edits are made without a snapshot (see Show's WHOSE HISTORY comment), so an undo aimed anywhere
        /// else would roll back an edit the DM did not make.
        ///
        /// The block is resolved FRESH from its id rather than held, for the reason FindCanvas's own doc
        /// gives: the DM can delete the block, or its page, from the navigator while this tab is open.</summary>
        public DocumentPageView HistoryViewFor(int pane)
        {
            var board = BoardFor(pane);
            if (board == null || !ShowsBoard(pane)) return null;
            FindCanvas(board.BlockId, out NotesPage owner);
            // Тот же вид, в чей стек клал снимок BeforeMutation, — иначе отмена искала бы историю не там,
            // где её писали. Оба конца обязаны спрашивать ОДНО и то же (см. ViewOwning).
            return ViewOwning(owner);
        }

        public string TitleFor(string id) => NotesSurface.TitleOf(FindCanvas(id, out _));

        /// <summary>The page view currently SHOWING `page`, or null if no pane is. Replaces the old
        /// `ReferenceEquals(ownerPage, pageView.Page)` test against the single view, and answers the same
        /// question — «is the board's own page on screen?» — for however many views exist.
        ///
        /// BOTH HALVES OF THE TEST ARE LOAD-BEARING, and the first round of this task shipped only the
        /// second. `Page` says which page a view is BOUND to, and a Hide deliberately does not clear it: the
        /// binding is what the undo history belongs to, so PageSurfaceHost.Hide touches visibility alone (see
        /// its own doc). A view therefore stays bound to a page long after it stopped showing it, and a
        /// binding-only test hands back a HIDDEN view — with `Views` yielding pane 0 first, it loses every
        /// tie to pane 0. The reachable sequence: pane 0 shows page A; pane 0's active tab becomes a
        /// NON-page (map, dungeon, board), so A stays bound there; the A tab moves to pane 1 (rule R1b, or a
        /// tab drag) and is visible there; the DM presses «↗» on A's inline board, which opens in the OTHER
        /// pane — pane 0. Every mutation would then push undo onto the invisible view's stack and rebuild the
        /// page nobody is looking at, leaving the VISIBLE copy in pane 1 stale. Nothing is lost from the
        /// document (both views hold the same NotesPage object), but Ctrl+Z in the pane the DM is working in
        /// does not undo what they just did — precisely the silent mis-routing this whole arc is about.
        ///
        /// ONE THING GENUINELY NARROWED, recorded rather than buried. AfterMutation used to call
        /// MarkDocumentMutated on the always-live single view REGARDLESS of which page it showed; now, if no
        /// pane shows the owner page, nothing is notified. That event's only subscriber is
        /// CanvasTabPruner.PruneBlocks — the check for a board tab whose block died — and moving cards on a
        /// board cannot orphan a tab (the block is still there), so nothing observable is lost. The «marks the
        /// project dirty» the old comment claimed was never real; DocumentPageView.OnDocumentMutated's own doc
        /// now records that, so nobody widens this back on the strength of it.
        ///
        /// Returning the FIRST match is safe because a surface is open in at most one pane at a time —
        /// WorkspaceOps.Open activates (R1) or MOVES (R1b) an already-open SurfaceRef and never opens a
        /// second, and a tab drag moves rather than copies. Two VISIBLE views of one page is therefore not a
        /// reachable state; if one is ever created, this becomes a loop for the rebuild (history would still
        /// go to exactly one view — it is per-view, and pushing twice would be wrong).</summary>
        DocumentPageView ViewShowing(NotesPage page)
        {
            if (page == null || pageHost == null) return null;
            foreach (var view in pageHost.Views)
                if (view != null && view.SurfaceVisible && ReferenceEquals(view.Page, page)) return view;
            return null;
        }

        /// <summary>Вид, которому ПРИНАДЛЕЖИТ история страницы-владелицы: видимый, если он есть, иначе
        /// скрытый, но привязанный. Отличается от ViewShowing выше РОВНО запасным ответом, и этот ответ —
        /// починка находки ДМ «Ctrl+Z не работает для доски» (проверка 8 августа).
        ///
        /// ЧТО БЫЛО СЛОМАНО. И снимок (BeforeMutation), и адресат отмены (HistoryViewFor) спрашивали
        /// ViewShowing, то есть требовали `SurfaceVisible`. В ОДНОЙ панели развёрнутая доска занимает
        /// единственную панель — значит вид страницы-владелицы скрыт ВСЕГДА, пока ДМ в доске работает.
        /// ViewShowing честно отвечал «никто», снимок не клался вовсе, и Ctrl+Z было нечего отменять.
        /// Не гонка и не «иногда»: в одной панели отмена доски не работала НИКОГДА. Разбор задачи 6
        /// рассматривал случай «страницу-владелицу не показывает ни одна панель» как редкий край
        /// («тогда доска и снимка не делала»), — а он оказался нормой, потому что большую часть времени
        /// панель одна.
        ///
        /// ПОЧЕМУ НЕ ПРОСТО СНЯТЬ ПРОВЕРКУ ВИДИМОСТИ. Она несёт разрешение спора, и оно остаётся: когда
        /// одна панель ПОКАЗЫВАЕТ страницу, а другой вид всё ещё к ней привязан (Hide намеренно не рвёт
        /// привязку — привязка и есть то, чему принадлежит история), выиграть обязан видимый. Иначе
        /// `Views`, отдающий панель 0 первой, уводил бы историю в невидимый вид всякий раз, когда ДМ
        /// открыл «↗» доски из панели 1. Поэтому здесь ПРЕДПОЧТЕНИЕ, а не отмена правила: видимый
        /// побеждает, скрытый — только когда видимого нет ни одного.
        ///
        /// Перерисовка (AfterMutation) НАРОЧНО осталась на ViewShowing: рисовать нечего, когда страницу
        /// никто не смотрит, — а история нужна именно в этом случае. Это два разных вопроса, и второй
        /// раз за арку они разошлись (первый — ActiveView против UndoTargetView).</summary>
        DocumentPageView ViewOwning(NotesPage page)
        {
            if (page == null || pageHost == null) return null;
            DocumentPageView hidden = null;
            foreach (var view in pageHost.Views)
            {
                if (view == null || !ReferenceEquals(view.Page, page)) continue;
                if (view.SurfaceVisible) return view;
                if (hidden == null) hidden = view;
            }
            return hidden;
        }

        /// <summary>Перечитать доску панели `pane` из документа заново. Нужна отмене: DocumentPageView.Apply
        /// заменяет СОДЕРЖИМОЕ `Page.Blocks` блоками из снимка, то есть после Ctrl+Z блок доски — ДРУГОЙ
        /// экземпляр, а развёрнутая доска держит тот, что ей отдали на Show. Без этого вызова отмена
        /// возвращала бы данные, но ДМ продолжал бы видеть на экране прежний рисунок — то есть выглядела
        /// бы ровно так же, как её отсутствие.</summary>
        public void RefreshBoard(int pane)
        {
            var board = BoardFor(pane);
            if (board?.Root == null || board.Controller == null || string.IsNullOrEmpty(board.BlockId)) return;
            var block = FindCanvas(board.BlockId, out _);
            if (block == null) return;
            board.Controller.Initialize(block, board.Root, board.Interaction, CanvasMode.Expanded);
            // Тот же порядок сиблингов, что и в Show, и по той же причине: содержимое, созданное после
            // полосок инструментов, иначе рисуется поверх них.
            if (board.Controller.CanvasContainer != null)
                board.Controller.CanvasContainer.SetAsFirstSibling();
        }

        /// <summary>Builds pane `pane`'s board on first use, then points it at `id`. `pane` SELECTS THE BOARD
        /// now (Task 6) — through Task 5 it was accepted and ignored, and SyncSurfaces' first-claim-wins guard
        /// was what kept the two claims from fighting over one board.</summary>
        public void Show(int pane, RectTransform paneContent, string id)
        {
            if (paneContent == null || pane < 0 || pane >= boards.Length) return;
            var block = FindCanvas(id, out NotesPage owner);
            var board = EnsureBuilt(pane, paneContent);
            var root = board?.Root;
            if (root == null) return;

            // Re-parented UNCONDITIONALLY on every Show, never once — WorkspaceOps.NormalizeSplit can promote
            // Secondary into Primary's slot, and a host that cached its container would keep drawing into the
            // old one. The same rule ISurfaceHost's own doc states for every host here.
            root.SetParent(paneContent, false);
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = Vector2.zero;
            root.offsetMax = Vector2.zero;
            // A block this cannot resolve is shown as NOTHING rather than as a stale board: the DM can delete
            // the block, or its page, from the navigator while this tab is open. Task 11 prunes the tab; the
            // two must not disagree in the window between.
            root.gameObject.SetActive(block != null);
            board.BlockId = block != null ? block.Id : null;
            if (block == null) return;

            // WHOSE HISTORY, now that TWO pages can be open at once. A snapshot is a PAGE's whole block list,
            // so pushing one taken against page A onto page B would replace B's content with A's — the very
            // thing DocumentPageView.ShowPage guards with its identity-gated History.Clear(). The rule this
            // task extends rather than replaces: the snapshot goes to the view that is SHOWING the board's
            // OWNER page, if any view is; otherwise the edit still happens and still stands in the document,
            // it just cannot be undone from a page nobody is looking at. With two panes «the page currently
            // open» is no longer a single thing, so the question is asked of the views (ViewShowing) rather
            // than of the document — and it is asked at MUTATION time, not here.
            //
            // THE BOARD'S OWN ROW IS THE FOCUS TO RESTORE, not LastFocusedBlockId — the same fix the inline
            // path carries (DocumentPageView.cs, BuildInlineCanvas), and more clearly right here: the DM
            // working in an expanded board in one pane last typed in some unrelated row of some page in the
            // OTHER pane, and undo landing them there would be baffling. Caret -1 means "end of that row".
            var ownerPage = owner;
            string canvasId = block.Id;
            board.Controller.BeforeMutation = () =>
            {
                // Resolved at MUTATION time, not captured at Show time: the DM can click a different tab in
                // either pane between the two, so which view (if any) shows this board's page is not a fact
                // this closure may cache.
                // ViewOwning, А НЕ ViewShowing: в одной панели страница-владелица скрыта развёрнутой
                // доской, и требование видимости означало «снимка не будет вовсе». См. ViewOwning.
                ViewOwning(ownerPage)?.PushHistory(canvasId, -1);
            };
            board.Controller.AfterMutation = () =>
            {
                // Only the page that actually contains this board is redrawn — rebuilding some OTHER open
                // page would be a wasted full rebuild that redraws nothing this change touched. See
                // ViewShowing's doc for what the "no pane shows it" case now skips, and why that is nothing.
                var view = ViewShowing(ownerPage);
                if (view == null) return;
                view.MarkDocumentMutated();
                view.Rebuild();
            };

            // RE-INITIALIZED ON EVERY Show, deliberately, and this is the ONLY path by which an inline edit
            // reaches this copy: the page's own rebuild redraws the row, not this. NotesCanvasController
            // .EnsureContainer reuses its container, so this respawns the views into the same object rather
            // than building a second board. It cannot land mid-gesture — every caller of SyncSurfaces is a
            // discrete event (tab click, close, open, divider COMMIT), and PaneFocusOnClick deliberately
            // applies a pane focus at RELEASE, after the drag it might have interrupted is already over.
            board.Interaction.Mode = CanvasMode.Expanded;
            board.Controller.Initialize(block, root, board.Interaction, CanvasMode.Expanded);

            // The board's contents are created AFTER the toolbar (EnsureBuilt runs once, Initialize runs
            // every Show), and in uGUI a later sibling draws on top — so without this the board would paint
            // over its own five tools. Same one-line fix, same reason, as the inline «↗» button's.
            if (board.Controller.CanvasContainer != null)
                board.Controller.CanvasContainer.SetAsFirstSibling();
        }

        /// <summary>Hides pane `pane`'s board and NO other — the pane-aware Hide ISurfaceHost's own doc asks
        /// for, which this host could not provide while it had one board to hide. SyncSurfaces calls Hide for
        /// every host crossed with BOTH pane indices on every sync, so a Hide meant for the pane next door
        /// arrives here constantly; before Task 6 it blanked the only board there was, and was survivable only
        /// because the show loop re-showed it in the same call, before anything rendered. With two boards that
        /// stops being true: the second claim would re-show one of them and the other would stay dark.
        ///
        /// The bars are not touched one by one, and do not need to be: every one of them is a component on
        /// this board's own root with its RowRect built underneath it, so it goes dark with the root and comes
        /// back with it — and the OTHER pane's board, being a separate GameObject subtree with its own bars,
        /// is not reachable from here at all.</summary>
        public void Hide(int pane)
        {
            var board = BoardFor(pane);
            if (board?.Root == null) return;
            board.Root.gameObject.SetActive(false);
            board.BlockId = null;
        }

        /// <summary>Resolved FRESH on every call, never held — see Show's SetActive(block != null) for what a
        /// held reference would keep drawing after the DM deleted the block or its page, which LOOKS correct
        /// and is the whole trouble.</summary>
        DocBlock FindCanvas(string id, out NotesPage owner)
        {
            owner = null;
            var doc = documentController != null ? documentController.Document : null;
            if (doc == null) return null;
            var block = NotesDocOps.FindBlock(doc, id, out owner);
            return block != null && block.Kind == BlockKind.Canvas ? block : null;
        }

        /// <summary>Builds pane `pane`'s board and its own chrome, once per PANE, inside that pane's content
        /// area — which is what makes the pane's hierarchy the owner of the board's lifetime (see the class
        /// doc's NO RECOMPILE GAP paragraph). The font is the one this host was constructed with
        /// (NotesRootBuilder.BuiltinFont, the same asset every page view is drawn with) rather than a second
        /// Resources.GetBuiltinResource call, so the two cannot drift apart; a null one is tolerated because
        /// CanvasInteractionController.Awake falls back to the same builtin asset.
        ///
        /// EVERY LOCAL BELOW BELONGS TO THIS BOARD AND NOTHING ELSE — that is the whole point of building
        /// through locals rather than through fields. The four bars are AddComponent-ed onto THIS board's
        /// root, they are Initialize-d against THIS board's interaction controller, and each RegisterChrome
        /// names the rect of the bar just built beside it. Cross those pairings — register one board's toolbar
        /// on the other board's controller — and everything still compiles: the visible result is a click on a
        /// tool that falls THROUGH into the canvas underneath it (a colour picked and an ink blot left behind
        /// with it), plus a dead strip in the other pane where nothing is drawn but clicks are eaten.
        ///
        /// TWO BOARDS SHARE ONLY WHAT IS IMMUTABLE. NotesToolbar/NotesBrushBar cache a Sprite each in a static
        /// field and CardPropertyBar holds static readonly tables; a sprite asset and a table have no
        /// per-board state to confuse. The brush colour and stroke width ARE shared, deliberately and from
        /// before this arc: they live in NotesUserPrefs, i.e. they are the DM's current brush, not this
        /// board's.</summary>
        PaneBoard EnsureBuilt(int pane, RectTransform paneContent)
        {
            var existing = BoardFor(pane);
            if (existing?.Root != null) return existing;

            var board = new PaneBoard();

            var rootGO = new GameObject("ExpandedCanvas", typeof(RectTransform));
            rootGO.transform.SetParent(paneContent, false);
            var root = rootGO.GetComponent<RectTransform>();
            board.Root = root;
            var bg = rootGO.AddComponent<Image>();
            ThemeService.Tag(bg, ThemeRole.Bg);
            rootGO.AddComponent<RectMask2D>();

            var interactionGO = new GameObject("CanvasInput", typeof(RectTransform));
            interactionGO.transform.SetParent(root, false);
            var interaction = interactionGO.AddComponent<CanvasInteractionController>();
            interaction.viewportRect = root;
            interaction.builtinFont = font;
            // WHOSE KEYS. Ctrl+V, Delete and Esc are polled by the controller itself, from its own Update, so
            // with two expanded boards on screen one press would otherwise act on BOTH. The pane index is
            // captured (it is what this board IS); the delegate is re-read every call (see PaneOwnsKeys).
            interaction.KeyboardTargetProbe = () => PaneOwnsKeys == null || PaneOwnsKeys(pane);
            board.Interaction = interaction;

            var canvasGO = new GameObject("Canvas", typeof(RectTransform));
            canvasGO.transform.SetParent(root, false);
            var canvasController = canvasGO.AddComponent<NotesCanvasController>();
            interaction.canvasController = canvasController;
            board.Controller = canvasController;

            var toolbar = rootGO.AddComponent<NotesToolbar>();
            toolbar.Initialize(interaction, root);
            // What tells the interaction controller that a click landed on a TOOL, not on the board under it.
            // Панелей теперь три, поэтому не одно поле, а список: см. RegisterChrome.
            interaction.RegisterChrome(toolbar.RowRect);

            var brushBar = rootGO.AddComponent<NotesBrushBar>();
            brushBar.Initialize(interaction, root, toolbar.RowRect);
            interaction.RegisterChrome(brushBar.RowRect);

            var propertyBar = rootGO.AddComponent<CardPropertyBar>();
            propertyBar.Initialize(interaction, canvasController, root);
            interaction.RegisterChrome(propertyBar.RowRect);

            // Полоска рисунка. Обе показываются по выделению и никогда одновременно — вид объекта
            // ровно один, — поэтому они не спорят за место над объектом.
            var paperBar = rootGO.AddComponent<DrawingPropertyBar>();
            paperBar.Initialize(interaction, canvasController, root);
            interaction.RegisterChrome(paperBar.RowRect);

            boards[pane] = board;
            return board;
        }
    }

    /// <summary>Hosts the WorldMap surface: the scene's one map camera plus its existing floating chrome
    /// (POI edit panel, toolbar strip + its own docked tool panels) — all come along AS THEY ARE,
    /// per the brief; redesigning them is Р5's job entirely, not this task's.
    ///
    /// A MonoBehaviour (unlike PageSurfaceHost) because the camera's viewport rect must track the pane's
    /// LIVE on-screen rect continuously, not just once at the moment Show() runs — see
    /// ApplyViewportForRender, the Canvas.willRenderCanvases handler that does this every frame.
    ///
    /// PANE-CONFINED CHROME: "as they are" covers their CONTENT, not their extent. Every one of those panels
    /// is its own root ScreenSpaceOverlay canvas anchored to the WINDOW, so once the map became one tab among
    /// many they kept laying themselves out against the whole display: the navigator column swallowed the four
    /// 216px docked panels whole and the tab strip covered the toolbar, and whatever crossed the divider was
    /// painted over by the OTHER pane's still-enabled background at sortingOrder 70 — which reads as a
    /// truncated panel rather than a misplaced one, and is exactly what the user reported («при открытии
    /// отдельно элементы вкладки "Карта мира" не подстраиваются под новые габариты вкладки и поэтому
    /// обрезаются»). PaneChromeFrame fixes it without redesigning a single panel: a stretched frame is
    /// inserted between each canvas and its children, and ApplyViewport drives that frame's offsets from the
    /// SAME pane corners it derives the camera's viewport from. See EnsureFrames for which canvases are in the
    /// list and why, and PaneChromeFrame's own doc for why a frame rather than a reparent.
    ///
    /// mapCamera/chrome are resolved by FindFirstObjectByType when Create's caller passes null/empty,
    /// mirroring the override-or-discover pattern already used elsewhere in this codebase (e.g.
    /// PoiManager.cameraController, DungeonManager.poiManager). It began as a way to work without a scene
    /// edit — WorkspaceBuilder was in no scene until Task 11 — but it is not scaffolding that outlived its
    /// reason: discovery finds the SAME camera/panels MapScreenController already owns, and Task 11's scene
    /// edit deliberately left WorkspaceBuilder's override fields empty because there is exactly one of each
    /// to find. The overrides remain for a scene that ever has two.
    ///
    /// THE KNOWN SEAM IS CLOSED (Task 10c). Through Task 10b this doc recorded that MapScreenController /
    /// ScreenSwitcher independently drove mapEditorPanelGO's active state via an
    /// `AppScreen.MapEditor` that no longer exists, so the two mechanisms could disagree — concretely, closing
    /// the POI editor re-asserted the map screen and re-activated this chrome behind a Hide() this host had
    /// already issued. Task 10c narrowed AppScreen to Generation/Progress/Workspace and removed those
    /// GameObjects from the switcher's member table entirely (MapScreenController.EnsureSwitcher), so THIS
    /// host is now the only thing that activates or deactivates them. The one remaining mechanism above it is
    /// deliberate and does not fight: while AppScreen is Generation or Progress, WorkspaceController
    /// .SetShellActive suppresses SyncSurfaces, which Hides this host — a strict override, not a second
    /// opinion.
    ///
    /// RECOMPILE GAP — CLOSED. A domain reload (Play-mode script recompile) resets every plain,
    /// non-[SerializeField] field on every surviving MonoBehaviour, including mapCamera/chrome/toolbar/
    /// rootRowBackground/shownIn/visible here — while the Unity objects they used to point at (the Camera,
    /// the chrome panels, RootRow's Image, whichever pane's ContentArea) persist as native, live state
    /// completely unaware anything reset. This is the arc's recurring defect family; see
    /// WorkspaceController.shellSuppressed's doc for the running count.
    ///
    /// HOW IT IS CLOSED, and the history matters because the mechanism changed twice. Through Task 9 the
    /// builder's guard was `if (transform.childCount > 0) return;`, which at least stopped a reload from
    /// AddComponent-ing a SECOND host — but it also meant WorkspaceController.surfaceRegistry (a plain field,
    /// wiped the same way) stayed null forever afterwards, so SyncSurfaces early-returned and NO tab switch,
    /// close or promotion showed or hid anything for the rest of the session: a live-but-blind component, not
    /// merely one showing a stale rect. Task 9's later rounds made the guard branch re-wire the registry,
    /// this host (via Rewire) and the controller's own Layout/pane handles, which fixed the SURFACES while
    /// leaving the chrome around them inert. Task 11 replaced the branch outright: the shell is now
    /// DEMOLISHED and rebuilt on every reload (WorkspaceBuilder.Awake), which re-runs everything including
    /// Create -> Rewire below. This component is deliberately NOT destroyed by that demolition — it holds the
    /// camera's viewport rect and which backgrounds are disabled, and a destroyed host cannot put either
    /// back — so Create is reuse-or-add and Rewire is still what re-points the fields.
    ///
    /// NOTHING IS LEFT OPEN HERE. The last gap this paragraph used to record — "the recovered Layout is a
    /// fresh WorkspaceOps.NewDefault(), so the user's tabs are discarded, and the chrome around the surface
    /// stays inert" — is closed by the same task: WorkspaceController.RestoreFromPrefs re-applies the stored
    /// layout during the rebuild, and the rebuilt tab strips/navigator/Ctrl+K/divider respond again.</summary>
    public class MapSurfaceHost : MonoBehaviour, ISurfaceHost
    {
        Camera mapCamera;
        GameObject[] chrome;
        MapToolbarUI toolbar;

        /// <summary>The chrome roots whose canvases have not been framed YET, and the frames already built —
        /// see EnsureFrames for why resolution has to be lazy rather than finished inside Rewire.
        ///
        /// NOT `readonly`, and re-assigned in Rewire rather than trusted to these initializers: a Play-mode
        /// domain reload restores a MonoBehaviour by DESERIALIZING it, not by constructing it, so field
        /// initializers do not run a second time and every non-serialized reference field comes back NULL —
        /// the same trap the class doc's RECOMPILE GAP paragraph documents for mapCamera/chrome/toolbar, and
        /// the one this project has now been bitten by four times. The __PaneFrame GameObjects themselves
        /// survive that reload intact, so Rewire's fresh empty lists lose nothing: EnsureFrames RE-FINDS each
        /// surviving frame by name (PaneChromeFrame.Ensure is idempotent) instead of building a second
        /// one — "re-point the references, never rebuild", exactly as everywhere else here.</summary>
        List<GameObject> pendingFrameRoots = new List<GameObject>();
        List<RectTransform> frames = new List<RectTransform>();

        /// <summary>Scratch buffer for GetComponentsInChildren inside EnsureFrames — reused rather than
        /// re-allocated because EnsureFrames runs from ApplyViewport, i.e. once per rendered frame for as long
        /// as any chrome root is still unresolved. Same non-readonly/re-assigned-in-Rewire rule as above.</summary>
        List<Canvas> canvasScratch = new List<Canvas>();

        /// <summary>The full-bleed background WorkspaceBuilder paints behind NavigatorColumn/PaneContainer
        /// (RootRow's own Image) — see SetBackgroundsEnabled's own doc for why THIS one, specifically, needs
        /// a thread-through reference rather than being reached via paneContent.parent the way the pane- and
        /// content-level backgrounds are. Read ONLY through ResolveRootRowBackground below, never directly —
        /// see that method's own doc and the class doc's RECOMPILE GAP paragraph for why a direct read would
        /// be unrecoverable after a domain reload wipes this field mid-session.</summary>
        Image rootRowBackground;

        RectTransform shownIn;

        /// <summary>Which PANE INDEX last called Show — the counterpart to `shownIn`'s physical container, and
        /// what Hide(pane) is matched against so a Hide meant for the OTHER pane leaves this host alone.
        ///
        /// READ ONLY TOGETHER WITH `shownIn`, never on its own, and the reason is this arc's recurring
        /// defect family in a form an initializer cannot fix: a Play-mode domain reload restores a
        /// MonoBehaviour by DESERIALIZING it, so field initializers do not run a second time and an int comes
        /// back as 0 — a perfectly valid pane index — rather than as the −1 written here. `shownIn` is a Unity
        /// reference and does come back null, so "shownIn == null" is the trustworthy statement of "nobody is
        /// showing me", which is exactly the case Hide must act on rather than skip (see ISurfaceHost.Hide's
        /// own doc for why declining there is unrecoverable).</summary>
        int shownInPane = -1;

        bool visible;

        /// <summary>REUSE-OR-ADD, not plain AddComponent: WorkspaceBuilder.Awake re-runs this whole method on
        /// every Play-mode shell rebuild (Task 11 Step 5), and a second AddComponent would leave two live
        /// hosts arguing over one camera's viewport rect and one set of background Images. Reusing is also
        /// strictly better than destroy-then-add — a destroyed host cannot turn OFF the chrome it was holding
        /// on, and Destroy is deferred to end of frame — which is the whole reason Rewire below exists and is
        /// called from here rather than being a second, parallel assignment path.</summary>
        public static MapSurfaceHost Create(GameObject owner, Camera cameraOverride, GameObject[] chromeOverride,
            Image rootRowBackground)
        {
            // Explicit null check, never `??`: Unity's lifetime-aware `==` is what distinguishes a destroyed
            // component from a live one, and `??` bypasses the overload.
            var existing = owner.GetComponent<MapSurfaceHost>();
            var host = existing != null ? existing : owner.AddComponent<MapSurfaceHost>();
            host.Rewire(cameraOverride, chromeOverride, rootRowBackground);
            return host;
        }

        /// <summary>Re-runs Create's own discovery/assignment logic against THIS component, without
        /// AddComponent-ing a new one — the "re-point the references, don't rebuild" rule this host keeps
        /// even though the shell around it is rebuilt wholesale. `mapCamera`/`chrome`/`toolbar` are plain private
        /// fields with no `[SerializeField]`, exactly the class of field the RECOMPILE GAP paragraph
        /// documents, so a Play-mode script reload wipes all three even though this MonoBehaviour ITSELF (and
        /// the camera/panels it used to point at) survive as live, findable objects — calling this again is
        /// what actually recovers them, rather than leaving a live-but-blind component behind that
        /// `WorkspaceController.SyncSurfaces` would otherwise call `Show`/`Hide` on for no visible effect.
        /// `rootRowBackground` is deliberately allowed to stay null here, for any caller with no local
        /// reference to pass — ResolveRootRowBackground's own hierarchy-path fallback re-acquires it lazily
        /// the first time SetBackgroundsEnabled actually needs it. WorkspaceBuilder's rebuild does pass a
        /// live one (it has just built RootRow), so today that fallback is belt rather than the mechanism.</summary>
        public void Rewire(Camera cameraOverride, GameObject[] chromeOverride, Image rootRowBackground)
        {
            this.rootRowBackground = rootRowBackground;

            mapCamera = cameraOverride != null
                ? cameraOverride
                : FindFirstObjectByType<WorldMapRenderer>()?.targetCamera;

            // FindObjectsInactive.Include on EVERY lookup here, and that flag is the whole of a defect the DM
            // reported twice: the default overload skips an object that happens to be inactive AT THIS
            // MOMENT, and a map panel routinely is one. An inactive object is a NORMAL input here, not a miss
            // to be worked around: EnsureFrames is already written to tolerate a root that is inactive, or
            // active-but-canvas-less, for as long as it likes (see its own doc — the toolbar's docked panels
            // may never wake at all), so including one costs nothing and depending on Awake order costs a
            // whole feature. (Легенда, на которой этот дефект и ловился, убрана 21 августа 2026.)

            if (chromeOverride != null && chromeOverride.Length > 0)
            {
                chrome = chromeOverride;
            }
            else
            {
                var discovered = new List<GameObject>();
                var poiPanel = FindFirstObjectByType<PoiEditPanel>(FindObjectsInactive.Include);
                if (poiPanel != null) discovered.Add(poiPanel.gameObject);
                chrome = discovered.ToArray();
            }

            toolbar = FindFirstObjectByType<MapToolbarUI>(FindObjectsInactive.Include);

            // The frame roots are a STRICT SUPERSET of `chrome`, and deliberately a separate list rather than
            // an enlarged `chrome`: `chrome` drives SetActive (see SetChromeActive), and the four docked
            // panels must NOT be driven that way — MapToolbarUI.SelectTool owns their activation and its own
            // comment documents why the deactivate-all-then-activate-target ORDER is
            // load-bearing (a docked panel can hold mutable BrushToolController state through
            // OnEnable/OnDisable). Framing is a purely geometric concern with no such coupling, so the two
            // lists have different memberships on purpose. The docked panels are reachable ONLY through the
            // toolbar (they are its siblings, referenced by nothing else), which is why MapToolbarUI exposes
            // DockedPanels instead of this class re-discovering more types by FindFirstObjectByType.
            //
            // PoiInfoPopup is deliberately absent, as is the region-label overlay: both place
            // themselves with cam.WorldToScreenPoint (PoiInfoPopup.cs:142, RegionLabelOverlay.cs:266),
            // which ALREADY accounts for the camera's viewport rect that
            // ApplyViewport sets — insetting them a second time would move them off their own map features.
            //
            // Fresh instances, not .Clear(): after a domain reload all three fields are null (see their own
            // doc), so there is nothing to clear — and on the ordinary path a fresh list is identical to a
            // cleared one, which keeps this single line correct on BOTH paths with no branch to get wrong.
            //
            // Dropping the old `frames` without Reset()ing its entries first is safe ONLY because the root
            // set cannot SHRINK between two Rewire calls. There is one caller — Create — and it can run more
            // than once per component, because Task 11 made it reuse-or-add and WorkspaceBuilder.Awake
            // re-runs the whole build on every Play-mode shell rebuild; every one of those calls passes the
            // same WorkspaceBuilder.mapChrome field, so discovery yields the same set each time. A future caller that
            // narrowed the set would strand a __PaneFrame at its last-applied inset with nothing left
            // holding a reference to reset it — Reset the outgoing frames here if that ever becomes possible.
            pendingFrameRoots = new List<GameObject>();
            frames = new List<RectTransform>();
            canvasScratch = new List<Canvas>();

            if (chrome != null)
                foreach (var go in chrome)
                    if (go != null) pendingFrameRoots.Add(go);

            if (toolbar != null)
            {
                pendingFrameRoots.Add(toolbar.gameObject);
                foreach (var panel in toolbar.DockedPanels)
                    if (panel != null) pendingFrameRoots.Add(panel);
            }
        }

        /// <summary>Turns whatever chrome roots have become resolvable into PaneChromeFrames, and is called
        /// EVERY rendered frame (from ApplyViewport) rather than once from Rewire — because at Rewire time
        /// most of these canvases do not exist yet, and three of them may not exist for the rest of the
        /// session.
        ///
        /// Every one of these panels builds its canvas in its OWN Awake (MapLayersPanel, EditorBrushPanel,
        /// PoiToolPanel, PoiEditPanel), and Unity's Awake order between sibling scene objects is undefined — so
        /// WorkspaceBuilder.Awake -> Create -> Rewire can easily run BEFORE any of them. Worse, and this is
        /// the case that makes a one-shot resolution unfixable rather than merely racy: MapToolbarUI.Awake
        /// ends in SelectTool(Selection), which SetActive(false)s every panel the chosen tool does not use. A
        /// GameObject deactivated before its own Awake has run never runs it — so those have NO canvas
        /// at all until the DM first picks that tool, which may be minutes later or never.
        ///
        /// Hence: skip an inactive root entirely (it costs one bool check, allocates nothing, and an invisible
        /// panel needs no frame), and re-scan an ACTIVE one until it actually yields a canvas. SetActive(true)
        /// runs Awake synchronously inside the click handler's Update, and this method runs from
        /// Canvas.willRenderCanvases — after every Update/LateUpdate, before anything renders — so a panel is
        /// framed on the very frame it appears, with no window-anchored flash.
        ///
        /// `isRootCanvas` is the filter, not "the first Canvas found": EditorBrushPanel's dropdown Template is
        /// a NESTED overrideSorting canvas parented under the dropdown itself (EditorBrushPanel.cs:906), and
        /// nested canvases must be left alone — they are already inside the frame via their parent and
        /// framing them again would inset them twice.</summary>
        void EnsureFrames()
        {
            if (pendingFrameRoots == null || frames == null || canvasScratch == null) return;

            // Prune frames whose canvas was destroyed (scene teardown, or a chrome GameObject someone else
            // Destroy()s). Apply/Reset null-guard each entry anyway, so this is hygiene rather than a fix —
            // without it the list only ever grows, and a fake-null entry is indistinguishable from a live one
            // at a glance in the debugger. n <= 7, downward so RemoveAt does not skip.
            //
            // ONE-WAY DOOR, accepted, and the sibling of the shrinking-root-set trap marked in Rewire above:
            // a root is dropped from pendingFrameRoots the moment it yields a frame, so a root whose frame is
            // pruned here is never re-framed until the next Rewire. Unreachable in normal use — destroying a
            // __PaneFrame destroys the chrome children it holds, and destroying the canvas destroys the frame,
            // so there is no state where a live canvas outlives its pruned frame.
            for (int i = frames.Count - 1; i >= 0; i--)
                if (frames[i] == null) frames.RemoveAt(i);

            // Downward iteration so RemoveAt does not skip the next entry.
            for (int i = pendingFrameRoots.Count - 1; i >= 0; i--)
            {
                var root = pendingFrameRoots[i];
                if (root == null) { pendingFrameRoots.RemoveAt(i); continue; }
                if (!root.activeInHierarchy) continue;

                root.GetComponentsInChildren(true, canvasScratch);
                bool found = false;
                foreach (var canvas in canvasScratch)
                {
                    if (canvas == null || !canvas.isRootCanvas) continue;
                    var frame = PaneChromeFrame.Ensure(canvas.transform);
                    if (frame == null) continue;
                    found = true;
                    // Contains-before-Add, not a bare Add: `frames` must hold each frame exactly once, and
                    // Ensure is idempotent by design, so re-reaching an already-framed canvas (a repeat
                    // Rewire, or a scratch buffer that turned out not to be cleared for us) has to be a
                    // no-op rather than a duplicate entry that Apply/Reset would then write twice. n <= 7,
                    // so the linear scan is cheaper than the HashSet it would otherwise take.
                    if (!frames.Contains(frame)) frames.Add(frame);
                }
                // Only retire the root once it has actually produced a frame — an active GameObject whose
                // Awake has not run yet reports zero canvases and must be retried next frame.
                if (found) pendingFrameRoots.RemoveAt(i);
            }
        }

        public SurfaceKind Kind => SurfaceKind.WorldMap;

        /// <summary>Re-parenting a CAMERA is not "set a Transform.parent" the way a uGUI surface would —
        /// there is nothing to move. What actually has to happen instead: the pane's own opaque backgrounds
        /// (which sit in the SAME ScreenSpaceOverlay canvas that composites on top of every camera,
        /// unconditionally, regardless of any UI-internal sibling order) have to stop covering the exact
        /// screen rect the camera now renders into — see SetBackgroundsEnabled's own doc for exactly which
        /// three Images that is and why each one is safe to disable. If `paneContent` differs from whatever
        /// this host was PREVIOUSLY shown in (a pane promotion, or the other pane winning the single-host
        /// tie-break), the OLD container's backgrounds are restored FIRST — otherwise a container that stops
        /// hosting the camera would be left with a permanently punched hole the next time something else
        /// (a Page tab, a future Task-10 surface) tries to render there.
        ///
        /// THAT RESTORE IS NOW BELT RATHER THAN THE MECHANISM, and is kept for the case it still covers.
        /// Since Task 2 WorkspaceController.SyncSurfaces hides EVERY (host, pane) pair no claim covers BEFORE
        /// it shows anything, so a move from pane 1 to pane 0 already arrives here with Hide(1) done and the
        /// old container's backgrounds restored. What the line below still catches is the same physical
        /// container arriving under a DIFFERENT identity with no Hide in between — the first Show of a
        /// session, and any future caller that shows without going through SyncSurfaces.</summary>
        public void Show(int pane, RectTransform paneContent, string id)
        {
            if (paneContent == null) return;

            if (shownIn != null && shownIn != paneContent) SetBackgroundsEnabled(shownIn, true);

            shownIn = paneContent;
            shownInPane = pane;
            visible = true;
            SetChromeActive(true);
            SetBackgroundsEnabled(shownIn, false);

            // Subscribes to Canvas.willRenderCanvases — Unity's own static event fired once per frame, AFTER
            // the CanvasUpdateRegistry has finished that frame's deferred layout rebuild but BEFORE anything
            // actually renders (see ApplyViewportForRender's own doc for why THAT ordering, specifically,
            // matters and LateUpdate's did not). `-=` before `+=` makes this idempotent against repeat Show()
            // calls that never went through Hide() in between (an ordinary SyncSurfaces re-sync where nothing
            // actually changed) — removing an unsubscribed handler is a silent no-op in C#, so this always
            // ends at exactly one subscription, never a growing stack of duplicate ones.
            Canvas.willRenderCanvases -= ApplyViewportForRender;
            Canvas.willRenderCanvases += ApplyViewportForRender;

            // Belt-and-suspenders for the FIRST frame specifically: forces the deferred layout pass to run
            // NOW (rather than waiting for this same frame's willRenderCanvases, which the subscription above
            // already covers) so ApplyViewport's read immediately below is correct even before that event
            // fires — matters here because Show() can run from WorkspaceController.SetSurfaceRegistry, itself
            // called from WorkspaceBuilder.Awake, i.e. before uGUI has ever laid out this hierarchy at all.
            // Same idiom GenerationScreenUI/GenerationProgressUI already use for the same reason.
            Canvas.ForceUpdateCanvases();
            ApplyViewport();
        }

        /// <summary>Retires the map from pane `pane` — or does nothing, if the OTHER pane is the one showing
        /// it. `shownIn != null` is what distinguishes "another pane holds me" from "nobody does": the second
        /// case must still hide, because after a domain reload this host remembers nothing while the chrome
        /// it switched on and the backgrounds it disabled are still exactly as it left them, and a Hide that
        /// declined there would leave a punched hole no later call could restore. See shownInPane's own doc
        /// for why the int alone cannot be trusted to say which case this is.</summary>
        public void Hide(int pane)
        {
            if (shownIn != null && shownInPane != pane) return;

            visible = false;
            shownInPane = -1;
            Canvas.willRenderCanvases -= ApplyViewportForRender;
            // Restore BEFORE clearing shownIn — SetBackgroundsEnabled needs the container reference to know
            // which pane's/content's Images to re-enable. Runs even when shownIn is already null (nothing to
            // restore, the ternary/null-guards inside just no-op) so Hide stays safe to call unconditionally.
            if (shownIn != null) SetBackgroundsEnabled(shownIn, true);
            shownIn = null;
            SetChromeActive(false);
            // Give every frame the whole canvas back MINUS the menu-bar strip (see PaneChromeFrame.Reset's own
            // doc for why not plain zero — the map chrome's top offsets no longer include that strip, so a
            // fully-zeroed frame would put the toolbar underneath ProjectMenuBar), which restores the chrome
            // to pixel-identical pre-Task-10a geometry while this surface owns no pane. Left clamped instead,
            // a panel would render inside a rect belonging to a pane that no longer shows the map. Task 10c
            // removed the legacy path that used to re-show these panels behind this host's back (see the class
            // doc's now-closed KNOWN SEAM paragraph), so this is no longer defending against a second owner —
            // it is defending against this host's OWN next Show landing in a different pane, and against a
            // scene with no workspace shell in it at all. Show() -> ApplyViewport re-clamps on the very frame the map comes back, so this costs
            // nothing but a Vector2 write per frame object. Null-guarded because Hide is documented as safe to
            // call unconditionally, and `frames` is null on any path that reaches Hide before Rewire.
            if (frames != null)
                for (int i = 0; i < frames.Count; i++) PaneChromeFrame.Reset(frames[i]);
            // The camera stays ENABLED, and only its viewport goes back to full-screen. Hiding a camera is
            // not "Camera.enabled = false" here, because this is the scene's ONLY camera: disabling it left
            // Unity with nothing rendering Display 1 at all — the literal "Display 1 — No cameras rendering"
            // message, and undefined pixels anywhere a uGUI graphic did not happen to cover, since nothing
            // was performing the frame's clear. Selecting any Page tab reproduced it.
            //
            // Painting over it is what "hide" means for a camera in this app, and the mechanism is already
            // right here: the line above restores the three opaque backgrounds Show() disabled, the outermost
            // of which (RootRow's) is full-bleed — a strict superset of any viewport this host ever sets. So
            // the camera renders and is then completely covered, which is exactly the arrangement the app ran
            // on before the workspace shell existed: NotesLayoutController clamped this same camera's rect to
            // the docked split and painted the notes panel over the rest, and NEVER disabled it. Nothing else
            // in the project reads or writes Camera.enabled (verified by grep — MapScreenController /
            // ScreenSwitcher only toggle chrome GameObjects), so no Task-10-scoped coupling depends on the
            // old behaviour either.
            //
            // The cost is a full-screen clear plus the map draw every frame while hidden. That is the cost
            // the app already paid for its entire life before Task 9 — an orthographic camera over a static
            // map mesh — so this is the status quo restored, not a new per-frame expense. Restoring the FULL
            // rect rather than leaving the last pane's clamp is what makes the guarantee unconditional: the
            // whole display is cleared by a camera every frame no matter which UI happens to be enabled, so
            // "undefined pixels" stops being a possible state rather than merely an unlikely one. Show() ->
            // ApplyViewport re-derives the correct pane rect immediately, so nothing goes stale.
            if (mapCamera != null) mapCamera.rect = FullViewport;
        }

        /// <summary>The whole-display viewport a camera has by default, restored by Hide — see its comment.</summary>
        static readonly Rect FullViewport = new Rect(0f, 0f, 1f, 1f);

        /// <summary>Unsubscribes from the static Canvas.willRenderCanvases event if this component is
        /// destroyed while still shown (scene teardown, an out-of-band Destroy) — without this, a static
        /// event holding a delegate onto a destroyed Unity object throws a "MissingReferenceException" the
        /// next time it fires, or at minimum leaks the subscription for the rest of the process lifetime.
        /// The same class of cleanup DocumentPageView.OnDestroy already does for its own OnDocumentChanged
        /// subscription.</summary>
        void OnDestroy() => Canvas.willRenderCanvases -= ApplyViewportForRender;

        /// <summary>Punches (or restores) the hole a camera-backed surface needs: THREE opaque Images sit in
        /// the SAME ScreenSpaceOverlay canvas the camera composites underneath, all added unconditionally by
        /// WorkspaceBuilder with no awareness a camera might occupy their area — RootRow's own full-bleed
        /// background, `container`'s parent pane's own background (WorkspaceBuilder.BuildPane's `img`), and
        /// `container`'s own background (BuildPane's `contentImg`, the exact rect the camera renders into).
        /// ScreenSpaceOverlay composites ON TOP OF every camera unconditionally — UI-internal sibling order
        /// (which of these three would visually "win" against ANOTHER UI element) is irrelevant to whether
        /// any ONE of them blocks the camera; each independently paints over it wherever its own rect
        /// overlaps, so all three must be disabled together, not just the smallest one.
        ///
        /// Disabling the PANE-level and RootRow backgrounds this broadly (not just container's own rect) is
        /// safe rather than a wider hole than intended: TabStripView carries its OWN complete opaque
        /// background (`ThemeRole.Panel`) independent of the pane root's, so the tab-strip portion of the
        /// pane stays covered when the pane root's background goes transparent; NavigatorColumn likewise
        /// carries its own opaque `Panel` background independent of RootRow's. RootRow's own background is
        /// otherwise a pure safety net for TRANSIENT layout gaps (its own doc comment: "any gap left by a
        /// shrunk/hidden child") — with `HorizontalLayoutGroup.childControlWidth=true` and zero spacing on
        /// both RootRow and PaneContainer, every ACTIVE child tiles its neighbours exactly in steady state, so
        /// nothing here depends on RootRow's background remaining opaque while it is disabled.
        ///
        /// `container.GetComponent<Image>()`/`container.parent.GetComponent<Image>()` are looked up fresh
        /// rather than cached: `container` (a pane's fixed physical ContentArea) never changes IDENTITY across
        /// Show() calls — only which LOGICAL pane it represents does — so this is cheap and needs no extra
        /// state to invalidate. `rootRowBackground` goes through ResolveRootRowBackground rather than the
        /// field directly, for the same reason.</summary>
        void SetBackgroundsEnabled(RectTransform container, bool enabled)
        {
            // ContentArea остаётся закрашенной В ЛЮБОМ состоянии — её одну из трёх мы больше не гасим.
            // Причина в вырезе (ApplyViewport): камера теперь чистит только внутренний прямоугольник,
            // а четыре полосы чрома не чистит никто. Эта заливка (ThemeRole.Bg, непрозрачная) лежит
            // ровно по площади вкладки, то есть ровно под этими полосами. Погасишь её — и любая щель
            // между панелями или шов в один пиксель покажет НЕОЧИЩЕННЫЙ кадровый буфер: тот самый
            // «мусор вместо пикселей», ради которого эти заливки и существуют (см. комментарий в Hide).
            // Две бо́льшие заливки (сама вкладка и RootRow) гаснут по-прежнему: их площадь ContentArea
            // перекрывает целиком, и платить за них незачем.
            var contentImg = container.GetComponent<Image>();
            if (contentImg != null) contentImg.enabled = true;

            var paneImg = container.parent != null ? container.parent.GetComponent<Image>() : null;
            if (paneImg != null) paneImg.enabled = enabled;

            var rootBg = ResolveRootRowBackground();
            if (rootBg != null) rootBg.enabled = enabled;
        }

        /// <summary>Returns `rootRowBackground`, re-acquiring it by hierarchy path first if the
        /// constructor-injected reference was lost — see the class doc's RECOMPILE GAP paragraph for why a
        /// domain reload can wipe this specific field while leaving its Image's `.enabled` state (and every
        /// other field this class holds) exactly as it was. "WorkspaceCanvas/RootRow" is the exact relative
        /// path WorkspaceBuilder.Awake builds it at: MapSurfaceHost is AddComponent-ed directly onto
        /// WorkspaceBuilder's own GameObject (see Create's `owner` parameter), so `transform` here already IS
        /// WorkspaceBuilder's transform — no separate "find WorkspaceBuilder first" step is needed. The
        /// re-acquired reference is cached back into the field so this Find only ever runs once per loss, not
        /// on every SetBackgroundsEnabled call.</summary>
        Image ResolveRootRowBackground()
        {
            if (rootRowBackground != null) return rootRowBackground;
            var rootRow = transform.Find("WorkspaceCanvas/RootRow");
            rootRowBackground = rootRow != null ? rootRow.GetComponent<Image>() : null;
            return rootRowBackground;
        }

        /// <summary>The Canvas.willRenderCanvases handler — re-derives the camera's viewport rect from the
        /// pane's on-screen rect every frame while shown, rather than converting once inside Show(). A
        /// one-shot conversion goes stale three ways: (1) the very first sync runs from
        /// WorkspaceController.SetSurfaceRegistry, called from WorkspaceBuilder.Awake — before uGUI's first
        /// layout pass, so paneContent's world corners are not yet meaningful (Show()'s own
        /// Canvas.ForceUpdateCanvases call covers this one specifically); (2) WorkspaceController.
        /// SetSplitRatioLive (the divider-drag path) deliberately does NOT raise OnLayoutChanged (see its own
        /// doc comment), so dragging the divider moves the pane without ever calling Show() again; (3) an
        /// ordinary window resize moves every pane's screen rect with no workspace event at all.
        ///
        /// A PREVIOUS version of this method ran from LateUpdate instead, reading shownIn.GetWorldCorners()
        /// EVERY frame — but uGUI's own deferred layout rebuild runs at willRenderCanvases, AFTER every
        /// script's LateUpdate, so during an active divider drag (SetSplitRatioLive changes flexibleWidth
        /// synchronously, but the resulting RESIZE is deferred) LateUpdate was reading STALE, pre-rebuild
        /// corners — one whole frame behind whatever the neighbour pane's still-enabled background had
        /// already shrunk away from, leaving a thin gap covered by neither the old background (shrunk) nor
        /// the camera (rect not yet caught up): the exact "camera rect clamped, nothing clears the rest"
        /// artifact SetBackgroundsEnabled's own backgrounds exist to prevent, reintroduced for the DURATION
        /// of a drag. Subscribing to willRenderCanvases instead — which fires AFTER that same frame's layout
        /// rebuild has already applied — reads corners at the one point in the frame where they are
        /// guaranteed current, closing the gap at its ROOT CAUSE rather than working around it by forcing an
        /// extra rebuild every single frame (Canvas.ForceUpdateCanvases() in LateUpdate would also have
        /// fixed it, at the cost of paying for a full forced rebuild on every frame the map is visible,
        /// whether or not a drag or resize actually happened that frame; this event-based approach pays
        /// nothing beyond an existing Unity-internal per-frame event Unity already dispatches regardless).</summary>
        void ApplyViewportForRender()
        {
            if (!visible || shownIn == null || mapCamera == null) return;
            ApplyViewport();
        }

        void ApplyViewport()
        {
            // Guards the SAME null case ApplyViewportForRender already guards before calling this — needed
            // here too because Show() calls this directly (to avoid a one-frame stale/zero viewport — see its
            // own comment), on a path ApplyViewportForRender's guard does not cover. Discovery finding no
            // camera at all (Create's own null-tolerance — see the class doc) must not throw on Show().
            if (mapCamera == null) return;

            var corners = new Vector3[4];
            shownIn.GetWorldCorners(corners);   // ScreenSpaceOverlay: world position IS screen-pixel position.

            float screenW = Mathf.Max(1f, Screen.width);
            float screenH = Mathf.Max(1f, Screen.height);
            // Hide() no longer disables the camera (see its comment), so this is no longer the counterpart to
            // anything this class does — it is kept purely as belt against some OTHER path having disabled the
            // scene's only camera, which would otherwise leave a Show() with a correct rect and no render.
            mapCamera.enabled = true;

            // Карте отрезано СВОЁ место: чром больше не лежит поверх неё (решение ДМ от 13.10.2026).
            // Вырез делается ЗДЕСЬ и только здесь, потому что это единственный владелец mapCamera.rect
            // и он уже пересчитывается на каждый сдвиг вкладки (см. ApplyViewportForRender).
            //
            // Ширину докера спрашиваем у того же правила, что и панели (MapChromeLayout), по ШИРИНЕ
            // ВКЛАДКИ, которая уже лежит в corners: своего оповещения от полосы опций не заводим —
            // порядок Awake двух объектов сцены не определён, и в этой арке он кусал уже дважды.
            // Раскрытый ПОВЕРХ карты докер на узкой вкладке не вырезается намеренно (чекпоинт C):
            // он плавающий, иначе карта дёргалась бы на каждое нажатие корешка.
            var paneRect = new PixelRect(corners[0].x, corners[0].y,
                corners[2].x - corners[0].x, corners[2].y - corners[0].y);
            if (toolbar != null && toolbar.ChromeVisible)
            {
                float dockerWidth = MapChromeLayout.For(paneRect.Width).DockerCollapsed
                    ? MapChromeMetrics.DockerSpineWidth
                    : MapChromeMetrics.DockerWidth;
                paneRect = MapChromeLayout.CarveViewport(paneRect,
                    left: MapChromeMetrics.ToolStripWidth,
                    top: MapChromeMetrics.OptionBarHeight,
                    right: dockerWidth,
                    bottom: MapChromeMetrics.StatusBarHeight);
            }

            // Вырез считается в ПИКСЕЛЯХ (отступы чрома — пиксели), а в доли экрана переводится
            // один раз, уже готовым прямоугольником: смешивать доли с пикселями в одном выражении —
            // верный способ получить вырез в тысячу раз меньше нужного.
            mapCamera.rect = new Rect(paneRect.X / screenW, paneRect.Y / screenH,
                paneRect.Width / screenW, paneRect.Height / screenH);

            // The chrome rides the SAME corners the viewport was just derived from — one GetWorldCorners read,
            // two consumers. Driving the frames from here rather than from Show() is what makes divider-drag
            // and window-resize free: both move the pane without ever calling Show() again (see this method's
            // caller ApplyViewportForRender for the full list of ways a one-shot conversion goes stale), and
            // both already had to be handled for the camera. Anything that keeps the camera's rect honest now
            // keeps the panels' rect honest by construction, so the two can no longer drift apart.
            EnsureFrames();
            if (frames != null)
                for (int i = 0; i < frames.Count; i++) PaneChromeFrame.Apply(frames[i], corners);
        }

        void SetChromeActive(bool active)
        {
            if (chrome != null)
                foreach (var go in chrome)
                    if (go != null) go.SetActive(active);
            if (toolbar != null) toolbar.SetChromeVisible(active);
        }

        public string TitleFor(string id) => WorkspaceOps.DefaultWorldMapTitle;
    }

    /// <summary>Hosts the five surfaces that used to be full-screen SCREENS: PoiEditor, Settlement,
    /// BuildingInterior, Dungeon and BattleGrid (Task 10c Step 3). Each wraps the screen GameObject it
    /// already had — PoiEditorScreen, DungeonEditorScreen, BattleGridScreen — exactly as they are; their
    /// insides are Р5's to redesign, this only decides WHERE they draw and WHEN they are on.
    ///
    /// ONE MonoBehaviour FOR ALL THREE SCREENS, not one per screen, and this is the load-bearing shape:
    /// Settlement, BuildingInterior and Dungeon are three SurfaceKinds served by the SAME GameObject
    /// (DungeonEditorScreen binds an InteriorData whose Kind decides what it draws — see
    /// MapScreenController.OpenDungeonEditor/OpenBuildingInterior). Three independent hosts each SetActive-ing
    /// that one GameObject would break as follows: with a Settlement tab active, the settlement host's Show()
    /// turns the screen on, and the Dungeon and BuildingInterior hosts' Hide() — which no pane wants — turn it
    /// straight back off. The settlement would go blank on EVERY sync, whichever order SyncSurfaces used: it
    /// showed-then-hid before Task 2 and hides-then-shows since, and a hide aimed at the wrong kind is
    /// destructive in both. A shared SLOT with an explicit owner (see Slot.Owner) is what makes Hide(kind,
    /// pane) a no-op for a kind that does not currently own the screen, so the three cannot fight over it.
    ///
    /// A MonoBehaviour for the same reason MapSurfaceHost is one: these are window-anchored root canvases at
    /// sortingOrder 100-102, so confining them to a pane means driving PaneChromeFrame from the pane's LIVE
    /// on-screen corners every frame (divider drag and window resize both move a pane without any workspace
    /// event — see MapSurfaceHost.ApplyViewportForRender's own doc for the full list). A host that skipped
    /// PaneChromeFrame would reproduce, for all five surfaces at once, exactly the clipping the user reported
    /// for the map («элементы вкладки "Карта мира" не подстраиваются под новые габариты вкладки»).
    ///
    /// NO SetBackgroundsEnabled COUNTERPART, unlike MapSurfaceHost, and deliberately: that method exists
    /// because a CAMERA composites UNDER every ScreenSpaceOverlay canvas, so the pane's own opaque Images had
    /// to be switched off to reveal it. These five are themselves ScreenSpaceOverlay canvases sorting at
    /// 100-102, i.e. ABOVE the shell's 70, so they already paint over the pane's background with nothing to
    /// disable. Leaving those backgrounds ON is also what keeps the pane opaque in the strip the RectMask2D
    /// cuts away.
    ///
    /// SORTING LEFT ALONE, answering the question WorkspaceBuilder.cs's canvas-order comment parked for this
    /// task ("Task 10 revisits this"). They must stay ABOVE the shell's 70 or the pane's own ContentArea
    /// background would cover them; DungeonEditorScreen (101) and BattleGridScreen (102) also sort above
    /// ProjectMenuBar (100), which no longer matters now that the frame's RectMask2D clips them to the pane's
    /// ContentArea — a rect that already excludes the menu-bar strip, since RootRow is inset by
    /// WorkspaceBuilder.MenuBarInset. Re-numbering them would be a change with no visible effect and a real
    /// chance of regressing the un-hosted path — a scene with no workspace shell, where these screens are
    /// never framed and their own sorting is all there is. That was the app's actual state between Tasks 10c
    /// and 11 and is now only a bare rig, but the path is still live code.
    ///
    /// SINGLE INSTANCE PER SCREEN, and unlike Page and Canvas this one is PERMANENT, not transitional: there
    /// is one DungeonEditorScreen GameObject and no plan to build a second, so if both panes show interior
    /// tabs at once only the FOCUSED pane's gets the screen. That is no longer decided here. SurfaceKindRules
    /// .AllowsMultiplePanes answers FALSE for all five of these kinds and ScreenKeyOf maps Settlement,
    /// BuildingInterior and Dungeon onto ONE key ("interior"), so SurfaceClaims.Resolve — walking the focused
    /// pane first — never emits a second claim for a screen an earlier pane already took, and the losing
    /// pane's Show is never reached. The old mechanism was a ShareGroup returning this component's Slot; the
    /// property and the GroupFor accessor behind it are both gone.
    ///
    /// That de-duplication is what makes MapScreenController.RebindSurface's already-bound early-out reachable
    /// at all in a split — without it the two kinds alternate and every sync re-Binds the whole node canvas
    /// twice.
    ///
    /// THAT SINGLE INSTANCE IS ALSO WHY Show() RE-BINDS. Each of these screens holds ONE binding (the
    /// InteriorData / room / POI it was last given), and the Open* methods that set it are NOT on the
    /// tab-click path — so switching tabs would re-show a screen still bound to the previous tab's subject.
    /// See Show's own comment and MapScreenController.RebindSurface.
    ///
    /// RECOMPILE GAP: every field here is plain and non-[SerializeField], so a Play-mode domain reload wipes
    /// all of them while the screen GameObjects, their canvases and their __PaneFrames survive as live
    /// objects — this arc's recurring defect family (see WorkspaceController.shellSuppressed for the running
    /// count, and MapSurfaceHost's own RECOMPILE GAP paragraph for how it is closed). Rewire() re-runs
    /// discovery against THIS existing component and is reached from WorkspaceBuilder.Awake's rebuild through
    /// Create, exactly as MapSurfaceHost.Rewire is — this component is reused rather than destroyed for a
    /// reason sharper than the map host's: it holds WHICH screen is currently switched on, and a destroyed
    /// one leaves that screen on with nothing able to retire it. Slot.HasOwner comes back FALSE after such a
    /// reload, which is why Hide()
    /// treats "nobody owns this screen" as "nobody wants it" and deactivates — otherwise a screen that was
    /// visible at the moment of the reload could never be hidden again for the rest of the session, the same
    /// unrecoverable-visible-surface trap DocumentPageView hit (PageSurfaceHost's doc, round 3).</summary>
    public class ScreenSurfaceHosts : MonoBehaviour
    {
        /// <summary>One legacy screen GameObject plus everything needed to confine and retire it. Its Frames
        /// are the __PaneFrames of the canvases UNDER Screen — plural because a screen may build more than one
        /// root canvas, and lazily because DungeonEditorScreen/BattleGridScreen only build theirs on the first
        /// frame they are ACTIVE (`void Awake() { if (isActiveAndEnabled) EnsureBuilt(); }` —
        /// DungeonEditorScreen.cs:106, BattleGridScreen.cs:70), which for a screen the switcher has already
        /// deactivated is never. Same lazy-resolution reason MapSurfaceHost.EnsureFrames documents for the
        /// docked tool panels.</summary>
        class Slot
        {
            public GameObject Screen;
            public List<GameObject> PendingFrameRoots = new List<GameObject>();
            public List<RectTransform> Frames = new List<RectTransform>();
            public RectTransform ShownIn;
            public bool Visible;

            /// <summary>Which PANE INDEX last showed this screen, paired with Owner below: a Hide naming the
            /// other pane must leave the screen alone. Unlike MapSurfaceHost.shownInPane this initializer IS
            /// reliable across a Play-mode domain reload — Slot is a plain class that Rewire rebuilds from
            /// scratch, so it is CONSTRUCTED rather than deserialized, and −1 really means −1. It is still
            /// only read behind HasOwner, which is the statement that anyone is showing this at all.</summary>
            public int ShownInPane = -1;

            /// <summary>Which SurfaceKind currently has this screen bound to it, and whether anyone does at
            /// all. The three interior kinds share one Slot, so Hide(kind, pane) must only retire the screen
            /// when the RETIRING kind is the one that owns it — see the class doc's SyncSurfaces argument for
            /// what breaks otherwise.</summary>
            public SurfaceKind Owner;
            public bool HasOwner;
        }

        List<Slot> slots = new List<Slot>();
        Dictionary<SurfaceKind, Slot> byKind = new Dictionary<SurfaceKind, Slot>();

        /// <summary>Who re-binds a screen to the surface a tab actually names — see Show's own comment for the
        /// defect this closes. Discovered rather than injected, the same override-or-discover pattern
        /// MapSurfaceHost.Rewire uses for the map chrome, and re-discovered in Rewire so a domain reload
        /// recovers it: this is a plain field, so the reload nulls it while MapScreenController itself survives
        /// (the RECOMPILE GAP paragraph in this class's doc). Null in a scene without one, which makes Show a
        /// pure activate-and-frame exactly as it was before this hook existed.</summary>
        MapScreenController screens;

        /// <summary>Scratch buffer for GetComponentsInChildren inside EnsureFrames — reused rather than
        /// re-allocated, since EnsureFrames runs once per rendered frame for as long as any screen is still
        /// unresolved. Same non-readonly/re-assigned-in-Rewire rule as the two collections above.</summary>
        List<Canvas> canvasScratch = new List<Canvas>();

        /// <summary>REUSE-OR-ADD for the same reason MapSurfaceHost.Create is (see there), and with a sharper
        /// consequence: this component holds WHICH legacy screen is currently switched on, and those screens
        /// are full-pane canvases. A duplicate — or a destroyed original — leaves whichever screen was
        /// visible on with nothing left that can retire it.</summary>
        public static ScreenSurfaceHosts Create(GameObject owner, GameObject poiEditorOverride,
            GameObject interiorOverride, GameObject battleGridOverride)
        {
            var existing = owner.GetComponent<ScreenSurfaceHosts>();
            var hosts = existing != null ? existing : owner.AddComponent<ScreenSurfaceHosts>();
            hosts.Rewire(poiEditorOverride, interiorOverride, battleGridOverride);
            return hosts;
        }

        /// <summary>Re-runs Create's discovery/assignment against THIS component — the "re-point the
        /// references, don't rebuild" rule this component keeps even though the shell around it is rebuilt
        /// wholesale, identical in role to MapSurfaceHost.Rewire (see this class's RECOMPILE GAP paragraph).
        ///
        /// FindObjectsInactive.Include is not optional here, unlike in MapSurfaceHost.Rewire's own discovery:
        /// the map chrome it looks for is active whenever a map exists, but these three screens are
        /// DEACTIVATED almost all of the time (only the one whose surface is showing is on), so the default
        /// active-only overload would find nothing on any call after the first — including, fatally, the
        /// post-reload one, which would leave whichever screen was visible at the reload permanently on with
        /// no host holding a reference to turn it off.
        ///
        /// Fresh collections rather than .Clear(): after a reload all three fields are null, so there is
        /// nothing to clear, and on the ordinary path a fresh collection is identical to a cleared one — one
        /// line that is correct on both paths with no branch to get wrong (the same argument
        /// MapSurfaceHost.Rewire makes for its own lists). The __PaneFrame GameObjects survive the reload and
        /// PaneChromeFrame.Ensure is idempotent, so EnsureFrames RE-FINDS each surviving frame by name instead
        /// of building a second one; nothing is stranded, because the screen set cannot shrink between two
        /// Rewire calls (both callers pass the same three override fields).</summary>
        public void Rewire(GameObject poiEditorOverride, GameObject interiorOverride, GameObject battleGridOverride)
        {
            slots = new List<Slot>();
            byKind = new Dictionary<SurfaceKind, Slot>();
            canvasScratch = new List<Canvas>();
            screens = FindFirstObjectByType<MapScreenController>(FindObjectsInactive.Include);

            GameObject poiScreen = poiEditorOverride != null
                ? poiEditorOverride
                : FindFirstObjectByType<PoiEditorScreen>(FindObjectsInactive.Include)?.gameObject;
            GameObject interiorScreen = interiorOverride != null
                ? interiorOverride
                : FindFirstObjectByType<DungeonEditorScreen>(FindObjectsInactive.Include)?.gameObject;
            GameObject battleScreen = battleGridOverride != null
                ? battleGridOverride
                : FindFirstObjectByType<BattleGridScreen>(FindObjectsInactive.Include)?.gameObject;

            AddSlot(poiScreen, SurfaceKind.PoiEditor);
            // THE three-kinds-one-GameObject case the class doc is about. Listed here rather than split into
            // three AddSlot calls precisely so the sharing is visible at the one place it is decided.
            AddSlot(interiorScreen, SurfaceKind.Settlement, SurfaceKind.BuildingInterior, SurfaceKind.Dungeon);
            AddSlot(battleScreen, SurfaceKind.BattleGrid);
        }

        void AddSlot(GameObject screen, params SurfaceKind[] kinds)
        {
            // A missing screen registers NO host for its kinds, rather than a host with a null screen: that is
            // what makes SurfaceRegistry.For return null and SyncSurfaces treat the kind as "nothing to show"
            // (its own documented contract), instead of a live host silently doing nothing on every call.
            if (screen == null) return;

            var slot = new Slot { Screen = screen };
            slot.PendingFrameRoots.Add(screen);
            slots.Add(slot);
            foreach (var kind in kinds) byKind[kind] = slot;
        }

        /// <summary>One ISurfaceHost per Kind this component actually resolved a screen for — handed straight
        /// to SurfaceRegistry.Register by WorkspaceBuilder. Built fresh on each read rather than cached,
        /// because it is read exactly twice per session (first build, post-reload recovery) and a cache would
        /// be one more plain field to go stale.</summary>
        public IEnumerable<ISurfaceHost> Hosts
        {
            get
            {
                foreach (var kv in byKind) yield return new ScreenSurfaceHost(kv.Key, this);
            }
        }

        public void Show(SurfaceKind kind, int pane, RectTransform paneContent, string id)
        {
            if (paneContent == null) return;
            if (!byKind.TryGetValue(kind, out Slot slot)) return;

            // RE-BIND FIRST, before the screen is activated or framed. `id` is not decoration here: each of
            // these screens holds ONE binding at a time and nothing on the tab-click path (TabStripView ->
            // WorkspaceController.SetActive -> SyncSurfaces -> here) would otherwise change it, so clicking
            // back to a town's tab while a building's tab is also open would re-show the screen still bound to
            // the BUILDING. See MapScreenController.RebindSurface for the full statement of the defect and why
            // every branch of it early-outs when the binding is already correct — this method runs on every
            // layout change, not only on a tab click. PageSurfaceHost.Show has always done the equivalent
            // (`pageView.ShowPage(id)`); this is the same idea for the five screens that have no
            // such call of their own.
            screens?.RebindSurface(kind, id);

            slot.Owner = kind;
            slot.HasOwner = true;
            slot.ShownInPane = pane;
            slot.ShownIn = paneContent;
            slot.Visible = true;
            if (slot.Screen != null) slot.Screen.SetActive(true);

            Canvas.willRenderCanvases -= ApplyFramesForRender;
            Canvas.willRenderCanvases += ApplyFramesForRender;

            // Same first-frame belt MapSurfaceHost.Show takes, and for the same reason: Show can run from
            // WorkspaceController.SetSurfaceRegistry -> WorkspaceBuilder.Awake, i.e. before uGUI has ever laid
            // this hierarchy out, so paneContent's world corners would otherwise be meaningless for one frame.
            // It matters MORE here than for the camera: SetActive(true) runs the screen's own Awake ->
            // EnsureBuilt synchronously, so the canvas being framed was created microseconds ago and has never
            // been laid out at all.
            Canvas.ForceUpdateCanvases();
            ApplyFrames();
        }

        public void Hide(SurfaceKind kind, int pane)
        {
            if (!byKind.TryGetValue(kind, out Slot slot)) return;
            // Somebody else is currently driving this screen — another KIND (the whole reason this class is
            // one component with owned slots; see the class doc), or the same kind in the OTHER pane. Either
            // way, leave it alone.
            //
            // Both tests hang off HasOwner deliberately: HasOwner == false means NOBODY is showing this, and
            // that case must fall through and deactivate. A domain reload leaves the screen switched on with
            // this component's memory of it wiped (the class doc's RECOMPILE GAP paragraph), and a Hide that
            // declined there would leave a full-pane canvas nothing in the session could ever retire.
            if (slot.HasOwner && (slot.Owner != kind || slot.ShownInPane != pane)) return;

            slot.HasOwner = false;
            slot.Visible = false;
            slot.ShownInPane = -1;
            slot.ShownIn = null;
            if (slot.Screen != null) slot.Screen.SetActive(false);
            // Hand the whole canvas back (minus the menu-bar strip) so a screen re-shown OUTSIDE the workspace
            // is not stuck inside a pane rect it no longer occupies — the same stale-clamp argument
            // MapSurfaceHost.Hide makes, and the reason PaneChromeFrame.Reset does not simply zero the
            // offsets. Cheap: Reset writes only on change.
            for (int i = 0; i < slot.Frames.Count; i++) PaneChromeFrame.Reset(slot.Frames[i]);

            // Unsubscribe only once NOTHING is visible any more — the handler is shared by all slots, and a
            // per-slot unsubscribe would silently stop driving a slot that is still shown.
            bool anyVisible = false;
            for (int i = 0; i < slots.Count; i++) if (slots[i].Visible) { anyVisible = true; break; }
            if (!anyVisible) Canvas.willRenderCanvases -= ApplyFramesForRender;
        }

        /// <summary>Same static-event cleanup MapSurfaceHost.OnDestroy does, and for the same reason: a static
        /// delegate still pointing at a destroyed Unity object throws on its next dispatch.</summary>
        void OnDestroy() => Canvas.willRenderCanvases -= ApplyFramesForRender;

        void ApplyFramesForRender() => ApplyFrames();

        void ApplyFrames()
        {
            var corners = new Vector3[4];
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (!slot.Visible || slot.ShownIn == null) continue;

                EnsureFrames(slot);
                slot.ShownIn.GetWorldCorners(corners);   // ScreenSpaceOverlay: world position IS screen pixel.
                for (int f = 0; f < slot.Frames.Count; f++) PaneChromeFrame.Apply(slot.Frames[f], corners);
            }
        }

        /// <summary>Turns whatever of this slot's canvases have become resolvable into PaneChromeFrames.
        /// Lazy and retried every frame rather than resolved once in Rewire, for the reason Slot's own doc
        /// gives: these screens build their canvas inside their own Awake, gated on being ACTIVE, so before
        /// the first Show() there is nothing to frame — and Show() itself activates the screen, which runs
        /// that Awake synchronously, so the very first ApplyFrames after a Show is what finds it.
        ///
        /// `isRootCanvas` rather than "the first Canvas found", the same filter (and the same trap) as
        /// MapSurfaceHost.EnsureFrames: a nested overrideSorting canvas is already inside the frame via its
        /// parent, and framing it again would inset it twice.</summary>
        void EnsureFrames(Slot slot)
        {
            for (int i = slot.Frames.Count - 1; i >= 0; i--)
                if (slot.Frames[i] == null) slot.Frames.RemoveAt(i);

            // Downward so RemoveAt does not skip the next entry.
            for (int i = slot.PendingFrameRoots.Count - 1; i >= 0; i--)
            {
                var root = slot.PendingFrameRoots[i];
                if (root == null) { slot.PendingFrameRoots.RemoveAt(i); continue; }
                if (!root.activeInHierarchy) continue;

                root.GetComponentsInChildren(true, canvasScratch);
                bool found = false;
                foreach (var canvas in canvasScratch)
                {
                    if (canvas == null || !canvas.isRootCanvas) continue;
                    var frame = PaneChromeFrame.Ensure(canvas.transform);
                    if (frame == null) continue;
                    found = true;
                    // Contains-before-Add: Ensure is idempotent, so re-reaching an already-framed canvas must
                    // be a no-op rather than a duplicate entry Apply/Reset would then write twice. n is 1-2.
                    if (!slot.Frames.Contains(frame)) slot.Frames.Add(frame);
                }
                if (found) slot.PendingFrameRoots.RemoveAt(i);
            }
        }
    }

    /// <summary>The per-Kind ISurfaceHost adapter over ScreenSurfaceHosts — a plain object, not a
    /// MonoBehaviour, because it holds no state of its own: every Show/Hide is forwarded to the one component
    /// that owns the screens, tagged with the Kind that is asking. Five of these exist (one per Kind), three
    /// of them pointing at the SAME slot; see ScreenSurfaceHosts' class doc for why that sharing has to be
    /// resolved inside the component rather than by the adapters.</summary>
    public class ScreenSurfaceHost : ISurfaceHost
    {
        readonly SurfaceKind kind;
        readonly ScreenSurfaceHosts owner;

        public ScreenSurfaceHost(SurfaceKind kind, ScreenSurfaceHosts owner)
        {
            this.kind = kind;
            this.owner = owner;
        }

        public SurfaceKind Kind => kind;

        public void Show(int pane, RectTransform paneContent, string id) =>
            owner?.Show(kind, pane, paneContent, id);

        public void Hide(int pane) => owner?.Hide(kind, pane);

        /// <summary>Empty by design, not by omission. A tab of one of these kinds gets its title from the
        /// opener, which is the only place that has it: MapScreenController.Open* passes the POI's/room's own
        /// name (see OpenDungeonEditor/OpenBuildingInterior), and there is no cheap re-lookup from here — this
        /// object holds no PoiManager or DungeonManager, and giving it one would add exactly the kind of
        /// live-but-stale reference this arc's recompile gap keeps producing. ISurfaceHost.TitleFor is not
        /// wired to any call site yet (its own doc says so); the day a title-refresh path exists, the right
        /// fix is to hand the resolver in at registration, not to discover managers here.</summary>
        public string TitleFor(string id) => "";
    }
}
