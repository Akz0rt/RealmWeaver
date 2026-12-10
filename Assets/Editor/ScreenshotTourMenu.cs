using UnityEditor;
using WorldGen.DebugTools;

/// <summary>Меню запуска тура скриншотов (см. WorldGen.DebugTools.ScreenshotTour). Работает только в
/// режиме игры; окно Game лучше поставить на 1920×1080.</summary>
public static class ScreenshotTourMenu
{
    [MenuItem("RealmWeaver/Тур скриншотов/Всё")]
    static void All() => ScreenshotTour.Run(true, true);

    [MenuItem("RealmWeaver/Тур скриншотов/Только игрок")]
    static void Player() => ScreenshotTour.Run(true, false);

    [MenuItem("RealmWeaver/Тур скриншотов/Только ДМ")]
    static void Dm() => ScreenshotTour.Run(false, true);

    [MenuItem("RealmWeaver/Тур скриншотов/Всё", true)]
    [MenuItem("RealmWeaver/Тур скриншотов/Только игрок", true)]
    [MenuItem("RealmWeaver/Тур скриншотов/Только ДМ", true)]
    static bool Valid() => EditorApplication.isPlaying;
}
