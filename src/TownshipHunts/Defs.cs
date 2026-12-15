// The hunts on the board. Every monster is one of A Township Tale's own creatures, grown into a
// named "great" version with more health, and every carving is one of the game's own items.
using System.Collections.Generic;

namespace TownshipHunts
{
    public sealed class Drop
    {
        public string Item;     // game prefab name
        public uint Hash;       // fallback hash from the prefab list, used if the name isn't found
        public int Weight;
        public Drop(string item, uint hash, int weight) { Item = item; Hash = hash; Weight = weight; }
    }

    public sealed class HuntDef
    {
        public int Index;
        public string Key;          // used in config and console
        public string Name;         // shown on the board
        public string Blurb;        // one line on the notice
        public string Creature;     // game prefab to grow (empty for Emberwyrm)
        public uint CreatureHash;
        public float Scale;
        public float HealthTimes;
        public int Coins;           // gold coins each hunter gets when it falls
        public bool IsEmberwyrm;
        public List<Drop> Carves = new List<Drop>();
    }

    public static class Defs
    {
        public static readonly List<HuntDef> All = new List<HuntDef>();

        static Defs()
        {
            Add(new HuntDef
            {
                Key = "stonebark", Name = "Stonebark Elder",
                Blurb = "An old greater gotera, grown huge and slow to anger. Its seed bursts hit hard.",
                Creature = "Greater_Gotera", CreatureHash = 0, Scale = 1.6f, HealthTimes = 4f, Coins = 4,
                Carves = { new Drop("Redwood_Gotera_Core", 41402, 3), new Drop("Gotera_Seedling_Orb", 59342, 4), new Drop("Small_Bone_Spike", 61488, 2), new Drop("Crystal_Shard_Blue", 7092, 1) }
            });
            Add(new HuntDef
            {
                Key = "ironback", Name = "Ironback Turabada",
                Blurb = "A great turabada with an iron-heavy shell. Break its core.",
                Creature = "Turabada_Large_Variant", CreatureHash = 0, Scale = 1.8f, HealthTimes = 5f, Coins = 5,
                Carves = { new Drop("Turabada_Shard_Core", 7900, 2), new Drop("Iron_Ingot", 23012, 4), new Drop("Turabada_Arm", 15584, 2), new Drop("Silver_Ingot", 23528, 1) }
            });
            Add(new HuntDef
            {
                Key = "hollowmaw", Name = "Hollowmaw Wyrm",
                Blurb = "A wyrm big enough to swallow a cart. It burrows, so listen for the ground.",
                Creature = "Wyrm", CreatureHash = 21642, Scale = 1.7f, HealthTimes = 5f, Coins = 6,
                Carves = { new Drop("Crystal_Shard_Blue", 7092, 4), new Drop("Small_Bone_Spike", 61488, 3), new Drop("Crystal_Gem_Blue", 8002, 1), new Drop("Gold_Ingot", 30092, 1) }
            });
            Add(new HuntDef
            {
                Key = "emberwyrm", Name = "Emberwyrm",
                Blurb = "The fire dragon from its lair. Stay behind it, out of its sight.",
                IsEmberwyrm = true, Scale = 1f, HealthTimes = 1f, Coins = 10,
                Carves = { new Drop("Red_Iron_Ingot", 31034, 4), new Drop("Coal", 19658, 3), new Drop("Gold_Ingot", 30092, 2), new Drop("Mythril_Ingot", 24774, 1) }
            });
        }

        static void Add(HuntDef d) { d.Index = All.Count; All.Add(d); }

        public static HuntDef Find(string keyOrNumber)
        {
            if (string.IsNullOrEmpty(keyOrNumber)) return null;
            int n;
            if (int.TryParse(keyOrNumber, out n) && n >= 1 && n <= All.Count) return All[n - 1];
            foreach (var d in All)
                if (string.Equals(d.Key, keyOrNumber, System.StringComparison.OrdinalIgnoreCase) ||
                    d.Name.IndexOf(keyOrNumber, System.StringComparison.OrdinalIgnoreCase) >= 0) return d;
            return null;
        }
    }
}
