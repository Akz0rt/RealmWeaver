using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using WorldGen.Generation;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Выделение области карты для последующего применения (рельеф, биом). Два ЖЕСТА, и какой
    /// сейчас — решает выбранный в столбике инструмент:
    /// - ЛАССО: зажать ЛКМ и обвести область от руки. Мазок это ГРАНИЦА: контур замыкается сам,
    ///   и выделяется его ВНУТРЕННОСТЬ плюс полоса вдоль самой линии (её ширина — «толщина
    ///   обводки»). Заливка внутренности — то, чем лассо отличается от прежней кисти по радиусу:
    ///   обвёл материк — выделен весь материк, а не только клетки под линией.
    /// - БОКС: зажать ЛКМ и тянуть рамку по двум углам.
    /// Оба жеста: без Shift новый мазок начинает выделение заново, с Shift — добавляет к нему.
    /// Пока ведёшь, рисуется сама линия мазка (у бокса — рамка).
    ///
    /// Правила «что попало в выделение» живут в SelectionGeometry — чистой геометрии без Unity,
    /// которую гоняет офлайновый стенд. Здесь только ввод и показ.
    ///
    /// Выбранные клетки подсвечиваются отдельным полупрозрачным overlay-mesh (не трогает основную
    /// карту) - см. RebuildOverlay. Хит-тест - через TryGetSiteHitPoint (работает и в GPU-режиме).
    ///
    /// ИСПОЛЬЗУЕТ НОВЫЙ INPUT SYSTEM (UnityEngine.InputSystem), не legacy UnityEngine.Input.
    /// Если в проекте Active Input Handling (Project Settings -> Player -> Other Settings)
    /// стоит "Input Manager (Old)" вместо "Input System Package (New)" или "Both" - этот
    /// скрипт не будет работать, нужно переключить на New или Both.
    /// </summary>
    /// <summary>Чем набирают выделение. Жест задаётся выбранным инструментом столбика — отдельного
    /// переключателя «Лассо / Бокс» нет, иначе два контрола владели бы одним выбором.</summary>
    public enum SelectionGesture { Lasso, Box }

    public class CellSelectionController : MonoBehaviour
    {
        [Header("Источники")]
        public WorldMapRenderer mapRenderer;
        [Tooltip("Камера, с которой кастуется луч выбора. Если не назначено - используется Camera.main.")]
        public Camera raycastCamera;
        [Tooltip("If assigned, cell selection is suppressed when POI interaction controller has claimed the input.")]
        public PoiInteractionController poiController;
        [Tooltip("Ширина полосы вдоль линии лассо (мировые единицы). Внутренность контура берётся в любом случае — полоса нужна для клеток, чьи центры остались снаружи линии.")]
        public float lassoThickness = 6f;
        [Tooltip("Высота линии мазка над картой (Y).")]
        public float cursorHeight = 2f;
        public float cursorLineWidth = 1.6f;

        public float LassoThickness { get => lassoThickness; set => lassoThickness = Mathf.Max(1f, value); }

        /// <summary>Чем сейчас выделяют. Ставит панель настроек по выбранному в столбике
        /// инструменту: жест принадлежит инструменту, а не отдельному переключателю.</summary>
        public SelectionGesture Gesture { get; set; } = SelectionGesture.Lasso;

        [Header("Внешний вид подсветки")]
        public Color selectionColor = new Color(1f, 1f, 0.2f, 0.45f);
        [Tooltip("Высота overlay-меша над поверхностью карты (Y), чтобы избежать z-fighting.")]
        public float overlayYOffset = 0.3f;

        readonly HashSet<VoronoiCell> selectedCells = new HashSet<VoronoiCell>();

        MeshFilter overlayMeshFilter;
        MeshRenderer overlayMeshRenderer;
        LineRenderer cursorRing;

        /// <summary>Срабатывает при любом изменении набора выбранных клеток - UI-панель override должна подписаться на это, чтобы знать текущий выбор.</summary>
        public event System.Action<IReadOnlyCollection<VoronoiCell>> OnSelectionChanged;

        bool isDragging;
        bool strokeAddsToSelection;                       // вёлся ли мазок с Shift
        readonly List<Vector2> stroke = new List<Vector2>();
        Vector2 boxStart;

        /// <summary>Насколько далеко должна уехать мышь, чтобы мазок запомнил новую точку.
        /// Без порога список растёт на каждый кадр стояния на месте, а форму это не уточняет.</summary>
        const float StrokeMinStep = 3f;

        void Awake()
        {
            if (raycastCamera == null) raycastCamera = Camera.main;
            BuildOverlayObject();
            BuildCursor();
        }

        void Update()
        {
            if (poiController != null && poiController.InputConsumedThisFrame) return;
            if (mapRenderer == null || raycastCamera == null) return;
            if (Mouse.current == null) return; // нет подключённой мыши (например, в тестовой среде) - ничего не делаем

            bool shiftHeld = Keyboard.current != null &&
                              (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);

            if (Mouse.current.leftButton.wasPressedThisFrame)
            {
                // Клик по UI не должен выделять клетки карты "сквозь" интерфейс.
                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
                if (!TryGetSiteUnderCursor(out var start)) return;

                isDragging = true;
                strokeAddsToSelection = shiftHeld;
                stroke.Clear();
                stroke.Add(start);
                boxStart = start;
                DrawStrokePreview();
            }
            else if (Mouse.current.leftButton.isPressed && isDragging)
            {
                // Пока курсор над интерфейсом — точки НЕ копим, но и жест не бросаем. Докер занял
                // правые 240 px, полоса опций — верхние 34: провести мазок, не задев их, на узкой
                // вкладке почти нельзя. Копи мы точки поверх панели — контур загнулся бы по пути
                // мыши через панель, и выделилась бы не та площадь, которую ДМ видел линией.
                bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
                if (!overUI && TryGetSiteUnderCursor(out var point))
                {
                    // Рамке путь не нужен — только текущий второй угол; лассо копит путь, но с
                    // порогом: без него список растёт каждый кадр стояния на месте, а форму
                    // это не уточняет.
                    if (Gesture == SelectionGesture.Box)
                        stroke[0] = point;
                    else if (Vector2.Distance(stroke[stroke.Count - 1], point) >= StrokeMinStep)
                        stroke.Add(point);
                    DrawStrokePreview();
                }
            }
            else if (Mouse.current.leftButton.wasReleasedThisFrame && isDragging)
            {
                isDragging = false;
                CommitStroke();
                HideCursor();
            }

            // Линия мазка живёт только пока ведут; в покое ничего не показываем — прежнее
            // кольцо-курсор показывало радиус кисти, а у лассо и рамки радиуса нет.
            if (!isDragging) HideCursor();
        }

        bool TryGetSiteUnderCursor(out Vector2 site)
        {
            site = default;
            Vector2 mousePos = Mouse.current.position.ReadValue();
            Ray ray = raycastCamera.ScreenPointToRay(mousePos);
            return mapRenderer.TryGetSiteHitPoint(ray, out site);
        }

        /// <summary>Мазок завершён — посчитать, что в него попало, и обновить набор.</summary>
        void CommitStroke()
        {
            if (mapRenderer == null || mapRenderer.Cells == null || stroke.Count == 0) return;

            var cells = mapRenderer.Cells;
            var sites = new List<SelectionGeometry.Pt>(cells.Count);
            for (int i = 0; i < cells.Count; i++)
                sites.Add(new SelectionGeometry.Pt(cells[i].Site.X, cells[i].Site.Y));

            List<int> hit;
            if (Gesture == SelectionGesture.Box)
            {
                var end = stroke[stroke.Count - 1];
                hit = SelectionGeometry.Box(sites,
                    new SelectionGeometry.Pt(boxStart.x, boxStart.y),
                    new SelectionGeometry.Pt(end.x, end.y));
            }
            else
            {
                var path = new List<SelectionGeometry.Pt>(stroke.Count);
                foreach (var p in stroke) path.Add(new SelectionGeometry.Pt(p.x, p.y));
                hit = SelectionGeometry.Lasso(sites, path, lassoThickness);
            }

            // Набор заменяем ИМЕННО ЗДЕСЬ, а не при нажатии: до отпускания ДМ ещё видит прежнее
            // выделение и может передумать, а очистка на нажатии стирала бы его сразу, даже
            // если мазок кончится ничем.
            if (!strokeAddsToSelection) selectedCells.Clear();
            foreach (int index in hit) selectedCells.Add(cells[index]);
            stroke.Clear();
            NotifyChanged();
        }

        /// <summary>Живая линия мазка: у лассо — сам путь, у бокса — рамка по двум углам.</summary>
        void DrawStrokePreview()
        {
            if (cursorRing == null || stroke.Count == 0) return;
            cursorRing.widthMultiplier = cursorLineWidth;

            if (Gesture == SelectionGesture.Box)
            {
                var end = stroke[stroke.Count - 1];
                cursorRing.loop = true;
                cursorRing.positionCount = 4;
                cursorRing.SetPosition(0, new Vector3(boxStart.x, cursorHeight, boxStart.y));
                cursorRing.SetPosition(1, new Vector3(end.x, cursorHeight, boxStart.y));
                cursorRing.SetPosition(2, new Vector3(end.x, cursorHeight, end.y));
                cursorRing.SetPosition(3, new Vector3(boxStart.x, cursorHeight, end.y));
            }
            else
            {
                // loop = true не случайно: контур замыкается сам, и ДМ должен видеть ту фигуру,
                // которая выделится, а не разомкнутую линию, которая обманет его на треть площади.
                cursorRing.loop = true;
                cursorRing.positionCount = stroke.Count;
                for (int i = 0; i < stroke.Count; i++)
                    cursorRing.SetPosition(i, new Vector3(stroke[i].x, cursorHeight, stroke[i].y));
            }
            cursorRing.enabled = true;
        }

        // ── Линия мазка ──────────────────────────────────────────────────────────
        void BuildCursor()
        {
            var go = new GameObject("SelectionStroke");
            go.transform.SetParent(mapRenderer != null ? mapRenderer.transform : transform, false);
            cursorRing = go.AddComponent<LineRenderer>();
            cursorRing.useWorldSpace = false;
            cursorRing.loop = true;
            cursorRing.widthMultiplier = cursorLineWidth;
            cursorRing.numCornerVertices = 0;
            cursorRing.numCapVertices = 0;
            cursorRing.material = new Material(Shader.Find("Sprites/Default"));
            cursorRing.textureMode = LineTextureMode.Stretch;
            cursorRing.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            cursorRing.receiveShadows = false;
            var c = new Color(selectionColor.r, selectionColor.g, selectionColor.b, 1f);
            cursorRing.startColor = c;
            cursorRing.endColor = c;
            cursorRing.enabled = false;
        }

        void HideCursor()
        {
            if (cursorRing != null) cursorRing.enabled = false;
        }

        void OnDisable()
        {
            HideCursor();
            // Жест не переживает уход инструмента. Иначе мазок, начатый лассо, доводился бы
            // рамкой: isDragging остался бы поднятым, и первый же кадр после возврата
            // досчитал бы чужой мазок.
            isDragging = false;
            stroke.Clear();
        }

        void OnDestroy()
        {
            if (overlayMeshFilter != null && overlayMeshFilter.mesh != null) Destroy(overlayMeshFilter.mesh);
            if (overlayMeshRenderer != null && overlayMeshRenderer.material != null) Destroy(overlayMeshRenderer.material);
            if (cursorRing != null && cursorRing.material != null) Destroy(cursorRing.material);
        }

        /// <summary>Полностью очищает текущий выбор (не трогает climate override - только визуальное выделение).</summary>
        public void ClearSelection()
        {
            if (selectedCells.Count == 0) return;
            selectedCells.Clear();
            NotifyChanged();
        }

        public IReadOnlyCollection<VoronoiCell> GetSelectedCells() => selectedCells;

        void NotifyChanged()
        {
            RebuildOverlay();
            OnSelectionChanged?.Invoke(selectedCells);
        }

        void BuildOverlayObject()
        {
            var overlayGO = new GameObject("SelectionOverlay");

            // ВАЖНО: overlay должен быть child именно mapRenderer.transform (карты), а не transform
            // этого контроллера (CellSelectionController может быть отдельным GameObject где угодно
            // в сцене). ToWorldPos ниже уже вычисляет абсолютные мировые координаты - если overlay
            // оказывается child другого объекта с ненулевым transform, координаты применяются дважды,
            // и подсветка визуально оказывается смещена от реальной карты.
            Transform parentTransform = mapRenderer != null ? mapRenderer.transform : transform;
            overlayGO.transform.SetParent(parentTransform, false);

            overlayMeshFilter = overlayGO.AddComponent<MeshFilter>();
            overlayMeshRenderer = overlayGO.AddComponent<MeshRenderer>();

            // Прозрачный unlit-материал через встроенный шейдер - поддерживает alpha blending без необходимости
            // подключать собственный .shader файл специально для overlay.
            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.color = selectionColor;
            overlayMeshRenderer.material = mat;
        }

        /// <summary>Перестраивает overlay-mesh под текущий набор выбранных клеток - та же fan-триангуляция, что и в WorldMapRenderer.BuildMesh, но с единым полупрозрачным цветом.</summary>
        void RebuildOverlay()
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();

            foreach (var cell in selectedCells)
            {
                if (cell.Polygon.Count < 3) continue;

                int baseIndex = vertices.Count;
                vertices.Add(ToWorldPos(cell.Site));

                foreach (var p in cell.Polygon)
                    vertices.Add(ToWorldPos(p));
                vertices.Add(ToWorldPos(cell.Polygon[0])); // дублированная замыкающая вершина, как в основном рендере

                int vertCountInFan = cell.Polygon.Count + 2;
                var fanTris = PolygonTriangulator.TriangulateFan(vertCountInFan);

                for (int i = 0; i < fanTris.Length; i += 3)
                {
                    triangles.Add(baseIndex + fanTris[i]);
                    triangles.Add(baseIndex + fanTris[i + 2]);
                    triangles.Add(baseIndex + fanTris[i + 1]);
                }
            }

            var mesh = new Mesh();
            if (vertices.Count > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            // Уничтожаем предыдущий overlay-mesh перед заменой - иначе течём нативными Mesh
            // (RebuildOverlay вызывается на каждый кадр протяжки выделения).
            if (overlayMeshFilter.mesh != null) Destroy(overlayMeshFilter.mesh);
            overlayMeshFilter.mesh = mesh;
        }

        /// <summary>
        /// Возвращает координаты вершины ЛОКАЛЬНО относительно mapRenderer.transform (не абсолютные
        /// мировые) - overlay-объект является child именно mapRenderer.transform (см. BuildOverlayObject),
        /// поэтому Unity сама применит родительский Transform при рендере. Если бы здесь возвращались
        /// уже-мировые координаты (как было раньше), родительский transform применился бы ВТОРОЙ раз,
        /// визуально смещая подсветку от реальной карты.
        /// </summary>
        Vector3 ToWorldPos(System.Numerics.Vector2 p)
        {
            return new Vector3(p.X, overlayYOffset, p.Y);
        }
    }
}
