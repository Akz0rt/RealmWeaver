using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGen.Generation.Mountains;
using WorldGen.Rendering.MapRaster;
using Vec2 = System.Numerics.Vector2;

namespace WorldGen.Rendering.Mountains
{
    /// <summary>
    /// Слой гор: показывает то, что выросло из рельефа.
    ///
    /// Устройство простое: слой не хранит НИЧЕГО. Источник гор — рельеф (решение ДМ 2026-08-14):
    /// горами считаются клетки карты, у которых высота дотянула до MountainElevation, а рисунок —
    /// их декорация. Отсюда даром достаются слияние и разрезание массивов (это соседство клеток),
    /// подрезка по воде, отмена (обычная отмена правки клеток) и открытие проекта (клетки и так в
    /// файле).
    ///
    /// Манера рисования — тушь (§13): объём держит линия, тело красится цветом карты под ним.
    ///
    /// ПОЧЕМУ ЧИСЛА ТУШИ НЕ ТЕ, ЧТО ДМ ВЫБРАЛ В БРАУЗЕРЕ. Там линия рисовалась по каждому из
    /// восемнадцати колец и темнела от нахлёста сама: «чернота 0,61» на экране давала куда более
    /// чёрную линию, чем 0,61 непрозрачности. Здесь линия кладётся ОДИН раз — нахлёста нет, и то же
    /// число дало бы вдвое светлее. Числа подобраны по замеру доли тёмных точек на том самом снимке,
    /// который ДМ прислал: у него 4.9 % пикселей темнее 110, и столько же выходит при жирности
    /// 0,55·R и черноте 0,95. Совпадение проверено и картинкой, и числом.
    ///
    /// ТРИ МЕСТА, ГДЕ СЛОЙ МОГ БЫ ЗАВИСНУТЬ, и что с ними сделано.
    /// 1. Счёт геометрии — в фоне, как и раньше.
    /// 2. Сборка меша была НА ГЛАВНОМ потоке. Теперь массивы вершин собираются там же, в фоне, а
    ///    на главном остаётся одна заливка в Mesh: обращаться к живому движку из фона нельзя, а
    ///    складывать Vector3 в список — можно.
    /// 3. Отмена пересчитывала ВСЕ массивы заново. Теперь посчитанное лежит в кэше по массивам:
    ///    ключ — набор клеток куска, и пересчитывается только тот кусок, чей набор изменился. Отмена
    ///    мазка трогает один-два массива из десятков.
    /// </summary>
    public class MountainLayer : MonoBehaviour
    {
        [Header("Источник")]
        [Tooltip("Если не назначено — ищется на этом же объекте.")]
        public WorldMapRenderer mapRenderer;

        [Header("Слой")]
        [Tooltip("Высота слоя над плоскостью карты. Берег 0.3, превью реки 0.45.")]
        public float layerY = 0.6f;
        [Tooltip("Показывать ли слой.")]
        public bool visible = true;
        [Tooltip("Горы только по суше (решение ДМ). Снять — можно рисовать и по воде.")]
        public bool onlyOnLand = true;

        // ЧИСЕЛ ВИДА ЗДЕСЬ БОЛЬШЕ НЕТ — ни полей, ни ползунков (решение ДМ 15 августа 2026).
        //
        // Размер горы, высота, острота, зубчатость, сглаживание контура, жирность линии, чернота,
        // крошка, свет — всё это постоянные: геометрические в MountainSettings, числа туши в
        // MountainInk. Причина не в чистоте, а в двух подряд заходах ДМ со снимками: вид на карте
        // расходился с выбранным в превью, и оба раза виновата была не формула, а ЧИСЛО, лежавшее в
        // сцене. Поле, которое видно, рано или поздно оказывается сдвинутым; поле, которого нет,
        // сдвинуть нечем.
        //
        // Мёртвые ключи прежних полей (mountainRadius, penWidth, sharp, crestWidth, inkColor и
        // прочие) Unity при загрузке сцены просто пропустит — но из SampleScene.unity они вычищены,
        // чтобы никто не принял их за действующие.

        const string ContainerName = "СлойГор";

        /// <summary>Высота, с которой клетка считается ГОРОЙ. То же число, по которому
        /// LandformClassifier отделяет Mountains от Hills, — специально одно, чтобы «группа рельефа»
        /// и «что нарисовано» не разъехались.</summary>
        public const float MountainElevation = 0.5f;

        /// <summary>Временный переключатель шага 3: true — прежние горы (контуры, заливка, линия),
        /// false — горы v2 (расстановка по полю расстояний + атлас). Ставит его пункт меню
        /// редактора «RealmWeaver → Горы: старый путь»; в сборке всегда v2. Уходит на шаге 4.</summary>
        public static bool LegacyPath;

