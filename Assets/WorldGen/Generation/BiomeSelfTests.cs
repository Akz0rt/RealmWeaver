using UnityEngine;

namespace WorldGen.Generation
{
    /// <summary>Editor-only [ContextMenu] self-tests for the biome catalog, matrix, cooling and
    /// landform. Attach to any GameObject and run each item from the component's context menu.
    /// (Project convention: no CLI test runner — self-tests Debug.Log PASS/FAIL.)</summary>
    public class BiomeSelfTests : MonoBehaviour
    {
        [ContextMenu("Self-Test: Landform")]
        public void SelfTestLandform()
        {
            bool ok = true;
            ok &= LandformClassifier.Of(0.00f) == Landform.Plain;
            ok &= LandformClassifier.Of(0.10f) == Landform.Plain;
            ok &= LandformClassifier.Of(0.30f) == Landform.Hills;
            ok &= LandformClassifier.Of(0.60f) == Landform.Mountains;
            ok &= LandformClassifier.Of(0.90f) == Landform.Peaks;
            ok &= LandformClassifier.Of(1.00f) == Landform.Peaks; // clamp at the top band
            Debug.Log(ok ? "Self-Test Landform: PASS" : "Self-Test Landform: FAIL");
        }

        [ContextMenu("Self-Test: Biome Matrix")]
        public void SelfTestBiomeMatrix()
        {
            bool ok = true;
            ok &= BiomeMatrix.Level5(0.00f) == 0 && BiomeMatrix.Level5(0.5f) == 2 && BiomeMatrix.Level5(1.0f) == 4;
            ok &= BiomeMatrix.Get(0, 0) == Biome.IceWaste;      // Ледяной × Сухой
            ok &= BiomeMatrix.Get(4, 4) == Biome.TropicalForest; // Жаркий × Мокрый
            ok &= BiomeMatrix.Get(2, 2) == Biome.Forest;         // Умеренный × Умеренный
            ok &= BiomeMatrix.Get(4, 0) == Biome.Desert;         // Жаркий × Сухой
            ok &= BiomeMatrix.Get(0, 4) == Biome.Glacier;        // Ледяной × Мокрый
            Debug.Log(ok ? "Self-Test Biome Matrix: PASS" : "Self-Test Biome Matrix: FAIL");
        }

        // Guards the "what you paint is what you get" rule: the biome must NOT depend on elevation.
        // Mutant this kills: any reintroduced cooling term (effTemp = temperature − drop·elevation)
        // turns the hot PEAK from Savanna into a colder matrix neighbour → the pair disagrees.
        [ContextMenu("Self-Test: Biome Classifier (elevation-independent)")]
        public void SelfTestBiomeClassifierElevationIndependent()
        {
            bool ok = true;
            // Water / beach short-circuits.
            ok &= BiomeClassifier.Classify(0.9f, 0.5f, 0.5f, isOcean: true,  isLake: false) == Biome.Ocean;
            ok &= BiomeClassifier.Classify(0.9f, 0.5f, 0.5f, isOcean: false, isLake: true)  == Biome.Lake;
            // Низина у моря — не «Побережье»: высота биом не решает (иначе кисть там не рисует).
            ok &= BiomeClassifier.Classify(0.9f, 0.5f, 0.05f, false, false) == Biome.Savanna;
            // Hot climate (t=4, m=2) → Savanna at sea level...
            ok &= BiomeClassifier.Classify(0.9f, 0.5f, 0.0f, false, false) == Biome.Savanna;
            // ...and the SAME Savanna at the peak: height no longer cools the biome.
            ok &= BiomeClassifier.Classify(0.9f, 0.5f, 1.0f, false, false) == Biome.Savanna;
            // The same holds all the way up the elevation range, for a cold climate too.
            for (float e = 0f; e <= 1.0001f; e += 0.1f)
            {
                ok &= BiomeClassifier.Classify(0.9f, 0.5f, e, false, false) == Biome.Savanna;
                ok &= BiomeClassifier.Classify(0.1f, 0.5f, e, false, false) == Biome.Tundra;
            }
            Debug.Log(ok ? "Self-Test Biome Classifier: PASS" : "Self-Test Biome Classifier: FAIL");
        }

