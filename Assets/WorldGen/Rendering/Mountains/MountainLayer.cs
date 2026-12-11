using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGen.Generation.Mountains;
using WorldGen.Rendering.MapRaster;
using Vec2 = System.Numerics.Vector2;

namespace WorldGen.Rendering.Mountains
{
    /// <summary>
    /// Слой гор: показывает то, что выросло из рельефа.
    ///
    /// Устройство простое: слой не хранит НИЧЕГО. Источник гор — рельеф (решение ДМ 2026-08-14):
    /// горами считаются клетки карты, у которых высота дотянула до MountainElevation, а рисунок —
    /// их декорация. Отсюда даром достаются слияние и разрезание массивов (это соседство клеток),
    /// подрезка по воде, отмена (обычная отмена правки клеток) и открытие проекта (клетки и так в
    /// файле).
    ///
    /// Манера рисования — тушь (§13): объём держит линия, тело красится цветом карты под ним.
    ///
    /// ПОЧЕМУ ЧИСЛА ТУШИ НЕ ТЕ, ЧТО ДМ ВЫБРАЛ В БРАУЗЕРЕ. Там линия рисовалась по каждому из
    /// восемнадцати колец и темнела от нахлёста сама: «чернота 0,61» на экране давала куда более
    /// чёрную линию, чем 0,61 непрозрачности. Здесь линия кладётся ОДИН раз — нахлёста нет, и то же
    /// число дало бы вдвое светлее. Числа подобраны по замеру доли тёмных точек на том самом снимке,
    /// который ДМ прислал: у него 4.9 % пикселей темнее 110, и столько же выходит при жирности
    /// 0,55·R и черноте 0,95. Совпадение проверено и картинкой, и числом.
    ///
    /// Горы v2 (docs/mountains-v2-spec.txt): одна маска на весь мир, расстановка по полю
    /// расстояний, каждая гора — прямоугольник из атласа (MountainWorld → MountainQuads). Под кистью
    /// считается только окрестность мазка, в фоне и без мусора; когда рука замерла — полный пересчёт.
    /// Меш поделён на тайлы 64×64, и в видеокарту уходят только тайлы с изменившимися горами.
    /// </summary>
    public class MountainLayer : MonoBehaviour
    {
        [Header("Источник")]
        [Tooltip("Если не назначено — ищется на этом же объекте.")]
        public WorldMapRenderer mapRenderer;

        [Header("Слой")]
        [Tooltip("Показывать ли слой.")]
        public bool visible = true;
        [Tooltip("Горы только по суше (решение ДМ). Снять — можно рисовать и по воде.")]
        public bool onlyOnLand = true;

        // ЧИСЕЛ ВИДА ЗДЕСЬ БОЛЬШЕ НЕТ — ни полей, ни ползунков (решение ДМ 15 августа 2026).
        //
        // Размер горы, высота, острота, зубчатость, сглаживание контура, жирность линии, чернота,
        // крошка, свет — всё это постоянные: геометрические в MountainSettings, числа туши в
        // MountainInk. Причина не в чистоте, а в двух подряд заходах ДМ со снимками: вид на карте
        // расходился с выбранным в превью, и оба раза виновата была не формула, а ЧИСЛО, лежавшее в
        // сцене. Поле, которое видно, рано или поздно оказывается сдвинутым; поле, которого нет,
        // сдвинуть нечем.
        //
        // Мёртвые ключи прежних полей (mountainRadius, penWidth, sharp, crestWidth, inkColor и
        // прочие) Unity при загрузке сцены просто пропустит — но из SampleScene.unity они вычищены,
        // чтобы никто не принял их за действующие.

        const string ContainerName = "СлойГор";

        /// <summary>Высота, с которой клетка считается ГОРОЙ. То же число, по которому
        /// LandformClassifier отделяет Mountains от Hills, — специально одно, чтобы «группа рельефа»
        /// и «что нарисовано» не разъехались.</summary>
        public const float MountainElevation = 0.5f;

