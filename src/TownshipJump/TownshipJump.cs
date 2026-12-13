// Township Jump for A Township Tale (MelonLoader)
//  - press the right controller's A button (or Space on the keyboard) to jump
//  - turn it on/off with the "Jump" bubble on the tablet wheel (TabletUILib)
//  - while jumping is on, the right hand's teleport (also on A) is switched off; turn jumping off to get it back
//  - jump height is in MelonPreferences (JumpHeight, metres)
using System;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

[assembly: MelonInfo(typeof(TownshipJump.Main), "Township Jump", "1.6.0", "Griffin")]
[assembly: MelonGame]
[assembly: MelonAdditionalDependencies("TabletUILib")]

namespace TownshipJump
{
    public class Main : MelonMod
    {
        MelonPreferences_Entry<bool> enabled;
        MelonPreferences_Entry<float> height;
        MelonPreferences_Entry<float> cooldown;
        MelonPreferences_Entry<bool> flipOn, glideOn;
        MelonPreferences_Entry<float> glideFall, glideSpeed;
        MelonPreferences_Entry<float> flipTime;

        // game types, found by name so a game update can't crash the mod
        Type playerType, slType;
        PropertyInfo currentProp;
        FieldInfo velocityField, settingsField;
        MethodInfo groundedGetter, enabledGetter;
        PropertyInfo gravityMult;
        bool looked, broken;

        // SteamVR's A button (the game's "Teleport" action) - used when the game runs through SteamVR
        object steamAction; MethodInfo steamGetState; object steamRight; bool steamLooked;

        bool wasDown;
        float nextJump;

        public override void OnInitializeMelon()
        {
            var c = MelonPreferences.CreateCategory("TownshipJump", "Township Jump");
            enabled = c.CreateEntry("Enabled", true, "Jumping on");
            height = c.CreateEntry("JumpHeight", 1.0f, "Jump height in metres");
            cooldown = c.CreateEntry("Cooldown", 0.35f, "Seconds between jumps");
            flipOn = c.CreateEntry("Backflip", true, "Press A again in the air to do a backflip");
            flipTime = c.CreateEntry("BackflipSeconds", 0.7f, "How long one backflip takes");
            glideOn = c.CreateEntry("Glide", true, "Keep holding A after a jump to glide down like a Spriggull");
            glideFall = c.CreateEntry("GlideFallSpeed", 1.3f, "How fast you sink while gliding (metres per second)");
            glideSpeed = c.CreateEntry("GlideForwardSpeed", 3.5f, "How fast you glide forward, the way you're looking (metres per second)");

            try { BlockTeleport(); }
            catch (Exception e) { LoggerInstance.Warning("Couldn't switch off A-button teleport: " + e.GetBaseException().Message); }
            try { AddBubble(); }
            catch (Exception e) { LoggerInstance.Warning("Couldn't add the Jump bubble (is TabletUILib installed?): " + e.GetBaseException().Message); }
            LoggerInstance.Msg("Township Jump ready - right A button jumps (" + height.Value.ToString("0.0") + " m), toggle it with the Jump bubble on your tablet wheel");
        }

        // The game turns the hand's teleporter on/off every movement update; right after it does, turn the
        // right hand's one off again while jumping is on (A is both teleport and jump).
        static Main inst;
        static PropertyInfo rightHandProp, teleporterProp;

        // ---- the lift ----
        static float liftSpeed, liftGravity, liftStarted;
        static int steps;
        static FieldInfo ccField;

