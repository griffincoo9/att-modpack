// The Hingeblade: a two-handed weapon (model "Switch Axe" by KarlamArt3D, CC BY-NC 4.0) with two forms.
//   Axe form   - heavy swings. Every solid hit on a creature stores Heat in the vial.
//   Blade form - the blade flips up out of the haft. Hits spend Heat and strike harder while there is Heat.
//   Trigger tap         - fold or unfold. Catching something with the fold counts as a hit too.
//   Hold trigger (blade) - with enough Heat, the vial flares and a Heat Burst goes off at the blade's tip.
// Spawn one with:  spawn <player> Hingeblade
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Alta.Networking;
using Alta.Utilities;
using Alta.Inventory;
using SyncLib.Items;
using UnityEngine;

namespace TownshipHunts
{
    // One switching weapon: its model, animation, shape and grips. Both the Hingeblade and the Twinedge use this.
    public sealed class WeaponArt
    {
        public string SpawnName, Resource, Credit;
        public NetworkPrefab Prefab;
        public Vector3 ForeGrip, SwordEnd, AxeTipLocal;
        public float Mass = 6f;
        public Vector3 HaftC, HaftS, HeadC, HeadS, BladeC, BladeS, FrameC, FrameS;
        public Vector3[] EdgeAt = new Vector3[0]; public Vector3[] EdgeFacing = new Vector3[0]; public float EdgeLength = 0.46f;
        public System.Type Component;
        GameObject staging; bool done;

        public readonly Dictionary<string, Mesh> Parts = new Dictionary<string, Mesh>();
        public Material Mat;
        public readonly Dictionary<string, HingebladeArt.Clip> Clips = new Dictionary<string, HingebladeArt.Clip>();
        // parts whose shape changes during a switch (a bending handle): clip -> part -> frames of vertices
        public readonly Dictionary<string, Dictionary<string, Vector3[][]>> Shapes = new Dictionary<string, Dictionary<string, Vector3[][]>>();

        public static readonly WeaponArt Hinge = new WeaponArt
        {
            SpawnName = "Hingeblade", Resource = "TownshipHunts.hingeblade.bin", Component = typeof(Hingeblade),
            ForeGrip = new Vector3(0f, 0f, 0.33f), SwordEnd = new Vector3(0f, 0.072f, 0.548f), AxeTipLocal = new Vector3(0f, 0f, 1.45f),
            HaftC = new Vector3(0f, 0.014f, 0.65f), HaftS = new Vector3(0.07f, 0.14f, 1.37f),
            HeadC = new Vector3(0f, -0.014f, 1.376f), HeadS = new Vector3(0.086f, 0.476f, 0.49f),
            BladeC = new Vector3(0f, 0.076f, 1.037f), BladeS = new Vector3(0.043f, 0.159f, 1.01f),
            EdgeAt = new[] { new Vector3(0f, 0.2f, 1.14f), new Vector3(0f, -0.23f, 1.14f) }, EdgeFacing = new[] { Vector3.up, Vector3.down },
        };

        // "Infected creature Switch Axe" by Xuan_0408 (CC BY 4.0), with its own switching animation (sculpt/bake3.py).
        public static readonly WeaponArt Twin = new WeaponArt
        {
            SpawnName = "Twinedge", Resource = "TownshipHunts.twinedge.bin", Component = typeof(Twinedge), Mass = 6f,
            ForeGrip = new Vector3(0f, -0.06f, 0.3f), SwordEnd = new Vector3(0.1f, 0.4f, 1.9f), AxeTipLocal = new Vector3(0f, 0f, 1.2f),
            HaftC = new Vector3(0f, -0.06f, 0.33f), HaftS = new Vector3(0.08f, 0.12f, 0.85f),
            HeadC = new Vector3(0.04f, 0.056f, 0.934f), HeadS = new Vector3(0.168f, 0.473f, 0.76f),
            BladeC = new Vector3(0.1f, 0.262f, 1.269f), BladeS = new Vector3(0.1f, 0.624f, 1.413f),
            EdgeAt = new[] { new Vector3(0f, 0.3f, 0.85f), new Vector3(0f, -0.3f, 0.85f) }, EdgeFacing = new[] { Vector3.up, Vector3.down }, EdgeLength = 0.4f,
        };

