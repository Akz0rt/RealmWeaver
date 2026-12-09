using Newtonsoft.Json;

namespace WorldGen.PlayerPrep.Data
{
    public class CharacterFormatException : System.Exception
    {
        public CharacterFormatException(string message) : base(message) { }
    }

    /// <summary>Чтение и запись .dndchar. Версия формата — СВОЯ, не связанная с .dndproj: иначе
    /// каждая арка мастера двигала бы версию файлов игроков.</summary>
    public static class CharacterSerializer
    {
        public const int CurrentFormatVersion = 2;

        static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Include
        };

        public static string ToJson(CharacterFile file)
        {
            file.FormatVersion = CurrentFormatVersion;
            return JsonConvert.SerializeObject(file, Settings);
        }

        public static CharacterFile FromJson(string json)
        {
            var file = JsonConvert.DeserializeObject<CharacterFile>(json, Settings);
            if (file == null) throw new CharacterFormatException("файл не разобрался как лист персонажа");
            if (file.FormatVersion > CurrentFormatVersion)
                throw new CharacterFormatException(
                    $"файл сохранён более новой версией программы (формат {file.FormatVersion}, "
                    + $"эта программа знает {CurrentFormatVersion})");
            Normalize(file);
            return file;
        }

        /// <summary>«: null» в файле (руками правленном или чужом) превращается в пустую коллекцию
        /// ЗДЕСЬ, один раз: иначе каждый из читателей — лист, мастер, план — должен был бы помнить
        /// свою проверку на null. Снаряжение НЕ пересобирается: файл v1 открывается как был.</summary>
        static void Normalize(CharacterFile f)
        {
            f.Choices ??= new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>();
            f.Languages ??= new System.Collections.Generic.List<string>();
            f.EquipmentChoice ??= new System.Collections.Generic.Dictionary<string, string>();
            f.RolledValues ??= new System.Collections.Generic.List<int>();
            f.Appearance ??= new Appearance();
            f.Personality ??= new Personality();
        }
    }
}
