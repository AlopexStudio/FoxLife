using System;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Культуры острова: у каждого поселения — свой облик и своя история (как у городов большого мира: по одному
    /// силуэту крыш понятно, где ты). Культура задаёт материал стен, форму крыши, палитру, детали (фонарики, сети,
    /// мансарды, камни на крышах) и мощение площади. Хутора берут культуру своей местности.
    /// Культура дома записывается в карту мира вместе с его сборкой (аргумент «House»).
    /// </summary>
    public partial class Landmarks
    {
        public enum Culture { Valley, Hartbrook, Wheat, Cherry, Frost, Stilt, Shell, Roots, Moss, Heather, Birch, Cape, Crystal, Lake }
        public enum WallMat { Plaster, HalfTimber, Log, Stone, ShellStone, Planks }
        public enum RoofKind { Gable, Thatch, Curved, Stones, Turf, Flat, Dormer }

        public class CultureDef
        {
            public string name, motto, story;
            public Color[] walls, roofs;
            public Color trim, door, shutter;
            public WallMat wall; public RoofKind roof; public float pitch = 1f;
            public bool stoneBase, jetty, lanterns, nets, flowers, shutters;
            /// <summary>Мощение площади — номер вида земли (VoxelTerrain.Surf): 6 мостовая, 24 плиты, 25 доски, 26 розовый камень
            /// с лепестками, 27 ракушечник, 28 сланец, 29 мшистый булыжник, 30 утоптанная земля с соломой.</summary>
            public int plaza = 24;
        }

        static Color[] Hx(params string[] s) { var a = new Color[s.Length]; for (int i = 0; i < s.Length; i++) a[i] = H(s[i]); return a; }

        public static readonly CultureDef[] Cultures =
        {
            new CultureDef { name = "Лисья Долина", motto = "Тихая долина, где начинается каждая история",
                story = "Сюда приходят те, кто хочет начать заново: участки ждут новых семей, а соседи — новых друзей.",
                walls = Hx("#F6EBD7", "#FBF6EE", "#F2CFC6", "#CFE0EC"), roofs = Hx("#C8664F", "#5A7FA3", "#4F8F8A"), wall = WallMat.Plaster, roof = RoofKind.Gable, shutters = true, flowers = true, plaza = 6 },
            new CultureDef { name = "Хартбрук", motto = "Где сходятся реки и дороги",
                story = "Столица выросла у единственного брода через великую реку: здесь первые лисы меняли зерно на соль. " +
                        "Гильдия часовщиков построила башню, чей бой слышен по всему острову, а под медным куполом заседает Совет Хвостов. " +
                        "Нижние этажи — из камня, верхние — фахверк и нависают над мостовой; крыши крутые, сланцевые и медные, с мансардами.",
                walls = Hx("#F6EBD7", "#F5DFA8", "#F2CFC6", "#EAD9F0", "#F3D9B8"), roofs = Hx("#4E6B82", "#5A7FA3", "#4F8F8A", "#6B5A78"),
                trim = H("#FBF6EE"), wall = WallMat.HalfTimber, roof = RoofKind.Dormer, pitch = 1.25f, stoneBase = true, jetty = true, flowers = true, plaza = 6 },
            new CultureDef { name = "Пшеничная Горка", motto = "Здесь пахнет тёплым хлебом",
                story = "Деревня мельников и пекарей. Белёные глиняные стены, золотые соломенные крыши с толстыми скруглёнными краями " +
                        "и синие ставни; на площади — ток из утоптанной земли и соломы, где осенью горит Костёр Урожая.",
                walls = Hx("#FBF6EE", "#F4E8D2", "#F6EBD7"), roofs = Hx("#E2BE6A", "#D9B25C", "#E8C878"), shutter = H("#5A86B5"),
                wall = WallMat.Plaster, roof = RoofKind.Thatch, pitch = 1.1f, shutters = true, flowers = true, plaza = 30 },
            new CultureDef { name = "Вишнёвый Хутор", motto = "Здесь весна не кончается",
                story = "Пасечники и садовники, чай под Великим Цветущим деревом. Пастельные домики с выгнутыми крышами, " +
                        "концы которых загибаются вверх, красные бумажные фонарики под стрехой и площадь из розового камня, всегда в лепестках.",
                walls = Hx("#F6DCE0", "#F4E3C6", "#FBF6EE", "#EAD9F0"), roofs = Hx("#B5473A", "#8E3B4E", "#C8664F", "#7A3E5A"), trim = H("#5A3A3A"),
                wall = WallMat.Plaster, roof = RoofKind.Curved, pitch = 0.8f, lanterns = true, flowers = true, plaza = 26 },
            new CultureDef { name = "Морозный Приют", motto = "Огонь в окне — для каждого путника",
                story = "Приют основали горные проводники, спасавшие путников в метель. Каменный первый этаж, тёмный сруб второго, " +
                        "низкие широкие крыши, прижатые камнями от ветра, и красные резные ставни; на сланцевой площади всегда горит огонь.",
                walls = Hx("#7A5A44", "#6B4E3A", "#86654C"), roofs = Hx("#4A4E55", "#55504A", "#3F454C"), trim = H("#EFE4D2"), shutter = H("#B5473A"),
                wall = WallMat.Log, roof = RoofKind.Stones, pitch = 0.55f, stoneBase = true, shutters = true, plaza = 28 },
            new CultureDef { name = "Деревня на Сваях", motto = "Море кормит, мостки ведут",
                story = "Когда шторм смыл первую деревню, рыбаки отстроились прямо над водой. Дома из обветренных досок, " +
                        "камышовые крыши, сети сушатся на шестах, а площадью служит общий настил.",
                walls = Hx("#9FB3B8", "#B7C4C2", "#A89C88", "#8FA6AE"), roofs = Hx("#B8A47A", "#A8946A", "#C2AE84"), trim = H("#E8E0CC"),
                wall = WallMat.Planks, roof = RoofKind.Thatch, pitch = 0.9f, nets = true, plaza = 25 },
            new CultureDef { name = "Ракушечный Причал", motto = "Каждая ракушка — чья-то история",
                story = "Дома сложены из ракушечника и на закате светятся розовым. Плоские крыши — чтобы сушить паруса и смотреть на звёзды, " +
                        "двери пастельные, а площадь вымощена ракушечником.",
                walls = Hx("#F4EEE3", "#F7E6D4", "#EEF0E8"), roofs = Hx("#5FA3C9", "#E89A7A", "#7FC9B8", "#F2C76E"), trim = H("#FFFFFF"),
                wall = WallMat.ShellStone, roof = RoofKind.Flat, flowers = true, plaza = 27 },
            new CultureDef { name = "Корни", motto = "Тише — деревья слушают",
                story = "Великаны Старолесья старше памяти острова. Лисы живут в домиках на их ветвях и ходят друг к другу по висячим мостикам.",
                walls = Hx("#C9A47A", "#B98A60"), roofs = Hx("#B5473A", "#6E8F4E"), wall = WallMat.Planks, roof = RoofKind.Turf, pitch = 0.8f, plaza = 29 },
            new CultureDef { name = "Мшистый лес", motto = "Светлячки освещают тропу",
                story = "Под светящимся мхом живут в грибных домах и уютных норах; по ночам лес мерцает, как звёздное небо.",
                walls = Hx("#E2D8C8"), roofs = Hx("#9C6FE0", "#5FD3C4"), wall = WallMat.Plaster, roof = RoofKind.Turf, plaza = 29 },
            new CultureDef { name = "Вересковые нагорья", motto = "Ветер поёт в вереске",
                story = "Пастухи нагорий строят приземистые каменные дома с крышами из дёрна — на них растут цветы, а зимой лежит снег.",
                walls = Hx("#CFC4B4", "#BDB3A4", "#D9CDBB"), roofs = Hx("#7FA35E", "#8FB36A"), trim = H("#6E4A2E"), wall = WallMat.Stone, roof = RoofKind.Turf, pitch = 0.75f, plaza = 24 },
            new CultureDef { name = "Берёзовые хутора", motto = "Дом пахнет смолой и мёдом",
                story = "Лесные хутора: срубы из золотистых брёвен, резные наличники и крыши из деревянной дранки.",
                walls = Hx("#C29467", "#B98A60", "#CDA275"), roofs = Hx("#6B5446", "#7A604E", "#5B4636"), trim = H("#F1E6D4"), shutter = H("#4F7F5A"),
                wall = WallMat.Log, roof = RoofKind.Gable, pitch = 1.05f, shutters = true, flowers = true, plaza = 30 },
            new CultureDef { name = "Мыс Маяка", motto = "Свет, который ведёт домой",
                story = "Смотрители маяка и их соседи живут в белёных каменных домах под красной черепицей — их видно с моря издалека.",
                walls = Hx("#FBF6EE", "#F4F1EA"), roofs = Hx("#B5473A", "#C8664F"), wall = WallMat.Stone, roof = RoofKind.Gable, pitch = 1f, flowers = true, plaza = 24 },
            new CultureDef { name = "Хрустальный кряж", motto = "Камень помнит свет",
                story = "Камнерезы кряжа строят из серого камня и вставляют в карнизы светящиеся кристаллы — ночью дома мерцают голубым.",
                walls = Hx("#B9BBC2", "#A9ACB5", "#C6C8CE"), roofs = Hx("#4F6E8A", "#5A7FA3"), trim = H("#9FE3F0"), wall = WallMat.Stone, roof = RoofKind.Gable, pitch = 1.2f, lanterns = true, plaza = 28 },
            new CultureDef { name = "Мистмир", motto = "Туман на рассвете, кувшинки к обеду",
                story = "Рыбаки озера Мистмир живут в дощатых домиках под камышовыми крышами у самой воды.",
                walls = Hx("#B7C4C2", "#C9B79A"), roofs = Hx("#B8A47A", "#A8946A"), wall = WallMat.Planks, roof = RoofKind.Thatch, pitch = 1f, nets = true, plaza = 25 },
        };

        /// <summary>Культура поселения по номеру в Island.Settlements.</summary>
        static readonly Culture[] SettlementCulture = { Culture.Hartbrook, Culture.Wheat, Culture.Cherry, Culture.Frost, Culture.Stilt, Culture.Shell, Culture.Roots };

        public static Culture ZoneCulture(Zone z)
        {
            switch (z)
            {
                case Zone.Fields: return Culture.Wheat;
                case Zone.Blossom: return Culture.Cherry;
                case Zone.Frostpeak: return Culture.Frost;
                case Zone.Highlands: return Culture.Heather;
                case Zone.Coast: case Zone.Cape: return Culture.Cape;
                case Zone.Sunshell: return Culture.Shell;
                case Zone.Crystal: return Culture.Crystal;
                case Zone.Lake: return Culture.Lake;
                case Zone.Mosslight: return Culture.Moss;
                case Zone.Elderwood: return Culture.Roots;
                case Zone.Capital: return Culture.Hartbrook;
                case Zone.Valley: return Culture.Valley;
                default: return Culture.Birch;
            }
        }

        /// <summary>Чья культура в точке: поселение рядом — его, иначе — местности (зоны).</summary>
        public static Culture CultureAt(Vector2 p)
        {
            for (int i = 0; i < Island.Settlements.Length; i++)
            {
                var s = Island.Settlements[i];
                if ((p - s.c).magnitude < s.r * (i == 0 ? 1.8f : 1.9f)) return SettlementCulture[i];
            }
            if (Island.ValleyWeight(p.x, p.y) > 0.5f) return Culture.Valley;
            return ZoneCulture(Island.ZoneAt(p.x, p.y));
        }

        /// <summary>Название места для надписи при входе: поселение, долина или местность.</summary>
        public static string PlaceAt(Vector2 p, out string motto)
        {
            for (int i = 0; i < Island.Settlements.Length; i++)
            {
                var s = Island.Settlements[i];
                if ((p - s.c).magnitude < s.r * 1.15f) { motto = Cultures[(int)SettlementCulture[i]].motto; return s.name; }
            }
            if (Island.ValleyWeight(p.x, p.y) > 0.6f) { motto = Cultures[(int)Culture.Valley].motto; return "Лисья Долина"; }
            // острова в море — свои имена (по виду земли они «мыс», но к мысу Маяка отношения не имеют)
            int si = Island.SeaIsletAt(p.x, p.y, 1.3f);
            if (si >= 0 && si < Island.SeaIsletNames.Length)
            {
                motto = si == 0 ? "Птичий базар и солёный ветер" : si == 1 ? "Отсюда первыми видны паруса" : "Сюда рыбаки уходят до рассвета";
                return Island.SeaIsletNames[si];
            }
            var z = Island.ZoneAt(p.x, p.y);
            motto = ZoneMotto(z);
            return Island.ZoneNames.TryGetValue(z, out var n) ? n : "";
        }

        static string ZoneMotto(Zone z)
        {
            switch (z)
            {
                case Zone.Frostpeak: return "Снег, тишина и звёзды над пиками";
                case Zone.Elderwood: return "Лес, который старше памяти";
                case Zone.Mosslight: return "Мох светится, грибы шепчутся";
                case Zone.Fields: return "Золотые волны до самого горизонта";
                case Zone.Blossom: return "Холмы в розовом цвету";
                case Zone.Highlands: return "Вереск, ветер и древние камни";
                case Zone.Birchwood: return "Белые стволы и солнечные поляны";
                case Zone.Crystal: return "Скалы, полные света";
                case Zone.Lake: return "Туманное озеро с островками";
                case Zone.Cape: return "Край острова, где живёт маяк";
                case Zone.Sunshell: return "Тёплый песок и ракушки";
                case Zone.Coast: return "Шум прибоя";
                case Zone.Sea: return "Солёный ветер и далёкие паруса";
                case Zone.Capital: return "Окрестности столицы";
                default: return "Луга, где пасутся облака";
            }
        }

        public static CultureDef Def(int culture) => Cultures[Mathf.Clamp(culture, 0, Cultures.Length - 1)];

        /// <summary>Цвет с небольшим разбросом оттенка, насыщенности и яркости (у каждого дома — свой).</summary>
        static Color Jitter(Color c, int seed, float dh, float ds, float dv)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            h = Mathf.Repeat(h + (Hs(seed, 51, 1) - 0.5f) * 2f * dh, 1f);
            s = Mathf.Clamp01(s + (Hs(seed, 52, 1) - 0.5f) * 2f * ds);
            v = Mathf.Clamp01(v + (Hs(seed, 53, 1) - 0.5f) * 2f * dv);
            var r = Color.HSVToRGB(h, s, v); r.a = c.a; return r;
        }

        /// <summary>Насколько крыша культуры выступает за стены (свес, загнутые концы, камни) — для зазоров между домами.</summary>
        public static float EaveOf(int culture)
        {
            var c = Def(culture);
            switch (c.roof)
            {
                case RoofKind.Curved: return 0.9f;
                case RoofKind.Stones: return 0.8f;
                case RoofKind.Thatch: return 0.7f;
                default: return c.jetty ? 0.6f : 0.5f;
            }
        }

        /// <summary>Мощение площади поселения (номер вида земли).</summary>
        public static int PlazaSurf(int culture) => culture < 0 ? 24 : Def(culture).plaza;

        /// <summary>Облик дома: палитра культуры поверх облика его вида.</summary>
        static void ApplyCulture(ref Look k, CultureDef c, HouseKind kind, int seed)
        {
            // общий облик поселения, но каждый дом — свой: оттенок стен и крыши чуть гуляет (краска выцвела,
            // черепицу перекладывали), дверь и ставни — по вкусу хозяев, крыша — круче или положе
            k.wall = Jitter(Pick(c.walls, seed, 2), seed, 0.02f, 0.06f, 0.05f);
            k.roofA = Jitter(Pick(c.roofs, seed, 3), seed + 5, 0.015f, 0.08f, 0.07f);
            k.roofB = Color.Lerp(k.roofA, Color.black, 0.12f);
            if (c.trim.a > 0f) k.trim = c.trim;
            var doors = Hx("#7A4E2E", "#5A86B5", "#C8664F", "#5F8F5A", "#E0B04A", "#8E5A78", "#4F8F8A", "#B5473A");
            k.door = c.door.a > 0f && Hs(seed, 41, 2) < 0.5f ? c.door : Pick(doors, seed, 41);
            if (c.shutter.a > 0f) k.shutter = Hs(seed, 42, 2) < 0.6f ? c.shutter : Jitter(c.shutter, seed + 9, 0.08f, 0.1f, 0.1f);
            k.pitch *= 0.88f + Hs(seed, 43, 2) * 0.24f;
            k.shutters = c.shutters || k.shutters && c.wall != WallMat.ShellStone;
            k.flowers = c.flowers || k.flowers;
            k.frame = c.wall == WallMat.HalfTimber;
            if (kind != HouseKind.Beach) k.pitch = c.pitch * (0.92f + Hs(seed, 12, 9) * 0.16f);
        }

        /// <summary>Цвет стены по материалу культуры (p — точка в доме; u — вдоль стены, для узоров).</summary>
        static Color WallColor(CultureDef c, Look k, Vector3 p, float w, float d, float fh, int seed)
        {
            bool corner = Mathf.Abs(p.x) > w / 2 - 0.26f && Mathf.Abs(p.z) > d / 2 - 0.26f;
            float u = Mathf.Abs(Mathf.Abs(p.z) - d / 2) < 0.3f ? p.x + w / 2 : p.z + d / 2;
            bool ground = p.y < 0.5f + fh;
            if (c.stoneBase && ground && c.wall != WallMat.Stone)
            {
                int row = Mathf.FloorToInt(p.y * 2f), col = Mathf.FloorToInt((u + (row & 1) * 0.5f));
                return Pick(new[] { Stone, StoneWarm, StoneDark, Stone }, seed + col * 31 + row * 7, 4);
            }
            switch (c.wall)
            {
                case WallMat.HalfTimber:
                {
                    if (corner) return Timber;
                    float yr = Mathf.Repeat(p.y - 0.5f, fh);
                    if (yr < 0.26f || yr > fh - 0.26f) return Timber; // балки по этажам
                    float pu = Mathf.Repeat(u, 2.5f);
                    if (pu < 0.26f) return Timber; // стойки
                    if (Mathf.Abs(pu - yr / fh * 2.5f) < 0.2f && Hs(Mathf.FloorToInt(u / 2.5f), Mathf.FloorToInt(p.y / fh), seed) < 0.5f) return Timber; // раскосы
                    return k.wall;
                }
                case WallMat.Log:
                {
                    if (corner) return WoodDark;
                    int ring = Mathf.FloorToInt((p.y - 0.5f) * 4f);
                    return (ring & 1) == 0 ? k.wall : Color.Lerp(k.wall, Color.black, 0.14f);
                }
                case WallMat.Stone:
                {
                    if (corner) return Color.Lerp(k.wall, White, 0.35f);
                    int row = Mathf.FloorToInt(p.y * 2f), col = Mathf.FloorToInt((u + (row & 1) * 0.5f) / 0.75f);
                    float t = Hs(col, row, seed + 3);
                    return t < 0.3f ? Color.Lerp(k.wall, Color.black, 0.1f) : t > 0.85f ? Color.Lerp(k.wall, White, 0.2f) : k.wall;
                }
                case WallMat.ShellStone:
                {
                    if (corner) return k.trim;
                    float t = Hs(Mathf.FloorToInt(u * 4f), Mathf.FloorToInt(p.y * 4f), seed + 5);
                    if (t < 0.07f) return Pick(Hx("#F2B8B0", "#A8D8E0", "#F6D9A0", "#E6C6E8"), seed + Mathf.FloorToInt(u * 4f), 6);
                    return t < 0.3f ? Color.Lerp(k.wall, H("#E8DCC6"), 0.6f) : k.wall;
                }
                case WallMat.Planks:
                {
                    if (corner) return WoodDark;
                    int board = Mathf.FloorToInt(u * 4f);
                    float t = Hs(board, 3, seed);
                    return t < 0.33f ? Color.Lerp(k.wall, Color.black, 0.1f) : t > 0.8f ? Color.Lerp(k.wall, White, 0.12f) : k.wall;
                }
                default:
                    return corner ? k.trim : k.wall;
            }
        }

        /// <summary>Двускатная крыша со своей окраской скатов (конёк вдоль X).</summary>
        static void RoofShape(Vox v, float w, float d, float top, float pitch, float over, Func<Vector3, Color> skin, Color gable)
        {
            float hd = d * 0.5f + over, h = hd * pitch;
            v.Shape(V(-w * 0.5f - over, top, -hd), V(w * 0.5f + over, top + h + 0.3f, hd), p => Mathf.Abs(p.z) <= hd - (p.y - top) / pitch, p =>
            {
                float half = hd - (p.y - top) / pitch;
                bool shell = Mathf.Abs(p.z) > half - 0.55f || Mathf.Abs(p.x) > w * 0.5f;
                return shell ? skin(p) : gable;
            });
        }

        /// <summary>Крыша дома по культуре. Возвращает, где верх крыши (для трубы).</summary>
        static void CultureRoof(Vox v, CultureDef c, Look k, float w, float d, float top, int seed, out bool chimney)
        {
            chimney = true;
            float pitch = k.pitch;
            switch (c.roof)
            {
                case RoofKind.Thatch:
                {
                    // солома: толстый скруглённый конёк и свесы, вертикальные пряди
                    float over = 0.6f, hd = d * 0.5f + over, h = hd * pitch;
                    Color a = k.roofA, b = Color.Lerp(k.roofA, Color.black, 0.15f);
                    RoofShape(v, w, d, top, pitch, over, p => Hs(Mathf.FloorToInt(p.x * 4f), Mathf.FloorToInt(p.y * 1.5f), seed) < 0.3f ? b : a, k.wall);
                    v.Seg(V(-w / 2 - over + 0.2f, top + h - 0.2f, 0), V(w / 2 + over - 0.2f, top + h - 0.2f, 0), 0.42f, b);
                    foreach (float sz in new[] { -1f, 1f }) v.Seg(V(-w / 2 - over, top + 0.05f, sz * (hd - 0.2f)), V(w / 2 + over, top + 0.05f, sz * (hd - 0.2f)), 0.3f, a);
                    break;
                }
                case RoofKind.Curved:
                {
                    // выгнутая крыша: концы стрехи загнуты вверх, на коньке — завитки
                    float over = 0.5f, hd = d * 0.5f + over, h = hd * pitch;
                    RoofShape(v, w, d, top, pitch, over, p => Mathf.Repeat(p.y * 2.2f, 1f) < 0.5f ? k.roofA : k.roofB, k.wall);
                    v.Box(V(-w / 2 - over - 0.2f, top + h - 0.15f, -0.25f), V(w / 2 + over + 0.2f, top + h + 0.2f, 0.25f), k.roofB);
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        v.Seg(V(sx * (w / 2 + over + 0.1f), top + h + 0.05f, 0), V(sx * (w / 2 + over + 0.4f), top + h + 0.6f, 0), 0.16f, Gold);
                        foreach (float sz in new[] { -1f, 1f })
                            v.Seg(V(sx * (w / 2 + over - 0.2f), top + 0.1f, sz * (hd - 0.1f)), V(sx * (w / 2 + over + 0.3f), top + 0.75f, sz * (hd + 0.25f)), 0.18f, k.roofA);
                    }
                    break;
                }
                case RoofKind.Stones:
                {
                    // низкая широкая крыша из дранки, прижатая камнями от ветра
                    float over = 0.7f, hd = d * 0.5f + over;
                    RoofShape(v, w, d, top, pitch, over, p => Mathf.Repeat(p.x * 2f + (Mathf.FloorToInt(p.y * 3f) & 1) * 0.5f, 1f) < 0.5f ? k.roofA : k.roofB, k.wall);
                    for (float x = -w / 2; x <= w / 2 + 0.01f; x += 1.1f)
                        foreach (float sz in new[] { -1f, 1f })
                        {
                            float z = sz * hd * (0.35f + Hs(Mathf.FloorToInt(x * 3f), seed, 7) * 0.25f), y = top + (hd - Mathf.Abs(z)) * pitch;
                            v.Ball(V(x + (Hs(Mathf.FloorToInt(x * 3f), seed, 8) - 0.5f) * 0.4f, y + 0.05f, z), 0.24f + Hs(Mathf.FloorToInt(x * 3f), seed, 9) * 0.12f, Hs(Mathf.FloorToInt(x), seed, 10) < 0.5f ? Stone : StoneDark);
                        }
                    // резной белый край фронтона
                    foreach (float sx in new[] { -1f, 1f })
                        v.Shape(V(sx * (w / 2 + over) - 0.13f, top, -hd), V(sx * (w / 2 + over) + 0.13f, top + hd * pitch + 0.3f, hd),
                            p => Mathf.Abs(Mathf.Abs(p.z) - (hd - (p.y - top) / pitch)) < 0.3f, p => k.trim);
                    break;
                }
                case RoofKind.Turf:
                {
                    // дёрн: травяная крыша с цветами, снизу — деревянный край
                    float over = 0.4f;
                    var fl = Hx("#F27C9B", "#F6D365", "#FFF8EE", "#B98BE0");
                    RoofShape(v, w, d, top, pitch, over, p =>
                    {
                        float t = Hs(Mathf.FloorToInt(p.x * 4f), Mathf.FloorToInt(p.y * 4f), Mathf.FloorToInt(p.z * 4f) + seed);
                        return t < 0.06f ? Pick(fl, seed + Mathf.FloorToInt(p.x * 4f), 3) : t < 0.5f ? k.roofA : Color.Lerp(k.roofA, Color.black, 0.1f);
                    }, k.wall);
                    float hd = d * 0.5f + over;
                    foreach (float sz in new[] { -1f, 1f }) v.Box(V(-w / 2 - over, top - 0.25f, sz * hd - 0.2f), V(w / 2 + over, top + 0.05f, sz * hd + 0.2f), WoodDark);
                    break;
                }
                case RoofKind.Flat:
                {
                    // плоская крыша с парапетом-зубчиками; у части домов — купол или навес на крыше
                    chimney = false;
                    v.Box(V(-w / 2 - 0.15f, top, -d / 2 - 0.15f), V(w / 2 + 0.15f, top + 0.25f, d / 2 + 0.15f), k.trim);
                    v.Shape(V(-w / 2 - 0.15f, top + 0.25f, -d / 2 - 0.15f), V(w / 2 + 0.15f, top + 0.75f, d / 2 + 0.15f),
                        p => (Mathf.Abs(p.x) > w / 2 - 0.12f || Mathf.Abs(p.z) > d / 2 - 0.12f) && (p.y < top + 0.5f || Mathf.Repeat(p.x + p.z, 1f) < 0.5f), p => k.trim);
                    float t = Hs(seed, 13, 9);
                    if (t < 0.4f)
                    {
                        float cx = (Hs(seed, 14, 9) - 0.5f) * (w - 3f);
                        v.Cyl(V(cx, top + 0.25f, 0), 1.2f, 0.5f, k.wall);
                        v.Ball(V(cx, top + 0.75f, 0), new Vector3(1.2f, 1.1f, 1.2f), p => p.y < top + 0.75f ? (Color?)null : k.roofA);
                    }
                    else if (t < 0.8f)
                    {
                        // полосатый навес над террасой на крыше
                        float cx = (Hs(seed, 14, 9) - 0.5f) * (w - 3f);
                        foreach (float sx in new[] { -1f, 1f }) foreach (float sz in new[] { -1f, 1f }) v.Box(V(cx + sx * 1.1f - 0.1f, top + 0.25f, sz * 0.9f - 0.1f), V(cx + sx * 1.1f + 0.1f, top + 2f, sz * 0.9f + 0.1f), WoodDark);
                        v.Box(V(cx - 1.4f, top + 2f, -1.2f), V(cx + 1.4f, top + 2.2f, 1.2f), p => Mathf.Repeat(p.x, 0.75f) < 0.375f ? k.roofA : White);
                    }
                    break;
                }
                case RoofKind.Dormer:
                {
                    // крутая сланцевая крыша с мансардными окнами на скате к улице
                    float over = 0.4f, hd = d * 0.5f + over;
                    RoofShape(v, w, d, top, pitch, over, p => Mathf.Repeat(p.y * 2.6f, 1f) < 0.5f ? k.roofA : k.roofB, k.wall);
                    int n = w > 7.5f ? 2 : 1;
                    for (int i = 0; i < n; i++)
                    {
                        float cx = n == 1 ? (Hs(seed, 15, 9) - 0.5f) * (w - 3f) * 0.4f : (i == 0 ? -1 : 1) * w * 0.22f;
                        float zf = -d / 2 + 0.55f, y0 = top + (hd - Mathf.Abs(zf)) * pitch - 0.3f, y1 = y0 + 1.35f;
                        float zb = -(hd - (y1 + 0.3f - top) / pitch);
                        v.Box(V(cx - 0.7f, y0, zf), V(cx + 0.7f, y1, zb), k.wall);
                        v.Paint(V(cx - 0.45f, y0 + 0.3f, zf - 0.01f), V(cx + 0.45f, y1 - 0.2f, zf + 0.26f), p => Mathf.Abs(p.x - cx) > 0.3f || p.y < y0 + 0.5f ? k.trim : (Hs(seed, i, 16) < 0.6f ? WarmWin : Glass));
                        v.Shape(V(cx - 0.95f, y1, zf - 0.2f), V(cx + 0.95f, y1 + 0.75f, zb), p => Mathf.Abs(p.x - cx) <= 0.95f - (p.y - y1) * 1.2f, p => k.roofB);
                    }
                    // медный шпиль-флюгер у части домов
                    if (Hs(seed, 17, 9) < 0.3f) v.Seg(V(w * 0.3f, top + hd * pitch, 0), V(w * 0.3f, top + hd * pitch + 1.4f, 0), 0.1f, Patina);
                    break;
                }
                default:
                    v.Gable(w, d, top, pitch, k.roofA, k.roofB, k.wall, 0.45f);
                    break;
            }
        }

        /// <summary>Детали культуры у дома: фонарики под стрехой, сети на шестах.</summary>
        static void CultureExtras(Vox v, CultureDef c, Look k, float w, float d, float top, int seed)
        {
            if (c.lanterns)
            {
                var glow = c.trim.a > 0f && c.trim.b > c.trim.r ? Vox.Glow(H("#9FE3F0"), 0.95f) : Vox.Glow(H("#E5534B"), 0.9f);
                foreach (float sx in new[] { -1f, 1f })
                {
                    float x = sx * (w / 2 + 0.1f), z = -d / 2 - 0.45f;
                    v.Seg(V(x, top - 0.1f, z), V(x, top - 0.45f, z), 0.05f, WoodDark);
                    v.Ball(V(x, top - 0.75f, z), new Vector3(0.26f, 0.32f, 0.26f), q => glow);
                }
            }
            if (c.nets)
            {
                // сеть сушится на двух шестах у торца дома
                float x0 = w / 2 + 0.6f;
                v.Box(V(x0, 0f, -1.4f), V(x0 + 0.2f, 2.3f, -1.2f), WoodDark);
                v.Box(V(x0, 0f, 1.2f), V(x0 + 0.2f, 2.3f, 1.4f), WoodDark);
                v.Shape(V(x0 + 0.05f, 0.6f, -1.2f), V(x0 + 0.15f, 2.2f, 1.2f), q => Mathf.Repeat(q.z, 0.5f) < 0.13f || Mathf.Repeat(q.y, 0.5f) < 0.13f, q => H("#D9D2B8"));
            }
        }
    }
}
