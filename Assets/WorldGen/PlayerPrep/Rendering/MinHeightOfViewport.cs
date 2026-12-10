using UnityEngine;
using UnityEngine.UI;

namespace WorldGen.PlayerPrep.Rendering
{
    /// <summary>Содержимое прокрутки не ниже её окна: minHeight = высота viewport. Так раскладка с
    /// flexibleHeight растягивает лист на весь экран (макет p07 — «на один экран без прокрутки»),
    /// а на низком окне содержимое остаётся выше окна и прокрутка работает как запасная.</summary>
    public class MinHeightOfViewport : MonoBehaviour
    {
        RectTransform viewport;
        LayoutElement element;

        public void Init(RectTransform vp)
        {
            viewport = vp;
            element = GetComponent<LayoutElement>() ?? gameObject.AddComponent<LayoutElement>();
        }

        void LateUpdate()
        {
            if (viewport == null || element == null) return;
            float h = viewport.rect.height;
            if (h > 0f && Mathf.Abs(element.minHeight - h) > 0.5f)
            {
                element.minHeight = h;
                LayoutRebuilder.MarkLayoutForRebuild((RectTransform)transform);
            }
        }
    }
}
