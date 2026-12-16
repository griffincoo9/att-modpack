// Client half: draws the Hermit where the server says he is, plays his sounds and the chase pulse when he's after
// you, shows the setup markers, and tells the server when you hit him.
using System;
using System.Collections.Generic;
using Alta.Networking;
using GriffinShared;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace TownshipHermit
{
    public static class ClientHalf
    {
        struct In { public uint Kind; public string Body; }

        static Connection server;
        static float nextHello; static int helloTries;
        static readonly Queue<In> inbox = new Queue<In>();
        static HermitView view;
        static Voice music; static GameObject musicHost;
        static float lastHit;
        static readonly List<GameObject> marks = new List<GameObject>();
        static TMP_FontAsset font; static bool fontLooked; static float nextFontLook;
        static string me;

        public static void Patch(HarmonyLib.Harmony harmony)
        {
            var t = Wire.FindType("ConnectToServerUtility");
            var m = t == null ? null : AccessTools.Method(t, "SetupConnectionToServer");
            if (m == null) { Main.Log.Error("Township Hermit: SetupConnectionToServer not found; the Hermit won't show."); return; }
            harmony.Patch(m, null, new HarmonyMethod(typeof(ClientHalf), nameof(SetupPostfix)));
        }

        static void SetupPostfix(Connection connection)
        {
            server = connection; helloTries = 0; nextHello = 0f;
            connection.SetHandler((MessageType)Wire.WireType, Receive);
            lock (inbox) inbox.Enqueue(new In { Kind = Wire.KGone, Body = "reset" });
        }

        static void Receive(Connection c, Alta.Serialization.Stream s)
        {
            uint ver = 0, kind = 0; string body = null;
            try { Wire.Codec(s, ref ver, ref kind, ref body); } catch { return; }
            if (ver != Wire.Ver || body == null || body.Length > 1200) return;
            lock (inbox) if (inbox.Count < 128) inbox.Enqueue(new In { Kind = kind, Body = body });
        }

        static void Send(uint kind, string body) { if (server != null) Wire.Send(server, kind, body); }

        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (server != null && now >= nextHello) { nextHello = now + (helloTries < 6 ? 5f : 30f); helloTries++; Send(Wire.KHello, "1"); }
            for (int i = 0; i < 32; i++)
            {
                In m;
                lock (inbox) { if (inbox.Count == 0) break; m = inbox.Dequeue(); }
                try { Handle(m); } catch (Exception ex) { Main.Log.Warning("Township Hermit: " + ex.Message); }
            }
            if (view != null) { view.Animate(Time.deltaTime); view.Voice.Keep(); }
            Music();
        }

        static string Me()
        {
            if (!string.IsNullOrEmpty(me)) return me;
            try { var pc = PlayerController.Current; if (pc != null && pc.NetworkPlayer != null && pc.NetworkPlayer.UserInfo != null) me = pc.NetworkPlayer.UserInfo.Username; } catch { }
            return me ?? "";
        }

        // the chase pulse: loud when he's after you, softer if he's chasing someone near you
        static void Music()
        {
            var cam = Camera.main;
            if (cam == null) return;
            if (music == null || musicHost == null)
            {
                musicHost = new GameObject("Township Hermit music"); UnityEngine.Object.DontDestroyOnLoad(musicHost);
                music = new Voice(musicHost.transform, Synth.Pulse, 0f);
            }
            musicHost.transform.position = cam.transform.position;
            float want = 0f;
            if (view != null && (view.M == Mode.Chase || view.M == Mode.Startled || view.M == Mode.Catch))
            {
                bool mine = string.Equals(view.Target, Me(), StringComparison.OrdinalIgnoreCase);
                float d = (view.Root.transform.position - cam.transform.position).magnitude;
                want = mine ? 0.55f : Mathf.Clamp01(1f - d / 25f) * 0.25f;
            }
            else if (view != null && (view.M == Mode.Hunt || view.M == Mode.Look && view.LookYaw != 0f))
            {
                float d = (view.Root.transform.position - cam.transform.position).magnitude;
                want = Mathf.Clamp01(1f - d / 20f) * 0.12f;
            }
            music.Loop(want);
        }

        static void Handle(In m)
        {
            if (helloTries < 6) helloTries = 6;
            var p = m.Body.Split(',');
            float[] f;
            switch (m.Kind)
            {
                case Wire.KHermit:
                    if (p.Length >= 9 && Wire.Floats(p, 0, 6, out f))
                    {
                        int mode, chore; int.TryParse(p[4], out mode); int.TryParse(p[7], out chore);
                        float[] look; Wire.Floats(p, 6, 1, out look);
                        var at = new Vector3(f[0], f[1], f[2]);
                        if (view == null || view.Root == null) view = new HermitView(at, f[3]);
                        view.Set(at, f[3], (Mode)Mathf.Clamp(mode, 0, 9), f[5], look != null ? look[0] : 0f, chore, p[8]);
                    }
                    break;
                case Wire.KAct:
                    if (p.Length >= 1)
                    {
                        string detail = p.Length > 1 ? p[1] : "";
                        if (p[0] == "picking") { if (view != null) view.Voice.Play(Synth.Pick, 0.6f); GameMessage.Say("Picking the Hermit's strongbox... stay close.", 2.5f); }
                        else if (p[0] == "raided") { if (music != null) music.Play(Synth.Coins, 0.6f); }
                        else if (view != null)
                        {
                            view.Act(p[0]);
                            if (p[0] == "spot" && string.Equals(detail, Me(), StringComparison.OrdinalIgnoreCase)) GameMessage.Say("The Hermit has seen you! Run!", 2f);
                        }
                    }
                    break;
                case Wire.KGone:
                    if (view != null) view.Destroy(); view = null;
                    if (m.Body == "reset") ClearMarks();
                    break;
                case Wire.KMarks: ShowMarks(m.Body); break;
                case Wire.KSay:
                    if (!GameMessage.Say(m.Body, 4f)) Main.Log.Msg(m.Body);
                    break;
            }
        }

        public static void ReportHit(Vector3 at, float speed, bool thrown)
        {
            float now = Time.realtimeSinceStartup;
            if (now - lastHit < 0.25f) return;
            lastHit = now;
            Send(Wire.KHit, Wire.V(at) + "," + Wire.F(speed) + "," + (thrown ? "1" : "0"));
        }

        // ---------- setup markers ----------
        static void ClearMarks() { foreach (var g in marks) if (g != null) UnityEngine.Object.Destroy(g); marks.Clear(); }

        static Material markSpot, markChore;
        static void ShowMarks(string body)
        {
            ClearMarks();
            if (body == "none") return;
            var unlit = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            if (markSpot == null) { markSpot = new Material(unlit) { color = new Color(0.45f, 0.75f, 1f) }; markChore = new Material(unlit) { color = new Color(1f, 0.7f, 0.3f) }; }
            string[] kinds = { "sweep", "tinker", "window", "read", "warm" };
            int n = 0;
            foreach (var e in body.Split(';'))
            {
                var p = e.Split(','); float[] f;
                if (!Wire.Floats(p, 0, 4, out f)) continue;
                n++;
                int kind = (int)f[3];
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                UnityEngine.Object.Destroy(go.GetComponent<Collider>());
                go.name = "Township Hermit mark"; go.transform.position = new Vector3(f[0], f[1] + 0.15f, f[2]); go.transform.localScale = Vector3.one * 0.18f;
                go.GetComponent<Renderer>().sharedMaterial = kind < 0 ? markSpot : markChore;
                var tg = new GameObject("Label"); tg.transform.SetParent(go.transform, false); tg.transform.localPosition = new Vector3(0f, 2.2f, 0f);
                var t = tg.AddComponent<TextMeshPro>(); t.fontSize = 10f; t.alignment = TextAlignmentOptions.Center; t.rectTransform.sizeDelta = new Vector2(8f, 2f);
                var fa = Font(); if (fa != null) t.font = fa;
                t.text = n + (kind >= 0 && kind < kinds.Length ? " " + kinds[kind] : ""); t.color = kind < 0 ? new Color(0.6f, 0.85f, 1f) : new Color(1f, 0.8f, 0.45f);
                tg.AddComponent<FaceCamera>();
                marks.Add(go);
            }
        }

        public static TMP_FontAsset Font()
        {
            if (fontLooked || Time.realtimeSinceStartup < nextFontLook) return font;
            fontLooked = true; nextFontLook = Time.realtimeSinceStartup + 5f;
            var counts = new Dictionary<TMP_FontAsset, int>();
            foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
                if (t != null && t.font != null) { int n; counts.TryGetValue(t.font, out n); counts[t.font] = n + 1; }
            int best = 0;
            foreach (var kv in counts) if (kv.Value > best) { best = kv.Value; font = kv.Key; }
            if (font == null) fontLooked = false;
            return font;
        }
    }

    public sealed class FaceCamera : MonoBehaviour
    {
        void LateUpdate() { var c = Camera.main; if (c != null) transform.rotation = Quaternion.LookRotation(transform.position - c.transform.position); }
    }
}
