// Township Lag Fix for A Township Tale (MelonLoader)
//  - safe fixes that run all the time (quiet logging, cheaper water reflections, smoother texture loading)
//  - a lag finder: press Scroll Lock and it times every running script (the game's and every mod's) for 20 seconds,
//    then writes UserData\LagFix\lag_report.txt with what costs the most.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

[assembly: MelonInfo(typeof(LagFix.Main), "Township Lag Fix", "1.5.1", "Griffin")]
[assembly: MelonGame]

namespace LagFix
{
    public class Main : MelonMod
    {
        MelonPreferences_Entry<bool> quietLogs, smoothLoading, reuseCollisions, highPriority, noThrottle, fixPhantomVac, fixWayfarer, fixRepairShop, fixPets, fixOthers, lightSaver;
        MelonPreferences_Entry<string> water, profileKey, throttle;
        MelonPreferences_Entry<int> waterSize, profileSeconds, maxShadowLights, lightCullDistance;
        string folder;

        public override void OnInitializeMelon()
        {
            var c = MelonPreferences.CreateCategory("LagFix", "Township Lag Fix");
            quietLogs = c.CreateEntry("QuietLogs", true, description: "Skip stack traces on ordinary log lines and warnings (errors keep theirs). Big win when anything spams the log.");
            water = c.CreateEntry("WaterReflections", "low", description: "low = smaller reflection/refraction pictures and no blur, off = no reflections at all, game = leave the water alone");
            waterSize = c.CreateEntry("WaterTextureSize", 512, description: "Largest water reflection picture size for 'low' (the game uses up to 2048, rendered again for each eye)");
            smoothLoading = c.CreateEntry("SmoothLoading", true, description: "Bigger, steadier texture upload budget so new areas stutter less");
            reuseCollisions = c.CreateEntry("ReuseCollisionData", true, description: "Physics reuses collision data instead of making garbage every contact");
            highPriority = c.CreateEntry("HighPriority", true, description: "Ask Windows to give the game's threads the CPU first (above browsers, Discord and so on)");
            noThrottle = c.CreateEntry("NoPowerThrottling", true, description: "Tell Windows never to put the game into power-saving (EcoQoS) mode");
            throttle = c.CreateEntry("ThrottleMods", "RepairShop=2, ShieldShrine=2, CustomIngots.Config=10, ZiplineArrow=2, ReGuard=5, WeightIndicator=5",
                description: "Run these mods' every-frame code only every Nth frame (mod file name = N). The lag finder showed they cost the most. Remove a mod from the list if it acts slow or sluggish. Empty = no throttling.");
            fixPhantomVac = c.CreateEntry("FixPhantomVac", true, description: "PhantomVac searched every network object by name 4 times a second; share one search every 2 seconds instead");
            fixWayfarer = c.CreateEntry("FixWayfarer", true, description: "Wayfarer searched every mesh in the world for water every 4 seconds and every network object every half second; do those every 20 s (or after moving 40 m) and every 2 s");
            fixRepairShop = c.CreateEntry("FixRepairShop", true, description: "RepairShop searched every object in the world (even hidden ones) twice a second for its workers; do it every 3 s");
            fixPets = c.CreateEntry("FixPets", true, description: "Pet mod searched every object in the world for pets twice a second and for your tablet 4 times a second; do those every 3 s and every 1 s");
            fixOthers = c.CreateEntry("FixOtherMods", true, description: "Custom Ingots and PhantomVac's shrink check searched the whole world every 0.5-1 s; do it every 2-3 s");
            lightSaver = c.CreateEntry("LightSaver", true, description: "Only the nearest lamps cast shadows, lamps far away switch off, and mirror-like reflection probes update every few seconds instead of every frame");
            maxShadowLights = c.CreateEntry("ShadowLights", 2, description: "How many nearby lamps/torches may cast shadows (each one re-draws the scene up to 6 times)");
            lightCullDistance = c.CreateEntry("LampDistance", 60, description: "Lamps further than this many metres (plus their reach) are switched off");
            profileKey = c.CreateEntry("LagFinderKey", "ScrollLock", description: "Key that starts the lag finder");
            profileSeconds = c.CreateEntry("LagFinderSeconds", 20, description: "How long the lag finder measures");
            folder = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "LagFix");
            Directory.CreateDirectory(folder);

