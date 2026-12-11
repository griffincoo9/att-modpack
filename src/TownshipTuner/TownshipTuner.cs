// Township Tuner - client-side performance mod for A Township Tale (PC VR, MelonLoader, Mono build)
//
//   - Quality presets: Off / Balanced / Performance / Potato  (F9 cycles them)
//   - Auto Resolution: lowers the VR render resolution when frames drop, raises it again when smooth  (F11)
//   - FPS overlay on your desktop monitor (F10) and FPS stats in MelonLoader\Latest.log
//   - Everything is client-only. On a server (batch mode) the mod does nothing, so other players don't need it.
//
// Settings live in UserData\MelonPreferences.cfg under [TownshipTuner].
// "Off" puts every setting back to what the game had when the mod first touched it.

using System;
using System.Reflection;
using MelonLoader;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

[assembly: MelonInfo(typeof(TownshipTuner.Main), "Township Tuner", "0.1.4", "Griffin")]
[assembly: MelonGame("Alta", "A Township Tale")]

namespace TownshipTuner
{
    class Look
    {
        public string Name;
        public bool Touch = true;          // false = "Off", leave the game alone
        public bool Shadows = true;
        public float ShadowDistance;
        public int ShadowCascades;
        public ShadowResolution ShadowRes;
        public float LodBias;
        public int PixelLights;
        public int TextureLimit;           // 0 = full res textures, 1 = half, 2 = quarter
        public AnisotropicFiltering Aniso;
        public bool SoftParticles;
        public bool RealtimeReflections;
        public float RenderScale;          // VR eye texture scale, 1 = headset default
    }

    public class Main : MelonMod
    {
        // ---------------- presets ----------------
        static readonly Look[] Looks =
        {
            new Look { Name = "Off", Touch = false },
            new Look { Name = "Balanced",    ShadowDistance = 45f, ShadowCascades = 2, ShadowRes = ShadowResolution.Medium, LodBias = 0.85f, PixelLights = 2, TextureLimit = 0, Aniso = AnisotropicFiltering.Enable,  SoftParticles = false, RealtimeReflections = false, RenderScale = 1.0f },
            new Look { Name = "Performance", ShadowDistance = 25f, ShadowCascades = 1, ShadowRes = ShadowResolution.Low,    LodBias = 0.6f,  PixelLights = 1, TextureLimit = 0, Aniso = AnisotropicFiltering.Enable,  SoftParticles = false, RealtimeReflections = false, RenderScale = 0.9f },
            new Look { Name = "Potato",      Shadows = false, ShadowDistance = 0f, ShadowCascades = 1, ShadowRes = ShadowResolution.Low, LodBias = 0.4f, PixelLights = 0, TextureLimit = 1, Aniso = AnisotropicFiltering.Disable, SoftParticles = false, RealtimeReflections = false, RenderScale = 0.8f },
        };

        // ---------------- preferences ----------------
        static MelonPreferences_Category Prefs;
        static MelonPreferences_Entry<string> PresetPref, LastPreset;
        static MelonPreferences_Entry<bool> AutoRes, Overlay, LogStats, Hotkeys, ResControl;
        static MelonPreferences_Entry<float> MinScale, TargetFps, FarClip;
        static MelonPreferences_Entry<float> OvShadowDist, OvLodBias, OvRenderScale;
        static MelonPreferences_Entry<int> OvTextureLimit;

        // ---------------- state ----------------
        bool active;                 // false on servers
        bool vr;
        Snapshot original;           // game's own values, for "Off"
        Look current;
        float nextCheck, nextLog;
        bool hotkeysBroken;

        // fps tracking
        float smoothDt = 1f / 90f, worstDt, statTime; int statFrames;
        // auto resolution
        float viewport = 1f, windowStart, cleanSince, raiseWait = 8f, lastRaise = -100f, lastChange = -100f;
        int windowFrames, windowSlow;

        // ---- used by Mod Menu ----
        public bool IsEnabled { get { return PresetPref != null && !string.Equals(PresetPref.Value, "Off", StringComparison.OrdinalIgnoreCase); } }
        public void SetEnabled(bool on)
        {
            if (!active || on == IsEnabled) return;
            if (!on) { LastPreset.Value = PresetPref.Value; PresetPref.Value = "Off"; }
            else PresetPref.Value = string.IsNullOrEmpty(LastPreset.Value) || LastPreset.Value == "Off" ? "Balanced" : LastPreset.Value;
            MelonPreferences.Save();
            Apply(true);
        }

