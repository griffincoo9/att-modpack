// Holiday Hats - puts a Santa hat on every enemy in A Township Tale (PC VR, MelonLoader, Mono build)
//
//   Finds creatures by name (EnemyNames setting), sticks a red Santa hat with white brim and pom-pom on their head bone,
//   so it moves with them. Client-only: you see the hats, the server doesn't care.
//   PageDown toggles hats.  Settings: UserData\MelonPreferences.cfg, section [HolidayHats].
//   First run logs the names of animated things near you ("creature seen: ...") so you can add missing enemies.

using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(HolidayHats.Main), "Holiday Hats", "0.3.0", "Griffin")]
[assembly: MelonGame("Alta", "A Township Tale")]

namespace HolidayHats
{
    public class Main : MelonMod
    {
        static MelonPreferences_Category Prefs;
        static MelonPreferences_Entry<bool> Enabled, LogCreatures;
        static MelonPreferences_Entry<string> EnemyNames, ToggleKey;
        static MelonPreferences_Entry<float> HatScale, HatLift, RotX, RotY, RotZ;
        static MelonPreferences_Entry<string> UpAxis;
        static MelonPreferences_Entry<bool> UseGameHat;

        bool active;
        float nextScan;
        string[] names = new string[0];
        readonly Dictionary<int, GameObject> hats = new Dictionary<int, GameObject>();
        readonly HashSet<string> logged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Material red, white;
        Mesh cone;

        // ---- used by Mod Menu ----
        public bool IsEnabled { get { return Enabled != null && Enabled.Value; } }
        public void SetEnabled(bool on)
        {
            if (!active || on == IsEnabled) return;
            Enabled.Value = on; MelonPreferences.Save();
            foreach (var h in hats.Values) if (h != null) h.SetActive(on);
        }

        public override void OnInitializeMelon()
        {
            Prefs = MelonPreferences.CreateCategory("HolidayHats", "Holiday Hats");
            Enabled      = Prefs.CreateEntry("Enabled", true);
            EnemyNames   = Prefs.CreateEntry("EnemyNames", "Wyrm,Spriggull,Turabada,Firebug,Emberwyrm,Dragon,Gotera,Goblin,Skeleton,Spider,Mimic,Golem,Wolf,Boar",
                                             description: "Comma-separated parts of creature names that get hats");
            HatScale     = Prefs.CreateEntry("HatScale", 1f, description: "Bigger or smaller hats");
            HatLift      = Prefs.CreateEntry("HatLift", 1f, description: "How far above the head bone the hat sits (multiplier)");
            LogCreatures = Prefs.CreateEntry("LogCreatureNames", true, description: "Log names of animated things you meet, to find enemy names");
            ToggleKey    = Prefs.CreateEntry("ToggleKey", "PageDown");
            UseGameHat   = Prefs.CreateEntry("UseGameHat", true, description: "Use ATT's own Christmas Hat cosmetic (falls back to a homemade hat if it can't be found)");
            RotX         = Prefs.CreateEntry("GameHatRotX", 0f, description: "Extra tilt for the game hat if it sits wrong (degrees)");
            RotY         = Prefs.CreateEntry("GameHatRotY", 0f);
            RotZ         = Prefs.CreateEntry("GameHatRotZ", 0f);
            UpAxis       = Prefs.CreateEntry("GameHatUpAxis", "", description: "Leave empty to detect. Or force the hat model's up direction: X, -X, Y, -Y, Z, -Z");

            active = !Application.isBatchMode;
            if (!active) { LoggerInstance.Msg("Holiday Hats: server detected, doing nothing (client-only mod)."); return; }
            names = EnemyNames.Value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < names.Length; i++) names[i] = names[i].Trim();
            LoggerInstance.Msg("Holiday Hats 0.2.0 loaded - hats for: " + string.Join(", ", names) + "  (" + ToggleKey.Value + " toggles)");
        }

