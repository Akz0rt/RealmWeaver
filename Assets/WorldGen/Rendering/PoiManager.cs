using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WorldGen.Generation;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Owns the POI list. Handles generation, add/delete, marker spawning.
    /// Attach to any GameObject in the scene alongside WorldMapRenderer.
    /// Assign mapRenderer in the Inspector.
    /// </summary>
    public class PoiManager : MonoBehaviour
    {
        [Header("Dependencies")]
        public WorldMapRenderer mapRenderer;

        [Header("Marker settings")]
        [Tooltip("Y height above map surface for POI markers.")]
        public float poiYOffset = 0.5f;
        [Tooltip("Base icon side length in world units, before per-POI IconScale is applied.")]
        public float iconWorldSize = 36f;
        [Tooltip("Base label character size, before per-POI LabelScale is applied.")]
        public float labelCharacterSize = 1.5f;
        [Tooltip("Показывать текстовую подпись названия над маркером на карте. Имя всегда хранится в данных точки и доступно в панели редактирования — это только отображение на карте.")]
        public bool showPoiLabels = false;

        [Header("Масштаб маркеров по зуму")]
        [Tooltip("Контроллер камеры (для orthographicSize и NaturalFitSize). Если не задан — ищется в сцене.")]
        public MapCameraController cameraController;
        [Range(0f, 1f)]
        [Tooltip("0 = мировой фикс (маркер мельчает/раздувается); 1 = постоянный экранный размер. 0.5 = частичная реакция.")]
        public float zoomScaleExponent = 0.5f;
        [Tooltip("Маркер базового масштаба не мельче этого размера на экране (px).")]
        public float minMarkerScreenPx = 26f;
        [Tooltip("Маркер базового масштаба не крупнее этого размера на экране (px).")]
        public float maxMarkerScreenPx = 64f;

        float lastAppliedOrtho = -1f;

        readonly List<PoiData> pois = new List<PoiData>();
        readonly Dictionary<string, PoiMarkerView> markers = new Dictionary<string, PoiMarkerView>();
        Transform poiContainer;
        string selectedPoiId;

        public event Action<PoiData> OnSelectionChanged;
        public event Action OnPoisChanged;
        public event Action<bool> OnPlacementArmedChanged;
        // Ц2 Task 6: fired at the end of DeletePoi, BEFORE OnPoisChanged, with the deleted POI's id —
        // DungeonManager self-subscribes (see its own doc) so a building/town interior tree never outlives
        // the POI it belongs to, regardless of which UI called DeletePoi (PoiEditPanel, PoiEditorScreen —
        // both call sites stay untouched, this is the single shared seam).
        public event Action<string> OnPoiDeleted;

        /// <summary>true — «+ Добавить точку» взведён: следующий клик по пустой клетке карты создаст точку.</summary>
        public bool PlacementArmed { get; private set; }

        public IReadOnlyList<PoiData> GetAllPois() => pois;

        public PoiData GetSelectedPoi() =>
            selectedPoiId != null && pois.Any(p => p.Id == selectedPoiId)
                ? pois.First(p => p.Id == selectedPoiId)
                : null;

        /// <summary>POI by id, or null. Used by the info popup / interaction routing.</summary>
        public PoiData GetPoiById(string id) =>
            id != null ? pois.FirstOrDefault(p => p.Id == id) : null;

        void Awake()
        {
            var containerGO = new GameObject("PoiContainer");
            // Parent to mapRenderer so markers share the map's local coordinate space
            containerGO.transform.SetParent(mapRenderer != null ? mapRenderer.transform : transform, false);
            poiContainer = containerGO.transform;

            if (mapRenderer != null)
                mapRenderer.OnWorldRegenerated += ClearAll;
        }

        void OnDestroy()
        {
            if (mapRenderer != null)
                mapRenderer.OnWorldRegenerated -= ClearAll;
        }

        void LateUpdate()
        {
            if (cameraController == null) cameraController = FindObjectOfType<MapCameraController>();
            var cam = cameraController != null ? cameraController.targetCamera : null;
            if (cam == null || !cam.orthographic) return;

            float refSize = cameraController.NaturalFitSize;
            float ortho = cam.orthographicSize;
            if (refSize <= 0f || ortho <= 0f) return;                 // before first generation → leave zoomScale=1
            if (Mathf.Approximately(ortho, lastAppliedOrtho)) return; // zoom unchanged this frame
            lastAppliedOrtho = ortho;

            // Partial response (exponent) then clamp the base-scale marker's on-screen px into a readable band.
            float factor = Mathf.Pow(ortho / refSize, zoomScaleExponent);
            float basePx = iconWorldSize * factor * (Screen.height / (2f * ortho));
            if (basePx > 0f)
                factor *= Mathf.Clamp(basePx, minMarkerScreenPx, maxMarkerScreenPx) / basePx;

            foreach (var m in markers.Values)
                if (m != null) m.ApplyZoomScale(factor);
        }

        // ── Generation ─────────────────────────────────────────────────────────

        /// <summary>Clears existing POIs and generates count new ones, all typed Unknown. DM assigns types afterwards.</summary>
        public void GenerateAll(int count)
        {
            ClearAll();
            if (mapRenderer?.Cells == null) return;

            var candidates = mapRenderer.Cells
                .Where(c => c.Terrain != CellTerrain.Sea)
                .OrderBy(_ => Guid.NewGuid())
                .Take(count)
                .ToList();

            foreach (var cell in candidates)
            {
                var poi = MakePoi(PoiType.Unknown, cell);
                pois.Add(poi);
                SpawnMarker(poi);
            }

            OnPoisChanged?.Invoke();
        }

        /// <summary>Adds a single typeless POI to a random unoccupied non-ocean cell.</summary>
        public void AddOne()
        {
            if (mapRenderer?.Cells == null) return;

            var occupied = new HashSet<int>(pois.Select(p => p.OwnerCellId));
            var candidates = mapRenderer.Cells
                .Where(c => c.Terrain != CellTerrain.Sea && !occupied.Contains(c.Id))
                .ToList();

            if (candidates.Count == 0) return;

            var cell = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            var poi = MakePoi(PoiType.Unknown, cell);
            pois.Add(poi);
            SpawnMarker(poi);
            OnPoisChanged?.Invoke();
        }

        /// <summary>Replaces all current POIs with a previously-saved list — used when loading a project.</summary>
        public void LoadPois(List<PoiData> loadedPois)
        {
            ClearAll();
            foreach (var poi in loadedPois)
            {
                pois.Add(poi);
                SpawnMarker(poi);
            }
            OnPoisChanged?.Invoke();
        }

        // ── CRUD ───────────────────────────────────────────────────────────────

        public void DeletePoi(string id)
        {
            var poi = pois.FirstOrDefault(p => p.Id == id);
            if (poi == null) return;
            pois.Remove(poi);
            DestroyMarker(id);
            if (selectedPoiId == id) { selectedPoiId = null; OnSelectionChanged?.Invoke(null); }
            OnPoiDeleted?.Invoke(id);
            OnPoisChanged?.Invoke();
        }

        public void ClearAll()
        {
            foreach (var id in markers.Keys.ToList())
                DestroyMarker(id);
            pois.Clear();
            selectedPoiId = null;
            OnSelectionChanged?.Invoke(null);
            OnPoisChanged?.Invoke();
        }

        public void UpdatePoiName(string id, string name)
        {
            var poi = pois.FirstOrDefault(p => p.Id == id);
            if (poi == null) return;
            poi.Name = name;
            if (markers.TryGetValue(id, out var m)) m.Refresh();
            // Raised here as of Task 10e: a POI's name is now a ROW TITLE, in the navigator's «Мир» and in
            // Ctrl+K (WorldObjectSource.Collect reads poi.Name through MapScreenController.PoiTitle), so a
            // rename that raises nothing leaves the tree showing a name the DM just replaced until some
            // unrelated OnLayoutChanged/OnDocumentChanged happens to arrive. Refreshing the marker alone was
            // enough while the name only appeared on the map.
            //
            // Safe to raise from here specifically: both callers are onEndEdit handlers
            // (PoiEditorScreen.cs:489, PoiEditPanel.cs:353), so this cannot fire per keystroke, and the two
            // existing listeners (PoiToolPanel.RebuildList, PoiEditPanel.RefreshFromSelection) re-reading a
            // COMMITTED rename is what they want anyway. NavigatorView coalesces it into one LateUpdate
            // rebuild regardless (RequestRebuild).
            OnPoisChanged?.Invoke();
        }

        public void UpdatePoiDescription(string id, string desc)
        {
            var poi = pois.FirstOrDefault(p => p.Id == id);
            if (poi != null) poi.Description = desc;
        }

        public void UpdatePoiType(string id, PoiType type)
        {
            var poi = pois.FirstOrDefault(p => p.Id == id);
            if (poi == null) return;
            poi.Type = type;
            if (markers.TryGetValue(id, out var m)) m.Refresh();
        }

        public void UpdatePoiIconBytes(string id, byte[] bytes, string displayPath)
        {
            var poi = pois.FirstOrDefault(p => p.Id == id);
            if (poi == null) return;
            poi.CustomIconBytes = bytes;
            poi.CustomSpritePath = displayPath;
            if (markers.TryGetValue(id, out var m)) m.Refresh();
        }

        public void UpdatePoiIconScale(string id, float scale)
        {
            var poi = pois.FirstOrDefault(p => p.Id == id);
            if (poi == null) return;
            poi.IconScale = scale;
            if (markers.TryGetValue(id, out var m)) m.Refresh();
        }

        public void UpdatePoiLabelScale(string id, float scale)
        {
            var poi = pois.FirstOrDefault(p => p.Id == id);
            if (poi == null) return;
            poi.LabelScale = scale;
            if (markers.TryGetValue(id, out var m)) m.Refresh();
        }

        public void SnapOwnerCellToPosition(string id)
        {
            var poi = pois.FirstOrDefault(p => p.Id == id);
            if (poi == null || mapRenderer?.Cells == null) return;
            float bestDistSq = float.MaxValue;
            int bestCell = poi.OwnerCellId;
            foreach (var cell in mapRenderer.Cells)
            {
                float dx = cell.Site.X - poi.WorldPosition.X;
                float dy = cell.Site.Y - poi.WorldPosition.Y;
                float dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq) { bestDistSq = dSq; bestCell = cell.Id; }
            }
            poi.OwnerCellId = bestCell;
            OnPoisChanged?.Invoke();
        }

        public void MovePoiTo(string id, System.Numerics.Vector2 pos, int newOwnerCellId)
        {
            var poi = pois.FirstOrDefault(p => p.Id == id);
            if (poi == null) return;
            poi.WorldPosition = pos;
            poi.OwnerCellId = newOwnerCellId;
            if (markers.TryGetValue(id, out var m)) m.SetVisualPosition(pos);
        }

        // ── Selection ──────────────────────────────────────────────────────────

        public void SelectPoi(string id)
        {
            if (selectedPoiId == id) return;
            if (selectedPoiId != null && markers.TryGetValue(selectedPoiId, out var prev))
                prev.SetHighlighted(false);
            selectedPoiId = id;
            if (id != null && markers.TryGetValue(id, out var next))
                next.SetHighlighted(true);
            OnSelectionChanged?.Invoke(GetSelectedPoi());
        }

        public void DeselectAll() => SelectPoi(null);

        // ── Placement arming (arm-then-click на карте) ───────────────────────────

        public void ArmPlacement()
        {
            if (PlacementArmed) return;
            PlacementArmed = true;
            OnPlacementArmedChanged?.Invoke(true);
        }

        public void DisarmPlacement()
        {
            if (!PlacementArmed) return;
            PlacementArmed = false;
            OnPlacementArmedChanged?.Invoke(false);
        }

        public void TogglePlacement()
        {
            if (PlacementArmed) DisarmPlacement();
            else ArmPlacement();
        }

        /// <summary>
        /// Создаёт точку в конкретной позиции карты (arm-then-click), владелец — ближайшая
        /// не-океаническая клетка, и выделяет её. null, если карта пуста.
        /// </summary>
        public PoiData AddAt(System.Numerics.Vector2 pos)
        {
            if (mapRenderer?.Cells == null) return null;

            VoronoiCell best = null;
            float bestSq = float.MaxValue;
            foreach (var c in mapRenderer.Cells)
            {
                if (c.Terrain == CellTerrain.Sea) continue;
                float dx = c.Site.X - pos.X, dy = c.Site.Y - pos.Y;
                float d = dx * dx + dy * dy;
                if (d < bestSq) { bestSq = d; best = c; }
            }
            if (best == null) return null;

            var poi = new PoiData
            {
                Type = PoiType.Unknown,
                Name = DefaultName(PoiType.Unknown),
                OwnerCellId = best.Id,
                WorldPosition = pos,
            };
            pois.Add(poi);
            SpawnMarker(poi);
            OnPoisChanged?.Invoke();
            SelectPoi(poi.Id);
            return poi;
        }

        /// <summary>Returns the PoiMarkerView for the given POI id, or null if not found.</summary>
        public PoiMarkerView GetMarkerView(string id)
        {
            if (id == null) return null;
            markers.TryGetValue(id, out var m);
            return m;
        }

        // ── Internals ──────────────────────────────────────────────────────────

        PoiData MakePoi(PoiType type, VoronoiCell cell) => new PoiData
        {
            Type = type,
            Name = DefaultName(type),
            OwnerCellId = cell.Id,
            WorldPosition = new System.Numerics.Vector2(cell.Site.X, cell.Site.Y),
        };

        void SpawnMarker(PoiData poi)
        {
            var go = new GameObject($"POI_{poi.Id}");
            go.transform.SetParent(poiContainer, false);
            var view = go.AddComponent<PoiMarkerView>();
            view.Initialize(poi, poiYOffset, iconWorldSize, labelCharacterSize, showPoiLabels);
            markers[poi.Id] = view;
            // Force LateUpdate to recompute + re-push the zoom factor next frame, so a marker spawned
            // while already zoomed gets the current scale instead of staying at zoomScale=1 until the
            // user next changes zoom (LateUpdate otherwise short-circuits on unchanged orthographicSize).
            lastAppliedOrtho = -1f;
        }

        void DestroyMarker(string id)
        {
            if (!markers.TryGetValue(id, out var m)) return;
            if (m != null) Destroy(m.gameObject);
            markers.Remove(id);
        }

        static string DefaultName(PoiType type)
        {
            switch (type)
            {
                case PoiType.Unknown:  return "Точка интереса";
                case PoiType.City:     return "Город";
                case PoiType.Ruin:     return "Руины";
                case PoiType.Dungeon:  return "Подземелье";
                case PoiType.Fortress: return "Крепость";
                case PoiType.Tower:    return "Башня";
                case PoiType.Temple:   return "Храм";
                case PoiType.Encounter: return "Встреча";
                case PoiType.Port:     return "Порт";
                default: return type.ToString();
            }
        }

        // ── Self-tests ─────────────────────────────────────────────────────────

        [ContextMenu("Self-Test: POI Generation")]
        public void SelfTestPoiGeneration()
        {
            // Build fixture: 5 fake non-ocean cells with sequential IDs and Sites.
            var fixtureCells = new List<VoronoiCell>();
            for (int i = 0; i < 5; i++)
                fixtureCells.Add(new VoronoiCell(i, new System.Numerics.Vector2(i * 10f, 0f))
                    { Terrain = CellTerrain.Land });

            // Directly exercise the placement logic (without WorldMapRenderer).
            const int wantCount = 3;
            var placed = fixtureCells
                .OrderBy(_ => Guid.NewGuid())
                .Take(wantCount)
                .Select(cell => MakePoi(PoiType.Unknown, cell))
                .ToList();

            bool countOk = placed.Count == wantCount;
            bool cellsValid = placed.All(p => p.OwnerCellId >= 0 && p.OwnerCellId < 5);
            bool noDuplicates = placed.Select(p => p.OwnerCellId).Distinct().Count() == placed.Count;

            bool ok = countOk && cellsValid && noDuplicates;
            Debug.Log(ok
                ? "Self-Test POI Generation: PASS"
                : $"Self-Test POI Generation: FAIL (count={placed.Count} wantOk={countOk}, cellsValid={cellsValid}, noDuplicates={noDuplicates})");
        }

        [ContextMenu("Self-Test: POI Load")]
        public void SelfTestLoadPois()
        {
            var loaded = new List<PoiData>
            {
                new PoiData { Type = PoiType.City, Name = "A", OwnerCellId = 0 },
                new PoiData { Type = PoiType.Ruin, Name = "B", OwnerCellId = 1 }
            };

            LoadPois(loaded);

            bool ok = GetAllPois().Count == 2
                && GetAllPois().Any(p => p.Name == "A")
                && GetAllPois().Any(p => p.Name == "B");

            ClearAll(); // leave the scene as it was before this test ran

            Debug.Log(ok
                ? "Self-Test POI Load: PASS"
                : $"Self-Test POI Load: FAIL (count={loaded.Count})");
        }

        [ContextMenu("Self-Test: POI Placeholder Factory")]
        public void SelfTestPlaceholderFactory()
        {
            bool ok = true;
            // Content hash → the PoiType that first produced it — catches a forgotten or
            // duplicated icon routine (all 11 medallions share the same frame, so two types
            // with identical pixels means their DrawIcon case is missing/copy-pasted).
            var seenHashes = new Dictionary<int, PoiType>();
            foreach (PoiType type in System.Enum.GetValues(typeof(PoiType)))
            {
                var sprite = PoiPlaceholderFactory.GetPlaceholder(type);
                bool spriteOk = sprite != null
                    && sprite.texture.width == 128
                    && sprite.texture.height == 128;
                // Иконка должна быть ОДНИМ кэшированным экземпляром (её делят маркеры, список и
                // панель редактирования) — проверяем идентичность ссылки при повторном запросе.
                bool sameInstance = ReferenceEquals(sprite, PoiPlaceholderFactory.GetPlaceholder(type));
                if (!spriteOk || !sameInstance)
                {
                    Debug.Log($"Self-Test POI Placeholder Factory: FAIL — {type} (valid={spriteOk}, cached={sameInstance})");
                    ok = false;
                }

                if (spriteOk)
                {
                    var px = sprite.texture.GetPixels32();
                    int h = 17;
                    unchecked
                    {
                        foreach (var c in px) h = h * 31 + (c.r | (c.g << 8) | (c.b << 16) | (c.a << 24));
                    }
                    if (seenHashes.TryGetValue(h, out var other))
                    {
                        Debug.Log($"Self-Test POI Placeholder Factory: FAIL — {type} duplicates {other}");
                        ok = false;
                    }
                    else
                    {
                        seenHashes[h] = type;
                    }
                }
            }
            if (ok) Debug.Log("Self-Test POI Placeholder Factory: PASS");
        }
    }
}
