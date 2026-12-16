using System;
using Alta.Console;

namespace TownshipHermit
{
    [Module("hermit", "Township Hermit: the grumpy old Hermit who guards his house and strongbox.")]
    [ServerOnly]
    public static class Commands
    {
        static bool registered;

        public static void Register()
        {
            if (registered) return;
            try
            {
                CommandService.CommandCollection.Collect(typeof(Commands).Assembly);
                registered = true;
                Main.Log.Msg("Township Hermit commands: hermit home | point | chore <kind> | chest | exit <player> | undo | clear | marks on/off | on | off | calm | refill | status");
            }
            catch (Exception ex) { Main.Log.Warning("Township Hermit: couldn't add console commands: " + ex.Message); }
        }

        static Player Who(string player, out string error) { return ServerHalf.FindPlayer(player, out error); }

        [Command("home", "Makes the house where a player stands the Hermit's home; he appears there.")]
        [ServerOnly]
        public static string Home(string player)
        {
            string e; var p = Who(player, out e); if (p == null) return e;
            ServerHalf.CommandHome(p);
            return "The Hermit lives here now. Add rooms with  hermit point " + ServerHalf.PlayerName(p) + "  and chores with  hermit chore " + ServerHalf.PlayerName(p) + " sweep.";
        }

        [Command("point", "Adds a spot where a player stands: a room or corner he walks through and searches. Put one in each room and by each doorway.")]
        [ServerOnly]
        public static string Point(string player)
        {
            string e; var p = Who(player, out e); if (p == null) return e;
            ServerHalf.CommandPoint(p);
            return "Spot added.";
        }

        [Command("chore", "Adds a chore where a player stands, facing where they look. Kinds: sweep, tinker, window, read, warm.")]
        [ServerOnly]
        public static string Chore(string player, string kind)
        {
            ChoreKind k;
            try { k = (ChoreKind)Enum.Parse(typeof(ChoreKind), kind, true); } catch { return "No chore \"" + kind + "\". Try sweep, tinker, window, read or warm."; }
            string e; var p = Who(player, out e); if (p == null) return e;
            ServerHalf.CommandChore(p, k);
            return "Chore added: " + k.ToString().ToLowerInvariant() + ".";
        }

        [Command("chest", "Puts the Hermit's strongbox (the game's storage chest) just in front of a player.")]
        [ServerOnly]
        public static string Chest(string player)
        {
            string e; var p = Who(player, out e); if (p == null) return e;
            ServerHalf.CommandChest(p);
            return "Strongbox placed. Stand by it for a few seconds while he isn't after you to raid it.";
        }

        [Command("nochest", "Takes the strongbox away.")]
        [ServerOnly]
        public static string NoChest() { ServerHalf.CommandNoChest(); return "Strongbox removed."; }

        [Command("exit", "Where players he catches are thrown: where a player stands (outside his house).")]
        [ServerOnly]
        public static string Exit(string player)
        {
            string e; var p = Who(player, out e); if (p == null) return e;
            ServerHalf.CommandExit(p);
            return "Caught players will land here.";
        }

        [Command("undo", "Removes the last spot or chore added.")]
        [ServerOnly]
        public static string Undo() { ServerHalf.CommandUndo(); return "Removed the last one."; }

        [Command("clear", "Removes every spot and chore.")]
        [ServerOnly]
        public static string Clear() { ServerHalf.CommandClear(); return "All spots and chores removed."; }

        [Command("marks", "Shows (on) or hides (off) little markers on every spot and chore, for setting up the house.")]
        [ServerOnly]
        public static string Marks(string onOff)
        {
            bool on = !string.Equals(onOff, "off", StringComparison.OrdinalIgnoreCase);
            ServerHalf.CommandMarks(on);
            return on ? "Markers shown: blue = spot, amber = chore." : "Markers hidden.";
        }

        [Command("on", "Lets the Hermit back into his house.")]
        [ServerOnly]
        public static string On() { ServerHalf.CommandEnable(true); return "The Hermit is home."; }

        [Command("off", "Sends the Hermit away.")]
        [ServerOnly]
        public static string Off() { ServerHalf.CommandEnable(false); return "The Hermit has gone away."; }

        [Command("calm", "Makes him forget whoever he's after and go back to his chores.")]
        [ServerOnly]
        public static string Calm() { ServerHalf.CommandCalm(); return "He grumbles and goes back to his chores."; }

        [Command("refill", "Fills the strongbox again straight away.")]
        [ServerOnly]
        public static string Refill() { ServerHalf.CommandRaidReady(); return "The strongbox is full again."; }

        [Command("status", "Shows what the Hermit is doing.")]
        public static string Status() { return ServerHalf.Status(); }
    }
}
