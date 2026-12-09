using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering
{
    /// <summary>Главный экран приложения. Строит свой интерфейс в Awake, поэтому сцена Home.unity
    /// содержит ровно один объект с этим компонентом — сцена без содержимого не конфликтует при
    /// слиянии, а работа над ней идёт в двух ветках параллельно.</summary>
    public class HomeScreenController : MonoBehaviour
    {
        void Awake()
        {
            DemolishForRebuild();

            var canvasGO = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            if (Object.FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
                new GameObject("EventSystem",
                    typeof(UnityEngine.EventSystems.EventSystem),
                    typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));

            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(canvasGO.transform, false);
            var bgRt = bg.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero; bgRt.offsetMax = Vector2.zero;
            ThemeService.Tag(bg.GetComponent<Image>(), ThemeRole.Bg);

            // Одна карточка по центру (макет A-v2): высота по содержимому, ширина постоянная.
            var card = SoftUi.Card(canvasGO.transform);
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(320f, 0f);
            card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var t = card.transform;

            SoftUi.Title(t, "RealmWeaver", 26).alignment = TextAnchor.MiddleCenter;
            // «Играть» — главное действие экрана, поэтому золото, но пока выключено: игрового поля нет.
            SoftUi.SetEnabled(SoftUi.Button(t, "Играть · скоро", null, SoftButtonKind.Primary), false);
            SoftUi.FieldLabel(t, "Подготовка");
            SoftUi.Button(t, "Для игрока", () => SceneManager.LoadScene("PlayerPrep"));
            SoftUi.Button(t, "Для ДМ", () => SceneManager.LoadScene("SampleScene"));

            EnsureUpdateChecker();
        }

        /// <summary>Проверка обновлений живёт на СТАРТОВОМ пути, а не в конструкторе ДМ.
        ///
        /// UpdateChecker — обычный MonoBehaviour, он работает, только пока загружена сцена, в которой
        /// лежит. Лежал он в SampleScene, и пока та была сценой номер 0, обновления искались при каждом
        /// запуске. Эта арка поставила нулевой сценой Home — и путь «Подготовка для игрока» перестал
        /// проходить мимо проверки ВООБЩЕ: игрок не узнавал бы о новой версии никогда, а ДМ — только
        /// зайдя в конструктор. Для первой сборки, которую увидят игроки, это дорого вдвойне: этот
        /// компонент — единственный канал доставки всех следующих версий.
        ///
        /// Компонент ставится кодом, а не в сцене: он самодостаточен («add to any GameObject, no
        /// Inspector wiring needed»), а сцена Home.unity намеренно держится пустой, чтобы не
        /// конфликтовать при слиянии двух веток. В SampleScene свой экземпляр остаётся — вторым он не
        /// станет, эта сцена выгружается при переходе.
        ///
        /// Проверка на уже существующий нужна из-за пересборки скриптов в режиме Play: Awake зовётся
        /// заново на том же объекте, а DemolishForRebuild сносит только ДЕТЕЙ, компонент же висит на
        /// самом объекте и переживает снос.</summary>
        void EnsureUpdateChecker()
        {
            if (Object.FindFirstObjectByType<WorldGen.Update.UpdateChecker>() != null) return;
            gameObject.AddComponent<WorldGen.Update.UpdateChecker>();
        }

        /// <summary>Сносит то, что этот же Awake построил в ПРОШЛЫЙ раз. Пересборка скриптов в режиме Play
        /// (Unity пересобирает, когда окну возвращают фокус — обычный alt-tab) заново зовёт Awake на уже
        /// существующем компоненте, а весь экран строится здесь цепочкой new GameObject(...). Без сноса
        /// холстов ScreenSpaceOverlay становится два, оба с sortingOrder 0, и сверху может лечь СТАРЫЙ — с
        /// непрозрачным фоном и стёртыми перезагрузкой обработчиками кнопок: главный экран выглядит
        /// правильно и не отвечает ни на одно нажатие.
        ///
        /// DestroyImmediate, а не Destroy: Destroy откладывается до конца кадра, и старый «Canvas» ещё кадр
        /// остаётся ребёнком, отвечает на Transform.Find и читается как не-null, пока строится второй с тем
        /// же именем. В Awake DestroyImmediate разрешён. Тот же приём — в WorkspaceBuilder.DemolishForRebuild
        /// и ProjectMenuBar.DemolishForRebuild. На холодном запуске цикл пустой: в Home.unity у объекта с
        /// этим компонентом детей нет.</summary>
        void DemolishForRebuild()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
                DestroyImmediate(transform.GetChild(i).gameObject);
        }
    }
}
