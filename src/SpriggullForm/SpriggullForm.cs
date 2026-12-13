// Spriggull Form for A Township Tale (MelonLoader)
//  Players named in "Players" (default: griffincoo6) look like a big Spriggull to everyone who has this mod:
//  - the game's own Spriggull model, materials and animations (idle / walk), sized to the player's height
//  - the Spriggull's wings reach for the player's hands, so waving and grabbing still read naturally
//  - the player's normal body is hidden; held items, the name above their head and everything else stay
//  Nothing is sent over the network: every copy of the mod draws the listed players itself, so everyone who should
//  see it needs the mod (it's in the server mod pack). Grabbing, hitting and moving all work exactly as before.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(SpriggullForm.Main), "Spriggull Form", "1.4.0", "Griffin")]
[assembly: MelonGame]

namespace SpriggullForm
{
    public class Main : MelonMod
    {
        MelonPreferences_Entry<string> players;
        MelonPreferences_Entry<bool> on;
        MelonPreferences_Entry<float> size;
        MelonPreferences_Entry<bool> shrinkMe, smallMe;

        public override void OnInitializeMelon()
        {
            var c = MelonPreferences.CreateCategory("SpriggullForm", "Spriggull Form");
            on = c.CreateEntry("Enabled", true, "Show the listed players as Spriggulls");
            players = c.CreateEntry("Players", "griffincoo6", "Player names (comma-separated) shown as a Spriggull");
            size = c.CreateEntry("Size", 1.0f, "1 = head at the player's head height");
            smallMe = c.CreateEntry("SmallLikeASpriggull", true, "If you're on the list: shrink YOU (view, hands and body) to a real Spriggull's size");
            shrinkMe = c.CreateEntry("SpriggullHeight", false, "If you're on the list: your eyes sit at a Spriggull's height, using the game's own player-height setting (bubble menu and hands keep working)");
            inst = this;
            if (Application.isBatchMode) return;   // server: nothing to draw (commands are set up once the server is ready)
            LoggerInstance.Msg("Spriggull Form ready - showing " + players.Value + " as a Spriggull");
        }


        // ---------------- "spriggull" console command (server) ----------------
        //   spriggull add <player>     make someone a Spriggull for everyone
        //   spriggull remove <player>  turn them back
        //   spriggull list             who is a Spriggull
        // The server keeps the list (in its own Players setting) and tells every player's game through TabletUILib,
        // so on a server with this mod the server's list is what everyone sees.
        internal static Main inst;
        bool serverReady; float nextServerTry;

