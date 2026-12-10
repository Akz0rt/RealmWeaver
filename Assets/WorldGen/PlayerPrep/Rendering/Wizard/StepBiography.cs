using System;
using UnityEngine;
using UnityEngine.UI;
using WorldGen.Notes.Rendering;
using WorldGen.PlayerPrep.Data;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг 8 «Биография» (необязательный): мировоззрение, портрет, внешность, характер, история.
    /// Поля пишут в файл по onEndEdit и НЕ перестраивают шаг — пересборка убила бы каретку.</summary>
    public class StepBiography : IWizardStep
    {
        static readonly (string id, string name, string hint)[] Alignments =
        {
            ("lg", "Законопослушный добрый", "Держит слово и защищает слабых по правилам."),
            ("ng", "Нейтральный добрый", "Помогает, как может, не оглядываясь ни на закон, ни на свободу."),
            ("cg", "Хаотичный добрый", "Делает добро по велению сердца, правила ему не указ."),
            ("ln", "Законопослушный нейтральный", "Верен порядку, закону или кодексу превыше всего."),
            ("n", "Нейтральный", "Не встаёт ни на чью сторону, живёт своим умом."),
            ("cn", "Хаотичный нейтральный", "Ценит свою свободу больше всего остального."),
            ("le", "Законопослушный злой", "Берёт своё, прикрываясь правилами и порядком."),
            ("ne", "Нейтральный злой", "Делает то, что ему выгодно, без жалости."),
            ("ce", "Хаотичный злой", "Жесток и непредсказуем, не терпит никаких рамок."),
        };

        public void Build(Transform body, WizardContext ctx)
        {
            var f = ctx.File;
            SoftUi.Paragraph(body, "Всё здесь можно пропустить и вписать позже прямо в лист.");

            SoftUi.Title(body, "Мировоззрение", SoftMetrics.BodySize + 2);
            var grid = new GameObject("Alignment", typeof(RectTransform)).transform;
            grid.SetParent(body, false);
            var g = grid.gameObject.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(220f, 30f);
            g.spacing = new Vector2(6f, 6f);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = 3;
            foreach (var (id, name, hint) in Alignments)
            {
                string a = id;
                SoftUi.Hint(SoftUi.Pill(grid, name, f.Alignment == a, () => { f.Alignment = f.Alignment == a ? null : a; ctx.Rebuild(); }), hint);
            }
            SoftUi.Pill(body, "Не выбрано", string.IsNullOrEmpty(f.Alignment), () => { f.Alignment = null; ctx.Rebuild(); });

            BuildPortrait(body, ctx);

            SoftUi.Title(body, "Внешность", SoftMetrics.BodySize + 2);
            var ap = f.Appearance ?? (f.Appearance = new Appearance());
            Text(body, "Возраст", ap.Age, "например, 27", v => ap.Age = v);
            Text(body, "Рост", ap.Height, "например, 175 см", v => ap.Height = v);
            Text(body, "Вес", ap.Weight, "например, 70 кг", v => ap.Weight = v);
            Text(body, "Глаза", ap.Eyes, "например, серые", v => ap.Eyes = v);
            Text(body, "Волосы", ap.Hair, "например, рыжие, коротко стриженные", v => ap.Hair = v);
            Text(body, "Кожа", ap.Skin, "например, загорелая, шрам на щеке", v => ap.Skin = v);
            Text(body, "Описание", ap.Description, "Как тебя видят со стороны: осанка, одежда, привычки.", v => ap.Description = v, true);

            SoftUi.Title(body, "Характер", SoftMetrics.BodySize + 2);
            var p = f.Personality ?? (f.Personality = new Personality());
            Text(body, "Черты", p.Traits, "например: «Шучу, когда страшно»", v => p.Traits = v, true);
            Text(body, "Идеалы", p.Ideals, "например: «Каждый заслуживает второго шанса»", v => p.Ideals = v, true);
            Text(body, "Привязанности", p.Bonds, "например: «Сестра, которую я ищу»", v => p.Bonds = v, true);
            Text(body, "Слабости", p.Flaws, "например: «Не могу пройти мимо азартной игры»", v => p.Flaws = v, true);

            SoftUi.Title(body, "История", SoftMetrics.BodySize + 2);
            var story = SoftUi.Field(body, f.Backstory, multiline: true, placeholder: "Откуда ты, что случилось до первого приключения, зачем ты в пути.");
            SoftUi.LayoutOf(story.gameObject).preferredHeight = SoftMetrics.ControlHeight * 5f;
            story.onEndEdit.AddListener(v => f.Backstory = v);
        }

        static void Text(Transform body, string label, string value, string placeholder, Action<string> set, bool multiline = false)
        {
            SoftUi.FieldLabel(body, label);
            var field = SoftUi.Field(body, value, multiline, placeholder);
            field.onEndEdit.AddListener(v => set(v));
        }

        static void BuildPortrait(Transform body, WizardContext ctx)
        {
            var f = ctx.File;
            SoftUi.Title(body, "Портрет", SoftMetrics.BodySize + 2);
            var row = new GameObject("PortraitRow", typeof(RectTransform)).transform;
            row.SetParent(body, false);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 12f;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;

            var pic = new GameObject("Portrait", typeof(RectTransform)).transform;
            pic.SetParent(row, false);
            var le = SoftUi.LayoutOf(pic.gameObject);
            le.minWidth = le.preferredWidth = 112f;
            le.minHeight = le.preferredHeight = 112f;
            var raw = pic.gameObject.AddComponent<RawImage>();
            raw.raycastTarget = false;
            var tex = Load(f.Portrait);
            if (tex != null)
            {
                raw.texture = tex;
                raw.color = Color.white;
                pic.gameObject.AddComponent<OwnedTexture>().Texture = tex;
            }
            else ThemeService.Tag(raw, ThemeRole.Panel2);

            var actions = new GameObject("Actions", typeof(RectTransform)).transform;
            actions.SetParent(row, false);
            var v = actions.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = 6f;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = false; v.childForceExpandHeight = false;
            SoftUi.Button(actions, "Загрузить…", () => Pick(ctx));
            if (f.Portrait != null && f.Portrait.Length > 0)
                SoftUi.Button(actions, "Убрать", () => { f.Portrait = null; ctx.Rebuild(); });
            SoftUi.Label(actions, "Любая картинка; уменьшится до 512 точек.", SoftMetrics.SmallSize, ThemeRole.Mut);
        }

        static void Pick(WizardContext ctx)
        {
            try
            {
                var bytes = PortraitImport.PickAndDownscale();
                // Отменённый диалог отдаёт null: «ничего не менять», а не «убрать».
                if (bytes == null || bytes.Length == 0) return;
                ctx.File.Portrait = bytes;
                ctx.Rebuild();
            }
            catch (Exception ex)
            {
                ConfirmDialog.ShowInfo(SoftUi.Font, "Не удалось загрузить портрет", ex.Message);
            }
        }

        static Texture2D Load(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            var tex = new Texture2D(2, 2);
            if (tex.LoadImage(bytes)) return tex;
            UnityEngine.Object.Destroy(tex);
            return null;
        }

        /// <summary>Текстура превью умирает вместе с картинкой: шаг перестраивается на каждый клик.</summary>
        class OwnedTexture : MonoBehaviour
        {
            public Texture2D Texture;
            void OnDestroy() { if (Texture != null) Destroy(Texture); }
        }
    }
}