        public static readonly WeaponArt[] All = { Hinge, Twin };

        public void Load()
        {
            if (Parts.Count > 0) return;
            using (var s = typeof(WeaponArt).Assembly.GetManifestResourceStream(Resource))
            using (var r = new BinaryReader(s))
            {
                if (new string(r.ReadChars(4)) != "HBL2") throw new Exception("bad " + Resource);
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++)
                {
                    string name = new string(r.ReadChars(r.ReadInt32()));
                    int nv = r.ReadInt32(), ni = r.ReadInt32();
                    var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var uv = new Vector2[nv];
                    for (int k = 0; k < nv; k++)
                    {
                        pos[k] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        nrm[k] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        uv[k] = new Vector2(r.ReadSingle(), r.ReadSingle());
                    }
                    var idx = new int[ni];
                    for (int k = 0; k < ni; k++) idx[k] = r.ReadInt32();
                    var m = new Mesh { name = SpawnName + " " + name };
                    if (nv > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                    m.vertices = pos; m.normals = nrm; m.uv = uv; m.triangles = idx;
                    m.RecalculateBounds();
                    Parts[name] = m;
                }
                var png = r.ReadBytes(r.ReadInt32());
                var tex = new Texture2D(2, 2, TextureFormat.RGB24, true) { name = SpawnName + " paint", wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
                ImageConversion.LoadImage(tex, png);
                var sh = Shader.Find("Township Tale/Cheap/SimpleStandard") ?? Shader.Find("Standard");
                Mat = new Material(sh) { name = SpawnName, mainTexture = tex, color = Color.white };
                if (Mat.HasProperty("_Glossiness")) Mat.SetFloat("_Glossiness", 0.35f);
                if (Mat.HasProperty("_Metallic")) Mat.SetFloat("_Metallic", 0.3f);
                int nc = r.ReadInt32();
                for (int c = 0; c < nc; c++)
                {
                    string cn = new string(r.ReadChars(r.ReadInt32()));
                    var clip = new HingebladeArt.Clip { Length = r.ReadSingle(), Frames = r.ReadInt32() };
                    int np = r.ReadInt32();
                    for (int q = 0; q < np; q++)
                    {
                        string pn = new string(r.ReadChars(r.ReadInt32()));
                        var ps = new Vector3[clip.Frames]; var rs = new Quaternion[clip.Frames];
                        for (int f = 0; f < clip.Frames; f++)
                        {
                            ps[f] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                            rs[f] = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        }
                        clip.Pos[pn] = ps; clip.Rot[pn] = rs;
                    }
                    Clips[cn] = clip;
                }
                if (s.Position < s.Length)
                {
                    int nvc = r.ReadInt32();
                    for (int c = 0; c < nvc; c++)
                    {
                        string cn = new string(r.ReadChars(r.ReadInt32()));
                        var parts = new Dictionary<string, Vector3[][]>();
                        int np = r.ReadInt32();
                        for (int q = 0; q < np; q++)
                        {
                            string pn = new string(r.ReadChars(r.ReadInt32()));
                            int nf = r.ReadInt32(), nv = r.ReadInt32();
                            var frames = new Vector3[nf][];
                            for (int f = 0; f < nf; f++)
                            {
                                var vs = new Vector3[nv];
                                for (int k = 0; k < nv; k++) vs[k] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                                frames[f] = vs;
                            }
                            parts[pn] = frames;
                        }
                        Shapes[cn] = parts;
                    }
                }
            }
        }

        public void Dress(GameObject root)
        {
            Load();
            if (root.transform.Find("Hingeblade look") != null) return;
            var look = new GameObject("Hingeblade look").transform;
            look.SetParent(root.transform, false);
            foreach (var kv in Parts)
            {
                var go = new GameObject(kv.Key);
                go.transform.SetParent(look, false);
                go.AddComponent<MeshFilter>().sharedMesh = kv.Value;
                go.AddComponent<MeshRenderer>().sharedMaterial = Mat;
            }
        }

        public void Register()
        {
            if (done) return;
            done = true;
            try
            {
                staging = new GameObject("Township Hunts templates " + SpawnName);
                staging.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(staging);
                var go = new GameObject(SpawnName);
                go.transform.SetParent(staging.transform, false);
                Dress(go);
                // physical shape: the haft on the item, the axe head and blade on their own moving parts
                Box(go, "Haft", HaftC, HaftS);
                Box(go.transform.Find("Hingeblade look/Axe_Head").gameObject, "Axe head", HeadC, HeadS);
                Box(go.transform.Find("Hingeblade look/Sword").gameObject, "Blade", BladeC, BladeS);
                var frame = go.transform.Find("Hingeblade look/Head");
                if (frame != null && FrameS != Vector3.zero) Box(frame.gameObject, "Frame", FrameC, FrameS);
                // the axe head chops trees through the game's own impact system, like the game's felling axes
                var tool = go.AddComponent<ATT_Workshop_Utilities.ImpactTool>();
                tool.damage = 1.5f; tool.dualHandedMultiplier = 1.3f; tool.singleHandedMultiplier = 0.7f;
                tool.lengthAxis = Vector3.forward; tool.ProvidesExperience = true; tool.timeToSelfHit = 1.5f;
                var head = go.transform.Find("Hingeblade look/Axe_Head");
                for (int i = 0; i < EdgeAt.Length; i++) Edge(head, "Edge " + i, EdgeAt[i], EdgeFacing[i], EdgeLength);
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = Mass; rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                var item = go.AddComponent<ATT_Workshop_Utilities.Item>();
                item.StoreScale = Vector3.one * 0.25f;
                item.weight = Mass; item.size = 5; item.dockedStackSize = 1;
                var pickup = go.AddComponent<ATT_Workshop_Utilities.Pickup>();
                pickup.isTightGrab = true; pickup.isCumbersome = false; pickup.isSwingable = true;
                pickup.interactionAllowance = (ATT_Workshop_Utilities.MultipleInteractionAllowance)1;
                Grip(go, "Grip", Vector3.zero);
                Grip(go, "Fore grip", ForeGrip);
                go.AddComponent(Component);
                Prefab = Main.Instance.RegisterCustomPrefab(go, SpawnName, Component);
                if (Prefab == null) { Main.Log.Warning(SpawnName + " wasn't registered; check the SyncLib log."); return; }
                if (Prefab.RegisterCustomItem() == null) Main.Log.Warning(SpawnName + ": SyncLib couldn't make it an inventory item.");
                Prefab.SaveMode = 0;
                Main.Log.Msg(SpawnName + " ready (item #" + Prefab.Hash + "). Spawn one with:  spawn <player> " + SpawnName);
            }
            catch (Exception ex) { Main.Log.Error(SpawnName + " registration failed: " + ex); }
        }

        // one cutting edge: runs along the haft (its up), faces outwards (its forward)
        static void Edge(Transform head, string name, Vector3 at, Vector3 facing, float length)
        {
            var e = new GameObject(name);
            e.transform.SetParent(head, false);
            e.transform.localPosition = at;
            e.transform.localRotation = Quaternion.LookRotation(facing, Vector3.forward);
            var box = e.AddComponent<BoxCollider>(); box.center = new Vector3(0f, length * 0.48f, -0.03f); box.size = new Vector3(0.05f, length, 0.08f);
            e.AddComponent<ATT_Workshop_Utilities.ImpactorMap>();
            var imp = e.AddComponent<ATT_Workshop_Utilities.Impactor>();
            imp.ImpactorValues = global::Enums.ImpactorValues.AxeHeadFelling_0_Slash1;
            imp.ImpactorSettings = global::Enums.ImpactorSettings.AxeHead_0_FrontBlade;
        }

        static GameObject Box(GameObject go, string name, Vector3 c, Vector3 size)
        {
            var b = new GameObject(name);
            b.transform.SetParent(go.transform, false);
            b.transform.localPosition = c;
            b.AddComponent<BoxCollider>().size = size;
            return b;
        }

        static void Grip(GameObject go, string name, Vector3 at)
        {
            var g = new GameObject(name);
            g.transform.SetParent(go.transform, false);
            g.transform.localPosition = at;
            g.AddComponent<ATT_Workshop_Utilities.GrabPoint>().rotationMode = (ATT_Workshop_Utilities.RotationMode)1;
        }
    }