        Transform Body()
        {
            try
            {
                if (ccField == null) ccField = slType.GetField("characterController", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                var cc = ccField != null ? ccField.GetValue(sl) as Component : null;
                if (cc != null) return cc.transform;
            }
            catch { }
            return sl.transform;
        }

        // runs right before the game moves the body each physics step: add our upward push to that step's movement
        public static void BeforeGravityStep(object __instance, ref Vector3 __0)
        {
            steps++;
            // gliding: hold the sink speed down and drift forward the way you're looking
            if (Gliding && glideVel != null)
            {
                try
                {
                    var v = (Vector3)glideVel.GetValue(__instance);
                    if (v.y < -glideFallNow) { v.y = -glideFallNow; glideVel.SetValue(__instance, v); }
                    __0 += glideDir * glideSpeedNow * Time.deltaTime;
                }
                catch { }
            }
            if (liftSpeed <= 0) return;
            float dt = Time.deltaTime;
            __0.y += liftSpeed * dt;
            liftSpeed -= liftGravity * dt;
            if (Time.time - liftStarted > 3f) liftSpeed = 0;
        }

        // the game snaps you down onto the ground every step while you're close to it ("slope helper");
        // switch that off while the jump is lifting you
        public static bool SkipGroundSnap(ref bool __result)
        {
            if (liftSpeed <= 0) return true;
            __result = false;
            return false;
        }

        void BlockTeleport()
        {
            inst = this;
            var sl = AccessTools.TypeByName("SmoothLocomotion");
            if (sl == null) throw new Exception("SmoothLocomotion not found");
            var post = new HarmonyMethod(typeof(Main).GetMethod("AfterMovementInput", BindingFlags.Static | BindingFlags.Public));
            int n = 0;
            foreach (var name in new[] { "UpdateInput", "SetEnableController", "AssignSmoothLocoHand" })
            {
                var m = AccessTools.Method(sl, name);
                if (m != null) { HarmonyInstance.Patch(m, null, post); n++; }
            }
            if (n == 0) throw new Exception("movement input code not found");
            var step = AccessTools.Method(sl, "ApplyGravityAndMovement", new[] { typeof(Vector3) });
            if (step == null) throw new Exception("movement step not found");
            HarmonyInstance.Patch(step, new HarmonyMethod(typeof(Main).GetMethod("BeforeGravityStep", BindingFlags.Static | BindingFlags.Public)));
            var snap = AccessTools.Method(sl, "IsCloseToGround");
            if (snap != null && snap.ReturnType == typeof(bool)) HarmonyInstance.Patch(snap, new HarmonyMethod(typeof(Main).GetMethod("SkipGroundSnap", BindingFlags.Static | BindingFlags.Public)));
            else LoggerInstance.Warning("ground snap not found - jumps may stay low");
        }

        public static void AfterMovementInput(object __instance)
        {
            try
            {
                if (inst == null || !inst.enabled.Value) return;
                if (rightHandProp == null) rightHandProp = AccessTools.Property(__instance.GetType(), "RightHand");
                object hand = rightHandProp != null ? rightHandProp.GetValue(__instance, null) : null;
                if (hand == null) return;
                if (teleporterProp == null) teleporterProp = AccessTools.Property(hand.GetType(), "Teleporter");
                var tp = teleporterProp != null ? teleporterProp.GetValue(hand, null) as Behaviour : null;
                if (tp != null && tp.enabled) tp.enabled = false;
            }
            catch { }
        }

        void AddBubble()
        {
            var mods = GriffinShared.ModsBubble.Get("Griffin.mods.png");      // shared "Mods" bubble on the wheel
            mods.Toggle("Jump", "Jump", enabled);
            mods.Toggle("Backflip", "Backflip", flipOn);
            mods.Toggle("Glide", "Glide", glideOn);
            try { mods.Image("TownshipJump.glide.png", "Glide"); } catch { }
            try { mods.Image("TownshipJump.backflip.png", "Backflip"); } catch { }
            try { mods.Image("TownshipJump.jump.png", "Jump"); }
            catch (Exception e) { LoggerInstance.Warning("Jump bubble picture: " + e.GetBaseException().Message + " (using the text label)"); }
        }

        int checkAt = -1; float startY;

        public override void OnUpdate()
        {
            if (checkAt > 0 && Time.frameCount >= checkAt && sl != null)
            {
                checkAt = -1;
                try { LoggerInstance.Msg("  8 frames later: rose " + (Body().position.y - startY).ToString("0.00") + " m (lift left " + liftSpeed.ToString("0.0") + " m/s, movement steps seen " + steps + ")"); } catch { }
            }
            bool down = JumpPressed();
            bool pressed = down && !wasDown;
            wasDown = down;
            UpdateGlide(down);
            if (!pressed || !enabled.Value || broken) return;
            // second press while still in the air from our jump = backflip
            if (flipOn.Value && !flipping && jumpedAt > 0 && Time.unscaledTime - jumpedAt > 0.08f && Time.unscaledTime - jumpedAt < 1.2f && !OnGround())
            {
                try { StartFlip(); } catch (Exception e) { LoggerInstance.Warning("Backflip: " + e.GetBaseException().Message); }
                return;
            }
            if (Time.unscaledTime < nextJump) return;
            try { TryJump(); }
            catch (Exception e) { broken = true; LoggerInstance.Warning("Jump stopped working: " + e.GetBaseException().Message); }
        }

        // the game's own reading of the right A button: SmoothLocomotion.RightHand.Controller.PlayerInput.RawInput.Teleport.State
        string source = "";
        bool GameButton()
        {
            try
            {
                if (sl == null) FindLocomotion();
                if (sl == null) return false;
                object o = sl;
                foreach (var name in new[] { "RightHand", "Controller", "PlayerInput", "RawInput", "Teleport", "State" })
                {
                    if (o == null) return false;
                    var pi = o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (pi == null) return false;
                    o = pi.GetValue(o, null);
                }
                return o is bool && (bool)o;
            }
            catch { return false; }
        }

        bool JumpPressed()
        {
            bool down = false;
            if (GameButton()) { down = true; source = "game input"; return true; }
            // OpenXR (VDXR) and most runtimes: Unity's XR input
            try
            {
                var dev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                bool b;
                if (dev.isValid && dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out b) && b) { down = true; source = "XR input"; }
            }
            catch { }
            // SteamVR: read the game's action bound to A
            if (!down)
            {
                try
                {
                    if (!steamLooked) LookSteam();
                    if (steamGetState != null && (bool)steamGetState.Invoke(steamAction, new[] { steamRight })) { down = true; source = "SteamVR input"; }
                }
                catch { steamGetState = null; }
            }
            // desktop / testing
            try { var kb = Keyboard.current; if (kb != null && kb.spaceKey.isPressed) { down = true; source = "keyboard"; } } catch { }
            return down;
        }

