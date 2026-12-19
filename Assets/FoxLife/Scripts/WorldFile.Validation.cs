using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using UnityEngine;

namespace FoxLife
{
    public static partial class WorldFile
    {
        [Serializable]
        public class Checksums
        {
            public string height, zone, ground, plants, build, town, town_items, geometry, foliage, townGeometry;
        }

        sealed class Map
        {
            public WorldJson manifest;
            public short[] heights;
            public byte[] zones;
            public byte[][] ground;
            public IslandFoliage.Plant[][] plants;
            public string townJson;
            public SaveGame town;
            public Geometry geometry;
            public FoliageGeometry.Data foliage;
            public TownScene.Data townScene;
            public Voxelizer.BakedGrid[] townGrids;
        }

        static string ManifestHash(string dir) => Sha256(File.ReadAllBytes(Path.Combine(dir, "world.json")));

        public static Checksums ComputeChecksums(string dir)
        {
            string Hash(string file) => Sha256(File.ReadAllBytes(Path.Combine(dir, file)));
            return new Checksums
            {
                height = Hash("height.bin"), zone = Hash("zone.bin"), ground = Hash("ground.bin"),
                plants = Hash("plants.bin"), build = Hash("build.bin"), town = Hash("town.foxtown"),
                town_items = Hash("town_items.json"), geometry = Hash(GeometryFile), foliage = Hash(FoliageFile), townGeometry = Hash(TownScene.FileName)
            };
        }

        static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        static Map ReadMap(string dir, string manifestHash, bool upgrade = false)
        {
            using var benchValidation = BenchProbe.Measure(BenchStage.MapValidation);
            string file = "world.json";
            try
            {
                var d = new WorldJson();
                string manifest = DecodeText(Read("world.json", manifestHash));
                JsonUtility.FromJsonOverwrite(manifest, d);
                if (upgrade) Require(d.version >= 4 && d.version <= Version,
                    $"Для миграции нужна карта формата 4–{Version}.");
                ValidateManifest(d, upgrade ? d.version : Version);
                var layers = new List<string>();
                foreach (var field in typeof(WorldJson).GetFields())
                    if (typeof(IList).IsAssignableFrom(field.FieldType)) layers.Add(field.Name);
                RequireJsonLayers(manifest, layers);
                var h = d.sha256;
                var m = new Map { manifest = d, heights = new short[HW * HH] };
                if (d.version >= HouseGeometryVersion)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    m.geometry = ReadGeometry(Read(GeometryFile, h.geometry), d);
                    Debug.Log($"FoxLife: ВОКСЕЛИ проверено {m.geometry.parts.Length} частей, " +
                        $"{m.geometry.bytes.Length} Б сжатых данных, {watch.Elapsed.TotalMilliseconds:0.0} мс.");
                }

                var heights = InflateExact(Read("height.bin", h.height), m.heights.Length * sizeof(short));
                Buffer.BlockCopy(heights, 0, m.heights, 0, heights.Length);
                m.zones = InflateExact(Read("zone.bin", h.zone), ZW * ZH);
                foreach (byte zone in m.zones)
                    Require(zone <= (byte)Zone.Birchwood, "Неизвестный номер зоны.");
                m.ground = ReadGround(Read("ground.bin", h.ground));
                byte[] packedPlants = Read("plants.bin", h.plants);
                m.plants = ReadPackedPlants(packedPlants, d.plants);
                if (d.version >= FoliageVersion)
                {
                    m.foliage = FoliageGeometry.Read(Read(FoliageFile, h.foliage));
                    FoliageGeometry.ValidatePlants(m.foliage, (x, z) => m.plants[x + z * IslandFoliage.TilesX], packedPlants);
                }

                const int cells = Island.W * Island.H * 4;
                var footprint = InflateExact(Read("build.bin", h.build), cells * 6);
                int sites = d.sites.Count + d.valleyProps.Count;
                for (int i = 0; i < cells * 2; i += 2)
                {
                    int code = footprint[i] | (footprint[i + 1] << 8);
                    if (code != 0)
                    {
                        // Старший бит отмечает пересечение, младшие хранят номер места с единицы.
                        int site = code & 0x7FFF;
                        Require(site > 0 && site <= sites, "След постройки ссылается на отсутствующее место.");
                        short low = BitConverter.ToInt16(footprint, i + cells * 2);
                        short high = BitConverter.ToInt16(footprint, i + cells * 4);
                        Require(high >= low, "В следе постройки верхняя отметка ниже нижней.");
                    }
                }

                if (d.version >= 17) m.townScene = ReadTownScene(Read(TownScene.FileName, h.townGeometry), out m.townGrids);
                m.townJson = DecodeText(Read("town.foxtown", h.town));
                var town = ValidateTown(m.townJson, d); m.town = town;
                ValidateTownItems(DecodeText(Read("town_items.json", h.town_items)), town);
                if (m.townScene != null)
                {
                    file = TownScene.FileName;
                    TownScene.ValidateSource(m.townScene, town);
                }
                if (BenchProbe.Enabled)
                {
                    if (m.foliage != null)
                        foreach (var tile in m.foliage.far)
                            BenchProbe.Hit(WorldSource.FarPlants, WorldStep.Decode, tile.ranges.Length);
                    BenchProbe.Hit(WorldSource.ValleyProps, WorldStep.Decode, d.valleyProps.Count);
                    BenchProbe.Hit(WorldSource.ValleyDecor, WorldStep.Decode, d.valleyDecor.Count);
                    BenchProbe.Hit(WorldSource.Plants, WorldStep.Decode, d.plants);
                    BenchProbe.Hit(WorldSource.ValleyTrees, WorldStep.Decode, d.valleyTrees.Count);
                    BenchProbe.Hit(WorldSource.ValleyFlowers, WorldStep.Decode, d.valleyFlowers.Count);
                    BenchProbe.Hit(WorldSource.Furniture, WorldStep.Decode, town.furniture.Count);
                    BenchProbe.Hit(WorldSource.Water, WorldStep.Decode, d.waterways.Count);
                    foreach (var site in d.sites)
                        foreach (var obj in site.objs)
                            BenchProbe.Hit(obj.k == BakedHouse ? WorldSource.OriginalHouses : WorldSource.Landmarks, WorldStep.Decode);
                }
                return m;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                                      e is DecoderFallbackException || e is OverflowException || e is InvalidDataException)
            {
                string reason = e is FileNotFoundException || e is DirectoryNotFoundException ? "Обязательный файл отсутствует."
                    : e is UnauthorizedAccessException ? "Нет доступа к файлу."
                    : e is InvalidDataException ? e.Message
                    : e is ArgumentException || e is DecoderFallbackException ? "Неверный формат данных."
                    : e is OverflowException ? "Недопустимый размер данных." : "Ошибка чтения файла.";
                throw new InvalidDataException($"{file} — {reason}", e);
            }

