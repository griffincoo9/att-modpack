// Cave Ore Veins for A Township Tale (MelonLoader)
//  In caves, ore no longer sits around as loose boulders: it shows as glowing veins in the cave walls, painted
//  with the ore's own material. Hit the vein with a pickaxe and ore breaks off it, just like mining a boulder.
//  When a vein is mined out it disappears, and it comes back where the game respawns that ore.
//  Ore out in the open world is left alone.
//
//  How: each cave ore rock the game spawns is found, the nearest cave wall is found around it, and
//   - on players' games: the rock is hidden and slid into that wall so only a few centimetres poke out where
//     the vein is (that's what your pickaxe hits), and a glowing vein is drawn onto the wall there;
//   - on the server: the spot the ore drops from is moved to the same place on the wall.
//  Both sides work out the same wall spot, so nothing extra is sent over the network. The mod must be on the
//  server AND on players' games (it's in the server mod pack).
using System;
using System.Collections.Generic;
using System.Reflection;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(CaveOreVeins.Main), "Cave Ore Veins", "1.0.0", "Griffin")]
[assembly: MelonGame]

namespace CaveOreVeins
{
    public class Main : MelonMod
    {
        MelonPreferences_Entry<bool> on;
        MelonPreferences_Entry<float> reach, glow;

        public override void OnInitializeMelon()
        {
            var c = MelonPreferences.CreateCategory("CaveOreVeins", "Cave Ore Veins");
            on = c.CreateEntry("Enabled", true, "Cave ore shows as veins in the walls");
            reach = c.CreateEntry("WallSearch", 6f, "How far (metres) from an ore rock to look for a cave wall");
            glow = c.CreateEntry("Glow", 0.8f, "How brightly veins glow (0 = not at all)");
            LoggerInstance.Msg("Cave Ore Veins ready (" + (Application.isBatchMode ? "server: ore drops from the walls" : "veins in cave walls") + ")");
        }

        // ---- game types, found by name ----
        Type rockType, caveDisplayType;
        PropertyInfo pDefinition, pOreMaterial; FieldInfo fSpawnPos;
        bool looked, broken;

        void Look()
        {
            looked = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (rockType == null) { var t = asm.GetType("Rock"); if (t != null && t.GetProperty("Definition", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null) rockType = t; }
                if (caveDisplayType == null) caveDisplayType = asm.GetType("Alta.Caves.MarchingCubesChunkDisplay");
            }
            if (rockType == null || caveDisplayType == null) { broken = true; LoggerInstance.Warning("Cave Ore Veins: the game's rock or cave code wasn't found - doing nothing"); return; }
            var f = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            pDefinition = rockType.GetProperty("Definition", f);
            fSpawnPos = rockType.GetField("spawnPosition", f);
            var defType = pDefinition.PropertyType;
            pOreMaterial = defType.GetProperty("OreMaterial", f);
        }

        // ---- one vein per cave ore rock ----
        class Vein
        {
            public Component rock;
            public GameObject visual;
            public readonly List<Renderer> hidden = new List<Renderer>();
            public Vector3 placed; public bool moved;
        }
        readonly Dictionary<int, Vein> veins = new Dictionary<int, Vein>();
        readonly HashSet<int> notCave = new HashSet<int>();
        float nextScan;
        int made, logged;

