using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using MoonCleaners;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LandmarkTracker
{
    [BepInPlugin(Guid, "Landmark Tracker", "1.1.0")]
    public class Plugin : BasePlugin
    {
        public const string Guid = "moonsweepers.landmarktracker";
        internal static ManualLogSource Logger;
        internal static ConfigEntry<int> SavedTarget;
        internal static ConfigEntry<float> GlowStrength;

        public override void Load()
        {
            Logger = Log;
            SavedTarget = Config.Bind("State", "Target", -1, "Index of the tracked landmark (-1 = none).");
            GlowStrength = Config.Bind("Display", "GlowStrength", 1.0f, "Glow intensity multiplier (0.2 = very faint, 2 = strong).");
            new Harmony(Guid).PatchAll(typeof(Patches));
            AddComponent<TrackerBehaviour>();
            Log.LogInfo("Landmark Tracker loaded. F6 = list, F7 = stop tracking.");
        }
    }

    // The game build strips most Object.Find* overloads, so the world and spawned landmark
    // objects are captured from their own Update calls instead.
    static class Patches
    {
        internal static MoonWorld World;
        internal static readonly Dictionary<int, Vector3> ViewPositions = new Dictionary<int, Vector3>();
        internal static bool WantViews = true;
        internal static int Target = -1;

        [HarmonyPostfix, HarmonyPatch(typeof(MoonWorld), "Update")]
        static void WorldUpdate(MoonWorld __instance) => World = __instance;

        [HarmonyPostfix, HarmonyPatch(typeof(MoonWorld), "OnDestroy")]
        static void WorldDestroy(MoonWorld __instance)
        {
            if (World != null && World.Pointer == __instance.Pointer) { World = null; ViewPositions.Clear(); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(MoonLandmarkFlag), "Update")]
        static void FlagUpdate(MoonLandmarkFlag __instance) => Record(__instance.Index, __instance);

        [HarmonyPostfix, HarmonyPatch(typeof(MoonLunarSite), "Update")]
        static void SiteUpdate(MoonLunarSite __instance) => Record(__instance.Index, __instance);

        static void Record(int index, Component c)
        {
            if (!WantViews && index != Target) return;
            try { ViewPositions[index] = c.transform.position; } catch { }
        }
    }

    public class TrackerBehaviour : MonoBehaviour
    {
        public TrackerBehaviour(IntPtr ptr) : base(ptr) { }

        struct Entry
        {
            public int Index;
            public string Name;
            public string Detail;
            public bool IsSite;
            public float Distance;
        }

        enum Filter { All, Flags, Sites }

        // soft palette: no pure black/white
        static readonly Color PanelBg = new Color(0.11f, 0.12f, 0.14f, 0.90f);
        static readonly Color RowBg = new Color(0.17f, 0.18f, 0.21f, 0.85f);
        static readonly Color RowHover = new Color(0.24f, 0.26f, 0.30f, 0.90f);
        static readonly Color RowSelected = new Color(0.30f, 0.27f, 0.20f, 0.95f);
        static readonly Color TextMain = new Color(0.90f, 0.89f, 0.85f);
        static readonly Color TextDim = new Color(0.64f, 0.65f, 0.68f);
        static readonly Color FlagTint = new Color(1f, 0.82f, 0.52f);
        static readonly Color SiteTint = new Color(0.58f, 0.84f, 1f);

        MoonWorld world;
        readonly List<Entry> entries = new List<Entry>();
        float nextRebuild;
        int totalFlags, totalSites, openFlags, openSites;

        bool listOpen;
        Filter filter = Filter.All;
        int scrollRow;
        CursorLockMode prevLock;
        bool prevVisible;

        // clickable areas from the last repaint, in GUI coordinates
        readonly List<(Rect rect, Action act)> clickables = new List<(Rect, Action)>();
        Rect listRect;
        Vector2 mouseGui;

        int target = -1;
        string targetName = "";
        bool targetIsSite;
        Vector3 targetPos;
        bool targetPosValid;
        float nextTargetPos;
        string notice = "";
        float noticeUntil;

        GameObject glowObj;
        Light glow;

        bool spaceChecked;
        bool useTransformPoint;
        bool viewsMatch;
        float nextErrorLog;

        GUIStyle markerStyle, rowStyle, rowRightStyle, headStyle, smallStyle, centerStyle;

        void Start()
        {
            target = Plugin.SavedTarget.Value;
            Patches.Target = target;
        }

        // ---------- world / data ----------

        bool EnsureWorld()
        {
            var w = Patches.World;
            if (w == null) { world = null; return false; }
            if (world != null && world.Pointer == w.Pointer) return true;
            world = w;
            spaceChecked = false;
            Patches.WantViews = true;
            Patches.ViewPositions.Clear();
            Plugin.Logger.LogInfo($"MoonWorld found, {world.LandmarkCount} landmarks.");
            return true;
        }

        Vector3 CameraPos()
        {
            var cam = Camera.main;
            return cam != null ? cam.transform.position : Vector3.zero;
        }

        bool LandmarkPosition(int index, out Vector3 pos, out Vector3 up)
        {
            pos = Vector3.zero; up = Vector3.up;
            try
            {
                Vector3 dir = world.LandmarkDirection(index);
                bool onStructure = false;
                Vector3 p = world.SurfaceAt(dir, out up, out onStructure);
                if (useTransformPoint)
                {
                    p = world.transform.TransformPoint(p);
                    up = world.transform.TransformDirection(up);
                }
                pos = p;
                return true;
            }
            catch (Exception e)
            {
                LogError($"LandmarkPosition({index})", e);
                return false;
            }
        }

        // Compare computed points with spawned flag/site objects to learn which coordinate space SurfaceAt uses.
        void CheckSpace()
        {
            if (spaceChecked) return;
            var views = Patches.ViewPositions.Select(kv => (index: kv.Key, pos: kv.Value)).ToList();
            if (views.Count == 0) return;

            float rawErr = 0, tpErr = 0; int n = 0;
            foreach (var v in views.Take(8))
            {
                Vector3 dir = world.LandmarkDirection(v.index);
                Vector3 up; bool on;
                Vector3 p = world.SurfaceAt(dir, out up, out on);
                rawErr += Vector3.Distance(p, v.pos);
                tpErr += Vector3.Distance(world.transform.TransformPoint(p), v.pos);
                n++;
            }
            rawErr /= n; tpErr /= n;
            useTransformPoint = tpErr + 0.5f < rawErr;
            spaceChecked = true;
            Patches.WantViews = false;
            viewsMatch = Math.Min(rawErr, tpErr) <= 25f;
            Plugin.Logger.LogInfo($"Space check on {n} spawned landmarks: raw error {rawErr:F1} m, transformed error {tpErr:F1} m -> using {(useTransformPoint ? "TransformPoint" : "raw")}.");
            if (!viewsMatch)
                Plugin.Logger.LogWarning("Computed landmark positions do not match spawned objects; marker may be offset.");
        }

        void Rebuild()
        {
            entries.Clear();
            totalFlags = totalSites = openFlags = openSites = 0;
            Vector3 cam = CameraPos();
            int count = world.LandmarkCount;
            for (int i = 0; i < count; i++)
            {
                MoonLandmark lm = world.Landmark(i);
                if (lm == null) continue;
                bool site = lm.kind == MoonLandmarkKind.Site;
                if (site) totalSites++; else totalFlags++;
                if (world.IsLandmarkRaised(i)) continue;
                if (site) openSites++; else openFlags++;

                float d = -1;
                if (LandmarkPosition(i, out var p, out _)) d = Vector3.Distance(cam, p);
                string detail = site ? $"{lm.nation} {lm.Year}" : "Drapeau";
                entries.Add(new Entry { Index = i, Name = lm.name, Detail = detail, IsSite = site, Distance = d });
            }
            entries.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        }

        List<Entry> Shown() =>
            entries.Where(en => filter == Filter.All || (filter == Filter.Sites) == en.IsSite).ToList();

        // ---------- per frame ----------

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.f6Key.wasPressedThisFrame) ToggleList();
                if (kb.f7Key.wasPressedThisFrame) SetTarget(-1);
            }

            try
            {
                if (listOpen) HandleMouse();
                if (!EnsureWorld()) { HideGlow(); return; }
                CheckSpace();

                if (listOpen && Time.unscaledTime >= nextRebuild)
                {
                    nextRebuild = Time.unscaledTime + 1f;
                    Rebuild();
                }

                UpdateTarget();
            }
            catch (Exception e) { LogError("Update", e); }
        }

        void HandleMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 p = mouse.position.ReadValue();
            mouseGui = new Vector2(p.x, Screen.height - p.y);

            float wheel = mouse.scroll.ReadValue().y;
            if (wheel != 0 && listRect.Contains(mouseGui))
            {
                scrollRow += wheel > 0 ? -3 : 3;
                if (scrollRow < 0) scrollRow = 0;
            }

            if (!mouse.leftButton.wasPressedThisFrame) return;
            foreach (var c in clickables)
                if (c.rect.Contains(mouseGui)) { c.act(); break; }
        }

        void LateUpdate()
        {
            if (listOpen)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        void ToggleList()
        {
            listOpen = !listOpen;
            if (listOpen)
            {
                prevLock = Cursor.lockState;
                prevVisible = Cursor.visible;
                nextRebuild = 0;
                scrollRow = 0;
            }
            else
            {
                clickables.Clear();
                Cursor.lockState = prevLock;
                Cursor.visible = prevVisible;
            }
        }

        void SetTarget(int index)
        {
            target = index;
            Patches.Target = index;
            targetPosValid = false;
            nextTargetPos = 0;
            Plugin.SavedTarget.Value = index;
            if (index < 0) HideGlow();
        }

        void UpdateTarget()
        {
            if (target < 0) return;
            if (target >= world.LandmarkCount) { SetTarget(-1); return; }

            if (world.IsLandmarkRaised(target))
            {
                notice = $"{targetName} débloqué. Suivi terminé.";
                noticeUntil = Time.unscaledTime + 5f;
                SetTarget(-1);
                return;
            }

            if (Time.unscaledTime >= nextTargetPos)
            {
                nextTargetPos = Time.unscaledTime + 0.5f;
                MoonLandmark lm = world.Landmark(target);
                if (lm != null) { targetName = lm.name; targetIsSite = lm.kind == MoonLandmarkKind.Site; }
                if (LandmarkPosition(target, out var p, out var up))
                {
                    // exact position of the spawned object when it is nearby
                    if (viewsMatch && Patches.ViewPositions.TryGetValue(target, out var vp)) p = vp;
                    targetPos = p;
                    targetPosValid = true;
                    PlaceGlow(p, up);
                }
            }

            if (glow != null)
            {
                // slow breathing, 4 s period, never fully off: no flashing
                float t = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (Mathf.PI * 2f / 4f));
                glow.intensity = Mathf.Lerp(1.4f, 2.4f, t) * Mathf.Max(0.05f, Plugin.GlowStrength.Value);
            }
        }

        void PlaceGlow(Vector3 pos, Vector3 up)
        {
            try
            {
                if (glowObj == null)
                {
                    glowObj = new GameObject("LandmarkTrackerGlow");
                    UnityEngine.Object.DontDestroyOnLoad(glowObj);
                    glow = glowObj.AddComponent<Light>();
                    glow.type = LightType.Point;
                    glow.shadows = LightShadows.None;
                    glow.range = 16f;
                }
                glowObj.SetActive(true);
                glow.color = targetIsSite ? SiteTint : FlagTint;
                if (up.sqrMagnitude < 0.01f) up = Vector3.up;
                glowObj.transform.position = pos + up.normalized * 2.5f;
            }
            catch (Exception e) { LogError("Glow", e); }
        }

        void HideGlow()
        {
            if (glowObj != null) glowObj.SetActive(false);
        }

        void LogError(string where, Exception e)
        {
            if (Time.unscaledTime < nextErrorLog) return;
            nextErrorLog = Time.unscaledTime + 5f;
            Plugin.Logger.LogError($"{where}: {e}");
        }

        // ---------- GUI (only GUI.Label and GUI.DrawTexture exist in this game build) ----------

        GUIStyle MakeStyle(int size, TextAnchor anchor, Color color)
        {
            var s = new GUIStyle(GUI.skin.label) { fontSize = size, alignment = anchor };
            s.normal.textColor = color;
            return s;
        }

        void InitStyles()
        {
            if (markerStyle != null) return;
            markerStyle = MakeStyle(15, TextAnchor.MiddleCenter, TextMain);
            centerStyle = MakeStyle(13, TextAnchor.MiddleCenter, TextMain);
            rowStyle = MakeStyle(13, TextAnchor.MiddleLeft, TextMain);
            rowRightStyle = MakeStyle(12, TextAnchor.MiddleRight, TextDim);
            headStyle = MakeStyle(16, TextAnchor.MiddleLeft, TextMain);
            smallStyle = MakeStyle(12, TextAnchor.MiddleLeft, TextDim);
        }

        void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        void Text(Rect r, string s, GUIStyle style, Color? tint = null)
        {
            if (tint.HasValue)
            {
                var old = GUI.contentColor;
                GUI.contentColor = tint.Value;
                GUI.Label(r, s, style);
                GUI.contentColor = old;
            }
            else GUI.Label(r, s, style);
        }

        void Button(Rect r, string label, bool active, Action act)
        {
            bool hover = r.Contains(mouseGui);
            Fill(r, active ? RowSelected : hover ? RowHover : RowBg);
            Text(r, label, centerStyle);
            clickables.Add((r, act));
        }

        void OnGUI()
        {
            try
            {
                if (Event.current.type != EventType.Repaint) return;
                InitStyles();
                if (listOpen) clickables.Clear();

                if (world == null)
                {
                    if (listOpen)
                    {
                        Rect r = new Rect(24, 80, 400, 56);
                        Fill(r, PanelBg);
                        Text(new Rect(r.x + 12, r.y + 6, r.width - 24, 22), "Landmark Tracker", headStyle);
                        Text(new Rect(r.x + 12, r.y + 28, r.width - 24, 20), "Monde lunaire pas encore chargé. Entre dans une partie.", smallStyle);
                    }
                    return;
                }

                DrawMarker();
                if (listOpen) DrawList();
                if (Time.unscaledTime < noticeUntil)
                {
                    Rect n = new Rect(Screen.width / 2f - 220, 56, 440, 30);
                    Fill(n, PanelBg);
                    Text(n, notice, markerStyle);
                }
            }
            catch (Exception e) { LogError("OnGUI", e); }
        }

        void DrawMarker()
        {
            if (target < 0 || !targetPosValid) return;
            var cam = Camera.main;
            if (cam == null) return;

            float dist = Vector3.Distance(cam.transform.position, targetPos);
            string label = $"{targetName}  {FormatDist(dist)}";
            Vector3 lift = (targetPos - world.transform.position).normalized * 3f;
            Vector3 sp = cam.WorldToScreenPoint(targetPos + lift);
            bool behind = sp.z < 0;
            float x = sp.x, y = Screen.height - sp.y;
            if (behind) { x = Screen.width - x; y = Screen.height - y; }

            float margin = 60f;
            bool onScreen = !behind && x > margin && x < Screen.width - margin && y > margin && y < Screen.height - margin;
            Color c = targetIsSite ? SiteTint : FlagTint;
            if (onScreen)
            {
                Text(new Rect(x - 10, y - 28, 20, 20), "◆", markerStyle, c);
                Rect lr = new Rect(x - 130, y - 10, 260, 22);
                Fill(lr, new Color(PanelBg.r, PanelBg.g, PanelBg.b, 0.55f));
                Text(lr, label, markerStyle, c);
            }
            else
            {
                Vector2 center = new Vector2(Screen.width / 2f, Screen.height / 2f);
                Vector2 d = new Vector2(x, y) - center;
                if (d.sqrMagnitude < 1f) d = Vector2.up;
                float sx = (Screen.width / 2f - margin) / Mathf.Max(0.001f, Mathf.Abs(d.x));
                float sy = (Screen.height / 2f - margin) / Mathf.Max(0.001f, Mathf.Abs(d.y));
                Vector2 e = center + d * Mathf.Min(sx, sy);
                string arrow = Mathf.Abs(d.x) > Mathf.Abs(d.y) ? (d.x > 0 ? "▶" : "◀") : (d.y > 0 ? "▼" : "▲");
                Rect lr = new Rect(e.x - 140, e.y - 11, 280, 22);
                Fill(lr, new Color(PanelBg.r, PanelBg.g, PanelBg.b, 0.55f));
                Text(lr, $"{arrow}  {label}", markerStyle, c);
            }
        }

        static string FormatDist(float m) => m < 0 ? "?" : m >= 1000f ? $"{m / 1000f:F2} km" : $"{m:F0} m";

        void DrawList()
        {
            float w = 420, h = Mathf.Min(600, Screen.height - 120);
            Rect box = new Rect(24, 80, w, h);
            Fill(box, PanelBg);

            float x = box.x + 12, y = box.y + 10, iw = w - 24;
            Text(new Rect(x, y, iw, 24), "Drapeaux et sites restants", headStyle); y += 26;
            Text(new Rect(x, y, iw, 18), $"{openFlags}/{totalFlags} drapeaux · {openSites}/{totalSites} sites · F6 fermer · F7 arrêter", smallStyle); y += 26;

            float bw = (iw - 8) / 3f;
            Button(new Rect(x, y, bw, 26), "Tous", filter == Filter.All, () => { filter = Filter.All; scrollRow = 0; });
            Button(new Rect(x + bw + 4, y, bw, 26), "Drapeaux", filter == Filter.Flags, () => { filter = Filter.Flags; scrollRow = 0; });
            Button(new Rect(x + 2 * (bw + 4), y, bw, 26), "Sites", filter == Filter.Sites, () => { filter = Filter.Sites; scrollRow = 0; });
            y += 34;

            if (target >= 0)
            {
                Text(new Rect(x, y, iw - 100, 24), $"Suivi : {targetName}", rowStyle, targetIsSite ? SiteTint : FlagTint);
                Button(new Rect(x + iw - 96, y, 96, 24), "Arrêter", false, () => SetTarget(-1));
                y += 32;
            }

            var shown = Shown();
            float rowH = 28;
            listRect = new Rect(x, y, iw, box.yMax - y - 28);
            int visible = Mathf.Max(1, (int)(listRect.height / rowH));
            int maxScroll = Mathf.Max(0, shown.Count - visible);
            if (scrollRow > maxScroll) scrollRow = maxScroll;

            for (int k = 0; k < visible && scrollRow + k < shown.Count; k++)
            {
                var en = shown[scrollRow + k];
                Rect r = new Rect(x, y + k * rowH, iw, rowH - 3);
                bool hover = r.Contains(mouseGui);
                Fill(r, en.Index == target ? RowSelected : hover ? RowHover : RowBg);
                Color tint = en.IsSite ? SiteTint : FlagTint;
                Text(new Rect(r.x + 8, r.y, 18, r.height), en.IsSite ? "◇" : "●", rowStyle, tint);
                Text(new Rect(r.x + 26, r.y, r.width - 130, r.height), $"{en.Name}  ·  {en.Detail}", rowStyle);
                Text(new Rect(r.xMax - 100, r.y, 92, r.height), FormatDist(en.Distance), rowRightStyle);
                int idx = en.Index; string nm = en.Name; bool site = en.IsSite;
                clickables.Add((r, () => { SetTarget(idx); targetName = nm; targetIsSite = site; }));
            }

            string pos = shown.Count == 0 ? "Rien à afficher" :
                $"{scrollRow + 1}-{Mathf.Min(shown.Count, scrollRow + visible)} sur {shown.Count} · molette pour défiler";
            Text(new Rect(x, box.yMax - 24, iw, 18), pos, smallStyle);
        }

        void OnDestroy()
        {
            if (glowObj != null) UnityEngine.Object.Destroy(glowObj);
        }
    }
}
