// Township View Distance for A Township Tale (MelonLoader)
//  - see further: camera draw distance, object cut-off distance, detail (LOD) distance and how far the world loads in
//  - pick Normal / Far / Very far / Max from the "View" bubble on the tablet wheel (TabletUILib), or set ViewDistance
//    in MelonPreferences (1 = the game's normal, 4 = four times as far)
//  - further = more to draw, so expect lower fps at the higher settings
//  - SERVER: put this DLL on the server too. The server decides which parts of the world each player gets, and other
//    players only show up when you have the part of the world they're standing in. With this mod on the server,
//    every player also gets the spot each other player is standing in, out to PlayerDistance metres.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(TownshipView.Main), "Township View Distance", "1.1.2", "Griffin")]
[assembly: MelonGame]
[assembly: MelonAdditionalDependencies("TabletUILib")]

namespace TownshipView
{
    public class Main : MelonMod
    {
        MelonPreferences_Entry<float> view;
        MelonPreferences_Entry<bool> world;
        MelonPreferences_Entry<float> playerDistance;
        static Main inst;

        static readonly string[] names = { "Normal", "Far", "Very far", "Max" };
        static readonly float[] values = { 1f, 1.5f, 2.25f, 3.5f };

        public override void OnInitializeMelon()
        {
            var c = MelonPreferences.CreateCategory("TownshipView", "Township View Distance");
            view = c.CreateEntry("ViewDistance", 1.5f, "How far you can see: 1 = game's normal, 1.5 = far, 2.25 = very far, 3.5 = max (up to 4)");
            world = c.CreateEntry("LoadWorldFurther", true, "Also load the world (buildings, trees, creatures) further out. Uses more memory and CPU");
            playerDistance = c.CreateEntry("PlayerDistance", 1500f, "SERVER ONLY: see other players up to this many metres away (0 = game's normal)");
            inst = this;
            if (!Application.isBatchMode)
            {
                try { AddBubble(); }
                catch (Exception e) { LoggerInstance.Warning("Couldn't add the View bubble (is TabletUILib installed?): " + e.GetBaseException().Message); }
            }
            try { PatchPlayerChunks(); }
            catch (Exception e) { LoggerInstance.Warning("far players: " + e.GetBaseException().Message); }
            LoggerInstance.Msg("Township View Distance ready - view distance x" + view.Value.ToString("0.##") + ", change it with the View bubble on your tablet wheel");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void AddBubble()
        {
            var mods = GriffinShared.ModsBubble.Get("Griffin.mods.png");      // shared "Mods" bubble on the wheel
            mods.Bubble("View", "View", b =>
            {
                for (int i = 0; i < names.Length; i++)
                {
                    int k = i;
                    b.Action(names[k], names[k], () => SetPreset(k));
                }
            });
            try { mods.Image("TownshipView.view.png", "View"); } catch { }
        }

        void SetPreset(int i)
        {
            view.Value = values[i];
            MelonPreferences.Save();
            nextApply = 0;
            Say("View distance: " + names[i] + " (x" + values[i].ToString("0.##") + ")");
            LoggerInstance.Msg("View distance set to " + names[i] + " (x" + values[i].ToString("0.##") + ")");
        }

        // ---------------- applying ----------------
        float nextApply;
        Type playerType; PropertyInfo currentProp, cameraProp; bool looked;

        // what the game had before we changed it (re-read whenever the game changes it itself)
        int camId; float baseFar, setFar; float[] baseCull, setCull;
        float baseLod = -1, setLod = -1;
        object streaming; FieldInfo staticRadius, dynamicRadius; float baseStatic = -1, baseDynamic = -1, setStatic, setDynamic;
        PropertyInfo staticMult, dynamicMult; float baseSM = -1, baseDM = -1, setSM, setDM;
        bool loggedBase;

        public override void OnUpdate()
        {
            try { FarPlayersTick(); } catch { }
            if (Application.isBatchMode) return;
            if (Time.unscaledTime < nextApply) return;
            nextApply = Time.unscaledTime + 2f;
            try { Apply(); } catch (Exception e) { LoggerInstance.Warning("view distance: " + e.GetBaseException().Message); nextApply = Time.unscaledTime + 30f; }
        }

        void Look()
        {
            looked = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                if (playerType == null) playerType = asm.GetType("PlayerController");
            if (playerType != null)
            {
                currentProp = playerType.GetProperty("Current", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                cameraProp = playerType.GetProperty("Camera", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            }
        }

        Camera PlayerCamera()
        {
            if (!looked) Look();
            try
            {
                object p = currentProp != null ? currentProp.GetValue(null, null) : null;
                var cam = p != null && cameraProp != null ? cameraProp.GetValue(p, null) as Camera : null;
                if (cam != null) return cam;
            }
            catch { }
            return Camera.main;
        }

        void Apply()
        {
            float m = Mathf.Clamp(view.Value, 0.5f, 4f);

            // 1) the headset camera: how far it draws, and the cut-off distance for ordinary objects
            var cam = PlayerCamera();
            if (cam != null)
            {
                if (cam.GetInstanceID() != camId) { camId = cam.GetInstanceID(); baseCull = null; baseFar = 0; }
                if (baseFar <= 0 || !Mathf.Approximately(cam.farClipPlane, setFar)) baseFar = cam.farClipPlane;    // game changed it
                setFar = baseFar * m;
                if (!Mathf.Approximately(cam.farClipPlane, setFar)) cam.farClipPlane = setFar;

                var cur = cam.layerCullDistances;
                if (baseCull == null || setCull == null || !Same(cur, setCull)) baseCull = (float[])cur.Clone();
                setCull = new float[baseCull.Length];
                for (int i = 0; i < baseCull.Length; i++) setCull[i] = baseCull[i] > 0 ? baseCull[i] * m : 0f;
                if (!Same(cur, setCull)) cam.layerCullDistances = setCull;
            }

            // 2) detail: how far away models stay detailed before switching to simpler versions
            if (baseLod < 0 || !Mathf.Approximately(QualitySettings.lodBias, setLod)) baseLod = QualitySettings.lodBias;
            setLod = baseLod * Mathf.Min(m, 3f);
            if (!Mathf.Approximately(QualitySettings.lodBias, setLod)) QualitySettings.lodBias = setLod;

            // 3) how far the world streams in
            float wm = world.Value ? 1f + (m - 1f) * 0.5f : 1f;
            Streaming(wm);

            if (!loggedBase && cam != null)
            {
                loggedBase = true;
                LoggerInstance.Msg(string.Format("Game's normal: draw distance {0:0} m, object cut-off {1}, detail {2:0.##}, world load radius {3} -> now x{4:0.##}{5}",
                    baseFar, baseCull != null && baseCull.Length > 0 && baseCull[0] > 0 ? baseCull[0].ToString("0") + " m" : "none", baseLod,
                    baseStatic >= 0 ? baseStatic.ToString("0") : "?", m, world.Value ? " (world loading x" + wm.ToString("0.##") + ")" : ""));
            }
        }

        static bool Same(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (!Mathf.Approximately(a[i], b[i])) return false;
            return true;
        }

        bool streamLooked;

        void Streaming(float wm)
        {
            if (!streamLooked)
            {
                streamLooked = true;
                Type t = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) if (t == null) t = asm.GetType("Alta.Caves.StreamingSettings");
                if (t == null) return;
                // singleton: a static Instance somewhere up the class chain, else any loaded copy
                for (var b = t; b != null && streaming == null; b = b.BaseType)
                {
                    var ip = b.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (ip != null) try { streaming = ip.GetValue(null, null); } catch { }
                }
                if (streaming == null) { var all = Resources.FindObjectsOfTypeAll(t); if (all != null && all.Length > 0) streaming = all[0]; }
                if (streaming == null) { streamLooked = false; return; }   // not loaded yet, try again later
                var f = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                staticRadius = t.GetField("staticChunkLoadRadius", f);
                dynamicRadius = t.GetField("dynamicChunkLoadRadius", f);
                staticMult = t.GetProperty("StaticLoadDistanceMultiplier", f);
                dynamicMult = t.GetProperty("DynamicLoadDistanceMultiplier", f);
            }
            if (streaming == null) return;
            ScaleField(staticRadius, ref baseStatic, ref setStatic, wm);
            ScaleField(dynamicRadius, ref baseDynamic, ref setDynamic, wm);
            ScaleProp(staticMult, ref baseSM, ref setSM, wm);
            ScaleProp(dynamicMult, ref baseDM, ref setDM, wm);
        }

        void ScaleField(FieldInfo fi, ref float baseV, ref float setV, float wm)
        {
            if (fi == null || fi.FieldType != typeof(float)) return;
            float cur = (float)fi.GetValue(streaming);
            if (baseV < 0 || !Mathf.Approximately(cur, setV)) baseV = cur;
            setV = baseV * wm;
            if (!Mathf.Approximately(cur, setV)) fi.SetValue(streaming, setV);
        }

        void ScaleProp(PropertyInfo pi, ref float baseV, ref float setV, float wm)
        {
            if (pi == null || pi.PropertyType != typeof(float) || !pi.CanWrite) return;
            float cur = (float)pi.GetValue(streaming, null);
            if (baseV < 0 || !Mathf.Approximately(cur, setV)) baseV = cur;
            setV = baseV * wm;
            if (!Mathf.Approximately(cur, setV)) pi.SetValue(streaming, setV, null);
        }


        // ---------------- far players (runs on the server) ----------------
        // The server works out which chunks of the world each player has. A remote player is only sent to you if
        // you have the chunk they stand in. After the game works out your chunks, add the chunk each other
        // player within PlayerDistance stands in.
        static Type playerNetType, chunkMgrType;
        static PropertyInfo allPlayersProp, posProp, chunkMgrProp, mgrChunkProp;
        static FieldInfo loaderPlayerField;
        static MethodInfo loadFromPosition;
        bool patchedChunks;

        void PatchPlayerChunks()
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (playerNetType == null) { var t = asm.GetType("Player"); if (t != null && t.GetProperty("LoadedChunks", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null) playerNetType = t; }
                if (chunkMgrType == null) chunkMgrType = asm.GetType("PlayerChunkManager");
            }
            if (playerNetType == null || chunkMgrType == null) throw new Exception("game's player chunk code not found");
            var any = BindingFlags.Public | BindingFlags.NonPublic;
            allPlayersProp = playerNetType.GetProperty("AllPlayers", any | BindingFlags.Static);
            posProp = playerNetType.GetProperty("Position", any | BindingFlags.Instance);
            chunkMgrProp = playerNetType.GetProperty("ChunkManager", any | BindingFlags.Instance);
            mgrChunkProp = chunkMgrType.GetProperty("Chunk", any | BindingFlags.Instance);
            foreach (var m in chunkMgrType.GetMethods(any | BindingFlags.Instance))
                if (m.Name == "LoadFromPosition" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Vector3)) loadFromPosition = m;
            if (allPlayersProp == null || posProp == null || chunkMgrProp == null || mgrChunkProp == null) throw new Exception("game's player chunk code changed");

            int n = 0;
            var post = new HarmonyMethod(typeof(Main).GetMethod("AfterChunksToLoad", BindingFlags.Static | BindingFlags.Public));
            foreach (var tn in new[] { "OptimisedChunkLoader", "NormalChunkLoader" })
            {
                var t = AccessTools.TypeByName(tn);
                if (t == null) continue;
                foreach (var m in t.GetMethods(any | BindingFlags.Instance))
                {
                    if (m.Name != "IChunkLoader.GetChunksToLoad") continue;
                    HarmonyInstance.Patch(m, null, post); n++;
                }
                if (loaderPlayerField == null) loaderPlayerField = t.GetField("player", any | BindingFlags.Instance);
            }
            patchedChunks = n > 0;
            if (patchedChunks) LoggerInstance.Msg("Far players ready (does something on the server): other players are sent up to " + playerDistance.Value.ToString("0") + " m away");
        }

