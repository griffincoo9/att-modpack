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
        public int Beast = -1;      // one of Township Hunts' own beasts (BeastKind)
        public List<Drop> Carves = new List<Drop>();
    }

    public static class Defs
    {
        public static readonly List<HuntDef> All = new List<HuntDef>();

        static Defs()
        {
            Add(new HuntDef
            {
                Key = "bramblehorn", Name = "Bramblehorn",
                Blurb = "A great beast of bark and moss with branching horns. When it lowers its head, get out of the way. It stands winded after a charge: strike then.",
                Beast = (int)BeastKind.Bramblehorn, Scale = 1.2f, HealthTimes = 1f, Coins = 5,
                Carves = { new Drop("Babu_Leg_Bone", 32526, 3), new Drop("Small_Bone_Spike", 61488, 3), new Drop("Gotera_Seedling_Orb", 59342, 2), new Drop("Gold_Ingot", 30092, 1) }
            });
            Add(new HuntDef
            {
                Key = "shalecrawler", Name = "Shalecrawler",
                Blurb = "A slate-shelled crawler grown over with blue crystal. Its shell turns blades; arrows and patience win. Stay clear when it rears up.",
                Beast = (int)BeastKind.Shalecrawler, Scale = 1.2f, HealthTimes = 1f, Coins = 5,
                Carves = { new Drop("Crystal_Shard_Blue", 7092, 4), new Drop("Iron_Ingot", 23012, 3), new Drop("Silver_Ingot", 23528, 2), new Drop("Crystal_Gem_Blue", 8002, 1) }
            });
            Add(new HuntDef
            {
                Key = "gloomstalker", Name = "Gloomstalker",
                Blurb = "A lean shadow-hound with phantom-blue stripes. It circles and leaps. Keep it in front of you.",
                Beast = (int)BeastKind.Gloomstalker, Scale = 1f, HealthTimes = 1f, Coins = 4,
                Carves = { new Drop("Small_Bone_Spike", 61488, 3), new Drop("Silver_Ingot", 23528, 2), new Drop("Crystal_Shard_Blue", 7092, 2), new Drop("Phantom_Head", 43960, 1) }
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
