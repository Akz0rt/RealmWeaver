using System.Collections.Generic;

namespace WorldGen.PlayerPrep.Data
{
    /// <summary>Справочник правил: только чтение, поставляется со сборкой JSON-файлом.
    /// Данными, а не кодом, по трём причинам: перевод и опечатки правятся без пересборки логики;
    /// другая редакция правил — это второй файл, а не второй код; строка об авторстве живёт прямо
    /// в данных, где её нельзя потерять.</summary>
    public class RulesData
    {
        public string Id;            // "srd-5.2-ru"
        public string Title;
        public string Attribution;   // CC-BY 4.0 — ПОКАЗЫВАЕТСЯ в программе (задача 9)
        public List<RaceDef> Races = new List<RaceDef>();
        public List<ClassDef> Classes = new List<ClassDef>();
        public List<BackgroundDef> Backgrounds = new List<BackgroundDef>();
        public List<FeatDef> Feats = new List<FeatDef>();
        public List<SkillDef> Skills = new List<SkillDef>();
        public List<ItemDef> Items = new List<ItemDef>();
        public List<NameListDef> NameLists = new List<NameListDef>();   // случайные имена по видам
        public List<PresetDef> Presets = new List<PresetDef>();         // «Быстрый старт»: готовые герои
        // Мастер «9 шагов». null законен (чужой справочник) — читать через ChoiceOps.Safe.
        public List<LanguageDef> Languages = new List<LanguageDef>();
        public List<ToolDef> Tools = new List<ToolDef>();
    }

    public class LanguageDef { public string Id, Name, Text; public bool Rare; }

    /// <summary>Инструмент. Group: "artisan" | "gaming" | "music" | "other" — по ней выборы
    /// вида «один игровой набор» перечисляют варианты (ChoiceDef.FromToolGroups).</summary>
    /// <summary>Готовый герой «Быстрого старта». Значения явные (данные, не советы из кода): законность
    /// каждого поставляемого пресета стережёт PresetOpsSelfTests по настоящему справочнику.</summary>
    public class PresetDef
    {
        public string Id, Name, Text;
        public string ClassId, RaceId, BackgroundId;
        public Dictionary<string, int> Abilities = new Dictionary<string, int>();
        public string Plus2, Plus1;
        public List<string> SkillIds = new List<string>();
        public List<string> ExpertiseIds = new List<string>();
        public List<string> Languages = new List<string>();
        public Dictionary<string, List<string>> Choices = new Dictionary<string, List<string>>();
    }

    /// <summary>Имена для кнопки «Случайное» на шаге «Обзор». Свои, без деления по полу.</summary>
    public class NameListDef { public string RaceId; public List<string> Names = new List<string>(); }

    public class ToolDef { public string Id, Name, Group, Text; }

    /// <summary>«Выбор особенности»: боевой стиль, божественный порядок, линия эльфа, навык
    /// «Обострённых чувств»… Один тип на все, потому что мастер показывает их одинаково (карточки
    /// вариантов с советом), а файл хранит одинаково (CharacterFile.Choices[Id]).
    ///
    /// Варианты задаются РОВНО одним способом: явным списком Options, разрядом черт
    /// (FromFeatCategory), списком навыков (FromSkills), группами инструментов (FromToolGroups).
    /// Grants == "skill" без всего этого значит «любой навык» (Человек, «Умелый»).
    /// Grants говорит, ЧТО выбранное даёт персонажу: владение навыком, черту, инструмент; null —
    /// выбор только описательный (линия, порядок), его действие сказано текстом.</summary>
    public class ChoiceDef
    {
        public string Id, Name, Text;
        public int Count = 1;
        public string Grants;
        public List<ChoiceOption> Options = new List<ChoiceOption>();
        public string FromFeatCategory;
        public List<string> FromSkills = new List<string>();
        public List<string> FromToolGroups = new List<string>();
        public string Recommended;
    }

    public class ChoiceOption { public string Id, Name, Text; }

    /// <summary>Стартовый набор по правилам 2024: «A» — вещи + остаток золота, «B» — только золото.</summary>
    public class EquipmentOptionDef
    {
        public string Id;
        public List<string> Items = new List<string>();
        public int Gold;
    }

    public static class ChoiceOps
    {
        public static List<T> Safe<T>(List<T> list) => list ?? new List<T>();