        static PropertyInfo isServerProp; static bool serverLooked;
        static bool IsServer()
        {
            if (!serverLooked)
            {
                serverLooked = true;
                var t = AccessTools.TypeByName("NetworkSceneManager");
                if (t != null) isServerProp = t.GetProperty("IsServer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            }
            try { return isServerProp != null && (bool)isServerProp.GetValue(null, null); } catch { return false; }
        }

        static IEnumerable<object> Players()
        {
            var all = allPlayersProp.GetValue(null, null) as System.Collections.IEnumerable;
            if (all == null) yield break;
            foreach (var p in all) if (p != null && !(p is UnityEngine.Object && (UnityEngine.Object)p == null)) yield return p;
        }

        // adds the chunk of every other player in range to the set the game just filled
        public static void AfterChunksToLoad(object __instance, object[] __args)
        {
            try
            {
                if (inst == null || inst.playerDistance.Value <= 0 || loaderPlayerField == null || !IsServer()) return;
                object me = loaderPlayerField.GetValue(__instance);
                if (me == null) return;
                MethodInfo add = null; object set = null;
                foreach (var a in __args)
                {
                    if (a == null || a is UnityEngine.Object) continue;
                    var m = a.GetType().GetMethod("Add");
                    if (m != null && m.GetParameters().Length == 1 && a is System.Collections.IEnumerable) { set = a; add = m; break; }
                }
                if (set == null) return;
                Vector3 mine = (Vector3)posProp.GetValue(me, null);
                float max2 = inst.playerDistance.Value * inst.playerDistance.Value;
                var want = add.GetParameters()[0].ParameterType;
                foreach (var p in Players())
                {
                    if (ReferenceEquals(p, me)) continue;
                    Vector3 theirs = (Vector3)posProp.GetValue(p, null);
                    if ((theirs - mine).sqrMagnitude > max2) continue;
                    object mgr = chunkMgrProp.GetValue(p, null);
                    object chunk = mgr != null ? mgrChunkProp.GetValue(mgr, null) : null;
                    if (chunk == null || !want.IsInstanceOfType(chunk) || (chunk is UnityEngine.Object && (UnityEngine.Object)chunk == null)) continue;
                    add.Invoke(set, new[] { chunk });
                }
            }
            catch { }
        }

        // the game only re-works-out your chunks when YOU change chunk; redo it when someone else moves chunk
        float nextFar;
        readonly Dictionary<object, string> lastSeen = new Dictionary<object, string>();

        void FarPlayersTick()
        {
            if (!patchedChunks || loadFromPosition == null || playerDistance.Value <= 0 || Time.unscaledTime < nextFar) return;
            nextFar = Time.unscaledTime + 3f;
            if (!IsServer()) { nextFar = Time.unscaledTime + 30f; return; }      // players' own game: nothing to do
            var list = new List<object>(Players());
            if (list.Count < 2) return;
            // only the server has other players' chunk managers doing real work
            var chunks = new Dictionary<object, object>();
            foreach (var p in list) { object mgr = chunkMgrProp.GetValue(p, null); chunks[p] = mgr != null ? mgrChunkProp.GetValue(mgr, null) : null; }
            float max2 = playerDistance.Value * playerDistance.Value;
            foreach (var me in list)
            {
                object mgr = chunkMgrProp.GetValue(me, null);
                if (mgr == null || chunks[me] == null) continue;
                Vector3 mine = (Vector3)posProp.GetValue(me, null);
                var sb = new System.Text.StringBuilder();
                foreach (var p in list)
                {
                    if (ReferenceEquals(p, me) || chunks[p] == null) continue;
                    if (((Vector3)posProp.GetValue(p, null) - mine).sqrMagnitude > max2) continue;
                    sb.Append(((UnityEngine.Object)chunks[p]).GetInstanceID()).Append(',');
                }
                string sig = sb.ToString();
                string old;
                if (lastSeen.TryGetValue(me, out old) && old == sig) continue;
                lastSeen[me] = sig;
                if (old == null && sig.Length == 0) continue;
                try { loadFromPosition.Invoke(mgr, new object[] { mine }); } catch { }
            }
            if (lastSeen.Count > list.Count * 2 + 10) lastSeen.Clear();
        }

        // small message in front of you, using the game's own message display
        void Say(string text)
        {
            try
            {
                if (!looked) Look();
                object p = currentProp != null ? currentProp.GetValue(null, null) : null;
                if (p == null) return;
                var mdp = playerType.GetProperty("MessageDisplay", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                object md = mdp != null ? mdp.GetValue(p, null) : null;
                if (md == null) return;
                foreach (var mi in md.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (mi.Name != "Display") continue;
                    var ps = mi.GetParameters();
                    if (ps.Length == 3 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(float))
                    {
                        object third = ps[2].ParameterType.IsEnum ? Enum.ToObject(ps[2].ParameterType, 2) : (object)2;
                        mi.Invoke(md, new object[] { text, 2f, third });
                        return;
                    }
                }
            }
            catch { }
        }
    }
}
