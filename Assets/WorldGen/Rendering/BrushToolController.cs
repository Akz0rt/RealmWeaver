using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using WorldGen.Generation;
using WorldGen.Rendering.Theme;

namespace WorldGen.Rendering
{
    /// <summary>Чем красим. Кистей ровно две: земля с водой (Relief) и климат (Biome).
    ///
    /// ВНИМАНИЕ: значение лежит в сцене ЧИСЛОМ (activeTool — сериализуемое поле). Убрать элемент
    /// из середины — значит сдвинуть номера всех, кто правее. См. такую же оговорку у
    /// MapDisplayMode.</summary>
    public enum BrushTool { Relief, Biome }

    /// <summary>
    /// Что именно рисует кисть рельефа. Решение ДМ 22 августа 2026: земля, вода и реки — НЕ разные
    /// кисти, а варианты ОДНОЙ, и они вытесняют друг друга. Ведёшь горой по морю — море становится
    /// сушей; ведёшь водоёмом по суше — она уходит под воду.
    ///
    /// Промежуточных высот пользователь не задаёт вообще: уровней ровно столько, сколько здесь.
    /// Подножия, склоны и всё, что между, приложение считает само.
    /// </summary>
    public enum ReliefLevel
    {
        Mountain,   // суша, поднятая до горной полосы; рисунок гор строит слой гор по высоте
        Plain,      // суша ниже горной полосы. ЭТО И ЕСТЬ ЛАСТИК: гасит горы, воду и реки
        Water,      // озеро или море — смотря по соседям (см. WorldMapRenderer.BrushSetWater)
        River,      // ЛИНИЯ ПОВЕРХ рельефа: уровень клетки не меняет, поэтому течёт и по горе
        Abyss       // ещё не сделана; в панели стоит, но не нажимается
    }

    /// <summary>
    /// Radius-кисть: пока зажата ЛКМ, применяет изменение ко ВСЕМ клеткам в круге заданного
    /// радиуса вокруг точки под курсором. Что применяется — см. ReliefLevel и BrushTool.
    ///
    /// Ползунка «Сила» здесь больше нет, и это решение ДМ, а не упущение: силу и так задаёт то,
    /// сколько держать кисть на месте (см. repeatInterval ниже), и второй регулятор того же самого
    /// был лишним выбором на каждый мазок. Формы отпечатка тоже нет — карта из клеток Вороного,
    /// и квадратный отпечаток от круглого на ней почти не отличался.
    /// При заходе на новую точку изменение применяется сразу (мгновенный отклик при движении);
    /// пока курсор стоит на месте — доливается каждые repeatInterval секунд (не зависит от FPS).
    /// Один проход (нажатие→отпускание ЛКМ) — одна Undo-операция, откатывающая все затронутые
    /// клетки разом (Ctrl+Z). "Отменить всё" (кнопка панели) откатывает все мазки сессии сразу.
    ///
    /// Работает НЕЗАВИСИМО от CellSelectionController — включай только один режим одновременно
    /// (см. brushModeActive), чтобы не было конфликта интерпретации кликов мыши.
    /// </summary>
    public class BrushToolController : MonoBehaviour
    {
        [Header("Источники")]
        public WorldMapRenderer mapRenderer;
        [Tooltip("Камера, с которой кастуется луч кисти. Если не назначено — используется Camera.main.")]
        public Camera raycastCamera;
        [Tooltip("If assigned, brush painting is suppressed when POI interaction controller has claimed the input (e.g. dragging a POI marker).")]
        public PoiInteractionController poiController;

        [Header("Настройки инструмента")]
        public BrushTool activeTool = BrushTool.Relief;
        [Tooltip("Что рисует кисть рельефа. Нейтрального состояния нет — вариант выбран всегда.")]
        public ReliefLevel reliefLevel = ReliefLevel.Mountain;
        [Tooltip("Радиус кисти в мировых единицах карты (то же пространство, что VoronoiCell.Site).")]
        public float brushRadius = 42f;
        [Tooltip("Выбранная клетка матрицы (темп-уровень, влажн-уровень) для режима 'Биом'. null — красить нечем.")]
        public (int t, int m)? selectedClimateCell = null;
        [Tooltip("Ширина русла для режима 'Реки' в мировых единицах. Это НЕ радиус захвата: река всегда идёт по клетке под курсором, какой бы широкой ни была.")]
        public float riverWidth = 6f;
        [Tooltip("Интервал в секундах между повторными применениями, пока ЛКМ зажата на месте. Не зависит от FPS.")]
        public float repeatInterval = 0.05f;