        /// <summary>Все законные варианты выбора, в порядке справочника.</summary>
        public static List<ChoiceOption> OptionsOf(ChoiceDef c, RulesData r)
        {
            var result = new List<ChoiceOption>();
            if (c == null || r == null) return result;
            if (Safe(c.Options).Count > 0) { result.AddRange(c.Options); return result; }
            if (!string.IsNullOrEmpty(c.FromFeatCategory))
            {
                foreach (var f in Safe(r.Feats))
                    if (f.Category == c.FromFeatCategory)
                        result.Add(new ChoiceOption { Id = f.Id, Name = f.Name, Text = f.Text });
                return result;
            }
            if (Safe(c.FromToolGroups).Count > 0)
            {
                foreach (var t in Safe(r.Tools))
                    if (c.FromToolGroups.Contains(t.Group))
                        result.Add(new ChoiceOption { Id = t.Id, Name = t.Name, Text = t.Text });
                return result;
            }
            if (Safe(c.FromSkills).Count > 0)
            {
                foreach (var id in c.FromSkills)
                {
                    var sk = Safe(r.Skills).Find(s => s.Id == id);
                    result.Add(new ChoiceOption { Id = id, Name = sk?.Name ?? id, Text = RulesText.Skill(r, id) });
                }
                return result;
            }
            if (c.Grants == "skill")
                foreach (var sk in Safe(r.Skills))
                    result.Add(new ChoiceOption { Id = sk.Id, Name = sk.Name, Text = RulesText.Skill(r, sk.Id) });
            return result;
        }

        /// <summary>Наборы снаряжения класса: EquipmentOptions, а если их нет (справочник без
        /// данных мастера) — один набор «A» из старого StartingEquipment без золота.</summary>
        public static List<EquipmentOptionDef> EquipmentOptionsOf(ClassDef c)
            => Legacy(c?.EquipmentOptions, c?.StartingEquipment);

        public static List<EquipmentOptionDef> EquipmentOptionsOf(BackgroundDef b)
            => Legacy(b?.EquipmentOptions, b?.Equipment);

        static List<EquipmentOptionDef> Legacy(List<EquipmentOptionDef> options, List<string> legacy)
        {
            if (options != null && options.Count > 0) return options;
            var result = new List<EquipmentOptionDef>();
            if (legacy != null && legacy.Count > 0)
                result.Add(new EquipmentOptionDef { Id = "A", Items = new List<string>(legacy) });
            return result;
        }
    }

    public class RaceDef
    {
        public string Id, Name, Blurb;
        public int Speed;                                   // футов
        public List<FeatureRef> Traits = new List<FeatureRef>();
        // В правилах 2024 виды прибавок к характеристикам НЕ дают. Поле оставлено ради возможного
        // набора данных по правилам 2014; в srd-5.2-ru.json оно везде пустое.
        public List<string> AbilityChoices = new List<string>();
        public int AbilityChoiceCount;
        public string Size;                                  // "small" | "medium" | "small-or-medium"
        public List<string> LanguageIds = new List<string>();
        public List<ChoiceDef> Choices = new List<ChoiceDef>();
    }

    public class ClassDef
    {
        public string Id, Name, Blurb;                      // Blurb — «чем ты занят в бою», одна строка
        public string HitDie;                               // "d8"
        public List<string> SaveProficiencies = new List<string>();
        /// <summary>Ключевая характеристика класса — та, что правила 2024 называют ВСЛУХ (у
        /// некоторых классов их две). Заведена отдельным полем, потому что из спасбросков она НЕ
        /// выводится: у Чародея спасброски Тел+Хар, а первое место принадлежит Харизме; у Монаха
        /// спасброски Сил+Лов, а важнее Ловкость и Мудрость. По ней мастер предлагает раскладку
        /// стандартного набора (WizardOps.SuggestedAssignment).
        ///
        /// ПУСТО — ЗАКОННО: чужой справочник (скажем, по правилам 2014, где такого понятия нет)
        /// не обязан его заполнять, и тогда мастер возвращается к прежнему запасному ходу —
        /// спасброскам. Номера версии у справочника нет, и добавлять его незачем: старый файл без
        /// этого поля читается и работает, только советует хуже.</summary>
        public List<string> PrimaryAbilities = new List<string>();
        public List<string> SkillChoices = new List<string>();
        public int SkillPickCount;
        /// <summary>Старый способ задать набор — без выбора и без золота. Читается как набор «A»,
        /// когда EquipmentOptions пуст (ChoiceOps.EquipmentOptionsOf); оба сразу — ошибка целостности.</summary>
        public List<string> StartingEquipment = new List<string>();
        public string Role;                                 // "martial" | "skirmisher" | "caster" | null
        public string ArmorTraining, WeaponTraining;        // строки для показа
        public List<string> ToolIds = new List<string>();
        public List<ChoiceDef> Choices = new List<ChoiceDef>();   // выборы 1 уровня
        public List<EquipmentOptionDef> EquipmentOptions = new List<EquipmentOptionDef>();
        public List<string> RecommendedSkills = new List<string>();
        public string UnarmoredDefenseAbility;              // null; "con" у Варвара
        /// <summary>КОГДА и СКОЛЬКО раз класс даёт компетентность. Список, а не одна пара
        /// «уровень + сколько», потому что по правилам 2024 компетентность приходит ДВАЖДЫ: Плут
        /// на 1 и 6, Бард на 2 и 9, Следопыт на 2 и 9.
        ///
        /// Пока пара была одна, вторая выдача жила только в тексте умения. Бард 9 уровня должен
        /// иметь компетентность в четырёх навыках; приложение давало отметить два, кнопки
        /// остальных гасило, а «Чего не хватает» считало «2 из 2» и молчало. Игрок читал на своём
        /// же листе текст умения, обещающий ещё два навыка, и вписать их было некуда.
        ///
        /// Сколько навыков ОТКРЫТО персонажу — сумма PickCount по всем выдачам, чей Level не выше
        /// его уровня (ExpertisePicksAt). Пустой список значит «компетентности у класса нет».</summary>
        public List<ExpertiseGrant> ExpertiseGrants = new List<ExpertiseGrant>();

