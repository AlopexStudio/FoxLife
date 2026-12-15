using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>Постройки острова: дома разных деревень, башни, мосты, причалы, корабли, шары и чудеса.</summary>
    public partial class Landmarks
    {
        public enum HouseKind { Town, Shop, Farm, Cottage, Chalet, Beach, Stilt, Keeper }

        struct Look
        {
            public Color wall, roofA, roofB, trim, door, shutter;
            public bool frame, shutters, flowers;
            public float pitch;
        }

        /// <summary>Высота площадки под постройкой: верх — по самой высокой точке, низ фундамента — по самой низкой.</summary>
        static float Ground(Vector2 p, float w, float d, float yaw, out float low, Func<float, float, float> height = null)
        {
            var q = Quaternion.Euler(0, yaw, 0);
            float hi = float.MinValue; low = float.MaxValue;
            for (int i = -1; i <= 1; i++)
                for (int k = -1; k <= 1; k++)
                {
                    var o = q * new Vector3(i * w * 0.5f, 0, k * d * 0.5f);
                    float x = p.x + o.x, z = p.y + o.z;
                    float h = height == null ? G(x, z) : height(x, z);
                    hi = Mathf.Max(hi, h); low = Mathf.Min(low, h);
                }
            // на склоне дом врезается в гору, а не стоит на высокой тумбе
            return Mathf.Round(Mathf.Lerp(low, hi, 0.5f) * 4f) / 4f;
        }

        static Color Pick(Color[] a, int seed, int salt) => a[(int)(Hs(seed, salt, 5) * a.Length) % a.Length];

        static Look LookFor(HouseKind kind, int seed)
        {
            var k = new Look { trim = White, door = H("#8B5A35"), shutter = H("#6C9A8B"), pitch = 0.95f };
            float r = Hs(seed, 1, 9);
            switch (kind)
            {
                case HouseKind.Town: case HouseKind.Shop:
                    k.wall = Pick(Walls, seed, 2); k.roofA = Pick(RoofsA, seed, 3); k.frame = r < 0.3f; k.shutters = r > 0.55f; k.flowers = Hs(seed, 4, 9) > 0.4f;
                    k.shutter = Pick(new[] { H("#6C9A8B"), H("#5A7FA3"), H("#B65A45"), H("#E0B04E") }, seed, 6);
                    break;
                case HouseKind.Farm:
                    k.wall = r < 0.5f ? White : Cream; k.roofA = r < 0.6f ? H("#A65A3E") : H("#7A6A5A"); k.frame = true; k.flowers = r > 0.5f; k.pitch = 1.05f;
                    break;
                case HouseKind.Cottage:
                    k.wall = Pick(new[] { Cream, White, H("#F6DCE0"), H("#F4E3C6") }, seed, 2); k.roofA = Pick(new[] { H("#D98B9C"), H("#C8664F"), H("#B56C86"), H("#E3A3A0") }, seed, 3);
                    k.frame = r < 0.6f; k.shutters = true; k.flowers = true; k.shutter = H("#E7A2B5"); k.pitch = 1.1f;
                    break;
                case HouseKind.Chalet:
                    k.wall = r < 0.5f ? WoodLight : H("#B98A60"); k.roofA = r < 0.5f ? H("#5B4636") : H("#6B5446"); k.trim = H("#F1E6D4"); k.shutters = true; k.shutter = H("#B5473A"); k.pitch = 1.35f; k.flowers = true;
                    break;
                case HouseKind.Beach:
                    k.wall = Pick(new[] { H("#F7C8C0"), H("#BFE3EC"), H("#FBE7A8"), H("#CDEBCF"), H("#E6D3F2") }, seed, 2); k.roofA = White; k.pitch = 0.55f;
                    break;
                case HouseKind.Stilt:
                    k.wall = r < 0.5f ? H("#C9A47A") : H("#B7D3E0"); k.roofA = r < 0.5f ? H("#4F7FA3") : H("#D27A4E"); k.pitch = 0.85f; k.shutters = r > 0.5f; k.shutter = H("#E8D8B5");
                    break;
                case HouseKind.Keeper:
                    k.wall = White; k.roofA = H("#B5473A"); k.pitch = 1f; k.flowers = true;
                    break;
            }
            k.roofB = Color.Lerp(k.roofA, Color.black, 0.12f);
            return k;
        }

        // ---------- дом ----------

        public void House(Vector2 p, float yaw, int seed, HouseKind kind, int culture)
        {
            if (captureMesh == null) WorldFile.RequireBake();
            if (Rec("House", p, yaw, seed, kind, culture)) return;
            HouseSize(kind, seed, out float w, out float d, out int floors);
            var look = LookFor(kind, seed);
            if (culture >= 0) ApplyCulture(ref look, Def(culture), kind, seed);
            float y0, found;
            if (kind == HouseKind.Stilt) { y0 = Mathf.Max(1.75f, Ground(p, w + 1f, d + 3f, yaw, out _, captureHeight) + 0.5f); found = 0; }
            else { y0 = Ground(p, w + 1f, d + 1f, yaw, out float low, captureHeight); found = y0 - low + 0.8f; }
            // у части домов — пристройка сбоку: основной объём и пониже крыло со своей крышей (ступенчатый, Г-образный
            // силуэт), в том же габарите — соседи и участок не задеты
            if (culture >= 0 && w >= 7f && kind != HouseKind.Stilt && kind != HouseKind.Beach && kind != HouseKind.Shop && Hs(seed, 71, 3) < 0.32f)
            {
                float wm = Mathf.Round(w * 0.62f * 4f) / 4f, ww = w - wm, dw = Mathf.Round(d * (0.7f + Hs(seed, 72, 3) * 0.25f) * 4f) / 4f;
                float side = Hs(seed, 73, 3) < 0.5f ? -1f : 1f;
                var right = new Vector2(Mathf.Cos(yaw * Mathf.Deg2Rad), -Mathf.Sin(yaw * Mathf.Deg2Rad));
                var fwd = Dir(yaw);
                var pm = p + right * (-side * ww * 0.5f);
                var pw = p + right * (side * wm * 0.5f) + fwd * ((d - dw) * 0.5f); // крыло отступает от улицы назад
                BuildHouseAt(pm, yaw, seed, kind, wm, d, floors, look, y0, found, culture);
                var lw = look; lw.pitch *= 0.85f;
                BuildHouseAt(pw, yaw + 90f, seed + 7, kind, dw, ww, 1, lw, y0, found, culture); // конёк крыла поперёк главного
                return;
            }
            BuildHouseAt(p, yaw, seed, kind, w, d, floors, look, y0, found, culture);
        }

        /// <summary>Размер дома (ширина по фасаду, глубина, этажи) — его знает и план (участок, место на улице), и сборка.</summary>
        public static void HouseSize(HouseKind kind, int seed, out float w, out float d, out int floors)
        {
            switch (kind)
            {
                case HouseKind.Beach: w = 3.2f + Hs(seed, 1, 1) * 0.8f; d = 3f; floors = 1; break;
                case HouseKind.Stilt: w = 5f + Hs(seed, 1, 1) * 1.5f; d = 4.5f; floors = 1; break;
                case HouseKind.Chalet: w = 6.5f + Hs(seed, 1, 1) * 2f; d = 5.5f + Hs(seed, 2, 1) * 1.5f; floors = 2; break;
                case HouseKind.Town: case HouseKind.Shop:
                    w = 5.5f + Hs(seed, 1, 1) * 3.5f; d = 5f + Hs(seed, 2, 1) * 2f; floors = Hs(seed, 3, 1) < 0.25f ? 1 : Hs(seed, 3, 1) < 0.8f ? 2 : 3; break;
                default: w = 5.5f + Hs(seed, 1, 1) * 2.5f; d = 4.8f + Hs(seed, 2, 1) * 1.5f; floors = Hs(seed, 3, 1) < 0.55f ? 1 : 2; break;
            }
            if (d > w) { var t = w; w = d; d = t; }
            w = Mathf.Round(w * 4f) / 4f; d = Mathf.Round(d * 4f) / 4f;
        }

        void BuildHouseAt(Vector2 p, float yaw, int seed, HouseKind kind, float w, float d, int floors, Look look,
            float y0, float found, int culture)
        {
            float top = 0.5f + floors * 2.5f, roofH = (d * 0.5f + 0.4f) * look.pitch;
            float stiltDown = kind == HouseKind.Stilt ? y0 + 2.6f : 0f; // сваи до дна (на берегу уходят в землю)
            var v = new Vox(V(-w / 2 - 2f, -found - stiltDown - 0.5f, -d / 2 - 2.5f), V(w / 2 + 2f, top + roofH + 3f, d / 2 + 2.5f), 0.25f, seed);
            BuildHouse(v, w, d, floors, look, seed, found, kind, culture);
            if (kind == HouseKind.Stilt)
            {
                // сваи до дна и мостки к берегу
                foreach (var sx in new[] { -w / 2 + 0.3f, w / 2 - 0.3f })
                    foreach (var sz in new[] { -d / 2 + 0.3f, d / 2 - 0.3f, 0f })
                        v.Box(V(sx - 0.2f, -stiltDown, sz - 0.2f), V(sx + 0.2f, 0.5f, sz + 0.2f), WoodDark);
                v.Box(V(-w / 2 - 0.5f, 0.25f, -d / 2 - 2.4f), V(w / 2 + 0.5f, 0.5f, -d / 2), p2 => Mathf.Repeat(p2.x, 0.75f) < 0.25f ? WoodDark : Wood);
            }
            Mesh(v, "дом", V(p.x, y0, p.y), yaw);
        }

        static void BuildHouse(Vox v, float w, float d, int floors, Look k, int seed, float found, HouseKind kind, int culture = -1)
        {
            const float fh = 2.5f;
            float top = 0.5f + floors * fh;
            var cd = culture >= 0 ? Def(culture) : null;
            // верхние этажи нависают над улицей (фахверк столицы): на четверть метра спереди и сзади
            float jet = cd != null && cd.jetty && floors > 1 ? 0.25f : 0f;
            // цоколь
            if (found > 0)
                v.Box(V(-w / 2 - 0.25f, -found, -d / 2 - 0.25f), V(w / 2 + 0.25f, 0.5f, d / 2 + 0.25f), p => ((Mathf.FloorToInt(p.x * 2f) + Mathf.FloorToInt(p.y * 4f) * 3 + Mathf.FloorToInt(p.z * 2f)) & 1) == 0 ? Stone : StoneDark);
            else v.Box(V(-w / 2 - 0.25f, 0f, -d / 2 - 0.25f), V(w / 2 + 0.25f, 0.5f, d / 2 + 0.25f), p => Mathf.Repeat(p.x, 0.75f) < 0.25f ? WoodDark : Wood);
            bool stripes = kind == HouseKind.Beach;
            // стены: у культуры — свой материал (фахверк, сруб, камень, ракушечник, доски)
            if (cd != null)
            {
                v.Box(V(-w / 2, 0.5f, -d / 2), V(w / 2, 0.5f + fh, d / 2), p => WallColor(cd, k, p, w, d, fh, seed));
                if (floors > 1)
                {
                    v.Box(V(-w / 2, 0.5f + fh, -d / 2 - jet), V(w / 2, top, d / 2 + jet), p => WallColor(cd, k, p, w, d + 2f * jet, fh, seed));
                    if (jet > 0f) v.Box(V(-w / 2, 0.5f + fh - 0.25f, -d / 2 - jet), V(w / 2, 0.5f + fh, d / 2 + jet), Timber); // балка под выступом
                }
            }
            else v.Box(V(-w / 2, 0.5f, -d / 2), V(w / 2, top, d / 2), p =>
            {
                bool corner = Mathf.Abs(p.x) > w / 2 - 0.26f && Mathf.Abs(p.z) > d / 2 - 0.26f;
                bool band = p.y > 1f && Mathf.Repeat(p.y - 0.5f, fh) < 0.26f;
                if (k.frame && (corner || band)) return Timber;
                if (corner) return k.trim;
                if (stripes && Mathf.Repeat(p.x + p.z, 1f) < 0.5f) return White;
                if (kind == HouseKind.Chalet && p.y < 0.5f + fh) return StoneWarm;
                return k.wall;
            });
            // окна по всем сторонам; на первом этаже спереди — дверь
            float doorX = (Hs(seed, 7, 3) - 0.5f) * (w - 3f) * 0.6f;
            for (int f = 0; f < floors; f++)
            {
                float wy0 = 0.5f + f * fh + 0.8f, wy1 = wy0 + 1.25f;
                for (int side = 0; side < 4; side++)
                {
                    float len = side < 2 ? w : d;
                    Vector3 along = side < 2 ? Vector3.right : Vector3.forward;
                    Vector3 outN = side == 0 ? Vector3.back : side == 1 ? Vector3.forward : side == 2 ? Vector3.left : Vector3.right;
                    float dj = d / 2 + (f > 0 ? jet : 0f);
                    Vector3 face = side == 0 ? V(0, 0, -dj) : side == 1 ? V(0, 0, dj) : side == 2 ? V(-w / 2, 0, 0) : V(w / 2, 0, 0);
                    int n = Mathf.Max(1, Mathf.FloorToInt((len - 1.2f) / 2.1f));
                    for (int i = 0; i < n; i++)
                    {
                        float u = -len / 2 + len / n * (i + 0.5f);
                        if (side == 0 && f == 0 && Mathf.Abs(u - doorX) < 1.4f) continue;
                        bool lit = Hs(seed + i * 7 + side * 31, f, 11) < 0.55f;
                        bool big = kind == HouseKind.Shop && f == 0 && side == 0;
                        Window(v, face + along * u, along, outN, big ? 0.9f : 0.5f, wy0 - (big ? 0.3f : 0f), wy1, lit ? WarmWin : Glass, k.trim,
                            k.shutters && !big ? k.shutter : (Color?)null, k.flowers && f > 0 || k.flowers && side != 0 && Hs(seed, i, side) > 0.5f, seed + i + side * 13);
                    }
                }
            }
            // дверь с козырьком и ступенькой
            v.Paint(V(doorX - 0.55f, 0.5f, -d / 2 - 0.01f), V(doorX + 0.55f, 2.6f, -d / 2 + 0.3f), p =>
                Mathf.Abs(p.x - doorX) > 0.38f || p.y > 2.35f ? k.trim : Mathf.Abs(p.x - doorX) < 0.13f && p.y < 2.2f ? Color.Lerp(k.door, Color.black, 0.15f) : k.door);
            v.Box(V(doorX - 0.7f, 2.6f, -d / 2 - 0.55f), V(doorX + 0.7f, 2.85f, -d / 2), k.roofA);
            v.Box(V(doorX - 0.75f, 0.25f, -d / 2 - 0.6f), V(doorX + 0.75f, 0.5f, -d / 2), Stone);
            if (kind == HouseKind.Shop)
            {
                // полосатый навес над витриной
                var aw = Pick(new[] { H("#D9534F"), H("#5A8FC2"), H("#5FAE77"), H("#E8A83E"), H("#B572B8") }, seed, 8);
                v.Box(V(-w / 2 + 0.25f, 2.55f, -d / 2 - 1.1f), V(w / 2 - 0.25f, 2.8f, -d / 2), p => Mathf.Repeat(p.x, 1f) < 0.5f ? aw : White);
                v.Box(V(-w / 2 + 0.25f, 2.3f, -d / 2 - 1.1f), V(w / 2 - 0.25f, 2.55f, -d / 2 - 0.85f), p => Mathf.Repeat(p.x, 1f) < 0.5f ? aw : White);
            }
            if (kind == HouseKind.Chalet && floors > 1)
            {
                // балкон
                float by = 0.5f + fh;
                v.Box(V(-w / 2 + 0.5f, by - 0.25f, -d / 2 - 1.2f), V(w / 2 - 0.5f, by, -d / 2), Wood);
                v.Box(V(-w / 2 + 0.5f, by, -d / 2 - 1.2f), V(w / 2 - 0.5f, by + 0.9f, -d / 2 - 0.95f), p => Mathf.Repeat(p.x, 0.5f) < 0.25f ? WoodDark : Wood);
            }
            // свои черты дома (не у всех): лоджия в углу фасада, балкон, плющ по стене, слуховое окно на крыше
            if (cd != null && kind != HouseKind.Beach && kind != HouseKind.Stilt && kind != HouseKind.Shop)
                HouseQuirks(v, w, d, floors, k, seed, doorX, fh);
            // крыша и труба
            bool chimney = true;
            float dr = d + 2f * jet;
            if (cd != null) { CultureRoof(v, cd, k, w, dr, top, seed, out chimney); CultureExtras(v, cd, k, w, d, 0.5f + fh, seed); }
            else v.Gable(w, d, top, k.pitch, k.roofA, k.roofB, k.frame ? k.wall : k.wall, 0.45f);
            if (chimney && kind != HouseKind.Beach && Hs(seed, 9, 9) < 0.8f)
            {
                float cx = (Hs(seed, 10, 9) - 0.5f) * (w - 2f), cz = (Hs(seed, 11, 9) > 0.5f ? 1 : -1) * dr * 0.18f;
                float roofAt = top + (dr * 0.5f + 0.45f - Mathf.Abs(cz)) * k.pitch;
                v.Box(V(cx - 0.4f, top, cz - 0.4f), V(cx + 0.4f, roofAt + 0.9f, cz + 0.4f), p => p.y > roofAt + 0.6f ? StoneDark : H("#B8735A"));
            }
        }

        /// <summary>
        /// Черты, которые делают дом в поселении своим (облик культуры — общий, а дома не под копирку):
        /// лоджия в углу фасада (угол вынут, на углу — столб и перила), балкон второго этажа, плющ по стене,
        /// слуховое окно над фасадом. Всё — внутри габарита дома (участок и соседи не задеты).
        /// </summary>
        static void HouseQuirks(Vox v, float w, float d, int floors, Look k, int seed, float doorX, float fh)
        {
            // лоджия: в углу фасада, подальше от двери
            if (w >= 6.5f && Hs(seed, 61, 1) < 0.3f)
            {
                float sx = doorX > 0f ? -1f : 1f, lw = 2.25f, ld = 1.5f;
                float x0 = sx > 0 ? w / 2 - lw : -w / 2, x1 = sx > 0 ? w / 2 : -w / 2 + lw;
                v.Erase(V(x0, 0.75f, -d / 2 - 0.3f), V(x1, 0.5f + fh, -d / 2 + ld));
                // внутренние стенки лоджии и пол из досок
                v.Box(V(sx > 0 ? x0 : x1 - 0.25f, 0.5f, -d / 2), V(sx > 0 ? x0 + 0.25f : x1, 0.5f + fh, -d / 2 + ld), k.wall);
                v.Box(V(x0, 0.5f, -d / 2 + ld - 0.25f), V(x1, 0.5f + fh, -d / 2 + ld), k.wall);
                v.Box(V(x0, 0.5f, -d / 2), V(x1, 0.75f, -d / 2 + ld), p => Mathf.Repeat(p.x, 0.5f) < 0.25f ? WoodLight : Wood);
                // окно и дверь в глубине
                v.Paint(V((x0 + x1) / 2 - 0.5f, 0.75f, -d / 2 + ld - 0.3f), V((x0 + x1) / 2 + 0.5f, 2.3f, -d / 2 + ld + 0.01f), p => p.y > 2.05f || Mathf.Abs(p.x - (x0 + x1) / 2) > 0.38f ? k.trim : (Color?)WarmWin);
                // столб на углу и перила
                float cx = sx > 0 ? w / 2 - 0.15f : -w / 2 + 0.15f;
                v.Box(V(cx - 0.15f, 0.5f, -d / 2 - 0.15f), V(cx + 0.15f, 0.5f + fh, -d / 2 + 0.15f), k.trim);
                v.Box(V(x0, 0.75f, -d / 2 - 0.12f), V(x1, 1.6f, -d / 2 + 0.1f), p => Mathf.Repeat(p.x, 0.5f) < 0.25f || p.y > 1.4f ? k.trim : (Color?)null);
            }
            // балкон второго этажа с цветами
            if (floors > 1 && Hs(seed, 62, 1) < 0.28f)
            {
                float bx = (Hs(seed, 63, 1) - 0.5f) * (w - 3f), by = 0.5f + fh;
                v.Box(V(bx - 1.1f, by - 0.2f, -d / 2 - 0.75f), V(bx + 1.1f, by, -d / 2), Wood);
                v.Box(V(bx - 1.1f, by, -d / 2 - 0.75f), V(bx + 1.1f, by + 0.85f, -d / 2 - 0.55f), p => p.y > by + 0.65f ? k.trim : Mathf.Repeat(p.x, 0.5f) < 0.25f ? k.trim : (Color?)null);
                v.Box(V(bx - 1f, by + 0.85f, -d / 2 - 0.75f), V(bx + 1f, by + 1.05f, -d / 2 - 0.55f), p => Hs(Mathf.FloorToInt(p.x * 4f), seed, 3) < 0.5f ? H("#F27C9B") : Leaf);
            }
            // плющ по стене — пятном от земли вверх
            if (Hs(seed, 64, 1) < 0.18f)
            {
                float side = Hs(seed, 65, 1) < 0.5f ? -1f : 1f, iz = (Hs(seed, 66, 1) - 0.5f) * d * 0.6f;
                v.Paint(V(side * w / 2 - 0.3f, 0.5f, iz - 1.6f), V(side * w / 2 + 0.3f, 0.5f + fh * Mathf.Min(floors, 2) * 0.85f, iz + 1.6f), p =>
                {
                    float r = new Vector2(p.z - iz, (p.y - 0.5f) * 0.6f).magnitude;
                    return Hs(Mathf.FloorToInt(p.y * 4f), Mathf.FloorToInt(p.z * 4f), seed) < 1.2f - r * 0.55f ? (Hs(Mathf.FloorToInt(p.y * 4f), 3, Mathf.FloorToInt(p.z * 4f)) < 0.5f ? Leaf : H("#5E8F4A")) : (Color?)null;
                });
            }
        }

        static void Window(Vox v, Vector3 c, Vector3 along, Vector3 outN, float hw, float y0, float y1, Color glass, Color frame, Color? shutter, bool flowers, int seed)
        {
            Vector3 a = c - along * (hw + 0.3f) - outN * 0.3f, b = c + along * (hw + 0.3f) + outN * 0.01f;
            v.Paint(V(Mathf.Min(a.x, b.x), y0, Mathf.Min(a.z, b.z)), V(Mathf.Max(a.x, b.x), y1, Mathf.Max(a.z, b.z)), p =>
            {
                float u = Mathf.Abs(Vector3.Dot(p - c, along));
                if (u > hw) return shutter.HasValue && u < hw + 0.3f ? shutter : (Color?)null;
                if (u > hw - 0.26f || p.y < y0 + 0.25f || p.y > y1 - 0.25f) return frame;
                return glass;
            }, p => Mathf.Abs(Vector3.Dot(p - c, along)) <= hw || shutter.HasValue);
            // подоконник и ящик с цветами
            Vector3 s0 = c - along * hw, s1 = c + along * hw + outN * 0.26f;
            v.Box(V(Mathf.Min(s0.x, s1.x), y0 - 0.2f, Mathf.Min(s0.z, s1.z)), V(Mathf.Max(s0.x, s1.x), y0 + 0.05f, Mathf.Max(s0.z, s1.z)), frame);
            if (flowers)
            {
                var fl = new[] { H("#F27C9B"), H("#E8504A"), H("#F6D365"), H("#F6F0FF"), H("#B98BE0") };
                v.Box(V(Mathf.Min(s0.x, s1.x), y0 + 0.05f, Mathf.Min(s0.z, s1.z)), V(Mathf.Max(s0.x, s1.x), y0 + 0.3f, Mathf.Max(s0.z, s1.z)),
                    p => Hs(Mathf.FloorToInt(p.x * 4f), seed, Mathf.FloorToInt(p.z * 4f)) < 0.55f ? Pick(fl, seed + Mathf.FloorToInt((p.x + p.z) * 4f), 1) : Leaf);
            }
        }

        // ---------- часовая башня столицы ----------

        public void ClockTower(Vector2 p, float yaw)
        {
            if (Rec("ClockTower", p, yaw)) return;
            float y0 = Ground(p, 7f, 7f, yaw, out float low, captureHeight), found = y0 - low + 1f;
            var v = new Vox(V(-4.5f, -found - 0.5f, -4.5f), V(4.5f, 38f, 4.5f), 0.25f, 77);
            v.Box(V(-3.5f, -found, -3.5f), V(3.5f, 1f, 3.5f), StoneDark);
            v.Box(V(-3f, 1f, -3f), V(3f, 20f, 3f), q =>
            {
                bool corner = Mathf.Abs(q.x) > 2.6f && Mathf.Abs(q.z) > 2.6f;
                if (corner) return ((Mathf.FloorToInt(q.y * 2f)) & 1) == 0 ? White : Stone;
                if (Mathf.Repeat(q.y, 4f) < 0.25f) return StoneDark;
                return ((Mathf.FloorToInt(q.y * 2f) + Mathf.FloorToInt((q.x + q.z) * 1.5f)) & 1) == 0 ? StoneWarm : Stone;
            });
            // арка двери и узкие окна
            v.Paint(V(-0.9f, 1f, -3.1f), V(0.9f, 3.6f, -2.7f), q => (q.y > 3.0f && Mathf.Abs(q.x) > 0.5f) ? StoneDark : (Color?)H("#7A4E2E"));
            for (int s = 0; s < 4; s++)
            {
                var n = Quaternion.Euler(0, s * 90f, 0);
                for (float y = 7f; y < 18f; y += 4f)
                {
                    var c = n * V(0, 0, -3f);
                    v.Paint(V(Mathf.Min(c.x, c.x) - 0.5f, y, c.z - 0.5f) + Vector3.zero, V(c.x + 0.5f, y + 1.5f, c.z + 0.5f), q => WarmWin,
                        q => Mathf.Abs(Vector3.Dot(q, n * Vector3.right)) < 0.3f && Vector3.Dot(q, n * Vector3.back) > 2.7f);
                }
            }
            // часовой ярус с циферблатами
            v.Box(V(-3.5f, 20f, -3.5f), V(3.5f, 20.5f, 3.5f), White);
            v.Box(V(-3.25f, 20.5f, -3.25f), V(3.25f, 25f, 3.25f), q => Mathf.Abs(q.x) > 2.95f && Mathf.Abs(q.z) > 2.95f ? Timber : Cream);
            v.Box(V(-3.5f, 25f, -3.5f), V(3.5f, 25.5f, 3.5f), White);
            for (int s = 0; s < 4; s++)
            {
                var rot = Quaternion.Euler(0, s * 90f, 0);
                Vector3 outN = rot * Vector3.back, right = rot * Vector3.right;
                var cc = V(0, 22.75f, 0) + outN * 3.25f;
                v.Box(Vector3.Min(cc - right * 2f - Vector3.up * 2f, cc - right * 2f - Vector3.up * 2f + outN * 0.3f), Vector3.Max(cc + right * 2f + Vector3.up * 2f, cc + right * 2f + Vector3.up * 2f + outN * 0.3f), q =>
                {
                    var dd = q - cc; float x = Vector3.Dot(dd, right), y = dd.y, r = Mathf.Sqrt(x * x + y * y);
                    if (r > 1.95f) return null;
                    if (r > 1.6f) return Gold;
                    // стрелки: минутная вверх, часовая на «десять»
                    if (Mathf.Abs(x) < 0.14f && y > -0.1f && y < 1.4f) return H("#2E2A2A");
                    var hd = new Vector2(-0.85f, 0.5f).normalized; float along = x * hd.x + y * hd.y, perp = Mathf.Abs(-x * hd.y + y * hd.x);
                    if (along > -0.1f && along < 0.95f && perp < 0.15f) return H("#2E2A2A");
                    if (r > 1.25f && Mathf.Repeat(Mathf.Atan2(x, y) * Mathf.Rad2Deg + 15f, 30f) < 7f) return H("#2E2A2A");
                    return Vox.Glow(H("#FFF7E4"), 0.5f);
                });
            }
            // звонница: столбы по углам и колокол
            foreach (var sx in new[] { -1f, 1f }) foreach (var sz in new[] { -1f, 1f })
                    v.Box(V(sx * 2.9f - 0.45f, 25.5f, sz * 2.9f - 0.45f), V(sx * 2.9f + 0.45f, 28.5f, sz * 2.9f + 0.45f), White);
            v.Ball(V(0, 26.8f, 0), new Vector3(1f, 1.1f, 1f), q => q.y < 26f ? null : (Color?)Gold);
            v.Box(V(-3.4f, 28.5f, -3.4f), V(3.4f, 29f, 3.4f), StoneDark);
            v.Hip(6.8f, 6.8f, 29f, 7.5f, Patina, PatinaB, 0.2f);
            v.Seg(V(0, 36f, 0), V(0, 37.8f, 0), 0.15f, Gold);
            v.Ball(V(0, 36.3f, 0), 0.35f, Gold);
            Mesh(v, "Часовая башня Хартбрука", V(p.x, y0, p.y), yaw);
        }

        // ---------- библиотека с куполом ----------

        public void DomeHall(Vector2 p, float yaw)
        {
            if (Rec("DomeHall", p, yaw)) return;
            const float w = 15f, d = 11f;
            float y0 = Ground(p, w + 3f, d + 4f, yaw, out float low, captureHeight), found = y0 - low + 1f;
            var v = new Vox(V(-w / 2 - 1f, -found - 0.5f, -d / 2 - 4f), V(w / 2 + 1f, 21f, d / 2 + 1f), 0.25f, 91);
            v.Box(V(-w / 2 - 0.5f, -found, -d / 2 - 3.5f), V(w / 2 + 0.5f, 1f, d / 2 + 0.5f), Stone);
            // ступени
            for (int i = 0; i < 3; i++) v.Box(V(-4f, 0.25f + i * 0.25f - 0.25f, -d / 2 - 3.5f + i * 0.4f), V(4f, 0.5f + i * 0.25f - 0.25f, -d / 2 - 2f), StoneWarm);
            v.Box(V(-w / 2, 1f, -d / 2), V(w / 2, 8f, d / 2), q => Mathf.Repeat(q.y, 3.5f) < 0.26f ? White : Cream);
            v.Box(V(-w / 2 - 0.3f, 8f, -d / 2 - 0.3f), V(w / 2 + 0.3f, 8.75f, d / 2 + 0.3f), White);
            // высокие окна
            for (int side = 0; side < 2; side++)
                for (int i = 0; i < 5; i++)
                {
                    float x = -w / 2 + w / 5f * (i + 0.5f);
                    float z = side == 0 ? -d / 2 : d / 2;
                    v.Paint(V(x - 0.6f, 2f, z - 0.3f), V(x + 0.6f, 6.5f, z + 0.3f), q => q.y > 6f || Mathf.Abs(q.x - x) > 0.4f ? White : (i % 2 == 0 ? WarmWin : Glass));
                }
            // портик: колонны и фронтон
            for (int i = 0; i < 6; i++)
            {
                float x = -5f + i * 2f;
                v.Cyl(V(x, 1f, -d / 2 - 1.6f), 0.4f, 7f, White);
            }
            v.Box(V(-6f, 8f, -d / 2 - 2.2f), V(6f, 8.75f, -d / 2), White);
            v.Shape(V(-6.2f, 8.75f, -d / 2 - 2.2f), V(6.2f, 11f, -d / 2), q => Mathf.Abs(q.x) < 6.2f - (q.y - 8.75f) * 2.7f, q => Mathf.Abs(q.x) > 5.9f - (q.y - 8.75f) * 2.7f ? Patina : Cream);
            v.Box(V(-w / 2, 8.75f, -d / 2), V(w / 2, 9.5f, d / 2), Cream);
            // барабан и купол с рёбрами
            v.Cyl(V(0, 9.5f, 0.5f), 3.9f, 2f, q => Mathf.Repeat(Mathf.Atan2(q.x, q.z - 0.5f) * Mathf.Rad2Deg, 30f) < 9f ? White : (Color)WarmWin);
            v.Ball(V(0, 11.5f, 0.5f), new Vector3(4.1f, 4.4f, 4.1f), q => q.y < 11.5f ? null : (Color?)(Mathf.Repeat(Mathf.Atan2(q.x, q.z - 0.5f) * Mathf.Rad2Deg, 30f) < 5f ? PatinaB : Patina));
            v.Cyl(V(0, 15.7f, 0.5f), 0.8f, 1.4f, q => (Color)Lamp);
            v.Cyl(V(0, 17.1f, 0.5f), 1f, 0.5f, Patina, 0.2f);
            v.Ball(V(0, 17.9f, 0.5f), 0.35f, Gold);
            Mesh(v, "Библиотека с куполом", V(p.x, y0, p.y), yaw);
        }

        // ---------- фонтан ----------

        public void Fountain(Vector2 p)
        {
            if (Rec("Fountain", p)) return;
            float y0 = Mathf.Round(ModelHeight(p) * 4f) / 4f;
            var v = new Vox(V(-4f, -1f, -4f), V(4f, 5f, 4f), 0.25f, 5);
            v.Cyl(V(0, -0.75f, 0), 3.4f, 1.5f, Stone);
            v.Erase(V(-3.2f, 0.25f, -3.2f), V(3.2f, 1f, 3.2f), q => q.x * q.x + q.z * q.z < 2.95f * 2.95f);
            v.Cyl(V(0, 0f, 0), 2.95f, 0.5f, Vox.Glow(H("#8FD0EA"), 0.25f));
            v.Cyl(V(0, 0.5f, 0), 0.55f, 1.6f, StoneWarm);
            v.Cyl(V(0, 2.1f, 0), 1.4f, 0.35f, Stone, 1.6f);
            v.Cyl(V(0, 2.45f, 0), 0.35f, 1f, StoneWarm);
            v.Ball(V(0, 3.6f, 0), 0.45f, Gold);
            // струи
            for (int i = 0; i < 6; i++)
            {
                var a = Dir(i * 60f);
                v.Seg(V(a.x * 1.3f, 2.5f, a.y * 1.3f), V(a.x * 2.4f, 0.6f, a.y * 2.4f), 0.13f, Vox.Glow(H("#CFEFFB"), 0.3f));
            }
            Mesh(v, "Фонтан", V(p.x, y0, p.y), 0);
        }

        // ---------- каменный мост ----------

        /// <summary>
        /// Мост по размеру пути (kind): 0 — бревно через ручей (едва заметная тропка), 1 — деревянный мостик с перилами
        /// (тропа), 2 — каменный мостик с тумбами (оживлённая тропа, улица), 3 — большой каменный мост с фонарями
        /// (дорога). Все — проходимые для лисичек (BridgeMark).
        /// </summary>
        public void Bridge(Vector2 p, float yaw, float length, float width, int kind)
        {
            if (Rec("Bridge", p, yaw, length, width, kind)) return;
            if (kind < 3) { SmallBridge(p, yaw, length, width, kind); return; }
            float bank = Mathf.Max(1.2f, Mathf.Round(Mathf.Max(ModelHeight(p + Dir(yaw) * length * 0.5f), ModelHeight(p - Dir(yaw) * length * 0.5f)) * 4f) / 4f);
            float L = length * 0.5f;
            // концы моста — пандусами до земли за бровкой берега (иначе между настилом и улицей остаётся уступ)
            float gA = ModelHeight(p - Dir(yaw) * (L + 1f)) - bank, gB = ModelHeight(p + Dir(yaw) * (L + 1f)) - bank;
            float rA = Mathf.Clamp(Mathf.Abs(gA) / 0.3f, 1f, 4f), rB = Mathf.Clamp(Mathf.Abs(gB) / 0.3f, 1f, 4f);
            var v = new Vox(V(-width / 2 - 0.5f, -bank - 2.5f, -L - rA - 0.5f), V(width / 2 + 0.5f, 4f, L + rB + 0.5f), 0.25f, 3);
            Func<float, float> deck = z => 1.2f * (1f - (z / L) * (z / L));
            Func<float, float> ramp = z => z < 0 ? Mathf.Lerp(0f, gA, (-z - L) / rA) : Mathf.Lerp(0f, gB, (z - L) / rB);
            v.Shape(V(-width / 2, -bank - 2.5f, -L - rA), V(width / 2, 0.5f, L + rB), q =>
                Mathf.Abs(q.z) > L && q.y <= ramp(q.z) && q.y >= Mathf.Min(ramp(q.z), 0f) - 1.5f,
                q => q.y > ramp(q.z) - 0.3f ? H("#C9B9A4") : ((Mathf.FloorToInt(q.y * 2.5f) + Mathf.FloorToInt(q.z * 1.6f)) & 1) == 0 ? Stone : StoneDark);
            Func<float, float> under = z => Mathf.Abs(z) > L - 2.5f ? -bank - 2.5f : deck(z) - 0.75f - (bank + 0.6f) * (1f - Mathf.Pow(z / (L - 2.5f), 2f));
            v.Shape(V(-width / 2 - 0.3f, -bank - 2.5f, -L), V(width / 2 + 0.3f, 3f, L), q =>
            {
                float top = deck(q.z) + (Mathf.Abs(q.x) > width / 2 - 0.3f ? 0.7f : 0f);
                return q.y <= top && q.y >= under(q.z);
            }, q => Mathf.Abs(q.x) > width / 2 - 0.3f && q.y > deck(q.z) ? White : q.y > deck(q.z) - 0.3f && Mathf.Abs(q.x) < width / 2 - 0.3f ? H("#C9B9A4") :
                ((Mathf.FloorToInt(q.y * 2.5f) + Mathf.FloorToInt(q.z * 1.6f)) & 1) == 0 ? Stone : StoneDark);
            // фонари по краям
            foreach (var sz in new[] { -L + 1.2f, L - 1.2f })
                foreach (var sx in new[] { -width / 2, width / 2 })
                {
                    v.Box(V(sx - 0.2f, deck(sz), sz - 0.2f), V(sx + 0.2f, deck(sz) + 2.4f, sz + 0.2f), H("#3E4A45"));
                    v.Box(V(sx - 0.3f, deck(sz) + 2.4f, sz - 0.3f), V(sx + 0.3f, deck(sz) + 2.9f, sz + 0.3f), Lamp);
                }
            var go = Mesh(v, "Мост", V(p.x, bank, p.y), yaw);
            Walkable(go, bank + 1.2f, length, width);
        }

        /// <summary>По мосту можно пройти (сетка проходимости долины и лисички): метка с длиной, шириной и высотой настила.</summary>
        void Walkable(GameObject go, float deckY, float length, float width)
        {
            if (captureMesh != null)
            {
                DescribeComponent("BridgeMark", null, -2, V(0, deckY - captureLastPosition.y - 0.11f, 0), Quaternion.identity, new[] { length, width });
                return;
            }
            if (go == null) return;
            var m = new GameObject("настил"); m.transform.SetParent(go.transform, false);
            m.transform.position = new Vector3(go.transform.position.x, deckY - 0.11f, go.transform.position.z);
            var mark = m.AddComponent<BridgeMark>(); mark.length = length; mark.width = width;
        }

        /// <summary>Малые мосты: бревно, деревянный мостик, каменный мостик (настил почти ровный — по нему ходят пешком).</summary>
        void SmallBridge(Vector2 p, float yaw, float length, float width, int kind)
        {
            float gA = ModelHeight(p - Dir(yaw) * length * 0.5f), gB = ModelHeight(p + Dir(yaw) * length * 0.5f);
            float bank = Mathf.Max(0.3f, Mathf.Round(Mathf.Max(gA, gB) * 4f) / 4f);
            float L = length * 0.5f, hw = width * 0.5f;
            var v = new Vox(V(-hw - 0.6f, -2.5f, -L - 0.6f), V(hw + 0.6f, 2.5f, L + 0.6f), kind == 2 ? 0.25f : 0.125f, 5 + kind);
            float hump = kind == 2 ? 0.45f : kind == 1 ? 0.2f : 0f;
            Func<float, float> deck = z => hump * (1f - (z / L) * (z / L));
            if (kind == 0)
            {
                // бревно (иногда два рядом) с затёсанным верхом, концы лежат на берегах
                foreach (float ox in width > 0.9f ? new[] { -0.22f, 0.22f } : new[] { 0f })
                    v.Seg(V(ox, -0.2f, -L - 0.4f), V(ox, -0.2f, L + 0.4f), 0.25f, q => q.y > -0.05f ? WoodLight : Mathf.Repeat(q.z, 0.75f) < 0.3f ? WoodDark : Wood);
                v.Box(V(-0.08f, -0.2f, -L - 0.3f), V(0.08f, 0.9f, -L - 0.15f), WoodDark); // колышек на берегу
            }
            else if (kind == 1)
            {
                // доски поперёк на двух балках, перила на столбиках
                v.Shape(V(-hw, -0.4f, -L), V(hw, 0.6f, L), q => q.y <= deck(q.z) && q.y > deck(q.z) - 0.25f, q => Mathf.Repeat(q.z, 0.5f) < 0.125f ? WoodDark : Wood);
                foreach (var sx in new[] { -hw + 0.15f, hw - 0.15f })
                {
                    v.Shape(V(sx - 0.1f, -0.7f, -L), V(sx + 0.1f, 0.4f, L), q => q.y <= deck(q.z) - 0.25f && q.y > deck(q.z) - 0.55f, q => WoodDark);
                    for (float z = -L; z <= L + 0.01f; z += Mathf.Max(1.2f, length / 4f)) v.Box(V(sx - 0.07f, deck(z), z - 0.07f), V(sx + 0.07f, deck(z) + 0.85f, z + 0.07f), WoodDark);
                    v.Shape(V(sx - 0.06f, 0.3f, -L), V(sx + 0.06f, 1.4f, L), q => Mathf.Abs(q.y - deck(q.z) - 0.8f) < 0.06f, q => Wood);
                }
            }
            else
            {
                // каменный мостик: кладка аркой, плиты настила, парапет с тумбами на концах
                v.Shape(V(-hw, -2.5f, -L), V(hw, 1f, L), q =>
                {
                    float top = deck(q.z) + (Mathf.Abs(q.x) > hw - 0.25f ? 0.55f : 0f);
                    float under = -0.4f - 1.2f * (1f - Mathf.Abs(q.z) / L) * 0.6f;
                    return q.y <= top && q.y >= Mathf.Min(under, deck(q.z) - 0.5f) && (Mathf.Abs(q.z) > L * 0.55f || q.y > deck(q.z) - 0.6f - (1f - Mathf.Abs(q.z) / L) * 0.2f);
                }, q => Mathf.Abs(q.x) < hw - 0.25f && q.y > deck(q.z) - 0.25f ? H("#CFC6B8") : ((Mathf.FloorToInt(q.y * 2.5f) + Mathf.FloorToInt(q.z * 1.6f)) & 1) == 0 ? H("#D8CDBB") : H("#B5A992"));
                foreach (var sz in new[] { -L + 0.3f, L - 0.3f })
                    foreach (var sx in new[] { -hw + 0.12f, hw - 0.12f })
                        v.Box(V(sx - 0.25f, deck(sz), sz - 0.25f), V(sx + 0.25f, deck(sz) + 0.9f, sz + 0.25f), H("#E3DACB"));
            }
            var go = Mesh(v, kind == 0 ? "Бревно через ручей" : kind == 1 ? "Деревянный мостик" : "Каменный мостик", V(p.x, bank, p.y), yaw);
            Walkable(go, bank + deck(0f), length, Mathf.Max(width, 0.8f));
        }

        // ---------- причал ----------

        /// <summary>Причал от берега p в сторону dir: настил на сваях, тумбы.</summary>
        public void Pier(Vector2 p, Vector2 dir, float length, float width, bool pavilion)
        {
            if (Rec("Pier", p, dir, length, width, pavilion)) return;
            float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
            const float deckY = 0.75f;
            var v = new Vox(V(-width / 2 - 4f, -3f, -2f), V(width / 2 + 4f, 7f, length + 5f), 0.25f, 17);
            v.Box(V(-width / 2, deckY - 0.25f, -1.5f), V(width / 2, deckY, length), q => Mathf.Repeat(q.z, 0.75f) < 0.25f ? WoodDark : Wood);
            for (float z = 1.5f; z <= length; z += 3f)
                foreach (var sx in new[] { -width / 2 + 0.2f, width / 2 - 0.2f })
                {
                    v.Box(V(sx - 0.2f, -3f, z - 0.2f), V(sx + 0.2f, deckY + 0.5f, z + 0.2f), WoodDark);
                }
            for (float z = 4f; z <= length; z += 6f) v.Cyl(V(width / 2 - 0.4f, deckY, z), 0.22f, 0.5f, H("#3E4A45"));
            if (pavilion)
            {
                v.Box(V(-4f, deckY - 0.25f, length - 1f), V(4f, deckY, length + 5f), Wood);
                for (int i = 0; i < 6; i++) { var a = Dir(i * 60f + 30f) * 3.2f; v.Box(V(a.x - 0.2f, deckY, length + 2f + a.y - 0.2f), V(a.x + 0.2f, deckY + 2.6f, length + 2f + a.y + 0.2f), White); }
                v.Cyl(V(0, deckY + 2.6f, length + 2f), 3.9f, 1.8f, q => Mathf.Repeat(Mathf.Atan2(q.x, q.z - length - 2f) * Mathf.Rad2Deg, 60f) < 30f ? H("#5FB3C9") : White, 0.2f);
                for (int i = 0; i < 6; i++) { var a = Dir(i * 60f + 30f) * 3.2f; v.Ball(V(a.x, deckY + 2.4f, length + 2f + a.y), 0.25f, Lamp); }
            }
            Mesh(v, "Причал", V(p.x, 0, p.y), yaw);
        }

        /// <summary>
        /// Мостки деревни на сваях от a (высота настила ya) к b: настил на сваях над водой; если b на берегу —
        /// у берега плавно спускается к земле.
        /// </summary>
        public void Boardwalk(Vector2 a, Vector2 b, float ya, float width)
        {
            if (Rec("Boardwalk", a, b, ya, width)) return;
            var ab = b - a; float len = ab.magnitude;
            if (len < 0.5f) return;
            var dir = ab / len;
            float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg, gb = ModelHeight(b), yb = gb > -0.1f ? gb + 0.2f : ya; // в воде — ровно, на берегу — спуск к земле
            float low = Mathf.Min(-3f, yb - 1f);
            var v = new Vox(V(-width / 2 - 0.5f, low - 0.5f, -0.5f), V(width / 2 + 0.5f, Mathf.Max(ya, yb) + 1.5f, len + 0.5f), 0.25f, 31);
            float Deck(float z)
            {
                // над водой — на высоте крыльца, последние метры — спуск к земле (не круче ~35 %)
                float ramp = Mathf.Clamp(Mathf.Abs(ya - yb) / 0.35f, 1f, len);
                return Mathf.Lerp(ya, yb, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(len - ramp, len, z)));
            }
            for (float z = 0f; z < len; z += 0.5f)
            {
                float y = Deck(z + 0.25f);
                v.Box(V(-width / 2, y - 0.25f, z), V(width / 2, y, Mathf.Min(len, z + 0.5f)), q => Mathf.Repeat(q.z, 0.75f) < 0.25f ? WoodDark : Wood);
            }
            for (float z = 1f; z < len - 0.5f; z += 2.5f)
            {
                float y = Deck(z), gy = ModelHeight(a + dir * z);
                if (y - gy < 0.6f) continue; // у берега настил лежит на земле
                foreach (var sx in new[] { -width / 2 + 0.2f, width / 2 - 0.2f })
                    v.Box(V(sx - 0.15f, gy - 0.5f, z - 0.15f), V(sx + 0.15f, y - 0.25f, z + 0.15f), WoodDark); // сваи — до настила, не сквозь него
            }
            Mesh(v, "Мостки", V(a.x, 0, a.y), yaw);
        }

        // ---------- маяк ----------

        public void Lighthouse(Vector2 p)
        {
            if (Rec("Lighthouse", p)) return;
            float y0 = Ground(p, 6f, 6f, 0, out float low, captureHeight), found = y0 - low + 1f;
            var red = H("#C94A3F");
            var v = new Vox(V(-4.5f, -found - 0.5f, -4.5f), V(4.5f, 30f, 4.5f), 0.25f, 23);
            v.Cyl(V(0, -found, 0), 4f, found + 1.2f, q => ((Mathf.FloorToInt(q.y * 2f) + Mathf.FloorToInt((q.x + q.z) * 1.4f)) & 1) == 0 ? Stone : StoneDark);
            v.Cyl(V(0, 1.2f, 0), 2.6f, 19f, q => (Mathf.FloorToInt((q.y - 1.2f) / 3.2f) & 1) == 0 ? White : red);
            for (float y = 4f; y < 19f; y += 4.5f)
            {
                float yy = y;
                v.Paint(V(-0.5f, yy, -3.2f), V(0.5f, yy + 1.1f, -1.5f), q => WarmWin, q => Mathf.Abs(q.x) < 0.3f);
            }
            v.Paint(V(-0.75f, 1.2f, -3.3f), V(0.75f, 3.4f, -2.2f), q => q.y > 3.0f ? White : (Color?)H("#3D5A73"));
            // галерея с перилами
            v.Cyl(V(0, 20.2f, 0), 3f, 0.5f, H("#3E4A45"));
            v.Shape(V(-3f, 20.7f, -3f), V(3f, 21.6f, 3f), q => { float r = Mathf.Sqrt(q.x * q.x + q.z * q.z); return r > 2.7f && r < 3f && (q.y > 21.3f || Mathf.Repeat(Mathf.Atan2(q.x, q.z) * Mathf.Rad2Deg, 15f) < 5f); }, q => H("#3E4A45"));
            // фонарная комната
            v.Cyl(V(0, 20.7f, 0), 1.7f, 2.6f, q => Mathf.Repeat(Mathf.Atan2(q.x, q.z) * Mathf.Rad2Deg, 45f) < 9f ? H("#3E4A45") : (Color)Vox.Glow(H("#FFE9A8"), 1f));
            v.Cyl(V(0, 23.3f, 0), 2.1f, 2.2f, red, 0.15f);
            v.Ball(V(0, 25.6f, 0), 0.35f, Gold);
            var go = Mesh(v, "Маяк", V(p.x, y0, p.y), 0);
            if (captureMesh != null)
            {
                int lampIndex = capturedDescriptorCount;
                DescribeComponent("Light", null, -2, V(0, 22f, 0), Quaternion.identity, new[] { 30f, 3f, 0f, 1f, 0.88f, 0.6f }, (int)LightType.Point);
                DescribeComponent("Light", null, lampIndex, Vector3.zero, Quaternion.Euler(4f, 0, 0), new[] { 160f, 30f, 14f, 1f, 0.92f, 0.7f }, (int)LightType.Spot);
                DescribeComponent("Turn", null, lampIndex, Vector3.zero, Quaternion.identity, new[] { 36f });
                return;
            }
            if (go == null) return;
            // свет: тёплый фонарь и вращающийся луч (включаются вечером вместе с фонарями)
            var lamp = new GameObject("огонь маяка");
            lamp.transform.SetParent(go.transform, false);
            lamp.transform.localPosition = V(0, 22f, 0);
            var pl = lamp.AddComponent<Light>();
            pl.type = LightType.Point; pl.range = 30f; pl.intensity = 3f * Props.LightK; pl.color = new Color(1f, 0.88f, 0.6f); pl.enabled = false;
            Props.LampLights.Add(pl);
            var beam = new GameObject("луч маяка");
            beam.transform.SetParent(lamp.transform, false);
            var sl = beam.AddComponent<Light>();
            sl.type = LightType.Spot; sl.range = 160f; sl.spotAngle = 14f; sl.intensity = 30f * Props.LightK; sl.color = new Color(1f, 0.92f, 0.7f); sl.enabled = false;
            beam.transform.localRotation = Quaternion.Euler(4f, 0, 0);
            Props.LampLights.Add(sl);
            lamp.AddComponent<Turn>().speed = 36f;
        }

        // ---------- коровник, силос, стога ----------

        public void Barn(Vector2 p, float yaw)
        {
            if (Rec("Barn", p, yaw)) return;
            const float w = 12f, d = 8f;
            float y0 = Ground(p, w, d, yaw, out float low, captureHeight), found = y0 - low + 0.8f;
            var red = H("#B5473A");
            var v = new Vox(V(-w / 2 - 1f, -found - 0.5f, -d / 2 - 1.5f), V(w / 2 + 1f, 12f, d / 2 + 1f), 0.25f, 41);
            v.Box(V(-w / 2 - 0.25f, -found, -d / 2 - 0.25f), V(w / 2 + 0.25f, 0.5f, d / 2 + 0.25f), Stone);
            v.Box(V(-w / 2, 0.5f, -d / 2), V(w / 2, 5f, d / 2), q => Mathf.Abs(q.x) > w / 2 - 0.26f && Mathf.Abs(q.z) > d / 2 - 0.26f ? White : Mathf.Repeat(q.x + q.z, 0.75f) < 0.25f ? Color.Lerp(red, Color.black, 0.12f) : red);
            // ворота с белым крестом
            v.Paint(V(-2f, 0.5f, -d / 2 - 0.01f), V(2f, 4f, -d / 2 + 0.3f), q =>
            {
                float x = q.x, y = q.y - 2.25f;
                if (Mathf.Abs(x) > 1.75f || Mathf.Abs(y) > 1.5f || Mathf.Abs(x) < 0.13f) return White;
                float u = Mathf.Abs(x) - 0.13f;
                if (Mathf.Abs(Mathf.Abs(y) * 1.1f - u) < 0.22f) return White;
                return Color.Lerp(red, Color.black, 0.18f);
            });
            // ломаная крыша: крутой низ и пологий верх
            v.Shape(V(-w / 2 - 0.4f, 5f, -d / 2 - 0.5f), V(w / 2 + 0.4f, 11f, d / 2 + 0.5f), q =>
            {
                float y = q.y - 5f;
                float half = y < 2.6f ? d / 2 + 0.5f - y * 0.35f : d / 2 + 0.5f - 0.91f - (y - 2.6f) * 1.2f;
                return Mathf.Abs(q.z) <= half;
            }, q =>
            {
                float y = q.y - 5f;
                float half = y < 2.6f ? d / 2 + 0.5f - y * 0.35f : d / 2 + 0.5f - 0.91f - (y - 2.6f) * 1.2f;
                if (Mathf.Abs(q.z) > half - 0.5f || Mathf.Abs(q.x) > w / 2) return Mathf.Repeat(q.y * 2f, 1f) < 0.5f ? H("#5E4B3E") : H("#6B5446");
                return red;
            });
            v.Paint(V(-0.8f, 6f, -d / 2 - 0.6f), V(0.8f, 7.6f, -d / 2 + 0.6f), q => Mathf.Abs(q.x) > 0.55f || q.y > 7.35f ? White : (Color?)H("#E0B04E"));
            Mesh(v, "Амбар", V(p.x, y0, p.y), yaw);
            // силос рядом
            var sp = p + (Vector2)(Quaternion.Euler(0, 0, -yaw) * new Vector2(w / 2 + 3.5f, 1f));
            float sy = Mathf.Round(ModelHeight(sp) * 4f) / 4f;
            var s = new Vox(V(-2.5f, -2f, -2.5f), V(2.5f, 13f, 2.5f), 0.25f, 42);
            s.Cyl(V(0, -2f, 0), 2.2f, 2.5f, Stone);
            s.Cyl(V(0, 0.5f, 0), 2f, 9f, q => Mathf.Repeat(q.y, 1.5f) < 0.25f ? H("#9FA7AE") : H("#C6CDD2"));
            s.Ball(V(0, 9.5f, 0), new Vector3(2.05f, 1.8f, 2.05f), q => q.y < 9.5f ? null : (Color?)H("#B5473A"));
            Mesh(s, "Силос", V(sp.x, sy, sp.y), 0);
        }

        public void HayBales(Vector2 p, int seed)
        {
            if (Rec("HayBales", p, seed)) return;
            var v = new Vox(V(-5f, -1f, -5f), V(5f, 3f, 5f), 0.25f, seed);
            int n = 3 + (int)(Hs(seed, 1, 2) * 4);
            for (int i = 0; i < n; i++)
            {
                var o = Dir(Hs(seed, i, 3) * 360f) * Hs(seed, i, 4) * 3.5f;
                var a = Dir(Hs(seed, i, 5) * 180f) * 0.7f;
                v.Seg(V(o.x - a.x, 0.45f, o.y - a.y), V(o.x + a.x, 0.45f, o.y + a.y), 0.75f, q => Mathf.Repeat((q.x + q.z) * 3f, 1f) < 0.3f ? H("#D9AE47") : H("#E8C25E"));
            }
            Mesh(v, "Стога", V(p.x, Mathf.Round(ModelHeight(p) * 4f) / 4f - 0.5f, p.y), Hs(seed, 9, 9) * 360f);
        }

        // ---------- мельница (готовая из реквизита долины, крупнее) ----------

        public void Windmill(Vector2 p, float yaw)
        {
            if (Rec("Windmill", p, yaw)) return;
            float y0 = Ground(p, 7f, 7f, yaw, out _, captureHeight);
            var st = Props.Windmill(root, V(p.x, y0 - 0.3f, p.y), yaw);
            st.transform.localScale = Vector3.one * 1.35f;
            if (captureMesh != null)
            {
                var spinner = st.GetComponentInChildren<Spinner>(true);
                if (spinner != null) DescribeSpinner(spinner.transform, spinner.speed);
            }
        }

        // ---------- великая сакура и беседка ----------

        public void GiantBlossom(Vector2 p, int seed)
        {
            if (Rec("GiantBlossom", p, seed)) return;
            float y0 = Mathf.Round(ModelHeight(p) * 4f) / 4f, low = 0f;
            var rootEnd = new float[5];
            for (int r = 0; r < 5; r++) { var ra = Dir(r * 72f + seed); rootEnd[r] = ModelHeight(p + ra * 4f) - y0; low = Mathf.Min(low, rootEnd[r]); }
            var v = new Vox(V(-13f, low - 3f, -13f), V(13f, 22f, 13f), 0.5f, seed);
            var bark = H("#6E4B2E");
            v.Seg(V(0, low - 2f, 0), V(0.8f, 6f, 0.4f), 2.6f, bark, 1.7f); // на склоне ствол уходит в землю ниже, не висит
            v.Seg(V(0.8f, 6f, 0.4f), V(-0.6f, 10f, 1.2f), 1.7f, bark, 1.1f);
            for (int r = 0; r < 5; r++) { var ra = Dir(r * 72f + seed); v.Seg(V(0, 0.5f, 0), V(ra.x * 4f, rootEnd[r] - 1f, ra.y * 4f), 1f, bark, 0.4f); } // корни — каждый в свою землю
            for (int i = 0; i < 6; i++)
            {
                var a = Dir(i * 60f + Hs(seed, i, 1) * 30f);
                var b = V(a.x * (5f + Hs(seed, i, 2) * 3f), 9f + Hs(seed, i, 3) * 4f, a.y * (5f + Hs(seed, i, 2) * 3f));
                v.Seg(V(0.2f, 7f + i * 0.4f, 0.6f), b, 0.6f, bark, 0.3f);
                v.Ball(b + V(0, 1.2f, 0), new Vector3(4.2f, 3f, 4.2f), q => Hs(Mathf.FloorToInt(q.x * 2), Mathf.FloorToInt(q.y * 2), Mathf.FloorToInt(q.z * 2)) < 0.5f ? Pink : PinkB);
            }
            v.Ball(V(0, 14.5f, 0.5f), new Vector3(6.5f, 4.5f, 6.5f), q => Hs(Mathf.FloorToInt(q.x * 2), Mathf.FloorToInt(q.y * 2), Mathf.FloorToInt(q.z * 2)) < 0.5f ? Pink : H("#FBD9E6"));
            Mesh(v, "Великая сакура", V(p.x, y0, p.y), Hs(seed, 4, 4) * 360f);
        }

        public void Gazebo(Vector2 p, Color roof)
        {
            if (Rec("Gazebo", p, roof)) return;
            float y0 = Ground(p, 6f, 6f, 0, out float low, captureHeight), found = y0 - low + 0.6f;
            var v = new Vox(V(-3.5f, -found - 0.5f, -3.5f), V(3.5f, 6.5f, 3.5f), 0.25f, 61);
            v.Cyl(V(0, -found, 0), 3f, found + 0.5f, Stone);
            for (int i = 0; i < 6; i++) { var a = Dir(i * 60f) * 2.6f; v.Box(V(a.x - 0.2f, 0.5f, a.y - 0.2f), V(a.x + 0.2f, 3f, a.y + 0.2f), White); }
            v.Shape(V(-3f, 0.5f, -3f), V(3f, 1.4f, 3f), q => { float r = Mathf.Sqrt(q.x * q.x + q.z * q.z); return r > 2.45f && r < 2.75f && Mathf.Abs(Mathf.Atan2(q.x, q.z)) < 2.6f && (q.y > 1.15f || Mathf.Repeat(Mathf.Atan2(q.x, q.z) * Mathf.Rad2Deg, 12f) < 4f); }, q => White);
            v.Cyl(V(0, 3f, 0), 3.3f, 2.6f, q => Mathf.Repeat(Mathf.Atan2(q.x, q.z) * Mathf.Rad2Deg, 60f) < 30f ? roof : White, 0.2f);
            v.Ball(V(0, 5.8f, 0), 0.3f, Gold);
            v.Ball(V(0, 2.6f, 0), 0.3f, Lamp);
            Mesh(v, "Беседка", V(p.x, y0, p.y), 0);
        }

        // ---------- горы: источники и обсерватория ----------

        public void HotSpring(Vector2 p, int seed)
        {
            if (Rec("HotSpring", p, seed)) return;
            float y0 = Ground(p, 7f, 7f, 0, out float low), found = y0 - low + 0.5f;
            var v = new Vox(V(-4.5f, -found - 0.5f, -4.5f), V(4.5f, 1.5f, 4.5f), 0.25f, seed);
            float r = 2.6f + Hs(seed, 1, 1) * 1.2f;
            v.Shape(V(-r - 1f, -found, -r - 1f), V(r + 1f, 0.6f, r + 1f), q =>
            {
                float rr = r + (Mathf.PerlinNoise(q.x * 0.6f + seed, q.z * 0.6f) - 0.5f) * 1.2f;
                return q.x * q.x + q.z * q.z < (rr + 0.8f) * (rr + 0.8f);
            }, q => Hs(Mathf.FloorToInt(q.x * 4), seed, Mathf.FloorToInt(q.z * 4)) < 0.5f ? Stone : StoneDark);
            bool Pool(Vector3 q)
            {
                float rr = r + (Mathf.PerlinNoise(q.x * 0.6f + seed, q.z * 0.6f) - 0.5f) * 1.2f;
                return q.x * q.x + q.z * q.z < rr * rr;
            }
            v.Erase(V(-r, 0.3f, -r), V(r, 0.6f, r), Pool); // чаша в каменном кольце
            v.Shape(V(-r, 0f, -r), V(r, 0.3f, r), Pool, q => Vox.Glow(H("#7FD6D0"), 0.3f));
            Mesh(v, "Горячий источник", V(p.x, y0, p.y), 0);
            // пар над водой
            var steam = new GameObject("пар");
            steam.transform.SetParent(root, false);
            steam.transform.position = V(p.x, y0 + 0.4f, p.y);
            var ps = steam.AddComponent<ParticleSystem>();
            var main = ps.main; main.startLifetime = 3.5f; main.startSpeed = 0.5f; main.startSize = 1.6f; main.maxParticles = 40;
            main.startColor = new Color(1f, 1f, 1f, 0.22f); main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 8f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = r * 0.8f; sh.rotation = V(-90, 0, 0);
            var col = ps.colorOverLifetime; col.enabled = true;
            var gr = new Gradient(); gr.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(0.25f, 0.3f), new GradientAlphaKey(0, 1) });
            col.color = gr;
            var pr = steam.GetComponent<ParticleSystemRenderer>();
            var sm = Shader.Find("FoxLife/Particle");
            if (sm != null) pr.sharedMaterial = new Material(sm);
        }

        public void Observatory(Vector2 p)
        {
            if (Rec("Observatory", p)) return;
            float y0 = Ground(p, 9f, 9f, 0, out float low, captureHeight), found = y0 - low + 2f;
            var v = new Vox(V(-5.5f, -found - 0.5f, -5.5f), V(5.5f, 14f, 5.5f), 0.25f, 71);
            v.Cyl(V(0, -found, 0), 4.6f, found + 4f, q => ((Mathf.FloorToInt(q.y * 2f) + Mathf.FloorToInt((q.x + q.z) * 1.3f)) & 1) == 0 ? Stone : StoneDark, 4.2f);
            v.Cyl(V(0, 4f, 0), 4.4f, 0.4f, White);
            v.Cyl(V(0, 4.4f, 0), 3.9f, 3f, q => Mathf.Repeat(Mathf.Atan2(q.x, q.z) * Mathf.Rad2Deg, 40f) < 8f ? WarmWin : White);
            v.Ball(V(0, 7.4f, 0), new Vector3(4.1f, 4.1f, 4.1f), q => q.y < 7.4f ? null : Mathf.Abs(q.x) < 0.55f && q.z < 0.5f ? H("#2E3A4A") : (Color?)(Mathf.Repeat(Mathf.Atan2(q.x, q.z) * Mathf.Rad2Deg, 30f) < 3f ? H("#B9C3CB") : H("#E4E9EE")));
            v.Seg(V(0, 8.5f, 0), V(0, 12.2f, -2.6f), 0.5f, Gold, 0.4f);
            v.Paint(V(-0.75f, 0f, -4.7f), V(0.75f, 3f, -3.6f), q => q.y > 2.7f ? White : (Color?)H("#3D5A73"));
            Mesh(v, "Обсерватория", V(p.x, y0, p.y), 20f);
        }

        // ---------- руины на острове озера ----------

        public void Ruins(Vector2 p, int seed)
        {
            if (Rec("Ruins", p, seed)) return;
            float y0 = Mathf.Round(ModelHeight(p) * 4f) / 4f;
            var moss = H("#8FB07A");
            var v = new Vox(V(-9f, -1.5f, -9f), V(9f, 9f, 9f), 0.25f, seed);
            Func<Vector3, Color?> stone = q => Hs(Mathf.FloorToInt(q.x * 4), Mathf.FloorToInt(q.y * 4), Mathf.FloorToInt(q.z * 4)) < 0.18f ? moss : ((Mathf.FloorToInt(q.y * 2f) & 1) == 0 ? H("#D8D2C6") : H("#C4BDB0"));
            v.Shape(V(-7f, -1.5f, -7f), V(7f, 0.4f, 7f), q => q.x * q.x + q.z * q.z < 46f && Hs(Mathf.FloorToInt(q.x * 2), 3, Mathf.FloorToInt(q.z * 2)) > 0.08f, stone);
            v.Shape(V(-3f, 0.4f, -3f), V(3f, 0.9f, 3f), q => q.x * q.x + q.z * q.z < 7f, q => Vox.Glow(H("#9FE3D6"), Mathf.Repeat(Mathf.Atan2(q.x, q.z) * 3f, 1f) < 0.2f ? 0.8f : 0.1f));
            for (int i = 0; i < 10; i++)
            {
                var a = Dir(i * 36f) * 5.8f;
                float h = Hs(seed, i, 1) < 0.25f ? 0f : 1.5f + Hs(seed, i, 2) * 5f;
                if (h <= 0f)
                {
                    // упавшая колонна
                    var b = a + Dir(i * 36f + 70f) * 4.5f;
                    v.Seg(V(a.x, 0.9f, a.y), V(b.x, 0.9f, b.y), 0.55f, stone);
                    continue;
                }
                v.Cyl(V(a.x, 0.4f, a.y), 0.8f, 0.5f, stone);
                v.Cyl(V(a.x, 0.9f, a.y), 0.55f, h, stone);
                if (h > 5f) v.Box(V(a.x - 0.8f, 0.9f + h, a.y - 0.8f), V(a.x + 0.8f, 1.4f + h, a.y + 0.8f), stone);
            }
            // арка входа
            v.Shape(V(-3f, 0.4f, -8.5f), V(3f, 7f, -7f), q => { float r = Mathf.Sqrt(q.x * q.x + (q.y - 3.5f) * (q.y - 3.5f)); return (r > 1.8f && r < 3f && q.y > 3.5f) || (Mathf.Abs(q.x) > 1.8f && Mathf.Abs(q.x) < 3f && q.y <= 3.5f); }, stone);
            Mesh(v, "Руины храма", V(p.x, y0, p.y), Hs(seed, 5, 5) * 360f);
        }

        // ---------- Старолесье: дома на великанах и висячие мостики ----------

        public void TreeHouse(Vector2 p, int seed, out Vector3 deck)
        {
            if (Rec("TreeHouse", p, seed)) { deck = default; return; }
            float y0 = Mathf.Round(ModelHeight(p) * 4f) / 4f;
            float platY = 7.5f + Hs(seed, 1, 1) * 3f;
            deck = V(p.x, y0 + platY, p.y);
            var bark = H("#6E4B2E"); var barkL = H("#82603E");
            var v = new Vox(V(-11f, -2f, -11f), V(11f, 26f, 11f), 0.4f, seed);
            // ствол с корнями
            v.Shape(V(-5f, -2f, -5f), V(5f, 20f, 5f), q =>
            {
                float r = q.y < 2f ? 3.6f - q.y * 0.45f : 2.4f;
                r += Mathf.Sin(Mathf.Atan2(q.z, q.x) * 5f + seed) * (q.y < 3f ? 0.9f : 0.3f);
                return q.x * q.x + q.z * q.z < r * r;
            }, q => Hs(Mathf.FloorToInt(q.x * 3), Mathf.FloorToInt(q.y * 3), Mathf.FloorToInt(q.z * 3)) < 0.15f ? H("#8FB07A") : ((Mathf.FloorToInt(q.y * 1.5f) & 1) == 0 ? bark : barkL));
            // платформа с перилами и домиком
            v.Cyl(V(0, platY - 0.4f, 0), 5.2f, 0.4f, q => Mathf.Repeat(q.x, 0.8f) < 0.4f ? Wood : WoodDark);
            v.Shape(V(-5.2f, platY, -5.2f), V(5.2f, platY + 1.2f, 5.2f), q => { float r = Mathf.Sqrt(q.x * q.x + q.z * q.z); return r > 4.8f && (q.y > platY + 0.8f || Mathf.Repeat(Mathf.Atan2(q.x, q.z) * Mathf.Rad2Deg, 12f) < 5f); }, q => WoodDark);
            for (int i = 0; i < 5; i++) { var a = Dir(i * 72f + 20f) * 4.4f; v.Seg(V(a.x * 0.5f, platY - 3.5f, a.y * 0.5f), V(a.x, platY - 0.3f, a.y), 0.25f, WoodDark); }
            float hx = 2.2f, hz = -1.2f;
            v.Box(V(hx - 1.9f, platY, hz - 1.7f), V(hx + 1.9f, platY + 2.6f, hz + 1.7f), q => Mathf.Abs(q.x - hx) > 1.6f && Mathf.Abs(q.z - hz) > 1.4f ? WoodDark : H("#C9A47A"));
            v.Paint(V(hx - 0.6f, platY + 0.9f, hz - 1.8f), V(hx + 0.6f, platY + 1.9f, hz - 1.3f), q => WarmWin);
            v.Paint(V(hx + 1.5f, platY + 0.9f, hz - 0.6f), V(hx + 2f, platY + 1.9f, hz + 0.6f), q => WarmWin);
            v.Shape(V(hx - 2.4f, platY + 2.6f, hz - 2.2f), V(hx + 2.4f, platY + 5f, hz + 2.2f), q => Mathf.Abs(q.z - hz) < 2.2f - (q.y - platY - 2.6f) * 0.95f, q => Mathf.Repeat(q.y * 2.2f, 1f) < 0.5f ? H("#B5473A") : H("#9E3D33"));
            // лестница
            for (float y = 0.4f; y < platY; y += 0.8f) v.Box(V(-0.6f, y, -3.4f), V(0.6f, y + 0.2f, -2.9f), WoodLight);
            v.Seg(V(-0.6f, 0, -3.2f), V(-0.6f, platY, -3.2f), 0.15f, WoodDark); v.Seg(V(0.6f, 0, -3.2f), V(0.6f, platY, -3.2f), 0.15f, WoodDark);
            // фонарики
            for (int i = 0; i < 4; i++) { var a = Dir(i * 90f + 45f) * 5f; v.Ball(V(a.x, platY + 1.6f, a.y), 0.3f, Lamp); }
            // крона
            Func<Vector3, Color?> leaf = q => Hs(Mathf.FloorToInt(q.x * 2), Mathf.FloorToInt(q.y * 2), Mathf.FloorToInt(q.z * 2)) < 0.5f ? H("#4F8F4A") : H("#62A355");
            v.Ball(V(0, platY + 10f, 0), new Vector3(8.5f, 5f, 8.5f), leaf);
            for (int i = 0; i < 4; i++) { var a = Dir(i * 90f + seed * 13f) * 6f; v.Ball(V(a.x, platY + 8f + Hs(seed, i, 3) * 3f, a.y), new Vector3(4f, 3f, 4f), leaf); }
            v.Erase(V(-6f, platY, -6f), V(6f, platY + 5.2f, 6f), q => (q.x * q.x + q.z * q.z) > 6.5f); // под кроной у дома — простор
            Mesh(v, "Дом на дереве", V(p.x, y0, p.y), 0);
        }

        /// <summary>Висячий мостик между двумя платформами: доски по провисающей дуге и канаты.</summary>
        public void RopeBridge(Vector3 a, Vector3 b)
        {
            if (Rec("RopeBridge", a, b)) return;
            var d = b - a; var flat = new Vector2(d.x, d.z);
            float len = flat.magnitude;
            if (len < 1f) return;
            float yaw = Mathf.Atan2(flat.x, flat.y) * Mathf.Rad2Deg;
            var v = new Vox(V(-1.5f, -4f + Mathf.Min(0, d.y), -1f), V(1.5f, 3f + Mathf.Max(0, d.y), len + 1f), 0.25f, 3);
            for (float z = 0; z <= len; z += 0.5f)
            {
                float t = z / len, y = d.y * t - Mathf.Sin(t * Mathf.PI) * len * 0.07f;
                v.Box(V(-0.75f, y - 0.2f, z), V(0.75f, y, z + 0.3f), Hs((int)(z * 2), 1, 1) < 0.5f ? Wood : WoodLight);
                v.Box(V(-0.85f, y + 1f, z), V(-0.65f, y + 1.15f, z + 0.5f), H("#C9B48C"));
                v.Box(V(0.65f, y + 1f, z), V(0.85f, y + 1.15f, z + 0.5f), H("#C9B48C"));
                if (Mathf.Repeat(z, 2f) < 0.5f) { v.Box(V(-0.85f, y, z), V(-0.7f, y + 1f, z + 0.25f), H("#C9B48C")); v.Box(V(0.7f, y, z), V(0.85f, y + 1f, z + 0.25f), H("#C9B48C")); }
            }
            Mesh(v, "Висячий мостик", a, yaw, false);
        }

        // ---------- Мшистый лес: грибные дома, норы, вход на подземный рынок ----------

        public void MushroomHouse(Vector2 p, int seed, float yaw)
        {
            if (Rec("MushroomHouse", p, seed, yaw)) return;
            float y0 = Mathf.Round(ModelHeight(p) * 4f) / 4f;
            var cap = Pick(new[] { H("#9C6FE0"), H("#5FD3C4"), H("#D9534F"), H("#B98BE0") }, seed, 1);
            float sh = 3.5f + Hs(seed, 2, 2) * 2f, cr = 3.6f + Hs(seed, 3, 3) * 1.4f;
            var v = new Vox(V(-cr - 1f, -1.5f, -cr - 1f), V(cr + 1f, sh + cr + 1f, cr + 1f), 0.25f, seed);
            v.Cyl(V(0, -1.5f, 0), 2.1f, sh + 1.5f, q => Mathf.Repeat(q.y, 0.75f) < 0.25f ? H("#E2D8C8") : H("#EDE6DA"), 1.7f);
            // круглая дверь и окошки
            v.Paint(V(-0.8f, 0f, -2.3f), V(0.8f, 1.9f, -1.2f), q => { float r = new Vector2(q.x, q.y - 1f).magnitude; return r < 0.85f ? (r > 0.65f ? H("#7A5236") : Mathf.Abs(q.x) < 0.12f ? H("#6E4A2E") : H("#9C6B45")) : (Color?)null; });
            for (int i = 0; i < 3; i++)
            {
                var a = Quaternion.Euler(0, 70f + i * 110f, 0);
                var c = a * V(0, 0, -1.9f) + V(0, 2.4f + i * 0.4f, 0);
                v.Paint(c - V(0.6f, 0.6f, 0.6f), c + V(0.6f, 0.6f, 0.6f), q => (q - c).magnitude < 0.45f ? WarmWin : (Color?)H("#7A5236"), q => (q - c).magnitude < 0.6f);
            }
            v.Ball(V(0, sh - 0.4f, 0), new Vector3(cr, cr * 0.72f, cr), q => q.y < sh - 0.6f ? null :
                (Color?)(Hs(Mathf.FloorToInt(q.x * 1.3f), Mathf.FloorToInt(q.y * 1.3f), Mathf.FloorToInt(q.z * 1.3f) + seed) < 0.12f ? Vox.Glow(H("#FFF6FF"), 0.5f) : Vox.Glow(cap, 0.18f)));
            v.Cyl(V(0, sh - 0.7f, 0), cr * 0.95f, 0.3f, H("#F4E6F0"));
            // фонарь у двери
            v.Box(V(1.3f, 0, -2.8f), V(1.5f, 2.2f, -2.6f), H("#3E4A45"));
            v.Ball(V(1.4f, 2.4f, -2.7f), 0.3f, Lamp);
            Mesh(v, "Грибной дом", V(p.x, y0, p.y), yaw);
        }

        public void Burrow(Vector2 p, float yaw, int seed)
        {
            if (Rec("Burrow", p, yaw, seed)) return;
            float y0 = Mathf.Round(ModelHeight(p) * 4f) / 4f;
            var v = new Vox(V(-6f, -2f, -6.5f), V(6f, 4.5f, 6f), 0.25f, seed);
            v.Ball(V(0, -0.5f, 0.5f), new Vector3(5.2f, 3.8f, 4.8f), q => q.y < -2f ? null : (Color?)(Hs(Mathf.FloorToInt(q.x * 2), Mathf.FloorToInt(q.y * 2), Mathf.FloorToInt(q.z * 2)) < 0.12f ? H("#B98BE0") : Hs(Mathf.FloorToInt(q.x), 1, Mathf.FloorToInt(q.z)) < 0.5f ? H("#6F9C7E") : H("#5F8C78")));
            // каменный портал, круглая дверь, окошки
            // круглая дверь в каменном кольце — прямо на склоне холма (перекрашиваем его переднюю сторону)
            v.Paint(V(-1.8f, -0.4f, -5.2f), V(1.8f, 3f, -2.2f), q =>
            {
                float r = new Vector2(q.x, q.y - 1.1f).magnitude;
                if (r > 1.75f) return null;
                return r > 1.3f ? Stone : (Color?)(Mathf.Abs(q.x) < 0.12f ? H("#6E4A2E") : H("#5A8FC2"));
            });
            v.Ball(V(0.9f, 1f, -4.6f), 0.15f, Gold);
            foreach (var sx in new[] { -2.8f, 2.8f }) v.Paint(V(sx - 0.6f, 0.5f, -5f), V(sx + 0.6f, 1.7f, -2.5f), q => new Vector2(q.x - sx, q.y - 1.1f).magnitude < 0.45f ? WarmWin : (Color?)H("#7A5236"), q => new Vector2(q.x - sx, q.y - 1.1f).magnitude < 0.6f);
            v.Box(V(1.5f, 2f, 1f), V(2.2f, 4.2f, 1.7f), StoneDark);
            v.Box(V(-1f, -0.2f, -6.3f), V(1f, 0f, -3.4f), Stone);
            Mesh(v, "Нора", V(p.x, y0, p.y), yaw);
        }

        /// <summary>Каменная арка в склоне: вход на подземный рынок или в пещеру кристаллов (внутри — свечение).</summary>
        public void CaveArch(Vector2 p, float yaw, Color glow, bool market, int seed)
        {
            if (Rec("CaveArch", p, yaw, glow, market, seed)) return;
            float y0 = Ground(p, 8f, 6f, yaw, out float low, captureHeight);
            y0 = Mathf.Round((y0 + low) * 0.5f * 4f) / 4f;
            var v = new Vox(V(-9f, -3f, -6f), V(9f, 9f, 9.5f), 0.25f, seed);
            // холм над входом: вход — в его склоне
            v.Ball(V(0, -1.5f, 2f), new Vector3(8.5f, 7.5f, 7f), q =>
            {
                if (q.y < -3f) return null;
                var dd = new Vector3((q.x) / 8.5f, (q.y + 1.5f) / 7.5f, (q.z - 2f) / 7f);
                bool skin = dd.sqrMagnitude > 0.8f && q.y > 1.2f - Mathf.PerlinNoise(q.x * 0.4f, q.z * 0.4f) * 1.5f;
                if (skin) return market ? (Hs(Mathf.FloorToInt(q.x * 2), 5, Mathf.FloorToInt(q.z * 2)) < 0.15f ? H("#B98BE0") : H("#6F9C7E")) : (Color?)Grass;
                return Hs(Mathf.FloorToInt(q.x * 2), Mathf.FloorToInt(q.y * 2), Mathf.FloorToInt(q.z * 2)) < 0.4f ? StoneDark : Stone;
            });
            // проход в склон холма (арка — на самом склоне, а не отдельно перед ним), в глубине — тёплый свет
            v.Erase(V(-2.6f, 0f, -6f), V(2.6f, 4.6f, 4.6f), q => q.y < 2f || new Vector2(q.x, q.y - 2f).magnitude < 2.6f);
            v.Box(V(-2.6f, -0.5f, 4.2f), V(2.6f, 4.6f, 4.6f), q => q.y < 3.2f && Mathf.Abs(q.x) < 1.6f ? Vox.Glow(Color.Lerp(glow, H("#2E2A3A"), 0.35f), 0.75f) : H("#2E2A3A"));
            v.Box(V(-2.6f, -0.5f, -5.5f), V(2.6f, 0f, 4.6f), H("#6B5E55"));
            // арка из камней
            v.Shape(V(-3.4f, 0f, -2.4f), V(3.4f, 5.4f, -1.3f), q => { float r = new Vector2(q.x, q.y - 2f).magnitude; return (q.y >= 2f && r > 2.6f && r < 3.4f) || (q.y < 2f && Mathf.Abs(q.x) > 2.6f && Mathf.Abs(q.x) < 3.4f); },
                q => Hs(Mathf.FloorToInt(Mathf.Atan2(q.x, q.y - 2f) * 6f), 1, seed) < 0.5f ? StoneWarm : Stone);
            // свечение внутри
            for (int i = 0; i < 5; i++)
            {
                var o = V(-2f + Hs(seed, i, 1) * 4f, 0.5f + Hs(seed, i, 2) * 2.5f, 1f + Hs(seed, i, 3) * 3.5f);
                if (market) v.Ball(o, 0.3f, Vox.Glow(glow, 1f));
                else v.Seg(o - V(0, 0.8f, 0), o + V(Hs(seed, i, 4) - 0.5f, 0.6f, 0), 0.3f, Vox.Glow(glow, 0.9f), 0.05f);
            }
            if (market)
            {
                // гирлянда фонариков над входом и прилавки внутри
                for (float x = -2.4f; x <= 2.4f; x += 0.8f) v.Ball(V(x, 4.4f - Mathf.Cos(x * 0.6f) * 0.5f, -2.4f), 0.18f, Vox.Glow(Pick(new[] { H("#FFD27A"), H("#F79AC0"), H("#9FE3D6") }, (int)(x * 10), 2), 1f));
                v.Box(V(-2.4f, 0f, 2f), V(-1f, 1f, 3.2f), Wood); v.Box(V(1f, 0f, 2.2f), V(2.4f, 1f, 3.4f), Wood);
                v.Box(V(-2.4f, 1f, 2f), V(-1f, 1.2f, 3.2f), H("#D9534F")); v.Box(V(1f, 1f, 2.2f), V(2.4f, 1.2f, 3.4f), H("#5FAE77"));
            }
            Mesh(v, market ? "Подземный рынок" : "Пещера кристаллов", V(p.x, y0, p.y), yaw);
        }

        // ---------- кристаллы ----------

        public void Crystals(Vector2 p, int seed, float size)
        {
            if (Rec("Crystals", p, seed, size)) return;
            float y0 = Mathf.Round(ModelHeight(p) * 4f) / 4f;
            var palette = new[] { H("#8FE3F0"), H("#B48CF0"), H("#F5A3D6"), H("#A8F0D8") };
            var baseC = Pick(palette, seed, 1);
            float ext = 4f * size;
            var v = new Vox(V(-ext, -1.5f, -ext), V(ext, 7f * size, ext), 0.25f, seed);
            v.Ball(V(0, -0.8f, 0), new Vector3(2.2f * size, 1.4f, 2.2f * size), q => StoneDark);
            int n = 4 + (int)(Hs(seed, 2, 2) * 5);
            for (int i = 0; i < n; i++)
            {
                var a = Dir(Hs(seed, i, 3) * 360f);
                float tilt = i == 0 ? 0.1f : 0.25f + Hs(seed, i, 4) * 0.5f, len = (i == 0 ? 5.5f : 2f + Hs(seed, i, 5) * 3f) * size;
                var b0 = V(a.x * 0.6f * size * (i == 0 ? 0 : 1), -0.3f, a.y * 0.6f * size * (i == 0 ? 0 : 1));
                var tip = b0 + new Vector3(a.x * tilt, 1f, a.y * tilt).normalized * len;
                var c = i % 3 == 2 ? Pick(palette, seed + i, 6) : baseC;
                v.Seg(b0, tip, (i == 0 ? 0.9f : 0.45f + Hs(seed, i, 7) * 0.3f) * size, q => Vox.Glow(Color.Lerp(c, Color.white, Mathf.Clamp01(((q - b0).magnitude / len) - 0.5f)), 0.55f), 0.06f);
            }
            var go = Mesh(v, "Кристаллы", V(p.x, y0, p.y), Hs(seed, 8, 8) * 360f);
            if (size > 1.2f && captureMesh != null)
                DescribeComponent("Light", null, -2, V(0, 2.5f, 0), Quaternion.identity,
                    new[] { 10f, 1.4f, 0f, baseC.r, baseC.g, baseC.b }, (int)LightType.Point);
            else if (go != null && size > 1.2f)
            {
                var lg = new GameObject("свет кристаллов");
                lg.transform.SetParent(go.transform, false);
                lg.transform.localPosition = V(0, 2.5f, 0);
                var l = lg.AddComponent<Light>();
                l.type = LightType.Point; l.range = 10f; l.intensity = 1.4f * Props.LightK; l.color = baseC; l.enabled = false;
                Props.LampLights.Add(l);
            }
        }

        // ---------- летающие острова с водопадами ----------

        public void SkyIslet(Vector3 c, float r, int seed, bool house)
        {
            if (Rec("SkyIslet", c, r, seed, house)) return;
            float depth = r * 1.3f;
            var v = new Vox(V(-r - 2f, -depth - 1f, -r - 2f), V(r + 2f, 16f, r + 2f), 0.5f, seed);
            Func<Vector3, float> rad = q => r * (0.85f + (Mathf.PerlinNoise(Mathf.Atan2(q.x, q.z) * 1.3f + seed, 0.5f) - 0.5f) * 0.5f);
            v.Shape(V(-r - 2f, -depth, -r - 2f), V(r + 2f, 0.5f, r + 2f), q =>
            {
                float k = Mathf.Pow(Mathf.Clamp01(-q.y / depth), 1.4f);
                float rr = rad(q) * (1f - k) + (Mathf.PerlinNoise(q.x * 0.3f + seed, q.y * 0.3f) - 0.5f) * 1.5f;
                return q.x * q.x + q.z * q.z < rr * rr;
            }, q => q.y > 0f ? (Color?)(Hs(Mathf.FloorToInt(q.x), 3, Mathf.FloorToInt(q.z)) < 0.1f ? H("#F6DC74") : Hs(Mathf.FloorToInt(q.x), 4, Mathf.FloorToInt(q.z)) < 0.08f ? H("#F3A6C4") : Grass)
                : q.y > -1f ? H("#8B6A4E") : ((Mathf.FloorToInt(q.y * 0.8f + Mathf.PerlinNoise(q.x * 0.2f, q.z * 0.2f) * 2f) & 1) == 0 ? H("#A9A39E") : H("#C7B09A")));
            // деревья
            int trees = (int)(r * 0.35f) + 1;
            for (int i = 0; i < trees; i++)
            {
                var a = Dir(Hs(seed, i, 1) * 360f) * r * 0.55f * Mathf.Sqrt(Hs(seed, i, 2));
                if (house && a.magnitude < 4f) continue;
                float th = 2.5f + Hs(seed, i, 3) * 2f;
                v.Seg(V(a.x, 0.5f, a.y), V(a.x, 0.5f + th, a.y), 0.35f, H("#7A5534"));
                bool pink = Hs(seed, i, 4) < 0.35f;
                v.Ball(V(a.x, 0.5f + th + 1.2f, a.y), new Vector3(2.2f, 1.8f, 2.2f), q => pink ? (Hs(Mathf.FloorToInt(q.x * 2), Mathf.FloorToInt(q.y * 2), Mathf.FloorToInt(q.z * 2)) < 0.5f ? Pink : PinkB) : (Color?)(Hs(Mathf.FloorToInt(q.x * 2), Mathf.FloorToInt(q.y * 2), Mathf.FloorToInt(q.z * 2)) < 0.5f ? Leaf : LeafB));
            }
            if (house)
            {
                // маленький храм-беседка
                for (int i = 0; i < 6; i++) { var a = Dir(i * 60f) * 2.2f; v.Box(V(a.x - 0.25f, 0.5f, a.y - 0.25f), V(a.x + 0.25f, 3f, a.y + 0.25f), White); }
                v.Cyl(V(0, 3f, 0), 3f, 2.5f, q => Mathf.Repeat(Mathf.Atan2(q.x, q.z) * Mathf.Rad2Deg, 60f) < 30f ? Patina : White, 0.2f);
                v.Ball(V(0, 1.6f, 0), 0.5f, Vox.Glow(H("#9FE3D6"), 1f));
            }
            var go = Mesh(v, "Летающий остров", c, Hs(seed, 6, 6) * 360f);
            if (go == null && captureMesh == null) return;
            // водопад с края: столб воды до моря, внизу — облачко брызг
            var edge = Dir(Hs(seed, 7, 7) * 360f) * (r * 0.62f);
            float fall = c.y + 0.5f;
            var w = new Vox(V(-1.2f, -fall, -1.2f), V(1.2f, 0.75f, 1.2f + r * 0.4f), 0.5f, seed + 1);
            w.Box(V(-0.9f, -0.5f, 0f), V(0.9f, 0.6f, r * 0.4f), q => Vox.Glow(H("#9FD8F2"), 0.2f));
            w.Box(V(-0.9f, -fall, -0.6f), V(0.9f, 0f, 0.5f), q => Vox.Glow(Hs(Mathf.FloorToInt(q.x * 2), Mathf.FloorToInt(q.y * 0.7f), 1) < 0.35f ? H("#F4FBFF") : H("#A9DDF4"), 0.25f), 0.06f);
            if (captureMesh != null)
            {
                int waterPart = capturePartCount;
                Mesh(w, "водопад", Vector3.zero, 0, false);
                captureComponentPartOverride = 0;
                DescribeComponent("ModelChild", null, -2, V(edge.x, 0.25f, edge.y),
                    Quaternion.Euler(0, Mathf.Atan2(-edge.x, -edge.y) * Mathf.Rad2Deg, 0), new[] { (float)waterPart });
                captureComponentPartOverride = -1;
            }
            else
            {
            var wgo = w.Mesh(mat, go.transform, "водопад", Vector3.zero, 0, false);
            if (wgo != null)
            {
                var wo = new Vector3(edge.x, 0.25f, edge.y);
                wgo.transform.localPosition = wo;
                wgo.transform.localRotation = Quaternion.Euler(0, Mathf.Atan2(-edge.x, -edge.y) * Mathf.Rad2Deg, 0);
            }
            }
            if (captureMesh != null)
            {
                captureComponentPartOverride = 0;
                DescribeComponent("Bob", null, -2, Vector3.zero, Quaternion.identity,
                    new[] { 0.8f, 0.12f, 0.6f, seed * 1.7f });
                captureComponentPartOverride = -1;
            }
            else go.AddComponent<Bob>().Set(0.8f, 0.12f, 0.6f, seed);
        }

        // ---------- воздушный шар ----------

        public GameObject Balloon(Vector3 pos, int seed)
        {
            if (Rec("Balloon", pos, seed)) return null;
            var palette = new[] { H("#E8504A"), H("#F6D365"), H("#5FB3C9"), H("#F27C9B"), H("#7FC97F"), H("#B98BE0"), White };
            var a = Pick(palette, seed, 1); var b = Pick(palette, seed + 3, 2);
            if (a == b) b = White;
            var v = new Vox(V(-4f, -0.5f, -4f), V(4f, 11f, 4f), 0.25f, seed);
            v.Ball(V(0, 6.5f, 0), new Vector3(3.4f, 4f, 3.4f), q => Mathf.Repeat(Mathf.Atan2(q.x, q.z) * Mathf.Rad2Deg, 45f) < 22.5f ? a : b);
            v.Cyl(V(0, 2.3f, 0), 1f, 1.4f, b, 2f);
            v.Box(V(-0.8f, 0f, -0.8f), V(0.8f, 1f, 0.8f), q => q.y > 0.75f ? WoodDark : H("#B88A52"));
            foreach (var sx in new[] { -0.7f, 0.7f }) foreach (var sz in new[] { -0.7f, 0.7f }) v.Seg(V(sx, 1f, sz), V(sx * 1.3f, 2.6f, sz * 1.3f), 0.07f, H("#6B5446"));
            v.Ball(V(0, 1.6f, 0), 0.25f, Lamp);
            // Во время запекания шар башни должен проходить через общий перехватчик меша.
            // В обычной игре Mesh по-прежнему создаёт динамический объект транспорта.
            var go = Mesh(v, "Воздушный шар", pos, 0, false);
            return go;
        }

        // ---------- корабли и лодки ----------

        public GameObject Ship(Vector3 pos, float yaw, int seed, bool big)
        {
            if (Rec("Ship", pos, yaw, seed, big)) return null;
            float L = big ? 14f : 6f, Wd = big ? 4.4f : 2.2f;
            var hull = H("#7A5236"); var stripe = Pick(new[] { H("#C94A3F"), H("#3D6FA3"), H("#E0B04E"), White }, seed, 1);
            var v = new Vox(V(-Wd, -1.5f, -L / 2 - 1.5f), V(Wd, big ? 14f : 7f, L / 2 + 2.5f), 0.25f, seed);
            v.Shape(V(-Wd / 2, -1.2f, -L / 2), V(Wd / 2, 1.4f, L / 2 + 1.5f), q =>
            {
                float t = q.z / (L / 2);
                float half = Wd / 2 * Mathf.Sqrt(Mathf.Clamp01(1f - Mathf.Pow(Mathf.Max(0, t), 2f) * 0.95f)) * (t < -0.85f ? 0.85f : 1f);
                float bottom = -1.2f + Mathf.Pow(Mathf.Abs(q.x) / Mathf.Max(0.3f, half), 2f) * 1f + Mathf.Max(0, t) * 0.8f;
                return Mathf.Abs(q.x) <= half && q.y >= bottom && q.z <= L / 2 + 1.5f * Mathf.Clamp01(q.y);
            }, q => q.y > 0.9f ? WoodLight : q.y > 0.4f ? stripe : q.y > -0.4f ? hull : H("#B5473A"));
            v.Erase(V(-Wd / 2 + 0.3f, 1.15f, -L / 2 + 0.4f), V(Wd / 2 - 0.3f, 1.5f, L / 2 - 0.4f));
            if (big)
            {
                v.Box(V(-1.6f, 1.15f, -L / 2 + 0.4f), V(1.6f, 3.4f, -L / 2 + 3.2f), q => q.y > 3.1f ? WoodDark : Cream);
                v.Paint(V(-1.7f, 2f, -L / 2 + 0.3f), V(1.7f, 2.8f, -L / 2 + 0.6f), q => Mathf.Repeat(q.x, 0.8f) < 0.4f ? WarmWin : Cream);
                foreach (var mz in new[] { -1f, 3.5f })
                {
                    float mh = mz < 0 ? 11f : 12.5f;
                    v.Seg(V(0, 1f, mz), V(0, mh, mz), 0.2f, WoodDark);
                    v.Box(V(-2.6f, 4f, mz + 0.2f), V(2.6f, 7.2f, mz + 0.45f), q => Mathf.Repeat(q.y, 1.6f) < 0.25f ? stripe : Cream);
                    v.Box(V(-2.1f, 7.6f, mz + 0.2f), V(2.1f, 10f, mz + 0.45f), Cream);
                    v.Box(V(0.2f, mh - 0.8f, mz - 0.1f), V(1.6f, mh - 0.2f, mz + 0.1f), H("#C94A3F"));
                }
                v.Seg(V(0, 1.2f, L / 2 + 1.4f), V(0, 4.2f, L / 2 + 3.2f), 0.12f, WoodDark);
            }
            else
            {
                v.Seg(V(0, 1f, 0.5f), V(0, 6.5f, 0.5f), 0.12f, WoodDark);
                v.Shape(V(-0.2f, 1.6f, -2.4f), V(0.2f, 6.2f, 0.4f), q => (0.5f - q.z) * 1.15f < (6.3f - q.y) * 0.62f, q => Mathf.Repeat(q.y, 1.2f) < 0.25f ? stripe : White);
            }
            var go = v.Mesh(mat, root, big ? "Парусник" : "Лодка", pos, yaw);
            return go;
        }

        // ---------- движение ----------

        /// <summary>Покачивание на волнах или в воздухе.</summary>
        public class Bob : MonoBehaviour
        {
            float amp = 0.15f, speed = 1f, roll = 2f, phase; Vector3 basePos; Quaternion baseRot;
            public void Set(float amp, float speed, float roll, int seed) => Set(amp, speed, roll, seed * 1.7f);
            public void Set(float amp, float speed, float roll, float phase) { this.amp = amp; this.speed = speed; this.roll = roll; this.phase = phase; basePos = transform.position; baseRot = transform.rotation; }
            void Start() { if (basePos == Vector3.zero) { basePos = transform.position; baseRot = transform.rotation; } }
            void Update()
            {
                float t = Time.time * speed + phase;
                transform.position = basePos + Vector3.up * Mathf.Sin(t) * amp;
                transform.rotation = baseRot * Quaternion.Euler(Mathf.Sin(t * 0.7f) * roll, 0, Mathf.Cos(t * 0.9f) * roll);
            }
        }

        /// <summary>Плавный полёт или плавание по кругу (шары, парусники).</summary>
        public class Drift : MonoBehaviour
        {
            public Vector3 center; public float radius, speed, phase, bob = 1.5f; public bool faceAlong;
            void Update()
            {
                float a = phase + Time.time * speed / Mathf.Max(1f, radius);
                var p = center + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * radius;
                p.y += Mathf.Sin(Time.time * 0.4f + phase) * bob;
                transform.position = p;
                if (faceAlong) transform.rotation = Quaternion.Euler(Mathf.Sin(Time.time * 0.8f + phase) * 1.5f, -a * Mathf.Rad2Deg + (speed > 0 ? 0f : 180f), Mathf.Cos(Time.time * 0.6f + phase) * 2f);
                else transform.rotation = Quaternion.Euler(0, Time.time * 3f + phase * 50f, 0);
            }
        }

        /// <summary>Вращение вокруг вертикали (луч маяка).</summary>
        public class Turn : MonoBehaviour
        {
            public float speed = 30f;
            void Update() => transform.Rotate(0, speed * Time.deltaTime, 0, Space.Self);
        }
    }
}