    public static class HingebladeArt
    {
        public sealed class Clip { public float Length; public int Frames; public Dictionary<string, Vector3[]> Pos = new Dictionary<string, Vector3[]>(); public Dictionary<string, Quaternion[]> Rot = new Dictionary<string, Quaternion[]>(); }
        public static NetworkPrefab Prefab => WeaponArt.Hinge.Prefab;
        public static void Hook() { NetworkPrefabRegistry.RegisterPrefabs += () => { foreach (var w in WeaponArt.All) w.Register(); }; }
    }

    // The second switching weapon, built on the Hingeblade's workings.
    public class Twinedge : Hingeblade
    {
        protected override WeaponArt Art => WeaponArt.Twin;
    }

    public class Hingeblade : MonoBehaviour
    {
        protected virtual WeaponArt Art => WeaponArt.Hinge;
        public const float MaxHeat = 100f, HeatPerAxeHit = 12f, HeatPerBladeHit = 7f, BurstMin = 40f;

        public bool Blade { get; private set; }
        public float Heat { get; private set; }

        Pickup pickup; Interactor holder; GeneralDelegates.BoolUpdater block;
        Transform sword, axeHead, vial; Renderer vialRend; Light vialLight;
        float clipT = 1f; string clipName = "close";  // the model's own transform animation
        float switchAt = -9f, downAt = -1f, lastHit, burstCharge;
        bool wasPulled, bursting;
        uint entityId;
        HingeVoice voice; bool moving; Dictionary<string, Transform> lookParts;
        readonly Dictionary<string, Mesh> ownMeshes = new Dictionary<string, Mesh>(); readonly Dictionary<string, Vector3[]> shapeBuf = new Dictionary<string, Vector3[]>(); string shapedClip; float shapedT = -1f; Vector3 lastSwordPos, lastTip;
        static readonly Dictionary<uint, Hingeblade> byEntity = new Dictionary<uint, Hingeblade>();