        /// <summary>Из КАКИХ навыков берётся компетентность. ПУСТО — «из любого, которым персонаж
        /// владеет», и это самый частый случай: Плут, Бард и Следопыт по правилам 2024 выбирают из
        /// своих владений без всяких ограничений.
        ///
        /// Заведено ради Волшебника. Его умение «Учёный» (2 уровень) даёт компетентность в одном
        /// навыке ИЗ ШЕСТИ — Магия, История, Медицина, Природа, Расследование, Религия, — а в
        /// списке навыков класса есть ещё и Проницательность. Пока список компетентности строился
        /// из всех выбранных навыков, Волшебник, взявший Проницательность, ставил компетентность на
        /// неё, и лист показывал +4 там, где правила дают +2. Ограничение живёт ДАННЫМИ, а не
        /// условием «если класс — Волшебник»: второй справочник со своим списком не должен
        /// требовать правки кода.
        ///
        /// Список сужает ВЛАДЕНИЕ, а не список навыков класса: годным считается навык, которым
        /// персонаж владеет, — хоть от класса, хоть от предыстории (SheetMath.ExpertiseEligibleIds).
        /// Волшебник с предысторией «Мудрец» ставит компетентность на её Магию и Историю, потому что
        /// обе названы здесь, и не ставит на Проницательность, потому что её здесь нет.
        ///
        /// Каждый идентификатор обязан лежать и в SkillChoices — это стережёт RulesIntegrity, и
        /// стережёт как ОПЕЧАТКУ: см. CheckClassExpertiseChoices, там же сказано, почему правило
        /// шире необходимого и чей это вопрос.</summary>
        public List<string> ExpertiseChoices = new List<string>();

        /// <summary>Даёт ли класс ставить компетентность именно на этот навык. Пустой (и, из-за
        /// Newtonsoft, возможно null) список значит «на любой» — см. ExpertiseChoices.
        ///
        /// Страж от null стоит ЗДЕСЬ, а не у зовущих: их четверо (лист, мастер, целостность,
        /// смена класса), и забытая проверка в одном из них уронила бы экран на чужом
        /// справочнике с «"ExpertiseChoices": null».</summary>
        public bool AllowsExpertiseIn(string skillId)
        {
            var allowed = ExpertiseChoices;
            return allowed == null || allowed.Count == 0 || allowed.Contains(skillId);
        }

        /// <summary>Даёт ли класс компетентность вообще. Отдельный вопрос от «сколько открыто
        /// сейчас»: Бард 1 уровня компетентности ещё не имеет, но класс её даёт, и снимать её при
        /// смене класса на Барда было бы неправильно.</summary>
        public bool HasExpertise()
        {
            return ExpertiseGrants != null && ExpertiseGrants.Count > 0;
        }

        /// <summary>Сколько навыков компетентности ОТКРЫТО персонажу такого-то уровня: сумма по
        /// всем выдачам, чей уровень уже взят. Бард 2 уровня — два, Бард 9 — четыре.
        ///
        /// Стражи от null стоят здесь, а не у семерых зовущих (лист, мастер трижды, план,
        /// целостность, смена класса): чужой справочник с «"ExpertiseGrants": null» иначе ронял бы
        /// экран, а забытая проверка в одном из семи мест видна не была бы.</summary>
        public int ExpertisePicksAt(int level)
        {
            if (ExpertiseGrants == null) return 0;
            int total = 0;
            foreach (var g in ExpertiseGrants)
                if (g != null && g.Level <= level) total += g.PickCount;
            return total;
        }