        const string AtlasShader = "WorldGen/MountainAtlas";
        const string AtlasResource = "Mountains/mountain-atlas";

        Material atlasMaterial;
        Texture2D atlasTexture;

        Transform container;
        Material material;
        MeshFilter body;

        List<MountainShape> lastShapes;      // последний рисунок — чтобы пересобирать меш без счёта
        readonly MountainMeshData meshData = new MountainMeshData();
        Task<Batch> pending;
        bool queued;                 // правка пришла, пока считали: пересчитать сразу после
        MapPaletteTheme computingTheme;   // палитра, с которой ушёл в фон текущий счёт
        float rebuildAt = -1f;

        // Кэш посчитанных массивов: ключ — набор клеток куска. Пересчитывается только изменившееся.
        readonly Dictionary<ulong, List<MountainShape>> cache = new Dictionary<ulong, List<MountainShape>>();
        string cacheSignature;

        /// <summary>Итог одного пересчёта: и геометрия, и готовые массивы меша.</summary>
        sealed class Batch
        {
            // Горы v2: сам ответ лежит в движке (MountainWorld.DirtyTiles); Reset — новая карта.
            public bool V2;
            public bool Reset;

            public List<MountainShape> Shapes;
            public MountainMeshData Data;
            public Dictionary<ulong, List<MountainShape>> Cache;
        }

        /// <summary>Один связный кусок гор: набор многоугольников клеток и ключ этого набора.</summary>
        struct Massif
        {
            public ulong Key;
            public List<IReadOnlyList<Vec2>> Polygons;
        }

        // ── что рисовать: массивы из клеток карты ───────────────────────────────────────────────

        /// <summary>
        /// Снимок массивов на главном потоке: список многоугольников клеток по каждому связному
        /// куску. Именно снимок, а не ссылки на клетки, — считать будут в фоне, а клетки правит
        /// кисть.
        ///
        /// Заодно считается КЛЮЧ куска — свёртка номеров его клеток, не зависящая от порядка. По
        /// нему кусок узнаётся в кэше: отмена мазка меняет набор клеток одного-двух кусков, а
        /// остальные достаются готовыми. Раньше отмена пересчитывала всё и на большой карте
        /// подвисала.
        /// </summary>
        List<Massif> SnapshotMassifs()
        {
            var result = new List<Massif>();
            var renderer = Renderer();
            var cells = renderer != null ? renderer.Cells : null;
            if (cells == null || cells.Count == 0) return result;

            // Карту «номер → клетка» НЕ строим свою: она уже есть у рендера и живёт ровно столько
            // же (cellById пересчитывается вместе с клетками). Свой словарь на двадцать тысяч
            // клеток заводился на КАЖДЫЙ счёт, а под кистью счёт идёт непрерывно — это был чистый
            // мусор на главном потоке, то есть заминки.
            var mountainIds = scratchMountainIds;
            mountainIds.Clear();
            foreach (var cell in cells)
            {
                if (cell.EffectiveIsOcean || cell.EffectiveIsLake) continue;
                if (cell.EffectiveElevation < MountainElevation) continue;
                if (cell.Polygon == null || cell.Polygon.Count < 3) continue;
                mountainIds.Add(cell.Id);
            }
            if (mountainIds.Count == 0) return result;

            foreach (var piece in ReliefMassifs.Split(mountainIds, id => renderer.GetCellById(id)?.NeighborIds))
            {
                var polygons = new List<IReadOnlyList<Vec2>>(piece.Count);
                ulong key = 1469598103934665603ul;
                foreach (int id in piece)
                {
                    var cell = renderer.GetCellById(id);
                    if (cell == null) continue;
                    polygons.Add(cell.Polygon);
                    key ^= Mix((ulong)id);   // XOR — свёртка не зависит от порядка обхода
                }
                if (polygons.Count > 0) result.Add(new Massif { Key = key, Polygons = polygons });
            }
            return result;
        }

        static ulong Mix(ulong v)
        {
            unchecked
            {
                v ^= v >> 33; v *= 0xff51afd7ed558ccdul;
                v ^= v >> 33; v *= 0xc4ceb9fe1a85ec53ul;
                return v ^ (v >> 33);
            }
        }

        public void SetVisible(bool value)
        {
            visible = value;
            if (container != null) container.gameObject.SetActive(value);
        }

