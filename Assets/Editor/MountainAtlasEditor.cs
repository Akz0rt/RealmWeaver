using UnityEditor;
using UnityEngine;

/// <summary>
/// Горы v2, только редактор: настройки импорта атласа.
///
/// Атлас — не картинка, а данные: в каналах лежат покрытие, расстояния и пороги. Обычный импорт
/// испортил бы их трижды — переводом из sRGB (сдвинул бы числа), сжатием (размазал бы расстояния)
/// и повтором по краю (подмешал бы соседнюю клетку). Поэтому настройки задаёт код, а не галочки в
/// инспекторе: галочку легко сбить.
/// </summary>
public class MountainAtlasImport : AssetPostprocessor
{
    public const string AtlasAssetPath = "Assets/Resources/Mountains/mountain-atlas.png";

    void OnPreprocessTexture()
    {
        if (assetPath != AtlasAssetPath) return;
        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = false;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = false;
        importer.mipmapEnabled = true;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Trilinear;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.maxTextureSize = 2048;
        importer.isReadable = false;
    }
}