            byte[] Read(string name, string checksum)
            {
                file = name;
                string path = Path.Combine(dir, name);
                // Защита от случайной подмены контрольной суммы и расхода памяти на некорректный комплект.
                Require(new FileInfo(path).Length <= 128L * 1024 * 1024, "Файл карты слишком велик.");
                byte[] bytes;
                using (BenchProbe.Measure(BenchStage.MapRead)) bytes = File.ReadAllBytes(path);
                using (BenchProbe.Measure(BenchStage.MapHash))
                    Require(Sha256(bytes) == checksum, "Контрольная сумма файла не совпадает.");
                return bytes;
            }
        }

        static string DecodeText(byte[] bytes)
        {
            int bom = bytes.Length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191 ? 3 : 0;
            return new UTF8Encoding(false, true).GetString(bytes, bom, bytes.Length - bom);
        }

        // JsonUtility превращает отсутствующий список в пустой. Проверяем тип и наличие полей по самому JSON.
        static void RequireJsonLayers(string json, IEnumerable<string> layerNames)
        {
            var required = new HashSet<string>(layerNames, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var quotas = new XmlDictionaryReaderQuotas { MaxDepth = 64, MaxStringContentLength = int.MaxValue };
            try
            {
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(json), quotas))
                {
                    Require(reader.MoveToContent() == XmlNodeType.Element && reader.GetAttribute("type") == "object",
                        "Ожидается объект JSON.");
                    reader.Read();
                    while (reader.MoveToContent() == XmlNodeType.Element && reader.Depth == 1)
                    {
                        string name = reader.LocalName;
                        Require(seen.Add(name), $"Повторяется поле «{name}».");
                        if (required.Remove(name))
                            Require(reader.GetAttribute("type") == "array", $"Поле «{name}» должно быть массивом.");
                        reader.Skip();
                    }
                    Require(reader.NodeType == XmlNodeType.EndElement && reader.Depth == 0 &&
                            reader.Read() == false, "Неверная граница объекта JSON.");
                }
            }
            catch (XmlException e)
            {
                throw new InvalidDataException("Неверный формат JSON.", e);
            }
            foreach (string name in required)
                throw new InvalidDataException($"Отсутствует слой «{name}».");
        }

        static byte[] InflateExact(byte[] packed, int size, int offset = 0, int length = -1)
        {
            using var benchInflate = BenchProbe.Measure(BenchStage.MapInflate);
            var raw = new byte[size];
            int pos = 0, extra;
            try
            {
                using (var input = new MemoryStream(packed, offset, length < 0 ? packed.Length : length, false))
                using (var reader = new DeflateStream(input, CompressionMode.Decompress))
                {
                    while (pos < size)
                    {
                        int read = reader.Read(raw, pos, size - pos);
                        if (read == 0) break;
                        pos += read;
                    }
                    extra = reader.ReadByte();
                }
            }
            catch (Exception e) when (e is InvalidDataException || e is IOException)
            {
                throw new InvalidDataException("Повреждён поток сжатых данных.", e);
            }
            Require(pos == size, "Распакованный слой короче ожидаемого или повреждён.");
            Require(extra == -1, "Распакованный слой длиннее ожидаемого.");
            return raw;
        }

        static byte[][] ReadGround(byte[] bytes)
        {
            const int count = RX * RZ;
            const int header = 4 + (count + 1) * 4;
            Require(bytes.Length >= header && BitConverter.ToInt32(bytes, 0) == count,
                "Неверное количество кусков земли.");
            Require(BitConverter.ToInt32(bytes, 4) == 0 && BitConverter.ToInt32(bytes, header - 4) == bytes.Length - header,
                "Неверные границы таблицы кусков земли.");
            var regions = new byte[count][];
            for (int i = 0; i < count; i++)
            {
                int start = BitConverter.ToInt32(bytes, 4 + i * 4);
                int end = BitConverter.ToInt32(bytes, 8 + i * 4);
                Require(start >= 0 && end > start && end <= bytes.Length - header, $"Повреждён или пропущен кусок земли №{i}.");
                var packed = new byte[end - start];
                Buffer.BlockCopy(bytes, header + start, packed, 0, packed.Length);
                InflateExact(packed, Region * Region * 3);
                regions[i] = packed;
            }
            return regions;
        }

        static IslandFoliage.Plant[][] ReadPackedPlants(byte[] packed, int count)
        {
            int size = checked(4 + IslandFoliage.TilesX * IslandFoliage.TilesZ * 4 + count * 10);
            return ReadPlants(InflateExact(packed, size), count);
        }

        static IslandFoliage.Plant[][] ReadPlants(byte[] raw, int count)
        {
            using (var r = new BinaryReader(new MemoryStream(raw, false)))
            {
                var tiles = new IslandFoliage.Plant[IslandFoliage.TilesX * IslandFoliage.TilesZ][];
                Require(r.ReadInt32() == tiles.Length, "Неверное число плиток растений.");
                int left = count;
                for (int t = 0; t < tiles.Length; t++)
                {
                    Require(r.BaseStream.Length - r.BaseStream.Position >= (tiles.Length - t) * 4L,
                        "Пропущены плитки растений.");
                    int n = r.ReadInt32();
                    Require(n >= 0 && n <= left, $"Неверное число растений в плитке №{t}.");
                    left -= n;
                    float x0 = Island.X0 + t % IslandFoliage.TilesX * 64f;
                    float z0 = Island.Z0 + t / IslandFoliage.TilesX * 64f;
                    var plants = new IslandFoliage.Plant[n];
                    for (int i = 0; i < n; i++)
                    {
                        plants[i].x = x0 + r.ReadUInt16() * 0.001f;
                        plants[i].z = z0 + r.ReadUInt16() * 0.001f;
                        plants[i].y = r.ReadInt16() * 0.01f;
                        plants[i].kind = r.ReadByte();
                        plants[i].seed = r.ReadByte();
                        plants[i].yaw = r.ReadByte() / 256f * 360f;
                        plants[i].sc = r.ReadByte() * 0.01f;
                        if (plants[i].kind > (byte)IslandFoliage.Kind.Willow || plants[i].sc <= 0)
                            throw new InvalidDataException($"Неверный вид или размер растения в плитке №{t}.");
                    }
                    tiles[t] = plants;
                }
                Require(left == 0 && r.BaseStream.Position == r.BaseStream.Length, "Неверный размер слоя растений.");
                return tiles;
            }
        }

        static void ValidateManifest(WorldJson d, int version)
        {
            Require(d.version == version, $"Несовместимая версия карты ({d.version}, нужна {version}).");
            Require(d.x0 == Island.X0 && d.z0 == Island.Z0 && d.w == Island.W && d.h == Island.H,
                "Неверные границы острова.");
            Require(d.sha256 != null, "Отсутствуют контрольные суммы комплекта.");
            Require(d.plants >= 0 && d.plants <= Island.W * Island.H * 4, "Недопустимое число растений.");
            foreach (var field in typeof(WorldJson).GetFields())
            {
                if (!typeof(IList).IsAssignableFrom(field.FieldType)) continue;
                var layer = field.GetValue(d) as IList;
                Require(layer != null, $"Отсутствует слой «{field.Name}».");
                foreach (var record in layer) Require(record != null, $"Пустая запись в слое «{field.Name}».");
            }

            Require(d.creek != null, "Отсутствует запись ручья долины.");
            Points(d.creek.p, 2, 4, "creek");
            Require(d.creek.half > 0 && d.creek.pondR > 0, "Неверные размеры ручья или пруда.");
            var creek = new Town.Line(d.creek.half, false, V2s(d.creek.p));
            Floats(d.creek.level, Mathf.CeilToInt(creek.Length) + 2, "creek.level");

            int lowerRivers = 0;
            foreach (var river in d.rivers)
            {
                bool lower = river.name == Island.LowerRiverName;
                Points(river.p, 2, lower ? 4 : 2, "rivers");
                if (lower) lowerRivers++;
            }
            Require(lowerRivers == 1, "Нужна одна запись нижнего течения Мистмира.");
            foreach (var way in d.waterways) Floats(way.surf, Points(way.p, 2, 2, "waterways"), "waterways.surf");
            foreach (var plaza in d.plazas) Points(plaza.p, 2, 3, "plazas");
            foreach (var road in d.roads)
            {
                int n = Points(road.p, 2, 2, "roads");
                Floats(road.y, n, "roads.y");
                Floats(road.w, n, "roads.w");
                Floats(road.t, n, "roads.t");
            }
            foreach (var lane in d.lanes)
            {
                int n = Points(lane.p, 2, 2, "lanes");
                Floats(lane.y, n, "lanes.y", optional: true);
                Floats(lane.w, n, "lanes.w", optional: true);
                Floats(lane.t, 1, "lanes.t");
                if (lane.stairs != null)
                    foreach (int i in lane.stairs) Require(Index(i, n), "Неверный номер ступени в тропе.");
            }
            foreach (var street in d.streets)
                Floats(street.w, Points(street.p, 2, 2, "streets"), "streets.w", optional: true);
            foreach (var street in d.valleyStreets)
                Points(street.p, 2, 2, "valleyStreets");

            foreach (var tram in d.trams)
            {
                int n = Points(tram.pts, 3, 2, "trams.pts");
                Floats(tram.acc, n, "trams.acc");
                Require(tram.mode?.Length == n && tram.inValley?.Length == n && tram.stations != null,
                    "Несогласованные массивы линии трамвая.");
                for (int i = 0; i < n; i++)
                    Require(tram.mode[i] >= 0 && tram.mode[i] <= 2 && (i == 0 || tram.acc[i] >= tram.acc[i - 1]),
                        "Неверный профиль линии трамвая.");
                if (tram.loopA?.Length > 0) Points(tram.loopA, 3, 2, "trams.loopA");
                if (tram.loopB?.Length > 0) Points(tram.loopB, 3, 2, "trams.loopB");
                foreach (var station in tram.stations)
                    Require(station != null && station.s >= 0 && station.s <= tram.acc[n - 1], "Остановка за пределами линии трамвая.");
            }

            for (int i = 0; i < d.sites.Count; i++)
            {
                var site = d.sites[i];
                Require(!string.IsNullOrEmpty(site.kind) && site.objs != null && (site.home == -1 || Index(site.home, d.homes.Count)),
                    $"Неверная запись места №{i}.");
                foreach (var obj in site.objs) ValidateObject(d, obj, i);
            }
            foreach (var home in d.homes)
                Require(Index(home.site, d.sites.Count) && Enum.IsDefined(typeof(Landmarks.HouseKind), home.kind),
                    "Дом ссылается на отсутствующее место или имеет неизвестный вид.");
            foreach (var lot in d.lots)
                Require((lot.home == -1 || Index(lot.home, d.homes.Count)) && (lot.site == -1 || Index(lot.site, d.sites.Count)),
                    "Участок ссылается на отсутствующий дом или место.");
            foreach (var node in d.nodes)
                Require(Enum.IsDefined(typeof(WorldGraph.NodeKind), node.kind), "Неизвестный вид узла графа.");
            foreach (var overlap in d.overlaps)
                Require(Index(overlap.a, d.sites.Count + d.valleyProps.Count) && Index(overlap.b, d.sites.Count + d.valleyProps.Count),
                    "Пересечение ссылается на отсутствующее место.");
            foreach (var prop in d.valleyProps) ValidateProp(d, prop);
            if (d.version >= 14)
            {
                var ids = new HashSet<string>(StringComparer.Ordinal);
                void Identity(ObjRec obj)
                {
                    Require(!string.IsNullOrEmpty(obj.id) && ids.Add(obj.id) && obj.partIds?.Length == obj.styles.Length,
                        "Повторяющийся или отсутствующий идентификатор редактируемого объекта.");
                    var parts = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string part in obj.partIds)
                        Require(!string.IsNullOrEmpty(part) && parts.Add(part), "Повторяющийся идентификатор части.");
                }
                foreach (var site in d.sites) foreach (var obj in site.objs)
                    if (obj.k == BakedEditable || obj.k == BakedComposite) Identity(obj);
                foreach (var prop in d.valleyProps) if (prop.baked?.k == BakedEditable) Identity(prop.baked);
            }
            foreach (var decor in d.valleyDecor) Require(Index(decor.k, 4), "Неизвестный вид лесного украшения долины.");
        }


        // Число числовых аргументов сборок из Landmarks.Play; массив точек хранится после своей длины.
        static readonly Dictionary<string, (int floats, int ints)> objectShapes =
            new Dictionary<string, (int, int)>
            {
                ["House"] = (3, 3),
                [BakedHouse] = (0, 2),
                ["ClockTower"] = (3, 0),
                ["DomeHall"] = (3, 0),
                ["Fountain"] = (2, 0),
                ["Bridge"] = (5, 1),
                ["Pier"] = (6, 1),
                ["Boardwalk"] = (6, 0),
                ["Lighthouse"] = (2, 0),
                ["Barn"] = (3, 0),
                ["HayBales"] = (2, 1),
                ["Windmill"] = (3, 0),
                ["GiantBlossom"] = (2, 1),
                ["Gazebo"] = (6, 0),
                ["HotSpring"] = (2, 1),
                ["Observatory"] = (2, 0),
                ["Ruins"] = (2, 1),
                ["TreeHouse"] = (2, 1),
                ["RopeBridge"] = (6, 0),
                ["GorgeBridge"] = (4, 1),
                ["Funicular"] = (4, 1),
                ["MushroomHouse"] = (3, 1),
                ["Burrow"] = (3, 1),
                ["CaveArch"] = (7, 2),
                ["Crystals"] = (3, 1),
                ["SkyIslet"] = (4, 2),
                ["Balloon"] = (3, 1),
                ["Ship"] = (4, 2),
                ["Garden"] = (3, 1),
                ["Beehives"] = (2, 1),
                ["WoodPile"] = (3, 1),
                ["StoneCircle"] = (2, 1),
                ["Campsite"] = (2, 1),
                ["Chapel"] = (3, 0),
                ["WizardTower"] = (2, 0),
                ["Signpost"] = (3, 1),
                ["Rails"] = (0, 3),
                ["RailLoop"] = (0, 2),
                ["ValleyStop"] = (6, 2),
                ["Stairs"] = (0, 1),
                ["TramStop"] = (6, 2),
                ["TramCarOn"] = (1, 2),
                ["Spring"] = (5, 1),
                ["BalloonTower"] = (2, 1),
                ["PMarketStall"] = (4, 1),
                ["PStreetLamp"] = (4, 0),
                ["PParasol"] = (3, 1),
                ["PWell"] = (4, 0),
                ["PFoxStatue"] = (4, 1),
                ["ShipBob"] = (7, 2),
                ["ShipDrift"] = (4, 2),
                ["BalloonShuttleOn"] = (1, 2),
            };

        static void ValidateObject(WorldJson d, ObjRec obj, int site)
        {
            Require(obj != null && obj.k != null && (obj.k == BakedModel || obj.k == BakedRail || obj.k == BakedEditable ||
                obj.k == BakedComposite || objectShapes.ContainsKey(obj.k)),
                $"Неизвестный вид постройки в месте №{site}.");
            if (obj.k == BakedComposite)
            {
                Require(d.version >= 13 && d.version <= Version && obj.i?.Length >= 4 && obj.i[0] >= 0 &&
                    obj.i[1] >= 0 && obj.i[2] > 0 && obj.i.Length == 3 + obj.i[2] + obj.i[1] &&
                    obj.f?.Length == 7 && !string.IsNullOrEmpty(obj.displayName) &&
                    obj.styles?.Length > 0 && obj.styles.Length <= byte.MaxValue &&
                    obj.patterns?.Length == obj.styles.Length && obj.styleData?.Length == obj.styles.Length * 10,
                    $"Неверная запись составной постройки в месте №{site}.");
                Floats(obj.f, 7, obj.k); Floats(obj.styleData, obj.styles.Length * 10, obj.k);
                Require(obj.f[4] > 0 && obj.f[5] > 0 && obj.f[6] > 0, "Неверный масштаб составной постройки.");
                for (int i = 0; i < obj.styles.Length; i++)
                    Require(Index(obj.styles[i], d.strings.Count) && !string.IsNullOrEmpty(d.strings[obj.styles[i]]) &&
                        Index(obj.patterns[i], Patterns.Count), "Неверная ссылка на стиль составной постройки.");
                for (int i = 0; i < obj.i[2]; i++) Require(obj.i[3 + i] >= 0,
                    "Составная постройка ссылается на отсутствующую индексную сетку.");
                for (int i = 0; i < obj.i[1]; i++)
                    Require(Index(obj.i[3 + obj.i[2] + i], d.strings.Count) &&
                        !string.IsNullOrEmpty(d.strings[obj.i[3 + obj.i[2] + i]]),
                        "Составная постройка ссылается на отсутствующее имя Vox-модели.");
                var grids = new HashSet<int>();
                var spinners = new HashSet<int>();
                Require(obj.components != null, "У составной постройки отсутствуют описания сеток.");
                for (int ci = 0; ci < obj.components.Count; ci++)
                {
                    var c = obj.components[ci];
                    Require(c != null && c.p?.Length == 3 && c.r?.Length == 4 && c.v != null &&
                        (c.kind == "Grid" || c.kind == "Spinner" || c.kind == "Light"),
                        $"Неверный функциональный компонент составной постройки в месте №{site}.");
                    Floats(c.p, 3, c.kind); Floats(c.r, 4, c.kind);
                    float q2 = c.r[0] * c.r[0] + c.r[1] * c.r[1] + c.r[2] * c.r[2] + c.r[3] * c.r[3];
                    Require(Mathf.Abs(q2 - 1f) < 0.001f, "Кватернион компонента составной постройки не нормирован.");
                    if (c.kind == "Grid")
                    {
                        Require(Index(c.part, obj.i[2]) && c.parent == -2 && c.v.Length == 0 && grids.Add(c.part),
                            "Неверное описание индексной сетки составной постройки.");
                    }
                    else if (c.kind == "Spinner")
                    {
                        Require(Index(c.part, obj.i[2]) && c.parent >= 0 && c.parent < ci &&
                            obj.components[c.parent] != null && obj.components[c.parent].kind == "Grid" &&
                            obj.components[c.parent].part == c.part && c.v.Length == 1 && float.IsFinite(c.v[0]) &&
                            c.v[0] != 0 && spinners.Add(c.part), "Неверное вращение индексной сетки.");
                    }
                    else
                    {
                        Require(Index(c.part, obj.i[1]) && c.parent == -2 && c.v.Length == 6 &&
                            (c.type == (int)LightType.Point || c.type == (int)LightType.Spot) && c.v[0] > 0 && c.v[1] >= 0 &&
                            (c.type != (int)LightType.Spot || c.v[2] > 0 && c.v[2] <= 179),
                            "Неверные параметры света составной постройки.");
                        Floats(c.v, 6, c.kind);
                    }
                }
                Require(grids.Count == obj.i[2], "Число сеток не совпадает с описаниями составной постройки.");
                return;
            }
            if (obj.k == BakedEditable)
            {
                Require(d.version >= 11 && obj.i?.Length == 1 && obj.i[0] >= 0 && obj.f?.Length == 4 &&
                    !string.IsNullOrEmpty(obj.displayName) && obj.styles?.Length > 0 && obj.styles.Length <= byte.MaxValue &&
                    obj.patterns?.Length == obj.styles.Length &&
                    obj.styleData?.Length == obj.styles.Length * 10,
                    $"Неверная запись редактируемой модели в месте №{site}.");
                Floats(obj.f, 4, obj.k); Floats(obj.styleData, obj.styles.Length * 10, obj.k);
                for (int i = 0; i < obj.styles.Length; i++)
                    Require(Index(obj.styles[i], d.strings.Count) && !string.IsNullOrEmpty(d.strings[obj.styles[i]]) &&
                        Index(obj.patterns[i], Patterns.Count), "Неверная ссылка на стиль редактируемой части.");
                if (obj.lanternParts != null)
                {
                    var unique = new HashSet<int>();
                    foreach (int part in obj.lanternParts)
                        Require(Index(part, obj.styles.Length) && unique.Add(part), "Неверная ссылка на светящийся материал редактируемой модели.");
                }
                if (obj.components != null)
                    foreach (var c in obj.components)
                    {
                        Require(c != null && c.kind == "Light" && Index(c.part, obj.styles.Length) && c.parent == -2 &&
                            c.p?.Length == 3 && c.r?.Length == 4 && c.v?.Length == 6,
                            $"Неверный компонент редактируемой модели в месте №{site}.");
                        Floats(c.p, 3, c.kind); Floats(c.r, 4, c.kind); Floats(c.v, 6, c.kind);
                        float q2 = c.r[0] * c.r[0] + c.r[1] * c.r[1] + c.r[2] * c.r[2] + c.r[3] * c.r[3];
                        Require(Mathf.Abs(q2 - 1f) < 0.001f && (c.type == (int)LightType.Point || c.type == (int)LightType.Spot) &&
                            c.v[0] > 0 && c.v[1] >= 0 && (c.type != (int)LightType.Spot || c.v[2] > 0 && c.v[2] <= 179),
                            "Неверные параметры источника света редактируемой модели.");
                    }
                return;
            }
            if (obj.k == BakedRail)
            {
                Require(d.version >= 9 && d.version <= Version && obj.i?.Length >= 3 && obj.i[0] >= 0 && obj.i[1] >= 0 &&
                    obj.i[2] >= 0 && obj.i.Length == 3 + obj.i[2] && obj.f != null && obj.f.Length == 0 &&
                    (obj.components == null || obj.components.Count == 0), $"Неверная запись запечённых рельсов в месте №{site}.");
                for (int i = 3; i < obj.i.Length; i++)
                    Require(Index(obj.i[i], d.strings.Count) && !string.IsNullOrEmpty(d.strings[obj.i[i]]),
                        $"Неверное имя портала рельсов в месте №{site}.");
                return;
            }
            if (obj.k == BakedModel)
            {
                Require(d.version >= 6 && d.version <= Version && obj.i != null && obj.i.Length >= 2,
                    $"Неверная запись запечённой постройки в месте №{site}.");
                Floats(obj.f, 0, obj.k);
                for (int i = 1; i < obj.i.Length; i++)
                    Require(Index(obj.i[i], d.strings.Count) && !string.IsNullOrEmpty(d.strings[obj.i[i]]),
                        $"Неверное имя части запечённой постройки в месте №{site}.");
                if (obj.components != null)
                {
                    var modelChildParents = new Dictionary<int, int>();
                    foreach (var child in obj.components)
                    {
                        if (child == null || child.kind != "ModelChild") continue;
                        Require(child.v?.Length == 1 && float.IsFinite(child.v[0]) && child.v[0] == Mathf.Floor(child.v[0]),
                            "Индекс дочерней части модели должен быть целым числом.");
                        int target = checked((int)child.v[0]);
                        Require(target >= 0 && target < obj.i.Length - 1 && target != child.part,
                            "Неверная дочерняя часть модели.");
                        Require(!modelChildParents.ContainsKey(target), "У части модели больше одного родителя.");
                        modelChildParents.Add(target, child.part);
                    }
                    foreach (var edge in modelChildParents)
                    {
                        var seenParts = new HashSet<int>();
                        int part = edge.Key;
                        while (modelChildParents.TryGetValue(part, out int parent))
                        {
                            Require(seenParts.Add(part), "Циклическая связь дочерних частей модели.");
                            part = parent;
                        }
                    }
                    foreach (var c in obj.components)
                    {
                    Require(c != null && (c.kind == "BridgeMark" || c.kind == "Light" || c.kind == "Turn" || c.kind == "Bob" || c.kind == "ModelChild") &&
                        Index(c.part, obj.i.Length - 1) && c.p?.Length == 3 && c.r?.Length == 4 &&
                        c.v != null && (c.parent < 0 || c.parent < obj.components.Count),
                        $"Неверный функциональный компонент модели в месте №{site}.");
                    Floats(c.p, 3, c.kind); Floats(c.r, 4, c.kind); Floats(c.v, c.kind == "Light" ? 6 : c.kind == "BridgeMark" ? 2 : c.kind == "Bob" ? 4 : 1, c.kind);
                    float q2 = c.r[0] * c.r[0] + c.r[1] * c.r[1] + c.r[2] * c.r[2] + c.r[3] * c.r[3];
                    Require(Mathf.Abs(q2 - 1f) < 0.001f, "Кватернион функционального компонента не нормирован.");
                    Require(c.parent == -1 || c.parent == -2 || Index(c.parent, obj.components.IndexOf(c)),
                        $"Неверная иерархия функциональных компонентов в месте №{site}.");
                    if (c.parent >= 0)
                        Require(obj.components[c.parent] != null && obj.components[c.parent].part == c.part,
                            "Родитель функционального компонента принадлежит другой части модели.");
                    if (c.kind == "Turn")
                        Require(c.parent >= 0 && obj.components[c.parent].kind == "Light" && obj.components[c.parent].type == (int)LightType.Point,
                            "Вращающийся компонент не принадлежит родителю-точечному свету.");
                    if (c.kind == "BridgeMark")
                        Require(c.parent == -2 || c.parent == -1, "Метка моста должна быть дочерней к геометрии модели.");
                    if (c.kind == "BridgeMark") Require(c.v[0] > 0 && c.v[1] > 0, "Неверные размеры метки моста.");
                    if (c.kind == "Bob") Require((c.parent == -1 || c.parent == -2) && c.v[0] >= 0 && c.v[1] >= 0 && c.v[2] >= 0, "Неверные параметры покачивания.");
                    if (c.kind == "ModelChild") Require(c.parent == -2 && c.v[0] >= 0 &&
                        c.v[0] < obj.i.Length - 1 && c.v[0] != c.part,
                        "Неверная дочерняя часть модели.");
                    if (c.kind == "Light") Require((c.type == (int)LightType.Point || c.type == (int)LightType.Spot) && c.v[0] > 0 && c.v[1] >= 0 &&
                        (c.type != (int)LightType.Spot || c.v[2] > 0 && c.v[2] <= 179), "Неверные параметры запечённого света.");
                    }
                }
                return;
            }
            if (obj.k == BakedHouse)
                Require(d.version >= HouseGeometryVersion && obj.i?.Length == 2 && obj.i[1] >= 1 && obj.i[1] <= 2,
                    $"Неверная запись запечённого дома в месте №{site}.");
            if (IsStaticRecipe(obj.k))
                Require(d.version < 13 && (obj.k != "House" || d.version == 4),
                    $"Рецепт статической постройки «{obj.k}» в месте №{site} недопустим для этой версии карты.");
            var shape = objectShapes[obj.k];
            Require(obj.i?.Length == shape.ints, $"Неверные параметры постройки «{obj.k}», место №{site}.");
            int floats = shape.floats;
            if (obj.k == "Stairs" || obj.k == "BalloonShuttleOn")
            {
                Require(obj.i[0] >= 2 && obj.i[0] <= (obj.f?.Length ?? 0) / 3, $"Неверное число точек «{obj.k}».");
                floats += obj.i[0] * 3;
            }
            Floats(obj.f, floats, obj.k);
            switch (obj.k)
            {
                case "House":
                    Require(Enum.IsDefined(typeof(Landmarks.HouseKind), obj.i[1]), "Неизвестный вид дома.");
                    break;
                case "PParasol":
                    Require(Index(obj.i[0], d.strings.Count), "Зонт ссылается на отсутствующую строку цвета.");
                    break;
                case "TramStop":
                case "ValleyStop":
                    Require(Index(obj.i[0], d.trams.Count) && Index(obj.i[1], d.trams[obj.i[0]].stations.Count),
                        "Постройка ссылается на отсутствующую остановку.");
                    break;
                case "RailLoop":
                case "TramCarOn":
                case "Rails":
                    Require(Index(obj.i[0], d.trams.Count), "Постройка ссылается на отсутствующую линию трамвая.");
                    if (obj.k == "Rails")
                        Require(obj.i[1] >= 0 && obj.i[1] < obj.i[2] && Index(obj.i[2], d.trams[obj.i[0]].acc.Length),
                            "Отрезок рельсов за пределами линии трамвая.");
                    if (obj.k == "RailLoop")
                        Require((obj.i[1] == 0 ? d.trams[obj.i[0]].loopA?.Length : d.trams[obj.i[0]].loopB?.Length) >= 6 &&
                                Index(obj.i[1], 2), "Отсутствует разворотное кольцо.");
                    break;
            }
        }

        static void ValidateProp(WorldJson d, VPropRec prop)
        {
            Require(prop.k != null && !string.IsNullOrEmpty(prop.name), "Неверная запись украшения долины.");
            // Старые записи габаритов без рецепта используются проверкой карты и не создают объектов.
            int n;
            switch (prop.k)
            {
                case "": case "ClockTower": case "Well": case "StreetLamp": case "Parasol":
                case "AncientTree": case "Windmill": case "FlowerArch": case "Mailbox": case "Dome": case "Tent":
                    n = 0; break;
                case "Pole": case "FoxStatue": case "LilyPads": case "Sign": case "Awning": case "Bush":
                    n = 1; break;
                case "Bridge": case "Hedge": case "Rock":
                    n = 2; break;
                case "Bunting":
                    n = 3; break;
                default: throw new InvalidDataException($"Неизвестное украшение долины «{prop.k}».");
            }
            Floats(prop.a, n, "valleyProps.a", optional: n == 0);
            Require(prop.k.Length == 0 || prop.lot == -1 || Index(prop.lot, d.valleyLots.Count) && d.valleyLots[prop.lot].kind == prop.lk,
                "Украшение долины ссылается на отсутствующий участок или неверный вид участка.");
            if (RequiresBakedValleyKind(prop.k, d.version))
            {
                Require(prop.baked != null && prop.baked.k == BakedEditable, "Нет запечённой геометрии украшения долины.");
                ValidateObject(d, prop.baked, -1);
                var f = prop.baked.f;
                var expected = ValleyBakedTransform(prop);
                for (int i = 0; i < 4; i++)
                    Require(Mathf.Abs(f[i] - expected[i]) < 0.0001f,
                        "Положение запечённого украшения не совпадает с записью долины.");
            }
            else Require(prop.baked == null || string.IsNullOrEmpty(prop.baked.k),
                "Неожиданная геометрия украшения долины.");
            if (prop.blk == null) return;
            Require(prop.blk.Length % 4 == 0, "Неверная длина массива занятых клеток украшения.");
            for (int i = 0; i < prop.blk.Length; i += 4)
                Require(Index(prop.blk[i + 2], Island.W + 1) && Index(prop.blk[i + 3], Island.H + 1),
                    "Неверные размеры прямоугольника занятых клеток.");
        }

        static SaveGame ValidateTown(string json, WorldJson d)
        {
            int saveVersion = new SaveGame().version;
            var town = new SaveGame
            {
                version = 0, lots = null, edges = null, rooms = null, furniture = null,
                trees = null, flowers = null, foxes = null, surfaces = null
            };
            JsonUtility.FromJsonOverwrite(json, town);
            Require(town.version == saveVersion, $"Несовместимая версия города ({town.version}, нужна {saveVersion}).");
            RequireJsonLayers(json, new[] { "lots", "edges", "rooms", "furniture", "trees", "flowers", "foxes", "surfaces" });
            Require(town.lots?.Count == d.valleyLots.Count && town.lots.Count > 0 && Index(town.playerLot, town.lots.Count),
                "Участки города не совпадают с картой.");
            for (int i = 0; i < town.lots.Count; i++)
            {
                var a = town.lots[i];
                var b = d.valleyLots[i];
                Require(a != null && a.kind == b.kind && Enum.IsDefined(typeof(LotKind), a.kind) && a.removed == b.removed &&
                        (a.removed || a.x == b.x && a.z == b.z && a.w == b.w && a.h == b.h &&
                         a.w > 0 && a.h > 0 && a.x >= Island.X0 && a.z >= Island.Z0 &&
                         (long)a.x + a.w <= Island.X0 + Island.W && (long)a.z + a.h <= Island.Z0 + Island.H),
                    $"Неверная запись участка долины №{i}.");
            }
            Require(town.edges != null && town.rooms != null && town.furniture != null && town.trees != null &&
                    town.flowers != null && town.foxes != null && town.surfaces != null, "Отсутствует слой города.");
            foreach (var edge in town.edges)
                Require(Index(edge.level, House.Levels) && Enum.IsDefined(typeof(EdgeKind), edge.kind), "Неверная стена или этаж города.");
            foreach (var room in town.rooms)
                Require(room != null && Index(room.level, House.Levels), "Неверная комната или этаж города.");
            foreach (var item in town.furniture)
                Require(item != null && !string.IsNullOrEmpty(item.id) && Catalog.Get(item.id) != null && Index(item.level, House.Levels),
                    "В городе есть вещь неизвестного вида или на недопустимом этаже.");
            foreach (var fox in town.foxes)
                Require(fox != null && (fox.home == -1 || Index(fox.home, town.lots.Count)), "Лисичка ссылается на отсутствующий участок.");
            return town;
        }

        [Serializable]
        sealed class TownItem
        {
            public string id, name;
            public int x, z, w, d, level, rot;

            public TownItem(SaveFurniture item)
            {
                var def = Catalog.Get(item.id);
                var size = Furniture.Size(def, item.rot);
                id = item.id; name = def.name;
                x = item.x; z = item.z; w = size.x; d = size.y; level = item.level; rot = item.rot;
            }
        }

        [Serializable]
        sealed class TownItems
        {
            public List<TownItem> items;
        }

        // Производный слой планов домов. Источник размещения вещей — town.foxtown.
        internal static string CreateTownItems(string townJson)
        {
            var town = JsonUtility.FromJson<SaveGame>(townJson);
            var items = new TownItems { items = town.furniture.ConvertAll(item => new TownItem(item)) };
            string json = JsonUtility.ToJson(items);
            int arrayStart = json.IndexOf('[');
            return json.Substring(arrayStart, json.Length - arrayStart - 1);
        }

        static void ValidateTownItems(string json, SaveGame town)
        {
            string wrapped = "{\"items\":" + json + "}";
            RequireJsonLayers(wrapped, new[] { "items" });
            var items = JsonUtility.FromJson<TownItems>(wrapped).items;
            Require(items?.Count == town.furniture.Count, "Число следов вещей не совпадает с городом.");
            for (int i = 0; i < items.Count; i++)
            {
                var a = items[i];
                var b = new TownItem(town.furniture[i]);
                Require(a != null && a.id == b.id && a.name == b.name && a.x == b.x && a.z == b.z &&
                        a.w == b.w && a.d == b.d && a.level == b.level && a.rot == b.rot,
                    $"След вещи №{i} расходится с town.foxtown.");
            }
        }

        static bool Index(int i, int count) => i >= 0 && i < count;

        static int Points(float[] values, int stride, int minimum, string layer)
        {
            Require(values != null && values.Length % stride == 0 && values.Length / stride >= minimum,
                $"Неверная длина массива координат «{layer}».");
            Floats(values, values.Length, layer);
            return values.Length / stride;
        }

        static void Floats(float[] values, int length, string layer, bool optional = false)
        {
            if (optional && (values == null || values.Length == 0)) return;
            Require(values?.Length == length, $"Неверная длина массива «{layer}» ({values?.Length ?? 0}, нужна {length}).");
            foreach (float v in values)
                if (float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException($"Неверное число в массиве «{layer}».");
        }

        static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }
    }
}
