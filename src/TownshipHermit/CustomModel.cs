// Swap the Hermit's look: put a .glb in  A Township Tale\UserData\TownshipHermit\  and set CustomModel in
// MelonPreferences (TownshipHermit section) to its file name. Each player's game loads it for itself; the
// server doesn't need it. The model is drawn in the game's own shader, scaled to the Hermit's height, and moves,
// floats, leans and turns as a whole (its own bones and animations aren't used).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace TownshipHermit
{
    public static class CustomModel
    {
        public static string Folder
        {
            get { try { return Path.Combine(Path.GetDirectoryName(Application.dataPath), Path.Combine("UserData", "TownshipHermit")); } catch { return Path.Combine("UserData", "TownshipHermit"); } }
        }

        public static void MakeFolder()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var readme = Path.Combine(Folder, "README.txt");
                if (!File.Exists(readme))
                    File.WriteAllText(readme,
                        "Township Hermit: custom look\r\n\r\n" +
                        "1. Put a .glb model in this folder (binary glTF, with its textures packed in).\r\n" +
                        "2. In UserData\\MelonPreferences.cfg, under [TownshipHermit], set CustomModel = \"yourfile.glb\".\r\n" +
                        "   ModelHeight sets how tall he stands (metres), ModelYaw turns the model if it faces the wrong way,\r\n" +
                        "   ModelLift raises it off the ground, CustomLantern keeps his lantern light on.\r\n" +
                        "3. Restart the game. Leave CustomModel empty to go back to the Hermit's own look.\r\n\r\n" +
                        "Only your own game shows the model you pick. Use models you have the rights to share if you hand them out.\r\n");
            }
            catch { }
        }

        static GameObject cached; static bool tried;
        public static bool HasAnimations { get { return cached != null && Glb.Clips.Count > 0; } }

        // A finished copy of the model, or null to use the Hermit's own look
        public static GameObject Make(Transform parent, Shader lit)
        {
            if (!tried)
            {
                tried = true;
                string name = (Config.CustomModel.Value ?? "").Trim();
                if (name.Length == 0) return null;
                string path = Path.Combine(Folder, name);
                if (!File.Exists(path)) { Main.Log.Warning("Township Hermit: custom model " + path + " not found; using his own look."); return null; }
                try
                {
                    cached = Glb.Load(File.ReadAllBytes(path), lit);
                    cached.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(cached);
                    Fit(cached);
                    var names = new List<string>(); foreach (var c in Glb.Clips) names.Add(c.Name);
                    Main.Log.Msg("Township Hermit: using custom model " + name + (names.Count > 0 ? " with animations: " + string.Join(", ", names.ToArray()) : " (no animations in it)"));
                }
                catch (Exception ex) { Main.Log.Warning("Township Hermit: couldn't load " + name + ": " + ex.Message); cached = null; }
            }
            if (cached == null) return null;
            var copy = UnityEngine.Object.Instantiate(cached, parent, false);
            copy.SetActive(true); copy.name = "Custom model";
            return copy;
        }

        // stand it on the ground at the Hermit's height, centred, facing his way
        static void Fit(GameObject g)
        {
            var inner = g.transform.GetChild(0);
            inner.localRotation = Quaternion.Euler(0f, Config.ModelYaw.Value, 0f);
            bool any = false; var b = new Bounds();
            var parts = new List<KeyValuePair<Transform, Mesh>>();
            foreach (var mf in g.GetComponentsInChildren<MeshFilter>(true)) if (mf.sharedMesh != null) parts.Add(new KeyValuePair<Transform, Mesh>(mf.transform, mf.sharedMesh));
            foreach (var sr in g.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (sr.sharedMesh != null) parts.Add(new KeyValuePair<Transform, Mesh>(sr.transform, sr.sharedMesh));
            foreach (var kv in parts)
            {
                var m = g.transform.worldToLocalMatrix * kv.Key.localToWorldMatrix;
                foreach (var v in kv.Value.vertices) { var p = m.MultiplyPoint3x4(v); if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p); }
            }
            if (!any || b.size.y < 1e-4f) return;
            float s = Mathf.Max(0.05f, Config.ModelHeight.Value) / b.size.y;
            g.transform.localScale = Vector3.one * s;
            g.transform.localPosition = new Vector3(-b.center.x * s, -b.min.y * s + Config.ModelLift.Value, -b.center.z * s);
        }
    }

    // ---------------- a small binary glTF (.glb) reader ----------------
    public static class Glb
    {
        public static List<Anim.Clip> Clips = new List<Anim.Clip>();

        public static GameObject Load(byte[] data, Shader lit)
        {
            if (data.Length < 20 || BitConverter.ToUInt32(data, 0) != 0x46546C67) throw new Exception("not a .glb file");
            int off = 12; string json = null; byte[] bin = null;
            while (off + 8 <= data.Length)
            {
                int len = BitConverter.ToInt32(data, off); uint type = BitConverter.ToUInt32(data, off + 4); off += 8;
                if (type == 0x4E4F534A) json = Encoding.UTF8.GetString(data, off, len);
                else if (type == 0x004E4942) { bin = new byte[len]; Buffer.BlockCopy(data, off, bin, 0, len); }
                off += len;
            }
            if (json == null) throw new Exception("no JSON chunk");
            var root = (Dictionary<string, object>)Json.Parse(json);
            var g = new Gltf { J = root, Bin = bin, Lit = lit };
            var top = new GameObject("Custom model");
            var inner = new GameObject("Turn"); inner.transform.SetParent(top.transform, false);
            var scenes = L(root, "scenes"); int si = root.ContainsKey("scene") ? I(root["scene"]) : 0;
            List<object> roots;
            if (scenes != null && scenes.Count > si) roots = L((Dictionary<string, object>)scenes[si], "nodes");
            else { roots = new List<object>(); var nodes = L(root, "nodes"); if (nodes != null) for (int i = 0; i < nodes.Count; i++) roots.Add((double)i); }
            g.Top = inner.transform;
            if (roots != null) foreach (var n in roots) g.Node(I(n), inner.transform, 0);
            g.FinishSkins();
            Clips = g.Animations();
            return top;
        }

        sealed class Gltf
        {
            public Dictionary<string, object> J; public byte[] Bin; public Shader Lit; public Transform Top;
            public readonly Dictionary<int, Transform> Made = new Dictionary<int, Transform>();
            sealed class Pending { public SkinnedMeshRenderer R; public Mesh Mesh; public int Skin; }
            readonly List<Pending> pending = new List<Pending>();

            public void FinishSkins()
            {
                var skins = L(J, "skins");
                foreach (var pd in pending)
                {
                    if (skins == null || pd.Skin >= skins.Count) continue;
                    var sk = (Dictionary<string, object>)skins[pd.Skin];
                    var joints = L(sk, "joints");
                    var bones = new Transform[joints.Count]; var binds = new Matrix4x4[joints.Count];
                    float[] ibm = sk.ContainsKey("inverseBindMatrices") ? Vec(I(sk["inverseBindMatrices"]), 16) : null;
                    for (int j = 0; j < joints.Count; j++)
                    {
                        Transform bt; Made.TryGetValue(I(joints[j]), out bt); bones[j] = bt ?? Top;
                        var m = Matrix4x4.identity;
                        if (ibm != null) for (int c = 0; c < 4; c++) for (int r = 0; r < 4; r++) m[r, c] = ibm[j * 16 + c * 4 + r];
                        binds[j] = Mirror(m);
                    }
                    pd.Mesh.bindposes = binds;
                    pd.R.sharedMesh = pd.Mesh; pd.R.bones = bones; pd.R.rootBone = bones.Length > 0 ? bones[0] : Top;
                }
            }

            // glTF is right-handed, Unity left-handed: mirror X (S M S)
            static Matrix4x4 Mirror(Matrix4x4 m)
            {
                m[0, 1] = -m[0, 1]; m[0, 2] = -m[0, 2]; m[0, 3] = -m[0, 3];
                m[1, 0] = -m[1, 0]; m[2, 0] = -m[2, 0]; m[3, 0] = -m[3, 0];
                return m;
            }

            public List<Anim.Clip> Animations()
            {
                var res = new List<Anim.Clip>();
                var anims = L(J, "animations"); if (anims == null) return res;
                for (int ai = 0; ai < anims.Count; ai++)
                {
                    var ad = (Dictionary<string, object>)anims[ai];
                    var clip = new Anim.Clip { Name = ad.ContainsKey("name") && ad["name"] is string ? (string)ad["name"] : "Animation " + (ai + 1) };
                    var samplers = L(ad, "samplers");
                    foreach (var co in L(ad, "channels"))
                    {
                        var ch = (Dictionary<string, object>)co;
                        var tg = (Dictionary<string, object>)ch["target"];
                        if (!tg.ContainsKey("node")) continue;
                        string path = tg["path"] as string;
                        int comps = path == "rotation" ? 4 : path == "translation" || path == "scale" ? 3 : 0;
                        if (comps == 0) continue;
                        var sd = (Dictionary<string, object>)samplers[I(ch["sampler"])];
                        var times = Vec(I(sd["input"]), 1);
                        var vals = Vec(I(sd["output"]), comps);
                        string interp = sd.ContainsKey("interpolation") ? sd["interpolation"] as string : "LINEAR";
                        if (interp == "CUBICSPLINE") // keep the value, drop the tangents
                        {
                            var v2 = new float[times.Length * comps];
                            for (int k = 0; k < times.Length; k++) for (int c = 0; c < comps; c++) v2[k * comps + c] = vals[(k * 3 + 1) * comps + c];
                            vals = v2;
                        }
                        for (int k = 0; k < times.Length; k++)
                        {
                            if (path == "translation") vals[k * 3] = -vals[k * 3];
                            else if (path == "rotation") { vals[k * 4 + 1] = -vals[k * 4 + 1]; vals[k * 4 + 2] = -vals[k * 4 + 2]; }
                        }
                        clip.Channels.Add(new Anim.Channel { Node = I(tg["node"]), Path = path == "translation" ? 0 : path == "rotation" ? 1 : 2, Times = times, Values = vals, Step = interp == "STEP" });
                        if (times.Length > 0) clip.Length = Mathf.Max(clip.Length, times[times.Length - 1]);
                    }
                    if (clip.Channels.Count > 0) res.Add(clip);
                }
                return res;
            }
            readonly Dictionary<int, Material> mats = new Dictionary<int, Material>();
            readonly Dictionary<int, Texture2D> texs = new Dictionary<int, Texture2D>();
            readonly Dictionary<int, Mesh[]> meshes = new Dictionary<int, Mesh[]>();

            public void Node(int index, Transform parent, int depth)
            {
                if (depth > 64) return;
                var n = (Dictionary<string, object>)L(J, "nodes")[index];
                var go = new GameObject(n.ContainsKey("name") ? n["name"] as string : "node");
                var t = go.transform; t.SetParent(parent, false);
                go.AddComponent<NodeTag>().Index = index; Made[index] = t;
                bool skinned = n.ContainsKey("skin");
                if (!skinned)
                {
                    if (n.ContainsKey("matrix"))
                    {
                        var m = F(n["matrix"]);
                        var mt = new Matrix4x4();
                        for (int c = 0; c < 4; c++) for (int r = 0; r < 4; r++) mt[r, c] = m[c * 4 + r];
                        t.localPosition = Flip(mt.GetColumn(3)); t.localRotation = FlipQ(mt.rotation); t.localScale = mt.lossyScale;
                    }
                    else
                    {
                        if (n.ContainsKey("translation")) { var v = F(n["translation"]); t.localPosition = new Vector3(-v[0], v[1], v[2]); }
                        if (n.ContainsKey("rotation")) { var q = F(n["rotation"]); t.localRotation = new Quaternion(q[0], -q[1], -q[2], q[3]); }
                        if (n.ContainsKey("scale")) { var s = F(n["scale"]); t.localScale = new Vector3(s[0], s[1], s[2]); }
                    }
                }
                if (n.ContainsKey("mesh"))
                {
                    int mi = I(n["mesh"]);
                    var prims = (Dictionary<string, object>)L(J, "meshes")[mi];
                    var list = L(prims, "primitives");
                    Mesh[] made;
                    if (!meshes.TryGetValue(mi, out made)) { made = new Mesh[list.Count]; for (int p = 0; p < list.Count; p++) made[p] = Prim((Dictionary<string, object>)list[p]); meshes[mi] = made; }
                    for (int p = 0; p < list.Count; p++)
                    {
                        if (made[p] == null) continue;
                        var pd = (Dictionary<string, object>)list[p];
                        var mat = Mat(pd.ContainsKey("material") ? I(pd["material"]) : -1);
                        if (skinned && made[p].boneWeights.Length > 0)
                        {
                            // skinned: glTF draws it in the scene's own space, moved by its joints
                            var sg = new GameObject("skinned part"); sg.transform.SetParent(Top, false);
                            var smr = sg.AddComponent<SkinnedMeshRenderer>(); smr.sharedMaterial = mat; smr.updateWhenOffscreen = true;
                            pending.Add(new Pending { R = smr, Mesh = made[p], Skin = I(n["skin"]) });
                        }
                        else
                        {
                            var pg = new GameObject("part"); pg.transform.SetParent(t, false);
                            pg.AddComponent<MeshFilter>().sharedMesh = made[p];
                            pg.AddComponent<MeshRenderer>().sharedMaterial = mat;
                        }
                    }
                }
                var kids = L(n, "children");
                if (kids != null) foreach (var k in kids) Node(I(k), t, depth + 1);
            }

            static Vector3 Flip(Vector4 v) { return new Vector3(-v.x, v.y, v.z); }
            static Quaternion FlipQ(Quaternion q) { return new Quaternion(q.x, -q.y, -q.z, q.w); }

            Mesh Prim(Dictionary<string, object> p)
            {
                if (p.ContainsKey("mode") && I(p["mode"]) != 4) return null; // triangles only
                var at = (Dictionary<string, object>)p["attributes"];
                if (!at.ContainsKey("POSITION")) return null;
                var pos = Vec(I(at["POSITION"]), 3);
                int nv = pos.Length / 3;
                var V = new Vector3[nv]; for (int i = 0; i < nv; i++) V[i] = new Vector3(-pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
                var mesh = new Mesh { name = "custom" };
                if (nv > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.vertices = V;
                if (at.ContainsKey("TEXCOORD_0"))
                {
                    var uv = Vec(I(at["TEXCOORD_0"]), 2); var U = new Vector2[nv];
                    for (int i = 0; i < nv && i * 2 + 1 < uv.Length; i++) U[i] = new Vector2(uv[i * 2], 1f - uv[i * 2 + 1]);
                    mesh.uv = U;
                }
                int[] idx;
                if (p.ContainsKey("indices")) idx = Ints(I(p["indices"]));
                else { idx = new int[nv]; for (int i = 0; i < nv; i++) idx[i] = i; }
                for (int i = 0; i + 2 < idx.Length; i += 3) { int a = idx[i + 1]; idx[i + 1] = idx[i + 2]; idx[i + 2] = a; } // mirrored: wind the other way
                mesh.triangles = idx;
                if (at.ContainsKey("NORMAL"))
                {
                    var nr = Vec(I(at["NORMAL"]), 3); var N = new Vector3[nv];
                    for (int i = 0; i < nv; i++) N[i] = new Vector3(-nr[i * 3], nr[i * 3 + 1], nr[i * 3 + 2]);
                    mesh.normals = N;
                }
                else mesh.RecalculateNormals();
                if (at.ContainsKey("JOINTS_0") && at.ContainsKey("WEIGHTS_0"))
                {
                    var jt = Vec(I(at["JOINTS_0"]), 4); var wt = Vec(I(at["WEIGHTS_0"]), 4);
                    var bw = new BoneWeight[nv];
                    for (int i = 0; i < nv; i++)
                    {
                        float sum = wt[i * 4] + wt[i * 4 + 1] + wt[i * 4 + 2] + wt[i * 4 + 3]; if (sum <= 0f) sum = 1f;
                        bw[i] = new BoneWeight
                        {
                            boneIndex0 = (int)jt[i * 4], weight0 = wt[i * 4] / sum, boneIndex1 = (int)jt[i * 4 + 1], weight1 = wt[i * 4 + 1] / sum,
                            boneIndex2 = (int)jt[i * 4 + 2], weight2 = wt[i * 4 + 2] / sum, boneIndex3 = (int)jt[i * 4 + 3], weight3 = wt[i * 4 + 3] / sum
                        };
                    }
                    mesh.boneWeights = bw;
                }
                mesh.RecalculateBounds();
                return mesh;
            }

            Material Mat(int i)
            {
                Material m;
                if (mats.TryGetValue(i, out m)) return m;
                m = new Material(Lit) { name = "custom", color = Color.white };
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.08f);
                var list = L(J, "materials");
                if (i >= 0 && list != null && i < list.Count)
                {
                    var md = (Dictionary<string, object>)list[i];
                    if (md.ContainsKey("pbrMetallicRoughness"))
                    {
                        var pbr = (Dictionary<string, object>)md["pbrMetallicRoughness"];
                        if (pbr.ContainsKey("baseColorFactor")) { var c = F(pbr["baseColorFactor"]); m.color = new Color(c[0], c[1], c[2], 1f); }
                        if (pbr.ContainsKey("baseColorTexture")) { var tx = Tex(I(((Dictionary<string, object>)pbr["baseColorTexture"])["index"])); if (tx != null) m.mainTexture = tx; }
                    }
                }
                mats[i] = m; return m;
            }

            Texture2D Tex(int i)
            {
                Texture2D t;
                if (texs.TryGetValue(i, out t)) return t;
                texs[i] = null;
                var tl = L(J, "textures"); if (tl == null || i >= tl.Count) return null;
                var td = (Dictionary<string, object>)tl[i]; if (!td.ContainsKey("source")) return null;
                var img = (Dictionary<string, object>)L(J, "images")[I(td["source"])];
                byte[] bytes = null;
                if (img.ContainsKey("bufferView")) bytes = View(I(img["bufferView"]));
                else if (img.ContainsKey("uri"))
                {
                    var uri = img["uri"] as string;
                    if (uri.StartsWith("data:")) bytes = Convert.FromBase64String(uri.Substring(uri.IndexOf(',') + 1));
                    else { var f = Path.Combine(CustomModel.Folder, Uri.UnescapeDataString(uri)); if (File.Exists(f)) bytes = File.ReadAllBytes(f); }
                }
                if (bytes == null) return null;
                t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "custom", wrapMode = TextureWrapMode.Repeat };
                if (!ImageConversion.LoadImage(t, bytes)) return null;
                texs[i] = t; return t;
            }

            byte[] View(int vi)
            {
                var v = (Dictionary<string, object>)L(J, "bufferViews")[vi];
                int o = v.ContainsKey("byteOffset") ? I(v["byteOffset"]) : 0, len = I(v["byteLength"]);
                var b = new byte[len]; Buffer.BlockCopy(Bin, o, b, 0, len); return b;
            }

            // read an accessor as floats
            float[] Vec(int ai, int comps)
            {
                var a = (Dictionary<string, object>)L(J, "accessors")[ai];
                int count = I(a["count"]), ct = I(a["componentType"]);
                var r = new float[count * comps];
                if (!a.ContainsKey("bufferView")) return r;
                var v = (Dictionary<string, object>)L(J, "bufferViews")[I(a["bufferView"])];
                int baseOff = (v.ContainsKey("byteOffset") ? I(v["byteOffset"]) : 0) + (a.ContainsKey("byteOffset") ? I(a["byteOffset"]) : 0);
                int size = ct == 5126 || ct == 5125 ? 4 : ct == 5123 || ct == 5122 ? 2 : 1;
                int stride = v.ContainsKey("byteStride") ? I(v["byteStride"]) : size * comps;
                bool norm = a.ContainsKey("normalized") && a["normalized"] is bool && (bool)a["normalized"];
                for (int i = 0; i < count; i++)
                    for (int c = 0; c < comps; c++)
                    {
                        int o = baseOff + i * stride + c * size;
                        float f;
                        switch (ct)
                        {
                            case 5126: f = BitConverter.ToSingle(Bin, o); break;
                            case 5123: f = BitConverter.ToUInt16(Bin, o); if (norm) f /= 65535f; break;
                            case 5122: f = BitConverter.ToInt16(Bin, o); if (norm) f = Mathf.Max(f / 32767f, -1f); break;
                            case 5121: f = Bin[o]; if (norm) f /= 255f; break;
                            case 5120: f = (sbyte)Bin[o]; if (norm) f = Mathf.Max(f / 127f, -1f); break;
                            default: f = BitConverter.ToUInt32(Bin, o); break;
                        }
                        r[i * comps + c] = f;
                    }
                return r;
            }

            int[] Ints(int ai)
            {
                var a = (Dictionary<string, object>)L(J, "accessors")[ai];
                int count = I(a["count"]), ct = I(a["componentType"]);
                var v = (Dictionary<string, object>)L(J, "bufferViews")[I(a["bufferView"])];
                int o = (v.ContainsKey("byteOffset") ? I(v["byteOffset"]) : 0) + (a.ContainsKey("byteOffset") ? I(a["byteOffset"]) : 0);
                var r = new int[count];
                for (int i = 0; i < count; i++)
                    r[i] = ct == 5125 ? (int)BitConverter.ToUInt32(Bin, o + i * 4) : ct == 5123 ? BitConverter.ToUInt16(Bin, o + i * 2) : Bin[o + i];
                return r;
            }
        }

        static List<object> L(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) ? o as List<object> : null; }
        static int I(object o) { return (int)Convert.ToDouble(o, CultureInfo.InvariantCulture); }
        static float[] F(object o) { var l = (List<object>)o; var r = new float[l.Count]; for (int i = 0; i < l.Count; i++) r[i] = (float)Convert.ToDouble(l[i], CultureInfo.InvariantCulture); return r; }
    }

    // ---------------- a tiny JSON reader ----------------
    static class Json
    {
        public static object Parse(string s) { int i = 0; var v = Val(s, ref i); return v; }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Val(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) throw new Exception("bad JSON");
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>(); i++;
                Ws(s, ref i); if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i); var k = Str(s, ref i); Ws(s, ref i); i++; // ':'
                    d[k] = Val(s, ref i); Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    i++; return d; // '}'
                }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++;
                Ws(s, ref i); if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Val(s, ref i)); Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    i++; return l;
                }
            }
            if (c == '"') return Str(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            return double.Parse(s.Substring(st, i - st), CultureInfo.InvariantCulture);
        }

        static string Str(string s, ref int i)
        {
            var sb = new StringBuilder(); i++;
            while (s[i] != '"')
            {
                if (s[i] == '\\')
                {
                    i++;
                    switch (s[i])
                    {
                        case 'n': sb.Append('\n'); break; case 't': sb.Append('\t'); break; case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break; case 'f': sb.Append('\f'); break;
                        case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; break;
                        default: sb.Append(s[i]); break;
                    }
                }
                else sb.Append(s[i]);
                i++;
            }
            i++; return sb.ToString();
        }
    }
}
