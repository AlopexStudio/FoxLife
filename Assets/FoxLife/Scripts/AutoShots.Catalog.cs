using System.Collections;
using System.IO;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// «-foxcatalog папка»: паспорт каждой вещи — снимки спереди (со стороны −Z), сбоку и сверху, с метками:
    /// зелёные плитки — где встаёт лисичка, оранжевый кубик со стрелкой — где она оказывается и куда смотрит,
    /// синяя стрелка — «лицо» предмета (−Z). Плюс проверка без глаз: стоя на месте, лисичка должна смотреть
    /// на предмет, а не мимо или спиной. Так ловятся развёрнутые детали (опора, экран, окуляр, сиденье).
    /// </summary>
    public partial class AutoShots
    {
        bool catalogOnly;

        IEnumerator CatalogShots()
        {
            var g = Game.I;
            while (g.loading) yield return null;
            g.NewGame();
            yield return new WaitForSeconds(0.3f);
            while (g.loading) yield return null;
            g.PlayFamily(0);
            yield return new WaitForSeconds(1.5f);
            g.SetSpeed(0);

            const int VW = 300, VH = 260;
            var rt = new RenderTexture(VW, VH, 16) { antiAliasing = 4 };
            var sheet = new Texture2D(VW * 3, VH, TextureFormat.RGB24, false);
            var camGo = new GameObject("Catalog camera");
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.93f, 0.91f, 0.87f);
            cam.cullingMask = 1 << 30;
            cam.fieldOfView = 30f;
            var light = new GameObject("Catalog light").AddComponent<Light>();
            light.type = LightType.Directional; light.cullingMask = 1 << 30; light.intensity = 1.1f;
            light.transform.rotation = Quaternion.Euler(40, -30, 0);

            int problems = 0, n = 0;
            foreach (var def in Catalog.All)
            {
                if (def.slots.Count == 0 && def.actions.Count == 0) continue;
                Furniture f = null;
                GameObject marks = null;
                try
                {
                    f = g.SpawnFurniture(def, Vector2Int.zero, 0, true);
                    f.transform.position = new Vector3(0, -400f, 0);
                    f.transform.rotation = Quaternion.identity;
                    marks = Marks(f);
                    SetLayerAll(f.transform, 30);
                    SetLayerAll(marks.transform, 30);
                    problems += CheckFacing(f);
                }
                catch (System.Exception e) { log.WriteLine($"ПАСПОРТ {def.id}: ошибка {e.Message}"); if (f != null) Destroy(f.gameObject); continue; }

                var b = new Bounds(f.transform.position, Vector3.one);
                foreach (var r in f.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
                foreach (var r in marks.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
                float rad = Mathf.Max(0.8f, b.extents.magnitude);
                float dist = rad / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.05f;
                // спереди (со стороны −Z, откуда подходит лисичка), сбоку (+X), сверху
                var views = new[] { new Vector3(0.25f, 0.45f, -1f), new Vector3(1f, 0.35f, 0.05f), new Vector3(0.02f, 1f, -0.12f) };
                RenderSettings.fog = false;
                for (int v = 0; v < 3; v++)
                {
                    cam.transform.position = b.center + views[v].normalized * dist;
                    cam.transform.LookAt(b.center);
                    cam.nearClipPlane = 0.05f; cam.farClipPlane = dist + rad * 3f;
                    cam.targetTexture = rt;
                    PostFX.RenderTo(cam, rt);
                    RenderTexture.active = rt;
                    sheet.ReadPixels(new Rect(0, 0, VW, VH), v * VW, 0);
                    RenderTexture.active = null;
                }
                RenderSettings.fog = true;
                sheet.Apply();
                File.WriteAllBytes(Path.Combine(dir, $"{n:000}_{def.id}.png"), sheet.EncodeToPNG());
                n++;
                Destroy(marks);
                f.gameObject.SetActive(false);
                Destroy(f.gameObject);
                yield return null;
            }
            log.WriteLine($"ПАСПОРТ: вещей {n}, подозрительных слотов {problems}");
            Application.Quit();
        }

        static void SetLayerAll(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            foreach (Transform c in t) SetLayerAll(c, layer);
        }

        static Vector3 LocalCell(FurnitureDef d, Vector2Int c) => new Vector3(c.x + 0.5f - d.w / 2f, 0, c.y + 0.5f - d.d / 2f);

        /// <summary>Метки слотов: зелёные клетки «здесь стоит», оранжевая поза со стрелкой взгляда, синяя стрелка «лицо» (−Z).</summary>
        GameObject Marks(Furniture f)
        {
            var go = new GameObject("метки");
            go.transform.SetParent(f.transform, false);
            var st = go.AddComponent<Styleable>();
            st.kind = SurfaceKind.Outdoor; st.displayName = null;
            st.AddPart("клетка", StyleData.Make("Гладкий", "#46C45A"));
            st.AddPart("поза", StyleData.Make("Гладкий", "#FF8A2A"));
            st.AddPart("лицо", StyleData.Make("Гладкий", "#3A6FE0"));
            var t = go.transform;
            foreach (var s in f.def.slots)
            {
                foreach (var c in s.stands) Shapes.Box(st, 0, t, LocalCell(f.def, c) + Vector3.up * 0.01f, new Vector3(0.8f, 0.02f, 0.8f));
                Shapes.Box(st, 1, t, s.pose + Vector3.up * 0.08f, Vector3.one * 0.14f);
                var fwd = Quaternion.Euler(0, s.yaw, 0) * Vector3.forward;
                Shapes.Box(st, 1, t, s.pose + Vector3.up * 0.08f + fwd * 0.3f, new Vector3(0.05f, 0.05f, 0.5f), Quaternion.LookRotation(fwd).eulerAngles);
            }
            float back = -f.def.d / 2f - 0.15f;
            Shapes.Box(st, 2, t, new Vector3(0, 0.03f, back - 0.25f), new Vector3(0.06f, 0.06f, 0.5f));
            Shapes.Box(st, 2, t, new Vector3(0, 0.03f, back - 0.52f), new Vector3(0.18f, 0.06f, 0.06f));
            return go;
        }

        /// <summary>
        /// Слот «пользоваться стоя» (не на предмете): с клетки, где стоит лисичка, предмет должен быть впереди
        /// по направлению взгляда (yaw). Иначе она будет рисовать спиной к холсту или смотреть в стену.
        /// </summary>
        int CheckFacing(Furniture f)
        {
            int bad = 0;
            bool onObject = f.def.actions.Exists(a => a.onObject);
            for (int i = 0; i < f.def.slots.Count; i++)
            {
                var s = f.def.slots[i];
                var fwd = Quaternion.Euler(0, s.yaw, 0) * Vector3.forward;
                // поза снаружи предмета — значит, лисичка стоит рядом и смотрит на него
                bool outside = Mathf.Abs(s.pose.x) > f.def.w / 2f - 0.05f || Mathf.Abs(s.pose.z) > f.def.d / 2f - 0.05f;
                if (onObject && !outside) continue;
                var toItem = -new Vector3(s.pose.x, 0, s.pose.z);
                if (toItem.sqrMagnitude < 0.01f) continue;
                float ang = Vector3.Angle(fwd, toItem);
                if (ang > 60f) { bad++; log.WriteLine($"ПАСПОРТ {f.def.id} слот {i}: лисичка смотрит мимо предмета на {ang:0}° (yaw {s.yaw}, поза {s.pose})"); }
            }
            return bad;
        }
    }
}
