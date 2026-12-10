using System;
using UnityEngine;
using WorldGen.PlayerPrep.Data;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>Шаг мастера «9 шагов». Строит своё содержимое в теле рамки при каждой перестройке.</summary>
    public interface IWizardStep
    {
        void Build(Transform body, WizardContext ctx);
    }

    /// <summary>Что рамка даёт шагу: персонажа, справочник и три услуги.</summary>
    public class WizardContext
    {
        public CharacterFile File;
        public RulesData Rules;
        /// <summary>Перестроить текущий шаг и рамку (полоса, «Далее», «Осталось выбрать»).</summary>
        public Action Rebuild;
        /// <summary>Перестроить только рамку (полосу шагов, «Осталось выбрать», «Далее»), не трогая тело.
        /// Для полей ввода: пересборка тела при уходе фокуса съедала бы клик по «Далее».</summary>
        public Action RefreshFrame;
        /// <summary>(заголовок, текст, подпись кнопки «да», onYes) — вопрос перед необратимым.
        /// Кнопка подписывается по делу: «Сменить класс», а не «Да».</summary>
        public Action<string, string, string, Action> Confirm;
        /// <summary>(заголовок, текст) — сообщение с одной кнопкой «Ок» (ошибка, предупреждение).</summary>
        public Action<string, string> Tell;
        /// <summary>Перейти на шаг (блоки «Обзора»).</summary>
        public Action<int> GoTo;
        public System.Random Rng = new System.Random();
    }
}
