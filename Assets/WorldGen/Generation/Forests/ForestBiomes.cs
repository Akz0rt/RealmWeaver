namespace WorldGen.Generation.Forests
{
    /// <summary>
    /// Тип леса. Номера — те, что в техзадании (docs/forest-mountains-spec.md, «Параметры леса»,
    /// массив types по порядку с единицы): они уйдут в канал R текстуры карты, и шейдер знает тип
    /// именно по номеру. Поэтому 3 (осенний) и 5 (мрачный) ПРОПУЩЕНЫ, а не сдвинуты: эти типы пока
    /// не рисуются (решение ДМ 2026-12-11), но место за ними держится.
    /// </summary>
    public enum ForestKind : byte
    {
        None = 0,
        Leaf = 1,     // лиственный
        Pine = 2,     // хвойный
        Jungle = 4,   // джунгли
    }

    /// <summary>
    /// Какой лес растёт на клетке. Отдельного поля «тип леса» у клетки НЕТ, и это решение ДМ
    /// (2026-12-11), а не недосмотр: лес — это биом, а биом уже хранится в клетке, рисуется кистью
    /// «Биом», сохраняется и откатывается Ctrl+Z. Заведи отдельное поле — и появились бы две правды
    /// о том, лес ли здесь.
    /// </summary>
    public static class ForestBiomes
    {
        /// <summary>Таблица «биом → лес». Четыре нижние строки — решение ДМ 2026-12-11; лесотундра
        /// без леса намеренно: она редкая, сплошной полог там смотрелся бы неверно.</summary>
        public static ForestKind Of(Biome biome)
        {
            switch (biome)
            {
                case Biome.Forest:         return ForestKind.Leaf;
                case Biome.Taiga:          return ForestKind.Pine;
                case Biome.TropicalForest: return ForestKind.Jungle;
                case Biome.ConiferForest:  return ForestKind.Pine;
                case Biome.RainForest:     return ForestKind.Jungle;
                case Biome.WarmForest:     return ForestKind.Leaf;
                default:                   return ForestKind.None;
            }
        }

        /// <summary>Лес клетки. На воде леса нет при любом биоме. Обычно у воды и биом водный
        /// (RecomputeBiome ставит Ocean/Lake), но признак воды меняется и без пересчёта биома —
        /// например, когда море пересчитывается по связности; ТЗ требует «не вода» отдельно.</summary>
        public static ForestKind Of(VoronoiCell cell)
        {
            if (cell == null || cell.EffectiveIsOcean || cell.EffectiveIsLake) return ForestKind.None;
            return Of(cell.Biome);
        }
    }
}
