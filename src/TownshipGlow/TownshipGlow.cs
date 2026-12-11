// Township Glow - client-side lighting mod for A Township Tale (PC VR, MelonLoader, Mono build)
//
//   - Adds a post-processing layer over the game's own: ACES tone mapping (HDR) or colour grading,
//     soft bloom on bright things, and ambient occlusion (soft contact shadows in corners and under objects).
//   - Softer, stronger sun shadows.
//   - Looks: Natural, Golden, Cinematic   (F7 cycles)      F8 turns the whole mod on/off to compare.
//   - Doesn't change render resolution or the screen, and does nothing on a server.
//
// Settings: UserData\MelonPreferences.cfg, section [TownshipGlow].

using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;

[assembly: MelonInfo(typeof(TownshipGlow.Main), "Township Glow", "0.1.2", "Griffin")]
[assembly: MelonGame("Alta", "A Township Tale")]

namespace TownshipGlow
{
    class Look
    {
        public string Name;
        public float Exposure, Contrast, Saturation, Temperature, Tint, Bloom, BloomThreshold;
    }

    public class Main : MelonMod
    {
        static readonly Look[] Looks =
        {
            new Look { Name = "Natural",   Exposure = 0.10f, Contrast = 10f, Saturation = 8f,  Temperature = 0f,  Tint = 0f, Bloom = 0.8f, BloomThreshold = 1.1f },
            new Look { Name = "Golden",    Exposure = 0.15f, Contrast = 12f, Saturation = 12f, Temperature = 12f, Tint = 3f, Bloom = 1.2f, BloomThreshold = 1.0f },
            new Look { Name = "Cinematic", Exposure = 0.00f, Contrast = 22f, Saturation = -4f, Temperature = -5f, Tint = 0f, Bloom = 1.0f, BloomThreshold = 1.0f },
        };

        static MelonPreferences_Category Prefs;
        static MelonPreferences_Entry<bool> Enabled, AO, SoftShadows, Hotkeys;
        static MelonPreferences_Entry<string> LookPref;
        static MelonPreferences_Entry<float> BloomScale, AOIntensity, SunShadowStrength, AmbientBoost;

        bool active, hotkeysBroken, warnedNoLayer;
        float nextCheck;

        GameObject volumeGo;
        PostProcessVolume volume;
        PostProcessProfile profile;
        Bloom bloom;
        ColorGrading grading;
        AmbientOcclusion ao;
        bool hdr;

        class LightState { public Light light; public LightShadows shadows; public float strength; }
        readonly Dictionary<int, LightState> touchedLights = new Dictionary<int, LightState>();

        // ambient boost without compounding: remember what we wrote, and only scale new values the game wrote
        float ambSet = -1f, ambBase; Color ambColSet = new Color(-1, -1, -1), ambColBase;

        // ---- used by Mod Menu ----
        public bool IsEnabled { get { return Enabled != null && Enabled.Value; } }
        public void SetEnabled(bool on)
        {
            if (!active || on == IsEnabled) return;
            Enabled.Value = on; MelonPreferences.Save();
            if (on) { EnsureVolume(); ApplyLook(); ApplyLights(); } else TurnOff();
        }

        public override void OnInitializeMelon()
        {
            Prefs = MelonPreferences.CreateCategory("TownshipGlow", "Township Glow");
            Enabled           = Prefs.CreateEntry("Enabled", true, description: "F8 toggles");
            LookPref          = Prefs.CreateEntry("Look", "Golden", description: "Natural, Golden or Cinematic (F7 cycles)");
            BloomScale        = Prefs.CreateEntry("BloomStrength", 1f, description: "Multiplies the look's bloom. 0 = no bloom");
            AO                = Prefs.CreateEntry("AmbientOcclusion", true, description: "Soft shadows in corners and under objects. Costs some GPU");
            AOIntensity       = Prefs.CreateEntry("AmbientOcclusionStrength", 0.55f);
            SoftShadows       = Prefs.CreateEntry("SoftSunShadows", true, description: "Soft-edged sun shadows");
            SunShadowStrength = Prefs.CreateEntry("SunShadowStrength", 0.9f, description: "0 = invisible, 1 = fully dark");
            AmbientBoost      = Prefs.CreateEntry("AmbientBoost", 1f, description: "Brightness of shade/indoor light. 1 = game default, 1.2 = brighter nights and interiors");
            Hotkeys           = Prefs.CreateEntry("Hotkeys", true, description: "F7 look, F8 on/off");

            active = !Application.isBatchMode;
            if (!active) { LoggerInstance.Msg("Township Glow: server detected, doing nothing (client-only mod)."); return; }
            LoggerInstance.Msg("Township Glow 0.1.2 loaded. Look: " + LookPref.Value + (Enabled.Value ? "" : " (disabled)") + "  (F7 look, F8 on/off)");
        }

        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            if (!active) return;
            nextCheck = 0f;
        }