        void ServerTick()
        {
            if (serverReady || Time.unscaledTime < nextServerTry) return;
            nextServerTry = Time.unscaledTime + 5f;
            try
            {
                if (!AddCommands()) return;
                foreach (var n in ServerList()) Announce(n);
                serverReady = true;
                LoggerInstance.Msg("Spriggull Form: server ready - use 'spriggull add <name>', 'spriggull remove <name>', 'spriggull list'. Spriggulls: " + (ServerList().Count == 0 ? "none" : string.Join(", ", ServerList().ToArray())));
            }
            catch (Exception e) { LoggerInstance.Warning("Spriggull Form (server): " + e.GetBaseException().Message); nextServerTry = Time.unscaledTime + 30f; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool AddCommands()
        {
            var coll = Alta.Console.CommandService.CommandCollection;
            if (coll == null) return false;
            coll.Collect(typeof(SpriggullCommands).Assembly);
            return true;
        }

        internal List<string> ServerList() { return players.Value.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
        internal void SaveServerList(List<string> l) { players.Value = string.Join(",", l.ToArray()); MelonPreferences.Save(); }

        static readonly HashSet<string> announced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal static string Id(string name) { return "SpriggullForm.is." + name.Trim().ToLowerInvariant(); }

        // a per-name on/off the server shares with every player's game
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Announce(string name)
        {
            if (announced.Add(name))
            {
                string n = name;
                TabletUILib.ServerMods.Toggle(Id(n), p => inst != null && inst.ServerList().Contains(n, StringComparer.OrdinalIgnoreCase), (p, v) => { });
            }
            try { typeof(TabletUILib.ServerMods).GetMethod("SyncAll", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, null); } catch { }
        }

        // client side
        static bool tuiMissing;
        static bool ServerDecides()
        {
            if (tuiMissing) return false;
            try { return ServerDecidesInner(); } catch { tuiMissing = true; return false; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ServerDecidesInner() { return TabletUILib.ServerMods.Known && (TabletUILib.ServerMods.Has("Spriggull Form") || TabletUILib.ServerMods.Has("SpriggullForm")); }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ServerSaysSpriggull(string name) { try { return TabletUILib.ServerMods.State(Id(name)); } catch { return false; } }

        // ---------------- the game's Spriggull ----------------
        GameObject template;            // the prefab root that holds the Animator (never instantiated)
        SkinnedMeshRenderer templateSkin;
        AnimationClip idle, walk, flyUp, glide, fall, land;
        float nextTemplateLook;
        bool templateLogged;

        bool FindTemplate()
        {
            if (template != null) return true;
            if (Time.unscaledTime < nextTemplateLook) return false;
            nextTemplateLook = Time.unscaledTime + 5f;
            SkinnedMeshRenderer best = null;
            foreach (var smr in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (smr == null || smr.sharedMesh == null) continue;
                string mn = smr.sharedMesh.name.ToLowerInvariant();
                if (!mn.StartsWith("spriggull") || mn.Contains("egg")) continue;
                if (best == null || (mn.Contains("lod0") && !best.sharedMesh.name.ToLowerInvariant().Contains("lod0"))) best = smr;
            }
            if (best == null) return false;
            Animator anim = null;
            for (var p = best.transform; p != null && anim == null; p = p.parent) anim = p.GetComponent<Animator>();
            Transform root = anim != null ? anim.transform : best.transform.root;
            template = root.gameObject; templateSkin = best;
            // the Spriggull's own clips
            var clips = new List<AnimationClip>();
            if (anim != null && anim.runtimeAnimatorController != null) clips.AddRange(anim.runtimeAnimatorController.animationClips);
            if (clips.Count == 0) clips.AddRange(Resources.FindObjectsOfTypeAll<AnimationClip>().Where(a => a != null && a.name.ToLowerInvariant().Contains("spriggull")));
            idle = Pick(clips, "idleLooking", "idleStill", "idle");
            walk = Pick(clips, "walk", "run");
            flyUp = Pick(clips, "flyUp", "sprintFlapping");
            glide = Pick(clips, "sprintFlapping", "flyBack", "flyAggressive");
            fall = Pick(clips, "flail", "flyBack");
            land = Pick(clips, "land");
            if (!templateLogged)
            {
                templateLogged = true;
                LoggerInstance.Msg("Found the game's Spriggull: mesh " + best.sharedMesh.name + ", " + best.bones.Length + " bones, clips: " +
                                   string.Join(", ", clips.Where(a => a != null).Select(a => a.name).Distinct().ToArray()));
                LoggerInstance.Msg("Spriggull bones: " + string.Join(" ", template.GetComponentsInChildren<Transform>(true).Select(t => t.name).ToArray()));
            }
            return true;
        }

        static AnimationClip Pick(List<AnimationClip> clips, params string[] names)
        {
            foreach (var n in names)
            {
                var c = clips.FirstOrDefault(a => a != null && string.Equals(a.name, n, StringComparison.OrdinalIgnoreCase));
                if (c != null) return c;
            }
            foreach (var n in names)
            {
                var c = clips.FirstOrDefault(a => a != null && a.name.ToLowerInvariant().Contains(n.ToLowerInvariant()));
                if (c != null) return c;
            }
            return null;
        }

        // ---------------- one Spriggull per listed player ----------------
        class Bird
        {
            public Component player;                 // PlayerController
            public GameObject root;                  // copy of the template's bone tree
            public SkinnedMeshRenderer skin;
            public Transform head, wingL, wingR, tipL, tipR;
            public float restHeight = 1f, time, walkBlend, vy, airTime, landTime = -1f;
            public bool air;
            public AnimationClip lastClip;
            public Vector3 lastFeet; public bool hasLast;
            public readonly List<Renderer> hidden = new List<Renderer>();
            public bool local, reported, firstHideDone;
            public Component body;
            public Transform neck;
        }
        readonly Dictionary<int, Bird> birds = new Dictionary<int, Bird>();
        float nextScan;

        // game reflection
        Type pcType; PropertyInfo pNetPlayer, pHead, pFeet, pLeft, pRight, pIsLocal; bool looked;

        void Look()
        {
            looked = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) if (pcType == null) pcType = asm.GetType("PlayerController");
            if (pcType == null) return;
            var f = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            pNetPlayer = pcType.GetProperty("NetworkPlayer", f);
            pHead = pcType.GetProperty("Head", f);
            pFeet = pcType.GetProperty("PlayerFeetPosition", f);
            pLeft = pcType.GetProperty("LeftController", f);
            pRight = pcType.GetProperty("RightController", f);
            pIsLocal = pcType.GetProperty("IsLocalPlayer", f);
        }

        static object Get(PropertyInfo p, object o) { try { return p != null && o != null ? p.GetValue(o, null) : null; } catch { return null; } }

        string NameOf(Component pc)
        {
            object net = Get(pNetPlayer, pc);
            object info = net != null ? Get(net.GetType().GetProperty("UserInfo", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance), net) : null;
            if (info != null)
            {
                foreach (var n in new[] { "Username", "UserName", "Name", "DisplayName" })
                {
                    var p = info.GetType().GetProperty(n); if (p != null && p.PropertyType == typeof(string)) { var s = p.GetValue(info, null) as string; if (!string.IsNullOrEmpty(s)) return s; }
                    var fi = info.GetType().GetField(n); if (fi != null && fi.FieldType == typeof(string)) { var s = fi.GetValue(info) as string; if (!string.IsNullOrEmpty(s)) return s; }
                }
            }
            return null;
        }

        public override void OnUpdate()
        {
            if (Application.isBatchMode) { ServerTick(); return; }
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + 2f;
            try { Scan(); } catch (Exception e) { LoggerInstance.Warning("Spriggull Form: " + e.GetBaseException().Message); nextScan = Time.unscaledTime + 20f; }
        }

        void Scan()
        {
            if (!looked) Look();
            if (pcType == null) return;
            var wanted = new HashSet<string>(players.Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0), StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<int>();
            bool serverSays = ServerDecides();
            if (on.Value && (wanted.Count > 0 || serverSays) && FindTemplate())
            {
                foreach (var o in UnityEngine.Object.FindObjectsOfType(pcType))
                {
                    var pc = o as Component;
                    if (pc == null) continue;
                    string name = NameOf(pc);
                    if (name == null) continue;
                    if (serverSays ? !ServerSaysSpriggull(name) : !wanted.Contains(name)) continue;
                    int id = pc.GetInstanceID();
                    seen.Add(id);
                    Bird b;
                    if (!birds.TryGetValue(id, out b) || b.root == null) birds[id] = b = Make(pc, name);
                    if (b != null) HideBody(b);       // again every scan: new clothes / cosmetics
                }
            }
            foreach (var id in birds.Keys.ToList())
                if (!seen.Contains(id)) { Remove(birds[id]); birds.Remove(id); }
            Shrink();
        }

        // ---------------- you, at Spriggull height ----------------
        // The game already has a player-height adjustment (PlayerHeightFixer): every frame, just before drawing, it
        // shifts your view and hands up or down. We let it do its work, then set the shift so your eyes end up at a
        // Spriggull's eye height. Nothing is scaled, so the bubble menu, grabbing and gestures all keep working.
        static float wantEyes = -1f;          // metres above your feet, -1 = leave the game's height alone
        static FieldInfo fxCached, fxFixer, fxCopyTo; static PropertyInfo fxActual; static bool fxLooked, fxPatched;
        bool heightLogged, smallLogged;

        void Shrink()
        {
            Bird me = birds.Values.FirstOrDefault(x => x.local && x.player != null);
            // small: scale your whole VR rig down to a Spriggull's size
            float want = me != null && smallMe.Value && on.Value ? Mathf.Clamp(me.restHeight / 1.65f, 0.1f, 1f) : 1f;
            if (me != null && Mathf.Abs(me.player.transform.localScale.x - want) > 0.001f) me.player.transform.localScale = Vector3.one * want;
            if (want < 0.999f && !smallLogged) { smallLogged = true; LoggerInstance.Msg("Spriggull Form: you are Spriggull-sized now (x" + want.ToString("0.00") + ")"); }
            // or just lower your eyes with the game's height setting (only if not shrunk)
            if (!fxPatched && shrinkMe.Value) PatchHeight();
            wantEyes = me != null && want >= 0.999f && shrinkMe.Value && on.Value ? Mathf.Clamp(me.restHeight * 0.92f, 0.2f, 1.6f) : -1f;
            if (wantEyes > 0 && !heightLogged) { heightLogged = true; LoggerInstance.Msg("Spriggull Form: your eyes are at Spriggull height now (about " + wantEyes.ToString("0.00") + " m up)"); }
        }

        void PatchHeight()
        {
            fxPatched = true;
            try
            {
                var t = AccessTools.TypeByName("PlayerHeightFixer");
                if (t == null) { LoggerInstance.Warning("Spriggull Form: the game's height setting wasn't found - staying full height"); return; }
                fxCached = AccessTools.Field(t, "cachedTransform"); fxFixer = AccessTools.Field(t, "fixer"); fxCopyTo = AccessTools.Field(t, "copyTo");
                fxActual = AccessTools.Property(t, "ActualHeightFix");
                var m = AccessTools.Method(t, "OnPreCull");
                if (m == null || fxCached == null || fxFixer == null) { LoggerInstance.Warning("Spriggull Form: the game's height setting changed - staying full height"); return; }
                HarmonyInstance.Patch(m, null, new HarmonyMethod(typeof(Main).GetMethod("AfterHeightFix", BindingFlags.Static | BindingFlags.Public)));
            }
            catch (Exception e) { LoggerInstance.Warning("Spriggull Form: height - " + e.Message); }
        }

        public static void AfterHeightFix(object __instance)
        {
            if (wantEyes <= 0) return;
            try
            {
                var cached = fxCached.GetValue(__instance) as Transform;     // your real head, as tracked
                var fixer = fxFixer.GetValue(__instance) as Transform;
                var copyTo = fxCopyTo != null ? fxCopyTo.GetValue(__instance) as Transform : null;
                if (cached == null || fixer == null) return;
                Vector3 head = cached.localPosition;
                float fix = wantEyes - head.y;                                   // lower everything so eyes sit at wantEyes
                fixer.localPosition = new Vector3(0, fix, 0);
                if (copyTo != null) copyTo.localPosition = head + new Vector3(0, fix, 0);
                if (fxActual != null && fxActual.CanWrite) fxActual.SetValue(null, fix, null);
            }
            catch { }
        }

        Bird Make(Component pc, string name)
        {
            var b = new Bird { player = pc };
            object loc = Get(pIsLocal, pc); b.local = loc is bool && (bool)loc;
            // copy the Spriggull's bone tree (just transforms - no game scripts come along)
            var map = new Dictionary<Transform, Transform>();
            b.root = Copy(template.transform, null, map);
            b.root.name = "Spriggull Form (" + name + ")";
            var src = templateSkin;
            var go = map.ContainsKey(src.transform) ? map[src.transform].gameObject : b.root;
            var skin = go.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = src.sharedMesh;
            skin.sharedMaterials = src.sharedMaterials;                         // the game's own Spriggull materials
            skin.bones = src.bones.Select(t => t != null && map.ContainsKey(t) ? map[t] : null).ToArray();
            skin.rootBone = src.rootBone != null && map.ContainsKey(src.rootBone) ? map[src.rootBone] : b.root.transform;
            skin.updateWhenOffscreen = true;
            skin.shadowCastingMode = src.shadowCastingMode; skin.receiveShadows = src.receiveShadows;
            b.skin = skin;
            int layer = pc.gameObject.layer; foreach (var t in b.root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;

            // pose once to measure how tall the bird stands
            var bones = b.root.GetComponentsInChildren<Transform>(true);
            b.head = bones.FirstOrDefault(t => t.name.ToLowerInvariant().StartsWith("head")) ?? bones.FirstOrDefault(t => t.name.ToLowerInvariant().Contains("head"));
            b.wingL = Wing(bones, true); b.wingR = Wing(bones, false);
            b.tipL = Tip(b.wingL); b.tipR = Tip(b.wingR);
            b.neck = bones.FirstOrDefault(t => t.name.ToLowerInvariant().Contains("neck"));
            b.root.transform.position = Vector3.zero; b.root.transform.rotation = Quaternion.identity; b.root.transform.localScale = Vector3.one;
            if (idle != null) idle.SampleAnimation(b.root, 0f);
            float top = b.head != null ? b.head.position.y : skin.bounds.max.y;
            b.restHeight = Mathf.Max(0.05f, top);
            LoggerInstance.Msg("Spriggull Form: " + name + " is a Spriggull now" + (b.local ? " (you)" : "") +
                               " - wings: " + (b.wingL != null ? b.wingL.name : "none") + " / " + (b.wingR != null ? b.wingR.name : "none"));
            return b;
        }

        static GameObject Copy(Transform src, Transform parent, Dictionary<Transform, Transform> map)
        {
            var go = new GameObject(src.name);
            var t = go.transform;
            if (parent != null) t.SetParent(parent, false);
            t.localPosition = src.localPosition; t.localRotation = src.localRotation; t.localScale = src.localScale;
            map[src] = t;
            foreach (Transform ch in src) Copy(ch, t, map);
            return go;
        }

        // the top bone of each wing: a bone whose name says wing (or clavicle/shoulder) and left/right
        static Transform Wing(Transform[] bones, bool left)
        {
            Func<string, bool> side = n => left
                ? (n.Contains("_l_") || n.EndsWith("_l") || n.Contains("left") || n.Contains(".l") || n.Contains("_l_jnt") || n.Contains("l_wing"))
                : (n.Contains("_r_") || n.EndsWith("_r") || n.Contains("right") || n.Contains(".r") || n.Contains("_r_jnt") || n.Contains("r_wing"));
            foreach (var key in new[] { "wing", "clavicle", "shoulder", "arm" })
            {
                var c = bones.Where(t => { var n = t.name.ToLowerInvariant(); return n.Contains(key) && side(n); }).ToList();
                if (c.Count == 0) continue;
                // the one nearest the body (fewest parents)
                return c.OrderBy(t => Depth(t)).First();
            }
            return null;
        }
        static int Depth(Transform t) { int d = 0; for (; t != null; t = t.parent) d++; return d; }
        static Transform Tip(Transform w)
        {
            if (w == null) return null;
            Transform best = w; int bd = 0;
            foreach (var t in w.GetComponentsInChildren<Transform>(true)) { int d = Depth(t); if (d > bd) { bd = d; best = t; } }
            return best == w ? null : best;
        }

        // hide the player's own body: every renderer under them that belongs to the player itself (held items and
        // docked tools are their own network objects, so they stay), except the name above their head
        static Type entityType, characterType; static bool entityLooked;
        static PropertyInfo charHead;

        // the body you see is a separate "PlayerCharacter" object; find the one whose head is this player's head
        Component BodyOf(Bird b)
        {
            if (b.body != null) return b.body;
            if (characterType == null) return null;
            var headT = Get(pHead, b.player) as Transform;
            if (headT == null) return null;
            Component best = null; float bestD = 1.5f;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(characterType))
            {
                var c = o as Component; if (c == null) continue;
                var h = Get(charHead, c) as Transform;
                Vector3 hp = h != null ? h.position : c.transform.position;
                float d = h == headT ? 0f : Vector3.Distance(hp, headT.position);
                if (d < bestD) { bestD = d; best = c; }
            }
            b.body = best;
            return best;
        }

        void HideBody(Bird b)
        {
            if (!entityLooked)
            {
                entityLooked = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (entityType == null) entityType = asm.GetType("Alta.Networking.NetworkEntity");
                    if (characterType == null) characterType = asm.GetType("Alta.Character.PlayerCharacter");
                }
                if (characterType != null) charHead = characterType.GetProperty("Head", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            }
            // only the body object - the player object also holds the bubble menu, tablet and other game UI
            var body = BodyOf(b);
            int before = b.hidden.Count;
            if (body != null) HideUnder(b, body, !b.firstHideDone);
            if (body != null) b.firstHideDone = true;
            if (!b.reported) { b.reported = true; LoggerInstance.Msg("Spriggull Form: hid " + (b.hidden.Count - before) + " body parts" + (body != null ? " (body: " + body.name + ")" : " (body not found yet)")); }
            else if (body == null) b.reported = false;
        }

        static readonly string[] keepWords = { "wheel", "bubble", "menu", "tablet", "quickaccess", "ui", "canvas", "button", "icon", "pointer", "teleport", "laser" };
        static bool IsGameUI(Transform t, Transform stop)
        {
            for (; t != null && t != stop; t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                foreach (var w in keepWords) if (n == w || n.Contains(w + " ") || n.Contains(" " + w) || n.StartsWith(w) || n.EndsWith(w)) return true;
            }
            return false;
        }

        // first pass: the body, clothes and hands as they are now. Later passes: only new clothes/cosmetics
        // (skinned meshes), so anything the game shows later - bubbles, menus, effects - is left alone.
        void HideUnder(Bird b, Component holder, bool first)
        {
            Component own = entityType != null ? holder.GetComponentInParent(entityType) : null;
            foreach (var r in holder.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled || b.hidden.Contains(r)) continue;
                if (b.root != null && r.transform.IsChildOf(b.root.transform)) continue;
                if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
                if (!first && !(r is SkinnedMeshRenderer)) continue;
                if (IsText(r) || IsGameUI(r.transform, holder.transform.parent)) continue;
                if (entityType != null && own != null)
                {
                    var e = r.GetComponentInParent(entityType);
                    if (e != null && e != own) continue;     // an item the player holds or carries
                }
                r.enabled = false; b.hidden.Add(r);
            }
        }
        static bool IsText(Renderer r)
        {
            foreach (var c in r.GetComponents<Component>()) { if (c == null) continue; var n = c.GetType().Name; if (n.Contains("TextMesh") || n.Contains("TMP_") || n.Contains("Text")) return true; }
            var nm = r.gameObject.name.ToLowerInvariant();
            return nm.Contains("name") || nm.Contains("label");
        }

        void Remove(Bird b)
        {
            if (b.local) wantEyes = -1f;
            if (b.local && b.player != null && b.player.transform.localScale.x != 1f) b.player.transform.localScale = Vector3.one;
            foreach (var r in b.hidden) if (r != null) r.enabled = true;
            b.hidden.Clear();
            if (b.root != null) UnityEngine.Object.Destroy(b.root);
        }

        // ---------------- every frame: follow the player, animate, reach for the hands ----------------
        public override void OnLateUpdate()
        {
            if (Application.isBatchMode || birds.Count == 0) return;
            foreach (var b in birds.Values)
            {
                try { Pose(b); } catch { }
            }
        }

        void Pose(Bird b)
        {
            if (b.player == null || b.root == null) return;
            var headT = Get(pHead, b.player) as Transform;
            object feetO = Get(pFeet, b.player);
            if (headT == null || !(feetO is Vector3)) return;
            Vector3 feet = (Vector3)feetO;

            // walking, standing, jumping, gliding, falling or landing
            float speed = 0f, vy = 0f;
            if (b.hasLast && Time.deltaTime > 0) { var d = feet - b.lastFeet; vy = d.y / Time.deltaTime; d.y = 0; speed = d.magnitude / Time.deltaTime; }
            b.lastFeet = feet; b.hasLast = true;
            b.vy = Mathf.Lerp(b.vy, vy, Mathf.Clamp01(Time.deltaTime * 10f));
            bool airNow = !Grounded(b, feet);
            if (airNow) b.airTime += Time.deltaTime; else { if (b.air && b.airTime > 0.35f) b.landTime = 0f; b.airTime = 0f; }
            b.air = airNow && b.airTime > 0.08f;
            b.walkBlend = Mathf.MoveTowards(b.walkBlend, speed > 0.4f ? 1f : 0f, Time.deltaTime * 4f);
            bool gliding = b.local && JumpGliding();
            AnimationClip clip; float rate = 1f;
            if (b.air && b.vy > 0.6f && flyUp != null) clip = flyUp;                                   // taking off
            else if (b.air && (gliding || b.vy > -3.5f) && glide != null) { clip = glide; rate = 0.6f; } // wings out, gliding down
            else if (b.air && fall != null) clip = fall;                                                // dropping fast
            else if (b.landTime >= 0f && land != null && b.landTime < land.length) { clip = land; b.landTime += Time.deltaTime; }
            else { b.landTime = -1f; clip = b.walkBlend > 0.5f && walk != null ? walk : idle; if (clip == walk) rate = Mathf.Clamp(speed / 1.6f, 0.6f, 2.2f); }
            if (clip != b.lastClip) { b.time = 0f; b.lastClip = clip; }
            b.time += Time.deltaTime * rate;

            // place: feet on the ground, facing where the head faces, head at the player's head height
            Vector3 fwd = headT.forward; fwd.y = 0;
            if (fwd.sqrMagnitude < 0.01f) fwd = b.root.transform.forward;
            var t = b.root.transform;
            float height = Mathf.Max(0.3f, headT.position.y - feet.y);
            float scale = Mathf.Clamp(height / b.restHeight * Mathf.Clamp(size.Value, 0.2f, 3f), 0.2f, 30f);
            // for you, sit the bird a little behind your eyes so its neck isn't in your view
            Vector3 back = b.local ? -fwd.normalized * height * 0.22f : Vector3.zero;
            t.position = feet + back; t.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up); t.localScale = Vector3.one * scale;
            if (clip != null) clip.SampleAnimation(b.root, clip == land ? Mathf.Min(b.time, clip.length) : (clip.length > 0 ? b.time % clip.length : 0f));

            // on the ground the wings reach toward the hands; in the air they flap and glide by themselves
            if (!b.air)
            {
                Reach(b.wingL, b.tipL, Get(pLeft, b.player) as Component);
                Reach(b.wingR, b.tipR, Get(pRight, b.player) as Component);
            }

            // your own head and neck would sit inside your eyes: fold them away for you only (others see them)
            if (b.local) { var hide = b.neck ?? b.head; if (hide != null) hide.localScale = Vector3.one * 0.0001f; }
        }

        // is there ground just under the feet? (ignores the player's own body)
        bool Grounded(Bird b, Vector3 feet)
        {
            foreach (var h in Physics.RaycastAll(feet + Vector3.up * 0.15f, Vector3.down, 0.45f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider == null) continue;
                var tr = h.collider.transform;
                if (tr.IsChildOf(b.player.transform) || (b.body != null && tr.IsChildOf(b.body.transform)) || (b.root != null && tr.IsChildOf(b.root.transform))) continue;
                return true;
            }
            return false;
        }

        // Township Jump says when you're gliding (held A after a jump); found by name so neither mod needs the other
        static FieldInfo glidingField; static bool glidingLooked;
        static bool JumpGliding()
        {
            if (!glidingLooked)
            {
                glidingLooked = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("TownshipJump.Main");
                    if (t != null) { glidingField = t.GetField("Gliding", BindingFlags.Public | BindingFlags.Static); break; }
                }
            }
            try { return glidingField != null && (bool)glidingField.GetValue(null); } catch { return false; }
        }

        static void Reach(Transform wing, Transform tip, Component hand)
        {
            if (wing == null || tip == null || hand == null) return;
            Vector3 from = tip.position - wing.position, to = hand.transform.position - wing.position;
            if (from.sqrMagnitude < 1e-6f || to.sqrMagnitude < 1e-6f) return;
            wing.rotation = Quaternion.FromToRotation(from, to) * wing.rotation;
        }
    }