        [Header("Включение режима")]
        [Tooltip("Если выключено — компонент не реагирует на ввод. Включается при переключении в режим кисти.")]
        public bool brushModeActive = false;

        [Header("Превью области кисти")]
        [Tooltip("Толщина контура-превью в мировых единицах карты.")]
        public float cursorLineWidth = 1.6f;
        [Tooltip("Высота контура над поверхностью карты (локальные единицы), чтобы он рисовался поверх меша.")]
        public float cursorHeight = 2f;

        bool isPainting;
        bool riverFlattenedMountains;   // мазок реки прорубил долину в горах → на отпускании пересчитать горы
        Vector2 lastPaintSite;   // точка последнего применения в Site-координатах — для мгновенного отклика при движении
        bool hasLastPaintSite;
        float repeatTimer;
        readonly HashSet<int> waterStrokeCells = new HashSet<int>();        // cells a Water stamp touched (unify their lakes on release)

        LineRenderer cursorRing;
        const int CircleSegments = 48;

        void Update()
        {
            if (mapRenderer == null) { HideCursor(); return; }
            if (cursorRing == null) BuildCursor();

            if (!brushModeActive) { HideCursor(); return; }
            if (poiController != null && poiController.InputConsumedThisFrame) { HideCursor(); return; }
            if (raycastCamera == null) raycastCamera = Camera.main;
            if (raycastCamera == null) { HideCursor(); return; }
            if (Mouse.current == null) { HideCursor(); return; }

            // Курсор над UI (панель кисти, тулбар, меню, любой raycast-target) — не рисуем по карте
            // "сквозь" интерфейс и не показываем контур области под панелью.
            bool pointerOverUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            HandleUndo();
            HandlePainting(pointerOverUI);

            if (pointerOverUI && !isPainting) HideCursor();
            else UpdateCursor();
        }

        void HandleUndo()
        {
            if (Keyboard.current == null) return;

            bool ctrlHeld = Keyboard.current.leftCtrlKey.isPressed || Keyboard.current.rightCtrlKey.isPressed;
            if (ctrlHeld && Keyboard.current.zKey.wasPressedThisFrame)
            {
                bool didUndo = mapRenderer.UndoLastBrushStroke();
                if (didUndo)
                    Debug.Log($"BrushToolController: отменён последний мазок. Осталось в истории: {mapRenderer.BrushUndoStackCount}.");
            }
        }

        void HandlePainting(bool pointerOverUI)
        {
            if (Mouse.current.leftButton.wasPressedThisFrame)
            {
                if (pointerOverUI) return; // клик по UI не должен начинать мазок по карте
                isPainting = true;
                hasLastPaintSite = false;
                mapRenderer.BeginBrushStroke();
                waterStrokeCells.Clear();
                riverFlattenedMountains = false;
                // Река рисуется одним мазком-цепочкой, поэтому мазок надо открыть ДО первой точки.
                if (IsDrawingRiver) mapRenderer.BeginRiverStroke(riverWidth);
                PaintAtCursor();
            }
            else if (Mouse.current.leftButton.isPressed && isPainting)
            {
                PaintAtCursor();
            }
            else if (Mouse.current.leftButton.wasReleasedThisFrame && isPainting)
            {
                isPainting = false;
                // Реку закрываем ПЕРВОЙ: EndRiverStroke кладёт действие отмены в открытый мазок, а
                // EndBrushStroke ниже этот мазок уже отправляет в историю.
                if (IsDrawingRiver) mapRenderer.EndRiverStroke();
                if (waterStrokeCells.Count > 0)
                {
                    // Reconcile water with the map edge: a lake the stroke joined to the sea becomes
                    // ocean; ocean the stroke cut off from the edge becomes a lake (+ radius-1 land
                    // rebuilt as beaches).
                    mapRenderer.ReconcileWaterWithMapEdge();
                    mapRenderer.RebuildBorders();
                }
                waterStrokeCells.Clear();
                mapRenderer.EndBrushStroke();
                // Рисунок гор — производное от рельефа, поэтому пересчитывается у тех кистей, что
                // рельеф меняют.
                //
                // У КИСТИ ГОР этот пересчёт — не первый: она показывает рисунок и по ходу мазка
                // (см. ReliefChangedLive выше). Здесь он всё равно нужен, и по двум разным поводам:
                // последняя правка могла попасть в уже идущий счёт и ждать своей очереди, а снимок
                // суши роняет только ReliefChanged — кисти воды без него горы остались бы стоять в
                // залитом море.
                // Река рельеф трогает только когда прорубила долину в горах (FlattenMountainsUnderRiver).
                if (activeTool == BrushTool.Relief && (reliefLevel != ReliefLevel.River || riverFlattenedMountains))
                    mapRenderer.ReliefChanged();
                riverFlattenedMountains = false;
            }
        }

