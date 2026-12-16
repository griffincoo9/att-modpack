using System;
using MelonLoader;
using MelonLoader.Preferences;

[assembly: MelonInfo(typeof(TownshipHunts.Main), "Township Hunts", TownshipHunts.Main.Version, "Griffin")]
[assembly: MelonGame("Alta", "A Township Tale")]

namespace TownshipHunts
{
    public class Main : MelonMod
    {
        public const string Version = "2.1.0";
        public static bool Server { get; private set; }
        public static MelonLogger.Instance Log { get; private set; }
        public static Main Instance { get; private set; }

        public override void OnInitializeMelon()
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (string.Equals(a, "/start_server", StringComparison.OrdinalIgnoreCase)) Server = true;
            Log = LoggerInstance; Instance = this;
            Config.Load();
            HingebladeArt.Hook();
            Log.Msg("Township Hunts " + Version + " (" + (Server ? "server" : "client") + " half)");
        }

        public override void OnLateInitializeMelon()
        {
            if (Server) { Commands.Register(); ServerHalf.PatchEmberwyrm(HarmonyInstance); }
            else ClientHalf.Patch(HarmonyInstance);
        }

        public override void OnUpdate()
        {
            try { if (Server) ServerHalf.Tick(); else { ClientHalf.Tick(); try { BowSkills.ClientTick(); } catch (System.Exception bx) { Log.Warning("Bow skills: " + bx.Message); } } BackSlot.Tick(); }
            catch (Exception ex) { Log.Warning("Township Hunts: " + ex.GetType().Name + ": " + ex.Message); }
        }
    }

    public static class Config
    {
        static MelonPreferences_Category cat;
        public static MelonPreferences_Entry<bool> HasBoard;
        public static MelonPreferences_Entry<float> BoardX, BoardY, BoardZ, BoardYaw, BoardYawOffset;
        public static MelonPreferences_Entry<float> TimeLimitMinutes, RestMinutes, HuntersRange, MinDistance, MaxDistance;
        public static MelonPreferences_Entry<int> CarvesEach;

        public static void Load()
        {
            cat = MelonPreferences.CreateCategory("TownshipHunts");
            HasBoard = cat.CreateEntry("HasBoard", false, null, "Server: true once the hunt board is placed (hunts setboard <player>)");
            BoardX = cat.CreateEntry("BoardX", 0f); BoardY = cat.CreateEntry("BoardY", 0f); BoardZ = cat.CreateEntry("BoardZ", 0f);
            BoardYaw = cat.CreateEntry("BoardYaw", 0f, null, "Server: which way the notices face");
            BoardYawOffset = cat.CreateEntry("BoardYawOffset", 0f, null, "Server: turn the board model itself if it faces the wrong way (180 flips it)");
            TimeLimitMinutes = cat.CreateEntry("TimeLimitMinutes", 30f, null, "Server: minutes to slay a hunt before it's called off");
            RestMinutes = cat.CreateEntry("RestMinutes", 10f, null, "Server: minutes a hunt rests after it's done before it can be taken again");
            HuntersRange = cat.CreateEntry("HuntersRange", 80f, null, "Server: players this close when it falls count as hunters (carve and coins)");
            MinDistance = cat.CreateEntry("MinDistance", 70f, null, "Server: nearest a monster appears from the player who took the hunt");
            MaxDistance = cat.CreateEntry("MaxDistance", 120f, null, "Server: furthest a monster appears");
            CarvesEach = cat.CreateEntry("CarvesEach", 3, null, "Server: how many times each hunter can carve a fallen monster");
        }

        public static void Save() { try { MelonPreferences.Save(); } catch { } }
    }
}