        public override void OnUpdate()
        {
            if (!active) return;
            HandleKeys();
            float now = Time.realtimeSinceStartup;
            if (now < nextCheck) return;
            nextCheck = now + 2f;

            if (Enabled.Value) { EnsureVolume(); ApplyLook(); ApplyLights(); }
        }

        public override void OnLateUpdate()
        {
            if (!active || !Enabled.Value) return;
            ApplyAmbient(AmbientBoost.Value);
        }

        // ---------------- hotkeys ----------------
        void HandleKeys()
        {
            if (!Hotkeys.Value || hotkeysBroken) return;
            try
            {
                if (Keys.Down("F7"))
                {
                    int i = Array.IndexOf(Looks, FindLook(LookPref.Value));
                    LookPref.Value = Looks[(i + 1) % Looks.Length].Name;
                    MelonPreferences.Save();
                    if (Enabled.Value) ApplyLook();
                    LoggerInstance.Msg("Township Glow: look -> " + LookPref.Value);
                }
                if (Keys.Down("F8"))
                {
                    Enabled.Value = !Enabled.Value; MelonPreferences.Save();
                    if (Enabled.Value) { EnsureVolume(); ApplyLook(); ApplyLights(); }
                    else TurnOff();
                    LoggerInstance.Msg("Township Glow: " + (Enabled.Value ? "on" : "off"));
                }
            }
            catch (Exception e)
            {
                hotkeysBroken = true;
                LoggerInstance.Warning("Township Glow: hotkeys unavailable (" + e.GetBaseException().Message + "). Use MelonPreferences.cfg instead.");
            }
        }