        void Init()
        {
            if (pickup != null) return;
            Art.Dress(gameObject);
            pickup = GetComponent<Pickup>();
            sword = transform.Find("Hingeblade look/Sword");
            axeHead = transform.Find("Hingeblade look/Axe_Head");
            vial = transform.Find("Hingeblade look/Vial");
            if (vial != null)
            {
                vialRend = vial.GetComponent<Renderer>();
                var sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (vialRend != null && sh != null) vialRend.material = new Material(sh) { color = new Color(0.45f, 0.25f, 0.12f) };
                vialLight = vial.gameObject.AddComponent<Light>();
                vialLight.type = LightType.Point; vialLight.color = new Color(1f, 0.5f, 0.15f); vialLight.range = 1.5f; vialLight.intensity = 0f; vialLight.shadows = LightShadows.None;
            }
            if (!Main.Server) voice = new HingeVoice(gameObject);
        }

        void Start()
        {
            Init();
            var ne = GetComponentInParent<NetworkEntity>();
            if (ne != null) { entityId = ne.Identifier; byEntity[entityId] = this; }
        }

        void OnDestroy() { foreach (var m in ownMeshes.Values) if (m != null) Destroy(m); if (voice != null) voice.Stop(); if (entityId != 0 && byEntity.TryGetValue(entityId, out var h) && h == this) byEntity.Remove(entityId); }

        // another player switched theirs
        public static void SetRemoteForm(uint id, bool blade)
        {
            if (byEntity.TryGetValue(id, out var h) && h != null && h.holder == null) { if (h.Blade != blade) { h.switchAt = Time.time; if (h.voice != null) h.voice.Play(HingeSynth.Unlatch, 0.7f, 1f); } h.Blade = blade; }
        }

