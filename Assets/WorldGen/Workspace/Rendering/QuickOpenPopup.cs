using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using WorldGen.Notes.Rendering;
using WorldGen.Rendering;
using WorldGen.Rendering.Theme;
using WorldGen.Workspace.Data;

namespace WorldGen.Workspace.Rendering
{
    /// <summary>
    /// Ctrl+K quick-open: a centred palette over a dimmed, click-to-dismiss backdrop, rendering
    /// QuickOpen.Search hits over the live document — never reimplementing its matching, ranking, or
    /// folding (see QuickOpen's own class doc; this class only renders QuickHit fields).
    ///
    /// One persistent instance lives on WorkspaceBuilder's own GameObject (WorkspaceBuilder.Awake calls
    /// Attach), polling Keyboard.current every frame for the global chord even while closed. That is why
    /// this is a live MonoBehaviour rather than a static Show/Close pair like NavContextMenu/ConfirmDialog —
    /// those only need Update() while their popup exists; this one also needs it while the popup does NOT,
    /// to notice the chord in the first place. The popup UI itself, once open, is still a disposable root
    /// Canvas built/torn down on demand — same shape as NavContextMenu, just carried by this component's own
    /// Update() (Up/Down/Enter/Shift+Enter/Esc) instead of nothing.
    ///
    /// TabStripView's «+» reaches this through OpenForPane, which focuses the requesting pane FIRST: Enter
    /// and Shift+Enter both route through WorkspaceController.Open(inOtherPane), which reads
    /// Layout.FocusedPane under the hood (see WorkspaceOps.Open) — so focusing the pane here is the whole of
    /// what "land in THAT pane" needs. There is deliberately no separate target-pane field on this class that
    /// could drift from what Layout itself calls focused.
    /// </summary>
    public class QuickOpenPopup : MonoBehaviour
    {
        const float PaletteWidth = 640f;   // макет d12
        const float InputHeight = 52f;
        const float RowHeight = 34f;
        const float FooterHeight = 38f;
        const float TwoLineRowHeight = 50f, CaptionHeight = 26f;
        const float KindColumnWidth = 170f;
        const int ResultLimit = 20;

        // Above NavContextMenu (1000), below ConfirmDialog (32000). Nothing in this task opens the palette
        // alongside either, but staying inside that band keeps future stacking sane rather than accidental.
        const int CanvasSortingOrder = 4000;

        /// <summary>The palette root's GameObject name. A named constant because it is read back by
        /// DestroyStrandedCanvas, where the name is the ONLY handle that survives a domain reload — a literal
        /// in two places would be a rename away from silently never matching again.</summary>
        const string CanvasName = "QuickOpenCanvas";

        WorkspaceController controller;
        NotesDocumentController documentController;

        /// <summary>Discovered once per Attach, the same override-or-discover pattern MapSurfaceHost.Rewire
        /// uses for mapCamera — and Attach IS this class's Rewire counterpart, as of Task 11: a domain reload
        /// wipes this field along with `controller`, and WorkspaceBuilder's shell rebuild calls Attach again
        /// on the surviving component, which re-runs every assignment below. "Once" therefore means once per
        /// shell, not once per session. Passed straight to
        /// WorldObjectSource.Collect, which treats null as "no POIs exist" (its own doc); this class holds no
        /// null branch of its own for it any more, the check went with the mapping in Task 10e.</summary>
        PoiManager poiManager;

        Font builtinFont;

        GameObject popupGO;
        InputField inputField;
        Transform listContent;
        LayoutElement listElement;

        readonly List<QuickHit> hits = new List<QuickHit>();
        readonly List<Image> rowBackgrounds = new List<Image>();
        int highlighted = -1;

        // focusPending/searchPending: both consumed in LateUpdate, never inline where they are set — see
        // LateUpdate's own comment for why (one-frame focus deferral; frame-coalesced search, matching
        // TabStripView/NavigatorView's own RequestRebuild/LateUpdate idiom).
        bool focusPending;
        bool searchPending;

