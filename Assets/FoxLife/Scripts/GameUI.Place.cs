using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Табличка места: когда камера в меню города переходит в другое поселение или край острова, вверху экрана плавно
    /// появляется его название и девиз (Хартбрук — «Где сходятся реки и дороги»), а потом тает. В обычной игре не показывается.
    /// </summary>
    public partial class GameUI
    {
        string placeName = "", placeMotto = "", placeShown = "";
        float placeTime = -99f, placeCheck;
        GUIStyle sPlace, sPlaceMotto;

        void Update()
        {
            // место ищется раз в полсекунды, а не в OnGUI (тот вызывается несколько раз за кадр)
            if (G == null || G.cam == null || G.loading) return;
            if (G.mode != Mode.Town) { placeShown = ""; placeTime = -99f; return; } // вернулись в меню города — покажем, где камера
            if (Time.unscaledTime < placeCheck) return;
            placeCheck = Time.unscaledTime + 0.5f;
            var t = G.cam.target;
            string name = Landmarks.PlaceAt(new Vector2(t.x, t.z), out string motto);
            if (string.IsNullOrEmpty(name) || name == placeShown) return;
            bool first = placeShown == "";
            placeShown = name; placeName = name; placeMotto = motto;
            placeTime = first ? Time.unscaledTime + 1.5f : Time.unscaledTime; // при загрузке — чуть позже, когда экран уже виден
        }

        void PlaceBanner()
        {
            float age = Time.unscaledTime - placeTime;
            const float In = 1.2f, Hold = 3.5f, Out = 1.8f;
            if (age < 0f || age > In + Hold + Out || string.IsNullOrEmpty(placeName)) return;
            float a = age < In ? age / In : age < In + Hold ? 1f : 1f - (age - In - Hold) / Out;
            a = a * a * (3f - 2f * a);
            if (sPlace == null)
            {
                sPlace = new GUIStyle(sLabel) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                sPlaceMotto = new GUIStyle(sLabel) { fontSize = 15, fontStyle = FontStyle.Italic, alignment = TextAnchor.MiddleCenter };
                sPlace.normal.textColor = sPlaceMotto.normal.textColor = Color.white; // цвет — из GUI.color
            }
            var old = GUI.color;
            float y = 70f - (1f - a) * 8f;
            var r = new Rect(vw / 2f - 300f, y, 600f, 40f);
            var rm = new Rect(vw / 2f - 300f, y + 38f, 600f, 24f);
            // тёмная обводка и тень: надпись читается и на снегу, и на светлой мостовой
            GUI.color = new Color(0.12f, 0.08f, 0.05f, 0.35f * a);
            foreach (var o in new[] { new Vector2(-1, 0), new Vector2(1, 0), new Vector2(0, -1), new Vector2(0, 1), new Vector2(2, 2) })
            {
                GUI.Label(new Rect(r.x + o.x, r.y + o.y, r.width, r.height), placeName, sPlace);
                GUI.Label(new Rect(rm.x + o.x, rm.y + o.y, rm.width, rm.height), placeMotto, sPlaceMotto);
            }
            GUI.color = new Color(1f, 0.97f, 0.9f, a);
            GUI.Label(r, placeName, sPlace);
            GUI.color = new Color(1f, 0.93f, 0.8f, a * 0.95f);
            GUI.Label(rm, placeMotto, sPlaceMotto);
            // тонкая черта между названием и девизом
            GUI.color = new Color(1f, 0.93f, 0.8f, a * 0.6f);
            float w = 60f + 140f * a;
            GUI.DrawTexture(new Rect(vw / 2f - w / 2f, y + 38f, w, 1.5f), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