        public override void OnUpdate()
        {
            if (!on.Value || Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + 3f;
            if (!looked) Look();
            if (broken) return;
            try { Scan(); } catch (Exception e) { LoggerInstance.Warning("Cave Ore Veins: " + e.GetBaseException().Message); nextScan = Time.unscaledTime + 30f; }
        }

        void Scan()
        {
            // keep moved rocks where we put them (in case the game puts them back)
            foreach (var v in veins.Values) if (v.moved && v.rock != null && (v.rock.transform.position - v.placed).sqrMagnitude > 0.0004f) v.rock.transform.position = v.placed;
            // mined-out rocks: remove their veins
            var gone = new List<int>();
            foreach (var kv in veins) if (kv.Value.rock == null) { if (kv.Value.visual != null) UnityEngine.Object.Destroy(kv.Value.visual); gone.Add(kv.Key); }
            foreach (var id in gone) veins.Remove(id);

            int budget = 12;                                   // spread work over frames
            foreach (var o in UnityEngine.Object.FindObjectsOfType(rockType))
            {
                var rock = o as Component;
                if (rock == null) continue;
                int id = rock.GetInstanceID();
                if (veins.ContainsKey(id) || notCave.Contains(id)) continue;
                if (!IsOre(rock)) { notCave.Add(id); continue; }
                if (budget-- <= 0) break;
                RaycastHit wall;
                if (!FindWall(rock, out wall)) { notCave.Add(id); continue; }
                veins[id] = MakeVein(rock, wall);
                made++;
            }
            if (made > 0 && logged != made && (made <= 3 || made % 20 == 0)) { logged = made; LoggerInstance.Msg("Cave Ore Veins: " + made + " ore rocks turned into wall veins"); }
            if (notCave.Count > 5000) notCave.Clear();
        }

        // only ore rocks: their definition (or ore material) names a metal or ore; plain stone/flint boulders stay boulders
        static readonly string[] oreWords = { "ore", "iron", "copper", "gold", "silver", "mythril", "orchi", "evinon", "carsi", "palladium", "titanium", "crystal", "gem", "coal" };
        readonly HashSet<string> kindsSeen = new HashSet<string>();
        bool IsOre(Component rock)
        {
            string name = "";
            try
            {
                var def = pDefinition.GetValue(rock, null) as UnityEngine.Object;
                if (def != null) name = def.name;
                var om = def != null && pOreMaterial != null ? pOreMaterial.GetValue(def, null) as UnityEngine.Object : null;
                if (om != null) name += " / " + om.name;
            }
            catch { }
            string low = name.ToLowerInvariant();
            bool ore = false;
            foreach (var w in oreWords) if (low.Contains(w)) { ore = true; break; }
            if (low.Contains("stone") && !low.Contains("ore")) ore = false;
            if (kindsSeen.Add(name) && kindsSeen.Count <= 60) LoggerInstance.Msg("Cave Ore Veins: rock kind '" + name + "' -> " + (ore ? "ore (vein in caves)" : "left as it is"));
            return ore;
        }

        // look around the rock for the nearest cave wall (cave walls are the game's marching-cubes chunks)
        static readonly Vector3[] dirs = MakeDirs();
        static Vector3[] MakeDirs()
        {
            var l = new List<Vector3>();
            for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                    if (x != 0 || y != 0 || z != 0) l.Add(new Vector3(x, y * 0.6f, z).normalized);   // favour sideways walls
            return l.ToArray();
        }

        bool FindWall(Component rock, out RaycastHit best)
        {
            best = default(RaycastHit);
            Vector3 c = Center(rock);
            float bestD = float.MaxValue; bool found = false;
            var own = new HashSet<Collider>(rock.GetComponentsInChildren<Collider>(true));
            foreach (var d in dirs)
            {
                var hits = Physics.RaycastAll(c, d, reach.Value, ~0, QueryTriggerInteraction.Ignore);
                foreach (var h in hits)
                {
                    if (h.collider == null || own.Contains(h.collider)) continue;
                    if (h.collider.GetComponentInParent(caveDisplayType) == null) continue;
                    if (h.normal.y > 0.75f) continue;                 // that's floor, not wall
                    if (h.distance < bestD) { bestD = h.distance; best = h; found = true; }
                }
            }
            return found;
        }

        static Vector3 Center(Component rock)
        {
            var cols = rock.GetComponentsInChildren<Collider>(true);
            if (cols.Length == 0) return rock.transform.position;
            var b = cols[0].bounds; foreach (var c in cols) b.Encapsulate(c.bounds);
            return b.center;
        }

        Vein MakeVein(Component rock, RaycastHit wall)
        {
            var v = new Vein { rock = rock };
            Vector3 p = wall.point, n = wall.normal;

            if (Application.isBatchMode)
            {
                // server: ore breaks off the wall
                var sp = fSpawnPos != null ? fSpawnPos.GetValue(rock) as Transform : null;
                if (sp != null) sp.position = p + n * 0.35f;
                return v;
            }

            // player: slide the rock into the wall so only a few cm stick out where the vein is
            var cols = rock.GetComponentsInChildren<Collider>(true);
            if (cols.Length > 0)
            {
                var b = cols[0].bounds; foreach (var c in cols) b.Encapsulate(c.bounds);
                float e = Mathf.Abs(n.x) * b.extents.x + Mathf.Abs(n.y) * b.extents.y + Mathf.Abs(n.z) * b.extents.z;
                Vector3 target = p + n * (0.04f - e);
                rock.transform.position += target - b.center;
                v.placed = rock.transform.position; v.moved = true;
            }
            var sp2 = fSpawnPos != null ? fSpawnPos.GetValue(rock) as Transform : null;
            if (sp2 != null) sp2.position = p + n * 0.35f;

            // hide the boulder itself
            foreach (var r in rock.GetComponentsInChildren<Renderer>(true)) if (r.enabled) { r.enabled = false; v.hidden.Add(r); }

            // paint the vein with the ore's own material, glowing a little
            Material ore = null;
            try { var def = pDefinition.GetValue(rock, null); if (def != null && pOreMaterial != null) ore = pOreMaterial.GetValue(def, null) as Material; } catch { }
            if (ore == null && v.hidden.Count > 0) ore = v.hidden[0].sharedMaterial;
            v.visual = BuildVein(rock, p, n, ore);
            return v;
        }

        // branching streaks lying on the wall, each point dropped onto the real wall surface
        GameObject BuildVein(Component rock, Vector3 p, Vector3 n, Material ore)
        {
            var rnd = new System.Random(Mathf.RoundToInt(p.x * 73 + p.y * 151 + p.z * 37));
            Func<float> R = () => (float)rnd.NextDouble();
            Vector3 t1 = Vector3.Cross(n, Mathf.Abs(n.y) > 0.9f ? Vector3.forward : Vector3.up).normalized, t2 = Vector3.Cross(n, t1);

            var verts = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            int branches = 3 + rnd.Next(3);
            for (int b = 0; b < branches; b++)
            {
                float ang = b * Mathf.PI * 2f / branches + R() * 0.8f;
                Vector2 pos = new Vector2(R() - 0.5f, R() - 0.5f) * 0.15f;
                Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                float width = 0.06f + R() * 0.05f;
                int steps = 6 + rnd.Next(5);
                int start = verts.Count;
                for (int s = 0; s <= steps; s++)
                {
                    float k = (float)s / steps;
                    float w = width * (1f - k * 0.85f);
                    Vector2 side = new Vector2(-dir.y, dir.x) * w * 0.5f;
                    foreach (var off in new[] { side, -side })
                    {
                        Vector2 q = pos + off;
                        verts.Add(OnWall(p + t1 * q.x + t2 * q.y, n));
                        uvs.Add(new Vector2(k * 2f, off == side ? 0 : 1));
                    }
                    if (s > 0) { int a = start + (s - 1) * 2; tris.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 }); }
                    // wander
                    float turn = (R() - 0.5f) * 0.9f;
                    dir = new Vector2(dir.x * Mathf.Cos(turn) - dir.y * Mathf.Sin(turn), dir.x * Mathf.Sin(turn) + dir.y * Mathf.Cos(turn));
                    pos += dir * (0.07f + R() * 0.05f);
                }
            }
            // a small chunky core where the branches meet
            int cs = verts.Count;
            verts.Add(OnWall(p, n) + n * 0.01f); uvs.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i < 7; i++)
            {
                float a = i / 7f * Mathf.PI * 2f, r = 0.09f + R() * 0.05f;
                verts.Add(OnWall(p + (t1 * Mathf.Cos(a) + t2 * Mathf.Sin(a)) * r, n)); uvs.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
            }
            for (int i = 0; i < 7; i++) tris.AddRange(new[] { cs, cs + 1 + i, cs + 1 + (i + 1) % 7 });

