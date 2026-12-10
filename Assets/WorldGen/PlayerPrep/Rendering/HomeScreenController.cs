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
            // Главный экран (Main, 1440 → 1920 × 1.333): слева тёмная половина с эмблемой и названием,
            // справа «Играть · скоро» и две карточки подготовки.
            BuildBrandHalf(canvasGO.transform);
            BuildChoices(canvasGO.transform);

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
        const float BrandWidth = 826f;

        void BuildBrandHalf(Transform root)
        {
            var half = new GameObject("Brand", typeof(RectTransform), typeof(Image));
            half.transform.SetParent(root, false);
            var hr = (RectTransform)half.transform;
            hr.anchorMin = new Vector2(0f, 0f); hr.anchorMax = new Vector2(0f, 1f); hr.pivot = new Vector2(0f, 0.5f);
            hr.sizeDelta = new Vector2(BrandWidth, 0f); hr.anchoredPosition = Vector2.zero;
            ThemeService.Tag(half.GetComponent<Image>(), ThemeRole.Spine);

            var col = new GameObject("Column", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            col.transform.SetParent(half.transform, false);
            var cr = (RectTransform)col.transform;
            cr.anchorMin = new Vector2(0f, 0.5f); cr.anchorMax = new Vector2(1f, 0.5f); cr.pivot = new Vector2(0f, 0.5f);
            cr.offsetMin = new Vector2(96f, 0f); cr.offsetMax = new Vector2(-96f, 0f);
            var v = col.GetComponent<VerticalLayoutGroup>();
            v.spacing = 18f;
            v.childAlignment = TextAnchor.MiddleLeft;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = false; v.childForceExpandHeight = false;
            col.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Эмблема — PNG, снятый с logo/RealmWeaver-emblem-<тема>.svg (Unity без пакета SVG не читает);
            // своя на каждую тему, меняется вместе с темой.
            var emblemGO = new GameObject("Emblem", typeof(RectTransform), typeof(RawImage));
            emblemGO.transform.SetParent(col.transform, false);
            emblem = emblemGO.GetComponent<RawImage>();
            emblem.raycastTarget = false;
            var ele = emblemGO.AddComponent<LayoutElement>();
            ele.preferredWidth = ele.minWidth = 200f;
            ele.preferredHeight = ele.minHeight = 200f;
            ApplyEmblem();
            ThemeService.ThemeChanged += ApplyEmblem;

            // 84 px макета × 1.333 = 112 — но наш шрифт шире макетного и вылезал за половину (тур): 92
            var title = SoftUi.Label(col.transform, "RealmWeaver", 92, ThemeRole.SpineText, bold: true);
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            SoftUi.LayoutOf(title.gameObject).preferredHeight = 100f;
            var sub = SoftUi.Label(col.transform,
                "Мир, заметки и персонажи для ведущего и игроков D&D 5e по правилам 2024 года.", 23, ThemeRole.SpineMuted);
            SoftUi.LayoutOf(sub.gameObject).preferredWidth = 560f;
            var gap = new GameObject("Gap", typeof(RectTransform), typeof(LayoutElement));
            gap.transform.SetParent(col.transform, false);
            gap.GetComponent<LayoutElement>().preferredHeight = 12f;
            SoftUi.Label(col.transform, "Версия " + Application.version + " · Свод правил: SRD 5.2", 17, ThemeRole.SpineMuted);
        }

        RawImage emblem;

        void ApplyEmblem()
        {
            if (emblem == null) return;
            var cur = ThemeService.Current;
            string key = cur == Theme.Kartograf ? "kartograf" : cur == Theme.Night ? "night" : "grimoire";
            emblem.texture = Resources.Load<Texture2D>("Logo/emblem-" + key);
            emblem.enabled = emblem.texture != null;
        }

        void OnDestroy() => ThemeService.ThemeChanged -= ApplyEmblem;

        void BuildChoices(Transform root)
        {
            var area = new GameObject("Choices", typeof(RectTransform));
            area.transform.SetParent(root, false);
            var ar = (RectTransform)area.transform;
            ar.anchorMin = new Vector2(0f, 0f); ar.anchorMax = new Vector2(1f, 1f);
            ar.offsetMin = new Vector2(BrandWidth + 128f, 0f); ar.offsetMax = new Vector2(-128f, 0f);

            var col = new GameObject("Column", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            col.transform.SetParent(area.transform, false);
            var cr = (RectTransform)col.transform;
            cr.anchorMin = new Vector2(0f, 0.5f); cr.anchorMax = new Vector2(0f, 0.5f); cr.pivot = new Vector2(0f, 0.5f);
            cr.sizeDelta = new Vector2(746f, 0f);
            var v = col.GetComponent<VerticalLayoutGroup>();
            v.spacing = 37f;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            col.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var play = SoftUi.ChoiceCard(col.transform, "Играть", "Игровой стол: сеть, токены, туман войны",
                false, null, badge: "скоро", disabled: true);
            Enlarge(play, 35, 19, 110f);

            var divider = new GameObject("Prep", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            divider.transform.SetParent(col.transform, false);
            var dh = divider.GetComponent<HorizontalLayoutGroup>();
            dh.spacing = 18f; dh.childAlignment = TextAnchor.MiddleLeft;
            dh.childControlWidth = true; dh.childControlHeight = true;
            dh.childForceExpandWidth = false; dh.childForceExpandHeight = false;
            var prep = SoftUi.Label(divider.transform, "Подготовка", 27, ThemeRole.Mut, bold: true);
            prep.horizontalOverflow = HorizontalWrapMode.Overflow;
            var line = new GameObject("Line", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            line.transform.SetParent(divider.transform, false);
            var lle = line.GetComponent<LayoutElement>();
            lle.flexibleWidth = 1f; lle.preferredHeight = 1f;
            line.GetComponent<Image>().raycastTarget = false;
            ThemeService.Tag(line.GetComponent<Image>(), ThemeRole.Border);

            var pair = new GameObject("Pair", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            pair.transform.SetParent(col.transform, false);
            var ph = pair.GetComponent<HorizontalLayoutGroup>();
            ph.spacing = 21f;
            ph.childControlWidth = true; ph.childControlHeight = true;
            ph.childForceExpandWidth = true; ph.childForceExpandHeight = true;

            var player = SoftUi.ChoiceCard(pair.transform, "Для игрока", "Создать персонажа или открыть лист",
                false, () => SceneManager.LoadScene("PlayerPrep"), band: ThemeRole.GroupCaster);
            Enlarge(player, 35, 19, 266f);
            var dm = SoftUi.ChoiceCard(pair.transform, "Для ДМ", "Мир, карта, заметки и места",
                false, () => SceneManager.LoadScene("SampleScene"), band: ThemeRole.Accent);
            Enlarge(dm, 35, 19, 266f);
        }

        /// <summary>Карточка выбора крупнее обычной (Main): заголовок 35, подпись 19, отступ 29.</summary>
        static void Enlarge(Button card, int titleSize, int subSize, float minHeight)
        {
            var texts = card.GetComponentsInChildren<Text>(true);
            if (texts.Length > 0) texts[0].fontSize = titleSize;
            if (texts.Length > 1) texts[texts.Length - 1].fontSize = subSize;
            var v = card.GetComponent<VerticalLayoutGroup>();
            if (v != null) { v.padding = new RectOffset(29, 29, v.padding.top + 19, 29); v.spacing = 10f; }
            SoftUi.LayoutOf(card.gameObject).minHeight = minHeight;
        }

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
