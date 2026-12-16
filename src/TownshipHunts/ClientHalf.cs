// Client half: the notices on the hunt board, the ember that leads to the monster, and carving.
// Everything is drawn with the game's own shader and font so it sits in the world like the rest of ATT.
using System;
using System.Collections.Generic;
using Alta.Networking;
using GriffinShared;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace TownshipHunts
{
    public static class ClientHalf
    {
        struct In { public uint Kind; public string Body; }

        static Connection server;
        static float nextHello; static int helloTries;
        static readonly Queue<In> inbox = new Queue<In>();

        // state from the server
        static int activeIndex = -1; static string taker = ""; static float endsAt; static string[] status = new string[0];

        static GameObject boardRoot;
        static readonly List<Notice> notices = new List<Notice>();
        static TextMeshPro headerText, footerText;
        static GameObject ember; static TextMeshPro emberLabel; static Vector3 emberGoal; static bool emberOn;
        static readonly Dictionary<int, CarcassView> carcasses = new Dictionary<int, CarcassView>();
        static readonly Dictionary<int, BeastView> beasts = new Dictionary<int, BeastView>();
        static float lastBeastHit;
        static TMP_FontAsset font; static bool fontLooked;
        static Material paper, wood, glow, ink;

        sealed class Notice { public int Index; public GameObject Go; public TextMeshPro Text; public Renderer Paper; public float ArmedUntil; }
        sealed class CarcassView { public int Id; public GameObject Go; public TextMeshPro Label; public int Left; public HuntDef Def; }

        // ---------- network ----------

        public static void Patch(HarmonyLib.Harmony harmony)
        {
            var t = Wire.FindType("ConnectToServerUtility");
            var m = t == null ? null : AccessTools.Method(t, "SetupConnectionToServer");
            if (m == null) { Main.Log.Error("Township Hunts: SetupConnectionToServer not found; the board won't show."); return; }
            harmony.Patch(m, null, new HarmonyMethod(typeof(ClientHalf), nameof(SetupPostfix)));
        }

        static void SetupPostfix(Connection connection)
        {
            server = connection; helloTries = 0; nextHello = 0f;
            connection.SetHandler((MessageType)Wire.WireType, Receive);
            ClearAll();
        }

        static void Receive(Connection c, Alta.Serialization.Stream s)
        {
            uint ver = 0, kind = 0; string body = null;
            try { Wire.Codec(s, ref ver, ref kind, ref body); } catch { return; }
            if (ver != Wire.Ver || body == null || body.Length > 600) return;
            lock (inbox) if (inbox.Count < 128) inbox.Enqueue(new In { Kind = kind, Body = body });
        }

        static void Send(uint kind, string body) { if (server != null) Wire.Send(server, kind, body); }

        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (server != null && now >= nextHello) { nextHello = now + (helloTries < 6 ? 5f : 20f); helloTries++; Send(Wire.KHello, "1"); }
            for (int i = 0; i < 32; i++)
            {
                In m;
                lock (inbox) { if (inbox.Count == 0) break; m = inbox.Dequeue(); }
                try { Handle(m); } catch (Exception ex) { Main.Log.Warning("Township Hunts: " + ex.Message); }
            }
            Animate(now);
        }

        static void Handle(In m)
        {
            if (helloTries < 6) helloTries = 6; // the server answered; keep checking in now and then
            var p = m.Body.Split(',');
            float[] f;
            switch (m.Kind)
            {
                case Wire.KBoard:
                    if (m.Body == "none") { if (boardRoot != null) UnityEngine.Object.Destroy(boardRoot); boardRoot = null; notices.Clear(); }
                    else if (Wire.Floats(p, 0, 4, out f)) BuildBoard(new Vector3(f[0], f[1], f[2]), f[3]);
                    break;
                case Wire.KState: ReadState(m.Body); RefreshBoard(); break;
                case Wire.KTarget:
                    if (m.Body == "none") emberOn = false;
                    else if (Wire.Floats(p, 1, 3, out f))
                    {
                        int idx; int.TryParse(p[0], out idx);
                        emberGoal = new Vector3(f[0], f[1], f[2]);
                        if (!emberOn || ember == null) { MakeEmber(); ember.transform.position = emberGoal; }
                        emberOn = true;
                        if (idx >= 0 && idx < Defs.All.Count) emberLabel.text = Defs.All[idx].Name;
                    }
                    break;
                case Wire.KCarcass:
                    if (p.Length >= 6 && Wire.Floats(p, 1, 3, out f))
                    {
                        int id, left, idx;
                        int.TryParse(p[0], out id); int.TryParse(p[4], out left); int.TryParse(p[5], out idx);
                        ShowCarcass(id, new Vector3(f[0], f[1], f[2]), left, idx >= 0 && idx < Defs.All.Count ? Defs.All[idx] : null);
                    }
                    break;
                case Wire.KCarcassGone:
                    { int id; if (int.TryParse(m.Body, out id)) RemoveCarcass(id); }
                    break;
                case Wire.KBeast:
                    if (p.Length >= 9 && Wire.Floats(p, 2, 7, out f))
                    {
                        int id, kind; int.TryParse(p[0], out id); int.TryParse(p[1], out kind);
                        BeastView bv;
                        var at = new Vector3(f[0], f[1], f[2]);
                        if (!beasts.TryGetValue(id, out bv)) { bv = new BeastView(id, (BeastKind)Mathf.Clamp(kind, 0, 2), at, f[3]); beasts[id] = bv; }
                        bv.Set(at, f[3], (BeastPhase)(int)f[4], f[5], f[6]);
                    }
                    break;
                case Wire.KBeastAct:
                    if (p.Length >= 2) { int id; BeastView bv; if (int.TryParse(p[0], out id) && beasts.TryGetValue(id, out bv)) bv.Act(p[1]); }
                    break;
                case Wire.KBeastGone:
                    { int id; BeastView bv; if (int.TryParse(m.Body, out id) && beasts.TryGetValue(id, out bv)) { bv.Destroy(); beasts.Remove(id); } }
                    break;
                case Wire.KFormOut:
                    { uint id; if (p.Length >= 2 && uint.TryParse(p[0], out id)) Hingeblade.SetRemoteForm(id, p[1] == "1"); }
                    break;
                case Wire.KBurstFx:
                    if (Wire.Floats(p, 0, 4, out f)) { var at = new Vector3(f[0], f[1], f[2]); var cam = Camera.main; if (cam == null || (cam.transform.position - at).sqrMagnitude > 1f) BurstFx.Play(at, f[3]); }
                    break;
                case Wire.KSay:
                    if (!GameMessage.Say(m.Body, 4f)) Main.Log.Msg(m.Body);
                    break;
            }
        }

        static void ReadState(string body)
        {
            var parts = body.Split('|');
            if (parts.Length < 5) return;
            int.TryParse(parts[0], out activeIndex);
            taker = parts[1];
            int secs; int.TryParse(parts[2], out secs);
            endsAt = Time.realtimeSinceStartup + secs;
            status = parts[4].Split(';');
        }

        static void ClearAll()
        {
            held = null; heldBy = null;
            if (boardRoot != null) UnityEngine.Object.Destroy(boardRoot);
            boardRoot = null; notices.Clear();
            emberOn = false;
            foreach (var c in carcasses.Values) if (c.Go != null) UnityEngine.Object.Destroy(c.Go);
            carcasses.Clear();
            foreach (var b in beasts.Values) b.Destroy();
            beasts.Clear();
        }

        // ---------- look ----------

        static void Materials()
        {
            if (paper != null) return;
            var lit = Shader.Find("Township Tale/Cheap/SimpleStandard") ?? Shader.Find("Standard");
            paper = new Material(lit) { color = new Color(0.82f, 0.72f, 0.53f) };
            wood = new Material(lit) { color = new Color(0.36f, 0.24f, 0.15f) };
            ink = new Material(lit) { color = new Color(0.55f, 0.2f, 0.12f) };
            var unlit = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? lit;
            glow = new Material(unlit) { color = new Color(1f, 0.55f, 0.18f, 0.95f) };
        }

        static TMP_FontAsset Font()
        {
            if (fontLooked) return font;
            fontLooked = true;
            // the font the game's own world text uses most
            var counts = new Dictionary<TMP_FontAsset, int>();
            foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
                if (t != null && t.font != null) { int n; counts.TryGetValue(t.font, out n); counts[t.font] = n + 1; }
            int best = 0;
            foreach (var kv in counts) if (kv.Value > best) { best = kv.Value; font = kv.Key; }
            if (font == null) fontLooked = false; // try again later, once the world has loaded
            return font;
        }

        static TextMeshPro Text(Transform parent, Vector3 local, float size, Color color, TextAlignmentOptions align, float width, float height)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            var t = go.AddComponent<TextMeshPro>();
            var fa = Font(); if (fa != null) t.font = fa;
            t.fontSize = size; t.color = color; t.alignment = align;
            t.enableWordWrapping = true;
            t.rectTransform.sizeDelta = new Vector2(width, height);
            return t;
        }

        static GameObject Block(Transform parent, Vector3 local, Vector3 size, Material mat, string name)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            UnityEngine.Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local; go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        // ---------- the board ----------

        static Vector3 builtAt; static float builtYaw;

        static void BuildBoard(Vector3 pos, float yaw)
        {
            if (boardRoot != null && (builtAt - pos).sqrMagnitude < 0.0001f && Mathf.Abs(builtYaw - yaw) < 0.01f) { RefreshBoard(); return; }
            builtAt = pos; builtYaw = yaw;
            held = null; heldBy = null;
            Materials();
            if (boardRoot != null) UnityEngine.Object.Destroy(boardRoot);
            notices.Clear();
            boardRoot = new GameObject("Township Hunts board notices");
            boardRoot.transform.position = pos;
            boardRoot.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var r = boardRoot.transform;
            // the notices hang on a plank frame in front of the game's quest board
            const float z = 0.16f;
            Block(r, new Vector3(0f, 1.62f, z - 0.03f), new Vector3(1.5f, 1.05f, 0.03f), wood, "Backing");
            headerText = Text(r, new Vector3(0f, 2.05f, z - 0.01f), 1.6f, new Color(0.95f, 0.86f, 0.66f), TextAlignmentOptions.Center, 1.4f, 0.16f);
            headerText.text = "<b>HUNTS</b>";
            headerText.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            footerText = Text(r, new Vector3(0f, 1.15f, z - 0.01f), 0.75f, new Color(0.95f, 0.86f, 0.66f), TextAlignmentOptions.Center, 1.4f, 0.1f);
            footerText.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            int shown = 0;
            for (int i = 0; i < Defs.All.Count; i++)
            {
                float x = -0.54f + 0.36f * shown;
                var card = new GameObject("Notice " + Defs.All[i].Key);
                card.transform.SetParent(r, false);
                card.transform.localPosition = new Vector3(x, 1.6f, z - 0.01f);
                card.transform.localRotation = Quaternion.Euler(0f, 0f, (shown % 2 == 0 ? 2f : -2.5f));
                var sheet = Block(card.transform, Vector3.zero, new Vector3(0.32f, 0.72f, 0.004f), paper, "Paper");
                Block(card.transform, new Vector3(0f, 0.33f, 0.006f), new Vector3(0.025f, 0.025f, 0.012f), wood, "Pin");
                var t = Text(card.transform, new Vector3(0f, -0.01f, 0.004f), 0.42f, new Color(0.2f, 0.13f, 0.08f), TextAlignmentOptions.Top, 0.28f, 0.64f);
                t.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                var col = card.AddComponent<BoxCollider>();
                col.isTrigger = true; col.size = new Vector3(0.32f, 0.72f, 0.08f);
                var rb = card.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
                var touch = card.AddComponent<Touch>(); touch.Index = i;
                notices.Add(new Notice { Index = i, Go = card, Text = t, Paper = sheet.GetComponent<Renderer>() });
                shown++;
            }
            RefreshBoard();
        }

        static void RefreshBoard()
        {
            if (boardRoot == null) return;
            string me = MyName();
            foreach (var n in notices)
            {
                var d = Defs.All[n.Index];
                string st = n.Index < status.Length ? status[n.Index] : "";
                bool hidden = st == "missing";
                n.Go.SetActive(!hidden);
                if (hidden) continue;
                string foot;
                if (activeIndex == n.Index)
                {
                    int mins = Mathf.Max(0, Mathf.CeilToInt((endsAt - Time.realtimeSinceStartup) / 60f));
                    bool mine = string.Equals(taker, me, StringComparison.OrdinalIgnoreCase);
                    foot = "<color=#7a2a14><b>Taken by " + taker + "</b>\n" + mins + " min left</color>" + (mine ? "\n<size=80%>Grab twice to give up</size>" : "\n<size=80%>Go help them!</size>");
                }
                else if (st.StartsWith("rest")) foot = "<color=#5a4a3a>Recently hunted.\nBack in " + st.Substring(4).Trim() + " min</color>";
                else if (st.StartsWith("tamed")) foot = "<color=#5a4a3a>" + Cap(st) + ".\nNot to be hunted.</color>";
                else if (activeIndex >= 0) foot = "<color=#5a4a3a>Another hunt\nis underway.</color>";
                else foot = "<b>Grab to take</b>";
                n.Text.text = "<b><size=130%>" + d.Name + "</size></b>\n\n" + d.Blurb + "\n\n<size=85%>Reward: " + d.Coins + " gold each, carve " + "its remains</size>\n\n" + foot;
                n.Paper.sharedMaterial = (activeIndex == n.Index) ? ink : paper;
                if (activeIndex == n.Index) n.Text.color = new Color(0.97f, 0.9f, 0.75f); else n.Text.color = new Color(0.2f, 0.13f, 0.08f);
            }
            if (footerText != null) footerText.text = activeIndex >= 0 ? "Follow the ember to your quarry" : "Grab a notice to begin a hunt";
        }

        static string Cap(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        static string MyName()
        {
            try { var p = Player.Current; return p == null || p.UserInfo == null ? "" : p.UserInfo.Username ?? ""; } catch { return ""; }
        }

        public static void Touched(int index)
        {
            if (held != null && held.Index != index) return;
            var n = notices.Find(x => x.Index == index);
            if (n == null) return;
            float now = Time.realtimeSinceStartup;
            if (activeIndex == index && string.Equals(taker, MyName(), StringComparison.OrdinalIgnoreCase))
            {
                if (now < n.ArmedUntil) { Send(Wire.KGiveUp, "1"); n.ArmedUntil = 0f; }
                else { n.ArmedUntil = now + 3f; GameMessage.Say("Grab the notice again to give up the hunt.", 3f); }
                return;
            }
            if (activeIndex == index) return;
            Send(Wire.KTake, index.ToString());
        }

        // ---------- the ember that leads you ----------

        static void MakeEmber()
        {
            Materials();
            if (ember != null) return;
            ember = new GameObject("Township Hunts ember");
            var core = Block(ember.transform, Vector3.zero, Vector3.one * 0.35f, glow, "Core");
            core.transform.localRotation = Quaternion.Euler(45f, 0f, 45f);
            var l = ember.AddComponent<Light>();
            l.type = LightType.Point; l.color = new Color(1f, 0.5f, 0.15f); l.range = 8f; l.intensity = 2.2f; l.shadows = LightShadows.None;
            emberLabel = Text(ember.transform, new Vector3(0f, 0.6f, 0f), 3f, new Color(1f, 0.82f, 0.55f), TextAlignmentOptions.Center, 6f, 0.6f);
        }

        public static void ReportBeastHit(int id, Vector3 at, float speed, bool arrow, float mult = 1f)
        {
            float now = Time.realtimeSinceStartup;
            if (now - lastBeastHit < 0.2f) return;
            lastBeastHit = now;
            Send(Wire.KBeastHit, id + "," + Wire.V(at) + "," + Wire.F(speed) + "," + (arrow ? "1" : "0") + "," + Wire.F(mult));
        }

        public static void SendForm(uint entity, bool blade) { Send(Wire.KForm, entity + "," + (blade ? "1" : "0")); }
        public static void SendStrike(uint entity, float speed, float mult) { Send(Wire.KStrike, entity + "," + Wire.F(speed) + "," + Wire.F(mult)); }
        public static void SendBowShot(uint entity, int stage, Vector3 v) { Send(Wire.KBow, entity + "," + stage + "," + Wire.V(v)); }
        public static void SendBurst(Vector3 at, float heat) { Send(Wire.KBurst, Wire.V(at) + "," + Wire.F(heat)); }

        // ---------- grabbing a notice off the board ----------
        static readonly List<Interactor> hands = new List<Interactor>();
        static readonly Dictionary<Interactor, bool> wasGrip = new Dictionary<Interactor, bool>();
        static float nextHandLook;
        static Notice held; static Interactor heldBy; static Vector3 heldPos; static Quaternion heldRot;

        static void Hands(float now)
        {
            if (boardRoot == null) return;
            if (now >= nextHandLook || hands.Exists(h => h == null))
            {
                nextHandLook = now + 2f;
                hands.Clear();
                foreach (var it in UnityEngine.Object.FindObjectsOfType<Interactor>())
                    if (it != null && it.IsLocal) hands.Add(it);
            }
            foreach (var h in hands)
            {
                if (h == null) continue;
                bool grip = false;
                try { var ri = h.Input != null ? h.Input.RawInput : null; grip = ri != null && ((ri.Grab != null && ri.Grab.State) || ri.GrabAxis > 0.6f); } catch { }
                bool was; wasGrip.TryGetValue(h, out was); wasGrip[h] = grip;
                var point = h.InteractionPoint != null ? h.InteractionPoint : h.transform;
                if (grip && !was && held == null && !h.IsInteracting)
                {
                    Notice best = null; float bd = 0.22f;
                    foreach (var n in notices)
                    {
                        if (!n.Go.activeSelf) continue;
                        float d = Vector3.Distance(n.Go.transform.TransformPoint(Vector3.zero), point.position);
                        var local = n.Go.transform.InverseTransformPoint(point.position);
                        if (Mathf.Abs(local.x) < 0.22f && Mathf.Abs(local.y) < 0.42f && Mathf.Abs(local.z) < 0.2f) d = Mathf.Min(d, Mathf.Abs(local.z));
                        if (d < bd) { bd = d; best = n; }
                    }
                    if (best != null) Grab(best, h, point);
                }
                else if (!grip && was && heldBy == h) Release();
            }
        }

        static void Grab(Notice n, Interactor h, Transform point)
        {
            held = n; heldBy = h;
            heldPos = n.Go.transform.localPosition; heldRot = n.Go.transform.localRotation;
            n.Go.transform.SetParent(point, true);
            try { if (h.Controller != null) h.Controller.TriggerHaptic(0.4f, 0.06f, 80f); } catch { }
            Touched(n.Index);
        }

        static void Release()
        {
            var n = held; held = null; heldBy = null;
            if (n == null || n.Go == null) return;
            if (boardRoot == null) { UnityEngine.Object.Destroy(n.Go); return; }
            n.Go.transform.SetParent(boardRoot.transform, false);   // goes back up on the board, now showing who took it
            n.Go.transform.localPosition = heldPos; n.Go.transform.localRotation = heldRot;
            RefreshBoard();
        }

        static void Animate(float now)
        {
            Hands(now);
            foreach (var b in beasts.Values) b.Animate(Time.deltaTime);
            if (Font() != null && boardRoot != null && headerText != null && headerText.font != font) BuildBoardFonts();
            if (boardRoot != null && Mathf.Repeat(now, 5f) < Time.unscaledDeltaTime) RefreshBoard(); // minutes left
            var cam = Camera.main;
            if (ember != null)
            {
                ember.SetActive(emberOn);
                if (emberOn)
                {
                    ember.transform.position = Vector3.Lerp(ember.transform.position, emberGoal + Vector3.up * Mathf.Sin(now * 2f) * 0.25f, 1f - Mathf.Exp(-Time.deltaTime * 3f));
                    ember.transform.GetChild(0).Rotate(0f, 90f * Time.deltaTime, 0f, Space.World);
                    if (cam != null)
                    {
                        float dist = Vector3.Distance(cam.transform.position, ember.transform.position);
                        // stays readable far away, gets out of the way up close
                        float s = Mathf.Clamp(dist / 25f, 1f, 8f);
                        ember.transform.localScale = Vector3.one * s;
                        emberLabel.gameObject.SetActive(dist > 10f);
                        emberLabel.text = emberLabel.text.Split('\n')[0] + "\n<size=70%>" + Mathf.RoundToInt(dist) + " m</size>";
                        emberLabel.transform.rotation = Quaternion.LookRotation(emberLabel.transform.position - cam.transform.position);
                    }
                }
            }
            foreach (var c in carcasses.Values)
            {
                if (c.Go == null) continue;
                for (int i = 0; i < c.Go.transform.childCount; i++)
                {
                    var ch = c.Go.transform.GetChild(i);
                    if (ch.name == "Spark") ch.localPosition = new Vector3(ch.localPosition.x, 0.15f + Mathf.Repeat(now * 0.3f + i * 0.37f, 1f) * 0.9f, ch.localPosition.z);
                }
                if (cam != null && c.Label != null) c.Label.transform.rotation = Quaternion.LookRotation(c.Label.transform.position - cam.transform.position);
            }
        }

        static void BuildBoardFonts()
        {
            if (headerText != null) headerText.font = font;
            if (footerText != null) footerText.font = font;
            foreach (var n in notices) n.Text.font = font;
            if (emberLabel != null) emberLabel.font = font;
            foreach (var c in carcasses.Values) if (c.Label != null) c.Label.font = font;
        }

        // ---------- carving ----------

        static void ShowCarcass(int id, Vector3 at, int left, HuntDef def)
        {
            Materials();
            CarcassView v;
            if (!carcasses.TryGetValue(id, out v))
            {
                v = new CarcassView { Id = id, Def = def };
                v.Go = new GameObject("Township Hunts remains " + id);
                v.Go.transform.position = at;
                float size = def == null ? 1.5f : 1.2f * Mathf.Max(1f, def.Scale);
                for (int i = 0; i < 6; i++)
                {
                    var sp = Block(v.Go.transform, new Vector3(Mathf.Cos(i * 1.05f) * 0.5f * size, 0.2f, Mathf.Sin(i * 1.05f) * 0.5f * size), Vector3.one * 0.05f, glow, "Spark");
                    sp.transform.localRotation = Quaternion.Euler(45f, i * 30f, 45f);
                }
                var l = v.Go.AddComponent<Light>();
                l.type = LightType.Point; l.color = new Color(1f, 0.55f, 0.2f); l.range = 4f * size; l.intensity = 1.2f; l.shadows = LightShadows.None;
                v.Label = Text(v.Go.transform, new Vector3(0f, 1.9f * Mathf.Max(1f, size * 0.6f), 0f), 1.3f, new Color(1f, 0.85f, 0.6f), TextAlignmentOptions.Center, 3f, 0.4f);
                var col = v.Go.AddComponent<SphereCollider>(); col.isTrigger = true; col.radius = size; col.center = Vector3.up * 0.6f;
                var rb = v.Go.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
                v.Go.AddComponent<CarveSpot>().Id = id;
                carcasses[id] = v;
            }
            v.Left = left;
            string name = def == null ? "remains" : def.Name;
            v.Label.text = left > 0 ? "<b>" + name + "</b>\n<size=75%>Strike with a blade to carve · " + left + " left</size>" : "<b>" + name + "</b>\n<size=75%>Nothing left for you</size>";
        }

        static void RemoveCarcass(int id)
        {
            CarcassView v;
            if (carcasses.TryGetValue(id, out v)) { if (v.Go != null) UnityEngine.Object.Destroy(v.Go); carcasses.Remove(id); }
        }

        public static void Carved(int id)
        {
            CarcassView v;
            if (!carcasses.TryGetValue(id, out v) || v.Left <= 0) return;
            Send(Wire.KCarve, id.ToString());
        }

        // A swing or poke from something you're holding (within arm's reach of your head).
        public static bool FromLocalHand(Collider other, float minSpeed, out float speed)
        {
            speed = 0f;
            var rb = other.attachedRigidbody;
            var cam = Camera.main;
            if (rb == null || cam == null) return false;
            var c = other.bounds.center;
            if ((c - cam.transform.position).sqrMagnitude > 1.9f * 1.9f) return false;
            speed = Mathf.Max(rb.velocity.magnitude, rb.GetPointVelocity(c).magnitude);
            return speed >= minSpeed;
        }
    }

    public sealed class Touch : MonoBehaviour
    {
        public int Index;
        float last;
        void OnTriggerEnter(Collider other)
        {
            if (other.attachedRigidbody != null && other.attachedRigidbody.transform.IsChildOf(transform.parent)) return;
            float speed;
            if (!ClientHalf.FromLocalHand(other, 0.05f, out speed)) return;
            if (Time.realtimeSinceStartup - last < 1.2f) return;
            last = Time.realtimeSinceStartup;
            ClientHalf.Touched(Index);
        }
    }

    public sealed class CarveSpot : MonoBehaviour
    {
        public int Id;
        float last;
        void OnTriggerEnter(Collider other) { Check(other); }
        void OnTriggerStay(Collider other) { Check(other); }
        void Check(Collider other)
        {
            if (Time.realtimeSinceStartup - last < 0.7f) return;
            float speed;
            if (!ClientHalf.FromLocalHand(other, 2.2f, out speed)) return;
            last = Time.realtimeSinceStartup;
            ClientHalf.Carved(Id);
        }
    }
}