        void Update()
        {
            if (Main.Server) { clipName = Blade ? "open" : "close"; clipT = 1f; Pose(); Edges(); return; }
            Init();
            var h = Hand();
            if (h != holder) SetHolder(h);
            float now = Time.time;

            if (holder != null)
            {
                bool pulled = false;
                try { pulled = holder.Input != null && holder.Input.RawInput != null && holder.Input.RawInput.GrabAssist != null && holder.Input.RawInput.GrabAssist.State; } catch { }
                if (pulled && !wasPulled) downAt = now;
                // holding in blade form with Heat: build a burst
                if (pulled && Blade && Heat >= BurstMin && now - downAt > 0.25f && !bursting)
                {
                    burstCharge = Mathf.Clamp01((now - downAt - 0.25f) / 1.0f);
                    Haptic(0.1f + burstCharge * 0.5f, 0.03f);
                    if (burstCharge >= 1f) Burst();
                }
                if (!pulled && wasPulled)
                {
                    if (now - downAt < 0.3f) Switch();
                    burstCharge = 0f; bursting = false;
                }
                wasPulled = pulled;
            }
            else { wasPulled = false; burstCharge = 0f; }

            Play();
            Pose();
            Sounds();
            Edges();
            OnBack();

            // vial: dull when empty, glowing ember when full, flaring while a burst builds
            float k = Heat / MaxHeat;
            if (vialRend != null) vialRend.material.color = Color.Lerp(new Color(0.45f, 0.25f, 0.12f), new Color(1f, 0.62f, 0.2f), k) * (1f + burstCharge * 0.6f + (k >= 1f ? Mathf.Sin(now * 8f) * 0.1f : 0f));
            if (vialLight != null) vialLight.intensity = k * 1.2f + burstCharge * 3f;
        }

        // On the back: handle up over the right shoulder, blade down towards the left hip, lying flat on the back.
        Alta.Inventory.PickupDock backDock; Vector3 backPos; Quaternion backRot;
        void OnBack()
        {
            Alta.Inventory.PickupDock dock = null;
            try { dock = pickup != null ? pickup.Dock : null; } catch { }
            bool onBack = dock != null && dock.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0 && dock.PlayerController != null;
            if (!onBack) { backDock = null; return; }
            var parent = transform.parent;
            if (parent == null) return;
            if (dock != backDock)
            {
                backDock = dock;
                var pc = dock.PlayerController;
                var head = pc.Head != null ? pc.Head : pc.transform;
                var fwd = head.forward; fwd.y = 0f; if (fwd.sqrMagnitude < 0.01f) fwd = pc.transform.forward; fwd.Normalize();
                var up = Vector3.up; var right = Vector3.Cross(up, fwd);
                var slot = dock.SnapPoint != null ? dock.SnapPoint.position : dock.transform.position;
                // the grip end sits up behind the right shoulder; the length runs down across the back to the left hip
                var grip = slot + up * 0.42f + right * 0.24f - fwd * 0.08f;
                var along = (-up * 0.8f - right * 0.6f - fwd * 0.05f).normalized;
                var edgeUp = Vector3.Cross(along, fwd).normalized;   // flat of the head against the back
                var worldRot = Quaternion.LookRotation(along, edgeUp);
                backPos = parent.InverseTransformPoint(grip);
                backRot = Quaternion.Inverse(parent.rotation) * worldRot;
            }
            transform.localPosition = backPos;
            transform.localRotation = backRot;
        }

        Behaviour[] edgeImpactors;
        void Edges()
        {
            if (edgeImpactors == null && axeHead != null)
            {
                var list = new List<Behaviour>();
                foreach (var b in axeHead.GetComponentsInChildren<Behaviour>(true))
                    if (b != null && b.GetType().FullName == "Alta.Impact.Impactor") list.Add(b);
                edgeImpactors = list.ToArray();
            }
            if (edgeImpactors == null) return;
            bool on = !Blade && clipT >= 1f;   // only once the axe head is locked at the top
            foreach (var b in edgeImpactors) if (b != null && b.enabled != on) b.enabled = on;
        }

