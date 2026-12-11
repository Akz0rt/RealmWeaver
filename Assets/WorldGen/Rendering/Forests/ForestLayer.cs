using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using WorldGen.Generation.Forests;
using Vec2 = System.Numerics.Vector2;

namespace WorldGen.Rendering.Forests
{
    /// <summary>
    /// Слой леса (docs/forest-mountains-spec.md): полог рисует шейдер ForestCanopy по текстуре
    /// карты, которую считает ForestWorld. Слой не хранит НИЧЕГО: лес — это биом клетки (решение
    /// ДМ 2026-12-11), поэтому рисуется кистью «Биом», сохраняется и отменяется вместе с ней.
    ///
    /// Как у гор: счёт в фоне и один за раз (правка, пришедшая во время счёта, ставит «ещё раз»);
    /// под кистью считается только рамка вокруг мазка, и в видеокарту уходят только её строки.
    /// На отпускании кисти — полный пересчёт: там карта допекает сглаженный берег, а лес должен
    /// встать по нему, а не по угловатой заплатке мазка.
    ///
    /// Геометрия — по прямоугольнику на тайл 64×64, где лес есть сам или близко (ForestWorld.
    /// TileActive): шейдер дорогой, и считать его по пустой суше незачем.
    /// </summary>
    public class ForestLayer : MonoBehaviour
    {
        const string ContainerName = "СлойЛеса";
        const string ShaderName = "WorldGen/ForestCanopy";
        const string TreeShaderName = "WorldGen/ForestTree";
        const string TreeAtlasResource = "Forests/forest-trees";

        /// <summary>Высота прямоугольников полога над картой: над берегом (0,3), под горами (0,32…0,44).
        /// Глубину полог пишет сам, попиксельно (шаг 4), — эта высота только для растеризации.</summary>
        const float LayerY = 0.31f;

        public bool visible = true;

        WorldMapRenderer mapRenderer;
        Transform container;
        MeshFilter filter;
        Material material;
        Texture2D mapTex;

        ForestWorld world;
        ForestTrees trees;
        volatile bool treesChanged;
        MeshFilter treeFilter;
        Material treeMaterial;
        Texture2D treeAtlas;
        int[] treeOrder = new int[0];
        float[] treeKeys = new float[0];
        readonly List<Vector2> treeUv = new List<Vector2>();
        readonly List<Vector4> treeCut = new List<Vector4>();
        readonly List<Vector3> treeBase = new List<Vector3>();
        Task pending;
        bool queued, wantFull;
        bool[] tilesShown;

        object worldCells;
        int worldCellCount;
        object worldFirstPolygon, worldLastPolygon;
        float worldMapHeight;
        bool reset, landChanged;
        System.Func<Vec2, bool> isLand;

        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<int> tris = new List<int>();

        static readonly Vector4[] Fill = new Vector4[ForestWorld.KindSlots];
        static readonly Vector4[] Shade = new Vector4[ForestWorld.KindSlots];
        static readonly float[] Crown = new float[ForestWorld.KindSlots];

        static readonly ForestParams Params = ForestParams.Default;

        public void Bind(WorldMapRenderer renderer) => mapRenderer = renderer;

        public void SetVisible(bool value)
        {
            visible = value;
            if (container != null) container.gameObject.SetActive(value);
        }

        /// <summary>Клетки поменялись (кисть, отмена, новая карта) — пересчитать.</summary>
        public void Changed()
        {
            if (!Application.isPlaying) { StartCompute(true); return; }
            if (pending != null) { queued = true; return; }
            StartCompute(false);
        }

        /// <summary>Кисть отпущена: берег допечён сглаженным — полный пересчёт с перечитанной сушей.</summary>
        public void StrokeEnded() => RebuildFull();

        /// <summary>Полный пересчёт с перечитанной сушей (≈6 мс в фоне на «стране»): новая карта,
        /// отмена, отпускание кисти — всё, где суша могла смениться без смены воды клеток (река).</summary>
        public void RebuildFull()
        {
            wantFull = true;
            Changed();
        }

        void Update()
        {
            if (pending == null || !pending.IsCompleted) return;
            var finished = pending;
            pending = null;
            if (finished.IsFaulted)
            {
                Debug.LogError($"[Лес] Счёт слоя сорвался: {finished.Exception?.GetBaseException()}");
                return;
            }
            Apply();
            if (queued) { queued = false; StartCompute(false); }
        }