        const string AtlasShader = "WorldGen/MountainAtlas";
        const string AtlasResource = "Mountains/mountain-atlas";

        Material atlasMaterial;
        Texture2D atlasTexture;

        Transform container;

        Task<Batch> pending;
        bool queued;                 // правка пришла, пока считали: пересчитать сразу после
        float rebuildAt = -1f;

        /// <summary>Итог одного пересчёта. Сам ответ лежит в движке (MountainWorld.DirtyTiles);
        /// Reset — растр построен заново (новая карта), тайлы надо завести с нуля.</summary>
        sealed class Batch
        {
            public bool Reset;
        }

        public void SetVisible(bool value)
        {
            visible = value;
            if (container != null) container.gameObject.SetActive(value);
        }

        /// <summary>
        /// Пересчёт слоя. В игре уходит в фон, в редакторе считается на месте (там некому забрать
        /// результат).
        ///
        /// ОТБРАСЫВАНИЯ ОТВЕТОВ ПО НОМЕРУ ПОКОЛЕНИЯ ЗДЕСЬ БОЛЬШЕ НЕТ, и это не уборка ради уборки.
        /// Номер завели, когда правка запускала свою задачу и ответы могли прийти не по порядку. С
        /// тех пор счёт стал один за раз (см. ниже), не по порядку прийти нечему — а номер остался и
        /// начал вредить: ЛЮБАЯ правка, пришедшая пока считали, делала ответ «чужим», и он
        /// выбрасывался. Пока ДМ ведёт кисть, правки идут непрерывно, значит выбрасывалось ВСЁ, и
        /// рисунок появлялся только когда рука замирала. Ровно это и мешало показу под кистью.
        /// </summary>
        public void Rebuild()
        {
            EnsureContainer();
            // Отложенный пересчёт (RebuildSoon) больше не нужен — считаем прямо сейчас. Иначе после
            // мазка приходил бы ещё один счёт того же самого, уже посчитанного.
            rebuildAt = -1f;

            // Один пересчёт за раз. Без этого каждая правка запускала свою фоновую задачу, старые
            // продолжали считать уже никому не нужный ответ, и на большом массиве (замер: полторы
            // секунды на четыреста шестьдесят гор) их набиралось столько, что они занимали все ядра
            // — приложение начинало заикаться именно тогда, когда ДМ ведёт кисть. Теперь опоздавшая
            // правка просто помечает «надо ещё раз», и следующий счёт стартует по завершении
            // текущего, уже по свежему снимку.
            if (Application.isPlaying && pending != null) { queued = true; return; }
            queued = false;
            StartCompute();
        }

        void StartCompute() => StartComputeV2();

        /// <summary>Просит пересчёт «попозже». Нужен ползункам: ДМ ведёт ползунок, значение меняется
        /// на каждый пиксель, а полный пересчёт стоит десятки миллисекунд — считать столько раз
        /// незачем. Каждый новый вызов отодвигает срок, поэтому считается один раз, когда ползунок
        /// замер.</summary>
        public void RebuildSoon(float delay = 0.2f)
        {
            // Вне игры Update не тикает — отложенный пересчёт там просто не наступил бы никогда.
            if (!Application.isPlaying) { Rebuild(); return; }
            rebuildAt = Time.realtimeSinceStartup + Mathf.Max(0f, delay);
        }