        void Sounds()
        {
            if (voice == null) return;
            float dt = Mathf.Max(Time.deltaTime, 0.001f);
            if (sword != null)
            {
                var sp = sword.localPosition; float partSpeed = (sp - lastSwordPos).magnitude / dt; lastSwordPos = sp;
                if (clipT < 1f) { moving = true; voice.Mechanism(Mathf.Max(partSpeed, 0.3f)); }
                else if (moving) { moving = false; voice.Play(Blade ? HingeSynth.ClunkBlade : HingeSynth.ClunkAxe, 0.9f, 1f); }
            }
            var tip = sword != null && Blade ? sword.TransformPoint(Art.SwordEnd) : transform.TransformPoint(Art.AxeTipLocal);
            float tipSpeed = (tip - lastTip).magnitude / dt; lastTip = tip;
            if (holder != null && tipSpeed < 40f) voice.Swing(tipSpeed, Blade);
            voice.Loops(holder != null ? burstCharge : 0f, Heat / MaxHeat);
        }

        // plays the right half of the model's animation for the form it's going to
        void Play()
        {
            string want = Blade ? "open" : "close";
            HingebladeArt.Clip c;
            if (!Art.Clips.TryGetValue(want, out c)) return;
            if (want != clipName) { clipT = clipT < 1f ? 1f - clipT : 0f; clipName = want; }  // reverse partway through if switched again
            clipT = Mathf.Min(1f, clipT + Time.deltaTime / c.Length);
        }

        void Pose()
        {
            HingebladeArt.Clip c;
            if (!Art.Clips.TryGetValue(clipName, out c)) return;
            float f = clipT * (c.Frames - 1); int i = Mathf.Clamp((int)f, 0, c.Frames - 1), j = Mathf.Min(i + 1, c.Frames - 1); float k = f - i;
            if (lookParts == null)
            {
                lookParts = new Dictionary<string, Transform>();
                var look = transform.Find("Hingeblade look");
                if (look != null) foreach (Transform t in look) lookParts[t.name] = t;
            }
            foreach (var part in c.Pos.Keys)
            {
                Transform t;
                if (lookParts.TryGetValue(part, out t)) Apply(t, c, part, i, j, k);
            }
            Dictionary<string, Vector3[][]> shapes;
            if (Art.Shapes.TryGetValue(clipName, out shapes) && (clipName != shapedClip || clipT != shapedT))
            {
                shapedClip = clipName; shapedT = clipT;
                foreach (var kv in shapes)
                {
                    Transform t; if (!lookParts.TryGetValue(kv.Key, out t)) continue;
                    var mf = t.GetComponent<MeshFilter>(); if (mf == null) continue;
                    Mesh own;
                    if (!ownMeshes.TryGetValue(kv.Key, out own)) { own = Instantiate(mf.sharedMesh); own.MarkDynamic(); mf.sharedMesh = own; ownMeshes[kv.Key] = own; }
                    var fr = kv.Value; float ff = clipT * (fr.Length - 1); int a = Mathf.Clamp((int)ff, 0, fr.Length - 1), b2 = Mathf.Min(a + 1, fr.Length - 1); float w = ff - a;
                    Vector3[] buf;
                    if (!shapeBuf.TryGetValue(kv.Key, out buf) || buf.Length != fr[a].Length) { buf = new Vector3[fr[a].Length]; shapeBuf[kv.Key] = buf; }
                    var A = fr[a]; var B = fr[b2];
                    for (int v = 0; v < buf.Length; v++) buf[v] = Vector3.LerpUnclamped(A[v], B[v], w);
                    own.vertices = buf; own.RecalculateBounds();
                }
            }
        }

        static void Apply(Transform t, HingebladeArt.Clip c, string part, int i, int j, float k)
        {
            Vector3[] p; Quaternion[] q;
            if (t == null || !c.Pos.TryGetValue(part, out p) || !c.Rot.TryGetValue(part, out q)) return;
            t.localPosition = Vector3.Lerp(p[i], p[j], k);
            t.localRotation = Quaternion.Slerp(q[i], q[j], k);
        }

