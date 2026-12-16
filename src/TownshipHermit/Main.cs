using System;
using MelonLoader;

[assembly: MelonInfo(typeof(TownshipHermit.Main), "Township Hermit", TownshipHermit.Main.Version, "Griffin")]
[assembly: MelonGame("Alta", "A Township Tale")]

namespace TownshipHermit
{
    // A grumpy old Hermit guards his house and his strongbox. He does his chores, sees and hears players, chases
    // them, searches when he loses them, checks on noises, can be stunned with a good hit, and throws out anyone he
    // catches. The server runs him; every player's game draws him.
    public class Main : MelonMod
    {
        public const string Version = "1.2.0";
        public static bool Server { get; private set; }
        public static MelonLogger.Instance Log { get; private set; }

        public override void OnInitializeMelon()
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (string.Equals(a, "/start_server", StringComparison.OrdinalIgnoreCase)) Server = true;
            Log = LoggerInstance;
            Config.Load();
            if (!Server) CustomModel.MakeFolder();
            Log.Msg("Township Hermit " + Version + " (" + (Server ? "server" : "client") + " half)");
        }

        public override void OnLateInitializeMelon()
        {
            if (Server) Commands.Register();
            else ClientHalf.Patch(HarmonyInstance);
        }

        public override void OnUpdate()
        {
            try { if (Server) ServerHalf.Tick(); else ClientHalf.Tick(); }
            catch (Exception ex) { Log.Warning("Township Hermit: " + ex.GetType().Name + ": " + ex.Message); }
        }
    }

    public static class Config
    {
        static MelonPreferences_Category cat;
        public static MelonPreferences_Entry<bool> Enabled, HasHome, HasChest, HasExit;
        public static MelonPreferences_Entry<float> HomeX, HomeY, HomeZ, ChestX, ChestY, ChestZ, ChestYaw, ExitX, ExitY, ExitZ;
        public static MelonPreferences_Entry<string> Points, Chores, CustomModel;
        public static MelonPreferences_Entry<float> ModelHeight, ModelYaw, ModelLift;
        public static MelonPreferences_Entry<bool> CustomLantern;
        public static MelonPreferences_Entry<string> AnimIdle, AnimWalk, AnimRun, AnimSearch, AnimChase, AnimCatch, AnimStunned, AnimChore;
        public static MelonPreferences_Entry<float> AnimSpeed;
        public static MelonPreferences_Entry<float> WalkSpeed, RunSpeed, SightRange, HouseRadius, RaidMinutes, StunSpeed;
        public static MelonPreferences_Entry<int> RaidCoins;

        public static void Load()
        {
            cat = MelonPreferences.CreateCategory("TownshipHermit");
            Enabled = cat.CreateEntry("Enabled", true, null, "Server: false keeps the Hermit away (hermit on / hermit off)");
            HasHome = cat.CreateEntry("HasHome", false, null, "Server: true once his house is set (hermit home <player>)");
            HomeX = cat.CreateEntry("HomeX", 0f); HomeY = cat.CreateEntry("HomeY", 0f); HomeZ = cat.CreateEntry("HomeZ", 0f);
            HasChest = cat.CreateEntry("HasChest", false);
            ChestX = cat.CreateEntry("ChestX", 0f); ChestY = cat.CreateEntry("ChestY", 0f); ChestZ = cat.CreateEntry("ChestZ", 0f); ChestYaw = cat.CreateEntry("ChestYaw", 0f);
            HasExit = cat.CreateEntry("HasExit", false);
            ExitX = cat.CreateEntry("ExitX", 0f); ExitY = cat.CreateEntry("ExitY", 0f); ExitZ = cat.CreateEntry("ExitZ", 0f);
            Points = cat.CreateEntry("Points", "", null, "Server: rooms and spots he walks between and searches (hermit point <player>)");
            Chores = cat.CreateEntry("Chores", "", null, "Server: places he does his chores (hermit chore <player> [kind])");
            WalkSpeed = cat.CreateEntry("WalkSpeed", 1.5f, null, "Server: metres a second while doing chores");
            RunSpeed = cat.CreateEntry("RunSpeed", 4.3f, null, "Server: metres a second while chasing");
            SightRange = cat.CreateEntry("SightRange", 24f, null, "Server: how far he can see");
            HouseRadius = cat.CreateEntry("HouseRadius", 35f, null, "Server: he never goes further than this from his house");
            RaidMinutes = cat.CreateEntry("RaidMinutes", 15f, null, "Server: minutes before the strongbox can be raided again");
            RaidCoins = cat.CreateEntry("RaidCoins", 6, null, "Server: gold coins in a raid");
            CustomModel = cat.CreateEntry("CustomModel", "", null, "Your game: a .glb in UserData\\TownshipHermit to draw him with instead of his own look (empty = his own look)");
            ModelHeight = cat.CreateEntry("ModelHeight", 1.9f, null, "Your game: how tall the custom model stands, in metres");
            ModelYaw = cat.CreateEntry("ModelYaw", 0f, null, "Your game: turns the custom model (180 if it walks backwards)");
            ModelLift = cat.CreateEntry("ModelLift", 0f, null, "Your game: raises the custom model off the ground, in metres");
            CustomLantern = cat.CreateEntry("CustomLantern", true, null, "Your game: keep his lantern light with a custom model");
            AnimIdle = cat.CreateEntry("AnimIdle", "", null, "Your game: the custom model's animation for standing about (empty = picked by name; the log lists them)");
            AnimWalk = cat.CreateEntry("AnimWalk", "", null, "Your game: animation for walking");
            AnimRun = cat.CreateEntry("AnimRun", "", null, "Your game: animation for running");
            AnimSearch = cat.CreateEntry("AnimSearch", "", null, "Your game: animation for looking about when he's searching");
            AnimChase = cat.CreateEntry("AnimChase", "", null, "Your game: animation for chasing");
            AnimCatch = cat.CreateEntry("AnimCatch", "", null, "Your game: animation for grabbing a player (plays once)");
            AnimStunned = cat.CreateEntry("AnimStunned", "", null, "Your game: animation for being stunned");
            AnimChore = cat.CreateEntry("AnimChore", "", null, "Your game: animation for doing his chores");
            AnimSpeed = cat.CreateEntry("AnimSpeed", 1f, null, "Your game: speeds the walk and run animations up (2) or down (0.5) to match his feet");
            StunSpeed = cat.CreateEntry("StunSpeed", 4.5f, null, "Server: how fast a hit or a thrown thing must be to stun him");
        }

        public static void Save() { try { MelonPreferences.Save(); } catch { } }
    }
}