        public override void OnInitializeMelon()
        {
            Prefs = MelonPreferences.CreateCategory("TownshipTuner", "Township Tuner");
            PresetPref     = Prefs.CreateEntry("Preset", "Balanced", description: "Off, Balanced, Performance or Potato");
            LastPreset     = Prefs.CreateEntry("LastPreset", "Balanced", description: "Preset to go back to when Mod Menu turns the tuner on");
            ResControl     = Prefs.CreateEntry("ResolutionControl", false, description: "true = let the mod change VR render resolution (presets + AutoResolution). Off by default: on some headsets it squeezes the picture into part of the screen");
            AutoRes        = Prefs.CreateEntry("AutoResolution", true, description: "VR only: drop render resolution when frames are missed, raise it when smooth");
            MinScale       = Prefs.CreateEntry("AutoResolutionMin", 0.7f, description: "Lowest render resolution Auto Resolution may use (0.5 - 1)");
            TargetFps      = Prefs.CreateEntry("TargetFps", 0f, description: "0 = use the headset's refresh rate");
            FarClip        = Prefs.CreateEntry("FarClip", 0f, description: "Max view distance in metres for VR cameras. 0 = unchanged. Try 300 - 600. Needs a restart to undo.");
            OvShadowDist   = Prefs.CreateEntry("OverrideShadowDistance", -1f, description: "-1 = use the preset");
            OvLodBias      = Prefs.CreateEntry("OverrideLodBias", -1f, description: "-1 = use the preset. Lower = simpler models sooner");
            OvRenderScale  = Prefs.CreateEntry("OverrideRenderScale", -1f, description: "-1 = use the preset. 1 = headset default");
            OvTextureLimit = Prefs.CreateEntry("OverrideTextureQuality", -1, description: "-1 = use the preset. 0 full, 1 half, 2 quarter");
            Overlay        = Prefs.CreateEntry("ShowOverlay", false, description: "FPS readout on the desktop window (not in the headset)");
            LogStats       = Prefs.CreateEntry("LogStats", true, description: "Write FPS stats to the log every 30 s");
            Hotkeys        = Prefs.CreateEntry("Hotkeys", true, description: "F9 preset, F10 overlay, F11 auto resolution");

            active = !Application.isBatchMode;
            if (!active) { LoggerInstance.Msg("Township Tuner: server detected, doing nothing (client-only mod)."); return; }
            LoggerInstance.Msg("Township Tuner 0.1.4 loaded. Preset: " + PresetPref.Value + "  (F9 preset, F10 overlay, F11 auto resolution)");
        }

        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            if (!active) return;
            vr = SafeXrEnabled();
            Apply(true);
            ApplyFarClip();
        }

        public override void OnUpdate()
        {
            if (!active) return;
            float dt = Time.unscaledDeltaTime;
            float now = Time.realtimeSinceStartup;

            HandleKeys();

            // stats
            smoothDt = Mathf.Lerp(smoothDt, dt, 0.05f);
            statFrames++; statTime += dt; if (dt > worstDt) worstDt = dt;
            if (now >= nextLog)
            {
                if (LogStats.Value && statFrames > 0 && nextLog > 0f)
                    LoggerInstance.Msg(string.Format("Township Tuner: avg {0:0} fps, worst frame {1:0.0} ms, preset {2}, render {3:0%}",
                        statFrames / Mathf.Max(statTime, 0.001f), worstDt * 1000f, current != null ? current.Name : "?", viewport * CurrentScale()));
                statFrames = 0; statTime = 0f; worstDt = 0f; nextLog = now + 30f;
            }

            if (vr && ResControl.Value && AutoRes.Value && current != null && current.Touch) AutoResolution(dt, now);

            // the game's own settings menu can overwrite ours; put them back every few seconds
            if (now >= nextCheck) { nextCheck = now + 3f; Apply(false); ApplyFarClip(); }
        }

