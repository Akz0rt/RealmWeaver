using UnityEngine;
using WorldGen.Rendering.Theme;

namespace WorldGen.PlayerPrep.Rendering.Wizard
{
    /// <summary>ЭТАП 2: шаги, которых ещё нет. Удаляется на этапе 3.</summary>
    public class StepPlaceholder : IWizardStep
    {
        public void Build(Transform body, WizardContext ctx)
        {
            var card = SoftUi.Card(body, ThemeRole.Panel2);
            SoftUi.Paragraph(card, "Этот шаг появится в следующем этапе. Пока его можно пройти старым мастером.");
        }
    }
}
