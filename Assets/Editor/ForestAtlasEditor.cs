using UnityEditor;

/// <summary>
/// Леса, только редактор: настройки импорта атласа деревьев. В отличие от атласа гор это
/// обычная цветная картинка (sRGB, прозрачность), но настройки всё равно задаёт код: сжатие
/// размыло бы тушь, а повтор по краю подмешал бы соседнее дерево.
/// </summary>
public class ForestAtlasImport : AssetPostprocessor
{
    public const string AtlasAssetPath = "Assets/Resources/Forests/forest-trees.png";

    void OnPreprocessTexture()
    {
        if (assetPath != AtlasAssetPath) return;
        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = true;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
        importer.filterMode = UnityEngine.FilterMode.Trilinear;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.maxTextureSize = 2048;
        importer.isReadable = false;
    }
}