        public override void OnGUI()
        {
            if (!active || !Overlay.Value) return;
            string txt = string.Format("{0:0} fps  {1:0.0} ms\nPreset: {2}\nRender: {3:0%}{4}",
                1f / Mathf.Max(smoothDt, 0.0001f), smoothDt * 1000f,
                current != null ? current.Name : "?", viewport * CurrentScale(),
                vr && ResControl.Value && AutoRes.Value && current != null && current.Touch ? " (auto)" : "");
            GUI.color = Color.black; GUI.Label(new Rect(11, 11, 300, 70), txt);
            GUI.color = Color.yellow; GUI.Label(new Rect(10, 10, 300, 70), txt);
        }

        // ---------------- hotkeys ----------------
        void HandleKeys()
        {
            if (!Hotkeys.Value || hotkeysBroken) return;
            try
            {
                if (Keys.Down("F9"))
                {
                    int i = Array.IndexOf(Looks, FindLook(PresetPref.Value));
                    PresetPref.Value = Looks[(i + 1) % Looks.Length].Name;
                    MelonPreferences.Save();
                    Apply(true);
                    LoggerInstance.Msg("Township Tuner: preset -> " + PresetPref.Value);
                }
                if (Keys.Down("F10")) { Overlay.Value = !Overlay.Value; MelonPreferences.Save(); }
                if (Keys.Down("F11"))
                {
                    AutoRes.Value = !AutoRes.Value; MelonPreferences.Save();
                    if (!AutoRes.Value) SetViewport(1f);
                    LoggerInstance.Msg("Township Tuner: auto resolution " + (AutoRes.Value ? "on" : "off"));
                }
            }
            catch (Exception e)
            {
                hotkeysBroken = true;
                LoggerInstance.Warning("Township Tuner: hotkeys unavailable (" + e.GetBaseException().Message + "). Change settings in MelonPreferences.cfg instead.");
            }
        }