        void Switch()
        {
            Blade = !Blade;
            switchAt = Time.time;
            if (voice != null) voice.Play(HingeSynth.Unlatch, 0.8f, Blade ? 1.1f : 0.9f);
            Haptic(0.5f, 0.08f);
            if (entityId != 0) ClientHalf.SendForm(entityId, Blade);
        }

        void Burst()
        {
            bursting = true; burstCharge = 0f;
            var tip = sword != null ? sword.TransformPoint(Art.SwordEnd) : transform.TransformPoint(Art.SwordEnd);
            ClientHalf.SendBurst(tip, Heat);
            BurstFx.Play(tip, Heat / MaxHeat);
            Heat = 0f;
            Haptic(1f, 0.25f);
            Blade = false; switchAt = Time.time; // the blade snaps back into the haft after a burst
            if (entityId != 0) ClientHalf.SendForm(entityId, false);
        }

        // How much harder this swing hits, and what it does to the Heat. Called once per hit on a creature.
        public float Strike()
        {
            float now = Time.time;
            if (now - lastHit < 0.25f) return 0f;
            lastHit = now;
            float mult; float before = Heat;
            if (!Blade) { mult = 1.1f; Heat = Mathf.Min(MaxHeat, Heat + HeatPerAxeHit); }
            else if (Heat > 0f) { mult = 1.4f; Heat = Mathf.Max(0f, Heat - HeatPerBladeHit); }
            else mult = 0.8f;
            if (voice != null)
            {
                voice.Play(!Blade ? HingeSynth.AxeHit : before > 0f ? HingeSynth.BladeHit : HingeSynth.DullHit, 1f, 1f);
                if (!Blade && Heat > before) voice.Play(Heat >= MaxHeat ? HingeSynth.Full : HingeSynth.Fill, 0.6f, 0.8f + 0.6f * Heat / MaxHeat);
                if (Blade && before > 0f && Heat <= 0f) voice.Play(HingeSynth.EmptyClink, 0.7f, 1f);
            }
            if (clipT < 1f && now - switchAt < 2.5f) mult *= 1.25f; // caught it while the blade or axe head was moving
            Haptic(0.35f, 0.05f);
            return mult;
        }

        public bool HeldLocally { get { return holder != null; } }

        // ---- hitting ordinary game creatures ----
        void OnCollisionEnter(Collision c)
        {
            if (holder == null || c.collider == null) return;
            if (c.relativeVelocity.magnitude < 3f) return;
            var target = Target(c.collider);
            if (target == null) return;
            var ne = target.GetComponentInParent<NetworkEntity>();
            if (ne == null) return;
            bool wasBlade = Blade;
            float mult = Strike();
            if (mult > 0f && wasBlade) ClientHalf.SendStrike(ne.Identifier, c.relativeVelocity.magnitude, mult);
        }

        // Emberwyrm's hitboxes are triggers; they report the damage, this adds the Heat
        void OnTriggerEnter(Collider other)
        {
            if (holder == null || other == null) return;
            var mb = other.GetComponent<MonoBehaviour>();
            if (mb != null && mb.GetType().FullName == "Emberwyrm.Hitbox") Strike();
        }

        static HealthObject Target(Collider col)
        {
            if (col.GetComponentInParent<PlayerController>() != null) return null;
            var det = col.GetComponentInParent<Alta.Impact.ImpactDetector>();
            var h = det != null ? det.HealthTarget : col.GetComponentInParent<HealthObject>();
            if (h == null || h is PlayerHealth) return null;
            return h;
        }

        // ---- the hand on it ----
        Interactor Hand()
        {
            var list = pickup != null ? pickup.Interactors : null;
            if (list == null) return null;
            Interactor best = null; float bd = float.MaxValue;
            foreach (var it in list)
            {
                if (it == null || !it.IsLocal || it.Controller == null || it.Input == null) continue;
                var p = it.InteractionPoint != null ? it.InteractionPoint : it.transform;
                float d = (p.position - transform.position).sqrMagnitude; // the hand nearest the bottom grip works the trigger
                if (d < bd) { bd = d; best = it; }
            }
            return best;
        }

