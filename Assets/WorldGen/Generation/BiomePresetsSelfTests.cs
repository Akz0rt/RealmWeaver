using System.Collections.Generic;
using UnityEngine;

namespace WorldGen.Generation
{
    /// <summary>
    /// Стенд на список «готовых» биомов: он и матрица обязаны сходиться.
    ///
    /// Отдельным файлом от BiomeSelfTests намеренно. Тот тянет за собой пол-генерации (клетки,
    /// вода, температурное поле) и потому живёт только в редакторе; этот зависит ровно от
    /// BiomeMatrix и перечисления Biome — и оттого его гоняет офлайновый стенд
    /// (Tools/f2-harness, `dotnet run -- selftests`), то есть он падает ДО того, как ДМ откроет
    /// Unity.
    /// </summary>
    public class BiomePresetsSelfTests : MonoBehaviour
    {
        /// <summary>У панели инструментов два пути к одной величине — щёлкнуть готовое имя или
        /// ткнуть в клетку матрицы, — и оба обязаны вести в одну клетку. Кнопка готового биома,
        /// которого в матрице нет, молча исчезает из ряда: панель пропускает такое имя.
        ///
        /// Мутанты, которых этот тест убивает:
        ///  • имя в Presets, которого в матрице нет (Ocean, Lake, Beach или выдуманное макетом
        ///    «Болото») — RepresentativeClimate вернёт null;
        ///  • перестановка осей в Get (тепло ↔ влага) — обратный проход вернёт другой биом для
        ///    несимметричных пар: Пустыня стоит в (жарко × сухо), Ледники в (лёд × мокро), и при
        ///    перестановке каждая уезжает на место другой;
        ///  • дубль в списке — два одинаковых имени в одном ряду.</summary>
        [ContextMenu("Self-Test: Biome Presets")]
        public void SelfTestBiomePresets()
        {
            bool ok = true;
            ok &= BiomeMatrix.Presets.Length == 8;

            var seen = new HashSet<Biome>();
            foreach (var preset in BiomeMatrix.Presets)
            {
                ok &= seen.Add(preset);                       // без повторов
                var cell = BiomeMatrix.RepresentativeClimate(preset);
                ok &= cell.HasValue;                          // имя обязано найтись в матрице
                if (!cell.HasValue) continue;
                // И клетка обязана вести обратно к тому же имени: это ловит перестановку осей,
                // от которой одно только «нашлось» не спасает.
                ok &= BiomeMatrix.Get(cell.Value.t, cell.Value.m) == preset;
            }
            Debug.Log(ok ? "Self-Test Biome Presets: PASS" : "Self-Test Biome Presets: FAIL");
        }
    }
}