        void Update()
        {
            if (rebuildAt > 0f && Time.realtimeSinceStartup >= rebuildAt)
            {
                rebuildAt = -1f;
                Rebuild();
            }

            if (fullAt > 0f && pending == null && !queued && Time.realtimeSinceStartup >= fullAt)
            {
                fullAt = -1f;
                StartComputeV2(forceFull: true);
            }

            if (pending == null || !pending.IsCompleted) return;

            var finished = pending;
            pending = null;

            if (finished.IsFaulted)
            {
                // Без этого исключение в чистом слое выглядит как «слой ничего не рисует» — молча и
                // навсегда.
                Debug.LogError($"[Горы] Счёт слоя сорвался: {finished.Exception?.GetBaseException()}");
                return;
            }
            // Ответ берём ВСЕГДА, даже если правки уже успели уйти вперёд. Он посчитан по снимку,
            // сделанному честно, и отстать может самое большее на одну правку — а следом за ним тут
            // же стартует счёт по свежему снимку (queued ниже). Показ, отставший на мазок-другой,
            // глазу незаметен; показ, которого нет вовсе, — это и была болезнь.
            if (!finished.IsCanceled) Apply(finished.Result);

            // Правки, пришедшие пока считали, ждали своей очереди — теперь их черёд.
            if (queued) { queued = false; StartCompute(); }
        }

        void Apply(Batch batch)
        {
            if (batch != null) ApplyV2(batch);
        }

        /// <summary>Перекрасить, НЕ пересчитывая геометрию: краски у гор v2 живут в материале.</summary>
        public void Repaint() => PaintAtlasMaterial();

        /// <summary>Палитра, которой покрашен нынешний рисунок. Чтобы перекрашивать РОВНО при её
        /// смене, а не на каждой перепечке карты.</summary>
        MapPaletteTheme? paintedWith;

        /// <summary>
        /// Перекрасить, если ДМ сменил палитру карты, — иначе не делать ничего.
        ///
        /// Нужно потому, что тело гор залито тонами ПАЛИТРЫ (MtnL/MtnS), а палитра применяется
        /// перепечкой карты, до которой слою гор дела нет: высота клеток от неё не меняется,
        /// пересчёта никто не просит, и горы остались бы в тонах прежней палитры до первой правки
        /// рельефа. Тушь этой болезнью не болела — у неё своя чернота.
        /// </summary>
        public void RepaintIfPaletteChanged()
        {
            var theme = Theme();
            if (paintedWith.HasValue && paintedWith.Value == theme) return;
            paintedWith = theme;
            Repaint();
        }

        /// <summary>Сколько всего вышло в последнем рисунке — чтобы можно было сказать вслух, во что
        /// он обошёлся.</summary>
        public string LastCost() => world == null ? "горы: ещё не считались"
            : $"гор {world.MountainCount}, тайлов {world.TileCount}, последний пересчёт {(world.LastWasLocal ? "под кистью" : "полный")}";

        /// <summary>Номер снимка суши: растёт с каждой правкой воды (WorldMapRenderer.LandChanged).
        /// Сменился — движок перечитывает сушу целиком.</summary>
        int landStamp;
        public void LandSnapshotChanged() => landStamp++;

        // ── горы v2: весь мир сразу, пересчёт под кистью (MountainWorld) ───────────────────────

        // Движок трогает только фоновый счёт, а между счётами — Apply на главном потоке: счёт всегда
        // один за раз (pending), поэтому делить его не с кем.
        MountainWorld world;
        object worldCells;          // список клеток, по которому построен растр: другой — новая карта
        int worldCellCount;
        object worldFirstPolygon, worldLastPolygon;
        float worldMapHeight;
        int worldLandStamp = -1;
        bool worldOnlyOnLand;
        bool[] inputSnapshot;       // флаги «клетка — гора»: пишет главный поток, копирует фон
        bool[] waterSnapshot;       // флаги «клетка — вода»: по ним движок замечает отвоёванную сушу
        MeshFilter[] tileFilters;
        readonly Batch worldBatch = new Batch();
        float fullAt = -1f;         // когда рука замерла — полный пересчёт и тихая замена

        /// <summary>Сколько ждать после последнего мазка до полного пересчёта.</summary>
        const float SettleDelay = 0.4f;