        public override void OnUpdate()
        {
            if (!active) return;
            try
            {
                if (Keys.Down(ToggleKey.Value))
                {
                    Enabled.Value = !Enabled.Value; MelonPreferences.Save();
                    foreach (var h in hats.Values) if (h != null) h.SetActive(Enabled.Value);
                    LoggerInstance.Msg("Holiday Hats: " + (Enabled.Value ? "on" : "off"));
                }
            }
            catch { }

            if (!Enabled.Value || Time.realtimeSinceStartup < nextScan) return;
            nextScan = Time.realtimeSinceStartup + 2f;
            Scan();
        }

        bool IsEnemy(string n)
        {
            if (n.IndexOf("player", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            foreach (var k in names) if (n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        void Scan()
        {
            Animator[] animators;
            try { animators = UnityEngine.Object.FindObjectsOfType<Animator>(); } catch { return; }
            int added = 0;
            foreach (var a in animators)
            {
                if (a == null) continue;
                Transform root = a.transform;
                // creature roots are usually the animator or one of its parents
                string label = root.name;
                Transform p = root.parent;
                for (int i = 0; i < 3 && p != null; i++, p = p.parent) label += " / " + p.name;

                if (LogCreatures.Value && logged.Count < 300 && logged.Add(Clean(root.name)))
                    LoggerInstance.Msg("Holiday Hats: creature seen: " + label);

                if (!IsEnemy(label)) continue;
                int id = root.GetInstanceID();
                GameObject hat;
                if (hats.TryGetValue(id, out hat) && hat != null)
                {
                    // upgrade homemade hats once the game's hat turns up
                    if (template != null && UseGameHat.Value && hat.transform.Find("Hat Cone") != null) UnityEngine.Object.Destroy(hat);
                    else continue;
                }
                try
                {
                    hats[id] = MakeHat(root);
                    added++;
                    LoggerInstance.Msg("Holiday Hats: hat on " + label);
                }
                catch (Exception e) { LoggerInstance.Warning("Holiday Hats: couldn't hat " + root.name + " - " + e.GetBaseException().Message); hats[id] = null; }
            }
            // forget creatures that are gone
            var dead = new List<int>();
            foreach (var kv in hats) if (kv.Value == null) dead.Add(kv.Key);
            foreach (var k in dead) hats.Remove(k);
        }

        static string Clean(string n)
        {
            int i = n.IndexOf("(Clone)", StringComparison.Ordinal);
            if (i >= 0) n = n.Substring(0, i);
            return n.Trim();
        }

        // ---------------- building the hat ----------------
        GameObject MakeHat(Transform creature)
        {
            EnsureMaterials();

            // size from the creature's visible bounds
            Bounds b = new Bounds(creature.position, Vector3.one * 0.5f);
            bool any = false;
            foreach (var r in creature.GetComponentsInChildren<Renderer>())
            {
                if (r == null || r is ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            float size = Mathf.Clamp(Mathf.Max(b.size.x, b.size.y, b.size.z), 0.2f, 12f);
            float h = Mathf.Clamp(size * 0.22f, 0.08f, 2.5f) * Mathf.Max(0.1f, HatScale.Value);
            float rad = h * 0.42f;

            Transform head = FindHead(creature);
            var hat = new GameObject("Holiday Hat");
            if (head != null)
            {
                hat.transform.SetParent(head, false);
                hat.transform.position = head.position + Vector3.up * (h * 0.6f * HatLift.Value);
            }
            else
            {
                hat.transform.SetParent(creature, false);
                hat.transform.position = new Vector3(b.center.x, b.max.y - h * 0.1f, b.center.z);
            }
            hat.transform.rotation = Quaternion.Euler(-12f, creature.eulerAngles.y, 8f);   // jaunty tilt
            hat.layer = creature.gameObject.layer;

            if (UseGameHat.Value && GameHatTemplate() != null)
            {
                var copy = UnityEngine.Object.Instantiate(template);
                copy.name = "Christmas Hat (game)";
                copy.transform.SetParent(hat.transform, false);
                copy.transform.localPosition = Vector3.zero;
                copy.transform.localRotation = Quaternion.Euler(RotX.Value, RotY.Value, RotZ.Value);
                float k = (h * 1.25f) / Mathf.Max(0.001f, templateHeight);
                copy.transform.localScale = Vector3.one * k;
                SetLayer(copy.transform, hat.layer);
                copy.SetActive(true);
                hat.transform.rotation = Quaternion.Euler(-8f, creature.eulerAngles.y, 5f);
                return hat;
            }

            var body = new GameObject("Hat Cone");
            body.transform.SetParent(hat.transform, false);
            body.layer = hat.layer;
            body.AddComponent<MeshFilter>().sharedMesh = Cone();
            body.AddComponent<MeshRenderer>().sharedMaterial = red;
            body.transform.localScale = new Vector3(rad, h, rad);

            Part(hat, PrimitiveType.Cylinder, white, new Vector3(0, 0, 0), new Vector3(rad * 2.25f, h * 0.07f, rad * 2.25f));
            Part(hat, PrimitiveType.Sphere, white, ConeTip() * 1f, Vector3.one * rad * 0.55f, h, rad);
            return hat;
        }

        Vector3 ConeTip() { return new Vector3(0.55f, 1f, 0f); }

        void Part(GameObject hat, PrimitiveType type, Material m, Vector3 pos, Vector3 scale, float h = 0, float rad = 0)
        {
            var go = GameObject.CreatePrimitive(type);
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);   // no physics: purely visual
            go.name = "Hat " + type;
            go.layer = hat.layer;
            go.transform.SetParent(hat.transform, false);
            go.transform.localPosition = h > 0 ? new Vector3(pos.x * rad, pos.y * h, pos.z * rad) : pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = m;
        }

        // ---------------- the game's own Christmas Hat ----------------
        GameObject template; float templateHeight; float nextTemplateTry; bool triedResources, announced;

        GameObject GameHatTemplate()
        {
            if (template != null) return template;
            if (Time.realtimeSinceStartup < nextTemplateTry) return null;
            nextTemplateTry = Time.realtimeSinceStartup + 15f;
            try
            {
                if (BuildTemplate()) return template;
                if (!triedResources)
                {
                    triedResources = true;   // the head-accessory cosmetics list references the hat; loading it pulls the hat into memory
                    Resources.Load("cosmetic categories/head accessories");
                    if (BuildTemplate()) return template;
                }
            }
            catch (Exception e) { LoggerInstance.Warning("Holiday Hats: game hat lookup failed - " + e.GetBaseException().Message); }
            if (!announced) { announced = true; LoggerInstance.Msg("Holiday Hats: ATT's Christmas Hat isn't loaded yet - using the homemade hat for now, will keep looking"); }
            return null;
        }

        bool BuildTemplate()
        {
            // 1) the cosmetic prefab
            GameObject src = null;
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
                if (go != null && go.name == "Christmas Hat" && go.GetComponentsInChildren<MeshFilter>(true).Length > 0) { src = go; break; }

            var parts = new List<KeyValuePair<Mesh, Material[]>>();
            var placements = new List<Matrix4x4>();
            if (src != null)
            {
                Matrix4x4 toRoot = src.transform.worldToLocalMatrix;
                foreach (var mf in src.GetComponentsInChildren<MeshFilter>(true))
                {
                    string n = mf.name.ToLowerInvariant();
                    if (mf.sharedMesh == null || n.Contains("lod1") || n.Contains("lod2") || n.Contains("lod3")) continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null) continue;
                    parts.Add(new KeyValuePair<Mesh, Material[]>(mf.sharedMesh, mr.sharedMaterials));
                    placements.Add(toRoot * mf.transform.localToWorldMatrix);
                }
            }
            // 2) or just the meshes + material by name
            if (parts.Count == 0)
            {
                Material mat = null;
                foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (m != null && m.name == "Santa_Hat_m") { mat = m; break; }
                foreach (var m in Resources.FindObjectsOfTypeAll<Mesh>())
                    if (m != null && (m.name == "santaHat_LOD0" || m.name == "santaHat_thatch_LOD0") && mat != null)
                    { parts.Add(new KeyValuePair<Mesh, Material[]>(m, new[] { mat })); placements.Add(Matrix4x4.identity); }
            }
            if (parts.Count == 0) return false;

            var root = new GameObject("Christmas Hat Template");
            root.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(root);
            var inner = new GameObject("Offset");
            inner.transform.SetParent(root.transform, false);
            Bounds b = new Bounds(); bool any = false;
            for (int i = 0; i < parts.Count; i++)
            {
                var go = new GameObject(parts[i].Key.name);
                go.transform.SetParent(inner.transform, false);
                Matrix4x4 m = placements[i];
                go.transform.localPosition = m.GetColumn(3);
                go.transform.localRotation = Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1));
                go.transform.localScale = new Vector3(m.GetColumn(0).magnitude, m.GetColumn(1).magnitude, m.GetColumn(2).magnitude);
                go.AddComponent<MeshFilter>().sharedMesh = parts[i].Key;
                go.AddComponent<MeshRenderer>().sharedMaterials = parts[i].Value;
                // bounds in root space
                var mb = parts[i].Key.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            // the game's hat mesh isn't built Y-up: find which way it tapers (wide brim -> narrow top) and stand it upright
            Vector3 up = FindHatUp(parts, placements, b);
            Quaternion fix = Quaternion.FromToRotation(up, Vector3.up);
            var upright = new GameObject("Upright");
            upright.transform.SetParent(root.transform, false);
            upright.transform.localRotation = fix;
            inner.transform.SetParent(upright.transform, false);
            // bounds again, after standing it up
            Bounds ub = new Bounds(); bool uany = false;
            for (int i = 0; i < parts.Count; i++)
            {
                var mb = parts[i].Key.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    Vector3 p = fix * placements[i].MultiplyPoint3x4(corner);
                    if (!uany) { ub = new Bounds(p, Vector3.zero); uany = true; } else ub.Encapsulate(p);
                }
            }
            // sit the hat's brim on the origin, centred
            inner.transform.localPosition = Quaternion.Inverse(fix) * new Vector3(-ub.center.x, -ub.min.y, -ub.center.z);
            templateHeight = Mathf.Max(ub.size.y, 0.01f);
            LoggerInstance.Msg("Holiday Hats: hat model's up direction is " + up);
            template = root;
            LoggerInstance.Msg("Holiday Hats: using ATT's own Christmas Hat (" + parts.Count + " parts, from " + (src != null ? "cosmetic prefab" : "mesh") + ")");
            return true;
        }

        // Which of the 6 axis directions points from the hat's wide brim to its narrow top.
        Vector3 FindHatUp(List<KeyValuePair<Mesh, Material[]>> parts, List<Matrix4x4> placements, Bounds b)
        {
            string forced = UpAxis.Value.Trim().ToUpperInvariant();
            if (forced.Length > 0)
            {
                bool neg = forced.StartsWith("-"); char a = forced[forced.Length - 1];
                Vector3 v = a == 'X' ? Vector3.right : a == 'Z' ? Vector3.forward : Vector3.up;
                return neg ? -v : v;
            }
            var pts = new List<Vector3>();
            for (int i = 0; i < parts.Count; i++)
            {
                var m = parts[i].Key;
                if (m == null || !m.isReadable) continue;
                foreach (var v in m.vertices) pts.Add(placements[i].MultiplyPoint3x4(v));
            }
            Vector3[] dirs = { Vector3.up, Vector3.down, Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
            if (pts.Count < 20)
            {
                // no vertex access: a lying-down hat is longest along its own axis less often than flat - guess from bounds
                if (b.size.y >= Mathf.Max(b.size.x, b.size.z) * 0.8f) return Vector3.up;
                return b.size.z >= b.size.x ? Vector3.forward : Vector3.right;
            }
            Vector3 best = Vector3.up; float bestScore = float.MinValue;
            foreach (var d in dirs)
            {
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (var p in pts) { float t = Vector3.Dot(p, d); if (t < lo) lo = t; if (t > hi) hi = t; }
                float span = Mathf.Max(hi - lo, 1e-5f);
                // average distance from the axis for points in the bottom 25% vs the top 25%
                Vector3 c = Vector3.zero; foreach (var p in pts) c += p; c /= pts.Count;
                float wBot = 0, wTop = 0; int nBot = 0, nTop = 0;
                foreach (var p in pts)
                {
                    float t = (Vector3.Dot(p, d) - lo) / span;
                    Vector3 q = p - c; q -= d * Vector3.Dot(q, d);
                    if (t < 0.25f) { wBot += q.magnitude; nBot++; } else if (t > 0.75f) { wTop += q.magnitude; nTop++; }
                }
                if (nBot == 0 || nTop == 0) continue;
                float score = wBot / nBot - wTop / nTop;
                if (score > bestScore) { bestScore = score; best = d; }
            }
            return best;
        }

        static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }

        static Transform FindHead(Transform root)
        {
            Transform best = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("head") || n.Contains("headset") || n.Contains("overhead") || n.Contains("ahead")) continue;
                if (n.Contains("end") || n.Contains("tip") || n.Contains("nub")) continue;
                if (best == null || t.name.Length < best.name.Length) best = t;
            }
            return best;
        }