        void StartCompute(bool sync)
        {
            var renderer = mapRenderer;
            var cells = renderer != null ? renderer.Cells : null;
            if (cells == null || cells.Count == 0) return;

            reset = world == null || !ReferenceEquals(cells, worldCells) || cells.Count != worldCellCount
                    || !ReferenceEquals(cells[0].Polygon, worldFirstPolygon)
                    || !ReferenceEquals(cells[cells.Count - 1].Polygon, worldLastPolygon)
                    || renderer.mapHeight != worldMapHeight;
            if (reset)
            {
                var polygons = new List<IReadOnlyList<Vec2>>(cells.Count);
                for (int i = 0; i < cells.Count; i++) polygons.Add(cells[i].Polygon);
                worldCells = cells; worldCellCount = cells.Count; worldMapHeight = renderer.mapHeight;
                worldFirstPolygon = cells[0].Polygon; worldLastPolygon = cells[cells.Count - 1].Polygon;
                world = world ?? new ForestWorld(ForestParams.Default);
                world.Reset(polygons, renderer.mapHeight);
                trees = trees ?? new ForestTrees(ForestParams.Default);
                trees.Reset(renderer.mapWidth, renderer.mapHeight);
            }

            // Проба суши — на каждый счёт (у гор урок: сигнала «суша поменялась» никто не шлёт).
            // Реки здесь — вода: полог обрывается у реки.
            isLand = renderer.BuildLandProbe(riversAreLand: false);
            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                world.KindInput[i] = (byte)ForestBiomes.Of(cell);
                world.WaterInput[i] = cell.EffectiveIsOcean || cell.EffectiveIsLake;
                // Гора — тем же правилом, что у слоя гор (MountainLayer): по ней граница леса.
                world.MountainInput[i] = !world.WaterInput[i]
                                         && cell.EffectiveElevation >= Mountains.MountainLayer.MountainElevation
                                         && cell.Polygon != null && cell.Polygon.Count >= 3;
            }
            bool full = reset || wantFull || !Application.isPlaying;
            wantFull = false;

            if (sync || !Application.isPlaying)
            {
                Compute(full, isLand);
                Apply();
                return;
            }
            var probe = isLand;
            pending = Task.Run(() => Compute(full, probe));
        }

        /// <summary>Поля леса, потом деревья — целиком (0,2 мс на «стране», ForestTrees).</summary>
        void Compute(bool full, System.Func<Vec2, bool> probe)
        {
            world.Update(full, probe);
            if (trees.Place(world)) treesChanged = true;
        }

        void Apply()
        {
            if (world == null || world.Tex == null) return;
            EnsureContainer();
            if (!EnsureMaterial()) return;

            bool fresh = mapTex == null || mapTex.width != world.W || mapTex.height != world.H;
            if (fresh)
            {
                if (mapTex != null) Kill(mapTex);
                mapTex = new Texture2D(world.W, world.H, TextureFormat.RGBA32, false, true)
                {
                    name = "Лес: карта", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.DontSave,
                };
                material.SetTexture("_ForestMap", mapTex);
            }
            if (fresh || world.DirtyX1 >= 0)
            {
                // Строки рамки — прямо в память текстуры, без промежуточных массивов.
                NativeArray<byte> data = mapTex.GetPixelData<byte>(0);
                int rowBytes = world.W * 4;
                int y0 = fresh ? 0 : world.DirtyY0, y1 = fresh ? world.H - 1 : world.DirtyY1;
                int x0 = fresh ? 0 : world.DirtyX0, x1 = fresh ? world.W - 1 : world.DirtyX1;
                for (int y = y0; y <= y1; y++)
                {
                    int o = y * rowBytes + x0 * 4;
                    NativeArray<byte>.Copy(world.Tex, o, data, o, (x1 - x0 + 1) * 4);
                }
                mapTex.Apply(false);
            }
            material.SetVector("_MapOrigin", new Vector4(world.Ox, world.Oy, world.W, world.H));
            material.SetFloat("_MapZ", worldMapHeight);
            if (fresh || world.TilesChanged || tilesShown == null || tilesShown.Length != world.TileActive.Length) RebuildMesh();
            if (treesChanged && EnsureTreeMaterial()) { treesChanged = false; RebuildTrees(); }
        }

