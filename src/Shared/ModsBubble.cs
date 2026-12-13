// One "Mods" bubble on the tablet wheel that all of Griffin's mods put their buttons in.
// Whichever mod loads first makes it; the others find it and add to it.
using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace GriffinShared
{
    internal static class ModsBubble
    {
        public const string Name = "Mods";

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static TabletUILib.TabletBubble Get(string iconResource)
        {
            var wheelType = typeof(TabletUILib.TabletUI).Assembly.GetType("TabletUILib.TabletWheel");
            if (wheelType == null) return TabletUILib.TabletUI.AddBubble(Name, Name);
            var f = wheelType.GetField("bubbles", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var list = f != null ? f.GetValue(null) as IEnumerable : null;
            var nameField = typeof(TabletUILib.TabletBubble).GetField("Name", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (list != null && nameField != null)
                foreach (var o in list)
                {
                    var b = o as TabletUILib.TabletBubble;
                    if (b != null && (nameField.GetValue(b) as string) == Name) return b;
                }
            var made = TabletUILib.TabletUI.AddBubble(Name, Name);
            if (!string.IsNullOrEmpty(iconResource)) { try { made.Image(iconResource, null); } catch { } }
            return made;
        }
    }
}