            var mesh = new Mesh { name = "Ore vein" };
            mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject("Ore vein");
            go.layer = rock.gameObject.layer;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = VeinMaterial(ore);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        Vector3 OnWall(Vector3 q, Vector3 n)
        {
            RaycastHit h;
            if (Physics.Raycast(q + n * 0.4f, -n, out h, 0.9f, ~0, QueryTriggerInteraction.Ignore) && h.collider.GetComponentInParent(caveDisplayType) != null)
                return h.point + h.normal * 0.015f;
            return q + n * 0.015f;
        }

        readonly Dictionary<int, Material> veinMats = new Dictionary<int, Material>();
        Material VeinMaterial(Material ore)
        {
            int key = ore != null ? ore.GetInstanceID() : 0;
            Material m;
            if (veinMats.TryGetValue(key, out m) && m != null) return m;
            m = ore != null ? new Material(ore) : new Material(Shader.Find("Standard"));
            m.name = (ore != null ? ore.name : "ore") + " (vein)";
            Color c = OreColour(ore);
            float g = Mathf.Max(0f, glow.Value);
            if (g > 0)
            {
                m.EnableKeyword("_EMISSION");
                foreach (var prop in new[] { "_EmissionColor", "_Emission", "_EmisColor" }) if (m.HasProperty(prop)) m.SetColor(prop, c * g);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            veinMats[key] = m;
            return m;
        }

        static Color OreColour(Material ore)
        {
            if (ore == null) return new Color(1f, 0.7f, 0.3f);
            foreach (var p in new[] { "_Color", "_ColorB", "_BaseColor", "_TintColor" })
                if (ore.HasProperty(p)) { var c = ore.GetColor(p); if (c.maxColorComponent > 0.05f) return c; }
            return new Color(1f, 0.7f, 0.3f);
        }

        public override void OnDeinitializeMelon()
        {
            foreach (var v in veins.Values)
            {
                foreach (var r in v.hidden) if (r != null) r.enabled = true;
                if (v.visual != null) UnityEngine.Object.Destroy(v.visual);
            }
        }
    }
}