        /// <summary>Все деревья — один меш, в порядке с севера на юг: глубину они пока не пишут,
        /// и южное (ближнее) дерево должно лечь поверх северного. Оси прототипа: z = mapHeight − y.</summary>
        void RebuildTrees()
        {
            int n = trees.Count;
            if (treeOrder.Length < n) { treeOrder = new int[n]; treeKeys = new float[n]; }
            for (int k = 0; k < n; k++) { treeOrder[k] = k; treeKeys[k] = (float)trees[k].Y; }
            System.Array.Sort(treeKeys, treeOrder, 0, n);

            verts.Clear(); tris.Clear(); treeUv.Clear(); treeCut.Clear(); treeBase.Clear();
            var p = Params;
            float mapH = worldMapHeight;
            for (int k = 0; k < n; k++)
            {
                var t = trees[treeOrder[k]];
                if (ForestTreeAtlas.CellOf(t.Kind) < 0) continue;
                var q = ForestTreeAtlas.QuadOf(t, p, mapH);
                float y = q.Depth;
                float zTop = mapH - (float)q.Y0, zBot = mapH - (float)q.Y1;
                int b = verts.Count;
                verts.Add(new Vector3((float)q.X0, y, zBot)); verts.Add(new Vector3((float)q.X1, y, zBot));
                verts.Add(new Vector3((float)q.X1, y, zTop)); verts.Add(new Vector3((float)q.X0, y, zTop));
                treeUv.Add(new Vector2((float)q.U0, 0)); treeUv.Add(new Vector2((float)q.U1, 0));
                treeUv.Add(new Vector2((float)q.U1, 1)); treeUv.Add(new Vector2((float)q.U0, 1));
                var cut = new Vector4((float)q.Cut, (float)q.CutR, (float)t.X, (float)q.Visible);
                var bs = new Vector3((float)t.X, mapH - (float)t.Y, (float)t.H);
                for (int v = 0; v < 4; v++) { treeCut.Add(cut); treeBase.Add(bs); }
                tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);
            }
            treeMaterial.SetFloat("_MapH", mapH);
            var mesh = treeFilter.sharedMesh;
            mesh.Clear();
            mesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, treeUv);
            mesh.SetUVs(1, treeCut);
            mesh.SetUVs(2, treeBase);
            mesh.SetTriangles(tris, 0, true);
        }

        bool EnsureTreeMaterial()
        {
            if (treeMaterial != null) return true;
            var shader = Shader.Find(TreeShaderName);
            if (shader == null)
            {
                Debug.LogError($"[Лес] Шейдер '{TreeShaderName}' не найден — проверь Project Settings → Graphics → Always Included Shaders.");
                return false;
            }
            if (treeAtlas == null) treeAtlas = Resources.Load<Texture2D>(TreeAtlasResource);
            if (treeAtlas == null)
            {
                Debug.LogError($"[Лес] Атлас деревьев 'Resources/{TreeAtlasResource}' не найден — его выпекает Tools/mountain-harness (режим forest-atlas).");
                return false;
            }
            treeMaterial = new Material(shader) { hideFlags = HideFlags.DontSave, mainTexture = treeAtlas };
            treeMaterial.SetFloat("_MapH", worldMapHeight);
            treeMaterial.SetFloat("_MinVisiblePx", 2f);
            treeMaterial.SetFloat("_MinScreenPx", 3f);
            if (treeFilter != null) treeFilter.GetComponent<MeshRenderer>().sharedMaterial = treeMaterial;
            return true;
        }

        /// <summary>По прямоугольнику на тайл с лесом. Растр — в осях расстановки (y = −Z мира):
        /// ячейка (i, j) лежит в мире на x ∈ [(Ox+i)·2, (Ox+i+1)·2], z ∈ [−(Oy+j+1)·2, −(Oy+j)·2].</summary>
        void RebuildMesh()
        {
            verts.Clear(); tris.Clear();
            int n = ForestWorld.TileCells;
            float c = (float)world.Cell;
            if (tilesShown == null || tilesShown.Length != world.TileActive.Length) tilesShown = new bool[world.TileActive.Length];
            for (int ty = 0; ty < world.TilesY; ty++)
                for (int tx = 0; tx < world.TilesX; tx++)
                {
                    int t = ty * world.TilesX + tx;
                    tilesShown[t] = world.TileActive[t];
                    if (!tilesShown[t]) continue;
                    int i0 = tx * n, j0 = ty * n;
                    int i1 = Mathf.Min(world.W, i0 + n), j1 = Mathf.Min(world.H, j0 + n);
                    float x0 = (world.Ox + i0) * c, x1 = (world.Ox + i1) * c;
                    float z0 = -(world.Oy + j1) * c, z1 = -(world.Oy + j0) * c;
                    int b = verts.Count;
                    verts.Add(new Vector3(x0, LayerY, z0)); verts.Add(new Vector3(x1, LayerY, z0));
                    verts.Add(new Vector3(x1, LayerY, z1)); verts.Add(new Vector3(x0, LayerY, z1));
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                    tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);
                }
            var mesh = filter.sharedMesh;
            mesh.Clear();
            mesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0, true);
        }

        bool EnsureMaterial()
        {
            if (material != null) return true;
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogError($"[Лес] Шейдер '{ShaderName}' не найден — проверь Project Settings → Graphics → Always Included Shaders.");
                return false;
            }
            material = new Material(shader) { hideFlags = HideFlags.DontSave };
            var p = ForestParams.Default;
            material.SetFloat("_Hc", (float)p.CanopyHeight);
            material.SetFloat("_Cw", (float)p.CrownSize);
            material.SetFloat("_Amp", (float)p.SilhouetteBumpiness);
            material.SetFloat("_In", (float)p.EdgeInset);
            material.SetFloat("_Shade", (float)p.ShadeHatching);
            material.SetFloat("_Crev", (float)p.CrownInk);
            material.SetFloat("_Var", (float)p.HueVariation);
            material.SetFloat("_InkPx", (float)p.SilhouetteInkPx);
            material.SetFloat("_Fir", (float)p.PineFirShare);
            material.SetFloat("_Seed", p.WorldSeed);
            material.SetFloat("_DepthLow", WorldGen.Generation.Mountains.MountainQuads.DepthLow);
            material.SetFloat("_DepthHigh", WorldGen.Generation.Mountains.MountainQuads.DepthHigh);
            for (int t = 0; t < ForestWorld.KindSlots; t++) { Fill[t] = Vector4.zero; Shade[t] = Vector4.zero; Crown[t] = 1f; }
            foreach (var look in p.Looks)
            {
                int t = (int)look.Kind;
                Fill[t] = new Vector4(look.FillR / 255f, look.FillG / 255f, look.FillB / 255f, 1f);
                Shade[t] = new Vector4(look.ShadeR / 255f, look.ShadeG / 255f, look.ShadeB / 255f, 1f);
                Crown[t] = (float)look.CrownScale;
            }
            material.SetVectorArray("_Col", Fill);
            material.SetVectorArray("_Dark", Shade);
            material.SetFloatArray("_Cs", Crown);
            if (filter != null) filter.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (mapTex != null) material.SetTexture("_ForestMap", mapTex);
            return true;
        }

        void EnsureContainer()
        {
            if (container != null) return;
            Transform parent = mapRenderer != null ? mapRenderer.transform : transform;
            var stale = parent.Find(ContainerName);
            if (stale != null) KillContainer(stale);

            var go = new GameObject(ContainerName) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            go.SetActive(visible);
            container = go.transform;

            filter = go.AddComponent<MeshFilter>();
            var mesh = new Mesh { name = "Лес", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            filter.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            tilesShown = null;

            // Деревья — отдельный ребёнок: свой материал и свой меш, прячутся вместе с пологом.
            var tg = new GameObject("Деревья") { hideFlags = HideFlags.DontSave };
            tg.transform.SetParent(go.transform, false);
            treeFilter = tg.AddComponent<MeshFilter>();
            var tm = new Mesh { name = "Деревья", hideFlags = HideFlags.DontSave };
            tm.MarkDynamic();
            treeFilter.sharedMesh = tm;
            var tr = tg.AddComponent<MeshRenderer>();
            tr.sharedMaterial = treeMaterial;
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            tr.receiveShadows = false;
            treesChanged = true;
        }

        void OnDestroy()
        {
            if (container != null) KillContainer(container);
            if (material != null) Kill(material);
            if (treeMaterial != null) Kill(treeMaterial);
            if (mapTex != null) Kill(mapTex);
        }

        static void KillContainer(Transform target)
        {
            foreach (var f in target.GetComponentsInChildren<MeshFilter>())
                if (f.sharedMesh != null) Kill(f.sharedMesh);
            Kill(target.gameObject);
        }

        static void Kill(Object target)
        {
            if (Application.isPlaying) Destroy(target); else DestroyImmediate(target);
        }
    }
}