        /// <summary>REUSE-OR-ADD, and idempotent: WorkspaceBuilder.Awake re-runs this on every Play-mode
        /// shell rebuild (Task 11 Step 5), and every field it assigns below is a plain non-serialized one a
        /// domain reload has already wiped — so a second call is exactly the re-wiring that revives Ctrl+K,
        /// where a second AddComponent would give the GameObject two palettes both polling the chord.
        ///
        /// DROPPING A STRANDED PALETTE is the other half, and it is the one that would actually be noticed. A
        /// reload landing while the palette is OPEN leaves `popupGO` null on this component while the canvas
        /// itself lives on — and unlike the tab drag's ghost and marker, which are parented to the workspace
        /// canvas and die when WorkspaceBuilder demolishes it, "QuickOpenCanvas" is a ROOT GameObject
        /// (BuildPopup parents it to nothing, so it can draw over everything). Close() cannot reach it: its
        /// first line is `if (popupGO == null) return;`. What is left is a full-screen backdrop with
        /// raycastTarget on and a click-to-dismiss handler that no longer exists — so a shell that had just
        /// been rebuilt correctly would come back alive and still eat every click. Found BY NAME because the
        /// name is the only handle that survives a reload, which is the same rule TabDragHandler.EnsureOverlay
        /// states for the overlays it re-finds.</summary>
        public static QuickOpenPopup Attach(GameObject host, WorkspaceController controller, NotesDocumentController documentController)
        {
            // Explicit null check, never `??` — see WorkspaceBuilder.EnsureComponent for the operator reason.
            var existing = host.GetComponent<QuickOpenPopup>();
            var popup = existing != null ? existing : host.AddComponent<QuickOpenPopup>();
            if (existing != null)
            {
                // Close() first, for the rebuild that did NOT follow a domain reload: there `popupGO` is
                // still live and Close is the path that also resets inputField/hits/highlighted, which
                // DestroyStrandedCanvas deliberately knows nothing about. After a real reload Close is a
                // no-op on its own first line and the second call is the one that does the work.
                popup.Close();
                DestroyStrandedCanvas();
            }
            popup.controller = controller;
            popup.documentController = documentController;
            // FindFirstObjectByType, not an Inspector slot — this component is AddComponent-ed at runtime
            // onto WorkspaceBuilder's GameObject, so there is no serialized slot on it at all (see
            // EnsureDocumentController's own doc for the identical reasoning applied to documentController),
            // and PoiManager already lives wherever the map's own scene objects do, not
            // under WorkspaceBuilder's GameObject. Absent entirely before generation runs — WorldObjectSource
            // .Collect returns null for a null manager and QuickOpen's W5 treats that as "no POIs", the same
            // tolerance this class already extends to a null documentController.
            // FindObjectsInactive.Include, matching NavigatorView.ResolvePoiManager and
            // MapScreenController.Pois(): this discovers ONCE (unlike those two, which retry on every miss),
            // so a PoiManager whose GameObject happens to be inactive at shell-build time would otherwise
            // leave Ctrl+K blind to every POI for the whole session while «Мир» still listed them.
            popup.poiManager = FindFirstObjectByType<PoiManager>(FindObjectsInactive.Include);
            popup.builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return popup;
        }

        /// <summary>Switches off and destroys a palette canvas that no live QuickOpenPopup can reach — see
        /// Attach, its only caller, for when that happens and why it matters.
        ///
        /// GameObject.Find searches every ACTIVE GameObject in the scene — not only roots, and the
        /// distinction is worth stating correctly because the name-uniqueness this relies on is a property
        /// of THIS canvas (nothing else in the project is called that), not of any scoping the API does. The
        /// active-only half IS relied on, and is exactly the right filter: an INACTIVE stranded palette is
        /// invisible and eats no clicks, so it is not the case this exists for, and a Destroy already issued
        /// on a previous call has left the object switched off by the line below.
        ///
        /// SetActive(false) before Destroy, so the backdrop stops swallowing clicks THIS frame rather than
        /// at end of frame — the same immediate-hide-before-deferred-destroy precaution Close(),
        /// NavContextMenu.Close and ConfirmDialog.DismissStranded all take.</summary>
        static void DestroyStrandedCanvas()
        {
            var stranded = GameObject.Find(CanvasName);
            if (stranded == null) return;
            stranded.SetActive(false);
            Destroy(stranded);
        }

        // The popup canvas is a ROOT GameObject (parented to nothing — see BuildPopup), same as
        // NavContextMenu's; unlike that static class's own singleton-Close(), nothing else ever destroys
        // popupGO, so if the host (WorkspaceBuilder's GameObject) is destroyed while the palette is open, the
        // canvas would otherwise orphan on screen instead of dying with it.
        void OnDestroy() => Close();

        /// <summary>TabStripView.OnRequestQuickOpen's target — see the class doc for why FocusPane first is
        /// the whole of the per-pane wiring this needs.</summary>
        public void OpenForPane(int pane)
        {
            if (controller == null) return;
            controller.FocusPane(pane);
            Open();
        }

        /// <summary>Opens the SAME palette with a different ending: accepting a row hands it to
        /// <paramref name="onChosen"/> instead of opening it as a tab.
        ///
        /// THE POINT IS THAT THERE IS NO SECOND SEARCH. Making a link has to include FINDING the object —
        /// the DM must not be asked to recall a name exactly, let alone an id — and this list already does
        /// that, over the same document and the same world, with the same ranking. A cloned picker would
        /// start by agreeing with this one and end by disagreeing with it, in the way that is only noticed
        /// when a page is findable one way and not the other.
        ///
        /// Everything about the palette's behaviour is unchanged: the same keys, the same rows, the same
        /// search. Only ChooseIndex branches, and only while this callback is set — Close clears it, so an
        /// Escape out of link mode leaves Ctrl+K exactly as it was.</summary>
        public void OpenForLink(System.Action<QuickHit> onChosen)
        {
            if (onChosen == null || popupGO != null) return;
            acceptChosen = onChosen;
            Open();
        }

