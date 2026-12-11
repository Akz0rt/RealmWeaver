using System;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Generation;
using WorldGen.Generation.Showcase;
using WorldGen.Rendering.MapRaster;

namespace WorldGen.Rendering
{
    /// <summary>
    /// Лист экрана загрузки: живая картинка стадий создания мира. Красит текстуру на CPU — цвета
    /// клеток (ShowcaseFrames) через растр «пиксель → клетка», посчитанный в потоке генератора.
    /// Своего шейдера нет намеренно: нечему пропасть из сборки.
    /// </summary>
    public sealed class GenerationSheetView
    {
        const float GridMix = 0.3f;

        readonly RawImage image;
        readonly AspectRatioFitter fitter;
        Texture2D tex;
        int[] ids; int w, h;
        bool[] cellEdge;
        Color32[] pixels;
        uint[] cellColors;
        byte[] marks;
        ShowcasePalette pal;
        ShowcaseSnapshot climate;      // для перетекания «климат → биомы»
        bool[] coast; float[] coastAngle;

        public GenerationSheetView(RectTransform sheet)
        {
            var holder = new GameObject("ShowcaseHolder", typeof(RectTransform)).GetComponent<RectTransform>();
            holder.SetParent(sheet, false);
            holder.anchorMin = Vector2.zero; holder.anchorMax = Vector2.one;
            holder.offsetMin = new Vector2(24f, 24f); holder.offsetMax = new Vector2(-24f, -24f);

            var go = new GameObject("ShowcaseImage", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            go.transform.SetParent(holder, false);
            image = go.GetComponent<RawImage>();
            image.raycastTarget = false;
            image.enabled = false;
            fitter = go.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        }

        /// <summary>Новый показ: растр клеток (строка 0 = низ карты) и палитра темы карты.</summary>
        public void Begin(int[] ids, int w, int h, MapPaletteTheme theme)
        {
            Clear();
            this.ids = ids; this.w = w; this.h = h;
            pal = PaletteFor(theme);
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            pixels = new Color32[w * h];
            int maxId = 0;
            foreach (int id in ids) if (id > maxId) maxId = id;
            cellColors = new uint[maxId + 1];
            marks = new byte[maxId + 1];
            cellEdge = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int p = y * w + x, id = ids[p];
                    cellEdge[p] = (x + 1 < w && ids[p + 1] != id) || (y + 1 < h && ids[p + w] != id);
                }
            image.texture = tex;
            fitter.aspectRatio = w / (float)h;
            image.enabled = true;
        }

        public void Tick(ShowcasePacer pacer, float now)
        {
            if (tex == null) return;
            var (stage, t, waiting) = pacer.Sample(now);
            var s = pacer.Current;
            if (s == null) { Fill(pal.Sea); return; }
            if (s.Stage == ShowcaseStage.Climate) climate = s;

            ShowcaseFrames.CellColors(s, climate, t, waiting, now, pal, cellColors);
            bool anyMarks = s.Mountain != null;
            if (anyMarks)
                for (int id = 0; id < marks.Length && id < s.Water.Length; id++) marks[id] = ShowcaseFrames.Marks(s, id, t);
            bool grid = stage == ShowcaseStage.Land || stage == ShowcaseStage.Water;
            float gridMix = stage == ShowcaseStage.Land ? GridMix : GridMix * (1f - t);
            if (stage == ShowcaseStage.Coast && coast == null) BuildCoast(s.Water);

            for (int p = 0; p < pixels.Length; p++)
            {
                int id = ids[p];
                uint c = id >= 0 && id < cellColors.Length ? cellColors[id] : pal.Sea;
                if (grid && cellEdge[p]) c = ShowcaseFrames.Lerp(c, pal.Grid, gridMix);
                if (anyMarks && id >= 0 && id < marks.Length && marks[id] != 0)
                {
                    int x = p % w, y = p / w;
                    // горы — косые штрихи тушью, леса — тёмные точки-кроны
                    if ((marks[id] & ShowcaseFrames.MarkMountain) != 0 && (x + y) % 6 == 0) c = ShowcaseFrames.Lerp(c, pal.Ink, 0.45f);
                    else if ((marks[id] & ShowcaseFrames.MarkForest) != 0 && x % 3 == 1 && y % 3 == 1
                             && ShowcaseFrames.Hash01(x / 3, y / 3) < 0.6f) c = ShowcaseFrames.Mul(c, 0.55f);
                }
                if (stage == ShowcaseStage.Coast && coast[p] && coastAngle[p] <= t) c = pal.Ink;
                pixels[p] = ToColor(c);
            }
            tex.SetPixels32(pixels);
            tex.Apply(false);
        }

        public void Clear()
        {
            if (tex != null) UnityEngine.Object.Destroy(tex);
            tex = null; ids = null; pixels = null; cellEdge = null; marks = null; coast = null; coastAngle = null; climate = null;
            if (image != null) { image.texture = null; image.enabled = false; }
        }

        void BuildCoast(byte[] water)
        {
            coast = ShowcaseFrames.CoastPixels(ids, w, h, water);
            coastAngle = new float[coast.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    coastAngle[y * w + x] = (float)((Math.Atan2(y - h * 0.5, x - w * 0.5) + Math.PI) / (2 * Math.PI));
        }

        void Fill(uint c)
        {
            var col = ToColor(c);
            for (int p = 0; p < pixels.Length; p++) pixels[p] = col;
            tex.SetPixels32(pixels);
            tex.Apply(false);
        }

        static Color32 ToColor(uint c) => new Color32((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
        static uint Pack(Color32 c) => ((uint)c.r << 24) | ((uint)c.g << 16) | ((uint)c.b << 8) | 0xFFu;

        /// <summary>Цвета листа из палитры карты: последний кадр совпадает с картой по цветам.</summary>
        public static ShowcasePalette PaletteFor(MapPaletteTheme theme)
        {
            uint S(PaletteSlot slot) => Pack(MapPalette.GetSlotColor(theme, slot));
            var biomes = (Biome[])Enum.GetValues(typeof(Biome));
            var p = new ShowcasePalette
            {
                Sea = S(PaletteSlot.Shallow), SeaDeep = S(PaletteSlot.Abyss), Lake = S(PaletteSlot.LakeS),
                Grid = S(PaletteSlot.Outline), Ink = S(PaletteSlot.Outline),
                Cold = S(PaletteSlot.TintCool), Warm = S(PaletteSlot.TintWarm),
                Land = Pack(new Color32(209, 199, 166, 255)),   // нейтральная база суши из MapTerrain.shader (0.82, 0.78, 0.65)
                Dry = Pack(MapPalette.GetBiomeColor(theme, Biome.Desert)),
                Wet = Pack(MapPalette.GetBiomeColor(theme, Biome.RainForest)),
                Biome = new uint[biomes.Length]
            };
            // У воды плоского цвета нет (MapPalette бросает на Ocean/Lake) — она красится слотами моря и озера.
            foreach (var b in biomes)
                p.Biome[(int)b] = b == Biome.Ocean ? p.Sea : b == Biome.Lake ? p.Lake : Pack(MapPalette.GetBiomeColor(theme, b));
            return p;
        }
    }
}