            if (quietLogs.Value)
            {
                Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
                Application.SetStackTraceLogType(LogType.Warning, StackTraceLogType.None);
            }
            if (smoothLoading.Value)
            {
                QualitySettings.asyncUploadTimeSlice = Mathf.Max(QualitySettings.asyncUploadTimeSlice, 4);
                QualitySettings.asyncUploadBufferSize = Mathf.Max(QualitySettings.asyncUploadBufferSize, 32);
                QualitySettings.asyncUploadPersistentBuffer = true;
            }
            if (reuseCollisions.Value) Physics.reuseCollisionCallbacks = true;
            if (throttle.Value == "PhantomVac=2, RepairShop=2, Wayfarer=3, ShieldShrine=2, CustomIngots.Config=10, ZiplineArrow=2, ReGuard=5, WeightIndicator=5") throttle.Value = "RepairShop=2, ShieldShrine=2, CustomIngots.Config=10, ZiplineArrow=2, ReGuard=5, WeightIndicator=5";
            CpuSetup();
            MelonCoroutines.Start(WaterLoop());
            LoggerInstance.Msg("Township Lag Fix ready - quiet logs " + (quietLogs.Value ? "on" : "off") + ", water " + water.Value + ", lag finder on " + profileKey.Value);
        }

        // ---------------- CPU ----------------
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetPriorityClass(IntPtr process, uint priorityClass);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottlingState info, uint size);
        const uint HIGH_PRIORITY_CLASS = 0x80;
        const int ProcessPowerThrottling = 4;

        void CpuSetup()
        {
            var note = new StringBuilder();
            if (highPriority.Value)
            {
                try { note.Append(SetPriorityClass(GetCurrentProcess(), HIGH_PRIORITY_CLASS) ? "high priority on" : "high priority refused"); }
                catch (Exception e) { note.Append("high priority unavailable (" + e.GetType().Name + ")"); }
            }
            if (noThrottle.Value)
            {
                try
                {
                    var st = new PowerThrottlingState { Version = 1, ControlMask = 1, StateMask = 0 };   // control execution speed: never throttle
                    note.Append(SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref st, (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(PowerThrottlingState))) ? ", power throttling off" : ", power throttling setting refused");
                }
                catch (Exception e) { note.Append(", power throttling setting unavailable (" + e.GetType().Name + ")"); }
            }
            int workers = -1;
            try { workers = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount; } catch { }
            note.Append(", CPU threads: ").Append(SystemInfo.processorCount).Append(", Unity worker threads: ").Append(workers);
            note.Append(", graphics jobs: ").Append(IsGraphicsJobsOn() ? "on" : "off");
            LoggerInstance.Msg("CPU: " + note);
        }

        static bool IsGraphicsJobsOn()
        {
            try
            {
                string cfg = Path.Combine(Application.dataPath, "boot.config");
                return File.Exists(cfg) && File.ReadAllText(cfg).Contains("gfx-enable-gfx-jobs=1");
            }
            catch { return false; }
        }

        // ---------------- water ----------------
        Type waterType; bool waterLooked;
        readonly HashSet<int> waterDone = new HashSet<int>();

        IEnumerator WaterLoop()
        {
            while (true)
            {
                yield return new WaitForSeconds(8f);
                if (water.Value == "game") continue;
                try { FixWater(); } catch (Exception e) { LoggerInstance.Warning("water: " + e.GetBaseException().Message); }
            }
        }

        static void Set(object o, string field, object value, StringBuilder note)
        {
            var f = AccessTools.Field(o.GetType(), field);
            if (f == null) return;
            object old = f.GetValue(o);
            if (f.FieldType == typeof(bool) && value is bool) { if (!old.Equals(value)) { f.SetValue(o, value); note.Append(field).Append(' ').Append(old).Append("->").Append(value).Append(", "); } }
            else if (f.FieldType == typeof(int) && value is int)
            {
                int v = (int)value, cur = (int)old;
                if (cur > v) { f.SetValue(o, v); note.Append(field).Append(' ').Append(cur).Append("->").Append(v).Append(", "); }
            }
        }

        void FixWater()
        {
            if (!waterLooked) { waterLooked = true; waterType = AccessTools.TypeByName("StylizedWaterShader.StylizedWater"); }
            if (waterType == null) return;
            foreach (var w in UnityEngine.Object.FindObjectsOfType(waterType))
            {
                if (w == null || !waterDone.Add(w.GetInstanceID())) continue;
                var note = new StringBuilder();
                if (water.Value == "off")
                {
                    Set(w, "useReflection", false, note);
                    Set(w, "useRefractionCam", false, note);
                    Set(w, "enableReflectionBlur", false, note);
                }
                else
                {
                    int size = Mathf.ClosestPowerOfTwo(Mathf.Clamp(waterSize.Value, 64, 4096));
                    Set(w, "reflectionTextureSize", size, note);
                    Set(w, "refractTextureSize", size, note);
                    Set(w, "enableReflectionBlur", false, note);
                    Set(w, "reflectionBlurPasses", 0, note);
                }
                if (note.Length > 0) LoggerInstance.Msg("water '" + w.name + "': " + note.ToString().TrimEnd(' ', ','));
            }
        }

        // ---------------- throttling heavy mods ----------------
        static readonly Dictionary<MethodBase, int> every = new Dictionary<MethodBase, int>();
        static readonly Dictionary<MethodBase, int> offsets = new Dictionary<MethodBase, int>();
        static int inputFrame = -1; static bool inputNow;



        // ---------------- light saver ----------------
        // Far lamps become cheap "vertex" lamps and lose their shadows; only the nearest few keep shadows.
        // Nothing is switched off, so a torch that a mod or the game turns on/off still behaves normally.
        class LampState { public LightShadows shadows; public LightRenderMode mode; public bool changed; }
        readonly Dictionary<int, LampState> lamps = new Dictionary<int, LampState>();
        readonly HashSet<int> slowProbes = new HashSet<int>();
        readonly List<ReflectionProbe> probes = new List<ReflectionProbe>();
        float nextLamps, nextProbeScan, nextProbeRender;
        bool lampsLogged;

        void LightTick()
        {
            if (lightSaver == null || !lightSaver.Value) return;
            float t = Time.unscaledTime;
            if (t >= nextLamps)
            {
                nextLamps = t + 1.5f;
                var cam = Camera.main;
                if (cam != null)
                {
                    Vector3 eye = cam.transform.position;
                    var near = new List<KeyValuePair<float, Light>>();
                    int total = 0, far = 0;
                    foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>())
                    {
                        if (l == null || l.type == LightType.Directional) continue;
                        total++;
                        int id = l.GetInstanceID();
                        LampState st;
                        if (!lamps.TryGetValue(id, out st)) lamps[id] = st = new LampState { shadows = l.shadows, mode = l.renderMode };
                        else if (!st.changed) { st.shadows = l.shadows; st.mode = l.renderMode; }
                        float d = Vector3.Distance(eye, l.transform.position) - l.range;
                        if (d > lightCullDistance.Value)
                        {
                            far++;
                            if (l.renderMode != LightRenderMode.ForceVertex) l.renderMode = LightRenderMode.ForceVertex;
                            if (l.shadows != LightShadows.None) l.shadows = LightShadows.None;
                            st.changed = true;
                        }
                        else
                        {
                            if (st.changed && l.renderMode != st.mode) l.renderMode = st.mode;
                            if (st.shadows != LightShadows.None && l.enabled) near.Add(new KeyValuePair<float, Light>(d, l));
                            else if (st.changed) { st.changed = false; }
                        }
                    }
                    near.Sort((a, b) => a.Key.CompareTo(b.Key));
                    for (int i = 0; i < near.Count; i++)
                    {
                        var l = near[i].Value; var st = lamps[l.GetInstanceID()];
                        if (i < maxShadowLights.Value) { if (l.shadows != st.shadows) l.shadows = st.shadows; st.changed = l.renderMode != st.mode; }
                        else { if (l.shadows != LightShadows.None) l.shadows = LightShadows.None; st.changed = true; }
                    }
                    if (lamps.Count > total * 3 + 200) lamps.Clear();
                    if (!lampsLogged && total > 0)
                    {
                        lampsLogged = true;
                        LoggerInstance.Msg("Light saver on: " + total + " lamps, " + near.Count + " with shadows nearby (" + Math.Min(near.Count, maxShadowLights.Value) + " keep them), " + far + " far away made cheap");
                    }
                }
            }
            if (t >= nextProbeScan)
            {
                nextProbeScan = t + 10f;
                probes.RemoveAll(p => p == null);
                foreach (var p in UnityEngine.Object.FindObjectsOfType<ReflectionProbe>())
                {
                    if (p == null || p.mode != UnityEngine.Rendering.ReflectionProbeMode.Realtime) continue;
                    if (p.refreshMode == UnityEngine.Rendering.ReflectionProbeRefreshMode.EveryFrame && slowProbes.Add(p.GetInstanceID()))
                    {
                        p.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.ViaScripting;
                        p.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.IndividualFaces;
                        probes.Add(p);
                        LoggerInstance.Msg("Light saver: reflection probe '" + p.name + "' was redrawn every frame; now every 3 s");
                    }
                }
            }
            if (t >= nextProbeRender && probes.Count > 0)
            {
                nextProbeRender = t + 3f;
                foreach (var p in probes) if (p != null && p.isActiveAndEnabled) { try { p.RenderProbe(); } catch { } }
            }
        }

        // what the frame is spending its drawing time on (added to the lag report)
        string SceneReport()
        {
            var sb = new StringBuilder();
            try
            {
                sb.Append("\r\n=== WHAT'S BEING DRAWN (where the non-script time goes)\r\n");
                var cams = UnityEngine.Object.FindObjectsOfType<Camera>().Where(c => c != null && c.isActiveAndEnabled).ToList();
                sb.AppendFormat("Cameras drawing every frame: {0} (each extra one re-draws the scene)\r\n", cams.Count);
                foreach (var c in cams)
                    sb.AppendFormat("   {0}  [{1}]  {2}  draws {3:0} m{4}\r\n", c.name, TPath(c.transform), c.targetTexture != null ? ("into a " + c.targetTexture.width + "x" + c.targetTexture.height + " picture") : "to the screen/headset", c.farClipPlane, c.stereoEnabled ? ", VR" : "");
                var ls = UnityEngine.Object.FindObjectsOfType<Light>().Where(l => l != null && l.isActiveAndEnabled).ToList();
                sb.AppendFormat("Lamps on: {0}   casting shadows: {1}   (point-lamp shadows cost 6 extra draws each)\r\n", ls.Count, ls.Count(l => l.shadows != LightShadows.None));
                foreach (var l in ls.Where(l => l.shadows != LightShadows.None).Take(10)) sb.AppendFormat("   shadow lamp: {0} ({1}) [{2}]\r\n", l.name, l.type, TPath(l.transform));
                var ps = UnityEngine.Object.FindObjectsOfType<ReflectionProbe>().Where(p => p != null && p.isActiveAndEnabled).ToList();
                sb.AppendFormat("Reflection probes: {0}, live ones: {1}\r\n", ps.Count, ps.Count(p => p.mode == UnityEngine.Rendering.ReflectionProbeMode.Realtime));
                var rs = UnityEngine.Object.FindObjectsOfType<Renderer>();
                int vis = rs.Count(r => r != null && r.isVisible);
                sb.AppendFormat("Things that can be drawn: {0}, on screen right now: {1}, animated meshes: {2}, particle effects: {3}\r\n", rs.Length, vis, rs.Count(r => r is SkinnedMeshRenderer && r.isVisible), rs.Count(r => r is ParticleSystemRenderer && r.isVisible));
                sb.AppendFormat("Quality: shadow distance {0:0} m, shadow cascades {1}, pixel lamps {2}, LOD bias {3:0.00}, anti-aliasing {4}x, physics auto-sync {5}\r\n",
                    QualitySettings.shadowDistance, QualitySettings.shadowCascades, QualitySettings.pixelLightCount, QualitySettings.lodBias, QualitySettings.antiAliasing, Physics.autoSyncTransforms ? "on (slow)" : "off");
            }
            catch (Exception e) { sb.Append("(scene report failed: " + e.Message + ")\r\n"); }
            return sb.ToString();
        }

        static string TPath(Transform t)
        {
            var parts = new List<string>();
            for (int i = 0; t != null && i < 4; i++, t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts.ToArray());
        }

        // ---------------- targeted fixes for specific mods ----------------
        public override void OnLateInitializeMelon() { ApplyThrottle(); ApplyModFixes(); }

        void ApplyModFixes()
        {
            if (fixPhantomVac.Value)
            {
                try
                {
                    var m = AccessTools.Method("PhantomVac.Mod:FindByName", new[] { typeof(string) });
                    entityType = AccessTools.TypeByName("Alta.Networking.NetworkEntity");
                    if (m != null && entityType != null && m.ReturnType == typeof(List<Transform>))
                    {
                        HarmonyInstance.Patch(m, new HarmonyMethod(typeof(Main).GetMethod("PhantomFind")));
                        LoggerInstance.Msg("PhantomVac fix on: one shared search every 2 s instead of 4 searches a second");
                    }
                }
                catch (Exception e) { LoggerInstance.Warning("PhantomVac fix: " + e.Message); }
            }
            if (fixRepairShop.Value)
            {
                Stretch("RepairShopMod.RepairCloneAppearance", "Update", "nextScanAt", 0.5f, 3f, "RepairShop worker look-up");
                Stretch("RepairShopMod.WorkerView", "Update", "next", 0.5f, 3f, "RepairShop worker search");
            }
            if (fixPets.Value)
            {
                Stretch("PetVendorDiagnostics.PetCloneAppearance", "Update", "nextScanAt", 0.5f, 3f, "Pet search");
                Stretch("PetVendorDiagnostics.PetTabletController", "Update", "nextResolveAt", 0.25f, 1f, "Pet tablet search");
                Stretch("PetVendorDiagnostics.PetCloneAnimation", "LateUpdate", "nextBindAt", 0.5f, 2f, "Pet animation bind search");
                Stretch("PetVendorDiagnostics.PetCloneAnimation", "LateUpdate", "nextGearResolve", 0.5f, 2f, "Pet gear search");
            }
            if (fixOthers.Value)
            {
                Stretch("CustomIngots.Config.Integration.IngotClientAppearance", "Update", "nextScanTime", 1f, 3f, "Custom Ingots look-up");
                Stretch("PhantomVac.Mod", "UpdateShrink", "nextPhantomScan", 0.5f, 2f, "PhantomVac shrink search");
            }
            if (fixWayfarer.Value)
            {
                try
                {
                    gearNext = AccessTools.Field(AccessTools.TypeByName("Wayfarer.Gear"), "nextScan");
                    swimNext = AccessTools.Field(AccessTools.TypeByName("Wayfarer.Swimming"), "nextScan");
                    if (gearNext != null && gearNext.FieldType == typeof(float) && gearNext.IsStatic) LoggerInstance.Msg("Wayfarer gear fix on: carried-gear search every 2 s instead of every 0.5 s"); else gearNext = null;
                    if (swimNext != null && swimNext.FieldType == typeof(float) && swimNext.IsStatic) LoggerInstance.Msg("Wayfarer swimming fix on: water search every 20 s or after moving 40 m, instead of every 4 s"); else swimNext = null;
                }
                catch (Exception e) { LoggerInstance.Warning("Wayfarer fix: " + e.Message); }
            }
        }


        // Generic: a mod method that sets "next = now + 0.5" before a big search.
        // If the method changed that timer this call, push it out to now + seconds.
        static readonly Dictionary<System.Reflection.MethodBase, List<KeyValuePair<System.Reflection.FieldInfo, float>>> stretches =
            new Dictionary<System.Reflection.MethodBase, List<KeyValuePair<System.Reflection.FieldInfo, float>>>();

        void Stretch(string typeName, string method, string field, float baseSec, float seconds, string label)
        {
            try
            {
                var t = AccessTools.TypeByName(typeName);
                if (t == null) return;                                   // mod not installed
                var m = AccessTools.Method(t, method);
                var f = AccessTools.Field(t, field);
                if (m == null || f == null || f.FieldType != typeof(float) || (!f.IsStatic && m.IsStatic))
                { LoggerInstance.Warning(label + " fix skipped: the mod changed"); return; }
                List<KeyValuePair<System.Reflection.FieldInfo, float>> list;
                bool fresh = !stretches.TryGetValue(m, out list);
                if (fresh) stretches[m] = list = new List<KeyValuePair<System.Reflection.FieldInfo, float>>();
                list.RemoveAll(x => x.Key == f);
                list.Add(new KeyValuePair<System.Reflection.FieldInfo, float>(f, seconds - baseSec));
                if (fresh || !patchedStretch.Contains(m))
                {
                    HarmonyInstance.Patch(m, new HarmonyMethod(typeof(Main).GetMethod("StretchPre")), new HarmonyMethod(typeof(Main).GetMethod("StretchPost")));
                    patchedStretch.Add(m);
                }
                LoggerInstance.Msg(label + " fix on: every " + seconds + " s instead of every " + baseSec + " s");
            }
            catch (Exception e) { LoggerInstance.Warning(label + " fix: " + e.Message); }
        }
        static readonly HashSet<System.Reflection.MethodBase> patchedStretch = new HashSet<System.Reflection.MethodBase>();

        public static void StretchPre(object __instance, System.Reflection.MethodBase __originalMethod, out float[] __state)
        {
            __state = null;
            try
            {
                List<KeyValuePair<System.Reflection.FieldInfo, float>> l;
                if (!stretches.TryGetValue(__originalMethod, out l)) return;
                __state = new float[l.Count];
                for (int i = 0; i < l.Count; i++) __state[i] = (float)l[i].Key.GetValue(l[i].Key.IsStatic ? null : __instance);
            }
            catch { __state = null; }
        }

        public static void StretchPost(object __instance, System.Reflection.MethodBase __originalMethod, float[] __state)
        {
            try
            {
                List<KeyValuePair<System.Reflection.FieldInfo, float>> l;
                if (__state == null || !stretches.TryGetValue(__originalMethod, out l) || l.Count != __state.Length) return;
                for (int i = 0; i < l.Count; i++)
                {
                    var f = l[i].Key; object target = f.IsStatic ? null : __instance;
                    float now = (float)f.GetValue(target);
                    // the mod just reset its timer = it just did its big search: push the next one out
                    if (now != __state[i]) f.SetValue(target, now + l[i].Value);
                }
            }
            catch { }
        }

        // PhantomVac: FindByName(name) searched every NetworkEntity by name, twice every half second.
        // Now all names share one search, at most every 2 seconds; in between the last result is reused.
        static Type entityType;
        static readonly Dictionary<string, List<Transform>> pvCache = new Dictionary<string, List<Transform>>();
        static readonly HashSet<string> pvNames = new HashSet<string>();
        static float pvNext;

        public static bool PhantomFind(string __0, ref List<Transform> __result)
        {
            try
            {
                string want = __0 ?? "";
                bool fresh = pvNames.Add(want) || Time.time >= pvNext;
                if (fresh)
                {
                    pvNext = Time.time + 2f;
                    foreach (var n in pvNames) { List<Transform> l; if (!pvCache.TryGetValue(n, out l)) pvCache[n] = l = new List<Transform>(); else l.Clear(); }
                    foreach (var o in UnityEngine.Object.FindObjectsOfType(entityType))
                    {
                        var comp = o as Component;
                        if (comp == null) continue;
                        string nm = comp.gameObject.name;
                        foreach (var n in pvNames) if (nm.Contains(n)) pvCache[n].Add(comp.transform);
                    }
                }
                var list = pvCache[want];
                list.RemoveAll(t => t == null);
                __result = new List<Transform>(list);
                return false;
            }
            catch { return true; }      // anything odd: let PhantomVac do its own search
        }

        // Wayfarer: stretch its own timers right after it sets them
        System.Reflection.FieldInfo gearNext, swimNext;
        float gearSet, swimSet;
        Vector3 swimPos; bool swimPosSet;

        void WayfarerTick()
        {
            if (gearNext != null)
            {
                float v = (float)gearNext.GetValue(null);
                if (v > gearSet + 0.01f && v - Time.time < 1f) { gearSet = Time.time + 2f; gearNext.SetValue(null, gearSet); }
            }
            if (swimNext != null)
            {
                var cam = Camera.main;
                Vector3 here = cam != null ? cam.transform.position : Vector3.zero;
                float v = (float)swimNext.GetValue(null);
                if (v > swimSet + 0.01f && v - Time.time < 5f)
                {
                    swimSet = Time.time + 20f; swimNext.SetValue(null, swimSet);   // it just searched: wait 20 s
                    swimPos = here; swimPosSet = true;
                }
                else if (swimPosSet && cam != null && (here - swimPos).sqrMagnitude > 40f * 40f && v > Time.time)
                {
                    swimSet = Time.time; swimNext.SetValue(null, 0f);           // moved far: let it look for water now
                    swimPosSet = false;
                }
            }
        }


        void ApplyThrottle()
        {
            every.Clear(); offsets.Clear();
            var want = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (throttle.Value ?? "").Split(','))
            {
                var kv = part.Split('=');
                int n;
                if (kv.Length == 2 && int.TryParse(kv[1].Trim(), out n) && n > 1) want[kv[0].Trim().Replace(".dll", "")] = Mathf.Min(n, 60);
            }
            if (want.Count == 0) return;
            var pre = new HarmonyMethod(typeof(Main).GetMethod("ThrottlePre"));
            int slot = 0;
            var done = new List<string>();
            foreach (var melon in MelonMod.RegisteredMelons)
            {
                string file = "";
                try { file = Path.GetFileNameWithoutExtension(melon.GetType().Assembly.Location); } catch { }
                int n;
                if (!want.TryGetValue(file, out n)) continue;
                foreach (var name in new[] { "OnUpdate", "OnLateUpdate" })
                {
                    var m = melon.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (m == null) continue;
                    try { HarmonyInstance.Patch(m, pre); every[m] = n; offsets[m] = slot++; }
                    catch (Exception e) { LoggerInstance.Warning("couldn't throttle " + file + "." + name + ": " + e.Message); }
                }
                done.Add(file + " every " + n + " frames");
            }
            if (done.Count > 0) LoggerInstance.Msg("Throttled: " + string.Join(", ", done.ToArray()));
        }

        // runs before a throttled mod's OnUpdate: false = skip it this frame
        public static bool ThrottlePre(MethodBase __originalMethod)
        {
            int n;
            if (!every.TryGetValue(__originalMethod, out n) || n <= 1) return true;
            if (inputFrame != Time.frameCount)
            {
                inputFrame = Time.frameCount;
                var kb = Keyboard.current; var ms = Mouse.current;
                inputNow = (kb != null && kb.anyKey.wasPressedThisFrame) || (ms != null && (ms.leftButton.wasPressedThisFrame || ms.rightButton.wasPressedThisFrame));
            }
            if (inputNow) return true;                       // never miss a key press
            return (Time.frameCount + offsets[__originalMethod]) % n == 0;
        }

        // ---------------- lag finder ----------------
        class Stat { public long ticks, calls, max; }
        static readonly Dictionary<MethodBase, Stat> stats = new Dictionary<MethodBase, Stat>();
        static bool measuring;
        bool profiling;

        public static void Pre(out long __state) { __state = Stopwatch.GetTimestamp(); }
        public static void Post(long __state, MethodBase __originalMethod)
        {
            if (!measuring || __state == 0) return;
            long d = Stopwatch.GetTimestamp() - __state;
            Stat s;
            if (!stats.TryGetValue(__originalMethod, out s)) stats[__originalMethod] = s = new Stat();
            s.ticks += d; s.calls++; if (d > s.max) s.max = d;
        }

        public override void OnUpdate()
        {
            try { WayfarerTick(); } catch { }
            try { LightTick(); } catch (Exception e) { if (!lightErr) { lightErr = true; LoggerInstance.Warning("Light saver: " + e.Message); } }
            var kb = Keyboard.current;
            if (kb == null || profiling) return;
            Key k;
            try { k = (Key)Enum.Parse(typeof(Key), profileKey.Value, true); } catch { return; }
            if (k != Key.None && kb[k].wasPressedThisFrame) MelonCoroutines.Start(Profile());
        }

        bool lightErr;

        // messages appear the game's way: floating text in front of you (and in the log)
        void Show(string text, float seconds) { GriffinShared.GameMessage.Say(text, seconds); LoggerInstance.Msg(text.Replace("\n", " | ")); }

        static IEnumerable<MethodInfo> FrameMethods(Type t)
        {
            var names = new[] { "Update", "LateUpdate", "FixedUpdate", "OnGUI" };
            foreach (var n in names)
                for (var tt = t; tt != null && tt != typeof(MonoBehaviour); tt = tt.BaseType)
                {
                    var m = tt.GetMethod(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (m != null) { yield return m; break; }
                }
        }

        IEnumerator Profile()
        {
            profiling = true;
            Show("Lag finder: getting ready (the game may pause for a few seconds)...", 30);
            yield return null;

            // what is actually running right now
            var targets = new List<MethodInfo>();
            var seenTypes = new HashSet<Type>();
            foreach (var mb in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
            {
                if (mb == null || !mb.isActiveAndEnabled) continue;
                var t = mb.GetType();
                if (!seenTypes.Add(t) || t.Assembly == typeof(Main).Assembly) continue;
                foreach (var m in FrameMethods(t)) if (!m.IsAbstract && !m.ContainsGenericParameters && !targets.Contains(m)) targets.Add(m);
            }
            foreach (var melon in MelonMod.RegisteredMelons)
            {
                var t = melon.GetType();
                if (t == typeof(Main)) continue;
                foreach (var n in new[] { "OnUpdate", "OnLateUpdate", "OnFixedUpdate", "OnGUI" })
                {
                    var m = t.GetMethod(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (m != null && !targets.Contains(m)) targets.Add(m);
                }
            }

            var pre = new HarmonyMethod(typeof(Main).GetMethod("Pre")) { priority = HarmonyLib.Priority.Last };
            var post = new HarmonyMethod(typeof(Main).GetMethod("Post"));
            int patched = 0, failed = 0;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < targets.Count; i++)
            {
                try { HarmonyInstance.Patch(targets[i], pre, post); patched++; } catch { failed++; }
                if (sw.ElapsedMilliseconds > 40) { yield return null; sw.Reset(); sw.Start(); }   // spread the work over frames
            }

            stats.Clear();
            int seconds = Mathf.Clamp(profileSeconds.Value, 5, 120);
            Show("Lag finder: measuring " + patched + " scripts for " + seconds + " seconds.\nPlay normally - go where it lags.", seconds + 2);
            int gc0 = GC.CollectionCount(0);
            var frameTimes = new List<float>();
            measuring = true;
            float end = Time.unscaledTime + seconds;
            while (Time.unscaledTime < end) { frameTimes.Add(Time.unscaledDeltaTime * 1000f); yield return null; }
            measuring = false;
            int gcs = GC.CollectionCount(0) - gc0;

            try { HarmonyInstance.UnpatchSelf(); } catch (Exception e) { LoggerInstance.Warning("unpatch: " + e.Message); }
            ApplyThrottle();
            ApplyModFixes();
            Report(patched, failed, frameTimes, gcs, seconds);
            profiling = false;
        }

        static string Owner(MethodBase m)
        {
            var asm = m.DeclaringType.Assembly;
            string n = asm.GetName().Name;
            if (n == "Root.Township" || n.StartsWith("Township.") || n.StartsWith("Alta.") || n.StartsWith("Assembly-CSharp")) return "the game";
            if (n.StartsWith("Unity") || n.StartsWith("Oculus") || n.StartsWith("SteamVR") || n.StartsWith("Meta.")) return "Unity/VR (" + n + ")";
            string file = "";
            try { file = Path.GetFileName(asm.Location); } catch { }
            return "mod " + (file.Length > 0 ? file : n);
        }

        void Report(int patched, int failed, List<float> frames, int gcs, int seconds)
        {
            double tickMs = 1000.0 / Stopwatch.Frequency;
            int n = Mathf.Max(1, frames.Count);
            float avg = frames.Count > 0 ? frames.Average() : 0;
            var sorted = new List<float>(frames); sorted.Sort();
            float median = sorted.Count > 0 ? sorted[sorted.Count / 2] : 0;
            float p99 = sorted.Count > 0 ? sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * 0.99f))] : 0;
            int spikes = frames.Count(f => f > median * 2f && f > 20f);

            var rows = stats.Select(kv => new { m = kv.Key, ms = kv.Value.ticks * tickMs / n, calls = kv.Value.calls / (double)n, worst = kv.Value.max * tickMs }).OrderByDescending(r => r.ms).ToList();
            double scriptMs = rows.Sum(r => r.ms);
            var byOwner = rows.GroupBy(r => Owner(r.m)).Select(g => new { owner = g.Key, ms = g.Sum(r => r.ms), worst = g.Max(r => r.worst) }).OrderByDescending(g => g.ms).ToList();

            var sb = new StringBuilder();
            sb.Append("Township Lag Fix - lag finder report, ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm")).Append("\r\n\r\n");
            sb.AppendFormat("Measured {0} s, {1} frames: average frame {2:0.0} ms ({3:0} fps), median {4:0.0} ms, worst 1% {5:0.0} ms\r\n", seconds, frames.Count, avg, avg > 0 ? 1000f / avg : 0, median, p99);
            sb.AppendFormat("Hitches (frames over twice the median and 20 ms): {0}   Garbage collections: {1} (each one is a small freeze)\r\n", spikes, gcs);
            sb.AppendFormat("Scripts measured: {0} ({1} couldn't be measured). Their total: {2:0.00} ms per frame = {3:0}% of the frame.\r\n", patched, failed, scriptMs, avg > 0 ? scriptMs / avg * 100 : 0);
            sb.Append("The rest of the frame is drawing, physics, animation and waiting for VR - not scripts.\r\n");
            sb.AppendFormat("CPU threads: {0}, graphics jobs: {1}\r\n\r\n", SystemInfo.processorCount, IsGraphicsJobsOn() ? "on" : "off");
            sb.Append("=== WHO COSTS THE MOST (per frame, all their scripts together)\r\n");
            foreach (var g in byOwner.Take(25)) sb.AppendFormat("{0,8:0.000} ms   worst single call {1,7:0.0} ms   {2}\r\n", g.ms, g.worst, g.owner);
            sb.Append("\r\n=== SLOWEST SCRIPTS\r\n   ms/frame  calls/frame  worst ms   script\r\n");
            foreach (var r in rows.Take(60))
                sb.AppendFormat("{0,10:0.000} {1,10:0.0} {2,10:0.0}   {3}.{4}   [{5}]\r\n", r.ms, r.calls, r.worst, r.m.DeclaringType.FullName, r.m.Name, Owner(r.m));
            sb.Append("\r\n=== BIGGEST SINGLE SPIKES (a script that sometimes freezes the game)\r\n");
            foreach (var r in rows.OrderByDescending(r => r.worst).Take(20))
                sb.AppendFormat("{0,8:0.0} ms   {1}.{2}   [{3}]\r\n", r.worst, r.m.DeclaringType.FullName, r.m.Name, Owner(r.m));
            sb.Append(SceneReport());
            string path = System.IO.Path.Combine(folder, "lag_report.txt");
            File.WriteAllText(path, sb.ToString());

            var top = rows.Take(3).Select(r => r.m.DeclaringType.Name + "." + r.m.Name + " " + r.ms.ToString("0.00") + " ms").ToArray();
            Show("Lag finder done - " + (avg > 0 ? (1000f / avg).ToString("0") : "?") + " fps, scripts use " + scriptMs.ToString("0.0") + " ms of " + avg.ToString("0.0") + " ms per frame.\n" +
                 "Slowest: " + string.Join(", ", top) + "\nFull report: UserData\\LagFix\\lag_report.txt", 25);
        }
    }
}
