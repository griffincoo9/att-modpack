// How the beasts look and move in each player's game: faceted low-poly shapes with flat shading and
// soft painted colours, in A Township Tale's own shader, animated in code.
using System.Collections.Generic;
using UnityEngine;

namespace TownshipHunts
{
    // Smooth, rounded shapes in the style of A Township Tale's own creatures: shared vertices so the
    // shading is soft, enough detail for clean curves, and gentle bumps instead of sharp facets.
    public static class Shapes
    {
        static readonly List<Vector3> v = new List<Vector3>();
        static readonly List<int> t = new List<int>();

        static Mesh Finish(string name)
        {
            var m = new Mesh { name = name };
            m.SetVertices(v); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            v.Clear(); t.Clear();
            return m;
        }

        static void Tri(int a, int b, int c) { t.Add(a); t.Add(b); t.Add(c); }

        // smooth noise on a direction, so bumps are broad and soft
        static float Bumps(Vector3 d, int seed)
        {
            float s = seed * 1.618f;
            return Mathf.Sin(d.x * 3.1f + s) * Mathf.Sin(d.y * 2.7f + s * 0.7f) * 0.5f
                 + Mathf.Sin(d.z * 4.3f + s * 1.3f + d.x * 1.9f) * 0.3f
                 + Mathf.Sin((d.x + d.y + d.z) * 5.7f + s * 2.1f) * 0.2f;
        }