        /// <summary>Кисть отпущена (WorldMapRenderer.EndBrushStroke): берег допечён сглаженным —
        /// полный пересчёт гор сразу, с перечитанной сушей, вместо ожидания паузы.</summary>
        public void StrokeEnded()
        {
            if (!Application.isPlaying) { Rebuild(); return; }
            fullAt = Time.realtimeSinceStartup;
        }

        void StartComputeV2(bool forceFull = false)
        {
            var renderer = Renderer();
            var cells = renderer != null ? renderer.Cells : null;
            if (cells == null || cells.Count == 0) return;

            // Новая карта — новый растр клеток. Многоугольники собираются только тут: при мазке
            // главный поток отдаёт одни флаги (раньше — многоугольники всех горных клеток).
            // Список клеток рендер может и переиспользовать (очистил и заполнил заново) — поэтому
            // сверяются ещё и сами многоугольники по краям списка.
            bool reset = !ReferenceEquals(cells, worldCells) || cells.Count != worldCellCount
                         || !ReferenceEquals(cells[0].Polygon, worldFirstPolygon)
                         || !ReferenceEquals(cells[cells.Count - 1].Polygon, worldLastPolygon)
                         || renderer.mapHeight != worldMapHeight || world == null;
            List<IReadOnlyList<Vec2>> polygons = null;
            if (reset)
            {
                polygons = new List<IReadOnlyList<Vec2>>(cells.Count);
                for (int i = 0; i < cells.Count; i++) polygons.Add(cells[i].Polygon);
                worldCells = cells; worldCellCount = cells.Count; worldMapHeight = renderer.mapHeight;
                worldFirstPolygon = cells[0].Polygon; worldLastPolygon = cells[cells.Count - 1].Polygon;
                world = world ?? new MountainWorld(PlacementParams.Default);
                inputSnapshot = new bool[cells.Count];
                waterSnapshot = new bool[cells.Count];
            }

            bool landChanged = reset || landStamp != worldLandStamp || onlyOnLand != worldOnlyOnLand;
            worldLandStamp = landStamp;
            worldOnlyOnLand = onlyOnLand;
            // Проверка суши — на КАЖДЫЙ пересчёт, а не только по сигналу «суша поменялась»: такого
            // сигнала приложение не шлёт, а кисть гор сама засыпает море сушей. Со снимком,
            // взятым раз навсегда, горы на новой суше срезались как «в воде» (ошибка ДМ
            // 2026-12-11: «рисую горы в океане — выходит голая суша»). Движок перечитывает сушу
            // только вокруг клеток, у которых сменилась вода.
            var isLand = onlyOnLand ? renderer.BuildLandProbe() : null;

            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                waterSnapshot[i] = cell.EffectiveIsOcean || cell.EffectiveIsLake;
                inputSnapshot[i] = !cell.EffectiveIsOcean && !cell.EffectiveIsLake
                                   && cell.EffectiveElevation >= MountainElevation
                                   && cell.Polygon != null && cell.Polygon.Count >= 3;
            }

            float mapHeight = worldMapHeight;
            bool full = forceFull || landChanged || !Application.isPlaying;
            worldBatch.Reset = reset;
            if (!Application.isPlaying)
            {
                pending = null;
                Apply(ComputeWorld(reset, polygons, mapHeight, landChanged, isLand, full));
                return;
            }
            pending = Task.Run(() => ComputeWorld(reset, polygons, mapHeight, landChanged, isLand, full));
        }

        /// <summary>Фон: без обращений к движку Unity и (кроме новой карты) без выделения памяти.</summary>
        Batch ComputeWorld(bool reset, List<IReadOnlyList<Vec2>> polygons, float mapHeight,
                           bool landChanged, System.Func<Vec2, bool> isLand, bool full)
        {
            if (reset) world.Reset(polygons, mapHeight);
            if (landChanged) world.SetLand(isLand);
            System.Array.Copy(inputSnapshot, world.Input, inputSnapshot.Length);
            System.Array.Copy(waterSnapshot, world.WaterInput, waterSnapshot.Length);
            world.Update(full, isLand);
            return worldBatch;
        }