        /// <summary>
        /// Пересчёт слоя. В игре уходит в фон, в редакторе считается на месте (там некому забрать
        /// результат).
        ///
        /// ОТБРАСЫВАНИЯ ОТВЕТОВ ПО НОМЕРУ ПОКОЛЕНИЯ ЗДЕСЬ БОЛЬШЕ НЕТ, и это не уборка ради уборки.
        /// Номер завели, когда правка запускала свою задачу и ответы могли прийти не по порядку. С
        /// тех пор счёт стал один за раз (см. ниже), не по порядку прийти нечему — а номер остался и
        /// начал вредить: ЛЮБАЯ правка, пришедшая пока считали, делала ответ «чужим», и он
        /// выбрасывался. Пока ДМ ведёт кисть, правки идут непрерывно, значит выбрасывалось ВСЁ, и
        /// рисунок появлялся только когда рука замирала. Ровно это и мешало показу под кистью.
        /// </summary>
        public void Rebuild()
        {
            EnsureContainer();
            // Отложенный пересчёт (RebuildSoon) больше не нужен — считаем прямо сейчас. Иначе после
            // мазка приходил бы ещё один счёт того же самого, уже посчитанного.
            rebuildAt = -1f;

            // Один пересчёт за раз. Без этого каждая правка запускала свою фоновую задачу, старые
            // продолжали считать уже никому не нужный ответ, и на большом массиве (замер: полторы
            // секунды на четыреста шестьдесят гор) их набиралось столько, что они занимали все ядра
            // — приложение начинало заикаться именно тогда, когда ДМ ведёт кисть. Теперь опоздавшая
            // правка просто помечает «надо ещё раз», и следующий счёт стартует по завершении
            // текущего, уже по свежему снимку.
            if (Application.isPlaying && pending != null) { queued = true; return; }
            queued = false;
            StartCompute();
        }

        void StartCompute()
        {
            if (!LegacyPath) { StartComputeV2(); return; }
            var snapshot = SnapshotMassifs();
            var settings = BuildSettings();
            var style = Style();
            // Какой палитрой красим ИМЕННО этот счёт. Нужно потому, что краски уезжают в фон вместе
            // со стилем, а палитру ДМ волен сменить, пока считается: без этого слой доложил бы, что
            // покрашен новой палитрой, будучи покрашен старой (см. Apply).
            computingTheme = Theme();
            string signature = GeometrySignature();
            if (signature != cacheSignature) { cache.Clear(); cacheSignature = signature; }
            var known = new Dictionary<ulong, List<MountainShape>>(cache);

            if (!Application.isPlaying)
            {
                pending = null;
                Apply(Compute(snapshot, settings, style, known, NextBuffer()));
                return;
            }

            var buffer = NextBuffer();
            pending = Task.Run(() => Compute(snapshot, settings, style, known, buffer));
        }

        /// <summary>
        /// Буфер под массивы меша для очередного счёта. Их ДВА, и они чередуются.
        ///
        /// Раньше здесь стояло `new MountainMeshData()` на каждый счёт — и это сводило на нет всю
        /// бережливость самого класса («Clear вместо new», см. его же комментарий). Списки у большой
        /// карты вырастают в десятки мегабайт, а за один мазок счётов набегают десятки: получалась
        /// прямая дорога к сборке мусора посреди мазка, то есть к тем самым заминкам. Замер на
        /// стране 480×480: пять раскладок в переиспользуемые списки — 180 мс и ни одной сборки
        /// мусора, в свежие — 305 мс и три сборки нулевого поколения.
        ///
        /// Почему два, а не один. Один был бы безопасен и сегодня: заливка в меш идёт синхронно
        /// внутри Apply, и следующий счёт стартует уже после неё. Но это совпадение, а не правило, —
        /// сделай кто-нибудь заливку отложенной, и общий список порвался бы посередине. Второй
        /// буфер стоит ничего и снимает вопрос.
        /// </summary>
        MountainMeshData NextBuffer()
        {
            bufferFlip = !bufferFlip;
            var buffer = bufferFlip ? bufferA : bufferB;
            return buffer;
        }

        readonly MountainMeshData bufferA = new MountainMeshData();
        readonly MountainMeshData bufferB = new MountainMeshData();
        bool bufferFlip;

        /// <summary>Список горных клеток. Переиспользуется по той же причине, что и буферы меша:
        /// он живёт ровно до конца снимка, а заводился на каждый счёт.</summary>
        readonly List<int> scratchMountainIds = new List<int>();

        /// <summary>Просит пересчёт «попозже». Нужен ползункам: ДМ ведёт ползунок, значение меняется
        /// на каждый пиксель, а полный пересчёт стоит десятки миллисекунд — считать столько раз
        /// незачем. Каждый новый вызов отодвигает срок, поэтому считается один раз, когда ползунок
        /// замер.</summary>
        public void RebuildSoon(float delay = 0.2f)
        {
            // Вне игры Update не тикает — отложенный пересчёт там просто не наступил бы никогда.
            if (!Application.isPlaying) { Rebuild(); return; }
            rebuildAt = Time.realtimeSinceStartup + Mathf.Max(0f, delay);
        }