        /// <summary>Non-null while the palette is picking a link target rather than a tab to open. See
        /// OpenForLink.</summary>
        System.Action<QuickHit> acceptChosen;

        /// <summary>Whether the palette is on screen. Read by PageLinkBridge, which uses it to stand the
        /// page's own keyboard handling down: both this class and DocKeyboardController poll the hardware
        /// directly (each for its own good reason — see this class's Update), so with a page row focused and
        /// the palette open, one Enter would BOTH choose a row here and split the row there.</summary>
        public bool IsOpen => popupGO != null;

        void Update()
        {
            // controller is null for the ONE FRAME-ish window between a Play-mode script reload wiping it
            // and WorkspaceBuilder.Awake's rebuild calling Attach again — and for the whole session in a bare
            // scene with no WorkspaceBuilder at all, where nothing ever calls Attach. Task 11 closed the
            // "inert for the rest of the session after a reload" case this guard was written for; the guard
            // stays because Update() is a per-frame callback on a component whose wiring is done by someone
            // else's Awake, and Unity gives no ordering guarantee between the two.
            if (controller == null || Keyboard.current == null) return;

            if (popupGO == null)
            {
                if (Keyboard.current.ctrlKey.isPressed && Keyboard.current.kKey.wasPressedThisFrame) Open();
                return;   // closed-state branch never falls through to the open-state handling below.
            }

            // Palette IS open. Read raw hardware state via Keyboard.current rather than anything routed
            // through the EventSystem/InputSystemUIInputModule — the same reason the brief gives for the
            // chord itself: the focused InputField's own OnMove/OnSubmit/OnCancel (bound to arrows/Enter/Esc
            // by the default UI actions) would otherwise fight this exact handling. Polling the hardware key
            // directly sidesteps that fight entirely; whatever the InputField's own handlers additionally do
            // to it this same frame is harmless, since Close()/Choose() below destroy or leave it alone
            // regardless of its internal edit-mode state.
            if (Keyboard.current.escapeKey.wasPressedThisFrame) { Close(); return; }
            if (Keyboard.current.downArrowKey.wasPressedThisFrame) MoveHighlight(1);
            else if (Keyboard.current.upArrowKey.wasPressedThisFrame) MoveHighlight(-1);
            else if (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame)
                Choose(Keyboard.current.shiftKey.isPressed);
        }

        /// <summary>Both deferred flags are consumed here, one frame (well, one PHASE — see below) after
        /// they were set, never inline at the set site:
        ///   • focusPending — Open() runs inside Update(), which race-shares the frame with EventSystem's own
        ///     Update() (driving InputSystemUIInputModule.Process()) in an order this component does not
        ///     control. Calling ActivateInputField()/Select() from LateUpdate instead means the field is not
        ///     yet the selected UI object when this frame's input module ran, so even if this frame's 'K'
        ///     keypress produced a text event, there is nothing selected for it to land on. That is the whole
        ///     mechanism behind "the chord cannot ... leak into the field" — deferring the FOCUS, not
        ///     filtering the text.
        ///   • searchPending — set by Open() (initial empty-query search) and by the input field's own
        ///     onValueChanged (every keystroke, per the brief's explicit no-debounce instruction). Coalescing
        ///     into LateUpdate is NOT a debounce: it still runs once per keystroke, zero added latency beyond
        ///     the same frame — it only guards against the same destroy-then-rebuild-twice-in-one-frame trap
        ///     TabStripView and NavigatorView both document for their own RequestRebuild.</summary>
        void LateUpdate()
        {
            if (popupGO == null) return;

            if (focusPending)
            {
                focusPending = false;
                inputField.ActivateInputField();
                inputField.Select();
            }

            if (searchPending)
            {
                searchPending = false;
                RunSearch(inputField.text);
            }
        }

        void Open()
        {
            if (popupGO != null) return;   // defensive; both call sites already guard, see their own comments.

            hits.Clear();
            rowBackgrounds.Clear();
            highlighted = -1;

            BuildPopup();

            focusPending = true;
            searchPending = true;   // empty-query first search; QuickOpen.Search("") already returns [] (Q4).
        }

        void Close()
        {
            if (popupGO == null) return;
            popupGO.SetActive(false);   // same immediate-hide-before-deferred-Destroy precaution every
            Destroy(popupGO);            // Rebuild() in this codebase takes, even though nothing rebuilds
                                          // popupGO's siblings this same frame today — cheap insurance against
                                          // a future edit that calls Close() from somewhere Open() also runs.
            popupGO = null;
            inputField = null;
            listContent = null;
            listElement = null;
            rowBackgrounds.Clear();
            hits.Clear();
            highlighted = -1;
            focusPending = false;
            searchPending = false;
            // Link mode lasts exactly as long as the palette it was opened for — an Escape out of it leaves
            // Ctrl+K byte-for-byte what it was.
            acceptChosen = null;
        }

        // ── Search / selection ────────────────────────────────────────────────────