        void LookSteam()
        {
            steamLooked = true;
            Type actions = null, sources = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (actions == null) actions = asm.GetType("Valve.VR.SteamVR_Actions");
                if (sources == null) sources = asm.GetType("Valve.VR.SteamVR_Input_Sources");
            }
            if (actions == null || sources == null) return;
            var p = actions.GetProperty("a_township_tale_Teleport", BindingFlags.Public | BindingFlags.Static);
            object act = p != null ? p.GetValue(null, null) : null;
            if (act == null)
            {
                var f = actions.GetField("p_a_township_tale_Teleport", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                act = f != null ? f.GetValue(null) : null;
            }
            if (act == null) return;
            var m = act.GetType().GetMethod("GetState", new[] { sources });
            if (m == null) return;
            steamAction = act; steamGetState = m; steamRight = Enum.Parse(sources, "RightHand");
        }

        void Look()
        {
            looked = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (playerType == null) playerType = asm.GetType("PlayerController");
                if (slType == null) slType = asm.GetType("SmoothLocomotion");
            }
            if (playerType == null || slType == null) throw new Exception("game's player code not found");
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            currentProp = playerType.GetProperty("Current", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            velocityField = slType.GetField("velocity", flags);
            settingsField = slType.GetField("settings", flags);
            var g = slType.GetProperty("IsGrounded", flags); groundedGetter = g != null ? g.GetGetMethod(true) : null;
            var e = slType.GetProperty("IsEnabled", flags); enabledGetter = e != null ? e.GetGetMethod(true) : null;
            if (currentProp == null || velocityField == null || velocityField.FieldType != typeof(Vector3) || groundedGetter == null)
                throw new Exception("game's movement code changed");
        }

        Component sl; object slOwner;