        // Regression guard for the lake-loss bug: after the pipeline reorder, lake identity
        // (Biome==Lake) must be set by CellWaterAssigner.MarkLakes BEFORE classification, and the
        // later ClassifyAll pass must PRESERVE it (EffectiveIsLake reads Biome==Lake) rather than
        // reclassifying the cell as land.
        [ContextMenu("Self-Test: Lake Preserved")]
        public void SelfTestLakePreserved()
        {
            // Inland lake (water, not ocean), ocean, and land cells.
            var lake  = new VoronoiCell(1, new System.Numerics.Vector2(0, 0)) { IsOcean = false, Height = 0.05f, Humidity = 0.9f, Temperature = 0.6f };
            var ocean = new VoronoiCell(2, new System.Numerics.Vector2(0, 0)) { IsOcean = true };
            var land  = new VoronoiCell(3, new System.Numerics.Vector2(0, 0)) { IsOcean = false, Height = 0.5f, Humidity = 0.5f, Temperature = 0.6f };
            var cells = new System.Collections.Generic.List<VoronoiCell> { lake, ocean, land };
            var waterCellIds = new System.Collections.Generic.HashSet<int> { lake.Id, ocean.Id };

            CellWaterAssigner.MarkLakes(cells, waterCellIds);
            bool ok = lake.Biome == Biome.Lake         // inland water → Lake
                   && ocean.Biome != Biome.Lake         // ocean is not marked a lake
                   && land.Biome != Biome.Lake;         // land not in waterCellIds → untouched

            // Classification must PRESERVE the lake (the regression reclassified it to land).
            CellOverrideService.ClassifyAll(cells, beachElevationThreshold: 0f);
            ok &= lake.Biome == Biome.Lake;              // still a lake after classification
            ok &= ocean.Biome == Biome.Ocean;           // ocean stays ocean
            ok &= land.Biome != Biome.Lake && land.Biome != Biome.Ocean; // land got a real land biome

            Debug.Log(ok ? "Self-Test Lake Preserved: PASS" : "Self-Test Lake Preserved: FAIL");
        }

        [ContextMenu("Self-Test: ClassifyAll + Override")]
        public void SelfTestClassifyAll()
        {
            var hot  = new VoronoiCell(1, new System.Numerics.Vector2(0, 0)) { Height = 0.2f, Humidity = 0.5f, Temperature = 0.9f };
            var peak = new VoronoiCell(2, new System.Numerics.Vector2(0, 0)) { Height = 1.0f, Humidity = 0.5f, Temperature = 0.9f };
            var cells = new System.Collections.Generic.List<VoronoiCell> { hot, peak };
            CellOverrideService.ClassifyAll(cells, beachElevationThreshold: 0f);
            // Same climate, different height → SAME biome (a reintroduced cooling term breaks this).
            bool ok = hot.Biome == Biome.Savanna && peak.Biome == Biome.Savanna;
            // Editing biome via canonical climate yields the target on flat land.
            CellOverrideService.SetClimateLevels(hot, 0, 0, 0f);
            ok &= hot.Biome == Biome.IceWaste;
            Debug.Log(ok ? "Self-Test ClassifyAll: PASS" : "Self-Test ClassifyAll: FAIL");
        }

        [ContextMenu("Self-Test: New Families")]
        public void SelfTestNewFamilies()
        {
            var P = WorldGen.Rendering.MapRaster.MapPalette.GetFamily(Biome.Steppe);
            var Sv = WorldGen.Rendering.MapRaster.MapPalette.GetFamily(Biome.Savanna);
            var D = WorldGen.Rendering.MapRaster.MapPalette.GetFamily(Biome.Desert);
            bool ok = P == WorldGen.Rendering.MapRaster.BiomeFamily.Steppe
                   && Sv == WorldGen.Rendering.MapRaster.BiomeFamily.Savanna
                   && D == WorldGen.Rendering.MapRaster.BiomeFamily.Desert;
            // Nouns exist for the new families (used=empty → returns a composed name, not null).
            var noun = WorldGen.Rendering.RegionLabels.RegionLabelNames.NameFor(
                WorldGen.Rendering.MapRaster.BiomeFamily.Savanna, seed: 1, zoneKey: 1, new System.Collections.Generic.HashSet<int>());
            ok &= !string.IsNullOrEmpty(noun) && noun.Contains("Саванна");
            Debug.Log(ok ? "Self-Test New Families: PASS" : "Self-Test New Families: FAIL");
        }