        void RunSearch(string query)
        {
            // Read documentController.Document FRESH every search, never cached across calls —
            // NotesDocumentController.LoadDocument swaps the whole instance, and this class's own
            // OpenForPane/Attach hold no OnDocumentChanged subscription to invalidate a cached copy.
            // documentController CAN still be null here: WorkspaceBuilder.EnsureDocumentController only
            // resolves it when a NotesRootBuilder already exists somewhere in the scene (its own doc), so a
            // scene without one leaves this field null for the component's whole life — no Task revives it
            // later, there is no second assignment site. QuickOpen.Search tolerates a null doc by design
            // (Q-guard), so this needs no null branch of its own to stay crash-free.
            //
            // AND CTRL+K IS NOT BLANK IN THAT SCENE, as of Task 10e's review round: BOTH world candidates —
            // the world map and every POI — are collected above Search's own doc==null guard, because
            // neither is reachable through a page any anymore and CollectWorldHits no longer even takes a
            // document to be gated on (see QuickOpen's class doc). Only PAGE hits need one. A doc-less scene
            // therefore searches the whole world and none of the notes, which is exactly what exists in it.
            var doc = documentController != null ? documentController.Document : null;

            hits.Clear();
            // The world list is built fresh on every search, same as `doc` immediately above, and by the same
            // mapper NavigatorView's «Мир» uses — WorldObjectSource.Collect, which this class's own private
            // copy became in Task 10e (see that class's doc for why the two must not diverge). Subscribing to
            // PoiManager.OnPoisChanged the way the navigator does would buy nothing here: a search runs on the
            // keystroke, so it always reads the POIs as they are at that instant.
            hits.AddRange(QuickOpen.Search(doc, WorldObjectSource.Collect(poiManager), query, ResultLimit));
            lastQuery = query ?? "";

            // THE WORLD MAP IS NOT A LINK TARGET. Its hit exists so Ctrl+K can open the map tab, and it
            // carries no id at all (QuickOpen.CollectWorldMapHit builds Target with Id="" and no World) —
            // the one row in this list with nothing for [[kind:id|name]] to point at. Dropped from the LIST
            // rather than refused at accept time, so link mode never offers a row that would do nothing.
            if (acceptChosen != null)
                hits.RemoveAll(h => h == null || h.World == null && (h.Target == null || string.IsNullOrEmpty(h.Target.Id)));

            QuickOpen.OrderBySection(hits);   // разделы d12; индексы выделения — уже по этому порядку
            highlighted = hits.Count > 0 ? 0 : -1;
            RebuildRows();
        }

        void MoveHighlight(int delta)
        {
            if (hits.Count == 0) { highlighted = -1; return; }
            highlighted = ((highlighted + delta) % hits.Count + hits.Count) % hits.Count;
            RebuildRows();   // не только фон: у тёмной выделенной строки и текст другого цвета (OnSelected)
        }

        void Choose(bool inOtherPane) => ChooseIndex(highlighted, inOtherPane);

        void ChooseIndex(int index, bool inOtherPane)
        {
            // The "nothing highlighted" case: Up/Down/Enter pressed before any search ever produced a hit
            // (an empty query returns [] by Q4, and a query matching nothing returns [] too), so highlighted
            // is still -1 and Enter must do nothing rather than index a list that was never populated. This
            // used to be justified by the null-document case as well; since Task 10e's review round a null
            // document still yields world hits, so that is no longer an empty-list state and this guard rests
            // on the empty-query/no-match one alone.
            if (index < 0 || index >= hits.Count) return;

            QuickHit hit = hits[index];

            // LINK MODE: the row is a target to point AT, not a tab to open. Closed first, for the same
            // reason the open path closes first — the palette must not still be on screen while whatever
            // accepting does runs, and here that includes putting the caret back in the row it came from.
            if (acceptChosen != null)
            {
                var accept = acceptChosen;
                Close();                 // clears acceptChosen, hence the local copy above
                accept(hit);
                return;
            }

            SurfaceRef target = hit.Target;

            // World != null (Task 10b, W2) means this row is a WORLD OBJECT, not a page: QuickHit.Target
            // carries no usable id for it (Page/"" — no page is involved at all), and the identity to open
            // travels on World instead. Opening it opens THE PLACE — its editor — per the Task 10c checkpoint
            // ruling that a point of interest IS its editor menu; the same SurfaceRef the navigator's «Мир»
            // row, the map popup's «Редактировать» and a double-click on the marker
            // (MapScreenController.OpenPoiFromMap) all produce, through the one factory the four of them
            // share (WorldSurface.PoiEditor), so they focus one tab rather than opening near-identical ones.
            //
            // Task 10b created a PAGE here instead (NotesDocOps.EnsurePageFor) and opened that. Removed, not
            // merely bypassed: auto-creating a note for a place the user only looked at produced clutter with
            // no function now that «Мир» no longer reads NotesPage.Bound, and it contradicted the second half
            // of the same ruling — a note about a place is an ordinary note the user authors deliberately.
            // EnsurePageFor itself stays (Р3's binding work is its real caller); this call site does not.
            //
            // The PAGE-hit path above is untouched: a page found by its own name is a note the user searched
            // for by name, and opening anything else would not be the row they read.
            if (hit.World != null) target = WorldSurface.PoiEditor(hit.World.Id);

            Close();   // before Open() — same ordering NavContextMenu.AddItem uses for its own onClick, so
                       // the palette is never still on screen (or the active canvas) underneath whatever
                       // opening the target surface does next.
            controller.Open(target, hit.Title, inOtherPane);
        }

