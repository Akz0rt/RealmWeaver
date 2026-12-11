using System;
using System.Collections.Generic;
using WorldGen.Generation;
using WorldGen.Generation.Forests;

namespace MountainHarness
{
    /// <summary>
    /// Проверки арки лесов, шаг 1: тип леса берётся из биома клетки (решение ДМ 2026-12-11).
    /// Каждая проверка названа вместе с мутантом, которого обязана ловить.
    /// </summary>
    static partial class Program
    {
        static void ForestChecks()
        {
            Console.WriteLine("Леса, шаг 1 — тип леса из биома:");
            ForestTableMatchesDecision();
            ForestNeverOnWater();
            ForestKindsKeepSpecNumbers();
        }

        /// <summary>Таблица ДМ: семь лесистых биомов, лесотундра без леса, остальные без леса.
        /// Мутанты: «хвойный лес → нет леса», «лесотундра → хвойный».</summary>
        static void ForestTableMatchesDecision()
        {
            var want = new Dictionary<Biome, ForestKind>
            {
                [Biome.Forest] = ForestKind.Leaf,
                [Biome.WarmForest] = ForestKind.Leaf,
                [Biome.Taiga] = ForestKind.Pine,
                [Biome.ConiferForest] = ForestKind.Pine,
                [Biome.TropicalForest] = ForestKind.Jungle,
                [Biome.RainForest] = ForestKind.Jungle,
            };
            var wrong = new List<string>();
            foreach (Biome b in Enum.GetValues(typeof(Biome)))
            {
                var expected = want.TryGetValue(b, out var k) ? k : ForestKind.None;
                var got = ForestBiomes.Of(b);
                if (got != expected) wrong.Add($"{b}: {got} вместо {expected}");
            }
            Check("лес: таблица «биом → лес» как решил ДМ (лесотундра без леса)", wrong.Count == 0, string.Join("; ", wrong));
        }

        /// <summary>Клетка с лесным биомом, но под водой — без леса; та же клетка, принудительно
        /// сушей, — с лесом. Мутанты: «вода не проверяется» (первые две строки), «любое
        /// переопределение воды гасит лес» (третья).</summary>
        static void ForestNeverOnWater()
        {
            VoronoiCell Cell(WaterOverrideType water) => new VoronoiCell { Biome = Biome.Forest, WaterOverride = water, IsOcean = false };
            var lake = ForestBiomes.Of(Cell(WaterOverrideType.ForceLake));
            var ocean = ForestBiomes.Of(Cell(WaterOverrideType.ForceOcean));
            var land = ForestBiomes.Of(Cell(WaterOverrideType.ForceLand));
            var plain = ForestBiomes.Of(Cell(WaterOverrideType.None));
            Check("лес: на воде леса нет даже при лесном биоме, на суше — есть",
                  lake == ForestKind.None && ocean == ForestKind.None && land == ForestKind.Leaf && plain == ForestKind.Leaf,
                  $"озеро {lake}, море {ocean}, суша {land}, без правки {plain}");
        }

        /// <summary>Номер типа уходит в канал текстуры, и шейдер узнаёт тип по нему — номера обязаны
        /// совпадать с ТЗ (1 лиственный, 2 хвойный, 4 джунгли). И у каждого типа, который выдаёт
        /// таблица, должен быть вид — иначе слою нечем его красить. Мутанты: «джунгли = 3»,
        /// «вида джунглей нет», «цвета лиственного и хвойного перепутаны».</summary>
        static void ForestKindsKeepSpecNumbers()
        {
            bool numbers = (int)ForestKind.Leaf == 1 && (int)ForestKind.Pine == 2 && (int)ForestKind.Jungle == 4;
            var p = ForestParams.Default;
            var missing = new List<string>();
            foreach (Biome b in Enum.GetValues(typeof(Biome)))
            {
                var k = ForestBiomes.Of(b);
                if (k != ForestKind.None && p.Look(k) == null) missing.Add($"{k} (из {b})");
            }
            var leaf = p.Look(ForestKind.Leaf);
            bool colors = leaf != null && leaf.FillR == 0x86 && leaf.FillG == 0xa0 && leaf.FillB == 0x5a
                          && p.Look(ForestKind.Pine)?.FillR == 0x55 && p.Look(ForestKind.Pine)?.FillG == 0x76;
            Check("лес: номера типов как в ТЗ, у каждого типа есть вид и свои краски",
                  numbers && missing.Count == 0 && colors && p.Look(ForestKind.None) == null,
                  $"номера {(numbers ? "ок" : "сдвинуты")}, без вида: {string.Join(", ", missing)}, краски {(colors ? "ок" : "не те")}");
        }
    }
}
