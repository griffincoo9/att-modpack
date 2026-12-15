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
            switch (kind)
            {
                case BeastKind.Bramblehorn: BuildBramblehorn(); break;
                case BeastKind.Shalecrawler: BuildShalecrawler(); break;
                default: BuildGloomstalker(); break;
            }
        }

        // ---------- Bramblehorn: bark hide, mossy back, pale branching horns, amber eyes ----------
        void BuildBramblehorn()
        {
            Color bark = new Color(0.37f, 0.26f, 0.18f), barkDark = new Color(0.26f, 0.18f, 0.13f), moss = new Color(0.36f, 0.45f, 0.21f),
                  horn = new Color(0.8f, 0.72f, 0.56f), snout = new Color(0.52f, 0.4f, 0.29f), hoof = new Color(0.17f, 0.14f, 0.12f), amber = new Color(1f, 0.7f, 0.22f);
            body = Pivot(Root.transform, "Body", new Vector3(0f, 1.85f, 0f));
            Piece(body, "Hide", Vector3.zero, Shapes.Lump(new Vector3(0.74f, 0.7f, 1.4f), 9, 6, 0.06f, 11), bark);
            Piece(body, "Shoulders", new Vector3(0f, 0.12f, 0.75f), Shapes.Lump(new Vector3(0.78f, 0.74f, 0.7f), 8, 5, 0.06f, 16), bark);
            Piece(body, "Moss", new Vector3(0f, 0.5f, 0.05f), Shapes.Lump(new Vector3(0.64f, 0.34f, 1.3f), 9, 5, 0.16f, 12), moss);
            Piece(body, "Belly", new Vector3(0f, -0.34f, 0.1f), Shapes.Lump(new Vector3(0.54f, 0.36f, 1.05f), 8, 4, 0.05f, 13), barkDark);
            for (int i = 0; i < 5; i++) // little saplings growing out of the moss
                Piece(body, "Sprig", new Vector3((i % 2 == 0 ? 0.25f : -0.3f), 0.78f, -0.8f + i * 0.38f), Shapes.Spike(Vector3.zero, new Vector3(0.05f * (i - 2), 0.35f + 0.08f * (i % 3), 0f), 0.06f, 4), moss * 0.85f);

            head = Pivot(body, "Head", new Vector3(0f, 0.35f, 1.4f));
            Piece(head, "Skull", new Vector3(0f, 0f, 0.42f), Shapes.Lump(new Vector3(0.4f, 0.42f, 0.6f), 8, 5, 0.07f, 14), bark);
            jaw = Pivot(head, "Jaw", new Vector3(0f, -0.18f, 0.55f));
            Piece(jaw, "Snout", new Vector3(0f, 0f, 0.38f), Shapes.Lump(new Vector3(0.27f, 0.2f, 0.36f), 7, 4, 0.05f, 15), snout);
            Piece(head, "EyeL", new Vector3(0.25f, 0.12f, 0.72f), Shapes.Lump(Vector3.one * 0.06f, 6, 3, 0f, 1), amber, true);
            Piece(head, "EyeR", new Vector3(-0.25f, 0.12f, 0.72f), Shapes.Lump(Vector3.one * 0.06f, 6, 3, 0f, 1), amber, true);
            for (int s = -1; s <= 1; s += 2)
            {
                var a = new Vector3(0.22f * s, 0.32f, 0.35f); var mid = new Vector3(0.62f * s, 0.95f, 0.15f); var top = new Vector3(0.82f * s, 1.45f, -0.25f);
                Piece(head, "Horn", Vector3.zero, Shapes.Limb(a, mid, 0.1f, 0.07f, 5), horn);
                Piece(head, "Horn", Vector3.zero, Shapes.Limb(mid, top, 0.07f, 0.02f, 5), horn);
                Piece(head, "Tine", Vector3.zero, Shapes.Limb(mid, mid + new Vector3(0.38f * s, 0.12f, 0.42f), 0.05f, 0.01f, 4), horn);
                Piece(head, "Tine", Vector3.zero, Shapes.Limb(Vector3.Lerp(mid, top, 0.5f), Vector3.Lerp(mid, top, 0.5f) + new Vector3(-0.1f * s, 0.4f, 0.25f), 0.04f, 0.01f, 4), horn);
                Piece(head, "Ear", new Vector3(0.36f * s, 0.18f, 0.2f), Shapes.Spike(Vector3.zero, new Vector3(0.28f * s, 0.05f, -0.2f), 0.08f, 4), barkDark);
            }
            Hitbox(head, new Vector3(0f, 0f, 0.5f), new Vector3(0.9f, 0.9f, 1.3f));

            for (int i = 0; i < 4; i++)
            {
                float sx = i % 2 == 0 ? 0.56f : -0.56f, sz = i < 2 ? 0.95f : -0.95f;
                var hip = Pivot(body, "Hip", new Vector3(sx * 0.9f, -0.25f, sz));
                Piece(hip, "Haunch", new Vector3(0f, 0.05f, 0f), Shapes.Lump(new Vector3(0.3f, 0.42f, 0.38f), 7, 5, 0.04f, 25 + i), bark);
                Piece(hip, "Thigh", Vector3.zero, Shapes.Limb(new Vector3(0f, 0.1f, 0f), new Vector3(0f, -0.82f, i < 2 ? 0.04f : -0.06f), 0.24f, 0.15f, 6), bark);
                var knee = Pivot(hip, "Knee", new Vector3(0f, -0.82f, i < 2 ? 0.04f : -0.06f));
                Piece(knee, "Shin", Vector3.zero, Shapes.Limb(Vector3.zero, new Vector3(0f, -0.7f, 0.04f), 0.14f, 0.11f, 6), barkDark);
                Piece(knee, "Hoof", new Vector3(0f, -0.74f, 0.06f), Shapes.Lump(new Vector3(0.16f, 0.1f, 0.19f), 6, 3, 0.04f, 20 + i), hoof);
                legs.Add(hip); legPhase.Add(i == 0 || i == 3 ? 0f : Mathf.PI);
            }
            tail = Pivot(body, "Tail", new Vector3(0f, 0.15f, -1.45f));
            Piece(tail, "Tail", Vector3.zero, Shapes.Limb(Vector3.zero, new Vector3(0f, -0.55f, -0.6f), 0.13f, 0.04f, 5), bark);
            Piece(tail, "Tuft", new Vector3(0f, -0.6f, -0.66f), Shapes.Lump(new Vector3(0.17f, 0.22f, 0.17f), 6, 4, 0.25f, 30), moss);
            Hitbox(body, Vector3.zero, new Vector3(1.7f, 1.7f, 3.2f));
        }

        // ---------- Shalecrawler: slate shell, sandy underside, blue crystals, six legs, two pincers ----------
        void BuildShalecrawler()
        {
            Color slate = new Color(0.39f, 0.41f, 0.43f), slateDark = new Color(0.27f, 0.28f, 0.3f), sand = new Color(0.5f, 0.42f, 0.32f),
                  crystal = new Color(0.4f, 0.66f, 0.9f), eye = new Color(0.55f, 0.95f, 0.9f);
            body = Pivot(Root.transform, "Body", new Vector3(0f, 0.95f, 0f));
            Piece(body, "Shell", Vector3.zero, Shapes.Lump(new Vector3(1.35f, 0.58f, 1.15f), 10, 5, 0.12f, 40), slate);
            Piece(body, "Rim", new Vector3(0f, -0.15f, 0f), Shapes.Lump(new Vector3(1.45f, 0.2f, 1.25f), 10, 3, 0.1f, 41), slateDark);
            Piece(body, "Under", new Vector3(0f, -0.3f, 0.05f), Shapes.Lump(new Vector3(1.1f, 0.32f, 0.95f), 8, 4, 0.06f, 42), sand);
            var rnd = new System.Random(43);
            for (int i = 0; i < 9; i++) // crystal growths along the back
            {
                float x = ((float)rnd.NextDouble() - 0.5f) * 1.5f, z = ((float)rnd.NextDouble() - 0.5f) * 1.3f;
                float h = 0.35f + (float)rnd.NextDouble() * 0.6f;
                var tip = new Vector3(x * 0.25f, h, z * 0.15f);
                Piece(body, "Crystal", new Vector3(x, 0.42f - Mathf.Abs(x) * 0.15f, z), Shapes.Spike(Vector3.zero, tip, 0.1f + (float)rnd.NextDouble() * 0.08f, 5), crystal, i % 3 == 0);
            }
            head = Pivot(body, "Front", new Vector3(0f, 0.05f, 1.0f));
            for (int s = -1; s <= 1; s += 2)
            {
                Piece(head, "Stalk", Vector3.zero, Shapes.Limb(new Vector3(0.25f * s, 0.15f, 0f), new Vector3(0.32f * s, 0.6f, 0.12f), 0.05f, 0.04f, 4), slateDark);
                Piece(head, "Eye", new Vector3(0.32f * s, 0.64f, 0.12f), Shapes.Lump(Vector3.one * 0.07f, 6, 3, 0f, 2), eye, true);
                var arm = Pivot(head, "Arm", new Vector3(0.7f * s, 0f, 0.1f));
                Piece(arm, "Upper", Vector3.zero, Shapes.Limb(Vector3.zero, new Vector3(0.3f * s, 0.12f, 0.75f), 0.18f, 0.15f, 5), slate);
                var claw = Pivot(arm, "Claw", new Vector3(0.3f * s, 0.12f, 0.75f));
                Piece(claw, "Palm", new Vector3(0f, 0f, 0.22f), Shapes.Lump(new Vector3(0.3f, 0.25f, 0.38f), 7, 4, 0.05f, 50 + s), slate);
                Piece(claw, "Jaw", new Vector3(0f, 0.06f, 0.42f), Shapes.Spike(Vector3.zero, new Vector3(-0.08f * s, 0.08f, 0.62f), 0.14f, 4), slateDark);
                var lower = Pivot(claw, "Pincer", new Vector3(0f, -0.08f, 0.42f));
                Piece(lower, "Jaw", Vector3.zero, Shapes.Spike(Vector3.zero, new Vector3(-0.08f * s, -0.05f, 0.52f), 0.11f, 4), slateDark);
                claws.Add(arm); claws.Add(lower);
            }
            Hitbox(head, new Vector3(0f, 0.1f, 0.7f), new Vector3(2.2f, 1.0f, 1.8f));
            for (int i = 0; i < 6; i++)
            {
                int s = i % 2 == 0 ? 1 : -1; float z = 0.55f - (i / 2) * 0.55f;
                var hip = Pivot(body, "Hip", new Vector3(1.05f * s, -0.12f, z));
                Piece(hip, "Upper", Vector3.zero, Shapes.Limb(Vector3.zero, new Vector3(0.55f * s, 0.35f, 0f), 0.11f, 0.09f, 5), slate);
                var knee = Pivot(hip, "Knee", new Vector3(0.55f * s, 0.35f, 0f));
                Piece(knee, "Lower", Vector3.zero, Shapes.Limb(Vector3.zero, new Vector3(0.28f * s, -1.15f, 0f), 0.09f, 0.03f, 5), slateDark);
                legs.Add(hip); legPhase.Add((i % 2 == 0) == ((i / 2) % 2 == 0) ? 0f : Mathf.PI);
            }
            Hitbox(body, Vector3.zero, new Vector3(2.8f, 1.3f, 2.4f));
        }

        // ---------- Gloomstalker: lean dusk-violet hound with phantom-blue stripes ----------
        void BuildGloomstalker()
        {
            Color fur = new Color(0.2f, 0.18f, 0.26f), furDark = new Color(0.13f, 0.12f, 0.17f), mane = new Color(0.28f, 0.25f, 0.36f), glowBlue = new Color(0.45f, 0.82f, 1f);
            body = Pivot(Root.transform, "Body", new Vector3(0f, 1.15f, 0f));
            Piece(body, "Chest", new Vector3(0f, 0.05f, 0.45f), Shapes.Lump(new Vector3(0.38f, 0.48f, 0.58f), 8, 5, 0.05f, 60), fur);
            Piece(body, "Waist", new Vector3(0f, 0.1f, -0.5f), Shapes.Lump(new Vector3(0.26f, 0.3f, 0.62f), 8, 5, 0.05f, 61), furDark);
            Piece(body, "Haunch", new Vector3(0f, 0.02f, -0.85f), Shapes.Lump(new Vector3(0.33f, 0.36f, 0.32f), 7, 5, 0.05f, 66), fur);
            Piece(body, "Mane", new Vector3(0f, 0.38f, 0.5f), Shapes.Lump(new Vector3(0.38f, 0.28f, 0.55f), 8, 4, 0.3f, 62), mane);
            for (int i = 0; i < 6; i++) // glowing stripes down the spine
                Piece(body, "Stripe", new Vector3(0f, 0.38f - i * 0.02f, 0.2f - i * 0.22f), Shapes.Lump(new Vector3(0.28f - i * 0.02f, 0.035f, 0.05f), 6, 3, 0f, 3), glowBlue, true);
            for (int i = 0; i < 4; i++)
                Piece(body, "Spine", new Vector3(0f, 0.5f - i * 0.04f, 0.6f - i * 0.3f), Shapes.Spike(Vector3.zero, new Vector3(0f, 0.25f, -0.15f), 0.06f, 4), furDark);

            head = Pivot(body, "Head", new Vector3(0f, 0.3f, 1.05f));
            Piece(head, "Skull", new Vector3(0f, 0f, 0.25f), Shapes.Lump(new Vector3(0.28f, 0.28f, 0.38f), 7, 5, 0.07f, 63), fur);
            Piece(head, "Muzzle", new Vector3(0f, -0.06f, 0.68f), Shapes.Lump(new Vector3(0.14f, 0.13f, 0.38f), 6, 4, 0.03f, 64), furDark);
            Piece(head, "Nose", new Vector3(0f, -0.02f, 1.04f), Shapes.Lump(new Vector3(0.06f, 0.05f, 0.05f), 6, 3, 0f, 67), furDark);
            jaw = Pivot(head, "Jaw", new Vector3(0f, -0.16f, 0.4f));
            Piece(jaw, "Jaw", new Vector3(0f, 0f, 0.3f), Shapes.Lump(new Vector3(0.12f, 0.05f, 0.34f), 6, 3, 0.03f, 65), furDark);
            for (int s = -1; s <= 1; s += 2)
            {
                Piece(head, "Ear", new Vector3(0.16f * s, 0.2f, 0.1f), Shapes.Spike(Vector3.zero, new Vector3(0.08f * s, 0.42f, -0.18f), 0.08f, 4), mane);
                Piece(head, "Eye", new Vector3(0.14f * s, 0.08f, 0.5f), Shapes.Lump(new Vector3(0.05f, 0.035f, 0.05f), 6, 3, 0f, 4), glowBlue, true);
            }
            Hitbox(head, new Vector3(0f, 0f, 0.35f), new Vector3(0.6f, 0.6f, 1.0f));
            for (int i = 0; i < 4; i++)
            {
                float sx = i % 2 == 0 ? 0.3f : -0.3f, sz = i < 2 ? 0.55f : -0.75f;
                var hip = Pivot(body, "Hip", new Vector3(sx, -0.15f, sz));
                Piece(hip, "Thigh", Vector3.zero, Shapes.Limb(new Vector3(0f, 0.1f, 0f), new Vector3(0f, -0.5f, i < 2 ? 0.05f : -0.15f), 0.15f, 0.09f, 5), fur);
                var knee = Pivot(hip, "Knee", new Vector3(0f, -0.5f, i < 2 ? 0.05f : -0.15f));
                Piece(knee, "Shin", Vector3.zero, Shapes.Limb(Vector3.zero, new Vector3(0f, -0.5f, i < 2 ? 0f : 0.15f), 0.08f, 0.06f, 5), furDark);
                Piece(knee, "Paw", new Vector3(0f, -0.52f, i < 2 ? 0.05f : 0.2f), Shapes.Lump(new Vector3(0.1f, 0.05f, 0.14f), 6, 3, 0.05f, 70 + i), furDark);
                legs.Add(hip); legPhase.Add(i == 0 || i == 3 ? 0f : Mathf.PI);
            }
            tail = Pivot(body, "Tail", new Vector3(0f, 0.1f, -1.05f));
            Piece(tail, "Tail", Vector3.zero, Shapes.Limb(Vector3.zero, new Vector3(0f, 0.15f, -0.95f), 0.09f, 0.03f, 5), furDark);
            Piece(tail, "Wisp", new Vector3(0f, 0.17f, -1.0f), Shapes.Lump(new Vector3(0.09f, 0.09f, 0.16f), 6, 3, 0.2f, 5), glowBlue, true);
            Hitbox(body, new Vector3(0f, 0.05f, 0f), new Vector3(0.9f, 1.0f, 2.2f));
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
