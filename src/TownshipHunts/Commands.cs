using System;
using System.Text;
using Alta.Console;

namespace TownshipHunts
{
    [Module("hunts", "Township Hunts: the hunt board and its monsters.")]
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
                Main.Log.Msg("Township Hunts commands: hunts setboard <player> | removeboard | list | start <number> <player> | cancel | rest | status");
            }
            catch (Exception ex) { Main.Log.Warning("Township Hunts: couldn't add console commands: " + ex.Message); }
        }

        [Command("setboard", "Puts the hunt board where a player is looking, 2 m in front of them, facing them.")]
        [ServerOnly]
        public static string SetBoard(string player)
        {
            string error; var p = ServerHalf.FindPlayer(player, out error);
            if (p == null) return error;
            ServerHalf.CommandSetBoard(p);
            return "Hunt board placed in front of " + ServerHalf.PlayerName(p) + ".";
        }

        [Command("removeboard", "Takes the hunt board away.")]
        [ServerOnly]
        public static string RemoveBoard() { ServerHalf.CommandRemoveBoard(); return "Hunt board removed."; }

        [Command("list", "Lists the hunts.")]
        public static string List()
        {
            var sb = new StringBuilder();
            foreach (var d in Defs.All) sb.Append(d.Index + 1).Append(". ").Append(d.Name).Append(" (").Append(d.Key).Append(")  ");
            return sb.ToString();
        }

        [Command("start", "Starts a hunt for a player, near them (number or name from  hunts list).")]
        [ServerOnly]
        public static string Start(string hunt, string player)
        {
            var d = Defs.Find(hunt);
            if (d == null) return "No hunt \"" + hunt + "\". " + List();
            string error; var p = ServerHalf.FindPlayer(player, out error);
            if (p == null) return error;
            ServerHalf.CommandStart(d, p);
            return "Starting the hunt for the " + d.Name + " near " + ServerHalf.PlayerName(p) + ".";
        }

        [Command("cancel", "Calls off the running hunt; its monster goes away.")]
        [ServerOnly]
        public static string Cancel() { ServerHalf.CommandCancel(); return "Hunt called off."; }

        [Command("rest", "Lets every hunt be taken again straight away.")]
        [ServerOnly]
        public static string Rest() { ServerHalf.CommandRest(); return "All hunts are ready."; }

        [Command("status", "Shows the board and the running hunt.")]
        public static string Status() { return ServerHalf.Status(); }
    }
}
