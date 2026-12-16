// The Hermit's sounds, all made here in code (no sound files): the sting when he spots you, his grumbles, the
// "huh?" when he hears something, a bonk and dizzy warble when stunned, the grab, a creaking door, coins from the
// strongbox, and a tense pulse that plays while he's chasing you. Streamed into Wwise the way Township Hunts does
// (the 3D voice event TavernVoice loads); falls back to Unity audio if that isn't there.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace TownshipHermit
{
    public sealed class Snd
    {
        public string Name; public float[] Data; AudioClip clip;
        public AudioClip Clip { get { if (clip == null) { clip = AudioClip.Create(Name, Data.Length, 1, Synth.Rate, false); clip.SetData(Data, 0); } return clip; } }
    }

    public static class Synth
    {
        public const int Rate = 22050;
        static readonly System.Random rnd = new System.Random(5);
        static float N() { return (float)rnd.NextDouble() * 2f - 1f; }
        static float Sin(float t, float hz) { return Mathf.Sin(t * hz * 2f * Mathf.PI); }
        // a reedy tone: a few odd and even harmonics
        static float Reed(float t, float hz) { return Sin(t, hz) * 0.6f + Sin(t, hz * 2f) * 0.25f + Sin(t, hz * 3f) * 0.18f + Sin(t, hz * 4f) * 0.08f; }

        static Snd Make(string name, float secs, Func<float, float> f, bool loop = false)
        {
            int n = (int)(Rate * secs); var d = new float[n];
            for (int i = 0; i < n; i++) d[i] = Mathf.Clamp(f((float)i / Rate), -1f, 1f);
            if (loop) for (int i = 0; i < 600 && i < n; i++) { float k = i / 600f; d[n - 1 - i] = d[n - 1 - i] * k + d[i] * (1 - k); }
            return new Snd { Name = "Hermit " + name, Data = d };
        }

        static Snd sting, grumble, huh, bonk, grab, creak, coins, pulse, brush, clink, pick;

        // a dissonant stab with a falling shriek on top
        public static Snd Sting => sting ?? (sting = Make("sting", 1.6f, t =>
        {
            float env = Mathf.Min(1f, t * 60f) * Mathf.Exp(-t * 2.2f);
            float low = Reed(t, 98f) + Reed(t, 103.8f) * 0.8f + Reed(t, 146.8f) * 0.5f;
            float shriek = Sin(t, 1400f - 700f * t + 18f * Sin(t, 7f)) * Mathf.Exp(-t * 3f) * 0.18f;
            return (low * 0.32f + shriek) * env + N() * Mathf.Exp(-t * 30f) * 0.25f;
        }));

        // a gruff "hmph"
        public static Snd Grumble
        {
            get
            {
                if (grumble != null) return grumble;
                float lp = 0f;
                return grumble = Make("grumble", 0.55f, t =>
                {
                    float env = Mathf.Sin(Mathf.Clamp01(t / 0.55f) * Mathf.PI); env *= env;
                    float f0 = 92f + 12f * Mathf.Sin(t * 9f) - 25f * t;
                    lp += (N() - lp) * 0.08f;
                    return (Reed(t, f0) * 0.45f + lp * 0.5f) * env * 0.8f;
                });
            }
        }

        // a rising "huh?"
        public static Snd Huh => huh ?? (huh = Make("huh", 0.5f, t =>
        {
            float env = Mathf.Sin(Mathf.Clamp01(t / 0.5f) * Mathf.PI);
            float f0 = 120f + 150f * Mathf.Pow(t / 0.5f, 2f);
            return (Reed(t, f0) * 0.5f + N() * 0.05f) * env * 0.7f;
        }));

        public static Snd Bonk => bonk ?? (bonk = Make("bonk", 1.5f, t =>
        {
            float knock = Mathf.Exp(-t * 28f) * (Sin(t, 210f) * 0.8f + N() * 0.5f);
            float dizzy = t > 0.15f ? Sin(t, 760f - 180f * t + 60f * Sin(t, 6f)) * Mathf.Exp(-(t - 0.15f) * 1.5f) * 0.22f : 0f;
            return knock + dizzy;
        }));

        public static Snd Grab => grab ?? (grab = Make("grab", 0.6f, t =>
        {
            float whoosh = N() * Mathf.Sin(Mathf.Clamp01(t / 0.3f) * Mathf.PI) * 0.35f * (t < 0.3f ? 1f : 0f);
            float thud = t > 0.28f ? Mathf.Exp(-(t - 0.28f) * 18f) * (Sin(t, 70f) * 0.9f + N() * 0.3f) : 0f;
            return whoosh + thud;
        }));

        public static Snd Creak => creak ?? (creak = Make("creak", 0.9f, t =>
        {
            float env = Mathf.Sin(Mathf.Clamp01(t / 0.9f) * Mathf.PI);
            float f0 = 180f + 90f * Mathf.Sin(t * 5f) + 40f * Mathf.Sin(t * 23f);
            float pulses = Mathf.Pow(Mathf.Abs(Sin(t, f0 * 0.5f)), 12f);
            return (pulses - 0.1f) * env * 0.5f + N() * env * 0.03f;
        }));

        public static Snd Coins => coins ?? (coins = Make("coins", 1.1f, t =>
        {
            float s = 0f;
            for (int k = 0; k < 7; k++) { float at = k * 0.13f + (k % 3) * 0.02f; if (t > at) { float u = t - at; s += Mathf.Exp(-u * 18f) * (Sin(u, 2400f + k * 210f) * 0.3f + Sin(u, 3700f + k * 150f) * 0.15f); } }
            return s;
        }));

        public static Snd Brush => brush ?? (brush = Make("sweep", 0.5f, t => N() * Mathf.Sin(Mathf.Clamp01(t / 0.5f) * Mathf.PI) * 0.22f * (0.6f + 0.4f * Sin(t, 3f))));
        public static Snd Clink => clink ?? (clink = Make("clink", 0.25f, t => Mathf.Exp(-t * 30f) * (Sin(t, 1650f) * 0.3f + Sin(t, 2470f) * 0.2f + N() * 0.1f)));
        public static Snd Pick => pick ?? (pick = Make("pick", 0.2f, t => Mathf.Exp(-t * 40f) * (Sin(t, 900f) * 0.3f + N() * 0.2f)));

        // the chase: a pounding pulse under a low drone and a trembling high note (8 beats at 150 bpm, loops)
        public static Snd Pulse => pulse ?? (pulse = Make("chase", 8f * 60f / 150f, t =>
        {
            float beat = 60f / 150f; float b = t % beat; int k = (int)(t / beat);
            float kick = Mathf.Exp(-b * 14f) * Sin(b, 55f + 40f * Mathf.Exp(-b * 30f)) * 0.9f;
            float off = (k % 2 == 1) ? Mathf.Exp(-b * 22f) * Sin(b, 48f) * 0.4f : 0f;
            float drone = (Reed(t, 55f) * 0.25f + Reed(t, 58.3f) * 0.18f) * (0.8f + 0.2f * Sin(t, 0.25f));
            float trem = (Sin(t, 880f) * 0.06f + Sin(t, 932f) * 0.05f) * (0.5f + 0.5f * Sin(t, 9.375f));
            float scrape = (k % 4 == 3 && b < beat * 0.5f) ? N() * 0.08f * Mathf.Sin(b / (beat * 0.5f) * Mathf.PI) : 0f;
            return kick + off + drone + trem + scrape;
        }, true));
    }

    // One sound emitter: one-shots plus one loop with its own volume
    public sealed class Voice
    {
        sealed class Playing { public float[] Data; public double Pos, Step; public float Vol; }
        readonly List<Playing> playing = new List<Playing>();
        readonly object sync = new object();
        readonly Snd loopSnd; double loopPos; volatile float loopVol; float loopNow;
        readonly GameObject emitter; readonly float range;
        uint playingId; float nextPost; bool wwiseTried, useUnity;
        AudioSource shot, loop;
        const int OutRate = 48000;

        public Voice(Transform on, Snd loopSound, float range)
        {
            emitter = new GameObject("Hermit sound");
            emitter.transform.SetParent(on, false);
            loopSnd = loopSound; this.range = range;
        }

        public void Keep()
        {
            if (useUnity || emitter == null) return;
            if (playingId != 0 || Time.realtimeSinceStartup < nextPost) return;
            nextPost = Time.realtimeSinceStartup + 5f;
            try
            {
                if (!AkSoundEngine.IsInitialized()) return;
                if (emitter.GetComponent<AkGameObj>() == null) { var ak = emitter.AddComponent<AkGameObj>(); ak.Register(); ak.AttachToTransform(emitter.transform); }
                playingId = AkAudioInputManager.PostAudioInputEvent("Play_ModVoice", emitter, Samples, Format);
                if (playingId == 0 && wwiseTried) FallBack("the Play_ModVoice sound event isn't loaded (TavernVoice)");
                wwiseTried = true;
            }
            catch (Exception ex) { FallBack(ex.Message); }
        }

        void FallBack(string why)
        {
            useUnity = true;
            Main.Log.Msg("Hermit sounds: Wwise stream unavailable (" + why + "); using Unity audio.");
            shot = Src(null, false);
            if (loopSnd != null) loop = Src(loopSnd.Clip, true);
        }

        AudioSource Src(AudioClip clip, bool isLoop)
        {
            var a = emitter.AddComponent<AudioSource>();
            a.spatialBlend = range > 0f ? 1f : 0f; a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 1.5f; a.maxDistance = Mathf.Max(range, 5f); a.playOnAwake = false;
            if (isLoop) { a.clip = clip; a.loop = true; a.volume = 0f; a.Play(); }
            return a;
        }

        public void Stop() { try { if (playingId != 0) AkSoundEngine.StopPlayingID(playingId); } catch { } playingId = 0; }

        void Format(uint id, AkAudioFormat format) { format.channelConfig.SetStandard(4u); format.uSampleRate = OutRate; }

        bool Samples(uint id, uint channel, float[] buf)
        {
            Array.Clear(buf, 0, buf.Length);
            lock (sync)
            {
                for (int v = playing.Count - 1; v >= 0; v--)
                {
                    var p = playing[v];
                    for (int i = 0; i < buf.Length; i++)
                    {
                        int k = (int)p.Pos; if (k + 1 >= p.Data.Length) { playing.RemoveAt(v); break; }
                        float f = (float)(p.Pos - k);
                        buf[i] += (p.Data[k] * (1f - f) + p.Data[k + 1] * f) * p.Vol;
                        p.Pos += p.Step;
                    }
                }
            }
            float lv = loopVol;
            if (loopSnd != null && lv > 0.001f)
            {
                var d = loopSnd.Data; double step = (double)Synth.Rate / OutRate;
                for (int i = 0; i < buf.Length; i++)
                {
                    int k = (int)loopPos; float f = (float)(loopPos - k);
                    buf[i] += (d[k % d.Length] * (1f - f) + d[(k + 1) % d.Length] * f) * lv;
                    loopPos += step; if (loopPos >= d.Length) loopPos -= d.Length;
                }
            }
            for (int i = 0; i < buf.Length; i++) { float x = buf[i]; buf[i] = x / (1f + Mathf.Abs(x) * 0.6f); }
            return true;
        }

        public void Play(Snd c, float volume, float pitch = 1f)
        {
            if (c == null) return;
            pitch *= 0.95f + UnityEngine.Random.value * 0.1f;
            if (useUnity) { if (shot != null) { shot.pitch = pitch; shot.PlayOneShot(c.Clip, volume); } return; }
            lock (sync)
            {
                if (playing.Count > 10) playing.RemoveAt(0);
                playing.Add(new Playing { Data = c.Data, Pos = 0, Step = pitch * (double)Synth.Rate / OutRate, Vol = volume * 1.3f });
            }
        }

        public void Loop(float vol)
        {
            Keep();
            loopNow = Mathf.MoveTowards(loopNow, vol, Time.deltaTime * (vol > loopNow ? 1.5f : 0.4f));
            loopVol = loopNow;
            if (useUnity && loop != null) loop.volume = loopNow;
        }

        public void Destroy() { Stop(); if (emitter != null) UnityEngine.Object.Destroy(emitter); }
    }
}