        void ApplyV2(Batch batch)
        {
            EnsureContainer();
            if (container == null || !EnsureAtlasMaterial()) return;

            if (batch.Reset || tileFilters == null || tileFilters.Length != world.TileCount)
            {
                if (tileFilters != null) foreach (var old in tileFilters) KillPiece(old);
                tileFilters = new MeshFilter[world.TileCount];
            }
            foreach (int t in world.DirtyTiles)
            {
                var data = world.Tile(t);
                var filter = tileFilters[t];
                if (filter == null)
                {
                    if (data.Count == 0) continue;
                    filter = tileFilters[t] = Part("Тайл " + t, atlasMaterial);
                }
                UploadQuads(filter.sharedMesh, data);
                filter.gameObject.SetActive(data.Count > 0);
            }
            PaintAtlasMaterial();

            // Под кистью считалось локально — когда рука замрёт, пересчитать целиком (то, что
            // локальный счёт приближает, — T в глубине и каскад отбора у кромки зоны).
            if (world.LastWasLocal && Application.isPlaying) fullAt = Time.realtimeSinceStartup + SettleDelay;
        }

        static readonly VertexAttributeDescriptor[] QuadLayout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 3, 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4, 2),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 3, 3),
        };

        /// <summary>Буферы чистого слоя → меш. System.Numerics.Vector3/4 лежат в памяти так же, как
        /// float3/float4 вершины, поэтому списки уходят в буферы как есть, без перекладывания.</summary>
        static void UploadQuads(Mesh mesh, MountainQuadData d)
        {
            mesh.Clear();
            int n = d.Positions.Count;
            if (n == 0) return;
            mesh.indexFormat = d.NeedsUInt32 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertexBufferParams(n, QuadLayout);
            mesh.SetVertexBufferData(d.Positions, 0, 0, n, 0);
            mesh.SetVertexBufferData(d.Uv0, 0, 0, n, 1);
            mesh.SetVertexBufferData(d.Uv1, 0, 0, n, 2);
            mesh.SetVertexBufferData(d.Uv2, 0, 0, n, 3);
            mesh.SetIndices(d.Indices, MeshTopology.Triangles, 0, false);
            // Рамку задаём сами (как и прежний путь): посчитанная Unity для меша с вершинами в
            // нескольких потоках оказывалась не той, и при приближении массив «выпадал из кадра».
            mesh.bounds = new Bounds(new Vector3((d.BoundsMin.X + d.BoundsMax.X) * 0.5f, (d.BoundsMin.Y + d.BoundsMax.Y) * 0.5f, (d.BoundsMin.Z + d.BoundsMax.Z) * 0.5f),
                                     new Vector3(d.BoundsMax.X - d.BoundsMin.X, d.BoundsMax.Y - d.BoundsMin.Y, d.BoundsMax.Z - d.BoundsMin.Z));
        }

        bool EnsureAtlasMaterial()
        {
            if (atlasMaterial != null) return true;
            var shader = Shader.Find(AtlasShader);
            if (shader == null)
            {
                Debug.LogError($"[Горы] Шейдер '{AtlasShader}' не найден — проверь Project Settings → Graphics → Always Included Shaders.");
                return false;
            }
            if (atlasTexture == null) atlasTexture = Resources.Load<Texture2D>(AtlasResource);
            if (atlasTexture == null)
            {
                Debug.LogError($"[Горы] Атлас 'Resources/{AtlasResource}' не найден — его выпекает Tools/mountain-harness (режим atlas).");
                return false;
            }
            atlasMaterial = new Material(shader) { hideFlags = HideFlags.DontSave, mainTexture = atlasTexture };
            atlasMaterial.SetFloat("_MinInkPx", (float)PlacementParams.MinInkPx);
            return true;
        }

        /// <summary>Палитра у гор v2 — в материале, не в вершинах: смена палитры не пересобирает ни
        /// одного меша. Числа уходят как есть, в sRGB (SetVector не переводит), — смешивает шейдер.</summary>
        void PaintAtlasMaterial()
        {
            if (atlasMaterial == null) return;
            var theme = Theme();
            atlasMaterial.SetVector("_Light", Srgb(MapPalette.GetSlotColor(theme, PaletteSlot.MtnL)));
            atlasMaterial.SetVector("_Dark", Srgb(MapPalette.GetSlotColor(theme, PaletteSlot.MtnS)));
            atlasMaterial.SetVector("_Ink", Srgb(Ink));
            paintedWith = theme;
        }

        /// <summary>Чернота туши. От палитры не зависит: у туши свой цвет на любой карте.</summary>
        static readonly Color32 Ink = new Color32(26, 22, 18, 255);

        static Vector4 Srgb(Color32 c) => new Vector4(c.r / 255f, c.g / 255f, c.b / 255f, 1f);

        static void KillPiece(MeshFilter filter)
        {
            if (filter == null) return;
            if (filter.sharedMesh != null) Kill(filter.sharedMesh);
            Kill(filter.gameObject);
        }

        // ── хозяйство ───────────────────────────────────────────────────────────────────────────

        void EnsureContainer()
        {
            if (container != null) return;

            var renderer = Renderer();
            Transform parent = renderer != null ? renderer.transform : transform;

            // Пересборка кода в редакторе обнуляет поля компонента, но объекты сцены переживает.
            // Не поискав старый слой, мы завели бы второй поверх первого — и «Убрать всё»
            // чистило бы только новый, а старый так и остался бы висеть на карте.
            var stale = parent.Find(ContainerName);
            if (stale != null) KillContainer(stale);

            var go = new GameObject(ContainerName) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            go.SetActive(visible);
            container = go.transform;
            tileFilters = null;   // меши тайлов жили в прежнем слое
        }

        MeshFilter Part(string name, Material partMaterial)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(container, false);
            var filter = go.AddComponent<MeshFilter>();
            var mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
            // Меш переписывается по многу раз в секунду, пока ДМ ведёт кисть, — просим у движка
            // буфер под частую перезапись, иначе он каждый раз заводит новый.
            mesh.MarkDynamic();
            filter.sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = partMaterial;
            return filter;
        }

        /// <summary>Палитра карты — из неё заливка берёт свои два конца шкалы. Пока карты нет,
        /// годится любая: гор без карты всё равно не бывает.</summary>
        MapPaletteTheme Theme()
        {
            var renderer = Renderer();
            return renderer != null ? renderer.paletteTheme : MapPaletteTheme.ColdTwilight;
        }

        WorldMapRenderer Renderer()
        {
            if (mapRenderer == null) mapRenderer = GetComponent<WorldMapRenderer>();
            return mapRenderer;
        }

        void OnValidate()
        {
            if (container != null) container.gameObject.SetActive(visible);
            // Перекраска, а не пересчёт: краски живут в материале и стоят копейки.
            Repaint();
        }

        void OnDestroy()
        {
            if (container != null) KillContainer(container);
            if (atlasMaterial != null) Kill(atlasMaterial);
        }

        /// <summary>Сносит слой вместе с мешами: уничтожение объекта их НЕ забирает, а слой
        /// пересобирается за каждую правку рельефа — иначе в памяти оседают мёртвые меши.</summary>
        static void KillContainer(Transform target)
        {
            foreach (var filter in target.GetComponentsInChildren<MeshFilter>())
                if (filter.sharedMesh != null) Kill(filter.sharedMesh);
            Kill(target.gameObject);
        }

        static void Kill(Object target)
        {
            if (Application.isPlaying) Destroy(target); else DestroyImmediate(target);
        }
    }
}