        // unit cone: base radius 1 at y=0, tip bent sideways at y=1 (a floppy Santa tip)
        Mesh Cone()
        {
            if (cone != null) return cone;
            const int seg = 16, rings = 6;
            var v = new List<Vector3>(); var tri = new List<int>();
            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                float radius = 1f - t;
                Vector3 bend = new Vector3(0.55f * t * t, t, 0);   // tip leans over
                for (int s = 0; s < seg; s++)
                {
                    float a = s * Mathf.PI * 2f / seg;
                    v.Add(bend + new Vector3(Mathf.Cos(a) * radius, 0, Mathf.Sin(a) * radius));
                }
            }
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < seg; s++)
                {
                    int a = r * seg + s, b2 = r * seg + (s + 1) % seg, c = a + seg, d = b2 + seg;
                    tri.Add(a); tri.Add(c); tri.Add(b2);
                    tri.Add(b2); tri.Add(c); tri.Add(d);
                }
            cone = new Mesh { name = "Santa Hat Cone" };
            cone.SetVertices(v); cone.SetTriangles(tri, 0);
            cone.RecalculateNormals(); cone.RecalculateBounds();
            return cone;
        }

        void EnsureMaterials()
        {
            if (red != null) return;
            Shader sh = null;
            foreach (var n in new[] { "Standard", "Legacy Shaders/Diffuse", "Mobile/Diffuse", "Unlit/Color", "Sprites/Default" })
            {
                sh = Shader.Find(n);
                if (sh != null) { LoggerInstance.Msg("Holiday Hats: using shader " + n); break; }
            }
            red = new Material(sh) { name = "Santa Red", color = new Color(0.78f, 0.06f, 0.08f) };
            white = new Material(sh) { name = "Santa White", color = new Color(0.97f, 0.97f, 0.95f) };
            if (red.HasProperty("_Glossiness")) { red.SetFloat("_Glossiness", 0.15f); white.SetFloat("_Glossiness", 0.05f); }
        }
    }

    // ATT uses Unity's new Input System, so read the keyboard through it.
    static class Keys
    {
        static readonly Dictionary<string, UnityEngine.InputSystem.Key> cache =
            new Dictionary<string, UnityEngine.InputSystem.Key>(StringComparer.OrdinalIgnoreCase);

        public static bool Down(string name)
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null || string.IsNullOrEmpty(name)) return false;
            UnityEngine.InputSystem.Key k;
            if (!cache.TryGetValue(name, out k))
            {
                string n = name.Trim().Replace("Keypad", "Numpad").Replace("Alpha", "Digit");
                try { k = (UnityEngine.InputSystem.Key)Enum.Parse(typeof(UnityEngine.InputSystem.Key), n, true); }
                catch { k = UnityEngine.InputSystem.Key.None; }
                cache[name] = k;
            }
            return k != UnityEngine.InputSystem.Key.None && kb[k].wasPressedThisFrame;
        }
    }
}