        /// <summary>Сколько компетентности приходит РОВНО на этом уровне — для панели «что
        /// предстоит выбрать» при повышении. Не то же, что ExpertisePicksAt: там накопленное
        /// с начала, здесь прибавка одного уровня.</summary>
        public int ExpertisePicksGrantedAt(int level)
        {
            if (ExpertiseGrants == null) return 0;
            int total = 0;
            foreach (var g in ExpertiseGrants)
                if (g != null && g.Level == level) total += g.PickCount;
            return total;
        }
        /// <summary>Магия договора Колдуна. Его ячейки живут не по общей таблице: их мало, все они
        /// ОДНОГО круга, и круг этот с уровнем переезжает выше — на 1-м уровне ячейка 1 круга, на
        /// 3-м две ячейки 2 круга, и так далее. В девяти числах SpellSlots это выражается честно
        /// (нули везде, кроме одной позиции), но нарушает общее правило «ячейки круг за кругом не
        /// убывают»: первый круг у Колдуна на третьем уровне обнуляется.
        ///
        /// Поэтому флаг ЯВНЫЙ, а не выведенный из формы таблицы («в строке один ненулевой круг»).
        /// Выведенный флаг молча снимал бы охрану с полного заклинателя, у которого опечатка
        /// обнулила нижние круги, — то есть был бы ровно тем «зелёным от отсутствия», против
        /// которого написан весь RulesIntegrity. Взамен общей проверки Колдуна стережёт своя,
        /// более строгая: круг один, число ячеек не убывает, круг не понижается.
        ///
        /// ЧТО ФЛАГ НЕ ВЫРАЖАЕТ: возврат ячеек уже после Короткого отдыха. Это сказано словами в
        /// умении «Магия договора» — числами такое не записывается.</summary>
        public bool PactMagic;
        public List<ClassLevel> Levels = new List<ClassLevel>();   // ровно 1..20
        public List<SubclassDef> Subclasses = new List<SubclassDef>();
    }

    /// <summary>Одна выдача компетентности: на каком уровне и сколько навыков разом.</summary>
    public class ExpertiseGrant
    {
        public int Level;
        public int PickCount;
    }

    /// <summary>Подкласс. В SRD 5.2 у каждого класса ровно один, но список — потому что своя
    /// вторая редакция данных или доморощенный подкласс не должны требовать правки кода.</summary>
    public class SubclassDef
    {
        public string Id, Name, Text;
        public List<SubclassLevel> Levels = new List<SubclassLevel>();
    }

    public class SubclassLevel
    {
        public int Level;
        public List<FeatureRef> Features = new List<FeatureRef>();
    }

    public class ClassLevel
    {
        public int Level;
        public List<FeatureRef> Features = new List<FeatureRef>();
        public string Choice;        // null | "subclass" | "asi"  (см. Global Constraints)
        public int[] SpellSlots;     // null у неколдующих; иначе ровно 9 чисел
    }

    public class BackgroundDef
    {
        public string Id, Name, Text;
        // Правила 2024: игрок кладёт +2/+1 либо +1/+1/+1 в пределах этих трёх характеристик.
        public List<string> AbilityChoices = new List<string>();   // ровно 3 идентификатора
        public string OriginFeatId;                                // ФИКСИРОВАН, игрок не выбирает
        public List<string> SkillIds = new List<string>();         // ровно 2
        public List<string> Equipment = new List<string>();     // старый способ, см. ClassDef.StartingEquipment
        public List<string> ToolIds = new List<string>();
        public List<ChoiceDef> Choices = new List<ChoiceDef>();
        public List<EquipmentOptionDef> EquipmentOptions = new List<EquipmentOptionDef>();
    }

    public class FeatDef
    {
        public string Id, Name, Text;
        public string Category;      // "origin" | "general" | "fighting-style" | "epic-boon"
    }

    public class SkillDef
    {
        public string Id, Name, Text;
        public string AbilityId;     // одна из шести строк
    }

    public class ItemDef
    {
        public string Id, Name;
        public string Kind;          // "armor" | "shield" | "weapon" | "gear"
        public int ArmorBase;        // 0 у не-доспехов
        public int MaxDexBonus;      // -1 = не ограничен; 2 у среднего; 0 у тяжёлого
        public string Text;          // подсказка мастера: что это и зачем
    }

    public class FeatureRef
    {
        public string Id, Name, Text;
    }
}