        void PaintAtCursor()
        {
            Vector2 mousePos = Mouse.current.position.ReadValue();
            Ray ray = raycastCamera.ScreenPointToRay(mousePos);
            if (!mapRenderer.TryGetSiteHitPoint(ray, out Vector2 site)) return;

            // В режиме биома без выбранного биома красить нечем — no-op (не ошибка).
            if (activeTool == BrushTool.Biome && selectedClimateCell == null) return;
            // Бездна ещё не сделана: вариант в панели виден, но не нажимается, и сюда попасть
            // может только через инспектор. Молча ничего не делаем, а не падаем.
            if (activeTool == BrushTool.Relief && reliefLevel == ReliefLevel.Abyss) return;

            // Перешли на заметно новую точку — применяем сразу (мгновенный отклик), сбрасываем таймер.
            const float moveEpsilonSqr = 0.0001f;
            if (!hasLastPaintSite || (site - lastPaintSite).sqrMagnitude > moveEpsilonSqr)
            {
                hasLastPaintSite = true;
                lastPaintSite = site;
                repeatTimer = 0f;
                ApplyStamp(site);
                return;
            }

            // Курсор стоит на месте — доливаем через фиксированные интервалы реального времени.
            float interval = Mathf.Max(repeatInterval, 0.0001f);
            repeatTimer += Time.deltaTime;
            while (repeatTimer >= interval)
            {
                repeatTimer -= interval;
                ApplyStamp(site);
            }
        }

        /// <summary>Рисуем ли мы прямо сейчас русло. Реке радиус кисти не указ: ползунок задаёт
        /// ШИРИНУ русла, а идёт оно ровно по клетке под курсором.</summary>
        bool IsDrawingRiver => activeTool == BrushTool.Relief && reliefLevel == ReliefLevel.River;

        void ApplyStamp(Vector2 site)
        {
            var point = new System.Numerics.Vector2(site.x, site.y);

            if (IsDrawingRiver)
            {
                // Радиус кисти реке не указ — иначе широкой кистью цепляло бы соседние клетки и
                // русло виляло бы вбок само по себе.
                var underRiver = mapRenderer.NearestLookup?.FindNearest(point);
                if (underRiver == null) return;
                FlattenMountainsUnderRiver(underRiver, site);
                mapRenderer.AppendRiverCell(underRiver);
                return;
            }

            var affected = BrushOps.CellsInRadius(
                mapRenderer.Cells, site.x, site.y, brushRadius, square: false);
            // Минимальная кисть = одна клетка: на маленьком радиусе в круг может не попасть ни один
            // Site, и мазок был бы пустым. Тогда красим ровно ту клетку, что под курсором.
            if (affected.Count == 0)
            {
                var under = mapRenderer.NearestLookup?.FindNearest(point);
                if (under == null) return;
                affected = new List<VoronoiCell> { under };
            }

            if (activeTool == BrushTool.Biome)
            {
                var (t, m) = selectedClimateCell.Value;
                foreach (var cell in affected) mapRenderer.BrushSetClimateLevels(cell, t, m);
                mapRenderer.RebakeAffectedCells(affected);
                return;
            }

            ApplyRelief(affected, point);
        }