        // A rounded body part (body, head, haunch, rock).
        public static Mesh Lump(Vector3 radii, int around, int up, float rough, int seed)
        {
            around = Mathf.Max(around * 2, 12); up = Mathf.Max(up * 2, 8);
            int top = 0; v.Add(new Vector3(0f, radii.y, 0f) * (1f + Bumps(Vector3.up, seed) * rough));
            for (int j = 1; j < up; j++)
            {
                float lat = Mathf.PI / 2f - Mathf.PI * j / up;
                for (int i = 0; i < around; i++)
                {
                    float lon = Mathf.PI * 2f * i / around;
                    var d = new Vector3(Mathf.Cos(lat) * Mathf.Sin(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Cos(lon));
                    v.Add(Vector3.Scale(d, radii) * (1f + Bumps(d, seed) * rough));
                }
            }
            int bottom = v.Count; v.Add(new Vector3(0f, -radii.y, 0f) * (1f + Bumps(Vector3.down, seed) * rough));
            for (int i = 0; i < around; i++) { int n = (i + 1) % around; Tri(top, 1 + i, 1 + n); }
            for (int j = 0; j < up - 2; j++)
                for (int i = 0; i < around; i++)
                {
                    int n = (i + 1) % around, a = 1 + j * around;
                    Tri(a + i, a + around + i, a + around + n); Tri(a + i, a + around + n, a + n);
                }
            int last = 1 + (up - 2) * around;
            for (int i = 0; i < around; i++) { int n = (i + 1) % around; Tri(last + i, bottom, last + n); }
            return Finish("Lump");
        }

        // A rounded, slightly muscled limb from a to b (legs, horns, tails).
        public static Mesh Limb(Vector3 a, Vector3 b, float ra, float rb, int sides)
        {
            sides = Mathf.Max(sides * 2, 8);
            var axis = (b - a).normalized;
            var side = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            var up = Vector3.Cross(side, axis);
            float[] at = { 0f, 0.3f, 0.65f, 1f };
            float[] rad = { ra, Mathf.Lerp(ra, rb, 0.3f) * 1.08f, Mathf.Lerp(ra, rb, 0.65f) * 1.03f, rb };
            int capA = v.Count; v.Add(a - axis * ra * 0.7f);
            int ring0 = v.Count;
            for (int r = 0; r < at.Length; r++)
            {
                var c = Vector3.Lerp(a, b, at[r]);
                for (int i = 0; i < sides; i++)
                {
                    float ang = Mathf.PI * 2f * i / sides;
                    v.Add(c + (side * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * Mathf.Max(rad[r], 0.002f));
                }
            }
            int capB = v.Count; v.Add(b + axis * rb * 0.7f);
            for (int i = 0; i < sides; i++)
            {
                int n = (i + 1) % sides;
                Tri(capA, ring0 + n, ring0 + i);
                for (int r = 0; r < at.Length - 1; r++)
                {
                    int p0 = ring0 + r * sides, p1 = p0 + sides;
                    Tri(p0 + i, p0 + n, p1 + n); Tri(p0 + i, p1 + n, p1 + i);
                }
                int l = ring0 + (at.Length - 1) * sides;
                Tri(l + i, l + n, capB);
            }
            return Finish("Limb");
        }

        // A tapering point (crystal, claw, ear, horn tip).
        public static Mesh Spike(Vector3 baseAt, Vector3 tip, float r, int sides)
        {
            return Limb(baseAt, tip, r, r * 0.06f, sides);
        }

        // Paints UVs so each part reads one column of the beast's palette, lighter towards its top.
        public static void Paint(Mesh m, int column, int columns)
        {
            var verts = m.vertices; var uv = new Vector2[verts.Length];
            var b = m.bounds; float lo = b.min.y, h = Mathf.Max(0.001f, b.size.y);
            float u = (column + 0.5f) / columns;
            for (int i = 0; i < verts.Length; i++) uv[i] = new Vector2(u, 0.08f + 0.84f * (verts[i].y - lo) / h);
            m.uv = uv;
        }

        // A painted palette: one soft vertical gradient per colour, with a little brush-like variation.
        public static Texture2D Palette(List<Color> cols, int seed)
        {
            const int cw = 8, h = 64;
            var tex = new Texture2D(Mathf.Max(1, cols.Count) * cw, h, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Beast paint" };
            var rnd = new System.Random(seed);
            for (int c = 0; c < cols.Count; c++)
                for (int y = 0; y < h; y++)
                {
                    float k = (float)y / (h - 1);
                    float shade = Mathf.Lerp(0.72f, 1.12f, Mathf.SmoothStep(0f, 1f, k));
                    float n = 1f + ((float)rnd.NextDouble() - 0.5f) * 0.05f;
                    var col = cols[c] * shade * n;
                    col = Color.Lerp(col, new Color(col.r * 1.04f, col.g * 1.01f, col.b * 0.95f), k * 0.5f); // warmer where the light falls
                    col.a = 1f;
                    for (int x = 0; x < cw; x++) tex.SetPixel(c * cw + x, y, col);
                }
            tex.Apply();
            return tex;
        }
    }

    public sealed class BeastView
    {
        public int Id; public BeastKind Kind;
        public GameObject Root; Transform body, head, jaw, tail;
        readonly List<Transform> legs = new List<Transform>();
        readonly List<float> legPhase = new List<float>();
        readonly List<Transform> claws = new List<Transform>();
        readonly List<Renderer> rends = new List<Renderer>();

        Vector3 pos, lastPos, goalPos; float yaw, goalYaw; public BeastPhase Phase; float phaseAt; float speed; float walk;
        float hurtAt = -9f, actAt = -9f; string act = "";
        public float HpFrac = 1f;

        static Shader lit, unlit;
        static readonly Dictionary<Color, Material> glowMats = new Dictionary<Color, Material>();

        // every beast kind has its own colour list; parts point into it
        static readonly Color[][] palettes =
        {
            new[] { new Color(0.4f, 0.28f, 0.19f), new Color(0.28f, 0.2f, 0.14f), new Color(0.38f, 0.5f, 0.22f), new Color(0.84f, 0.76f, 0.58f), new Color(0.58f, 0.44f, 0.31f), new Color(0.2f, 0.16f, 0.13f) },
            new[] { new Color(0.42f, 0.44f, 0.46f), new Color(0.29f, 0.3f, 0.33f), new Color(0.56f, 0.47f, 0.35f), new Color(0.42f, 0.68f, 0.92f) },
            new[] { new Color(0.24f, 0.21f, 0.31f), new Color(0.15f, 0.14f, 0.2f), new Color(0.33f, 0.29f, 0.42f), new Color(0.52f, 0.47f, 0.58f) },
        };
        static readonly Material[] beastMats = new Material[3];
        Material tinted;

        static Material BeastMat(BeastKind k)
        {
            int i = (int)k;
            if (beastMats[i] != null) return beastMats[i];
            if (lit == null) { lit = Shader.Find("Township Tale/Cheap/SimpleStandard") ?? Shader.Find("Standard"); unlit = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? lit; }
            var m = new Material(lit) { name = k + " paint", color = Color.white, mainTexture = Shapes.Palette(new List<Color>(palettes[i]), 90 + i) };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.1f);
            return beastMats[i] = m;
        }

        Transform Piece(Transform parent, string name, Vector3 at, Mesh mesh, Color col, bool glow = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            if (mesh != null)
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                if (glow)
                {
                    if (lit == null) BeastMat(Kind);
                    Material gm;
                    if (!glowMats.TryGetValue(col, out gm)) glowMats[col] = gm = new Material(unlit) { color = col };
                    r.sharedMaterial = gm;
                }
                else
                {
                    var pal = palettes[(int)Kind]; int best = 0; float bd = float.MaxValue;
                    for (int i = 0; i < pal.Length; i++) { float d = Mathf.Abs(pal[i].r - col.r) + Mathf.Abs(pal[i].g - col.g) + Mathf.Abs(pal[i].b - col.b); if (d < bd) { bd = d; best = i; } }
                    Shapes.Paint(mesh, best, pal.Length);
                    if (tinted == null) tinted = new Material(BeastMat(Kind));
                    r.sharedMaterial = tinted;
                    rends.Add(r);
                }
            }
            return go.transform;
        }

        Transform Pivot(Transform parent, string name, Vector3 at) { return Piece(parent, name, at, null, Color.white); }

        void Hitbox(Transform on, Vector3 center, Vector3 size)
        {
            var c = on.gameObject.AddComponent<BoxCollider>(); c.isTrigger = true; c.center = center; c.size = size;
            if (on.GetComponent<Rigidbody>() == null) { var rb = on.gameObject.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false; }
            on.gameObject.AddComponent<BeastHitbox>().Id = Id;
        }

        public BeastView(int id, BeastKind kind, Vector3 at, float y)
        {
            Id = id; Kind = kind; pos = lastPos = goalPos = at; yaw = goalYaw = y;
            Root = new GameObject("Township Hunts " + kind + " " + id);
            Root.transform.position = at;
            BuildFromSculpt();
        }

        // ---------- the sculpted models (beasts.bin, made by sculpt/gen.py) ----------
        sealed class Node { public string Name; public int Parent; public Vector3 Pos; }
        sealed class Part { public int Node; public bool Glow; public Color Col; public Mesh Mesh; }
        sealed class Model { public Texture2D Tex; public Material Mat; public List<Node> Nodes = new List<Node>(); public List<Part> Parts = new List<Part>(); }
        static Model[] models;

        static void LoadModels()
        {
            if (models != null) return;
            models = new Model[3];
            using (var s = typeof(BeastView).Assembly.GetManifestResourceStream("TownshipHunts.beasts.bin"))
            using (var r = new System.IO.BinaryReader(s))
            {
                if (new string(r.ReadChars(4)) != "BST1") throw new System.Exception("bad beasts.bin");
                int n = r.ReadInt32();
                for (int k = 0; k < n && k < 3; k++)
                {
                    var m = new Model();
                    var png = r.ReadBytes(r.ReadInt32());
                    m.Tex = new Texture2D(2, 2, TextureFormat.RGB24, true) { name = ((BeastKind)k) + " paint", wrapMode = TextureWrapMode.Clamp };
                    ImageConversion.LoadImage(m.Tex, png);
                    int nn = r.ReadInt32();
                    for (int i = 0; i < nn; i++)
                        m.Nodes.Add(new Node { Name = new string(r.ReadChars(r.ReadInt32())), Parent = r.ReadInt32(), Pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()) });
                    int np = r.ReadInt32();
                    for (int i = 0; i < np; i++)
                    {
                        var part = new Part { Node = r.ReadInt32(), Glow = r.ReadByte() != 0 };
                        part.Col = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        int nv = r.ReadInt32(), ni = r.ReadInt32();
                        var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var uv = new Vector2[nv];
                        for (int j = 0; j < nv; j++)
                        {
                            pos[j] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                            nrm[j] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                            uv[j] = new Vector2(r.ReadSingle(), r.ReadSingle());
                        }
                        var idx = new int[ni];
                        for (int j = 0; j < ni; j++) idx[j] = r.ReadInt32();
                        var mesh = new Mesh { name = ((BeastKind)k) + " " + m.Nodes[part.Node].Name };
                        if (nv > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                        mesh.vertices = pos; mesh.normals = nrm; mesh.uv = uv; mesh.triangles = idx;
                        mesh.RecalculateBounds();
                        part.Mesh = mesh;
                        m.Parts.Add(part);
                    }
                    if (lit == null) { lit = Shader.Find("Township Tale/Cheap/SimpleStandard") ?? Shader.Find("Standard"); unlit = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? lit; }
                    m.Mat = new Material(lit) { name = ((BeastKind)k) + " paint", mainTexture = m.Tex, color = Color.white };
                    if (m.Mat.HasProperty("_Glossiness")) m.Mat.SetFloat("_Glossiness", k == 1 ? 0.2f : 0.08f);
                    models[k] = m;
                }
            }
        }

        void BuildFromSculpt()
        {
            LoadModels();
            var m = models[(int)Kind];
            tinted = new Material(m.Mat);
            var made = new Transform[m.Nodes.Count];
            for (int i = 0; i < m.Nodes.Count; i++)
            {
                var nd = m.Nodes[i];
                var t = new GameObject(nd.Name).transform;
                t.SetParent(nd.Parent < 0 ? Root.transform : made[nd.Parent], false);
                t.localPosition = nd.Pos;
                made[i] = t;
                switch (nd.Name)
                {
                    case "Body": body = t; break;
                    case "Head": case "Front": head = t; break;
                    case "Jaw": jaw = t; break;
                    case "Tail": tail = t; break;
                    case "Hip":
                        legs.Add(t);
                        int li = legs.Count - 1;
                        legPhase.Add(Kind == BeastKind.Shalecrawler ? (((li % 2 == 0) == ((li / 2) % 2 == 0)) ? 0f : Mathf.PI) : (li == 0 || li == 3 ? 0f : Mathf.PI));
                        break;
                    case "Arm": case "Pincer": claws.Add(t); break;
                }
            }
            foreach (var part in m.Parts)
            {
                var go = new GameObject(part.Glow ? "Glow" : "Skin");
                go.transform.SetParent(made[part.Node], false);
                go.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
                var rr = go.AddComponent<MeshRenderer>();
                if (part.Glow)
                {
                    Material gm;
                    if (!glowMats.TryGetValue(part.Col, out gm)) glowMats[part.Col] = gm = new Material(unlit) { color = part.Col };
                    rr.sharedMaterial = gm;
                }
                else { rr.sharedMaterial = tinted; rends.Add(rr); }
            }
            switch (Kind)
            {
                case BeastKind.Bramblehorn:
                    Hitbox(body, new Vector3(0f, 0.05f, 0f), new Vector3(1.6f, 1.6f, 3.2f));
                    Hitbox(head, new Vector3(0f, 0f, 0.55f), new Vector3(0.9f, 0.9f, 1.4f));
                    break;
                case BeastKind.Shalecrawler:
                    Hitbox(body, Vector3.zero, new Vector3(2.9f, 1.3f, 2.5f));
                    Hitbox(head, new Vector3(0f, 0.1f, 0.7f), new Vector3(2.2f, 1.0f, 1.8f));
                    break;
                default:
                    Hitbox(body, new Vector3(0f, 0.05f, -0.1f), new Vector3(0.8f, 1.0f, 2.3f));
                    Hitbox(head, new Vector3(0f, 0f, 0.45f), new Vector3(0.55f, 0.6f, 1.1f));
                    break;
            }
        }

        // ---------- updates from the server ----------

        public void Set(Vector3 p, float y, BeastPhase ph, float hp, float spd)
        {
            goalPos = p; goalYaw = y; HpFrac = hp; speed = spd;
            if (ph != Phase) { Phase = ph; phaseAt = Time.time; }
        }

        public void Act(string what)
        {
            act = what; actAt = Time.time;
            if (what == "hurt") hurtAt = Time.time;
        }

        public void Destroy() { if (Root != null) Object.Destroy(Root); }

        // ---------- animation ----------

        public void Animate(float dt)
        {
            if (Root == null) return;
            float now = Time.time;
            pos = Vector3.Lerp(pos, goalPos, 1f - Mathf.Exp(-dt * 10f));
            yaw = Mathf.LerpAngle(yaw, goalYaw, 1f - Mathf.Exp(-dt * 10f));
            Root.transform.position = pos;
            Root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            float moved = (pos - lastPos).magnitude / Mathf.Max(dt, 0.001f);
            lastPos = pos;

            float gait = Kind == BeastKind.Shalecrawler ? 5.5f : Kind == BeastKind.Gloomstalker ? 3.2f : 2.6f;
            walk += moved * dt * gait;
            float swing = Mathf.Clamp01(moved / 2.5f);
            float tA = now - actAt;

            if (Phase == BeastPhase.Dead)
            {
                // roll onto its side and settle
                float k = Mathf.Clamp01((now - phaseAt) / 1.2f);
                body.localRotation = Quaternion.Euler(0f, 0f, Mathf.SmoothStep(0f, Kind == BeastKind.Shalecrawler ? 10f : 82f, k));
                body.localPosition = new Vector3(0f, BodyY() * Mathf.Lerp(1f, Kind == BeastKind.Shalecrawler ? 0.55f : 0.45f, k), 0f);
                for (int i = 0; i < legs.Count; i++) legs[i].localRotation = Quaternion.Slerp(legs[i].localRotation, Quaternion.Euler(30f * (i % 2 == 0 ? 1 : -1), 0f, 0f), dt * 2f);
                Tint(now);
                return;
            }

            // legs
            for (int i = 0; i < legs.Count; i++)
            {
                float s = Mathf.Sin(walk + legPhase[i]);
                if (Kind == BeastKind.Shalecrawler)
                {
                    float side = i % 2 == 0 ? 1f : -1f;
                    legs[i].localRotation = Quaternion.Euler(0f, s * 22f * swing, Mathf.Max(0f, Mathf.Cos(walk + legPhase[i])) * 14f * swing * side);
                }
                else
                {
                    legs[i].localRotation = Quaternion.Euler(s * 34f * swing, 0f, 0f);
                    var knee = legs[i].Find("Knee");
                    if (knee != null) knee.localRotation = Quaternion.Euler(Mathf.Max(0f, -Mathf.Cos(walk + legPhase[i])) * -40f * swing, 0f, 0f);
                }
            }

            // body: breathing, stride bob, and each one's own moves
            float breathe = Mathf.Sin(now * 1.7f + Id) * 0.025f;
            float bob = Mathf.Abs(Mathf.Sin(walk)) * 0.07f * swing;
            float bodyPitch = 0f, headPitch = Mathf.Sin(now * 0.9f + Id) * 4f, jawOpen = 0f, crouch = 0f, bodyRoll = 0f;

            switch (Phase)
            {
                case BeastPhase.Windup:
                    if (Kind == BeastKind.Bramblehorn) { headPitch = 25f; crouch = 0.12f; legs[(int)(now * 6f) % 2 == 0 ? 0 : 1].localRotation = Quaternion.Euler(-30f, 0f, 0f); } // lowers its horns and paws the ground
                    else if (Kind == BeastKind.Gloomstalker) { crouch = 0.25f; headPitch = 10f; jawOpen = 15f; }
                    else { crouch = -0.25f; bodyPitch = -12f; } // rears up
                    break;
                case BeastPhase.Special:
                    if (Kind == BeastKind.Bramblehorn) { headPitch = 32f; bodyPitch = 4f; }
                    else if (Kind == BeastKind.Gloomstalker) { bodyPitch = -15f; jawOpen = 35f; }
                    else { bodyPitch = Mathf.Lerp(-12f, 6f, Mathf.Clamp01((now - phaseAt) / 0.25f)); crouch = Mathf.Lerp(-0.25f, 0.15f, Mathf.Clamp01((now - phaseAt) / 0.25f)); }
                    break;
                case BeastPhase.Attack:
                    float k = Mathf.Clamp01((now - phaseAt) / 0.6f);
                    float strike = Mathf.Sin(k * Mathf.PI);
                    if (Kind == BeastKind.Bramblehorn) { headPitch = 35f * strike - 20f * (1f - k) * (k < 0.5f ? 1f : 0f); jawOpen = 10f * strike; }
                    else if (Kind == BeastKind.Gloomstalker) { headPitch = 20f * strike; jawOpen = 40f * strike; }
                    break;
                case BeastPhase.Winded:
                    headPitch = 28f; crouch = 0.1f; breathe *= 3f; jawOpen = 18f + Mathf.Sin(now * 8f) * 6f;
                    break;
            }
            if (act == "roar" && tA < 1.4f) { headPitch = -25f * Mathf.Sin(Mathf.Clamp01(tA / 1.4f) * Mathf.PI); jawOpen = 45f * Mathf.Sin(Mathf.Clamp01(tA / 1.4f) * Mathf.PI); }
            if (now - hurtAt < 0.25f) bodyRoll = Mathf.Sin((now - hurtAt) * 40f) * 4f;

            body.localPosition = new Vector3(0f, BodyY() - crouch + bob + breathe, 0f);
            body.localRotation = Quaternion.Euler(bodyPitch, 0f, bodyRoll);
            if (head != null && Kind != BeastKind.Shalecrawler) head.localRotation = Quaternion.Euler(headPitch, Mathf.Sin(now * 0.6f + Id) * 6f, 0f);
            if (jaw != null) jaw.localRotation = Quaternion.Euler(jawOpen, 0f, 0f);
            if (tail != null) tail.localRotation = Quaternion.Euler(Mathf.Sin(now * 1.3f) * 6f, Mathf.Sin(walk * 0.5f + now) * 14f, 0f);

            // Shalecrawler pincers
            for (int i = 0; i + 1 < claws.Count; i += 2)
            {
                float s = i == 0 ? 1f : -1f;
                float snap = 0f, lift = Mathf.Sin(now * 1.1f + i) * 5f;
                if (Phase == BeastPhase.Attack) { float k2 = Mathf.Clamp01((now - phaseAt) / 0.6f); lift = -35f * Mathf.Sin(k2 * Mathf.PI); snap = k2 < 0.45f ? 35f : 0f; }
                else if (Phase == BeastPhase.Windup) { lift = -55f; snap = 30f; }
                else snap = 8f + Mathf.Sin(now * 3f + i) * 6f;
                claws[i].localRotation = Quaternion.Euler(lift, -10f * s, 0f);
                claws[i + 1].localRotation = Quaternion.Euler(snap, 0f, 0f);
            }
            Tint(now);
        }

        float BodyY() { return Kind == BeastKind.Bramblehorn ? 1.85f : Kind == BeastKind.Shalecrawler ? 0.95f : 1.15f; }

        void Tint(float now)
        {
            float h = Mathf.Clamp01(1f - (now - hurtAt) / 0.3f);
            if (tinted != null) tinted.color = Color.Lerp(Color.white, new Color(1f, 0.45f, 0.38f), h * 0.7f);
        }
    }

    // Reports weapon and arrow hits on a beast to the server, the same way the Emberwyrm does.
    public sealed class BeastHitbox : MonoBehaviour
    {
        public int Id;
        void OnTriggerEnter(Collider other)
        {
            var rb = other.attachedRigidbody;
            if (rb == null || rb.transform.IsChildOf(transform.root)) return;
            var c = other.bounds.center;
            float speed = Mathf.Max(rb.velocity.magnitude, rb.GetPointVelocity(c).magnitude);
            if (speed > 18f) { ClientHalf.ReportBeastHit(Id, c, speed, true); return; }
            var cam = Camera.main;
            if (cam == null || (c - cam.transform.position).sqrMagnitude > 3.5f * 3.5f || speed < 3f) return;
            float mult = 1f;
            var hb = rb.GetComponent<Hingeblade>();
            if (hb != null && hb.HeldLocally) { mult = hb.Strike(); if (mult <= 0f) return; }
            ClientHalf.ReportBeastHit(Id, c, speed, false, mult);
        }
    }
}
