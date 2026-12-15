// How the beasts look and move in each player's game: faceted low-poly shapes with flat shading and
// soft painted colours, in A Township Tale's own shader, animated in code.
using System.Collections.Generic;
using UnityEngine;

namespace TownshipHunts
{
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

        static void Tri(Vector3 a, Vector3 b, Vector3 c) { int i = v.Count; v.Add(a); v.Add(b); v.Add(c); t.Add(i); t.Add(i + 1); t.Add(i + 2); }
        static void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }

        // A rough faceted lump (body, head, rock). Each vertex pushed a little in or out so no two look alike.
        public static Mesh Lump(Vector3 radii, int around, int up, float rough, int seed)
        {
            var rnd = new System.Random(seed);
            var g = new Vector3[up + 1, around];
            for (int j = 0; j <= up; j++)
            {
                float lat = Mathf.PI * j / up - Mathf.PI / 2f;
                for (int i = 0; i < around; i++)
                {
                    float lon = Mathf.PI * 2f * i / around;
                    float k = (j == 0 || j == up) ? 1f : 1f + ((float)rnd.NextDouble() - 0.5f) * 2f * rough;
                    g[j, i] = new Vector3(Mathf.Cos(lat) * Mathf.Sin(lon) * radii.x, Mathf.Sin(lat) * radii.y, Mathf.Cos(lat) * Mathf.Cos(lon) * radii.z) * k;
                }
            }
            for (int j = 0; j < up; j++)
                for (int i = 0; i < around; i++)
                {
                    int n = (i + 1) % around;
                    if (j == 0) Tri(g[0, 0], g[1, n], g[1, i]);
                    else if (j == up - 1) Tri(g[j, i], g[j, n], g[up, 0]);
                    else Quad(g[j, i], g[j, n], g[j + 1, n], g[j + 1, i]);
                }
            return Finish("Lump");
        }

        // A tapered limb from a to b (horns, legs, tails).
        public static Mesh Limb(Vector3 a, Vector3 b, float ra, float rb, int sides)
        {
            var axis = (b - a).normalized;
            var side = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            var up = Vector3.Cross(side, axis);
            var ca = new Vector3[sides]; var cb = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float ang = Mathf.PI * 2f * i / sides;
                var dir = side * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                ca[i] = a + dir * ra; cb[i] = b + dir * rb;
            }
            for (int i = 0; i < sides; i++)
            {
                int n = (i + 1) % sides;
                Quad(ca[i], cb[i], cb[n], ca[n]);
                Tri(a - axis * ra * 0.6f, ca[i], ca[n]);
                if (rb > 0.001f) Tri(b + axis * rb * 0.6f, cb[n], cb[i]);
            }
            return Finish("Limb");
        }

        // A sharp spike (crystal, claw, ear).
        public static Mesh Spike(Vector3 baseAt, Vector3 tip, float r, int sides)
        {
            return Limb(baseAt, tip, r, 0f, sides);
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
        readonly List<Color> baseCols = new List<Color>();

        Vector3 pos, lastPos, goalPos; float yaw, goalYaw; public BeastPhase Phase; float phaseAt; float speed; float walk;
        float hurtAt = -9f, actAt = -9f; string act = "";
        public float HpFrac = 1f;

        static Shader lit, unlit;

        static Material Mat(Color c, bool glow)
        {
            if (lit == null) { lit = Shader.Find("Township Tale/Cheap/SimpleStandard") ?? Shader.Find("Standard"); unlit = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? lit; }
            var m = new Material(glow ? unlit : lit) { color = c };
            if (!glow && m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.08f);
            return m;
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
                r.sharedMaterial = Mat(col, glow);
                if (!glow) { rends.Add(r); baseCols.Add(col); }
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
            body = Pivot(Root.transform, "Body", new Vector3(0f, 1.65f, 0f));
            Piece(body, "Hide", Vector3.zero, Shapes.Lump(new Vector3(0.85f, 0.78f, 1.55f), 9, 6, 0.08f, 11), bark);
            Piece(body, "Moss", new Vector3(0f, 0.5f, -0.05f), Shapes.Lump(new Vector3(0.72f, 0.36f, 1.3f), 9, 5, 0.18f, 12), moss);
            Piece(body, "Belly", new Vector3(0f, -0.38f, 0.1f), Shapes.Lump(new Vector3(0.6f, 0.4f, 1.1f), 8, 4, 0.06f, 13), barkDark);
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
                var hip = Pivot(body, "Hip", new Vector3(sx, -0.3f, sz));
                Piece(hip, "Thigh", Vector3.zero, Shapes.Limb(new Vector3(0f, 0.1f, 0f), new Vector3(0f, -0.72f, 0f), 0.26f, 0.17f, 6), bark);
                var knee = Pivot(hip, "Knee", new Vector3(0f, -0.72f, 0f));
                Piece(knee, "Shin", Vector3.zero, Shapes.Limb(Vector3.zero, new Vector3(0f, -0.6f, 0.04f), 0.16f, 0.12f, 6), barkDark);
                Piece(knee, "Hoof", new Vector3(0f, -0.64f, 0.06f), Shapes.Lump(new Vector3(0.17f, 0.09f, 0.2f), 6, 3, 0.05f, 20 + i), hoof);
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
                var arm = Pivot(head, "Arm", new Vector3(0.72f * s, -0.05f, -0.05f));
                Piece(arm, "Upper", Vector3.zero, Shapes.Limb(Vector3.zero, new Vector3(0.25f * s, 0.05f, 0.65f), 0.16f, 0.13f, 5), slate);
                var claw = Pivot(arm, "Claw", new Vector3(0.25f * s, 0.05f, 0.65f));
                Piece(claw, "Palm", new Vector3(0f, 0f, 0.15f), Shapes.Lump(new Vector3(0.22f, 0.18f, 0.28f), 7, 4, 0.06f, 50 + s), slate);
                Piece(claw, "Jaw", new Vector3(0f, 0.04f, 0.3f), Shapes.Spike(Vector3.zero, new Vector3(-0.05f * s, 0.06f, 0.45f), 0.1f, 4), slateDark);
                var lower = Pivot(claw, "Pincer", new Vector3(0f, -0.06f, 0.3f));
                Piece(lower, "Jaw", Vector3.zero, Shapes.Spike(Vector3.zero, new Vector3(-0.05f * s, -0.04f, 0.38f), 0.08f, 4), slateDark);
                claws.Add(arm); claws.Add(lower);
            }
            Hitbox(head, new Vector3(0f, 0f, 0.3f), new Vector3(2.0f, 0.9f, 1.2f));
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
            Piece(body, "Chest", new Vector3(0f, 0.05f, 0.45f), Shapes.Lump(new Vector3(0.45f, 0.5f, 0.65f), 8, 5, 0.08f, 60), fur);
            Piece(body, "Waist", new Vector3(0f, 0.05f, -0.45f), Shapes.Lump(new Vector3(0.34f, 0.36f, 0.62f), 8, 5, 0.08f, 61), furDark);
            Piece(body, "Mane", new Vector3(0f, 0.38f, 0.5f), Shapes.Lump(new Vector3(0.38f, 0.28f, 0.55f), 8, 4, 0.3f, 62), mane);
            for (int i = 0; i < 6; i++) // glowing stripes down the spine
                Piece(body, "Stripe", new Vector3(0f, 0.38f - i * 0.02f, 0.2f - i * 0.22f), Shapes.Lump(new Vector3(0.28f - i * 0.02f, 0.035f, 0.05f), 6, 3, 0f, 3), glowBlue, true);
            for (int i = 0; i < 4; i++)
                Piece(body, "Spine", new Vector3(0f, 0.5f - i * 0.04f, 0.6f - i * 0.3f), Shapes.Spike(Vector3.zero, new Vector3(0f, 0.25f, -0.15f), 0.06f, 4), furDark);

            head = Pivot(body, "Head", new Vector3(0f, 0.3f, 1.05f));
            Piece(head, "Skull", new Vector3(0f, 0f, 0.25f), Shapes.Lump(new Vector3(0.28f, 0.28f, 0.38f), 7, 5, 0.07f, 63), fur);
            Piece(head, "Muzzle", new Vector3(0f, -0.05f, 0.6f), Shapes.Lump(new Vector3(0.17f, 0.15f, 0.28f), 6, 4, 0.05f, 64), furDark);
            jaw = Pivot(head, "Jaw", new Vector3(0f, -0.16f, 0.4f));
            Piece(jaw, "Jaw", new Vector3(0f, 0f, 0.2f), Shapes.Lump(new Vector3(0.14f, 0.06f, 0.26f), 6, 3, 0.04f, 65), furDark);
            for (int s = -1; s <= 1; s += 2)
            {
                Piece(head, "Ear", new Vector3(0.16f * s, 0.2f, 0.1f), Shapes.Spike(Vector3.zero, new Vector3(0.08f * s, 0.42f, -0.18f), 0.08f, 4), mane);
                Piece(head, "Eye", new Vector3(0.15f * s, 0.07f, 0.52f), Shapes.Lump(new Vector3(0.05f, 0.035f, 0.05f), 6, 3, 0f, 4), glowBlue, true);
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

        float BodyY() { return Kind == BeastKind.Bramblehorn ? 1.65f : Kind == BeastKind.Shalecrawler ? 0.95f : 1.15f; }

        void Tint(float now)
        {
            float h = Mathf.Clamp01(1f - (now - hurtAt) / 0.3f);
            for (int i = 0; i < rends.Count; i++)
                if (rends[i] != null) rends[i].material.color = Color.Lerp(baseCols[i], new Color(0.85f, 0.25f, 0.18f), h * 0.6f);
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
