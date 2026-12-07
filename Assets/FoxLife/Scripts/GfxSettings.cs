using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FoxLife
{
    /// <summary>
    /// Настройки графики, которые игрок подстраивает под свой компьютер: сколько земли вокруг камеры подробная,
    /// докуда виден средний (ступенчатый) вид, дальность обзора, настоящие деревья, живность, тени, сглаживание
    /// и разрешение кадра. Хранятся в PlayerPrefs, применяются сразу.
    /// </summary>
    public static class GfxSettings
    {
        /// <summary>Радиус подробной воксельной земли, м.</summary>
        public static float Detail = 100f;
        /// <summary>Докуда виден средний вид (ступеньки по 1 м), м; 0 — выключен (сразу дальний вид).</summary>
        public static float Mid = 380f;
        /// <summary>Дальность обзора: множитель дальней плоскости камеры (и реже туман).</summary>
        public static float View = 1f;
        /// <summary>Сколько вокруг настоящих деревьев: множитель радиуса.</summary>
        public static float Trees = 1f;
        /// <summary>Тени: 0 — нет, 1 — близко, 2 — обычно, 3 — далеко, 4 — очень далеко, 5 — до горизонта.</summary>
        public static int Shadows = 2;
        /// <summary>Сглаживание краёв: 1, 2, 4 или 8 выборок.</summary>
        public static int Msaa = 4;
        /// <summary>Разрешение кадра (доля экрана): на слабых компьютерах — меньше.</summary>
        public static float Scale = 1f;
        /// <summary>Зверушки вокруг камеры.</summary>
        public static bool Fauna = true;

        static bool loaded;
        public static readonly string[] ShadowNames = { "нет", "близко", "обычно", "далеко", "очень далеко", "до горизонта" };
        static readonly float[] ShadowDist = { 0f, 25f, 45f, 90f, 200f, 500f };

        // Пределы — только здравого смысла: остров 1,6 × 1,0 км, подробную землю можно включить на весь остров.
        // Нагрузку выбирает игрок, игра не обрезает его выбор.
        public const float DetailMin = 40f, DetailMax = 2000f, MidMin = 150f, MidMax = 2500f;
        public const float ViewMin = 0.5f, ViewMax = 8f, TreesMin = 0.3f, TreesMax = 12f, ScaleMin = 0.5f, ScaleMax = 2f;
        public static readonly string[] PresetNames = { "Слабый компьютер", "Средний", "Мощный" };

        public static void Load()
        {
            if (loaded) return;
            loaded = true;
            Detail = PlayerPrefs.GetFloat("gfx_detail", Detail);
            Mid = PlayerPrefs.GetFloat("gfx_mid", Mid);
            View = PlayerPrefs.GetFloat("gfx_view", View);
            Trees = PlayerPrefs.GetFloat("gfx_trees", Trees);
            Shadows = PlayerPrefs.GetInt("gfx_shadows", Shadows);
            Msaa = PlayerPrefs.GetInt("gfx_msaa", Msaa);
            Scale = PlayerPrefs.GetFloat("gfx_scale", Scale);
            Fauna = PlayerPrefs.GetInt("gfx_fauna", 1) == 1;
            Clamp();
        }

        static void Clamp()
        {
            Detail = Mathf.Clamp(Detail, DetailMin, DetailMax);
            Mid = Mid < MidMin ? 0f : Mathf.Min(Mid, MidMax);
            View = Mathf.Clamp(View, ViewMin, ViewMax);
            Trees = Mathf.Clamp(Trees, TreesMin, TreesMax);
            Shadows = Mathf.Clamp(Shadows, 0, ShadowNames.Length - 1);
            Msaa = Msaa >= 8 ? 8 : Msaa >= 4 ? 4 : Msaa >= 2 ? 2 : 1;
            Scale = Mathf.Clamp(Scale, ScaleMin, ScaleMax);
        }

        public static void Save()
        {
            Clamp();
            PlayerPrefs.SetFloat("gfx_detail", Detail);
            PlayerPrefs.SetFloat("gfx_mid", Mid);
            PlayerPrefs.SetFloat("gfx_view", View);
            PlayerPrefs.SetFloat("gfx_trees", Trees);
            PlayerPrefs.SetInt("gfx_shadows", Shadows);
            PlayerPrefs.SetInt("gfx_msaa", Msaa);
            PlayerPrefs.SetFloat("gfx_scale", Scale);
            PlayerPrefs.SetInt("gfx_fauna", Fauna ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>Готовый набор: 0 — слабый компьютер, 1 — средний, 2 — мощный.</summary>
        public static void Preset(int k)
        {
            switch (k)
            {
                case 0: Detail = 70f; Mid = 0f; View = 0.7f; Trees = 0.6f; Shadows = 1; Msaa = 1; Scale = 0.75f; Fauna = false; break;
                case 1: Detail = 100f; Mid = 380f; View = 1f; Trees = 1f; Shadows = 2; Msaa = 4; Scale = 1f; Fauna = true; break;
                default: Detail = 160f; Mid = 700f; View = 1.8f; Trees = 1.5f; Shadows = 3; Msaa = 4; Scale = 1f; Fauna = true; break;
            }
            Apply();
            Save();
        }

        /// <summary>Применить то, что живёт в настройках URP и камеры (остальное читается каждый кадр).</summary>
        public static void Apply()
        {
            Load();
            Clamp();
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.shadowDistance = Mathf.Max(1f, ShadowDist[Shadows]);
                urp.msaaSampleCount = Msaa;
                urp.renderScale = Scale;
            }
            var sun = RenderSettings.sun;
            if (sun == null && Game.I != null) foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.type == LightType.Directional) { sun = l; break; }
            if (sun != null) sun.shadows = Shadows == 0 ? LightShadows.None : LightShadows.Soft;
        }
    }
}