        /// <summary>
        /// Река через горы сперва прорубает себе долину (просьба ДМ 2026-12-09): горные клетки под
        /// руслом становятся равниной, и уже по ней ложится река. Иначе рисунок гор лёг бы поверх
        /// воды, и река читалась бы как оборванная.
        ///
        /// Берём клетку под курсором (по ней и идёт русло) ПЛЮС клетки в половину ширины русла —
        /// широкая река через одну расчищенную клетку всё равно задевала бы горы краями.
        /// Опускает той же BrushSetMountain(make: false), что и кисть «Равнина», поэтому одно
        /// Ctrl+Z отменяет весь мазок: и реку, и долину (мазок открыт в HandlePainting).
        /// Воду не трогает: BrushSetMountain разворачивает на водяной клетке сам.
        /// </summary>
        void FlattenMountainsUnderRiver(VoronoiCell under, Vector2 site)
        {
            var cells = BrushOps.CellsInRadius(mapRenderer.Cells, site.x, site.y, riverWidth * 0.5f, square: false);
            if (!cells.Contains(under)) cells.Add(under);

            var flattened = new List<VoronoiCell>();
            foreach (var cell in cells)
            {
                if (cell.EffectiveElevation < Mountains.MountainLayer.MountainElevation) continue;
                if (mapRenderer.BrushSetMountain(cell, make: false)) flattened.Add(cell);
            }
            if (flattened.Count == 0) return;

            riverFlattenedMountains = true;
            mapRenderer.RebakeAffectedCells(flattened);
            mapRenderer.ReliefChangedLive();
        }

        /// <summary>
        /// Кисть рельефа. Варианты ВЫТЕСНЯЮТ друг друга (решение ДМ 22 августа 2026), поэтому
        /// каждый сперва приводит клетку к нужной стихии и лишь затем правит высоту:
        /// суша под водоёмом уходит под воду, вода под горой и равниной становится сушей.
        ///
        /// Возвращённое BrushSetMountain «поменялся ли РИСУНОК» копим намеренно: показ под кистью
        /// стоит просить только когда клетка вошла в горную полосу или вышла из неё. Идя по своему
        /// же следу, кисть рисунка не меняет, и считать там нечего.
        /// </summary>
        void ApplyRelief(List<VoronoiCell> affected, System.Numerics.Vector2 point)
        {
            bool drawingChanged = false;

            foreach (var cell in affected)
            {
                bool isWater = cell.EffectiveIsOcean || cell.EffectiveIsLake;

                if (reliefLevel == ReliefLevel.Water)
                {
                    mapRenderer.BrushSetWater(cell, makeLand: false);
                    waterStrokeCells.Add(cell.Id);
                    continue;
                }

                // Горы и равнина — оба по суше. Вода под ними отступает.
                if (isWater)
                {
                    mapRenderer.BrushSetWater(cell, makeLand: true);
                    waterStrokeCells.Add(cell.Id);
                }

                // |= , а не ||= : «или» с коротким замыканием бросило бы красить остальные клетки,
                // как только первая сказала «поменялось».
                if (reliefLevel == ReliefLevel.Mountain)
                    drawingChanged |= mapRenderer.BrushSetMountain(cell, make: true);
                else if (cell.EffectiveElevation >= Mountains.MountainLayer.MountainElevation)
                    drawingChanged |= mapRenderer.BrushSetMountain(cell, make: false);
            }

            // Равнина — ластик и для рек тоже. Стирается река ЦЕЛИКОМ, а не кусок под кистью:
            // так же вёл себя прежний отдельный ластик рек, и резать русло пополам нам нечем —
            // река хранится одной цепочкой точек.
            if (reliefLevel == ReliefLevel.Plain)
            {
                // Ограничение сверху — страховка от вечного цикла, если EraseRiverAt однажды
                // научится возвращать true, ничего не удалив. Восьми рек под одним отпечатком
                // не бывает.
                for (int guard = 0; guard < 8; guard++)
                    if (!mapRenderer.EraseRiverAt(point, brushRadius * 0.5f)) break;
            }

            mapRenderer.RebakeAffectedCells(affected);
            // Показ прямо под кистью: ДМ видит рисунок гор, не отпуская кнопки.
            if (drawingChanged) mapRenderer.ReliefChangedLive();
        }