        // Guards the soft global temperature field: a cell FAR beyond every epicenter's radius must
        // still get a real distance-weighted blend (biased to the nearest epicenter), NOT the old
        // flat 0.5 fallback. Would fail under the previous hard-cutoff+fallback implementation.
        [ContextMenu("Self-Test: Temperature Field (global)")]
        public void SelfTestTemperatureField()
        {
            var epiHot  = new TemperatureEpicenter(new System.Numerics.Vector2(0f, 0f),   1.0f, 50f);
            var epiCold = new TemperatureEpicenter(new System.Numerics.Vector2(200f, 0f), 0.0f, 50f);
            var eps = new System.Collections.Generic.List<TemperatureEpicenter> { epiHot, epiCold };

            var nearHot  = new VoronoiCell(1, new System.Numerics.Vector2(0f, 0f));
            var nearCold = new VoronoiCell(2, new System.Numerics.Vector2(200f, 0f));
            var far      = new VoronoiCell(3, new System.Numerics.Vector2(1000f, 0f)); // beyond both radii

            var cells = new System.Collections.Generic.List<VoronoiCell> { nearHot, nearCold, far };
            TemperatureField.ApplyTemperature(cells, eps, baseTemperature: 0.5f);

            bool ok = nearHot.Temperature > 0.9f              // hot epicenter dominates
                   && nearCold.Temperature < 0.1f             // cold epicenter dominates
                   && far.Temperature > 0.0f && far.Temperature < 0.5f; // global blend, biased to nearer (cold) — not the 0.5 fallback
            Debug.Log(ok ? "Self-Test Temperature Field: PASS" : "Self-Test Temperature Field: FAIL");
        }

        // Граница «генерация остужает горы — правка не остужает» целиком. Валит сразу двух мутантов,
        // тянущих в разные стороны:
        //   • убрать охлаждение из TemperatureField → пик сгенерируется тёплым (Savanna вместо Forest);
        //   • вернуть охлаждение в BiomeClassifier → нарисованная на пике Пустыня превратится в Степь,
        //     причём последняя проверка ловит именно то, как это всплывало у ДМ: не сразу, а после
        //     переклассификации, которая идёт при каждом ОТКРЫТИИ проекта.
        [ContextMenu("Self-Test: Elevation Cools Generation Only")]
        public void SelfTestElevationCoolsGenerationOnly()
        {
            bool ok = true;
            var eps = new System.Collections.Generic.List<TemperatureEpicenter>
                { new TemperatureEpicenter(new System.Numerics.Vector2(0f, 0f), 0.9f, 100f) };
            // Обе клетки в одной точке карты — региональная температура у них одинаковая, и
            // разойтись они могут ТОЛЬКО из-за высоты.
            var low  = new VoronoiCell(1, new System.Numerics.Vector2(0f, 0f)) { Height = 0.0f, Humidity = 0.5f };
            var peak = new VoronoiCell(2, new System.Numerics.Vector2(0f, 0f)) { Height = 1.0f, Humidity = 0.5f };
            var cells = new System.Collections.Generic.List<VoronoiCell> { low, peak };

            TemperatureField.ApplyTemperature(cells, eps, baseTemperature: 0.5f, elevationTempDrop: 0.4f);
            if (!(low.Temperature > peak.Temperature + 0.3f))
            { Debug.LogError($"FAIL cooling: низина {low.Temperature:F2}, пик {peak.Temperature:F2} — генерация обязана остужать высоту в САМОЙ температуре клетки"); ok = false; }

            CellOverrideService.ClassifyAll(cells, beachElevationThreshold: 0f);
            if (low.Biome != Biome.Savanna || peak.Biome != Biome.Forest)
            { Debug.LogError($"FAIL cooling: сгенерировалось {low.Biome} внизу и {peak.Biome} на пике, ждали Savanna и Forest (пик на два уровня холоднее)"); ok = false; }

            // А теперь ПРАВКА: красим пик пустыней. Высота 1.0 не должна ей мешать.
            CellOverrideService.SetClimateLevels(peak, 4, 0, 0f);
            if (peak.Biome != Biome.Desert)
            { Debug.LogError($"FAIL cooling: кисть дала {peak.Biome} вместо Desert — высота не смеет править нарисованный биом"); ok = false; }

            // И переживает переклассификацию — тот самый проход, что идёт при открытии проекта.
            CellOverrideService.ClassifyAll(cells, beachElevationThreshold: 0f);
            if (peak.Biome != Biome.Desert)
            { Debug.LogError($"FAIL cooling: после переклассификации нарисованный биом стал {peak.Biome} — ровно та поломка, из-за которой охлаждение и убрали из классификатора"); ok = false; }

            Debug.Log(ok ? "Self-Test Elevation Cooling: PASS" : "Self-Test Elevation Cooling: FAIL");
        }