        static Look FindLook(string name)
        {
            foreach (var l in Looks) if (string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)) return l;
            return Looks[1];
        }

        // ---------------- post-processing ----------------
        PostProcessLayer FindPlayerLayer()
        {
            PostProcessLayer best = null;
            foreach (var l in UnityEngine.Object.FindObjectsOfType<PostProcessLayer>())
            {
                if (l == null || !l.isActiveAndEnabled) continue;
                var cam = l.GetComponent<Camera>();
                if (cam == null) continue;
                if (cam == Camera.main || cam.stereoTargetEye != StereoTargetEyeMask.None) return l;
                if (best == null) best = l;
            }
            return best;
        }

        void EnsureVolume()
        {
            var layer = FindPlayerLayer();
            if (layer == null)
            {
                if (!warnedNoLayer) { warnedNoLayer = true; LoggerInstance.Msg("Township Glow: no post-processing camera yet; sun shadows only until one appears."); }
                return;
            }

            int mask = layer.volumeLayer.value;
            int targetLayer = 0;
            for (int b = 0; b < 32; b++) if ((mask & (1 << b)) != 0) { targetLayer = b; break; }

            var cam = layer.GetComponent<Camera>();
            bool camHdr = cam != null && cam.allowHDR;

            if (volumeGo == null)
            {
                profile = ScriptableObject.CreateInstance<PostProcessProfile>();
                profile.name = "Township Glow";
                bloom = profile.AddSettings<Bloom>();
                grading = profile.AddSettings<ColorGrading>();
                ao = profile.AddSettings<AmbientOcclusion>();

                volumeGo = new GameObject("Township Glow Volume");
                UnityEngine.Object.DontDestroyOnLoad(volumeGo);
                volume = volumeGo.AddComponent<PostProcessVolume>();
                volume.isGlobal = true;
                volume.priority = 1000f;
                volume.weight = 1f;
                volume.sharedProfile = profile;
                hdr = !camHdr; // force the first ApplyLook to set the grading mode
                warnedNoLayer = false;
                LoggerInstance.Msg("Township Glow: post-processing attached (layer " + targetLayer + ", " + (camHdr ? "HDR" : "LDR") + " camera)");
            }

            if (volumeGo.layer != targetLayer) volumeGo.layer = targetLayer;
            if (!volume.enabled) volume.enabled = true;
            if (camHdr != hdr) { hdr = camHdr; ApplyLook(); }
        }

        void ApplyLook()
        {
            if (profile == null) return;
            var look = FindLook(LookPref.Value);
            try
            {
                grading.enabled.Override(true);
                if (hdr)
                {
                    grading.gradingMode.Override(GradingMode.HighDefinitionRange);
                    grading.tonemapper.Override(Tonemapper.ACES);
                    grading.postExposure.Override(look.Exposure);
                }
                else
                {
                    grading.gradingMode.Override(GradingMode.LowDefinitionRange);
                    grading.brightness.Override(look.Exposure * 30f);
                }
                grading.contrast.Override(look.Contrast);
                grading.saturation.Override(look.Saturation);
                grading.temperature.Override(look.Temperature);
                grading.tint.Override(look.Tint);

                float b = look.Bloom * Mathf.Max(0f, BloomScale.Value);
                bloom.enabled.Override(b > 0.01f);
                bloom.intensity.Override(b);
                bloom.threshold.Override(look.BloomThreshold);
                bloom.softKnee.Override(0.6f);
                bloom.diffusion.Override(7f);

                ao.enabled.Override(AO.Value);
                ao.mode.Override(AmbientOcclusionMode.MultiScaleVolumetricObscurance);
                ao.intensity.Override(Mathf.Clamp(AOIntensity.Value, 0f, 2f));
                ao.thicknessModifier.Override(1.2f);
                ao.color.Override(new Color(0.05f, 0.04f, 0.03f));
            }
            catch (Exception e) { LoggerInstance.Warning("Township Glow: look failed - " + e.GetBaseException().Message); }
        }

        // ---------------- lights ----------------
        Light FindSun()
        {
            if (RenderSettings.sun != null && RenderSettings.sun.isActiveAndEnabled) return RenderSettings.sun;
            Light best = null;
            foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>())
                if (l != null && l.isActiveAndEnabled && l.type == LightType.Directional && (best == null || l.intensity > best.intensity)) best = l;
            return best;
        }

        void ApplyLights()
        {
            var sun = FindSun();
            if (sun == null) return;
            int id = sun.GetInstanceID();
            if (!touchedLights.ContainsKey(id))
                touchedLights[id] = new LightState { light = sun, shadows = sun.shadows, strength = sun.shadowStrength };
            var orig = touchedLights[id];

            LightShadows want = orig.shadows == LightShadows.None ? LightShadows.None : (SoftShadows.Value ? LightShadows.Soft : orig.shadows);
            if (sun.shadows != want) sun.shadows = want;
            float s = Mathf.Clamp01(SunShadowStrength.Value);
            if (Mathf.Abs(sun.shadowStrength - s) > 0.001f) sun.shadowStrength = s;
        }

        void ApplyAmbient(float boost)
        {
            if (Mathf.Abs(boost - 1f) < 0.001f && ambSet < 0f) return;
            try
            {
                if (RenderSettings.ambientMode == AmbientMode.Skybox)
                {
                    float cur = RenderSettings.ambientIntensity;
                    if (ambSet < 0f || Mathf.Abs(cur - ambSet) > 0.0001f) ambBase = cur;   // the game wrote a new value
                    ambSet = ambBase * boost;
                    RenderSettings.ambientIntensity = ambSet;
                }
                else
                {
                    Color cur = RenderSettings.ambientLight;
                    if (ambColSet.r < 0f || !Same(cur, ambColSet)) ambColBase = cur;
                    ambColSet = ambColBase * boost; ambColSet.a = ambColBase.a;
                    RenderSettings.ambientLight = ambColSet;
                    ambSet = 0f;
                }
            }
            catch { }
        }

        static bool Same(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) < 0.0001f && Mathf.Abs(a.g - b.g) < 0.0001f && Mathf.Abs(a.b - b.b) < 0.0001f;
        }

        void TurnOff()
        {
            if (volume != null) volume.enabled = false;
            foreach (var st in touchedLights.Values)
            {
                if (st.light == null) continue;
                st.light.shadows = st.shadows;
                st.light.shadowStrength = st.strength;
            }
            touchedLights.Clear();
            // put ambient back to what the game last set
            try
            {
                if (ambSet >= 0f)
                {
                    if (RenderSettings.ambientMode == AmbientMode.Skybox) { if (Mathf.Abs(RenderSettings.ambientIntensity - ambSet) < 0.0001f) RenderSettings.ambientIntensity = ambBase; }
                    else if (Same(RenderSettings.ambientLight, ambColSet)) RenderSettings.ambientLight = ambColBase;
                }
            }
            catch { }
            ambSet = -1f; ambColSet = new Color(-1, -1, -1);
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