    [Alta.Console.Module("spriggull", "Spriggull Form: turn players into Spriggulls")]
    public class SpriggullCommands
    {
        [Alta.Console.Command("add", "Make a player a Spriggull for everyone: spriggull add <player name>")]
        public static string Add(string player)
        {
            if (Main.inst == null || string.IsNullOrEmpty(player)) return "Give a player name: spriggull add <name>";
            var l = Main.inst.ServerList();
            if (l.Contains(player, StringComparer.OrdinalIgnoreCase)) return player + " is already a Spriggull";
            l.Add(player.Trim()); Main.inst.SaveServerList(l); Main.Announce(player.Trim());
            return player + " is a Spriggull now";
        }

        [Alta.Console.Command("remove", "Turn a player back from a Spriggull: spriggull remove <player name>")]
        public static string Remove(string player)
        {
            if (Main.inst == null || string.IsNullOrEmpty(player)) return "Give a player name: spriggull remove <name>";
            var l = Main.inst.ServerList();
            int n = l.RemoveAll(x => string.Equals(x, player.Trim(), StringComparison.OrdinalIgnoreCase));
            if (n == 0) return player + " isn't a Spriggull";
            Main.inst.SaveServerList(l); Main.Announce(player.Trim());
            return player + " is back to normal";
        }

        [Alta.Console.Command("list", "Who is a Spriggull")]
        public static string List()
        {
            var l = Main.inst != null ? Main.inst.ServerList() : new List<string>();
            return l.Count == 0 ? "Nobody is a Spriggull" : "Spriggulls: " + string.Join(", ", l.ToArray());
        }
    }
}