        void Update()
        {
            if (rebuildAt > 0f && Time.realtimeSinceStartup >= rebuildAt)
            {
                rebuildAt = -1f;
                Rebuild();
            }

            if (fullAt > 0f && pending == null && !queued && !LegacyPath && Time.realtimeSinceStartup >= fullAt)
            {
                fullAt = -1f;
                StartComputeV2(forceFull: true);
            }

            if (pending == null || !pending.IsCompleted) return;

            var finished = pending;
            pending = null;

            if (finished.IsFaulted)
            {
                // Без этого исключение в чистом слое выглядит как «слой ничего не рисует» — молча и
                // навсегда.
                Debug.LogError($"[Горы] Счёт слоя сорвался: {finished.Exception?.GetBaseException()}");
                return;
            }
            // Ответ берём ВСЕГДА, даже если правки уже успели уйти вперёд. Он посчитан по снимку,
            // сделанному честно, и отстать может самое большее на одну правку — а следом за ним тут
            // же стартует счёт по свежему снимку (queued ниже). Показ, отставший на мазок-другой,
            // глазу незаметен; показ, которого нет вовсе, — это и была болезнь.
            //
            // И ещё: именно Apply кладёт в кэш посчитанные массивы. Выброшенный ответ уносил кэш с
            // собой, и следующий счёт начинал с нуля — то есть выброс стоил не только показа, но и
            // вчетверо-впятеро большей цены каждого следующего счёта.
            if (!finished.IsCanceled) Apply(finished.Result);

            // Правки, пришедшие пока считали, ждали своей очереди — теперь их черёд.
            if (queued) { queued = false; StartCompute(); }
        }

        /// <summary>
        /// Считается ЦЕЛИКОМ без обращений к живому движку — за этим и держится чистый слой, и
        /// поэтому же это можно звать из фона. Vector3 и Color32 здесь только складываются в
        /// списки: они обычные структуры.
        /// </summary>
        static Batch Compute(List<Massif> massifs, MountainSettings settings, MountainPaintStyle style,
                             Dictionary<ulong, List<MountainShape>> known, MountainMeshData buffer)
        {
            var shapes = new List<MountainShape>();
            var fresh = new Dictionary<ulong, List<MountainShape>>(massifs.Count);

            foreach (var massif in massifs)
            {
                if (fresh.ContainsKey(massif.Key)) continue;   // два куска с одним набором клеток — один и тот же

                if (!known.TryGetValue(massif.Key, out var piece))
                {
                    piece = new List<MountainShape>();
                    // Шаг сетки берётся по горе: кисти, по чьей ширине его раньше подбирали, у
                    // массива из клеток нет вовсе.
                    float cell = MountainMask.ChooseCell(settings.Radius, settings.Radius);
                    var mask = MountainMask.FromPolygons(massif.Polygons, cell);
                    if (mask != null)
                    {
                        mask.Smooth(Mathf.RoundToInt(MountainSettings.MaskSmoothing / mask.Cell));
                        // Подрезка по суше — ПОСЛЕ сглаживания: иначе сглаживание вернуло бы массу
                        // за кромку воды, и хребет снова полез бы в море.
                        if (settings.IsLand != null) mask.ClipToLand(settings.IsLand);
                        piece.AddRange(MountainGeometry.BuildFromMask(mask, settings, out _));
                    }
                }
                fresh[massif.Key] = piece;
                shapes.AddRange(piece);
            }

            // Порядок маляра — ОБЩИЙ: гора южного массива обязана закрывать гору северного, даже
            // если они разные. Поэтому сортировка идёт после склейки всех кусков, а не внутри.
            MountainGeometry.SortForPainting(shapes);
            MountainMeshBuilder.BuildData(buffer, shapes, style, settings.Profile(), settings.Radius);
            return new Batch { Shapes = shapes, Data = buffer, Cache = fresh };
        }

        void Apply(Batch batch)
        {
            if (batch == null) return;
            if (batch.V2) { ApplyV2(batch); return; }
            if (!LegacyPath) return;   // опоздавший ответ прежнего пути после переключения
            lastShapes = batch.Shapes;
            if (batch.Cache != null)
            {
                cache.Clear();
                foreach (var pair in batch.Cache) cache[pair.Key] = pair.Value;
            }

            EnsureContainer();
            if (body == null) return;
            MountainMeshBuilder.Upload(body.sharedMesh, batch.Data);

            // Пришедший из фона рисунок покрашен палитрой, какая была на СТАРТЕ счёта. Говорим об
            // этом честно и тут же спрашиваем, не сменилась ли она за это время: смена палитры
            // перекрашивает по lastShapes, и без этих двух строк ответ, приехавший следом, вернул бы
            // прежние тона — да ещё и уверил бы слой, что всё в порядке. Окно было и раньше, но
            // узкое; со счётом под кистью оно открыто почти всё время мазка.
            paintedWith = computingTheme;
            RepaintIfPaletteChanged();
        }

