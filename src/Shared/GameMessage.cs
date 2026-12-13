// Shows text the way the game does: the floating message in front of the player (PlayerController.MessageDisplay).
// Found by name, so a game update can only make it quietly fall back to the log.
using System;
using System.Reflection;

namespace GriffinShared
{
    internal static class GameMessage
    {
        static Type playerType; static PropertyInfo current, display; static MethodInfo show; static Type thirdType;
        static bool looked;

        static void Look()
        {
            looked = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                if (playerType == null) playerType = asm.GetType("PlayerController");
            if (playerType == null) return;
            var any = BindingFlags.Public | BindingFlags.NonPublic;
            current = playerType.GetProperty("Current", any | BindingFlags.Static);
            display = playerType.GetProperty("MessageDisplay", any | BindingFlags.Instance);
            if (display == null) return;
            foreach (var mi in display.PropertyType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (mi.Name != "Display") continue;
                var ps = mi.GetParameters();
                if (ps.Length == 3 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(float)) { show = mi; thirdType = ps[2].ParameterType; break; }
            }
        }

        /// <summary>True if the game showed it (false = no player yet / game changed).</summary>
        public static bool Say(string text, float seconds = 3f)
        {
            try
            {
                if (!looked) Look();
                if (show == null || current == null) return false;
                object p = current.GetValue(null, null);
                if (p == null || (p is UnityEngine.Object && (UnityEngine.Object)p == null)) return false;
                object md = display.GetValue(p, null);
                if (md == null) return false;
                object third = thirdType.IsEnum ? Enum.ToObject(thirdType, 2) : Convert.ChangeType(2, thirdType);
                show.Invoke(md, new object[] { text.Replace("\r", "").Replace("\n", "  ·  "), seconds, third });
                return true;
            }
            catch { return false; }
        }
    }
}
