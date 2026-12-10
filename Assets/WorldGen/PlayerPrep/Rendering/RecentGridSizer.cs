using UnityEngine;
using UnityEngine.UI;

namespace WorldGen.PlayerPrep.Rendering
{
    /// <summary>Сетка «Последние листы» (p04): три равные колонки на всю ширину. GridLayoutGroup
    /// сам ширину ячейки не делит, поэтому её пересчитывают при каждом изменении ширины сетки;
    /// высоту сетке задаёт число рядов.</summary>
    public class RecentGridSizer : MonoBehaviour
    {
        GridLayoutGroup grid;
        int columns = 3;
        float lastWidth = -1f;

        public void Init(GridLayoutGroup g, int cols)
        {
            grid = g;
            columns = Mathf.Max(1, cols);
            Apply();
        }

        void OnRectTransformDimensionsChange() => Apply();

        void Apply()
        {
            if (grid == null) return;
            var rt = (RectTransform)transform;
            float w = rt.rect.width;
            if (w <= 0f || Mathf.Approximately(w, lastWidth)) return;
            lastWidth = w;
            float cell = Mathf.Floor((w - grid.spacing.x * (columns - 1)) / columns);
            grid.cellSize = new Vector2(Mathf.Max(120f, cell), grid.cellSize.y);
            int rows = Mathf.CeilToInt(transform.childCount / (float)columns);
            var le = GetComponent<LayoutElement>() ?? gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = rows * grid.cellSize.y + Mathf.Max(0, rows - 1) * grid.spacing.y;
        }
    }
}