        /// <summary>
        /// Перекрасить, НЕ пересчитывая геометрию. Числа туши — дело стиля, а полный счёт большого
        /// массива стоит четверть секунды: ползунок черноты иначе дёргался бы вместо того, чтобы
        /// ехать. Сборка массивов меша при этом всё равно нужна, но она в разы дешевле счёта.
        /// </summary>
        public void Repaint()
        {
            if (!LegacyPath) { PaintAtlasMaterial(); return; }
            if (lastShapes == null || lastShapes.Count == 0) return;
            EnsureContainer();
            if (body == null) return;

            var settings = BuildSettings();
            MountainMeshBuilder.BuildData(meshData, lastShapes, Style(), settings.Profile(), settings.Radius);
            MountainMeshBuilder.Upload(body.sharedMesh, meshData);
        }

        /// <summary>Палитра, которой покрашен нынешний рисунок. Чтобы перекрашивать РОВНО при её
        /// смене, а не на каждой перепечке карты.</summary>
        MapPaletteTheme? paintedWith;

        /// <summary>
        /// Перекрасить, если ДМ сменил палитру карты, — иначе не делать ничего.
        ///
        /// Нужно потому, что с 17 августа тело залито тонами ПАЛИТРЫ (MtnL/MtnS), а палитра
        /// применяется перепечкой карты, до которой слою гор дела нет: высота клеток от неё не
        /// меняется, пересчёта никто не просит, и горы остались бы в тонах прежней палитры до
        /// первой правки рельефа. Тушь этой болезнью не болела — у неё своя чернота.
        ///
        /// Сравнение с прошлой палитрой здесь не для красоты: перепечка идёт и от смены режима
        /// показа, и от правок, а перекраска большой карты стоит сборки всех массивов меша.
        /// </summary>
        public void RepaintIfPaletteChanged()
        {
            var theme = Theme();
            if (paintedWith.HasValue && paintedWith.Value == theme) return;
            paintedWith = theme;
            Repaint();
        }

        /// <summary>Сколько всего вышло в последнем рисунке — чтобы можно было сказать вслух, во что
        /// он обошёлся, и заметить, что крошка упёрлась в потолок.</summary>
        public string LastCost()
        {
            if (!LegacyPath) return world == null ? "горы v2: ещё не считались"
                : $"горы v2: гор {world.MountainCount}, тайлов {world.TileCount}, последний пересчёт {(world.LastWasLocal ? "под кистью" : "полный")}";
            var data = meshData;
            return $"гор {data.Mountains}, вершин {data.Verts.Count}, треугольников {data.Tris.Count / 3}, "
                 + $"крошки {data.GritMarks}{(data.GritCapped ? " (упёрлась в потолок)" : "")}";
        }

        /// <summary>
        /// Стиль на один пересчёт. Собирается на ГЛАВНОМ потоке, и это существенно: и краски палитры,
        /// и признак линейного пространства — вопросы к живому движку, а раскладка идёт в фоне.
        ///
        /// Заливка берёт горные тона ПАЛИТРЫ КАРТЫ (MtnL светлый, MtnS теневой), поэтому горы
        /// остаются в тон своей карте на любой из палитр. Тушь, наоборот, от палитры не зависит
        /// вовсе — у неё своя чернота (см. MountainPaintStyle.DefaultInk).
        /// </summary>
        MountainPaintStyle Style() => new MountainPaintStyle
        {
            Ink = MountainPaintStyle.ForVertex(MountainPaintStyle.DefaultInk),
            FillLight = MapPalette.GetSlotColor(Theme(), PaletteSlot.MtnL),
            FillDark = MapPalette.GetSlotColor(Theme(), PaletteSlot.MtnS),
            LinearVertex = MountainPaintStyle.IsLinear,
            OnLand = onlyOnLand ? Renderer()?.BuildLandProbe() : null,
            TierCount = MountainSettings.Tiers,
            LayerY = layerY,
        };

        /// <summary>Настройки для одного пересчёта. Признак суши берётся СНИМКОМ здесь, на главном
        /// потоке: считать будут в фоне, а спрашивать живую карту оттуда нельзя.</summary>
        MountainSettings BuildSettings() => new MountainSettings
        {
            IsLand = onlyOnLand ? Renderer()?.BuildLandProbe() : null,
        };

        /// <summary>
        /// Отпечаток настроек, от которых зависит ГЕОМЕТРИЯ. Кэш массивов держится на нём: сдвинул
        /// ДМ радиус — весь кэш недействителен, потому что от радиуса зависит и маска, и оси, и
        /// звенья. Числа туши сюда не входят намеренно: они меняют только краску, и пересчитывать
        /// ради них нечего.
        ///
        /// Признак суши в отпечаток не попадает, и это оговорка, а не недосмотр: правка воды идёт
        /// через LandChanged, который роняет снимок и просит пересчёт, а вот КЭШ он не роняет.
        /// Поэтому воду учитываем отдельным номером снимка.
        /// </summary>
        string GeometrySignature() => $"{onlyOnLand}|{LandStamp()}";

