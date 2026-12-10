using UnityEditor;
using UnityEngine;
using WorldGen.Rendering.Mountains;

/// <summary>
/// Горы v2 (шаг 3), только редактор.
///
/// 1. Настройки импорта атласа. Атлас — не картинка, а данные: в каналах лежат покрытие, расстояния
///    и пороги. Обычный импорт испортил бы их трижды — переводом из sRGB (сдвинул бы числа),
///    сжатием (размазал бы расстояния) и повтором по краю (подмешал бы соседнюю клетку).
///    Поэтому настройки задаёт код, а не галочки в инспекторе: галочку легко сбить.
///
/// 2. Временный переключатель «старые / новые горы» — для сравнения глазами и для профайлера.
///    Уходит на шаге 4 вместе со старым путём.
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

[InitializeOnLoad]
public static class MountainPathMenu
{
    const string Key = "RealmWeaver.Mountains.LegacyPath";
    const string Item = "RealmWeaver/Горы: старый путь";

    static MountainPathMenu()
    {
        MountainLayer.LegacyPath = EditorPrefs.GetBool(Key, false);
    }

    [MenuItem(Item)]
    static void Toggle()
    {
        MountainLayer.LegacyPath = !MountainLayer.LegacyPath;
        EditorPrefs.SetBool(Key, MountainLayer.LegacyPath);
        foreach (var layer in Object.FindObjectsByType<MountainLayer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            layer.PathChanged();
    }

    [MenuItem(Item, true)]
    static bool ToggleCheck()
    {
        Menu.SetChecked(Item, MountainLayer.LegacyPath);
        return true;
    }
}