        IEnumerable<int> NeighborLevels(VoronoiCell cell, bool temp)
        {
            foreach (int nid in cell.NeighborIds)
            {
                var n = mapRenderer.GetCellById(nid);
                if (n != null) yield return BiomeMatrix.Level5(temp ? n.EffectiveTemperature : n.EffectiveMoisture);
            }
        }

        IEnumerable<float> ElevationNeighborValues(VoronoiCell cell)
        {
            foreach (int nid in cell.NeighborIds)
            {
                var n = mapRenderer.GetCellById(nid);
                if (n != null) yield return n.EffectiveElevation;
            }
        }

        // ── Превью области кисти (контур под курсором, как в графредакторах) ──────

        void BuildCursor()
        {
            var go = new GameObject("BrushCursor");
            go.transform.SetParent(mapRenderer.transform, false); // локальные координаты = пространство Site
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
            cursorRing.enabled = false;
        }

        void UpdateCursor()
        {
            Vector2 mousePos = Mouse.current.position.ReadValue();
            Ray ray = raycastCamera.ScreenPointToRay(mousePos);
            if (!mapRenderer.TryGetSiteHitPoint(ray, out Vector2 site))
            {
                HideCursor();
                return;
            }

            Color c = ThemeService.Get(ThemeRole.Accent);
            cursorRing.startColor = c;
            cursorRing.endColor = c;
            cursorRing.widthMultiplier = cursorLineWidth;

            // У реки ползунок задаёт ширину русла, а не радиус захвата — контур показывает именно
            // её (кружок в полреки), иначе курсор обещал бы область, которую река не трогает.
            bool river = IsDrawingRiver;
            float radius = river ? Mathf.Max(riverWidth * 0.5f, 1f) : brushRadius;

            // Контур всегда круглый: квадратного отпечатка у кисти больше нет (решение ДМ
            // 22 августа 2026 — на клетках Вороного он от круглого почти не отличался).
            cursorRing.positionCount = CircleSegments;
            for (int i = 0; i < CircleSegments; i++)
            {
                float a = (i / (float)CircleSegments) * Mathf.PI * 2f;
                cursorRing.SetPosition(i, new Vector3(
                    site.x + Mathf.Cos(a) * radius,
                    cursorHeight,
                    site.y + Mathf.Sin(a) * radius));
            }

            cursorRing.enabled = true;
        }

        void HideCursor()
        {
            if (cursorRing != null) cursorRing.enabled = false;
        }

        void OnDisable() => HideCursor();

        // ── Self-tests (this project's convention: [ContextMenu] + Debug.Log PASS/FAIL) ──────────

        [ContextMenu("Self-Test: Brush Radius Query")]
        public void SelfTestRadiusQuery()
        {
            var cells = new List<VoronoiCell>
            {
                new VoronoiCell(0, new System.Numerics.Vector2(0f, 0f)),  // центр
                new VoronoiCell(1, new System.Numerics.Vector2(3f, 0f)),  // внутри круга и квадрата r=5
                new VoronoiCell(2, new System.Numerics.Vector2(4f, 4f)),  // dist≈5.66 — вне круга r=5, внутри квадрата
                new VoronoiCell(3, new System.Numerics.Vector2(10f, 0f)), // вне обоих
            };

            var circle = BrushOps.CellsInRadius(cells, 0f, 0f, 5f, square: false);
            var square = BrushOps.CellsInRadius(cells, 0f, 0f, 5f, square: true);

            bool circleOk = circle.Count == 2 && circle.Exists(c => c.Id == 0) && circle.Exists(c => c.Id == 1);
            bool squareOk = square.Count == 3 && square.Exists(c => c.Id == 2) && !square.Exists(c => c.Id == 3);

            Debug.Log(circleOk && squareOk
                ? "Self-Test Brush Radius Query: PASS"
                : $"Self-Test Brush Radius Query: FAIL (circle={circle.Count}, square={square.Count})");
        }
    }
}