        /// <summary>Номер снимка суши. Меняется вместе с водой, поэтому кэш массивов от неё зависит
        /// честно, без сравнения самих снимков.</summary>
        int landStamp;
        public void LandSnapshotChanged() => landStamp++;
        int LandStamp() => landStamp;

        // ── горы v2: весь мир сразу, пересчёт под кистью (MountainWorld) ───────────────────────

        /// <summary>Переключатель «старые / новые горы» сменился: сносим слой целиком и считаем
        /// заново. Зовёт пункт меню редактора.</summary>
        public void PathChanged()
        {
            if (container != null) KillContainer(container);
            container = null; body = null;
            tileFilters = null;
            cache.Clear(); cacheSignature = null; lastShapes = null;
            worldCells = null; worldLandSignature = null;
            Rebuild();
        }

        // Движок трогает только фоновый счёт, а между счётами — Apply на главном потоке: счёт всегда
        // один за раз (pending), поэтому делить его не с кем.
        MountainWorld world;
        object worldCells;          // список клеток, по которому построен растр: другой — новая карта
        int worldCellCount;
        object worldFirstPolygon, worldLastPolygon;
        float worldMapHeight;
        string worldLandSignature;
        bool[] inputSnapshot;       // флаги «клетка — гора»: пишет главный поток, копирует фон
        bool[] waterSnapshot;       // флаги «клетка — вода»: по ним движок замечает отвоёванную сушу
        MeshFilter[] tileFilters;
        readonly Batch worldBatch = new Batch { V2 = true };
        float fullAt = -1f;         // когда рука замерла — полный пересчёт и тихая замена

        /// <summary>Сколько ждать после последнего мазка до полного пересчёта.</summary>
        const float SettleDelay = 0.4f;

        /// <summary>Кисть отпущена (WorldMapRenderer.EndBrushStroke): берег допечён сглаженным —
        /// полный пересчёт гор сразу, с перечитанной сушей, вместо ожидания паузы.</summary>
        public void StrokeEnded()
        {
            if (LegacyPath) return;
            if (!Application.isPlaying) { Rebuild(); return; }
            fullAt = Time.realtimeSinceStartup;
        }

        void StartComputeV2(bool forceFull = false)
        {
            var renderer = Renderer();
            var cells = renderer != null ? renderer.Cells : null;
            if (cells == null || cells.Count == 0) return;

            // Новая карта — новый растр клеток. Многоугольники собираются только тут: при мазке
            // главный поток отдаёт одни флаги (раньше — многоугольники всех горных клеток).
            // Список клеток рендер может и переиспользовать (очистил и заполнил заново) — поэтому
            // сверяются ещё и сами многоугольники по краям списка.
            bool reset = !ReferenceEquals(cells, worldCells) || cells.Count != worldCellCount
                         || !ReferenceEquals(cells[0].Polygon, worldFirstPolygon)
                         || !ReferenceEquals(cells[cells.Count - 1].Polygon, worldLastPolygon)
                         || renderer.mapHeight != worldMapHeight || world == null;
            List<IReadOnlyList<Vec2>> polygons = null;
            if (reset)
            {
                polygons = new List<IReadOnlyList<Vec2>>(cells.Count);
                for (int i = 0; i < cells.Count; i++) polygons.Add(cells[i].Polygon);
                worldCells = cells; worldCellCount = cells.Count; worldMapHeight = renderer.mapHeight;
                worldFirstPolygon = cells[0].Polygon; worldLastPolygon = cells[cells.Count - 1].Polygon;
                world = world ?? new MountainWorld(PlacementParams.Default);
                inputSnapshot = new bool[cells.Count];
                waterSnapshot = new bool[cells.Count];
            }

            string landSignature = GeometrySignature();
            bool landChanged = reset || landSignature != worldLandSignature;
            worldLandSignature = landSignature;
            // Проверка суши — на КАЖДЫЙ пересчёт, а не только по сигналу «суша поменялась»: такого
            // сигнала приложение не шлёт, а кисть гор сама засыпает море сушей. Со снимком,
            // взятым раз навсегда, горы на новой суше срезались как «в воде» (ошибка ДМ
            // 2026-12-11: «рисую горы в океане — выходит голая суша»). Движок перечитывает сушу
            // только вокруг клеток, у которых сменилась вода.
            var isLand = onlyOnLand ? renderer.BuildLandProbe() : null;

            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                waterSnapshot[i] = cell.EffectiveIsOcean || cell.EffectiveIsLake;
                inputSnapshot[i] = !cell.EffectiveIsOcean && !cell.EffectiveIsLake
                                   && cell.EffectiveElevation >= MountainElevation
                                   && cell.Polygon != null && cell.Polygon.Count >= 3;
            }