        void SetHolder(Interactor h)
        {
            if (block == null) block = new GeneralDelegates.BoolUpdater(BlockAssist);
            try { if (holder != null) holder.GetGrabAssistBlock -= block; } catch { }
            holder = h; wasPulled = true;
            try { if (holder != null) holder.GetGrabAssistBlock += block; } catch { }
        }

        void BlockAssist(ref bool value) { value = true; }

        void Haptic(float strength, float secs)
        {
            try { if (holder != null && holder.Controller != null) holder.Controller.TriggerHaptic(strength, secs, 80f); } catch { }
        }

        // a short metal clank, made here so it needs no sound files
        static AudioClip clank;
        void Clank(float pitch)
        {
            if (clank == null)
            {
                int rate = 22050, n = rate / 4;
                var d = new float[n]; var rnd = new System.Random(7);
                for (int i = 0; i < n; i++)
                {
                    float t = (float)i / rate, env = Mathf.Exp(-t * 18f);
                    d[i] = env * (0.45f * Mathf.Sin(t * 2f * Mathf.PI * 820f) + 0.3f * Mathf.Sin(t * 2f * Mathf.PI * 1370f) + 0.25f * Mathf.Sin(t * 2f * Mathf.PI * 2310f))
                         + Mathf.Exp(-t * 90f) * ((float)rnd.NextDouble() - 0.5f) * 0.8f;
                }
                clank = AudioClip.Create("Hingeblade clank", n, 1, rate, false);
                clank.SetData(d, 0);
            }
            var src = GetComponent<AudioSource>() ?? gameObject.AddComponent<AudioSource>();
            src.spatialBlend = 1f; src.pitch = pitch; src.volume = 0.8f; src.maxDistance = 25f;
            src.PlayOneShot(clank);
        }
    }

    // Ember sparks and a flash where a Heat Burst goes off (seen by everyone).
    public sealed class BurstFx : MonoBehaviour
    {
        readonly List<Transform> sparks = new List<Transform>(); readonly List<Vector3> vel = new List<Vector3>();
        float born; Light flash; HingeVoice voice;
        static Material glow;
        void OnDestroy() { if (voice != null) voice.Stop(); }

        public static void Play(Vector3 at, float power)
        {
            var go = new GameObject("Heat Burst");
            go.transform.position = at;
            go.AddComponent<BurstFx>().Make(Mathf.Clamp01(power));
        }

        void Make(float power)
        {
            born = Time.time;
            if (glow == null) glow = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color")) { color = new Color(1f, 0.6f, 0.2f) };
            flash = gameObject.AddComponent<Light>();
            flash.type = LightType.Point; flash.color = new Color(1f, 0.55f, 0.2f); flash.range = 6f + 6f * power; flash.intensity = 6f; flash.shadows = LightShadows.None;
            var rnd = new System.Random();
            int n = 14 + (int)(power * 16);
            for (int i = 0; i < n; i++)
            {
                var s = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(s.GetComponent<Collider>());
                s.GetComponent<Renderer>().sharedMaterial = glow;
                s.transform.SetParent(transform, false);
                s.transform.localScale = Vector3.one * (0.03f + (float)rnd.NextDouble() * 0.05f);
                s.transform.localRotation = UnityEngine.Random.rotation;
                sparks.Add(s.transform);
                vel.Add(UnityEngine.Random.onUnitSphere * (2f + (float)rnd.NextDouble() * 5f * (0.5f + power)) + Vector3.up * 1.5f);
            }
            voice = new HingeVoice(gameObject);
            voice.Play(HingeSynth.Boom, 1.2f, 1.1f - power * 0.25f);
        }

        void Update()
        {
            float t = Time.time - born, dt = Time.deltaTime;
            for (int i = 0; i < sparks.Count; i++)
            {
                vel[i] += Vector3.down * 6f * dt;
                sparks[i].localPosition += vel[i] * dt;
                sparks[i].localScale *= 1f - dt * 1.5f;
            }
            if (flash != null) flash.intensity = Mathf.Max(0f, 6f * (1f - t / 0.5f));
            if (voice != null) voice.Loops(0f, 0f);
            if (t > 1.6f) Destroy(gameObject);
        }
    }
}