        // ---------------- applying presets ----------------
        static Look FindLook(string name)
        {
            foreach (var l in Looks) if (string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)) return l;
            return Looks[1];
        }

        float CurrentScale()
        {
            if (current == null || !current.Touch || !ResControl.Value) return 1f;
            return OvRenderScale.Value > 0f ? OvRenderScale.Value : current.RenderScale;
        }

        void Apply(bool force)
        {
            var look = FindLook(PresetPref.Value);
            if (original == null) original = Snapshot.Take();

            if (!look.Touch)
            {
                if (force || current == null || current.Touch)
                {
                    original.Restore();
                    SetViewport(1f);
                }
                current = look;
                return;
            }
            current = look;

            float shadowDist = OvShadowDist.Value >= 0f ? OvShadowDist.Value : look.ShadowDistance;
            float lodBias = OvLodBias.Value > 0f ? OvLodBias.Value : look.LodBias;
            int texLimit = OvTextureLimit.Value >= 0 ? Mathf.Clamp(OvTextureLimit.Value, 0, 3) : look.TextureLimit;
            float scale = Mathf.Clamp(CurrentScale(), 0.5f, 1.5f);

            if (!force && Mathf.Abs(QualitySettings.shadowDistance - shadowDist) < 0.01f && Mathf.Abs(QualitySettings.lodBias - lodBias) < 0.001f)
                return;   // nothing has drifted

            Try(() => QualitySettings.shadows = look.Shadows ? original.Shadows : ShadowQuality.Disable);
            Try(() => QualitySettings.shadowDistance = shadowDist);
            Try(() => QualitySettings.shadowCascades = look.ShadowCascades);
            Try(() => QualitySettings.shadowResolution = look.ShadowRes);
            Try(() => QualitySettings.lodBias = lodBias);
            Try(() => QualitySettings.pixelLightCount = look.PixelLights);
            Try(() => QualitySettings.anisotropicFiltering = look.Aniso);
            Try(() => QualitySettings.softParticles = look.SoftParticles);
            Try(() => QualitySettings.realtimeReflectionProbes = look.RealtimeReflections);
#pragma warning disable 618
            Try(() => { if (QualitySettings.masterTextureLimit != texLimit) QualitySettings.masterTextureLimit = texLimit; });
#pragma warning restore 618

            // If the game uses URP, shadows and render scale live in the pipeline asset instead.
            object rp = GraphicsSettings.renderPipelineAsset;
            if (rp != null)
            {
                SetProp(rp, "shadowDistance", look.Shadows ? shadowDist : 0f);
                if (!vr) SetProp(rp, "renderScale", scale);
            }

            if (vr && ResControl.Value) SetEyeScale(scale * viewport);

            if (force) LoggerInstance.Msg(string.Format("Township Tuner: applied {0} (shadows {1}, lod bias {2}, textures 1/{3}, render {4:0%}){5}",
                look.Name, look.Shadows ? shadowDist + " m" : "off", lodBias, 1 << texLimit, scale, rp != null ? " [URP]" : ""));
        }

        void ApplyFarClip()
        {
            if (FarClip.Value <= 0f || current == null || !current.Touch) return;
            foreach (Camera cam in Camera.allCameras)
            {
                if (cam == null) continue;
                bool isPlayerCam = cam == Camera.main || cam.stereoTargetEye != StereoTargetEyeMask.None;
                if (isPlayerCam && cam.farClipPlane > FarClip.Value) cam.farClipPlane = FarClip.Value;
            }
        }

        // ---------------- auto resolution ----------------
        // VR frame times snap to the headset's refresh (or half of it under reprojection), so instead of
        // averaging we count missed frames: lots missed -> step down, a long clean stretch -> step up.
        void AutoResolution(float dt, float now)
        {
            float target = TargetFps.Value > 0f ? TargetFps.Value : HeadsetHz();
            float budget = 1f / target;

            windowFrames++;
            if (dt > budget * 1.3f) { windowSlow++; cleanSince = now; }
            if (now - windowStart < 1f) return;

            float slowShare = windowSlow / (float)Mathf.Max(windowFrames, 1);
            windowStart = now; windowFrames = 0; windowSlow = 0;

            // each change rebuilds the eye textures (a tiny hitch), so change at most once every 5 seconds
            if (now - lastChange < 5f) return;

            if (slowShare > 0.1f && viewport > Mathf.Clamp(MinScale.Value, 0.5f, 1f) + 0.001f)
            {
                if (now - lastRaise < 6f) raiseWait = Mathf.Min(raiseWait * 2f, 60f); // last raise was too much: wait longer next time
                SetViewport(viewport - 0.1f);
                cleanSince = now; lastChange = now;
            }
            else if (viewport < 1f && now - cleanSince > raiseWait)
            {
                SetViewport(viewport + 0.05f);
                lastRaise = now; cleanSince = now; lastChange = now;
            }
            else if (now - lastRaise > 60f) raiseWait = 8f;
        }

        void SetViewport(float v)
        {
            v = Mathf.Clamp(v, Mathf.Clamp(MinScale.Value, 0.5f, 1f), 1f);
            if (Mathf.Abs(v - viewport) < 0.001f) return;
            viewport = v;
            if (vr && ResControl.Value) SetEyeScale(Mathf.Clamp(CurrentScale(), 0.5f, 1.5f) * v);
        }

        // Changes the real resolution of the VR eye images. (0.1.0 used renderViewportScale, which some
        // headset runtimes draw as a small picture in the corner of the screen instead of full screen.)
        static void SetEyeScale(float s)
        {
            s = Mathf.Clamp(s, 0.4f, 1.5f);
            Try(() =>
            {
                if (XRSettings.renderViewportScale < 0.999f) XRSettings.renderViewportScale = 1f;
                if (Mathf.Abs(XRSettings.eyeTextureResolutionScale - s) > 0.01f) XRSettings.eyeTextureResolutionScale = s;
            });
        }

        static float HeadsetHz()
        {
            try
            {
                var t = Type.GetType("UnityEngine.XR.XRDevice, UnityEngine.XRModule");
                var p = t != null ? t.GetProperty("refreshRate", BindingFlags.Public | BindingFlags.Static) : null;
                if (p != null)
                {
                    float hz = Convert.ToSingle(p.GetValue(null, null));
                    if (hz >= 30f && hz <= 240f) return hz;
                }
            }
            catch { }
            return 90f;
        }

        static bool SafeXrEnabled()
        {
            try { return XRSettings.enabled && XRSettings.isDeviceActive; } catch { return false; }
        }

        internal static bool ResolutionAllowed { get { return ResControl != null && ResControl.Value; } }

        // ---------------- helpers ----------------
        static void Try(Action a)
        {
            try { a(); } catch (Exception e) { MelonLogger.Warning("Township Tuner: " + e.GetBaseException().Message); }
        }

        internal static void SetProp(object o, string name, object value)
        {
            try
            {
                PropertyInfo p = o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (p != null && p.CanWrite) p.SetValue(o, Convert.ChangeType(value, p.PropertyType), null);
            }
            catch { }
        }

        internal static object GetProp(object o, string name)
        {
            try
            {
                PropertyInfo p = o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                return p != null ? p.GetValue(o, null) : null;
            }
            catch { return null; }
        }
    }

    // The game's own values, so "Off" can put them back.
    class Snapshot
    {
        public ShadowQuality Shadows;
        float shadowDistance, lodBias, eyeScale = 1f;
        int cascades, pixelLights, texLimit;
        ShadowResolution shadowRes;
        AnisotropicFiltering aniso;
        bool softParticles, reflections;
        object urpShadow, urpScale;

        public static Snapshot Take()
        {
            var s = new Snapshot
            {
                Shadows = QualitySettings.shadows,
                shadowDistance = QualitySettings.shadowDistance,
                lodBias = QualitySettings.lodBias,
                cascades = QualitySettings.shadowCascades,
                pixelLights = QualitySettings.pixelLightCount,
                shadowRes = QualitySettings.shadowResolution,
                aniso = QualitySettings.anisotropicFiltering,
                softParticles = QualitySettings.softParticles,
                reflections = QualitySettings.realtimeReflectionProbes,
            };
#pragma warning disable 618
            s.texLimit = QualitySettings.masterTextureLimit;
#pragma warning restore 618
            try { s.eyeScale = XRSettings.eyeTextureResolutionScale; } catch { }
            object rp = GraphicsSettings.renderPipelineAsset;
            if (rp != null) { s.urpShadow = Main.GetProp(rp, "shadowDistance"); s.urpScale = Main.GetProp(rp, "renderScale"); }
            if (s.Shadows == ShadowQuality.Disable) s.Shadows = ShadowQuality.All;   // so presets with shadows can turn them on
            return s;
        }

        public void Restore()
        {
            try
            {
                QualitySettings.shadows = Shadows;
                QualitySettings.shadowDistance = shadowDistance;
                QualitySettings.lodBias = lodBias;
                QualitySettings.shadowCascades = cascades;
                QualitySettings.pixelLightCount = pixelLights;
                QualitySettings.shadowResolution = shadowRes;
                QualitySettings.anisotropicFiltering = aniso;
                QualitySettings.softParticles = softParticles;
                QualitySettings.realtimeReflectionProbes = reflections;
#pragma warning disable 618
                if (QualitySettings.masterTextureLimit != texLimit) QualitySettings.masterTextureLimit = texLimit;
#pragma warning restore 618
                if (Main.ResolutionAllowed && Mathf.Abs(XRSettings.eyeTextureResolutionScale - eyeScale) > 0.01f) XRSettings.eyeTextureResolutionScale = eyeScale;
                object rp = GraphicsSettings.renderPipelineAsset;
                if (rp != null)
                {
                    if (urpShadow != null) Main.SetProp(rp, "shadowDistance", urpShadow);
                    if (urpScale != null) Main.SetProp(rp, "renderScale", urpScale);
                }
                MelonLogger.Msg("Township Tuner: Off - game settings restored");
            }
            catch (Exception e) { MelonLogger.Warning("Township Tuner: restore failed - " + e.GetBaseException().Message); }
        }
    }

    // ATT uses Unity's new Input System, so the old UnityEngine.Input class throws. Read the keyboard here instead.
    static class Keys
    {
        static readonly System.Collections.Generic.Dictionary<string, UnityEngine.InputSystem.Key> cache =
            new System.Collections.Generic.Dictionary<string, UnityEngine.InputSystem.Key>(System.StringComparer.OrdinalIgnoreCase);

        public static bool Down(string name)
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null || string.IsNullOrEmpty(name)) return false;
            UnityEngine.InputSystem.Key k;
            if (!cache.TryGetValue(name, out k))
            {
                string n = name.Trim().Replace("Keypad", "Numpad").Replace("Alpha", "Digit");
                try { k = (UnityEngine.InputSystem.Key)System.Enum.Parse(typeof(UnityEngine.InputSystem.Key), n, true); }
                catch { k = UnityEngine.InputSystem.Key.None; MelonLoader.MelonLogger.Warning("Unknown key name '" + name + "'"); }
                cache[name] = k;
            }
            return k != UnityEngine.InputSystem.Key.None && kb[k].wasPressedThisFrame;
        }
    }
}