        // ── Construction (built fresh on every Open, torn down whole on every Close) ─

        void BuildPopup()
        {
            var canvasGO = new GameObject(CanvasName, typeof(RectTransform));
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasSortingOrder;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
            popupGO = canvasGO;

            var backdropGO = new GameObject("Backdrop", typeof(RectTransform));
            backdropGO.transform.SetParent(canvasGO.transform, false);
            var backdropImg = backdropGO.AddComponent<Image>();
            ThemeService.Tag(backdropImg, ThemeRole.Scrim);
                                                                  // NavContextMenu's fully invisible one.
            var backdropBtn = backdropGO.AddComponent<Button>();
            backdropBtn.onClick.AddListener(Close);   // dismiss-on-click: ordinary desktop behaviour for a
                                                        // palette, the same choice NavContextMenu makes and
                                                        // for the same reason ConfirmDialog gives for NOT
                                                        // making it — this isn't a destructive decision.
            var backdropRect = backdropGO.GetComponent<RectTransform>();
            backdropRect.anchorMin = Vector2.zero;
            backdropRect.anchorMax = Vector2.one;
            backdropRect.offsetMin = Vector2.zero;
            backdropRect.offsetMax = Vector2.zero;

            var panelGO = new GameObject("Palette", typeof(RectTransform));
            panelGO.transform.SetParent(canvasGO.transform, false);   // AFTER backdrop → wins raycasts, the
                                                                        // same ordering NavContextMenu documents.
            var panelRect = panelGO.GetComponent<RectTransform>();
            // Карточка d12: surface, скругление 16, тень; висит сверху (110 от верха), а не по центру —
            // при длинном списке поле ввода не прыгает.
            const int blur = 24;
            var shadow = SoftUi.Layer(panelRect, "Shadow", SoftSprites.Shadow(SoftMetrics.PanelRadius, blur), ThemeRole.ShadowFloat);
            shadow.rectTransform.offsetMin = new Vector2(-blur, -blur - 10f);
            shadow.rectTransform.offsetMax = new Vector2(blur, blur - 10f);
            SoftUi.Layer(panelRect, "Fill", SoftSprites.Rounded(SoftMetrics.PanelRadius), ThemeRole.Panel).raycastTarget = true;
            panelRect.anchorMin = new Vector2(0.5f, 1f);
            panelRect.anchorMax = new Vector2(0.5f, 1f);
            panelRect.pivot = new Vector2(0.5f, 1f);
            panelRect.sizeDelta = new Vector2(PaletteWidth, 0f);   // width fixed; height content-driven below.
            panelRect.anchoredPosition = new Vector2(0f, -110f);

            var vlg = panelGO.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(0, 0, 0, 0);
            vlg.spacing = 0f;
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;   // each section (input/list/footer) keeps its own preferredHeight.
            // Panel's OWN height is driven by its children's total preferred height — the one place in this
            // file a ContentSizeFitter belongs (mirrors ConfirmDialog.BuildBase); the List section below gets
            // its height from ITS OWN LayoutElement.preferredHeight instead (see RebuildRows), never from a
            // ContentSizeFitter of its own, since the panel's VerticalLayoutGroup is what sizes that child.
            panelGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            BuildInputRow(panelGO.transform);
            BuildListContainer(panelGO.transform);
            BuildFooter(panelGO.transform);
        }