            float mapHeight = worldMapHeight;
            bool full = forceFull || landChanged || !Application.isPlaying;
            worldBatch.Reset = reset;
            if (!Application.isPlaying)
            {
                pending = null;
                Apply(ComputeWorld(reset, polygons, mapHeight, landChanged, isLand, full));
                return;
            }
            pending = Task.Run(() => ComputeWorld(reset, polygons, mapHeight, landChanged, isLand, full));
        }

        /// <summary>Фон: без обращений к движку Unity и (кроме новой карты) без выделения памяти.</summary>
        Batch ComputeWorld(bool reset, List<IReadOnlyList<Vec2>> polygons, float mapHeight,
                           bool landChanged, System.Func<Vec2, bool> isLand, bool full)
        {
            if (reset) world.Reset(polygons, mapHeight);
            if (landChanged) world.SetLand(isLand);
            System.Array.Copy(inputSnapshot, world.Input, inputSnapshot.Length);
            System.Array.Copy(waterSnapshot, world.WaterInput, waterSnapshot.Length);
            world.Update(full, isLand);
            return worldBatch;
        }

        void ApplyV2(Batch batch)
        {
            if (LegacyPath) return;   // опоздавший ответ после переключения на прежний путь
            EnsureContainer();
            if (container == null || !EnsureAtlasMaterial()) return;

            if (batch.Reset || tileFilters == null || tileFilters.Length != world.TileCount)
            {
                if (tileFilters != null) foreach (var old in tileFilters) KillPiece(old);
                tileFilters = new MeshFilter[world.TileCount];
            }
            foreach (int t in world.DirtyTiles)
            {
                var data = world.Tile(t);
                var filter = tileFilters[t];
                if (filter == null)
                {
                    if (data.Count == 0) continue;
                    filter = tileFilters[t] = Part("Тайл " + t, atlasMaterial);
                }
                UploadQuads(filter.sharedMesh, data);
                filter.gameObject.SetActive(data.Count > 0);
            }
            PaintAtlasMaterial();

            // Под кистью считалось локально — когда рука замрёт, пересчитать целиком (то, что
            // локальный счёт приближает, — T в глубине и каскад отбора у кромки зоны).
            if (world.LastWasLocal && Application.isPlaying) fullAt = Time.realtimeSinceStartup + SettleDelay;
        }