        void FindLocomotion()
        {
            if (!looked) Look();
            object player = currentProp.GetValue(null, null);
            if (player == null) { sl = null; return; }
            if (ReferenceEquals(player, slOwner) && sl != null) return;
            slOwner = player;
            sl = null;
            var pp = player.GetType().GetProperty("SmoothLocomotion", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (pp != null) sl = pp.GetValue(player, null) as Component;
            if (sl == null) { var comp = player as Component; if (comp != null) sl = comp.GetComponentInChildren(slType, true); }
        }

        int reports;
        void Report(string why)
        {
            if (reports++ < 6) LoggerInstance.Msg("A pressed (" + source + "): " + why);
        }



        // ---------------- glide ----------------
        // Keep A held after a jump: once you start coming down, you sink slowly and drift forward where you look,
        // like a Spriggull gliding. Let go (or land) to stop. Spriggull Form spreads the bird's wings while you glide.
        public static bool Gliding;                 // read by Spriggull Form for the wing pose
        static float glideFallNow = 1.3f, glideSpeedNow = 3.5f;
        static Vector3 glideDir;
        static FieldInfo glideVel;
        float glideSince;

        void UpdateGlide(bool held)
        {
            bool want = false;
            if (glideOn.Value && enabled.Value && held && !flipping && jumpedAt > 0 && Time.unscaledTime - jumpedAt > 0.25f && liftSpeed <= 0)
            {
                try
                {
                    FindLocomotion();
                    if (sl != null && !(bool)groundedGetter.Invoke(sl, null))
                    {
                        want = true;
                        if (glideVel == null) glideVel = velocityField;
                        var player = currentProp.GetValue(null, null) as Component;
                        var eyes = player != null ? Eyes(player) : null;
                        Vector3 f = eyes != null ? eyes.forward : Vector3.forward; f.y = 0;
                        glideDir = f.sqrMagnitude > 0.01f ? f.normalized : Vector3.zero;
                    }
                }
                catch { }
            }
            if (want && !Gliding) { glideSince = Time.unscaledTime; if (reports < 6) Report("gliding"); }
            Gliding = want;
            glideFallNow = Mathf.Clamp(glideFall.Value, 0.2f, 8f);
            glideSpeedNow = Mathf.Clamp(glideSpeed.Value, 0f, 15f);
            if (!held || OnGroundQuick()) { if (Time.unscaledTime - jumpedAt > 0.4f && OnGroundQuick()) jumpedAt = -1; }
        }

        bool OnGroundQuick()
        {
            try { return sl != null && (bool)groundedGetter.Invoke(sl, null); } catch { return true; }
        }

        // ---------------- backflip ----------------
        // Spins your whole VR rig backwards once around your head (so your head stays where it is), then puts you
        // back exactly upright facing the same way. A small extra lift gives you the hang time for it.
        float jumpedAt = -1;
        bool flipping; float flipT, flipApplied; Vector3 flipAxis; Quaternion flipStartRot; Transform flipRig;
        PropertyInfo camProp;

        bool OnGround()
        {
            try { FindLocomotion(); return sl != null && (bool)groundedGetter.Invoke(sl, null); } catch { return true; }
        }

        Transform Eyes(object player)
        {
            if (camProp == null) camProp = player.GetType().GetProperty("Camera", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var cam = camProp != null ? camProp.GetValue(player, null) as Camera : null;
            return cam != null ? cam.transform : (Camera.main != null ? Camera.main.transform : null);
        }

        void StartFlip()
        {
            if (!looked) Look();
            var player = currentProp.GetValue(null, null) as Component;
            if (player == null) return;
            var eyes = Eyes(player);
            if (eyes == null) return;
            Vector3 fwd = eyes.forward; fwd.y = 0;
            if (fwd.sqrMagnitude < 0.01f) fwd = player.transform.forward;
            flipAxis = Vector3.Cross(Vector3.up, fwd.normalized);     // your right
            flipRig = player.transform; flipStartRot = flipRig.rotation;
            flipT = 0; flipApplied = 0; flipping = true;
            liftSpeed = Mathf.Max(liftSpeed, 2.5f); liftStarted = Time.time;   // a little extra air time
            if (reports < 6) Report("backflip!");
        }

        public override void OnLateUpdate()
        {
            if (!flipping) return;
            try
            {
                if (flipRig == null) { flipping = false; return; }
                var eyes = Eyes(flipRig);
                Vector3 pivot = eyes != null ? eyes.position : flipRig.position;
                float dur = Mathf.Clamp(flipTime.Value, 0.3f, 3f);
                flipT += Time.deltaTime;
                float k = Mathf.Clamp01(flipT / dur);
                float eased = k * k * (3f - 2f * k);                     // start and end gently
                float target = -360f * eased;                             // negative = head goes back
                flipRig.RotateAround(pivot, flipAxis, target - flipApplied);
                flipApplied = target;
                if (k >= 1f)
                {
                    // land exactly upright, head where it is now
                    Vector3 before = eyes != null ? eyes.position : flipRig.position;
                    flipRig.rotation = flipStartRot;
                    if (eyes != null) flipRig.position += before - eyes.position;
                    flipping = false;
                }
            }
            catch { flipping = false; if (flipRig != null) flipRig.rotation = flipStartRot; }
        }

        void TryJump()
        {
            FindLocomotion();
            if (sl == null) { Report("no player movement found"); return; }
            if (enabledGetter != null && !(bool)enabledGetter.Invoke(sl, null)) { Report("smooth movement is off right now (teleport mode, climbing, riding...)"); return; }
            if (!(bool)groundedGetter.Invoke(sl, null)) { Report("not on the ground"); return; }

            // gravity the game really uses for the player
            float g = Mathf.Abs(Physics.gravity.y);
            try
            {
                object settings = settingsField != null ? settingsField.GetValue(sl) : null;
                if (settings != null)
                {
                    if (gravityMult == null) gravityMult = settings.GetType().GetProperty("GravityMultiplier", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (gravityMult != null) g *= Mathf.Max(0.05f, Convert.ToSingle(gravityMult.GetValue(settings, null)));
                }
            }
            catch { }
            float h = Mathf.Clamp(height.Value, 0.1f, 20f);

            // the game keeps clamping its own velocity to what the body actually did last step, so instead we push
            // the body up ourselves inside the game's movement step (see BeforeGravityStep). The game's gravity also
            // pulls while we rise, so start at sqrt(4gh) to still reach h.
            liftSpeed = Mathf.Sqrt(4f * g * h);
            liftGravity = g;
            liftStarted = Time.time;
            nextJump = Time.unscaledTime + cooldown.Value;
            jumpedAt = Time.unscaledTime;
            if (reports < 6) { Report("jumping at " + liftSpeed.ToString("0.0") + " m/s"); checkAt = Time.frameCount + 8; startY = Body().position.y; }
        }
    }
}