        void BuildInputRow(Transform parent)
        {
            var go = new GameObject("Input", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.AddComponent<LayoutElement>().preferredHeight = InputHeight;

            // Строка поиска d12: без своей заливки, лупа слева, текст 18, снизу черта line.
            var img = go.AddComponent<Image>();
            ThemeService.Tag(img, ThemeRole.Panel, 0f);
            var input = go.AddComponent<InputField>();
            input.targetGraphic = img;
            input.transition = Selectable.Transition.None;
            var loupe = SoftUi.Label(go.transform, "⌕", 20, ThemeRole.Mut, anchor: TextAnchor.MiddleCenter);
            loupe.raycastTarget = false;
            var lr = loupe.rectTransform;
            lr.anchorMin = new Vector2(0f, 0f); lr.anchorMax = new Vector2(0f, 1f);
            lr.pivot = new Vector2(0f, 0.5f);
            lr.sizeDelta = new Vector2(24f, 0f); lr.anchoredPosition = new Vector2(16f, 0f);
            var rule = SoftUi.Node("Rule", go.transform);
            rule.anchorMin = Vector2.zero; rule.anchorMax = new Vector2(1f, 0f);
            rule.pivot = new Vector2(0.5f, 0f);
            rule.sizeDelta = new Vector2(0f, 1f);
            var ruleImg = rule.gameObject.AddComponent<Image>();
            ruleImg.raycastTarget = false;
            ThemeService.Tag(ruleImg, ThemeRole.Border);

            var textGO = new GameObject("Text", typeof(RectTransform));
            textGO.transform.SetParent(go.transform, false);
            var text = textGO.AddComponent<Text>();
            text.font = builtinFont;
            text.fontSize = 18;
            ThemeService.Tag(text, ThemeRole.Txt);
            text.alignment = TextAnchor.MiddleLeft;
            text.supportRichText = false;
            var textRect = textGO.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(48f, 0f);
            textRect.offsetMax = new Vector2(-18f, 0f);
            input.textComponent = text;

            var placeholderGO = new GameObject("Placeholder", typeof(RectTransform));
            placeholderGO.transform.SetParent(go.transform, false);
            var placeholder = placeholderGO.AddComponent<Text>();
            placeholder.text = "Поиск по страницам и тексту...";
            placeholder.font = builtinFont;
            placeholder.fontSize = 18;
            ThemeService.Tag(placeholder, ThemeRole.Mut);
            placeholder.alignment = TextAnchor.MiddleLeft;
            var placeholderRect = placeholderGO.GetComponent<RectTransform>();
            placeholderRect.anchorMin = Vector2.zero;
            placeholderRect.anchorMax = Vector2.one;
            placeholderRect.offsetMin = new Vector2(48f, 0f);
            placeholderRect.offsetMax = new Vector2(-18f, 0f);
            input.placeholder = placeholder;

            // Re-run QuickOpen.Search on every keystroke, no debounce (brief Step 3) — flagged pending and
            // consumed in LateUpdate purely for same-frame coalescing, not to delay it; see LateUpdate's doc.
            input.onValueChanged.AddListener(_ => searchPending = true);

            inputField = input;
        }

        void BuildListContainer(Transform parent)
        {
            var go = new GameObject("List", typeof(RectTransform));
            go.transform.SetParent(parent, false);

            var vlg = go.AddComponent<VerticalLayoutGroup>();
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = true;
            // TRUE, not false: this is the group that must APPLY each row's own preferredHeight (RowHeight)
            // to its actual rect — with childControlHeight=false, Unity's layout pass calls the
            // position-only SetChildAlongAxisWithScale overload, which stacks children using their
            // preferredHeight but never writes it into rect.sizeDelta, leaving every row at whatever height
            // its freshly-created RectTransform already had. Mirrors the panel's own vlg 70 lines up
            // (BuildPopup: childControlHeight = true; childForceExpandHeight = false) — "control height, but
            // don't force-expand it past the child's own preferredHeight" is the correct shape for a
            // fixed-row-height list, the same shape NavigatorView.cs and GenerationProgressUI.cs both use
            // by leaving this field at Unity's own default (true).
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;
            vlg.spacing = 0f;
            vlg.padding = new RectOffset(8, 8, 8, 8);

            listElement = go.AddComponent<LayoutElement>();
            listElement.preferredHeight = 0f;   // updated every RebuildRows to hits.Count * RowHeight; 0 here
                                                  // is exactly right for the empty state — no query typed yet,
                                                  // or a query that matched nothing. (A missing DOCUMENT is no
                                                  // longer such a state: world hits survive it — see
                                                  // RunSearch.) No ScrollRect, no placeholder; the section
                                                  // simply collapses to nothing between Input and Footer.

            listContent = go.transform;
        }

        void BuildFooter(Transform parent)
        {
            var go = new GameObject("Footer", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.AddComponent<LayoutElement>().preferredHeight = FooterHeight;

            var textGO = new GameObject("Text", typeof(RectTransform));
            textGO.transform.SetParent(go.transform, false);
            var text = textGO.AddComponent<Text>();
            // The load-bearing substring is «Enter — открыть · Shift+Enter — открыть рядом», verbatim from
            // the brief — «рядом», never «справа»: WorkspaceOps.Open(inOtherPane) means "the pane that is
            // NOT focused" (NavContextMenu's own comment makes the identical point for «Открыть рядом»), and
            // with focus already on the right-hand pane, «справа» would open on the LEFT and lie. ↑↓/Esc are
            // added context around that required phrase, not a replacement for it.
            text.text = "<b>↑↓</b> — выбор     <b>Enter</b> — открыть     <b>Shift+Enter</b> — открыть рядом     <b>Esc</b> — закрыть";
            text.supportRichText = true;
            text.font = builtinFont;
            text.fontSize = SoftMetrics.CaptionSize;
            ThemeService.Tag(text, ThemeRole.Mut);
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            var textRect = textGO.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(18f, 0f);
            textRect.offsetMax = new Vector2(-18f, 0f);
            var topRule = SoftUi.Node("Rule", go.transform);
            topRule.anchorMin = new Vector2(0f, 1f); topRule.anchorMax = Vector2.one;
            topRule.pivot = new Vector2(0.5f, 1f);
            topRule.sizeDelta = new Vector2(0f, 1f);
            var topRuleImg = topRule.gameObject.AddComponent<Image>();
            topRuleImg.raycastTarget = false;
            ThemeService.Tag(topRuleImg, ThemeRole.Border);
        }

        // ── Rows ─────────────────────────────────────────────────────────────────

        void RebuildRows()
        {
            // SetActive(false) before Destroy() — Destroy() is deferred to end of frame, so without
            // deactivating first, stale and freshly-built rows would both render for one frame; same trap
            // TabStripView.Rebuild and NavigatorView.Rebuild both document for themselves.
            for (int i = listContent.childCount - 1; i >= 0; i--)
            {
                var child = listContent.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
            rowBackgrounds.Clear();

            float height = hits.Count > 0 ? 16f : 0f;   // поля списка сверху и снизу
            QuickSection? section = null;
            for (int i = 0; i < hits.Count; i++)
            {
                var sec = QuickOpen.SectionOf(hits[i]);
                if (sec != section)
                {
                    section = sec;
                    BuildCaption(QuickOpen.SectionTitle(sec), i > 0);
                    height += CaptionHeight + (i > 0 ? 8f : 0f);
                }
                rowBackgrounds.Add(BuildRow(i, hits[i], i == highlighted));
                height += sec == QuickSection.Text ? TwoLineRowHeight : RowHeight;
            }
            listElement.preferredHeight = height;
        }

        string lastQuery = "";

        /// <summary>Подпись раздела (rw-label): 15, приглушённая.</summary>
        void BuildCaption(string title, bool gapAbove)
        {
            var go = new GameObject("Caption_" + title, typeof(RectTransform));
            go.transform.SetParent(listContent, false);
            go.AddComponent<LayoutElement>().preferredHeight = CaptionHeight + (gapAbove ? 8f : 0f);
            var t = SoftUi.Label(go.transform, title, SoftMetrics.LabelSize, ThemeRole.Mut, anchor: TextAnchor.LowerLeft);
            t.raycastTarget = false;
            var r = t.rectTransform;
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(10f, 2f); r.offsetMax = new Vector2(-10f, 0f);
        }

        /// <summary>Совпадение в строке — цветом accent-soft-text и полужирным (выделить фоном, как в
        /// макете, обычный Text не умеет).</summary>
        string Marked(string text, bool onSelected)
        {
            var c = ThemeService.Get(onSelected ? ThemeRole.OnSelected : ThemeRole.AccentSoftText);
            return QuickOpen.MarkMatch(text, lastQuery, $"<color=#{ColorUtility.ToHtmlStringRGB(c)}><b>", "</b></color>");
        }

        Image BuildRow(int index, QuickHit hit, bool isHighlighted)
        {
            var section = QuickOpen.SectionOf(hit);
            float rowHeight = section == QuickSection.Text ? TwoLineRowHeight : RowHeight;
            var rowGO = new GameObject($"Row_{index}", typeof(RectTransform));
            rowGO.transform.SetParent(listContent, false);
            rowGO.AddComponent<LayoutElement>().preferredHeight = rowHeight;
            // Structural containment for long titles/snippets — Tasks 6/7 both learned arithmetic truncation
            // alone is not a guarantee, because the row's ancestor layout can still land it narrower than
            // whatever width truncation was budgeted against. Clips every child to the row's REAL post-layout
            // rect; any ellipsis is cosmetic (here, QuickOpen's own Snippet already carries one where its
            // context window was cut — nothing further is added at render time).
            rowGO.AddComponent<RectMask2D>();

            var bg = SoftUi.Plate(rowGO, ThemeRole.Selected, SoftMetrics.SegmentRadius);
            TagRowBackground(bg, isHighlighted);

            var btn = rowGO.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.None;
            int capturedIndex = index;
            // Mouse click opens the SAME way Enter does — in the focused pane, never the other; Shift-click
            // isn't wired (the brief specifies Shift+ENTER, not a mouse chord, for "other pane").
            btn.onClick.AddListener(() => ChooseIndex(capturedIndex, inOtherPane: false));

            var titleGO = new GameObject("Title", typeof(RectTransform));
            titleGO.transform.SetParent(rowGO.transform, false);
            var title = titleGO.AddComponent<Text>();
            title.supportRichText = true;
            title.text = section == QuickSection.Text ? (hit.Title ?? "") : Marked(hit.Title ?? "", isHighlighted);
            title.font = builtinFont;
            title.fontSize = SoftMetrics.BodySize;
            ThemeService.Tag(title, isHighlighted ? ThemeRole.OnSelected : ThemeRole.Txt);
            title.alignment = section == QuickSection.Text ? TextAnchor.LowerLeft : TextAnchor.MiddleLeft;
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            title.verticalOverflow = VerticalWrapMode.Truncate;
            title.raycastTarget = false;   // clicks must reach the row's own Button, not the label.
            var titleRect = titleGO.GetComponent<RectTransform>();
            titleRect.anchorMin = Vector2.zero;
            titleRect.anchorMax = Vector2.one;
            if (section == QuickSection.Text)
            {
                // Две строки d12: имя страницы, под ним выдержка с отмеченным совпадением.
                titleRect.anchorMin = new Vector2(0f, 0.5f);
                titleRect.offsetMin = new Vector2(10f, 1f);
                titleRect.offsetMax = new Vector2(-10f, -4f);
                var snip = SoftUi.Label(rowGO.transform, Marked(hit.Snippet ?? "", isHighlighted), SoftMetrics.SmallSize,
                    isHighlighted ? ThemeRole.OnSelected : ThemeRole.Mut);
                snip.supportRichText = true;
                snip.raycastTarget = false;
                snip.horizontalOverflow = HorizontalWrapMode.Overflow;
                snip.alignment = TextAnchor.UpperLeft;
                var sr = snip.rectTransform;
                sr.anchorMin = Vector2.zero; sr.anchorMax = new Vector2(1f, 0.5f);
                sr.offsetMin = new Vector2(10f, 4f); sr.offsetMax = new Vector2(-10f, -1f);
                return bg;
            }
            titleRect.offsetMin = new Vector2(10f, 0f);
            titleRect.offsetMax = new Vector2(-(KindColumnWidth + 8f), 0f);
            if (section == QuickSection.World && !string.IsNullOrEmpty(hit.Kind))
            {
                // Тип места — плашкой справа (rw-pill на surface-2).
                var pillHost = SoftUi.Node("KindPill", rowGO.transform);
                var label = SoftUi.Label(pillHost, hit.Kind, SoftMetrics.CaptionSize, ThemeRole.Mut, anchor: TextAnchor.MiddleCenter);
                label.raycastTarget = false;
                float w = Mathf.Min(label.preferredWidth + 18f, KindColumnWidth);
                pillHost.anchorMin = pillHost.anchorMax = new Vector2(1f, 0.5f);
                pillHost.pivot = new Vector2(1f, 0.5f);
                pillHost.sizeDelta = new Vector2(w, SoftMetrics.PillHeight);
                pillHost.anchoredPosition = new Vector2(-10f, 0f);
                var pillImg = SoftUi.Plate(pillHost.gameObject, ThemeRole.Panel2, (int)(SoftMetrics.PillHeight / 2f));
                pillImg.raycastTarget = false;
                label.transform.SetAsLastSibling();
                SoftUi.Stretch(label.rectTransform);
                return bg;
            }

            // Right column: Snippet when this hit HAS one (a body-text hit), else Kind. This is a deliberate
            // reading of the brief's literal "title left, kind right" beyond QuickHit's own field shapes —
            // see QuickOpen.cs: TryAddBodyHit sets BOTH Title and Kind to the source page's name, so a
            // literal Kind-only render would print the same string twice for every body hit and make two
            // hits inside the same page visually indistinguishable, with no reason shown for why either
            // matched. Snippet ?? Kind loses nothing on either branch — for a name hit Snippet is null and
            // Kind is "" anyway (blank, exactly the literal spec); for a body hit the discarded Kind value
            // was pure duplication of Title.
            var kindGO = new GameObject("Kind", typeof(RectTransform));
            kindGO.transform.SetParent(rowGO.transform, false);
            var kind = kindGO.AddComponent<Text>();
            kind.text = hit.Snippet ?? hit.Kind ?? "";
            kind.font = builtinFont;
            kind.fontSize = SoftMetrics.SmallSize;
            ThemeService.Tag(kind, isHighlighted ? ThemeRole.OnSelected : ThemeRole.Mut);
            kind.alignment = TextAnchor.MiddleRight;
            kind.horizontalOverflow = HorizontalWrapMode.Overflow;
            kind.verticalOverflow = VerticalWrapMode.Truncate;
            kind.raycastTarget = false;
            var kindRect = kindGO.GetComponent<RectTransform>();
            kindRect.anchorMin = new Vector2(1f, 0f);
            kindRect.anchorMax = Vector2.one;
            kindRect.pivot = new Vector2(1f, 0.5f);
            kindRect.sizeDelta = new Vector2(KindColumnWidth, 0f);
            kindRect.anchoredPosition = new Vector2(-10f, 0f);

            return bg;
        }

        void RefreshHighlight()
        {
            for (int i = 0; i < rowBackgrounds.Count; i++)
            {
                if (rowBackgrounds[i] == null) continue;   // defensive; rows and this list are rebuilt together.
                TagRowBackground(rowBackgrounds[i], i == highlighted);
            }
        }

        static void TagRowBackground(Image bg, bool isHighlighted)
        {
            // Выделенная строка — тёмная (is-selected d12), прочие без заливки, но ловят луч.
            if (isHighlighted) ThemeService.Tag(bg, ThemeRole.Selected);
            else ThemeService.Tag(bg, ThemeRole.Selected, 0f);
                                                                // same trick NavigatorView's row bg uses),
                                                                // needed so an unhighlighted row stays clickable.
        }
    }
}