        static readonly VertexAttributeDescriptor[] QuadLayout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 3, 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4, 2),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 3, 3),
        };

        /// <summary>Буферы чистого слоя → меш. System.Numerics.Vector3/4 лежат в памяти так же, как
        /// float3/float4 вершины, поэтому списки уходят в буферы как есть, без перекладывания.</summary>
        static void UploadQuads(Mesh mesh, MountainQuadData d)
        {
            mesh.Clear();
            int n = d.Positions.Count;
            if (n == 0) return;
            mesh.indexFormat = d.NeedsUInt32 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertexBufferParams(n, QuadLayout);
            mesh.SetVertexBufferData(d.Positions, 0, 0, n, 0);
            mesh.SetVertexBufferData(d.Uv0, 0, 0, n, 1);
            mesh.SetVertexBufferData(d.Uv1, 0, 0, n, 2);
            mesh.SetVertexBufferData(d.Uv2, 0, 0, n, 3);
            mesh.SetIndices(d.Indices, MeshTopology.Triangles, 0, false);
            // Рамку задаём сами (как и прежний путь): посчитанная Unity для меша с вершинами в
            // нескольких потоках оказывалась не той, и при приближении массив «выпадал из кадра».
            mesh.bounds = new Bounds(new Vector3((d.BoundsMin.X + d.BoundsMax.X) * 0.5f, (d.BoundsMin.Y + d.BoundsMax.Y) * 0.5f, (d.BoundsMin.Z + d.BoundsMax.Z) * 0.5f),
                                     new Vector3(d.BoundsMax.X - d.BoundsMin.X, d.BoundsMax.Y - d.BoundsMin.Y, d.BoundsMax.Z - d.BoundsMin.Z));
        }

        bool EnsureAtlasMaterial()
        {
            if (atlasMaterial != null) return true;
            var shader = Shader.Find(AtlasShader);
            if (shader == null)
            {
                Debug.LogError($"[Горы] Шейдер '{AtlasShader}' не найден — проверь Project Settings → Graphics → Always Included Shaders.");
                return false;
            }
            if (atlasTexture == null) atlasTexture = Resources.Load<Texture2D>(AtlasResource);
            if (atlasTexture == null)
            {
                Debug.LogError($"[Горы] Атлас 'Resources/{AtlasResource}' не найден — его выпекает Tools/mountain-harness (режим atlas).");
                return false;
            }
            atlasMaterial = new Material(shader) { hideFlags = HideFlags.DontSave, mainTexture = atlasTexture };
            atlasMaterial.SetFloat("_MinInkPx", (float)PlacementParams.MinInkPx);
            return true;
        }

        /// <summary>Палитра у гор v2 — в материале, не в вершинах: смена палитры не пересобирает ни
        /// одного меша. Числа уходят как есть, в sRGB (SetVector не переводит), — смешивает шейдер.</summary>
        void PaintAtlasMaterial()
        {
            if (atlasMaterial == null) return;
            var theme = Theme();
            atlasMaterial.SetVector("_Light", Srgb(MapPalette.GetSlotColor(theme, PaletteSlot.MtnL)));
            atlasMaterial.SetVector("_Dark", Srgb(MapPalette.GetSlotColor(theme, PaletteSlot.MtnS)));
            atlasMaterial.SetVector("_Ink", Srgb(MountainPaintStyle.DefaultInk));
            paintedWith = theme;
        }

        static Vector4 Srgb(Color32 c) => new Vector4(c.r / 255f, c.g / 255f, c.b / 255f, 1f);

        static void KillPiece(MeshFilter filter)
        {
            if (filter == null) return;
            if (filter.sharedMesh != null) Kill(filter.sharedMesh);
            Kill(filter.gameObject);
        }

        // ── хозяйство ───────────────────────────────────────────────────────────────────────────

        void EnsureContainer()
        {
            if (container != null && (body != null || !LegacyPath)) return;

            if (LegacyPath && material == null)
            {
                var shader = Shader.Find("WorldGen/MountainPaint");
                if (shader == null)
                {
                    Debug.LogError("[Горы] Шейдер 'WorldGen/MountainPaint' не найден — проверь, что он в Project Settings → Graphics → Always Included Shaders.");
                    return;
                }
                material = new Material(shader) { hideFlags = HideFlags.DontSave };
            }

            if (container == null)
            {
                var renderer = Renderer();
                Transform parent = renderer != null ? renderer.transform : transform;

                // Пересборка кода в редакторе обнуляет поля компонента, но объекты сцены переживает.
                // Не поискав старый слой, мы завели бы второй поверх первого — и «Убрать всё»
                // чистило бы только новый, а старый так и остался бы висеть на карте.
                var stale = parent.Find(ContainerName);
                if (stale != null) KillContainer(stale);

                var go = new GameObject(ContainerName) { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(parent, false);
                go.SetActive(visible);
                container = go.transform;
                tileFilters = null;   // меши тайлов жили в прежнем слое
            }

            if (LegacyPath) body = body != null ? body : Part("Горы");
        }

        MeshFilter Part(string name) => Part(name, material);

        MeshFilter Part(string name, Material partMaterial)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(container, false);
            var filter = go.AddComponent<MeshFilter>();
            var mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
            // Меш переписывается по многу раз в секунду, пока ДМ ведёт кисть, — просим у движка
            // буфер под частую перезапись, иначе он каждый раз заводит новый.
            mesh.MarkDynamic();
            filter.sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = partMaterial;
            return filter;
        }

        /// <summary>Палитра карты — из неё заливка берёт свои два конца шкалы. Пока карты нет,
        /// годится любая: гор без карты всё равно не бывает.</summary>
        MapPaletteTheme Theme()
        {
            var renderer = Renderer();
            return renderer != null ? renderer.paletteTheme : MapPaletteTheme.ColdTwilight;
        }

        WorldMapRenderer Renderer()
        {
            if (mapRenderer == null) mapRenderer = GetComponent<WorldMapRenderer>();
            return mapRenderer;
        }

        void OnValidate()
        {
            if (container != null) container.gameObject.SetActive(visible);
            // Перекраска, а не пересчёт: правку геометрических чисел в инспекторе всё равно надо
            // подтвердить кнопкой пересчёта, а цвет туши видно сразу и стоит он копейки.
            Repaint();
        }

        void OnDestroy()
        {
            if (container != null) KillContainer(container);
            if (material != null) Kill(material);
            if (atlasMaterial != null) Kill(atlasMaterial);
        }

        /// <summary>Сносит слой вместе с мешами: уничтожение объекта их НЕ забирает, а слой
        /// пересобирается за каждую правку рельефа — иначе в памяти оседают мёртвые меши.</summary>
        static void KillContainer(Transform target)
        {
            foreach (var filter in target.GetComponentsInChildren<MeshFilter>())
                if (filter.sharedMesh != null) Kill(filter.sharedMesh);
            Kill(target.gameObject);
        }

        static void Kill(Object target)
        {
            if (Application.isPlaying) Destroy(target); else DestroyImmediate(target);
        }
    }
}
