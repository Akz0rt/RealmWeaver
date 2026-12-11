using System;

namespace WorldGen.Generation.Forests
{
    /// <summary>
    /// Договор атласа деревьев (как в прототипе docs/forest-mountains-prototype.html, bakeAtlas и
    /// buildSprites): одна строка клеток CellPx×CellPx, по клетке на тип леса в порядке
    /// ForestParams.Looks. Дерево в клетке стоит основанием на строке BasePx (от верха клетки),
    /// ростом HeightPx; полуширина — HeightPx·Ratio(вид).
    ///
    /// Атлас — обычная цветная картинка (Assets/Resources/Forests/forest-trees.png): её можно
    /// перерисовать руками, лишь бы дерево стояло на той же строке и было того же роста.
    /// Выпекает заготовку Tools/mountain-harness (режим forest-atlas).
    ///
    /// Здесь же — прямоугольник дерева на карте (Quad): его считают и слой, и стенд.
    /// </summary>
    public static class ForestTreeAtlas
    {
        public const int CellPx = 192;
        public const double HeightPx = 0.86 * CellPx;
        public const double BasePx = 0.96 * CellPx;

        /// <summary>Свой экземпляр: ForestParams.Default — новый объект на каждое обращение, а клетку
        /// спрашивают на каждое дерево при пересборке под кистью.</summary>
        static readonly ForestLook[] Looks = ForestParams.Default.Looks;

        public static int Cells => Looks.Length;
        public static int WidthPx => CellPx * Cells;
        public static int HeightPxAtlas => CellPx;

        /// <summary>Полуширина дерева в долях роста (TRAT прототипа).</summary>
        public static double Ratio(TreeShape shape) => shape == TreeShape.Fir ? 0.3 : shape == TreeShape.Round ? 0.36 : 0.45;

        /// <summary>Клетка атласа типа леса; −1 — у типа нет дерева.</summary>
        public static int CellOf(ForestKind kind)
        {
            for (int i = 0; i < Looks.Length; i++) if (Looks[i].Kind == kind) return i;
            return -1;
        }

        /// <summary>Прямоугольник дерева в осях прототипа (y вниз, y = mapHeight − z):
        /// X0..X1, Y0 (верх, север)..Y1 (низ); U0/U1 — края клетки атласа (зеркало — местами);
        /// Cut — строка, ниже которой дерево закрыто пологом (волна радиуса CutR вокруг X);
        /// Visible — сколько дерева над пологом, единиц; Depth — высота над картой по ОСНОВАНИЮ дерева,
        /// по общей шкале с горами (MountainQuads.Depth): южнее — ближе к камере.</summary>
        public struct Quad
        {
            public double X0, X1, Y0, Y1, U0, U1, Cut, CutR, Visible;
            public float Depth;
        }

        public static Quad QuadOf(in ForestTree t, ForestParams p, float mapHeight)
        {
            var look = p.Look(t.Kind);
            int cell = CellOf(t.Kind);
            double wpx = HeightPx * Ratio(look.Tree);
            double sx = t.W / wpx, sy = t.H / HeightPx;
            double hc = p.CanopyHeight;
            double cutDepth = hc + p.TreeSinkIntoCanopy * (t.H - hc);
            var q = new Quad
            {
                X0 = t.X - CellPx / 2.0 * sx,
                X1 = t.X + CellPx / 2.0 * sx,
                Y0 = t.Y - BasePx * sy,
                Y1 = t.Y + (CellPx - BasePx) * sy,
                U0 = cell / (double)Cells,
                U1 = (cell + 1) / (double)Cells,
                Cut = t.Y - cutDepth,
                CutR = Math.Max(p.CrownSize * look.CrownScale * 0.45, 0.6),
                Visible = t.H - cutDepth,
                Depth = Mountains.MountainQuads.Depth((float)(mapHeight - t.Y), 0f, mapHeight),
            };
            if (t.Hv > 0.5) { double u = q.U0; q.U0 = q.U1; q.U1 = u; }
            return q;
        }

        /// <summary>Нижняя граница видимой части у x — волна полога (шейдер дерева считает так же):
        /// ниже неё (y больше) дерево закрыто кронами перед ним.</summary>
        public static double CutLine(in Quad q, double treeX, double x)
        {
            double cr = q.CutR, per = 1.6 * cr;
            double f = (x - treeX) / per + 0.5;
            double l = f - Math.Floor(f) - 0.5;
            double dx = l * per;
            return q.Cut + 0.15 * cr - Math.Sqrt(Math.Max(0, 0.7225 * cr * cr - dx * dx));
        }
    }
}