        [ContextMenu("Self-Test: Level Helpers")]
        public void SelfTestLevelHelpers()
        {
            bool ok = true;
            for (int k = 0; k < 5; k++) ok &= BiomeMatrix.Level5(BiomeMatrix.LevelCenter(k)) == k; // round-trip
            // RepresentativeClimate covers all 18 land biomes and maps back to the same biome.
            foreach (Biome b in System.Enum.GetValues(typeof(Biome)))
            {
                var rep = BiomeMatrix.RepresentativeClimate(b);
                bool isWater = b == Biome.Ocean || b == Biome.Lake || b == Biome.Beach;
                if (isWater) { ok &= rep == null; continue; }
                ok &= rep.HasValue && BiomeMatrix.Get(rep.Value.t, rep.Value.m) == b;
            }
            Debug.Log(ok ? "Self-Test Level Helpers: PASS" : "Self-Test Level Helpers: FAIL");
        }

        [ContextMenu("Self-Test: Climate Step")]
        public void SelfTestClimateStep()
        {
            var c = new VoronoiCell(1, new System.Numerics.Vector2(0, 0)) { Height = 0.2f, Humidity = 0.5f, Temperature = 0.5f };
            bool ok = true;
            for (int i = 0; i < 10; i++) CellOverrideService.StepTemperatureLevel(c, +1, 0f);
            ok &= BiomeMatrix.Level5(c.EffectiveTemperature) == 4;          // clamps at hottest
            for (int i = 0; i < 10; i++) CellOverrideService.StepTemperatureLevel(c, -1, 0f);
            ok &= BiomeMatrix.Level5(c.EffectiveTemperature) == 0;          // clamps at coldest
            CellOverrideService.SetClimateLevels(c, 4, 0, 0f);              // hot + dry, lowland → Desert
            ok &= c.Biome == Biome.Desert;
            Debug.Log(ok ? "Self-Test Climate Step: PASS" : "Self-Test Climate Step: FAIL");
        }

        [ContextMenu("Self-Test: Biome Colors")]
        public void SelfTestBiomeColors()
        {
            var P = WorldGen.Rendering.MapRaster.MapPalette.GetBiomeColor(
                WorldGen.Rendering.MapRaster.MapPaletteTheme.ColdTwilight, Biome.Grassland);
            bool ok = P.r == 78 && P.g == 106 && P.b == 60;                       // exact ColdTwilight value
            var forest = WorldGen.Rendering.MapRaster.MapPalette.GetBiomeColor(
                WorldGen.Rendering.MapRaster.MapPaletteTheme.ColdTwilight, Biome.Forest);
            ok &= forest.r == 24 && forest.g == 58 && forest.b == 46;
            // Beach → Coast slot (family fallback), does not throw.
            var beach = WorldGen.Rendering.MapRaster.MapPalette.GetBiomeColor(
                WorldGen.Rendering.MapRaster.MapPaletteTheme.ColdTwilight, Biome.Beach);
            var coast = WorldGen.Rendering.MapRaster.MapPalette.GetSlotColor(
                WorldGen.Rendering.MapRaster.MapPaletteTheme.ColdTwilight, WorldGen.Rendering.MapRaster.PaletteSlot.Coast);
            ok &= beach.r == coast.r && beach.g == coast.g && beach.b == coast.b;
            // Non-ColdTwilight theme → family color (not the ColdTwilight table).
            var mForest = WorldGen.Rendering.MapRaster.MapPalette.GetBiomeColor(
                WorldGen.Rendering.MapRaster.MapPaletteTheme.MoonlitSteel, Biome.Forest);
            var mFamily = WorldGen.Rendering.MapRaster.MapPalette.GetSlotColor(
                WorldGen.Rendering.MapRaster.MapPaletteTheme.MoonlitSteel, WorldGen.Rendering.MapRaster.PaletteSlot.Forest);
            ok &= mForest.r == mFamily.r && mForest.g == mFamily.g && mForest.b == mFamily.b;
            // All 18 land biomes return without throwing (dictionary covers them).
            Biome[] land = { Biome.IceWaste, Biome.Tundra, Biome.Snow, Biome.Glacier, Biome.ColdSteppe,
                Biome.ForestTundra, Biome.Taiga, Biome.ConiferForest, Biome.Steppe, Biome.Grassland, Biome.Forest,
                Biome.RainForest, Biome.SemiDesert, Biome.Shrubland, Biome.Savanna, Biome.WarmForest, Biome.Desert,
                Biome.TropicalForest };
            foreach (var b in land) { var _ = WorldGen.Rendering.MapRaster.MapPalette.GetBiomeColor(
                WorldGen.Rendering.MapRaster.MapPaletteTheme.ColdTwilight, b); }
            Debug.Log(ok ? "Self-Test Biome Colors: PASS" : "Self-Test Biome Colors: FAIL");
        }
    }
}
