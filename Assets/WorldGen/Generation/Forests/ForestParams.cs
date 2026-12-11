namespace WorldGen.Generation.Forests
{
    /// <summary>Какое дерево торчит над пологом у этого типа леса.</summary>
    public enum TreeShape : byte { Round, Fir, Palm }

    /// <summary>Вид одного типа леса: краски, размер крон, дерево над пологом.</summary>
    public sealed class ForestLook
    {
        public ForestKind Kind;
        public string Name;
        /// <summary>Заливка и тень, sRGB — как в техзадании (#86a05a → 0x86, 0xa0, 0x5a).</summary>
        public byte FillR, FillG, FillB;
        public byte ShadeR, ShadeG, ShadeB;
        /// <summary>Множитель радиуса кроны; в шейдере зажимается в 0,7…1,25.</summary>
        public double CrownScale;
        public TreeShape Tree;
        /// <summary>Множитель вероятности дерева над пологом.</summary>
        public double TreeDensity;
    }

    /// <summary>
    /// Числа леса — из техзадания (docs/forest-mountains-spec.md, «Параметры леса» и «Параметры
    /// стыка с горами»), подобранные в прототипе. Константы, а не поля инспектора — по уроку гор:
    /// число, которое можно сдвинуть в сцене, рано или поздно оказывается сдвинутым.
    ///
    /// Все длины — в единицах мира. Растр (шаг 2, от начала мира) и анизотропия 1,6 — общие с
    /// горами: PlacementParams.RasterStep и PlacementParams.Anisotropy.
    /// </summary>
    public sealed class ForestParams
    {
        // ── масса леса (шейдер полога) ──────────────────────────────────────────────────────────
        public double CanopyHeight = 5;          // hc — высота полога над землёй
        public double CrownSize = 4;             // cs — шаг сетки крон
        public double CrownJitter = 0.8;
        public double SilhouetteBumpiness = 0.7;
        public double EdgeInset = 1.5;
        public double ShadeHatching = 0.7;
        public double CrownInk = 0.7;
        public double HueVariation = 0.1;
        public double ForestMottle = 0.85;       // пятна тона внутри массы леса; 0 — ровный цвет
        public double SilhouetteInkPx = 1.6;
        public double ShoreMargin = 1.5;         // ближе к воде лес не растёт
        public double BiomeBlendWidth = 16;      // ширина перехода между типами леса
        public double PineFirShare = 0.75;       // доля елей в хвойном
        public int WallSamples = 12;             // выборок по высоте стенки опушки

        // ── деревья над пологом ─────────────────────────────────────────────────────────────────
        public double TreeDensity = 0.4;
        public double TreeMinSpacing = 18;
        public double TreeHeightPerCanopy = 2.1;
        public double TreeHeightJitterMin = 0.85;
        public double TreeHeightJitterMax = 1.15;
        public double TreeSinkIntoCanopy = 0.2;
        public double TreeTopEdgeVsWhole = 0.5;
        public double TreeMinInkPx = 1;
        /// <summary>Шаг сетки кандидатов в деревья — в долях TreeMinSpacing.</summary>
        public double TreeCandidateStep = 0.55;

        // ── стык с горами ───────────────────────────────────────────────────────────────────────
        public double TreeLine = 7.7;            // граница леса: глубина в маску гор
        public double TreeLineRaggedness = 5.6;
        public double TreeLineNoisePeriod = 17.5;

        public int WorldSeed = 11;

        /// <summary>Виды лесов. Осенний и мрачный из техзадания пока не рисуются (решение ДМ
        /// 2026-12-11) — их здесь нет, номера за ними держит ForestKind.</summary>
        public ForestLook[] Looks =
        {
            new ForestLook { Kind = ForestKind.Leaf, Name = "Лиственный",
                FillR = 0x86, FillG = 0xa0, FillB = 0x5a, ShadeR = 0x4c, ShadeG = 0x65, ShadeB = 0x31,
                CrownScale = 1, Tree = TreeShape.Round, TreeDensity = 1 },
            new ForestLook { Kind = ForestKind.Pine, Name = "Хвойный",
                FillR = 0x55, FillG = 0x76, FillB = 0x5a, ShadeR = 0x2c, ShadeG = 0x45, ShadeB = 0x32,
                CrownScale = 0.75, Tree = TreeShape.Fir, TreeDensity = 1.3 },
            new ForestLook { Kind = ForestKind.Jungle, Name = "Джунгли",
                FillR = 0x55, FillG = 0x92, FillB = 0x49, ShadeR = 0x2b, ShadeG = 0x5a, ShadeB = 0x2a,
                CrownScale = 1.3, Tree = TreeShape.Palm, TreeDensity = 0.8 },
        };

        /// <summary>Вид по типу; null — у типа нет вида (None или пока не рисуемый).</summary>
        public ForestLook Look(ForestKind kind)
        {
            foreach (var look in Looks) if (look.Kind == kind) return look;
            return null;
        }

        public static ForestParams Default => new ForestParams();
    }
}
