// How the Hermit looks and moves in each player's game: the sculpted model (hermit.bin, made by sculpt/hermit.py)
// in A Township Tale's own shader, floating like the game's people, animated here in code.
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace TownshipHermit
{
    public sealed class HermitView
    {
        public GameObject Root;
        Transform body, head, eyes, handL, handR, lantern, mark, broom, book, sparks;
        TextMeshPro markText;
        Light lamp;
        Material skin, eyeMat;
        readonly List<Renderer> rends = new List<Renderer>();
        public Voice Voice;
        bool custom; Anim.Player anim;

        Vector3 pos, goalPos, lastPos; float yaw, goalYaw;
        public Mode M = Mode.Walk; float modeAt; public float Speed, LookYaw; public int ChoreKind = -1; public string Target = "";
        float walk, hurtAt = -9f, markAt = -9f, lanternSwing, lanternVel, nextChoreSound;
        Vector3 lastHandL;

        static Shader lit, unlit;

        // ---------- the model ----------
        sealed class Node { public string Name; public int Parent; public Vector3 Pos; }
        sealed class Part { public int Node; public bool Glow; public Color Col; public Mesh Mesh; }
        static Texture2D tex; static Material mat; static List<Node> nodes; static List<Part> parts;

        static void Shaders()
        {
            if (lit != null) return;
            lit = Shader.Find("Township Tale/Cheap/SimpleStandard") ?? Shader.Find("Standard");
            unlit = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? lit;
        }

        static void Load()
        {
            if (nodes != null) return;
            Shaders();
            nodes = new List<Node>(); parts = new List<Part>();
            using (var s = typeof(HermitView).Assembly.GetManifestResourceStream("TownshipHermit.hermit.bin"))
            using (var r = new System.IO.BinaryReader(s))
            {
                if (new string(r.ReadChars(4)) != "BST1") throw new System.Exception("bad hermit.bin");
                r.ReadInt32();
                var png = r.ReadBytes(r.ReadInt32());
                tex = new Texture2D(2, 2, TextureFormat.RGB24, true) { name = "Hermit paint", wrapMode = TextureWrapMode.Clamp };
                ImageConversion.LoadImage(tex, png);
                int nn = r.ReadInt32();
                for (int i = 0; i < nn; i++) nodes.Add(new Node { Name = new string(r.ReadChars(r.ReadInt32())), Parent = r.ReadInt32(), Pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()) });
                int np = r.ReadInt32();
                for (int i = 0; i < np; i++)
                {
                    var part = new Part { Node = r.ReadInt32(), Glow = r.ReadByte() != 0 };
                    part.Col = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    int nv = r.ReadInt32(), ni = r.ReadInt32();
                    var p = new Vector3[nv]; var n = new Vector3[nv]; var uv = new Vector2[nv];
                    for (int j = 0; j < nv; j++)
                    {
                        p[j] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        n[j] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        uv[j] = new Vector2(r.ReadSingle(), r.ReadSingle());
                    }
                    var idx = new int[ni]; for (int j = 0; j < ni; j++) idx[j] = r.ReadInt32();
                    var mesh = new Mesh { name = "Hermit " + nodes[part.Node].Name };
                    mesh.vertices = p; mesh.normals = n; mesh.uv = uv; mesh.triangles = idx; mesh.RecalculateBounds();
                    part.Mesh = mesh; parts.Add(part);
                }
            }
            mat = new Material(lit) { name = "Hermit paint", mainTexture = tex, color = Color.white };
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.06f);
        }

        public HermitView(Vector3 at, float y)
        {
            Load();
            pos = goalPos = lastPos = at; yaw = goalYaw = y;
            Root = new GameObject("Township Hermit");
            Root.transform.position = at;
            skin = new Material(mat);
            var made = new Transform[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                var nd = nodes[i];
                var t = new GameObject(nd.Name).transform;
                t.SetParent(nd.Parent < 0 ? Root.transform : made[nd.Parent], false);
                t.localPosition = nd.Pos; made[i] = t;
                switch (nd.Name)
                {
                    case "Body": body = t; break; case "Head": head = t; break; case "Eyes": eyes = t; break;
                    case "HandL": handL = t; break; case "HandR": handR = t; break; case "Lantern": lantern = t; break;
                }
            }
            foreach (var part in parts)
            {
                var go = new GameObject(part.Glow ? "Glow" : "Skin");
                go.transform.SetParent(made[part.Node], false);
                go.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
                var rr = go.AddComponent<MeshRenderer>();
                if (part.Glow)
                {
                    var gm = new Material(unlit) { color = part.Col };
                    if (nodes[part.Node].Name == "Eyes") eyeMat = gm;
                    rr.sharedMaterial = gm;
                }
                else { rr.sharedMaterial = skin; rends.Add(rr); }
            }

            // the lantern's light
            var lg = new GameObject("Lantern light"); lg.transform.SetParent(lantern, false); lg.transform.localPosition = new Vector3(0f, -0.17f, 0f);
            lamp = lg.AddComponent<Light>(); lamp.type = LightType.Point; lamp.color = new Color(1f, 0.72f, 0.4f); lamp.range = 7f; lamp.intensity = 1.3f; lamp.shadows = LightShadows.None;

            // props for his chores, shown only while he does them
            broom = Prop("Broom", handR);
            Piece(broom, PrimitiveType.Cylinder, new Vector3(0f, -0.35f, 0.05f), new Vector3(0.035f, 0.62f, 0.035f), Quaternion.Euler(-10f, 0f, 0f), new Color(0.55f, 0.4f, 0.24f));
            Piece(broom, PrimitiveType.Cube, new Vector3(0f, -0.98f, 0.16f), new Vector3(0.22f, 0.24f, 0.07f), Quaternion.Euler(-10f, 0f, 0f), new Color(0.78f, 0.66f, 0.38f));
            book = Prop("Book", handR);
            Piece(book, PrimitiveType.Cube, new Vector3(-0.1f, 0.0f, 0.05f), new Vector3(0.22f, 0.03f, 0.16f), Quaternion.Euler(-35f, 0f, 0f), new Color(0.42f, 0.18f, 0.14f));
            Piece(book, PrimitiveType.Cube, new Vector3(-0.1f, 0.012f, 0.05f), new Vector3(0.2f, 0.028f, 0.15f), Quaternion.Euler(-35f, 0f, 0f), new Color(0.9f, 0.85f, 0.72f));
            sparks = Prop("Dizzy", head);
            for (int i = 0; i < 3; i++)
            {
                var sp = GameObject.CreatePrimitive(PrimitiveType.Sphere); Object.Destroy(sp.GetComponent<Collider>());
                sp.transform.SetParent(sparks, false); sp.transform.localScale = Vector3.one * 0.05f;
                sp.GetComponent<Renderer>().sharedMaterial = new Material(unlit) { color = new Color(1f, 0.92f, 0.5f) };
            }

            // "!" and "?" over his head
            var mk = new GameObject("Mark"); mk.transform.SetParent(Root.transform, false); mk.transform.localPosition = new Vector3(0f, 2.25f, 0f); mark = mk.transform;
            markText = mk.AddComponent<TextMeshPro>();
            markText.fontSize = 6f; markText.alignment = TextAlignmentOptions.Center; markText.rectTransform.sizeDelta = new Vector2(1f, 1f);
            markText.color = new Color(1f, 0.85f, 0.4f); markText.text = "";
            var f = ClientHalf.Font(); if (f != null) markText.font = f;

            // hits: a weapon or anything thrown hard enough stuns him
            var hb = new GameObject("Hitbox"); hb.transform.SetParent(Root.transform, false);
            var c = hb.AddComponent<BoxCollider>(); c.isTrigger = true; c.center = new Vector3(0f, 1.15f, 0f); c.size = new Vector3(0.75f, 1.6f, 0.65f);
            var rb = hb.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
            hb.AddComponent<HermitHitbox>();

            // a custom look from UserData\TownshipHermit, if one is set
            var holder = new GameObject("Custom"); holder.transform.SetParent(body, false); holder.transform.localPosition = new Vector3(0f, -1f, 0f);
            var made2 = CustomModel.Make(holder.transform, lit);
            if (made2 != null)
            {
                custom = true;
                if (CustomModel.HasAnimations)
                {
                    // it moves itself: hang it off the root so the code-made leaning and bobbing stay out of it
                    holder.transform.SetParent(Root.transform, false); holder.transform.localPosition = Vector3.zero;
                    anim = new Anim.Player(made2, Glb.Clips);
                }
                foreach (var t in new[] { body, head, eyes, handL, handR, lantern })
                    foreach (Transform ch in t) { var mr = ch.GetComponent<MeshRenderer>(); if (mr != null && ch.name != "Custom") mr.enabled = false; }
                lamp.enabled = Config.CustomLantern.Value;
            }
            else Object.Destroy(holder);

            Voice = new Voice(head, null, 30f);
            lastHandL = handL.position;
        }

        static Transform Prop(string name, Transform on)
        {
            var t = new GameObject(name).transform; t.SetParent(on, false); t.gameObject.SetActive(false); return t;
        }

        void Piece(Transform on, PrimitiveType kind, Vector3 at, Vector3 scale, Quaternion rot, Color col)
        {
            var g = GameObject.CreatePrimitive(kind); Object.Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(on, false); g.transform.localPosition = at; g.transform.localScale = scale; g.transform.localRotation = rot;
            var m = new Material(lit) { color = col }; if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.05f);
            g.GetComponent<Renderer>().sharedMaterial = m;
        }

        // ---------- updates from the server ----------
        public void Set(Vector3 p, float y, Mode m, float spd, float look, int chore, string target)
        {
            if ((p - goalPos).sqrMagnitude > 25f) { pos = p; lastPos = p; } // he was moved; don't slide across the map
            goalPos = p; goalYaw = y; Speed = spd; LookYaw = look; ChoreKind = chore; Target = target;
            if (m != M) { M = m; modeAt = Time.time; }
        }

        public void Act(string what)
        {
            float now = Time.time;
            switch (what)
            {
                case "spot": Mark("!", new Color(1f, 0.3f, 0.2f)); Voice.Play(Synth.Sting, 0.9f); break;
                case "hear": Mark("?", new Color(1f, 0.85f, 0.4f)); Voice.Play(Synth.Huh, 0.8f); break;
                case "search": Voice.Play(Synth.Grumble, 0.7f, 0.9f); break;
                case "lose": case "calm": Voice.Play(Synth.Grumble, 0.6f); break;
                case "angry": Mark("!", new Color(1f, 0.5f, 0.2f)); Voice.Play(Synth.Grumble, 0.9f, 0.8f); break;
                case "stun": hurtAt = now; Voice.Play(Synth.Bonk, 1f); break;
                case "bump": hurtAt = now; Voice.Play(Synth.Grumble, 0.5f, 1.2f); break;
                case "catch": Voice.Play(Synth.Grab, 1f); break;
                case "door": Voice.Play(Synth.Creak, 0.7f); break;
            }
        }

        void Mark(string s, Color c) { markText.text = s; markText.color = c; markAt = Time.time; }

        public void Destroy() { if (Voice != null) Voice.Destroy(); if (Root != null) Object.Destroy(Root); }

        // ---------- animation ----------
        public void Animate(float dt)
        {
            if (Root == null) return;
            float now = Time.time, tm = now - modeAt;
            pos = Vector3.Lerp(pos, goalPos, 1f - Mathf.Exp(-dt * 10f));
            yaw = Mathf.LerpAngle(yaw, goalYaw, 1f - Mathf.Exp(-dt * 10f));
            Root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            float moved = (pos - lastPos).magnitude / Mathf.Max(dt, 0.001f); lastPos = pos;
            walk += moved * dt * 3.2f;
            float run = Mathf.Clamp01(moved / 4f), stride = Mathf.Clamp01(moved / 1.5f);

            // body: floats and bobs like the game's people, leans into a run
            float bob = Mathf.Sin(now * 2.1f) * 0.025f + Mathf.Abs(Mathf.Sin(walk)) * 0.04f * stride;
            float pitch = run * 16f, roll = Mathf.Sin(walk) * 3f * stride, bodyYaw = 0f;
            float headPitch = Mathf.Sin(now * 0.7f) * 3f, headYaw = LookYaw + Mathf.Sin(now * 0.37f) * 8f * (1f - run);
            var L = new Vector3(-0.36f, 0.05f, 0.26f); var R = new Vector3(0.36f, 0.05f, 0.26f);
            Quaternion rotL = Quaternion.identity, rotR = Quaternion.identity;
            float swing = Mathf.Sin(walk) * 0.09f * stride;
            L.z += swing; R.z -= swing;
            bool showBroom = false, showBook = false;
            Color eye = new Color(0.12f, 0.1f, 0.08f);

            switch (M)
            {
                case Mode.Chore:
                    switch (ChoreKind)
                    {
                        case 0: // sweep: broom in the right hand, side to side
                            showBroom = true; float sw = Mathf.Sin(tm * 2.6f);
                            R = new Vector3(0.12f + sw * 0.18f, 0.05f, 0.38f); rotR = Quaternion.Euler(0f, sw * 25f, -sw * 18f);
                            L = new Vector3(-0.3f, 0.1f, 0.25f); pitch = 14f; headPitch = 22f; bodyYaw = sw * 6f;
                            if (now >= nextChoreSound) { nextChoreSound = now + Mathf.PI / 2.6f; Voice.Play(Synth.Brush, 0.4f); }
                            break;
                        case 1: // tinker: busy hands in front
                            R = new Vector3(0.12f + Mathf.Sin(tm * 7f) * 0.04f, -0.05f + Mathf.Abs(Mathf.Sin(tm * 5f)) * 0.06f, 0.42f);
                            L = new Vector3(-0.14f, -0.08f + Mathf.Sin(tm * 3f) * 0.03f, 0.42f);
                            rotR = Quaternion.Euler(-60f, 0f, 0f); rotL = Quaternion.Euler(-50f, 0f, 0f); pitch = 18f; headPitch = 28f;
                            if (now >= nextChoreSound) { nextChoreSound = now + 0.6f + Random.value * 0.9f; Voice.Play(Synth.Clink, 0.35f, 0.8f + Random.value * 0.4f); }
                            break;
                        case 2: // look out of the window, hands behind his back
                            L = new Vector3(-0.12f, -0.02f, -0.3f); R = new Vector3(0.12f, -0.02f, -0.3f);
                            headYaw += Mathf.Sin(tm * 0.5f) * 25f; headPitch = -4f; pitch = -3f;
                            break;
                        case 3: // read a book
                            showBook = true; R = new Vector3(0.12f, 0.2f, 0.36f); L = new Vector3(-0.16f, 0.2f, 0.34f);
                            rotR = Quaternion.Euler(-40f, 0f, 0f); rotL = Quaternion.Euler(-40f, 0f, 0f); headPitch = 26f + Mathf.Sin(tm * 0.6f) * 4f;
                            break;
                        case 4: // warm his hands
                            float rub = Mathf.Sin(tm * 6f) * 0.04f;
                            L = new Vector3(-0.1f + rub, 0.05f, 0.46f); R = new Vector3(0.1f - rub, 0.06f, 0.46f);
                            rotL = Quaternion.Euler(-80f, 0f, 0f); rotR = Quaternion.Euler(-80f, 0f, 0f); pitch = 8f;
                            break;
                        default: // a search spot: look about
                            headYaw += Mathf.Sin(tm * 1.2f) * 40f;
                            break;
                    }
                    if (Random.value < dt * 0.04f) Voice.Play(Synth.Grumble, 0.4f, 1.1f);
                    break;
                case Mode.Look: case Mode.Hunt: case Mode.Investigate:
                    // lantern held up and out, peering about
                    L = new Vector3(-0.22f, 0.38f, 0.42f); rotL = Quaternion.Euler(-30f, 0f, 0f);
                    headPitch = M == Mode.Look ? Mathf.Sin(tm * 0.9f) * 10f : 4f; eye = new Color(1f, 0.68f, 0.22f);
                    break;
                case Mode.Startled:
                    float st = Mathf.Clamp01(tm / 0.25f);
                    L.y += 0.25f * st; R.y += 0.25f * st; pitch = -10f * st; headPitch = -10f * st; eye = new Color(1f, 0.15f, 0.08f);
                    break;
                case Mode.Chase:
                    // reaching for you
                    float reach = Mathf.Sin(now * 9f) * 0.05f;
                    L = new Vector3(-0.26f, 0.36f + reach, 0.56f); R = new Vector3(0.26f, 0.36f - reach, 0.56f);
                    rotL = Quaternion.Euler(-85f, 0f, 0f); rotR = Quaternion.Euler(-85f, 0f, 0f); headPitch = -6f; eye = new Color(1f, 0.15f, 0.08f);
                    break;
                case Mode.Catch:
                    float g = Mathf.Clamp01(tm / 0.35f);
                    L = new Vector3(-0.2f + 0.1f * g, 0.32f, 0.5f + 0.3f * g); R = new Vector3(0.2f - 0.1f * g, 0.32f, 0.5f + 0.3f * g);
                    rotL = Quaternion.Euler(-85f, 0f, 0f); rotR = Quaternion.Euler(-85f, 0f, 0f); pitch = 22f * g; eye = new Color(1f, 0.15f, 0.08f);
                    break;
                case Mode.Stunned:
                    float w = tm * 5f;
                    pitch = 10f + Mathf.Sin(w) * 8f; roll = Mathf.Cos(w) * 12f; headPitch = 30f; headYaw = Mathf.Sin(w * 0.7f) * 30f;
                    L = new Vector3(-0.34f, -0.15f, 0.12f); R = new Vector3(0.34f, -0.15f, 0.12f);
                    break;
            }

            body.localPosition = new Vector3(0f, 1.0f + bob, 0f);
            body.localRotation = Quaternion.Euler(pitch, bodyYaw, roll);
            head.localRotation = Quaternion.Euler(headPitch, Mathf.Clamp(headYaw, -80f, 80f), 0f);
            float k = 1f - Mathf.Exp(-dt * 9f);
            handL.localPosition = Vector3.Lerp(handL.localPosition, L, k); handR.localPosition = Vector3.Lerp(handR.localPosition, R, k);
            handL.localRotation = Quaternion.Slerp(handL.localRotation, rotL, k); handR.localRotation = Quaternion.Slerp(handR.localRotation, rotR, k);
            if (custom) { showBroom = false; showBook = false; }
            if (broom.gameObject.activeSelf != showBroom) broom.gameObject.SetActive(showBroom);
            if (book.gameObject.activeSelf != showBook) book.gameObject.SetActive(showBook);

            // the lantern swings from his hand
            var hv = (handL.position - lastHandL) / Mathf.Max(dt, 0.001f); lastHandL = handL.position;
            var localV = Root.transform.InverseTransformDirection(hv);
            lanternVel += (-lanternSwing * 60f - localV.z * 25f) * dt; lanternVel *= Mathf.Exp(-dt * 3f); lanternSwing += lanternVel * dt;
            lantern.localRotation = Quaternion.Inverse(handL.localRotation) * Quaternion.Euler(Mathf.Clamp(lanternSwing * 60f, -45f, 45f) - pitch, 0f, 0f);
            lamp.intensity = 1.25f + Mathf.PerlinNoise(now * 6f, 0.3f) * 0.35f;

            // eyes, dizzy sparks, marks
            if (eyeMat != null) eyeMat.color = Color.Lerp(eyeMat.color, eye, k);
            bool dizzy = M == Mode.Stunned;
            if (sparks.gameObject.activeSelf != dizzy) sparks.gameObject.SetActive(dizzy);
            if (dizzy) for (int i = 0; i < sparks.childCount; i++) { float a = now * 4f + i * 2.094f; sparks.GetChild(i).localPosition = new Vector3(Mathf.Cos(a) * 0.22f, 0.32f + Mathf.Sin(a * 2f) * 0.03f, Mathf.Sin(a) * 0.22f); }
            float ma = now - markAt;
            if (markText.text.Length > 0)
            {
                if (ma > 1.6f) markText.text = "";
                else
                {
                    var cam = Camera.main;
                    if (cam != null) mark.rotation = Quaternion.LookRotation(mark.position - cam.transform.position);
                    float s = ma < 0.15f ? Mathf.Lerp(0.3f, 1.25f, ma / 0.15f) : Mathf.Lerp(1.25f, 1f, Mathf.Clamp01((ma - 0.15f) / 0.2f));
                    mark.localScale = Vector3.one * s;
                }
            }
            if (markText.font == null) { var f = ClientHalf.Font(); if (f != null) markText.font = f; }

            float h = Mathf.Clamp01(1f - (now - hurtAt) / 0.3f);
            skin.color = Color.Lerp(Color.white, new Color(1f, 0.5f, 0.45f), h * 0.6f);
            if (anim != null)
            {
                Anim.Act a; float sp = 1f;
                if (M == Mode.Stunned) a = Anim.Act.Stunned;
                else if (M == Mode.Catch) a = Anim.Act.Catch;
                else if (moved > 2.6f) { a = M == Mode.Chase ? Anim.Act.Chase : Anim.Act.Run; sp = Mathf.Clamp(moved / Mathf.Max(Config.RunSpeed.Value, 0.5f), 0.5f, 2f); }
                else if (moved > 0.25f) { a = Anim.Act.Walk; sp = Mathf.Clamp(moved / Mathf.Max(Config.WalkSpeed.Value, 0.3f), 0.5f, 2f); }
                else if (M == Mode.Chore) a = Anim.Act.Chore;
                else if (M == Mode.Look || M == Mode.Hunt || M == Mode.Investigate) a = Anim.Act.Search;
                else a = Anim.Act.Idle;
                if (a == Anim.Act.Walk || a == Anim.Act.Run || a == Anim.Act.Chase) sp *= Config.AnimSpeed.Value;
                anim.Play(a, sp, dt);
            }
            Voice.Loop(0f);
        }
    }

    // Reports hits on the Hermit to the server: a swung weapon close by, or anything thrown at him.
    public sealed class HermitHitbox : MonoBehaviour
    {
        void OnTriggerEnter(Collider other)
        {
            var rb = other.attachedRigidbody;
            if (rb == null || rb.transform.IsChildOf(transform.root)) return;
            var c = other.bounds.center;
            float speed = Mathf.Max(rb.velocity.magnitude, rb.GetPointVelocity(c).magnitude);
            if (speed < 2f) return;
            if (rb.GetComponentInParent<PlayerController>() != null && speed < 6f) return; // walking into him isn't a hit; a punch is
            var cam = Camera.main;
            bool thrown = speed > 16f || cam == null || (c - cam.transform.position).sqrMagnitude > 3f * 3f;
            ClientHalf.ReportHit(c, speed, thrown);
        }
    }
}
