// Township Textures - texture pack loader for A Township Tale (PC VR, MelonLoader, Mono build)
//
//   Put packs in   <game>\UserData\TexturePacks\<Pack Name>\   as .png or .jpg files named after the game's
//   texture, e.g.  Wood_Planks_Albedo.png  replaces the texture called "Wood_Planks_Albedo". Subfolders are fine.
//   Several packs: all load, in alphabetical order, later ones win. Or list them in ActivePacks.
//
//   Home  reload packs (ReloadKey setting) (edit a PNG, press it, see it in game)
//   F6  dump: writes every loaded texture name to _Dump\texture_names.txt, and saves PNGs of the
//       textures on things within DumpRadius metres of you into _Dump\, ready to edit.
//
//   Client-only: changes what you see, nothing on the server.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Runtime.CompilerServices;
using MelonLoader;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

[assembly: MelonInfo(typeof(TownshipTextures.Main), "Township Textures", "1.13.0", "Griffin")]
[assembly: MelonGame("Alta", "A Township Tale")]

namespace TownshipTextures
{
    public class Main : MelonMod
    {
        static MelonPreferences_Category Prefs;
        static MelonPreferences_Entry<string> ActivePacks;
        static MelonPreferences_Entry<bool> Enabled, Compress, Hotkeys;
        static MelonPreferences_Entry<float> ScanInterval, DumpRadius, AutoDumpRadius;
        static MelonPreferences_Entry<bool> AutoDump, FullDump;
        static MelonPreferences_Entry<int> McTiles;
        static MelonPreferences_Entry<bool> WatchPacks;
        static MelonPreferences_Entry<string> ReloadKeyPref, DumpKeyPref, DiagKeyPref, PackKeyPref, MenuKeyPref;
        

        string root, dumpDir;
        bool active, hotkeysBroken, busyDump;

        // texture name (normalised) -> file path, from the packs
        readonly Dictionary<string, string> index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // loaded replacements, keyed by name + linear flag
        readonly Dictionary<string, Texture2D> loaded = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<int> seenMaterials = new HashSet<int>();
        readonly HashSet<int> ourTextures = new HashSet<int>();

        struct Swap { public Material mat; public int prop; public Texture orig; }
        struct TerrainSwap { public TerrainLayer layer; public int slot; public Texture2D orig; }
        readonly List<Swap> swaps = new List<Swap>();
        readonly List<TerrainSwap> terrainSwaps = new List<TerrainSwap>();

        int generation;
        readonly HashSet<string> dumpedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        float nextNamesWrite;   // bumps on reload so an old scan stops

        // ---- used by Mod Menu ----
        public bool IsEnabled { get { return Enabled != null && Enabled.Value; } }
        public void SetEnabled(bool on)
        {
            if (!active || on == IsEnabled) return;
            Enabled.Value = on; MelonPreferences.Save();
            if (on) Reload(); else { generation++; RestoreAll(); LoggerInstance.Msg("Township Textures: off - original textures back"); }
        }
        public void ReloadPacks() { if (active) Reload(); }

        public override void OnInitializeMelon()
        {
            Prefs = MelonPreferences.CreateCategory("TownshipTextures", "Township Textures");
            Enabled      = Prefs.CreateEntry("Enabled", true);
            ActivePacks  = Prefs.CreateEntry("ActivePacks", "", description: "Comma-separated pack folder names, in load order (later wins). Empty = all packs, alphabetical");
            Compress     = Prefs.CreateEntry("Compress", true, description: "Compress replacement textures to save video memory (recommended)");
            ScanInterval = Prefs.CreateEntry("ScanSeconds", 6f, description: "How often to look for newly loaded materials");
            DumpRadius   = Prefs.CreateEntry("DumpRadius", 12f, description: "F6 saves textures of things within this many metres of you");
            AutoDump     = Prefs.CreateEntry("AutoDump", true, description: "Save the original textures of things around you into _Dump automatically while you play. Turn off once you have what you need");
            FullDump     = Prefs.CreateEntry("FullDumpOnStart", false, description: "One-time export of every game texture into _Dump at the main menu. Turns itself off when done");
            WatchPacks   = Prefs.CreateEntry("WatchFolder", true, description: "Load packs added to (or edited in) TexturePacks while the game runs, no restart needed");
            McTiles      = Prefs.CreateEntry("MinecraftTiles", 8, description: "Minecraft packs: how many times a block texture repeats across an ATT texture (bigger = smaller blocks)");
            AutoDumpRadius = Prefs.CreateEntry("AutoDumpRadius", 25f, description: "Auto-save textures of things within this many metres");
            Hotkeys      = Prefs.CreateEntry("Hotkeys", true, description: "Reload and dump keys on/off");
            ReloadKeyPref = Prefs.CreateEntry("ReloadKey", "", description: "Key that reloads packs (empty = none; use the Mod Menu button). Key name: Insert, PageUp, F4, Numpad0 ...");
            if (string.Equals(ReloadKeyPref.Value.Trim(), "Insert", StringComparison.OrdinalIgnoreCase) || string.Equals(ReloadKeyPref.Value.Trim(), "Home", StringComparison.OrdinalIgnoreCase)) { ReloadKeyPref.Value = ""; MelonPreferences.Save(); }   // Home now opens Mod Menu
            DumpKeyPref   = Prefs.CreateEntry("DumpKey", "F6", description: "Key that saves textures near you");
            PackKeyPref   = Prefs.CreateEntry("PackKey", "PageUp", description: "Key that switches texture pack: All -> each pack -> None");
            MenuKeyPref   = Prefs.CreateEntry("MenuKey", "Home", description: "Key that opens the texture pack menu (on your monitor)");
            DiagKeyPref   = Prefs.CreateEntry("DiagnoseKey", "End", description: "Writes what's under your feet / in front of you / near you to _Dump\\diagnose.txt");

            active = !Application.isBatchMode;
            if (!active) { LoggerInstance.Msg("Township Textures: server detected, doing nothing (client-only mod)."); return; }

            root = Path.Combine(Path.Combine(Directory.GetCurrentDirectory(), "UserData"), "TexturePacks");
            dumpDir = Path.Combine(root, "_Dump");
            Directory.CreateDirectory(root);
            WriteReadme();
            BuildIndex();
            MelonCoroutines.Start(ScanLoop());
            MelonCoroutines.Start(WatchFolder());
            MelonCoroutines.Start(AutoDumpLoop());
            if (FullDump.Value) MelonCoroutines.Start(FullDumpRun());
            try { AddTabletApp(); tabletApp = true; }
            catch (Exception e) { LoggerInstance.Msg("Township Textures: no tablet app (" + e.GetBaseException().Message + ") - Home key menu only"); }
        }

        public override void OnUpdate()
        {
            if (active && painted.Count > 0 && Time.unscaledTime >= nextRepaint)
            {
                nextRepaint = Time.unscaledTime + 0.25f;
                try { KeepPictures(); } catch (Exception e) { LoggerInstance.Warning("Township Textures: keeping model pictures - " + e.GetBaseException().Message); painted.Clear(); }
            }
            if (!active || !Hotkeys.Value || hotkeysBroken) return;
            try
            {
                if (Keys.Down(ReloadKeyPref.Value)) Reload();
                if (Keys.Down(DumpKeyPref.Value) && !busyDump) MelonCoroutines.Start(Dump(false));
                if (Keys.Down(DiagKeyPref.Value)) Diagnose();
                if (Keys.Down(PackKeyPref.Value)) NextPack();
                MenuUpdate();
            }
            catch (Exception e)
            {
                hotkeysBroken = true;
                LoggerInstance.Warning("Township Textures: hotkeys unavailable (" + e.GetBaseException().Message + ")");
            }
        }

        // ---------------- packs ----------------
        static string Norm(string name)
        {
            var sb = new StringBuilder(name.Length);
            foreach (char c in name.Trim()) sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            return sb.ToString();
        }

        void BuildIndex()
        {
            index.Clear();
            barSpecs.Clear();
            objRules.Clear();
            modelRules.Clear();
            kits.Clear();
            mcItems.Clear();
            ReadCustomMetals();
            var packs = new List<string>();
            if (!string.IsNullOrEmpty(ActivePacks.Value.Trim()))
            {
                foreach (var p in ActivePacks.Value.Split(','))
                {
                    string dir = Path.Combine(root, p.Trim());
                    if (Directory.Exists(dir) || (File.Exists(dir) && dir.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))) packs.Add(dir);
                    else LoggerInstance.Warning("Township Textures: pack not found: " + p.Trim());
                }
            }
            else
            {
                foreach (var dir in Directory.GetDirectories(root))
                    if (!Path.GetFileName(dir).StartsWith("_")) packs.Add(dir);
                foreach (var zip in Directory.GetFiles(root, "*.zip"))
                    if (!Path.GetFileName(zip).StartsWith("_")) packs.Add(zip);   // Minecraft resource packs
                // a pack can hold priority.txt with a number: higher loads later and wins. Ties: alphabetical.
                packs.Sort((a, b) =>
                {
                    int c = PackPriority(a).CompareTo(PackPriority(b));
                    return c != 0 ? c : StringComparer.OrdinalIgnoreCase.Compare(a, b);
                });
            }

            foreach (var pack in packs)
            {
                int mc = IndexMinecraft(pack);
                if (mc >= 0) { LoggerInstance.Msg("Township Textures: Minecraft pack '" + Path.GetFileName(pack) + "' - " + mc + " ATT textures mapped"); continue; }
                if (!Directory.Exists(pack)) continue;
                int n = 0, simple = 0;
                var images = new List<string>();
                foreach (var f in Directory.GetFiles(pack, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg") images.Add(f);
                }
                ReadBarFiles(pack);
                ReadObjectRules(pack);
                ReadModelRules(pack);
                foreach (var f in images) simple += AddSimple(f);                  // simple / Minecraft names first...
                foreach (var f in images)                                          // ...then exact ATT names win
                {
                    string key = Norm(Path.GetFileNameWithoutExtension(f));
                    bool isSimple = false;
                    foreach (var row in SimpleNames) if (string.Equals(row[0], Path.GetFileNameWithoutExtension(f).Trim().Replace(' ', '_'), StringComparison.OrdinalIgnoreCase)) isSimple = true;
                    if (isSimple) continue;
                    index[key] = f;
                    n++;
                }
                LoggerInstance.Msg("Township Textures: pack '" + Path.GetFileName(pack) + "' - " + n + " textures" + (simple > 0 ? ", simple names cover " + simple + " more" : ""));
            }
            LoggerInstance.Msg("Township Textures: " + index.Count + " replacement textures ready" + (Enabled.Value ? "" : " (disabled)"));
        }

        // ---------------- Minecraft resource packs ----------------
        // ATT texture name, tint (hex, "" = none), Minecraft block texture names to try (new names first, then pre-1.13 names)
        static readonly string[][] McMap =
        {
            new[] { "Dirt_01_diffuse", "", "dirt" },
            new[] { "hard_dirt_01_diffuse", "", "coarse_dirt", "dirt" },
            new[] { "hard_dirt_03_diffuse", "", "coarse_dirt", "dirt" },
            new[] { "dark_dirt_01_diffuse", "", "podzol_top", "dirt_podzol_top", "dirt" },
            new[] { "rocky_dirt_02_diffuse", "", "gravel", "coarse_dirt" },
            new[] { "Rock_face_03_diffuse", "", "stone" },
            new[] { "rock_face_01_diffuse_02", "", "stone" },
            new[] { "rock_crag_03_diffuse", "", "andesite", "stone_andesite", "stone" },
            new[] { "rock_crag_04_diffuse", "", "andesite", "stone_andesite", "stone" },
            new[] { "boulder_cliff_fill_04_diffuse", "", "stone" },
            new[] { "boulder_cliff_fill_05_diffuse", "", "stone" },
            new[] { "boulder_cliff_fill_06_diffuse_v2", "", "stone" },
            new[] { "largeBoulder_03_diffuse", "", "cobblestone" },
            new[] { "Boulder_06_diffuse", "", "cobblestone" },
            new[] { "Boulder_07_diffuse", "", "mossy_cobblestone", "cobblestone_mossy", "cobblestone" },
            new[] { "caveRock_d", "", "deepslate", "stone" },
            new[] { "stones_d", "", "cobblestone" },
            new[] { "Slate_02_diffuse", "", "deepslate", "stone" },
            new[] { "mushroom_biome_boulder_01_diffuse", "", "tuff", "stone" },
            new[] { "Snow_Texture_03_d", "", "snow" },
            new[] { "woodenPlanks_diffuse", "", "oak_planks", "planks_oak" },
            new[] { "planks_diffuse_PlatformTexture_tex", "", "oak_planks", "planks_oak" },
            new[] { "Structural_Timber", "", "stripped_oak_log", "oak_log", "log_oak" },
            new[] { "Oiled timber", "", "dark_oak_planks", "planks_big_oak" },
            new[] { "Roof_02_diffuse", "", "red_terracotta", "hardened_clay_stained_red", "bricks", "brick" },
            new[] { "BrickPanels_diffuse", "", "bricks", "brick" },
            new[] { "Brick_diffuse_PlatformTexture_tex", "", "bricks", "brick" },
            new[] { "stone_wall_01_diffuse", "", "stone_bricks", "stonebrick" },
            new[] { "stone_wallPiece_01_diffuse", "", "stone_bricks", "stonebrick" },
            new[] { "MetalPanels_diffuse", "", "iron_block" },
            new[] { "MetalPanels_diffuse_light", "", "iron_block" },
            new[] { "ATT_IronPanels_Albedo", "", "iron_block" },
            new[] { "Hay", "", "hay_block_side" },
            new[] { "flint_stone_coal_d", "", "coal_ore" },
            // overworld ground (MegaSplat texture arrays) - layers identified from the exported pictures
            new[] { "ATT_TerrainLayers__0", "", "stone" },
            new[] { "ATT_TerrainLayers__1", "", "dirt" },
            new[] { "ATT_TerrainLayers__2", "", "coarse_dirt", "gravel", "dirt" },
            new[] { "ATT_TerrainLayers__3", "", "dirt" },
            new[] { "ATT_TerrainLayers__4", "79C05A", "grass_block_top", "grass_top" },
            new[] { "ATT_TerrainLayers__5", "", "dirt" },
            new[] { "ATT_TerrainLayers__6", "", "coarse_dirt", "dirt" },
            new[] { "ATT_TerrainLayers__7", "", "stone" },
            new[] { "ATT_TerrainLayers__8", "", "coarse_dirt", "gravel", "dirt" },
            new[] { "ATT_TerrainLayers__9", "", "dirt" },
            new[] { "ATT_TerrainLayers__10", "", "stone" },
            new[] { "ATT_TerrainLayers__11", "", "cobblestone" },
            new[] { "ATT_TerrainLayers__12", "", "podzol_top", "dirt_podzol_top", "dirt" },
            new[] { "ATT_TerrainLayers__13", "", "stone" },
            new[] { "ATT_TerrainLayers__14", "", "stone" },
            new[] { "ATT_TerrainLayers__15", "79C05A", "grass_block_top", "grass_top" },
            new[] { "ATT_TerrainLayers__16", "", "coarse_dirt", "gravel", "dirt" },
            new[] { "ATT_TerrainLayers__17", "", "dirt" },
            new[] { "ATT_TerrainLayers__18", "", "dirt" },
            new[] { "ATT_TerrainLayers__19", "", "gravel" },
            new[] { "ATT_TerrainLayers__20", "", "stone" },
            new[] { "TOW_MeshTerrain_diff_tarray__0", "", "stone" },
            new[] { "TOW_MeshTerrain_diff_tarray__1", "", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__2", "", "coarse_dirt", "gravel", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__3", "", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__4", "79C05A", "grass_block_top", "grass_top" },
            new[] { "TOW_MeshTerrain_diff_tarray__5", "", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__6", "", "coarse_dirt", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__7", "", "stone" },
            new[] { "TOW_MeshTerrain_diff_tarray__8", "", "coarse_dirt", "gravel", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__9", "", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__10", "", "stone" },
            new[] { "TOW_MeshTerrain_diff_tarray__11", "", "cobblestone" },
            new[] { "TOW_MeshTerrain_diff_tarray__12", "", "podzol_top", "dirt_podzol_top", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__13", "", "stone" },
            new[] { "TOW_MeshTerrain_diff_tarray__14", "", "stone" },
            new[] { "TOW_MeshTerrain_diff_tarray__15", "79C05A", "grass_block_top", "grass_top" },
            new[] { "TOW_MeshTerrain_diff_tarray__16", "", "coarse_dirt", "gravel", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__17", "", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__18", "", "dirt" },
            new[] { "TOW_MeshTerrain_diff_tarray__19", "", "gravel" },
            new[] { "TOW_MeshTerrain_diff_tarray__20", "", "stone" },
            new[] { "TOW_Overworld_diff_tarray__0", "", "stone" },
            new[] { "TOW_Overworld_diff_tarray__1", "", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__2", "79C05A", "grass_block_top", "grass_top" },
            new[] { "TOW_Overworld_diff_tarray__3", "", "coarse_dirt", "gravel", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__4", "", "coarse_dirt", "gravel", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__5", "", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__6", "", "stone" },
            new[] { "TOW_Overworld_diff_tarray__7", "", "coarse_dirt", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__8", "", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__9", "", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__10", "", "stone" },
            new[] { "TOW_Overworld_diff_tarray__11", "", "stone" },
            new[] { "TOW_Overworld_diff_tarray__12", "79C05A", "grass_block_top", "grass_top" },
            new[] { "TOW_Overworld_diff_tarray__13", "", "cobblestone" },
            new[] { "TOW_Overworld_diff_tarray__14", "", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__15", "", "podzol_top", "dirt_podzol_top", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__16", "", "stone" },
            new[] { "TOW_Overworld_diff_tarray__17", "", "stone" },
            new[] { "TOW_Overworld_diff_tarray__18", "", "stone" },
            new[] { "TOW_Overworld_diff_tarray__19", "79C05A", "grass_block_top", "grass_top" },
            new[] { "TOW_Overworld_diff_tarray__20", "", "coarse_dirt", "gravel", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__21", "", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__22", "", "dirt" },
            new[] { "TOW_Overworld_diff_tarray__23", "", "gravel" },
            new[] { "TOW_Overworld_diff_tarray__24", "", "snow" },
            // tree trunks (bark + cut rings on one sheet; the log texture tiles over it)
            new[] { "woodcutting_d", "", "oak_log", "log_oak" },
            new[] { "woodcutting_birch_wood_d", "", "birch_log", "log_birch" },
            new[] { "woodcutting_redwood_d", "", "spruce_log", "log_spruce" },
            new[] { "woodcutting_ash_wood_d", "", "dark_oak_log", "log_big_oak" },
            new[] { "woodcutting_walnut_wood_d", "", "jungle_log", "log_jungle" },
            new[] { "foliage_treeBark_roots", "", "oak_log", "log_oak" },
            // more colour textures
            new[] { "thatch_d", "", "hay_block_side" },
            new[] { "fence_diffuse", "", "oak_planks", "planks_oak" },
            new[] { "ATT_Wood", "", "oak_planks", "planks_oak" },
            new[] { "BucketWood", "", "oak_planks", "planks_oak" },
            new[] { "WoodlandBucketWood", "", "spruce_planks", "planks_spruce" },
            new[] { "ATT_Iron", "", "iron_block" },
            new[] { "Iron_Strapping", "", "iron_block" },
            new[] { "BucketIron", "", "iron_block" },
            new[] { "cloth_canvas_d", "", "white_wool", "wool_colored_white" },
            new[] { "Woven sailcloth", "", "white_wool", "wool_colored_white" },
            new[] { "Leather_4w", "", "brown_wool", "wool_colored_brown" },
            new[] { "ATT_Leather_Albedo", "", "brown_wool", "wool_colored_brown" },
            new[] { "ore_diffuse", "", "iron_ore" },
            new[] { "coalBed_diffuse", "", "coal_ore" },
            new[] { "CoalBed_MainTex", "", "coal_ore" },
            new[] { "Gravestone_Diffuse", "", "mossy_stone_bricks", "stonebrick_mossy", "stone_bricks", "stonebrick" },
            new[] { "ruins_02_diffuse", "", "chiseled_stone_bricks", "stonebrick_carved", "stone_bricks" },
            new[] { "Ruins_diffuse_02", "", "chiseled_stone_bricks", "stonebrick_carved", "stone_bricks" },
            new[] { "ruins_02_diffuse_PlatformTexture_tex", "", "stone_bricks", "stonebrick" },
            // grey textures ATT tints itself: use a grey version of the block so the game's colours still work
            new[] { "planks_greypack", "GRAY", "oak_planks", "planks_oak" },
            new[] { "foliage_treeBark_greypack", "GRAY", "oak_log", "log_oak" },
            new[] { "leather_greypack", "GRAY", "brown_wool", "wool_colored_brown" },
            new[] { "leather_materials_greypack_tex", "GRAY", "brown_wool", "wool_colored_brown" },
            new[] { "cloth_canvas_greypack", "GRAY", "white_wool", "wool_colored_white" },
            new[] { "BrickPanels_greypack", "GRAY", "bricks", "brick" },
            new[] { "sandstone_greypack", "GRAY", "sandstone", "sandstone_normal" },
            new[] { "straw_weave_greypack_PlatformTexture_tex", "GRAY", "hay_block_side" },
            new[] { "pot_greypack", "GRAY", "terracotta", "hardened_clay" },
            new[] { "Crystal_greypack", "GRAY", "amethyst_block", "glass" },
        };

        // Simple names a pack can use instead of exact ATT names. "GRAY" rows are textures ATT colours itself.
        static readonly string[][] SimpleNames =
        {
            new[] { "dirt", "Dirt_01_diffuse", "hard_dirt_01_diffuse", "hard_dirt_03_diffuse", "dark_dirt_01_diffuse", "rocky_dirt_02_diffuse" },
            new[] { "mud", "dark_dirt_01_diffuse" },
            new[] { "gravel", "rocky_dirt_02_diffuse" },
            new[] { "stone", "Rock_face_03_diffuse", "rock_face_01_diffuse_02", "rock_crag_03_diffuse", "rock_crag_04_diffuse", "boulder_cliff_fill_04_diffuse", "boulder_cliff_fill_05_diffuse", "boulder_cliff_fill_06_diffuse_v2", "caveRock_d", "Slate_02_diffuse", "mushroom_biome_boulder_01_diffuse" },
            new[] { "rock", "Rock_face_03_diffuse", "rock_face_01_diffuse_02", "rock_crag_03_diffuse", "rock_crag_04_diffuse", "boulder_cliff_fill_04_diffuse", "boulder_cliff_fill_05_diffuse", "boulder_cliff_fill_06_diffuse_v2" },
            new[] { "cliff", "boulder_cliff_fill_04_diffuse", "boulder_cliff_fill_05_diffuse", "boulder_cliff_fill_06_diffuse_v2", "Rock_face_03_diffuse", "rock_face_01_diffuse_02" },
            new[] { "cave", "caveRock_d", "Slate_02_diffuse" },
            new[] { "boulder", "largeBoulder_03_diffuse", "Boulder_06_diffuse", "Boulder_07_diffuse", "stones_d" },
            new[] { "cobblestone", "largeBoulder_03_diffuse", "Boulder_06_diffuse", "Boulder_07_diffuse", "stones_d" },
            new[] { "snow", "Snow_Texture_03_d" },
            new[] { "planks", "woodenPlanks_diffuse", "planks_diffuse_PlatformTexture_tex", "fence_diffuse", "ATT_Wood", "BucketWood", "WoodlandBucketWood", "Oiled timber", "GRAY:planks_greypack" },
            new[] { "wood", "woodenPlanks_diffuse", "planks_diffuse_PlatformTexture_tex", "fence_diffuse", "ATT_Wood", "BucketWood", "WoodlandBucketWood", "Oiled timber", "GRAY:planks_greypack" },
            new[] { "log", "woodcutting_d", "woodcutting_birch_wood_d", "woodcutting_redwood_d", "woodcutting_ash_wood_d", "woodcutting_walnut_wood_d", "foliage_treeBark_roots", "Structural_Timber", "GRAY:foliage_treeBark_greypack" },
            new[] { "bark", "woodcutting_d", "woodcutting_birch_wood_d", "woodcutting_redwood_d", "woodcutting_ash_wood_d", "woodcutting_walnut_wood_d", "foliage_treeBark_roots", "GRAY:foliage_treeBark_greypack" },
            new[] { "timber", "Structural_Timber", "Oiled timber" },
            new[] { "fence", "fence_diffuse" },
            new[] { "brick", "BrickPanels_diffuse", "Brick_diffuse_PlatformTexture_tex", "GRAY:BrickPanels_greypack" },
            new[] { "bricks", "BrickPanels_diffuse", "Brick_diffuse_PlatformTexture_tex", "GRAY:BrickPanels_greypack" },
            new[] { "stonebrick", "stone_wall_01_diffuse", "stone_wallPiece_01_diffuse", "ruins_02_diffuse_PlatformTexture_tex" },
            new[] { "wall", "stone_wall_01_diffuse", "stone_wallPiece_01_diffuse" },
            new[] { "ruins", "ruins_02_diffuse", "Ruins_diffuse_02", "ruins_02_diffuse_PlatformTexture_tex" },
            new[] { "roof", "Roof_02_diffuse" },
            new[] { "thatch", "thatch_d", "Hay" },
            new[] { "hay", "Hay", "thatch_d", "GRAY:straw_weave_greypack_PlatformTexture_tex" },
            new[] { "straw", "GRAY:straw_weave_greypack_PlatformTexture_tex", "Hay" },
            new[] { "iron", "MetalPanels_diffuse", "MetalPanels_diffuse_light", "ATT_IronPanels_Albedo", "ATT_Iron", "Iron_Strapping", "BucketIron" },
            new[] { "metal", "MetalPanels_diffuse", "MetalPanels_diffuse_light", "ATT_IronPanels_Albedo", "ATT_Iron", "Iron_Strapping", "BucketIron" },
            new[] { "cloth", "cloth_canvas_d", "Woven sailcloth", "GRAY:cloth_canvas_greypack" },
            new[] { "canvas", "cloth_canvas_d", "Woven sailcloth", "GRAY:cloth_canvas_greypack" },
            new[] { "wool", "cloth_canvas_d", "Woven sailcloth", "GRAY:cloth_canvas_greypack" },
            new[] { "leather", "Leather_4w", "ATT_Leather_Albedo", "GRAY:leather_greypack", "GRAY:leather_materials_greypack_tex" },
            new[] { "sandstone", "GRAY:sandstone_greypack" },
            new[] { "pot", "GRAY:pot_greypack" },
            new[] { "clay", "GRAY:pot_greypack" },
            new[] { "crystal", "GRAY:Crystal_greypack" },
            new[] { "coal", "flint_stone_coal_d", "coalBed_diffuse", "CoalBed_MainTex" },
            new[] { "ore", "ore_diffuse", "coalBed_diffuse", "CoalBed_MainTex" },
            new[] { "gravestone", "Gravestone_Diffuse" },
            // ground layers
            new[] { "grass", "ATT_TerrainLayers__4", "ATT_TerrainLayers__6", "ATT_TerrainLayers__15", "TOW_MeshTerrain_diff_tarray__4", "TOW_MeshTerrain_diff_tarray__6", "TOW_MeshTerrain_diff_tarray__15", "TOW_Overworld_diff_tarray__2", "TOW_Overworld_diff_tarray__7", "TOW_Overworld_diff_tarray__12", "TOW_Overworld_diff_tarray__19" },
            new[] { "ground", "ATT_TerrainLayers__1", "ATT_TerrainLayers__2", "ATT_TerrainLayers__3", "ATT_TerrainLayers__4", "ATT_TerrainLayers__5", "ATT_TerrainLayers__6", "ATT_TerrainLayers__8", "ATT_TerrainLayers__9", "ATT_TerrainLayers__12", "ATT_TerrainLayers__15", "ATT_TerrainLayers__16", "ATT_TerrainLayers__17", "ATT_TerrainLayers__18", "TOW_MeshTerrain_diff_tarray__1", "TOW_MeshTerrain_diff_tarray__2", "TOW_MeshTerrain_diff_tarray__3", "TOW_MeshTerrain_diff_tarray__4", "TOW_MeshTerrain_diff_tarray__5", "TOW_MeshTerrain_diff_tarray__6", "TOW_MeshTerrain_diff_tarray__8", "TOW_MeshTerrain_diff_tarray__9", "TOW_MeshTerrain_diff_tarray__12", "TOW_MeshTerrain_diff_tarray__15", "TOW_MeshTerrain_diff_tarray__16", "TOW_MeshTerrain_diff_tarray__17", "TOW_MeshTerrain_diff_tarray__18", "TOW_Overworld_diff_tarray__1", "TOW_Overworld_diff_tarray__2", "TOW_Overworld_diff_tarray__3", "TOW_Overworld_diff_tarray__4", "TOW_Overworld_diff_tarray__5", "TOW_Overworld_diff_tarray__7", "TOW_Overworld_diff_tarray__8", "TOW_Overworld_diff_tarray__9", "TOW_Overworld_diff_tarray__12", "TOW_Overworld_diff_tarray__14", "TOW_Overworld_diff_tarray__15", "TOW_Overworld_diff_tarray__19", "TOW_Overworld_diff_tarray__20", "TOW_Overworld_diff_tarray__21", "TOW_Overworld_diff_tarray__22" },
            new[] { "dirt", "ATT_TerrainLayers__1", "ATT_TerrainLayers__2", "ATT_TerrainLayers__3", "ATT_TerrainLayers__5", "ATT_TerrainLayers__6", "ATT_TerrainLayers__8", "ATT_TerrainLayers__9", "ATT_TerrainLayers__12", "ATT_TerrainLayers__16", "ATT_TerrainLayers__17", "ATT_TerrainLayers__18", "TOW_MeshTerrain_diff_tarray__1", "TOW_MeshTerrain_diff_tarray__2", "TOW_MeshTerrain_diff_tarray__3", "TOW_MeshTerrain_diff_tarray__5", "TOW_MeshTerrain_diff_tarray__6", "TOW_MeshTerrain_diff_tarray__8", "TOW_MeshTerrain_diff_tarray__9", "TOW_MeshTerrain_diff_tarray__12", "TOW_MeshTerrain_diff_tarray__16", "TOW_MeshTerrain_diff_tarray__17", "TOW_MeshTerrain_diff_tarray__18", "TOW_Overworld_diff_tarray__1", "TOW_Overworld_diff_tarray__3", "TOW_Overworld_diff_tarray__4", "TOW_Overworld_diff_tarray__5", "TOW_Overworld_diff_tarray__7", "TOW_Overworld_diff_tarray__8", "TOW_Overworld_diff_tarray__9", "TOW_Overworld_diff_tarray__14", "TOW_Overworld_diff_tarray__15", "TOW_Overworld_diff_tarray__20", "TOW_Overworld_diff_tarray__21", "TOW_Overworld_diff_tarray__22" },
            new[] { "mud", "ATT_TerrainLayers__12", "TOW_MeshTerrain_diff_tarray__12", "TOW_Overworld_diff_tarray__15" },
            new[] { "gravel", "ATT_TerrainLayers__2", "ATT_TerrainLayers__8", "ATT_TerrainLayers__16", "ATT_TerrainLayers__19", "TOW_MeshTerrain_diff_tarray__2", "TOW_MeshTerrain_diff_tarray__8", "TOW_MeshTerrain_diff_tarray__16", "TOW_MeshTerrain_diff_tarray__19", "TOW_Overworld_diff_tarray__3", "TOW_Overworld_diff_tarray__4", "TOW_Overworld_diff_tarray__20", "TOW_Overworld_diff_tarray__23" },
            new[] { "stone", "ATT_TerrainLayers__0", "ATT_TerrainLayers__7", "ATT_TerrainLayers__10", "ATT_TerrainLayers__13", "ATT_TerrainLayers__14", "ATT_TerrainLayers__20", "TOW_MeshTerrain_diff_tarray__0", "TOW_MeshTerrain_diff_tarray__7", "TOW_MeshTerrain_diff_tarray__10", "TOW_MeshTerrain_diff_tarray__13", "TOW_MeshTerrain_diff_tarray__14", "TOW_MeshTerrain_diff_tarray__20", "TOW_Overworld_diff_tarray__0", "TOW_Overworld_diff_tarray__6", "TOW_Overworld_diff_tarray__10", "TOW_Overworld_diff_tarray__11", "TOW_Overworld_diff_tarray__16", "TOW_Overworld_diff_tarray__17", "TOW_Overworld_diff_tarray__18" },
            new[] { "rock", "ATT_TerrainLayers__0", "ATT_TerrainLayers__7", "ATT_TerrainLayers__10", "ATT_TerrainLayers__13", "ATT_TerrainLayers__14", "ATT_TerrainLayers__20", "TOW_MeshTerrain_diff_tarray__0", "TOW_MeshTerrain_diff_tarray__7", "TOW_MeshTerrain_diff_tarray__10", "TOW_MeshTerrain_diff_tarray__13", "TOW_MeshTerrain_diff_tarray__14", "TOW_MeshTerrain_diff_tarray__20", "TOW_Overworld_diff_tarray__0", "TOW_Overworld_diff_tarray__6", "TOW_Overworld_diff_tarray__10", "TOW_Overworld_diff_tarray__11", "TOW_Overworld_diff_tarray__16", "TOW_Overworld_diff_tarray__17", "TOW_Overworld_diff_tarray__18" },
            new[] { "cobblestone", "ATT_TerrainLayers__11", "TOW_MeshTerrain_diff_tarray__11", "TOW_Overworld_diff_tarray__13" },
            new[] { "snow", "TOW_Overworld_diff_tarray__24" },
        };

        // Adds index entries for one loose image whose name is a simple name or a Minecraft block name.
        // Returns how many ATT textures it covers. Exact ATT-name files are added after these, so they win.
        int AddSimple(string file)
        {
            string n = Path.GetFileNameWithoutExtension(file).Trim().ToLowerInvariant().Replace(' ', '_');
            int count = 0;
            foreach (var row in SimpleNames)
            {
                if (row[0] != n) continue;
                for (int i = 1; i < row.Length; i++)
                {
                    bool gray = row[i].StartsWith("GRAY:");
                    string att = gray ? row[i].Substring(5) : row[i];
                    index[Norm(att)] = "mc|" + file + "|" + file + "|" + (gray ? "GRAY" : "");
                    count++;
                }
            }
            foreach (var row in McMap)                       // Minecraft block names, e.g. oak_planks.png, cobblestone.png
                for (int i = 2; i < row.Length; i++)
                    if (row[i] == n && !index.ContainsKey(Norm(row[0])))
                    { index[Norm(row[0])] = "mc|" + file + "|" + file + "|" + row[1]; count++; break; }
            return count;
        }

        // Returns -1 if this isn't a Minecraft pack, otherwise how many ATT textures it maps.
        int IndexMinecraft(string pack)
        {
            var blocks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // "stone" -> entry/path
            try
            {
                if (File.Exists(pack) && pack.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    using (var fs = File.OpenRead(pack))
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                        foreach (var e in zip.Entries)
                        {
                            AddBlock(blocks, e.FullName.Replace('\\', '/'), e.FullName);
                            AddItem(pack, e.FullName.Replace('\\', '/'), e.FullName);
                        }
                }
                else if (Directory.Exists(pack))
                {
                    bool isMc = false;
                    foreach (var d in Directory.GetDirectories(pack, "textures", SearchOption.AllDirectories))
                        if (d.Replace('\\', '/').ToLowerInvariant().Contains("assets/minecraft/textures")) { isMc = true; break; }
                    if (!isMc) return -1;
                    foreach (var f in Directory.GetFiles(pack, "*.png", SearchOption.AllDirectories))
                    {
                        AddBlock(blocks, f.Replace('\\', '/'), f);
                        AddItem(pack, f.Replace('\\', '/'), f);
                    }
                }
                else return -1;
            }
            catch (Exception e) { LoggerInstance.Warning("Township Textures: couldn't read " + pack + " - " + e.GetBaseException().Message); return -1; }

            if (blocks.Count == 0) return File.Exists(pack) ? 0 : -1;
            int n = 0;
            foreach (var row in McMap)
                for (int i = 2; i < row.Length; i++)
                {
                    string where;
                    if (!blocks.TryGetValue(row[i], out where)) continue;
                    index[Norm(row[0])] = "mc|" + pack + "|" + where + "|" + row[1];
                    n++;
                    break;
                }
            return n;
        }

        static void AddBlock(Dictionary<string, string> blocks, string norm, string where)
        {
            string l = norm.ToLowerInvariant();
            int i = l.IndexOf("assets/minecraft/textures/block/", StringComparison.Ordinal);
            if (i < 0) i = l.IndexOf("assets/minecraft/textures/blocks/", StringComparison.Ordinal);
            if (i < 0 || !l.EndsWith(".png")) return;
            string name = Path.GetFileNameWithoutExtension(norm);
            blocks[name] = where;
        }

        Texture2D LoadMinecraft(string spec, Texture original, bool linear)
        {
            try
            {
                string[] parts = spec.Split('|');   // mc | pack | entry | tint
                string pack = parts[1], entry = parts[2], tintHex = parts.Length > 3 ? parts[3] : "";
                byte[] bytes;
                if (File.Exists(pack) && pack.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    using (var fs = File.OpenRead(pack))
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                    using (var st = zip.GetEntry(entry).Open())
                    using (var ms = new MemoryStream()) { st.CopyTo(ms); bytes = ms.ToArray(); }
                }
                else bytes = File.ReadAllBytes(entry);

                var src = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                if (!ImageConversion.LoadImage(src, bytes, false)) { UnityEngine.Object.Destroy(src); return null; }
                int w = src.width;
                int h = Mathf.Min(src.height, w);                     // animated blocks are tall strips: use the first frame
                Color[] px = src.GetPixels(0, src.height - h, w, h);
                UnityEngine.Object.Destroy(src);

                Color tint;
                if (tintHex == "GRAY")
                {
                    // ATT's ramp shaders colour these themselves: hand over brightness only, centred like the original greypacks
                    float sum = 0f;
                    for (int i = 0; i < px.Length; i++) sum += px[i].grayscale;
                    float mean = Mathf.Max(0.05f, sum / Mathf.Max(1, px.Length));
                    for (int i = 0; i < px.Length; i++) { float g = Mathf.Clamp01(0.55f + (px[i].grayscale - mean) * 1.2f); px[i] = new Color(g, g, g, px[i].a); }
                }
                else if (!string.IsNullOrEmpty(tintHex) && ColorUtility.TryParseHtmlString("#" + tintHex, out tint))
                    for (int i = 0; i < px.Length; i++) { var c = px[i]; px[i] = new Color(c.r * tint.r, c.g * tint.g, c.b * tint.b, c.a); }
                for (int i = 0; i < px.Length; i++) px[i].a = 1f;   // ATT surfaces are solid

                // 16px Minecraft blocks repeat MinecraftTiles times; bigger hand-made images repeat less (512px+ = once)
                int tiles = Mathf.Clamp(Mathf.RoundToInt(McTiles.Value * 16f / Mathf.Max(16, w)), 1, 64);
                while (w * tiles > 2048 && tiles > 1) tiles--;
                var tex = new Texture2D(w * tiles, h * tiles, TextureFormat.RGBA32, true, linear);
                for (int ty = 0; ty < tiles; ty++)
                    for (int tx = 0; tx < tiles; tx++)
                        tex.SetPixels(tx * w, ty * h, w, h, px);
                tex.name = original.name + " (minecraft)";
                tex.filterMode = w <= 64 ? FilterMode.Point : FilterMode.Trilinear;   // crisp pixels for pixel art
                tex.wrapMode = TextureWrapMode.Repeat;
                tex.anisoLevel = 1;
                tex.Apply(true, true);
                return tex;
            }
            catch (Exception e) { LoggerInstance.Warning("Township Textures: Minecraft texture failed (" + spec + ") - " + e.GetBaseException().Message); return null; }
        }

        static int PackPriority(string packDir)
        {
            try
            {
                bool isZip = File.Exists(packDir) && packDir.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                if (isZip)
                {
                    // Minecraft zips: priority 20 (beat normal packs) unless "<zip name>.priority.txt" says otherwise
                    string side = packDir.Substring(0, packDir.Length - 4) + ".priority.txt";
                    int z;
                    return File.Exists(side) && int.TryParse(File.ReadAllText(side).Trim(), out z) ? z : 20;
                }
                if (Directory.Exists(Path.Combine(packDir, "assets")) && !File.Exists(Path.Combine(packDir, "priority.txt"))) return 20;
                string f = Path.Combine(packDir, "priority.txt");
                int n;
                if (File.Exists(f) && int.TryParse(File.ReadAllText(f).Trim(), out n)) return n;
            }
            catch { }
            return 0;
        }

        Texture2D GetReplacement(string key, Texture original)
        {
            string path;
            if (!index.TryGetValue(key, out path)) return null;
            bool linear = IsLinear(original);
            string cacheKey = key + (linear ? "|L" : "|S");
            Texture2D tex;
            if (loaded.TryGetValue(cacheKey, out tex)) return tex;
            if (path.StartsWith("mc|"))
            {
                tex = LoadMinecraft(path, original, linear);
                loaded[cacheKey] = tex;
                if (tex != null) ourTextures.Add(tex.GetInstanceID());
                return tex;
            }

            try
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path), false))
                {
                    LoggerInstance.Warning("Township Textures: couldn't read " + path);
                    UnityEngine.Object.Destroy(tex);
                    loaded[cacheKey] = null;
                    return null;
                }
                tex.name = original.name + " (pack)";
                tex.wrapMode = original.wrapMode;
                tex.filterMode = original.filterMode;
                tex.anisoLevel = Mathf.Max(original.anisoLevel, 4);
                if (Compress.Value && tex.width % 4 == 0 && tex.height % 4 == 0) tex.Compress(true);
                tex.Apply(true, true);   // upload and free the CPU copy
                ourTextures.Add(tex.GetInstanceID());
                loaded[cacheKey] = tex;
                return tex;
            }
            catch (Exception e)
            {
                LoggerInstance.Warning("Township Textures: failed on " + path + " - " + e.GetBaseException().Message);
                loaded[cacheKey] = null;
                return null;
            }
        }

        static bool IsLinear(Texture t)
        {
            try { return !GraphicsFormatUtility.IsSRGBFormat(t.graphicsFormat); } catch { return false; }
        }

        // ---------------- applying ----------------
        // log a background step that took long enough to be felt as a hitch (at most once a minute per step)
        readonly Dictionary<string, float> slowLogged = new Dictionary<string, float>();
        void Slow(string step, System.Diagnostics.Stopwatch w)
        {
            double ms = w.Elapsed.TotalMilliseconds;
            float last;
            if (ms < 8 || (slowLogged.TryGetValue(step, out last) && Time.realtimeSinceStartup - last < 60)) return;
            slowLogged[step] = Time.realtimeSinceStartup;
            LoggerInstance.Msg("Township Textures: background step '" + step + "' took " + ms.ToString("0.0") + " ms (a small hitch)");
        }

        IEnumerator ScanLoop()
        {
            var props = new List<int>();
            while (true)
            {
                int gen = generation;
                if (Enabled.Value && (index.Count > 0 || objRules.Count > 0 || modelRules.Count > 0 || mcItems.Count > 0))
                {
                    int replaced = 0, work = 0;
                    Material[] mats = null;
                    try { mats = Resources.FindObjectsOfTypeAll<Material>(); } catch { }
                    if (mats != null)
                    {
                        foreach (var m in mats)
                        {
                            if (gen != generation) break;
                            if (m == null) continue;
                            try
                            {
                                props.Clear();
                                m.GetTexturePropertyNameIDs(props);
                                foreach (int id in props)
                                {
                                    Texture t = m.GetTexture(id);
                                    if (t == null || ourTextures.Contains(t.GetInstanceID()) || string.IsNullOrEmpty(t.name)) continue;
                                    var arr = t as Texture2DArray;
                                    if (arr != null)
                                    {
                                        DumpArray(arr);
                                        var arep = GetArrayReplacement(arr);
                                        if (arep != null) { swaps.Add(new Swap { mat = m, prop = id, orig = t }); m.SetTexture(id, arep); replaced++; }
                                        continue;
                                    }
                                    Texture2D rep = GetReplacement(Norm(t.name), t);
                                    if (rep == null) continue;
                                    swaps.Add(new Swap { mat = m, prop = id, orig = t });   // only happens while t is still the original
                                    m.SetTexture(id, rep);
                                    replaced++;
                                }
                            }
                            catch { }
                            if (++work % 150 == 0) yield return null;   // spread the work over frames
                        }
                    }
                    // one step per frame (each is a whole-world search), timed so slow ones show up in the log
                    if (gen == generation) { var w = System.Diagnostics.Stopwatch.StartNew(); replaced += ScanTerrain(); Slow("terrain", w); yield return null; }
                    if (gen == generation) { var w = System.Diagnostics.Stopwatch.StartNew(); ApplyBars(); Slow("stat bars", w); yield return null; }
                    if (gen == generation && mcItems.Count > 0) { var w = System.Diagnostics.Stopwatch.StartNew(); try { ApplyMcTools(); } catch (Exception e) { LoggerInstance.Warning("Township Textures: Minecraft tools - " + e.GetBaseException().Message); } Slow("Minecraft tools", w); yield return null; }
                    if (gen == generation && modelRules.Count > 0) { var w = System.Diagnostics.Stopwatch.StartNew(); try { ApplyModelRules(); } catch (Exception e) { LoggerInstance.Warning("Township Textures: models.txt - " + e.GetBaseException().Message); } Slow("models.txt", w); yield return null; }
                    if (gen == generation && objRules.Count > 0) { var w = System.Diagnostics.Stopwatch.StartNew(); try { ApplyObjectRules(); } catch (Exception e) { LoggerInstance.Warning("Township Textures: objects.txt - " + e.GetBaseException().Message); } Slow("objects.txt", w); yield return null; }
                    // per-object texture overrides (MaterialPropertyBlocks) win over the material, so swap those too
                    Renderer[] rends = null;
                    try { rends = UnityEngine.Object.FindObjectsOfType<Renderer>(); } catch { }
                    if (rends != null)
                    {
                        foreach (var r in rends)
                        {
                            if (gen != generation) break;
                            try { replaced += ScanBlock(r, props); } catch { }
                            if (++work % 200 == 0) yield return null;
                        }
                    }
                    if (replaced > 0) LoggerInstance.Msg("Township Textures: replaced " + replaced + " texture slots");
                }

                float until = Time.realtimeSinceStartup + Mathf.Max(1f, ScanInterval.Value);
                float nextPending = 0f;
                while (Time.realtimeSinceStartup < until && gen == generation)
                {
                    if (modelsPending && Time.realtimeSinceStartup > nextPending)
                    {
                        nextPending = Time.realtimeSinceStartup + 0.25f;
                        var w = System.Diagnostics.Stopwatch.StartNew();
                        try { ApplyModelRules(); } catch (Exception e) { LoggerInstance.Warning("Township Textures: models.txt - " + e.GetBaseException().Message); }
                        Slow("models.txt", w);
                    }
                    yield return null;
                }
            }
        }

        readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
        struct BlockSwap { public Renderer r; public int index; public int prop; public Texture orig; }
        readonly List<BlockSwap> blockSwaps = new List<BlockSwap>();

        int ScanBlock(Renderer r, List<int> props)
        {
            if (r == null || !r.HasPropertyBlock()) return 0;
            var mats = r.sharedMaterials;
            int n = 0;
            for (int i = -1; i < mats.Length; i++)
            {
                Material m = i < 0 ? r.sharedMaterial : mats[i];
                if (m == null) continue;
                if (i < 0) r.GetPropertyBlock(mpb); else r.GetPropertyBlock(mpb, i);
                if (mpb.isEmpty) continue;
                props.Clear();
                m.GetTexturePropertyNameIDs(props);
                bool changed = false;
                foreach (int id in props)
                {
                    Texture t = mpb.GetTexture(id);
                    if (t == null || ourTextures.Contains(t.GetInstanceID()) || string.IsNullOrEmpty(t.name)) continue;
                    var rep = GetReplacement(Norm(t.name), t);
                    if (rep == null) continue;
                    blockSwaps.Add(new BlockSwap { r = r, index = i, prop = id, orig = t });
                    mpb.SetTexture(id, rep);
                    changed = true; n++;
                }
                if (changed) { if (i < 0) r.SetPropertyBlock(mpb); else r.SetPropertyBlock(mpb, i); }
            }
            return n;
        }

        // ---------------- texture arrays (MegaSplat ground) ----------------
        // Pack files named  <array name>__<layer>.png  (e.g. TOW_Overworld_diff_tarray__3.png) replace that layer.
        readonly HashSet<string> arraysDumped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int, Texture2DArray> arrayCache = new Dictionary<int, Texture2DArray>();

        void DumpArray(Texture2DArray arr)
        {
            if (!arraysDumped.Add(arr.name)) return;
            try
            {
                string dir = System.IO.Path.Combine(dumpDir, "arrays");
                Directory.CreateDirectory(dir);
                bool linear = IsLinear(arr);
                for (int i = 0; i < arr.depth; i++)
                {
                    string file = System.IO.Path.Combine(dir, Norm(arr.name) + "__" + i + ".png");
                    if (File.Exists(file)) continue;
                    var tmp = ReadSlice(arr, i, arr.width, arr.height, linear);
                    File.WriteAllBytes(file, ImageConversion.EncodeToPNG(tmp));
                    UnityEngine.Object.Destroy(tmp);
                }
                LoggerInstance.Msg("Township Textures: saved " + arr.depth + " layers of texture array '" + arr.name + "' to _Dump\\arrays");
            }
            catch (Exception e) { LoggerInstance.Warning("Township Textures: couldn't save array " + arr.name + " - " + e.GetBaseException().Message); }
        }

        static Texture2D ReadSlice(Texture src, int slice, int w, int h, bool linear)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            try
            {
                if (slice >= 0) Graphics.Blit(src, rt, slice, 0); else Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var tmp = new Texture2D(w, h, TextureFormat.RGBA32, false, linear);
                tmp.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tmp.Apply();
                return tmp;
            }
            finally { RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); }
        }

        Texture2DArray GetArrayReplacement(Texture2DArray arr)
        {
            Texture2DArray done;
            if (arrayCache.TryGetValue(arr.GetInstanceID(), out done)) return done;
            int hits = 0;
            for (int i = 0; i < arr.depth; i++) if (index.ContainsKey(Norm(arr.name + "__" + i))) hits++;
            if (hits == 0) { arrayCache[arr.GetInstanceID()] = null; return null; }

            bool linear = IsLinear(arr);
            int w = arr.width, h = arr.height;
            var outArr = new Texture2DArray(w, h, arr.depth, TextureFormat.RGBA32, true, linear);
            outArr.name = arr.name + " (pack)";
            outArr.wrapMode = arr.wrapMode; outArr.filterMode = arr.filterMode; outArr.anisoLevel = arr.anisoLevel;
            for (int i = 0; i < arr.depth; i++)
            {
                Texture2D layer = null;
                string key = Norm(arr.name + "__" + i);
                if (index.ContainsKey(key))
                {
                    var rep = GetReplacement(key, arr);
                    if (rep != null) layer = ReadSlice(rep, -1, w, h, linear);
                }
                if (layer == null) layer = ReadSlice(arr, i, w, h, linear);
                outArr.SetPixels(layer.GetPixels(), i);
                UnityEngine.Object.Destroy(layer);
            }
            outArr.Apply(true, true);
            ourTextures.Add(outArr.GetInstanceID());
            arrayCache[arr.GetInstanceID()] = outArr;
            LoggerInstance.Msg("Township Textures: replaced " + hits + " of " + arr.depth + " layers in '" + arr.name + "'");
            return outArr;
        }

        int ScanTerrain()
        {
            int n = 0;
            TerrainLayer[] layers = null;
            try { layers = Resources.FindObjectsOfTypeAll<TerrainLayer>(); } catch { return 0; }
            foreach (var l in layers)
            {
                if (l == null) continue;
                n += TerrainSlot(l, 0, l.diffuseTexture);
                n += TerrainSlot(l, 1, l.normalMapTexture);
                n += TerrainSlot(l, 2, l.maskMapTexture);
            }
            return n;
        }

        int TerrainSlot(TerrainLayer l, int slot, Texture2D t)
        {
            if (t == null || ourTextures.Contains(t.GetInstanceID())) return 0;
            var rep = GetReplacement(Norm(t.name), t);
            if (rep == null) return 0;
            terrainSwaps.Add(new TerrainSwap { layer = l, slot = slot, orig = t });
            SetTerrainSlot(l, slot, rep);
            return 1;
        }

        static void SetTerrainSlot(TerrainLayer l, int slot, Texture2D t)
        {
            if (slot == 0) l.diffuseTexture = t; else if (slot == 1) l.normalMapTexture = t; else l.maskMapTexture = t;
        }

        void RestoreAll()
        {
            foreach (var s in swaps) if (s.mat != null) { try { s.mat.SetTexture(s.prop, s.orig); } catch { } }
            foreach (var s in terrainSwaps) if (s.layer != null) { try { SetTerrainSlot(s.layer, s.slot, s.orig); } catch { } }
            foreach (var b in blockSwaps)
            {
                if (b.r == null) continue;
                try
                {
                    if (b.index < 0) b.r.GetPropertyBlock(mpb); else b.r.GetPropertyBlock(mpb, b.index);
                    mpb.SetTexture(b.prop, b.orig);
                    if (b.index < 0) b.r.SetPropertyBlock(mpb); else b.r.SetPropertyBlock(mpb, b.index);
                }
                catch { }
            }
            blockSwaps.Clear();
            RestoreBars();
            swaps.Clear(); terrainSwaps.Clear(); seenMaterials.Clear();
            foreach (var t in loaded.Values) if (t != null) UnityEngine.Object.Destroy(t);
            foreach (var a in arrayCache.Values) if (a != null) UnityEngine.Object.Destroy(a);
            arrayCache.Clear();
            loaded.Clear(); ourTextures.Clear();
        }

        void Reload()
        {
            generation++;
            RestoreAll();
            MelonPreferences.Load();
            BuildIndex();
            LoggerInstance.Msg("Township Textures: reloaded");
        }

        // ---------------- choosing a pack ----------------
        string toast = ""; float toastUntil;

        List<string> PackNames()
        {
            var names = new List<string>();
            try
            {
                foreach (var d in Directory.GetDirectories(root)) { string n = Path.GetFileName(d); if (!n.StartsWith("_")) names.Add(n); }
                foreach (var z in Directory.GetFiles(root, "*.zip")) { string n = Path.GetFileName(z); if (!n.StartsWith("_")) names.Add(n); }
            }
            catch { }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        // ---- used by Mod Menu ----
        public string[] GetPackChoices()
        {
            var c = new List<string> { "" };   // "" = all packs together
            c.AddRange(PackNames());
            c.Add("(none)");
            return c.ToArray();
        }
        public string CurrentPack { get { return Enabled != null && !Enabled.Value ? "(none)" : (ActivePacks != null ? ActivePacks.Value.Trim() : ""); } }

        public void SelectPack(string next)
        {
            if (!active) return;
            if (next == "(none)")
            {
                Enabled.Value = false; MelonPreferences.Save();
                generation++; RestoreAll();
                Toast("Texture pack: NONE (game's own textures)");
                return;
            }
            Enabled.Value = true;
            ActivePacks.Value = next ?? "";
            MelonPreferences.Save();
            Reload();
            Toast("Texture pack: " + (string.IsNullOrEmpty(next) ? "ALL packs together" : next));
        }

        void NextPack()
        {
            var choices = new List<string>(GetPackChoices());
            int i = choices.FindIndex(c => string.Equals(c, CurrentPack, StringComparison.OrdinalIgnoreCase));
            SelectPack(choices[(i + 1) % choices.Count]);
        }

        void Toast(string s)
        {
            // shown the game's way (floating text in front of you); the monitor line is only a fallback
            if (GriffinShared.GameMessage.Say(s, 3f)) toastUntil = 0;
            else { toast = s; toastUntil = Time.realtimeSinceStartup + 4f; }
            LoggerInstance.Msg("Township Textures: " + s);
        }

        public override void OnGUI()
        {
            if (!active) return;
            DrawMenu();
            DrawToast();
        }

        // ---------------- stat bars (health / hunger / fullness) ----------------
        // The bars have no texture - ATT's shader fills them with colours. A pack recolours them with
        //   health_bar.txt   lines like  fill=#d02020  empty=#300808  gain=#ff8080  loss=#ffffff
        //   or health_bar.png  top half = full colour, bottom half = empty colour
        // (same for hunger_bar and fullness_bar).
        static readonly string[] BarNames = { "health", "hunger", "fullness" };
        static readonly string[][] BarProps = { new[] { "fill", "_FillColor" }, new[] { "empty", "_EmptyColor" }, new[] { "gain", "_PositiveChangeColor" }, new[] { "loss", "_NegativeChangeColor" } };
        readonly Dictionary<string, Dictionary<string, Color>> barSpecs = new Dictionary<string, Dictionary<string, Color>>(StringComparer.OrdinalIgnoreCase);
        struct BarOrig { public Material mat; public string prop; public Color col; }
        readonly List<BarOrig> barOrig = new List<BarOrig>();
        readonly HashSet<int> barTouched = new HashSet<int>();

        void ReadBarFiles(string pack)
        {
            foreach (var bar in BarNames)
            {
                try
                {
                    var txt = Directory.GetFiles(pack, bar + "_bar.txt", SearchOption.AllDirectories);
                    var png = Directory.GetFiles(pack, bar + "_bar.png", SearchOption.AllDirectories);
                    var spec = new Dictionary<string, Color>();
                    if (txt.Length > 0)
                    {
                        foreach (var line in File.ReadAllLines(txt[0]))
                        {
                            var kv = line.Split(new[] { '=', ':' }, 2);
                            if (kv.Length < 2) continue;
                            string k = kv[0].Trim().ToLowerInvariant(), v = kv[1].Trim();
                            if (!v.StartsWith("#")) v = "#" + v;
                            Color c;
                            foreach (var bp in BarProps) if (bp[0] == k && ColorUtility.TryParseHtmlString(v, out c)) spec[bp[1]] = c;
                        }
                    }
                    else if (png.Length > 0)
                    {
                        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (ImageConversion.LoadImage(t, File.ReadAllBytes(png[0]), false))
                        {
                            Color top = Average(t, true), bottom = Average(t, false);
                            spec["_FillColor"] = top;
                            spec["_EmptyColor"] = bottom;
                            spec["_PositiveChangeColor"] = Color.Lerp(top, Color.white, 0.35f);
                            spec["_NegativeChangeColor"] = Color.Lerp(top, Color.white, 0.75f);
                        }
                        UnityEngine.Object.Destroy(t);
                    }
                    if (spec.Count > 0) { barSpecs[bar] = spec; LoggerInstance.Msg("Township Textures: pack '" + Path.GetFileName(pack) + "' recolours the " + bar + " bar"); }
                }
                catch (Exception e) { LoggerInstance.Warning("Township Textures: " + bar + " bar file in " + pack + " - " + e.GetBaseException().Message); }
            }
        }

        static Color Average(Texture2D t, bool topHalf)
        {
            int h = t.height / 2, y0 = topHalf ? t.height - h : 0;
            var px = t.GetPixels(0, y0, t.width, Mathf.Max(1, h));
            Color sum = Color.clear;
            foreach (var c in px) sum += c;
            sum /= Mathf.Max(1, px.Length); sum.a = 1f;
            return sum;
        }

        void ApplyBars()
        {
            if (barSpecs.Count == 0) return;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null) continue;
                string n = r.gameObject.name.ToLowerInvariant();
                if (!n.Contains("statcylinder") && !n.Contains("stat bar") && !n.Contains("statsbar")) continue;
                string bar = null;
                foreach (var b in BarNames) if (n.Contains(b)) { bar = b; break; }
                if (bar == null) { var mn = r.sharedMaterial != null ? r.sharedMaterial.name.ToLowerInvariant() : ""; foreach (var b in BarNames) if (mn.Contains(b)) { bar = b; break; } }
                Dictionary<string, Color> spec;
                if (bar == null || !barSpecs.TryGetValue(bar, out spec)) continue;
                foreach (var m in r.materials)                 // per-player instances, same as the game uses
                {
                    if (m == null) continue;
                    foreach (var kv in spec)
                    {
                        if (!m.HasProperty(kv.Key)) continue;
                        if (barTouched.Add(m.GetInstanceID() * 31 + kv.Key.GetHashCode())) barOrig.Add(new BarOrig { mat = m, prop = kv.Key, col = m.GetColor(kv.Key) });
                        if (m.GetColor(kv.Key) != kv.Value) m.SetColor(kv.Key, kv.Value);
                    }
                }
            }
        }

        void RestoreBars()
        {
            RestoreObjects();
            foreach (var o in barOrig) if (o.mat != null) { try { o.mat.SetColor(o.prop, o.col); } catch { } }
            barOrig.Clear(); barTouched.Clear();
        }

        // ---------------- object rules (objects.txt) ----------------
        // Some things have no texture, only a flat colour (the Gotera core's glowing bulb). A pack can give
        // them one, matched by object name so other objects sharing the material are left alone:
        //   objects.txt   lines like   Gotera Seedling Orb | Wyrm_eyes_m | gotera_core.png
        //   (object name, or part of it | material name | picture in the pack). Glowing materials glow with the picture.
        struct ObjRule { public string obj, mat, file; }
        struct ObjOrig { public Material mat; public string prop; public Texture tex; public Color col; public bool isColor; }
        readonly List<ObjRule> objRules = new List<ObjRule>();
        readonly Dictionary<string, Texture2D> objTex = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        readonly List<ObjOrig> objOrig = new List<ObjOrig>();
        readonly HashSet<int> objTouched = new HashSet<int>();

        void ReadObjectRules(string pack)
        {
            foreach (var txt in Directory.GetFiles(pack, "objects.txt", SearchOption.AllDirectories))
                foreach (var raw in File.ReadAllLines(txt))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    var parts = line.Split('|');
                    if (parts.Length < 3) continue;
                    string file = Path.Combine(Path.GetDirectoryName(txt), parts[2].Trim());
                    if (!File.Exists(file)) { LoggerInstance.Warning("Township Textures: objects.txt picture not found: " + file); continue; }
                    objRules.Add(new ObjRule { obj = parts[0].Trim(), mat = parts[1].Trim(), file = file });
                    LoggerInstance.Msg("Township Textures: pack '" + Path.GetFileName(pack) + "' gives '" + parts[0].Trim() + "' (" + parts[1].Trim() + ") the picture " + parts[2].Trim());
                }
        }

        static string BaseMatName(Material m) { return m == null ? "" : m.name.Replace(" (Instance)", "").Trim(); }

        static bool HasAncestorNamed(Transform t, string part)
        {
            for (var p = t; p != null; p = p.parent)
                if (p.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        Texture2D RuleTexture(string file)
        {
            Texture2D t;
            if (objTex.TryGetValue(file, out t) && t != null) return t;
            t = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            ImageConversion.LoadImage(t, File.ReadAllBytes(file), false);
            t.name = Path.GetFileNameWithoutExtension(file);
            t.wrapMode = TextureWrapMode.Repeat;
            t.anisoLevel = 4;
            ourTextures.Add(t.GetInstanceID());
            objTex[file] = t;
            return t;
        }

        void Remember(Material m, string prop, bool isColor)
        {
            if (!m.HasProperty(prop)) return;
            objOrig.Add(isColor ? new ObjOrig { mat = m, prop = prop, col = m.GetColor(prop), isColor = true }
                                : new ObjOrig { mat = m, prop = prop, tex = m.GetTexture(prop) });
        }

        // Creatures (Animators) and items (Rigidbodies) are far fewer than all renderers in the world.
        // Each candidate is looked at once; ones already checked are skipped next time.
        List<Transform> NewCandidates(HashSet<int> seen)
        {
            var list = new List<Transform>();
            foreach (var a in UnityEngine.Object.FindObjectsOfType<Animator>()) if (a != null && seen.Add(a.GetInstanceID())) list.Add(a.transform);
            foreach (var rb in UnityEngine.Object.FindObjectsOfType<Rigidbody>()) if (rb != null && seen.Add(rb.GetInstanceID())) list.Add(rb.transform);
            return list;
        }
        readonly HashSet<int> objCandSeen = new HashSet<int>();
        readonly HashSet<int> modelCandSeen = new HashSet<int>();
        readonly HashSet<int> meshChecked = new HashSet<int>();
        readonly Dictionary<string, BoneWeight[]> rigCache = new Dictionary<string, BoneWeight[]>();
        bool modelsPending;
        readonly List<Transform> pendingCands = new List<Transform>();
        List<Transform> TakePending()
        {
            var l = new List<Transform>(pendingCands);
            pendingCands.Clear();
            l.AddRange(NewCandidates(modelCandSeen));
            return l;
        }

        void ApplyObjectRules()
        {
            if (objRules.Count == 0) return;
            var rends = new List<Renderer>();
            foreach (var c in NewCandidates(objCandSeen))
            {
                bool match = false;
                foreach (var rule in objRules) if (HasAncestorNamed(c, rule.obj)) { match = true; break; }
                if (match) rends.AddRange(c.GetComponentsInChildren<Renderer>(true));
            }
            foreach (var r in rends)
            {
                if (r == null) continue;
                foreach (var rule in objRules)
                {
                    if (!HasAncestorNamed(r.transform, rule.obj)) continue;
                    bool any = false;
                    foreach (var sm in r.sharedMaterials) if (string.Equals(BaseMatName(sm), rule.mat, StringComparison.OrdinalIgnoreCase)) { any = true; break; }
                    if (!any) continue;
                    bool appliedHere = false;
                    foreach (var m in r.materials)            // this object's own copies, so other objects keep theirs
                    {
                        if (m == null || !string.Equals(BaseMatName(m), rule.mat, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!objTouched.Add(m.GetInstanceID())) continue;
                        var tex = RuleTexture(rule.file);
                        Remember(m, "_MainTex", false); Remember(m, "_Color", true);
                        Remember(m, "_EmissionMap", false); Remember(m, "_EmissionColor", true);
                        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
                        if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
                        if (m.HasProperty("_EmissionColor"))
                        {
                            Color e = m.GetColor("_EmissionColor");
                            float glow = Mathf.Max(e.r, e.g, e.b);
                            if (glow > 0.01f && m.HasProperty("_EmissionMap"))
                            {
                                m.SetTexture("_EmissionMap", tex);
                                m.SetColor("_EmissionColor", new Color(glow, glow, glow, 1));
                                m.EnableKeyword("_EMISSION");
                            }
                        }
                        appliedHere = true;
                    }
                    if (appliedHere) FixMapping(r, rule);
                }
            }
        }


        // ATT's own shaders glow from extra properties (_Emission colour, _AlphaEmission, an emission mask in the
        // picture's alpha). A borrowed material must have every one of them off, or the whole model lights up.
        static void NoGlow(Material mat)
        {
            if (mat == null) return;
            mat.DisableKeyword("_EMISSION");
            try
            {
                var sh = mat.shader;
                int n = sh.GetPropertyCount();
                for (int i = 0; i < n; i++)
                {
                    string name = sh.GetPropertyName(i);
                    string low = name.ToLowerInvariant();
                    if (!low.Contains("emis") && !low.Contains("glow") && !low.Contains("illum")) continue;
                    switch (sh.GetPropertyType(i))
                    {
                        case UnityEngine.Rendering.ShaderPropertyType.Color: mat.SetColor(name, Color.black); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Float:
                        case UnityEngine.Rendering.ShaderPropertyType.Range: mat.SetFloat(name, 0f); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Texture: mat.SetTexture(name, Texture2D.blackTexture); break;
                    }
                }
            }
            catch
            {
                foreach (var c in new[] { "_EmissionColor", "_Emission", "_EmisColor", "_AlphaEmission" }) if (mat.HasProperty(c)) mat.SetColor(c, Color.black);
                if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", null);
            }
        }

        static IEnumerable<string> TexProps(Material mat)
        {
            var l = new List<string>();
            try
            {
                var sh = mat.shader; int n = sh.GetPropertyCount();
                for (int i = 0; i < n; i++) if (sh.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Texture) l.Add(sh.GetPropertyName(i));
            }
            catch { }
            return l;
        }

        // A flat-coloured model often has no texture mapping (every point maps to the same spot), so a picture
        // would show as one colour. Give this object its own copy of the model, wrapped around it like a globe.
        readonly List<KeyValuePair<MeshFilter, Mesh>> meshOrig = new List<KeyValuePair<MeshFilter, Mesh>>();
        void FixMapping(Renderer r, ObjRule rule)
        {
            var mf = r.GetComponent<MeshFilter>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            string where = ObjPath(r.transform);
            if (mesh == null) { LoggerInstance.Msg("Township Textures: '" + rule.obj + "' " + where + " - no mesh filter (" + r.GetType().Name + ")"); return; }
            if (!mesh.isReadable) { LoggerInstance.Msg("Township Textures: '" + rule.obj + "' " + where + " - model can't be read, picture uses its own mapping"); return; }
            var uv = mesh.uv;
            var verts = mesh.vertices;
            float uMin = 1e9f, uMax = -1e9f, vMin = 1e9f, vMax = -1e9f;
            foreach (var t in uv) { uMin = Mathf.Min(uMin, t.x); uMax = Mathf.Max(uMax, t.x); vMin = Mathf.Min(vMin, t.y); vMax = Mathf.Max(vMax, t.y); }
            float area = uv.Length == 0 ? 0 : (uMax - uMin) * (vMax - vMin);
            LoggerInstance.Msg("Township Textures: '" + rule.obj + "' " + where + " - model " + mesh.name + ", " + verts.Length + " points, mapping size " + area.ToString("0.0000"));
            if (area > 0.02f) return;                           // it has a real mapping already
            var copy = UnityEngine.Object.Instantiate(mesh);
            copy.name = mesh.name + " (mapped)";
            Vector3 c = mesh.bounds.center;
            var nuv = new Vector2[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 d = (verts[i] - c);
                if (d.sqrMagnitude < 1e-10f) d = Vector3.up;
                d.Normalize();
                nuv[i] = new Vector2((Mathf.Atan2(d.z, d.x) / (2 * Mathf.PI) + 0.5f) * 2f, (Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) / Mathf.PI + 0.5f) * 1.5f);
            }
            copy.uv = nuv;
            meshOrig.Add(new KeyValuePair<MeshFilter, Mesh>(mf, mesh));
            mf.sharedMesh = copy;
            LoggerInstance.Msg("Township Textures: gave '" + rule.obj + "' its own picture mapping");
        }

        void RestoreObjects()
        {
            foreach (var o in objOrig)
            {
                if (o.mat == null) continue;
                try { if (o.isColor) o.mat.SetColor(o.prop, o.col); else o.mat.SetTexture(o.prop, o.tex); } catch { }
            }
            objOrig.Clear(); objTouched.Clear(); objCandSeen.Clear();
            foreach (var kv in meshOrig) if (kv.Key != null) { try { kv.Key.sharedMesh = kv.Value; } catch { } }
            meshOrig.Clear();
            RestoreModels();
            RestoreMcTools();
        }

        // ---------------- model rules (models.txt) ----------------
        // A pack can swap game models for .obj files (Blender, Blockbench and most 3D tools export them):
        //   models.txt   lines like
        //     mesh: pickaxe_head | diamond_pickaxe.obj | diamond_pickaxe.png | 1.0 | 0,90,0
        //     object: Gotera Seedling Orb | orb.obj | orb.png
        //   mesh:   every model whose name starts with this (End report shows "model ..." names) is swapped
        //   object: the whole object whose name contains this is hidden and the new model drawn in its place
        //   then the .obj file, an optional picture, an optional size (1 = same size as the original, the
        //   default) and an optional turn in degrees "x,y,z". Only the look changes: collisions and grabbing stay.
        class ModelRule { public bool whole, skin, kit; public string target, file, picture, normal; public float size = 1f; public Vector3 turn; }
        readonly List<ModelRule> modelRules = new List<ModelRule>();
        readonly Dictionary<string, ObjModel> objFiles = new Dictionary<string, ObjModel>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Mesh> fittedMeshes = new Dictionary<string, Mesh>();
        readonly List<KeyValuePair<MeshFilter, Mesh>> modelMeshOrig = new List<KeyValuePair<MeshFilter, Mesh>>();
        readonly HashSet<int> modelTouched = new HashSet<int>();
        readonly Dictionary<Transform, GameObject> modelStandIns = new Dictionary<Transform, GameObject>();
        readonly List<Renderer> modelHidden = new List<Renderer>();

        void ReadModelRules(string pack)
        {
            foreach (var txt in Directory.GetFiles(pack, "models.txt", SearchOption.AllDirectories))
                foreach (var raw in File.ReadAllLines(txt))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    var parts = line.Split('|');
                    if (parts.Length < 2) continue;
                    string head = parts[0].Trim();
                    var rule = new ModelRule();
                    if (head.StartsWith("object:", StringComparison.OrdinalIgnoreCase)) { rule.whole = true; head = head.Substring(7); }
                    else if (head.StartsWith("skin:", StringComparison.OrdinalIgnoreCase)) { rule.skin = true; head = head.Substring(5); }
                    else if (head.StartsWith("kit:", StringComparison.OrdinalIgnoreCase))
                    {
                        string kf = Path.Combine(Path.GetDirectoryName(txt), parts[1].Trim());
                        if (!File.Exists(kf)) { LoggerInstance.Warning("Township Textures: models.txt kit not found: " + kf); continue; }
                        var kit = ReadKit(head.Substring(4).Trim(), kf);
                        if (kit == null) continue;
                        kits.Add(kit);
                        modelRules.Add(new ModelRule { kit = true, target = kit.target, file = kf });
                        LoggerInstance.Msg("Township Textures: pack '" + Path.GetFileName(pack) + "' dresses every '" + kit.target + "' in " + Path.GetFileName(kf) + " (" + kit.parts.Count + " parts)");
                        continue;
                    }
                    else if (head.StartsWith("mesh:", StringComparison.OrdinalIgnoreCase)) head = head.Substring(5);
                    else if (head.StartsWith("model:", StringComparison.OrdinalIgnoreCase)) head = head.Substring(6);
                    rule.target = head.Trim();
                    string folder = Path.GetDirectoryName(txt);
                    rule.file = Path.Combine(folder, parts[1].Trim());
                    if (!File.Exists(rule.file)) { LoggerInstance.Warning("Township Textures: models.txt model not found: " + rule.file); continue; }
                    if (parts.Length > 2 && parts[2].Trim().Length > 0)
                    {
                        rule.picture = Path.Combine(folder, parts[2].Trim());
                        if (!File.Exists(rule.picture)) { LoggerInstance.Warning("Township Textures: models.txt picture not found: " + rule.picture); rule.picture = null; }
                    }
                    float sz;
                    if (parts.Length > 3 && float.TryParse(parts[3].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sz) && sz > 0) rule.size = sz;
                    if (parts.Length > 4)
                    {
                        var a = parts[4].Split(',');
                        float x = 0, y = 0, z = 0;
                        if (a.Length == 3 && float.TryParse(a[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)
                            && float.TryParse(a[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y)
                            && float.TryParse(a[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out z)) rule.turn = new Vector3(x, y, z);
                    }
                    if (parts.Length > 5 && parts[5].Trim().Length > 0)
                    {
                        // optional normal map for the picture (bumps that match your model, not the game's)
                        rule.normal = Path.Combine(folder, parts[5].Trim());
                        if (!File.Exists(rule.normal)) { LoggerInstance.Warning("Township Textures: models.txt normal map not found: " + rule.normal); rule.normal = null; }
                    }
                    if (rule.target.Length == 0) continue;
                    modelRules.Add(rule);
                    LoggerInstance.Msg("Township Textures: pack '" + Path.GetFileName(pack) + "' swaps " + (rule.whole ? "object '" : rule.skin ? "animated model '" : "model '") + rule.target + "' for " + Path.GetFileName(rule.file));
                }
        }

        ObjModel LoadObj(string file)
        {
            ObjModel m;
            if (objFiles.TryGetValue(file, out m)) return m;
            m = ObjModel.Parse(File.ReadAllLines(file));
            objFiles[file] = m;
            LoggerInstance.Msg("Township Textures: read " + Path.GetFileName(file) + " - " + m.positions.Count + " points, " + (m.indices.Count / 3) + " triangles");
            return m;
        }

        // Many of the game's models (ores, tools, most items) use an "atlased" shader: the fourth set of texture
        // coordinates says which rectangle of a shared picture to use. A pack model has none, which scrambles its
        // picture, so every point gets the rectangle "the whole picture".
        static void WholePicture(Mesh mesh)
        {
            var whole = new List<Vector4>(mesh.vertexCount);
            for (int i = 0; i < mesh.vertexCount; i++) whole.Add(new Vector4(0f, 0f, 1f, 1f));
            mesh.SetUVs(3, whole);
        }

        // The new model, turned, then sized and centred to sit where the old one was.
        Mesh Fitted(ModelRule rule, Bounds target, string key)
        {
            Mesh mesh;
            if (fittedMeshes.TryGetValue(key, out mesh) && mesh != null) return mesh;
            var obj = LoadObj(rule.file);
            if (obj.positions.Count == 0) return null;
            var q = Quaternion.Euler(rule.turn);
            var pts = new Vector3[obj.positions.Count];
            Bounds b = new Bounds(q * obj.positions[0], Vector3.zero);
            for (int i = 0; i < pts.Length; i++) { pts[i] = q * obj.positions[i]; b.Encapsulate(pts[i]); }
            float big = Mathf.Max(b.size.x, b.size.y, b.size.z);
            float want = Mathf.Max(target.size.x, target.size.y, target.size.z);
            float k = big > 1e-6f ? want / big * rule.size : 1f;
            for (int i = 0; i < pts.Length; i++) pts[i] = (pts[i] - b.center) * k + target.center;
            mesh = new Mesh { name = Path.GetFileNameWithoutExtension(rule.file) + " (pack model)" };
            if (pts.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = pts;
            if (obj.uvs.Count == pts.Length) mesh.uv = obj.uvs.ToArray();
            WholePicture(mesh);
            mesh.triangles = obj.indices.ToArray();
            if (obj.normals.Count == pts.Length) { var n = new Vector3[pts.Length]; for (int i = 0; i < n.Length; i++) n[i] = q * obj.normals[i]; mesh.normals = n; }
            else mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            try { mesh.RecalculateTangents(); } catch { }
            fittedMeshes[key] = mesh;
            return mesh;
        }

        // The game swaps materials on items (picking up, holding, highlighting), which would bring back
        // its own atlas picture on our model. So the picture also rides on the renderer's property block,
        // which outlives material swaps, and it is checked a few times a second.
        readonly List<KeyValuePair<Renderer, ModelRule>> painted = new List<KeyValuePair<Renderer, ModelRule>>();
        readonly MaterialPropertyBlock paintBlock = new MaterialPropertyBlock();
        float nextRepaint;
        int repaints;

        void KeepPictures()
        {
            for (int i = painted.Count - 1; i >= 0; i--)
            {
                var r = painted[i].Key;
                if (r == null) { painted.RemoveAt(i); continue; }
                if (!r.gameObject.activeInHierarchy) continue;
                if (BlockPicture(r, painted[i].Value) && ++repaints <= 5) LoggerInstance.Msg("Township Textures: put the pack picture back on " + r.name + " (the game had changed it)");
            }
        }

        bool BlockPicture(Renderer r, ModelRule rule)
        {
            var tex = RuleTexture(rule.picture);
            Texture2D nrm = rule.normal != null ? RuleNormal(rule.normal) : null;
            r.GetPropertyBlock(paintBlock);
            if (paintBlock.GetTexture("_MainTex") == tex && (nrm == null || paintBlock.GetTexture("_BumpMap") == nrm)) return false;
            paintBlock.SetTexture("_MainTex", tex);
            paintBlock.SetColor("_Color", Color.white);
            if (nrm != null) paintBlock.SetTexture("_BumpMap", nrm);
            r.SetPropertyBlock(paintBlock);
            return true;
        }

        void PaintWithPicture(Renderer r, ModelRule rule)
        {
            if (rule.picture == null) return;
            var tex = RuleTexture(rule.picture);
            try { BlockPicture(r, rule); painted.Add(new KeyValuePair<Renderer, ModelRule>(r, rule)); } catch { }
            foreach (var m in r.materials)
            {
                if (m == null || !objTouched.Add(m.GetInstanceID())) continue;
                Remember(m, "_MainTex", false); Remember(m, "_Color", true);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
                if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
                if (rule.normal != null && m.HasProperty("_BumpMap"))
                {
                    Remember(m, "_BumpMap", false);
                    m.SetTexture("_BumpMap", RuleNormal(rule.normal));
                }
            }
        }

        // A model's own normal map: an ordinary (blue-ish) normal map image, kept linear.
        Texture2D RuleNormal(string file)
        {
            Texture2D t;
            if (objTex.TryGetValue(file + "|N", out t) && t != null) return t;
            t = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
            ImageConversion.LoadImage(t, File.ReadAllBytes(file), false);
            // The game's shaders read normal maps in Unity's packed layout (X in alpha, Y in green).
            // An ordinary blue-ish normal map is repacked so it reads the same; an already packed one is kept.
            var px = t.GetPixels32();
            long red = 0;
            for (int i = 0; i < px.Length; i += 7) red += px[i].r;
            if (red / Math.Max(1, (px.Length + 6) / 7) < 245)
            {
                for (int i = 0; i < px.Length; i++) { var c = px[i]; px[i] = new Color32(255, c.g, c.g, c.r); }
                t.SetPixels32(px);
                t.Apply(true);
            }
            t.name = Path.GetFileNameWithoutExtension(file);
            t.wrapMode = TextureWrapMode.Repeat;
            t.anisoLevel = 4;
            ourTextures.Add(t.GetInstanceID());
            objTex[file + "|N"] = t;
            return t;
        }

        // skin: an animated model (a creature) swapped for a new one made on the same skeleton. The .obj carries
        // the bone weights ('bw' lines) and keeps the game's own sub-mesh order, so the game's materials and
        // animations work unchanged.
        readonly HashSet<int> skinChecked = new HashSet<int>();
        readonly List<KeyValuePair<SkinnedMeshRenderer, Mesh>> skinOrig = new List<KeyValuePair<SkinnedMeshRenderer, Mesh>>();
        readonly Dictionary<string, Mesh> skinMeshes = new Dictionary<string, Mesh>();
        readonly HashSet<int> skinMade = new HashSet<int>();

        void ApplySkinRules()
        {
            bool any = false;
            foreach (var rule in modelRules) if (rule.skin) { any = true; break; }
            if (!any) return;
            foreach (var smr in UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>())
            {
                if (smr == null || smr.sharedMesh == null || !skinChecked.Add(smr.GetInstanceID())) continue;
                var orig = smr.sharedMesh;
                if (skinMade.Contains(orig.GetInstanceID())) continue;     // already a pack model (copied by another mod)
                string meshName = orig.name.Replace(" Instance", "").Trim();
                foreach (var rule in modelRules)
                {
                    if (!rule.skin || !meshName.Equals(rule.target, StringComparison.OrdinalIgnoreCase)) continue;
                    var mesh = SkinMesh(rule, orig);
                    if (mesh == null) break;
                    skinOrig.Add(new KeyValuePair<SkinnedMeshRenderer, Mesh>(smr, orig));
                    smr.sharedMesh = mesh;
                    smr.localBounds = mesh.bounds;
                    if (rule.picture != null) PaintWithPicture(smr, rule);
                    break;
                }
            }
        }

        Mesh SkinMesh(ModelRule rule, Mesh orig)
        {
            string key = rule.file + "|" + orig.GetInstanceID();
            Mesh mesh;
            if (skinMeshes.TryGetValue(key, out mesh) && mesh != null) return mesh;
            var obj = LoadObj(rule.file);
            if (obj.positions.Count == 0) return null;
            if (obj.weights.Count != obj.positions.Count) { LoggerInstance.Warning("Township Textures: " + Path.GetFileName(rule.file) + " has no bone weights ('bw' lines), so it can't be an animated model"); skinMeshes[key] = null; return null; }
            Matrix4x4[] poses = null;
            try { poses = orig.bindposes; } catch { }
            if (poses == null || poses.Length == 0) poses = obj.bindposes.ToArray();
            int bones = poses.Length;
            if (bones == 0) { LoggerInstance.Warning("Township Textures: no skeleton found for " + orig.name); skinMeshes[key] = null; return null; }
            foreach (var w in obj.weights)
                if (w.boneIndex0 >= bones || w.boneIndex1 >= bones || w.boneIndex2 >= bones || w.boneIndex3 >= bones)
                { LoggerInstance.Warning("Township Textures: " + Path.GetFileName(rule.file) + " uses bones that " + orig.name + " doesn't have"); skinMeshes[key] = null; return null; }
            mesh = new Mesh { name = orig.name };      // same name, so mods that look for this creature's model still find it
            if (obj.positions.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = obj.positions.ToArray();
            if (obj.uvs.Count == obj.positions.Count) mesh.uv = obj.uvs.ToArray();
            WholePicture(mesh);
            var subs = obj.subStarts.Count > 0 ? obj.subStarts : new List<int> { 0 };
            mesh.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++)
            {
                int end = i + 1 < subs.Count ? subs[i + 1] : obj.indices.Count;
                mesh.SetTriangles(obj.indices.GetRange(subs[i], end - subs[i]), i);
            }
            if (obj.normals.Count == obj.positions.Count) mesh.normals = obj.normals.ToArray(); else mesh.RecalculateNormals();
            mesh.boneWeights = obj.weights.ToArray();
            mesh.bindposes = poses;
            mesh.RecalculateBounds();
            try { mesh.RecalculateTangents(); } catch { }
            if (subs.Count != orig.subMeshCount) LoggerInstance.Warning("Township Textures: " + Path.GetFileName(rule.file) + " has " + subs.Count + " parts but " + orig.name + " has " + orig.subMeshCount);
            LoggerInstance.Msg("Township Textures: " + orig.name + " remade from " + Path.GetFileName(rule.file) + " (" + obj.positions.Count + " points, " + bones + " bones)");
            skinMeshes[key] = mesh;
            skinMade.Add(mesh.GetInstanceID());
            return mesh;
        }

        void ApplyModelRules()
        {
            if (modelRules.Count == 0) return;
            // keep hidden originals hidden (the game can switch them back on)
            foreach (var h in modelHidden) if (h != null && h.enabled) h.enabled = false;
            if (kits.Count > 0) { try { ApplyKits(); } catch (Exception e) { LoggerInstance.Warning("Township Textures: kits - " + e.GetBaseException().Message); } }
            ApplySkinRules();
            bool meshRules = false;
            foreach (var rule in modelRules) if (!rule.whole && !rule.skin && !rule.kit) { meshRules = true; break; }
            if (meshRules) foreach (var mf in UnityEngine.Object.FindObjectsOfType<MeshFilter>())
            {
                if (mf == null || mf.sharedMesh == null || modelTouched.Contains(mf.GetInstanceID())) continue;
                if (!meshChecked.Add(mf.GetInstanceID())) continue;          // looked at already
                string meshName = mf.sharedMesh.name.Replace(" Instance", "").Trim();
                foreach (var rule in modelRules)
                {
                    if (rule.whole || rule.skin || rule.kit || !meshName.StartsWith(rule.target, StringComparison.OrdinalIgnoreCase)) continue;
                    var mesh = Fitted(rule, mf.sharedMesh.bounds, rule.file + "|" + rule.target + "|" + mf.sharedMesh.GetInstanceID());
                    if (mesh == null) break;
                    modelTouched.Add(mf.GetInstanceID());
                    modelMeshOrig.Add(new KeyValuePair<MeshFilter, Mesh>(mf, mf.sharedMesh));
                    mf.sharedMesh = mesh;
                    var r = mf.GetComponent<Renderer>();
                    if (r != null) PaintWithPicture(r, rule);
                    break;
                }
            }
            bool wholeRules = false;
            foreach (var rule in modelRules) if (rule.whole) { wholeRules = true; break; }
            if (!wholeRules) return;
            modelsPending = false;
            int budget = 1;                                   // build one model per call, so nothing freezes
            foreach (var c in pendingCands.Count > 0 ? TakePending() : NewCandidates(modelCandSeen))
            {
                if (c == null) continue;
                if (budget <= 0) { pendingCands.Add(c); modelsPending = true; continue; }
                foreach (var rule in modelRules)
                {
                    if (!rule.whole) continue;
                    Transform owner = null;
                    for (var p = c; p != null; p = p.parent)
                        if (p.name.IndexOf(rule.target, StringComparison.OrdinalIgnoreCase) >= 0) owner = p;   // the outermost match
                    if (owner == null || modelStandIns.ContainsKey(owner)) continue;
                    budget--;
                    // measure the whole object, hide it, and draw the new model in its place
                    var all = new List<Renderer>();
                    foreach (var rr in owner.GetComponentsInChildren<Renderer>()) if (rr != null && rr.enabled && !(rr is ParticleSystemRenderer)) all.Add(rr);
                    if (all.Count == 0) continue;
                    Bounds wb = all[0].bounds;
                    foreach (var rr in all) wb.Encapsulate(rr.bounds);
                    var go = new GameObject("Pack Model - " + Path.GetFileNameWithoutExtension(rule.file));
                    go.transform.SetParent(owner, false);
                    go.transform.position = wb.center;
                    go.transform.rotation = owner.rotation;
                    Vector3 ls = owner.lossyScale;
                    go.layer = all[0].gameObject.layer;
                    Bounds local = new Bounds(Vector3.zero, Quaternion.Inverse(owner.rotation) * wb.size);
                    local.size = new Vector3(Mathf.Abs(local.size.x), Mathf.Abs(local.size.y), Mathf.Abs(local.size.z));
                    float want = Mathf.Max(local.size.x, local.size.y, local.size.z);
                    go.transform.localScale = new Vector3(want / Mathf.Max(Mathf.Abs(ls.x), 1e-4f), want / Mathf.Max(Mathf.Abs(ls.y), 1e-4f), want / Mathf.Max(Mathf.Abs(ls.z), 1e-4f));
                    var mesh = Fitted(rule, new Bounds(Vector3.zero, Vector3.one), rule.file + "|unit");   // built once, sized by the transform
                    if (mesh == null) { UnityEngine.Object.Destroy(go); continue; }
                    // copy the material of the object's biggest part (its body), not whatever came first (often glowing eyes)
                    Renderer biggest = all[0]; float bigVol = -1;
                    foreach (var rr in all)
                    {
                        var sz = rr.bounds.size; float vol = sz.x * sz.y * sz.z;
                        if (vol > bigVol && rr.sharedMaterial != null) { bigVol = vol; biggest = rr; }
                    }
                    var baseMat = biggest.sharedMaterial;
                    var mat = baseMat != null ? new Material(baseMat) : new Material(Shader.Find("Standard"));
                    NoGlow(mat);
                    LoggerInstance.Msg("Township Textures: new model uses " + BaseMatName(baseMat) + " (" + (baseMat != null ? baseMat.shader.name : "Standard") + ") from " + biggest.name);
                    if (rule.picture != null)
                    {
                        var tex = RuleTexture(rule.picture);
                        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                        // ATT shaders don't all call it _MainTex: put the picture wherever the body's own picture was
                        var old = baseMat != null && baseMat.HasProperty("_MainTex") ? baseMat.GetTexture("_MainTex") : null;
                        foreach (var tp in TexProps(mat))
                        {
                            var cur = mat.GetTexture(tp);
                            if (cur != null && old != null && cur == old) mat.SetTexture(tp, tex);
                            else if (cur != null && (tp == "_Sampler" || tp == "_Albedo" || tp == "_BaseMap" || tp == "_MainTexture")) mat.SetTexture(tp, tex);
                        }
                        if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
                    }
                    if (!SkinToSkeleton(owner, go, mesh, mat, rule))
                    {
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;      // no skeleton: a still model that follows the object
                        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                    }
                    foreach (var rr in all) { rr.enabled = false; modelHidden.Add(rr); }
                    modelStandIns[owner] = go;
                    LoggerInstance.Msg("Township Textures: drew " + Path.GetFileName(rule.file) + " in place of " + owner.name);
                }
            }
        }


        // ---------------- kits (models.txt "kit:") ----------------
        // A kit dresses a whole game object in another model made of many parts, each riding on one of the
        // object's own parts, so moving pieces (doors, levers, bellows) keep moving:
        //   models.txt   kit: Smelter | classic_smelter/smelter.kit
        //   the .kit file, one line each:
        //     part: <path of the object's part, "." for the object itself> | model.obj | picture.png | x,y,z | qx,qy,qz,qw | sx,sy,sz
        //     keep: <path>   that part's own meshes stay (e.g. the game's numbers or pictures)
        //     move: <path> | x,y,z | qx,qy,qz,qw | sx,sy,sz   put one of the object's parts somewhere else
        // Everything else the object draws itself is hidden (not dock bubbles, counters or things docked in it).
        // Only the look changes: collisions, docks and grabbing stay the game's.
        public class KitPart { public string path, file, picture; public Vector3 pos, scale; public Quaternion rot; }
        class Kit { public string target, folder; public readonly List<KitPart> parts = new List<KitPart>(); public readonly List<KitPart> moves = new List<KitPart>(); public readonly List<string> keeps = new List<string>(); }
        readonly List<Kit> kits = new List<Kit>();

        public class KitDressing : MonoBehaviour
        {
            public readonly List<Renderer> hidden = new List<Renderer>();
            public readonly List<GameObject> parts = new List<GameObject>();
            public readonly List<KeyValuePair<Transform, KitPart>> moves = new List<KeyValuePair<Transform, KitPart>>();
            public readonly List<KeyValuePair<Transform, Matrix4x4>> movedFrom = new List<KeyValuePair<Transform, Matrix4x4>>();
            void LateUpdate()
            {
                for (int i = hidden.Count - 1; i >= 0; i--) { var r = hidden[i]; if (r == null) hidden.RemoveAt(i); else if (r.enabled) r.enabled = false; }
                foreach (var m in moves) if (m.Key != null) { m.Key.localPosition = m.Value.pos; m.Key.localRotation = m.Value.rot; m.Key.localScale = m.Value.scale; }
            }
            public void Undress()
            {
                foreach (var r in hidden) if (r != null) { try { r.enabled = true; } catch { } }
                hidden.Clear();
                foreach (var g in parts) if (g != null) UnityEngine.Object.Destroy(g);
                parts.Clear();
                foreach (var kv in movedFrom) if (kv.Key != null) { kv.Key.localPosition = kv.Value.GetColumn(0); kv.Key.localRotation = Quaternion.Euler(kv.Value.GetColumn(1)); kv.Key.localScale = kv.Value.GetColumn(2); }
                movedFrom.Clear(); moves.Clear();
                UnityEngine.Object.Destroy(this);
            }
        }

        readonly Dictionary<Transform, KitDressing> dressed = new Dictionary<Transform, KitDressing>();
        readonly Dictionary<string, Mesh> kitMeshes = new Dictionary<string, Mesh>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Material> kitMats = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

        static Vector3 V3(string s, Vector3 d)
        {
            var a = s.Split(','); var ci = System.Globalization.CultureInfo.InvariantCulture; var fs = System.Globalization.NumberStyles.Float;
            float x, y, z;
            return a.Length == 3 && float.TryParse(a[0], fs, ci, out x) && float.TryParse(a[1], fs, ci, out y) && float.TryParse(a[2], fs, ci, out z) ? new Vector3(x, y, z) : d;
        }

        static Quaternion Q4(string s)
        {
            var a = s.Split(','); var ci = System.Globalization.CultureInfo.InvariantCulture; var fs = System.Globalization.NumberStyles.Float;
            float x, y, z, w;
            if (a.Length == 4 && float.TryParse(a[0], fs, ci, out x) && float.TryParse(a[1], fs, ci, out y) && float.TryParse(a[2], fs, ci, out z) && float.TryParse(a[3], fs, ci, out w))
                return new Quaternion(x, y, z, w).normalized;
            if (a.Length == 3) return Quaternion.Euler(V3(s, Vector3.zero));
            return Quaternion.identity;
        }

        Kit ReadKit(string target, string file)
        {
            var kit = new Kit { target = target, folder = Path.GetDirectoryName(file) };
            foreach (var raw in File.ReadAllLines(file))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int colon = line.IndexOf(':');
                if (colon < 0) continue;
                string kind = line.Substring(0, colon).Trim().ToLowerInvariant();
                var f = line.Substring(colon + 1).Split('|');
                for (int i = 0; i < f.Length; i++) f[i] = f[i].Trim();
                if (kind == "keep") { kit.keeps.Add(f[0]); continue; }
                if (kind == "move" && f.Length >= 4) { kit.moves.Add(new KitPart { path = f[0], pos = V3(f[1], Vector3.zero), rot = Q4(f[2]), scale = V3(f[3], Vector3.one) }); continue; }
                if (kind != "part" || f.Length < 3) continue;
                var p = new KitPart { path = f[0], file = Path.Combine(kit.folder, f[1]), picture = f[2].Length > 0 ? Path.Combine(kit.folder, f[2]) : null,
                    pos = f.Length > 3 ? V3(f[3], Vector3.zero) : Vector3.zero, rot = f.Length > 4 ? Q4(f[4]) : Quaternion.identity, scale = f.Length > 5 ? V3(f[5], Vector3.one) : Vector3.one };
                if (!File.Exists(p.file)) { LoggerInstance.Warning("Township Textures: kit model not found: " + p.file); continue; }
                if (p.picture != null && !File.Exists(p.picture)) { LoggerInstance.Warning("Township Textures: kit picture not found: " + p.picture); p.picture = null; }
                kit.parts.Add(p);
            }
            return kit.parts.Count > 0 || kit.moves.Count > 0 ? kit : null;
        }

        Mesh KitMesh(string file)
        {
            Mesh mesh;
            if (kitMeshes.TryGetValue(file, out mesh) && mesh != null) return mesh;
            var obj = LoadObj(file);
            mesh = new Mesh { name = Path.GetFileNameWithoutExtension(file) + " (pack model)" };
            if (obj.positions.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = obj.positions.ToArray();
            if (obj.uvs.Count == obj.positions.Count) mesh.uv = obj.uvs.ToArray();
            WholePicture(mesh);
            mesh.triangles = obj.indices.ToArray();
            if (obj.normals.Count == obj.positions.Count) mesh.normals = obj.normals.ToArray(); else mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            try { mesh.RecalculateTangents(); } catch { }
            kitMeshes[file] = mesh;
            return mesh;
        }

        Material KitMaterial(string picture)
        {
            string key = picture ?? "";
            Material m;
            if (kitMats.TryGetValue(key, out m) && m != null) return m;
            Shader sh = Shader.Find("Township Tale/Cheap/SimpleStandard") ?? Shader.Find("Standard");
            m = new Material(sh) { name = "Pack kit " + Path.GetFileNameWithoutExtension(key) };
            if (picture != null)
            {
                var tex = RuleTexture(picture);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
                foreach (var tp in TexProps(m)) if (tp == "_Sampler" || tp == "_Albedo" || tp == "_BaseMap" || tp == "_MainTexture") m.SetTexture(tp, tex);
            }
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.3f);
            kitMats[key] = m;
            return m;
        }

        static string Bare(string n) { int c = n.IndexOf("(Clone)", StringComparison.Ordinal); return (c >= 0 ? n.Substring(0, c) : n).Trim(); }

        void ApplyKits()
        {
            var gone = new List<Transform>();
            foreach (var kv in dressed) if (kv.Key == null || kv.Value == null) gone.Add(kv.Key);
            foreach (var g in gone) dressed.Remove(g);
            foreach (var np in UnityEngine.Object.FindObjectsOfType<Alta.Networking.NetworkPrefab>())
            {
                if (np == null) continue;
                string name = Bare(np.name);
                Kit kit = null;
                foreach (var k in kits) if (string.Equals(k.target, name, StringComparison.OrdinalIgnoreCase)) { kit = k; break; }
                if (kit == null) continue;
                KitDressing d;
                if (!dressed.TryGetValue(np.transform, out d) || d == null) { d = Dress(np, kit); dressed[np.transform] = d; }
                HideUnder(np, kit, d);
            }
        }

        KitDressing Dress(Alta.Networking.NetworkPrefab np, Kit kit)
        {
            Transform owner = np.transform;
            var d = np.gameObject.AddComponent<KitDressing>();
            int missing = 0;
            foreach (var p in kit.parts)
            {
                Transform anchor = p.path == "." || p.path.Length == 0 ? owner : owner.Find(p.path);
                if (anchor == null) { anchor = owner; missing++; }
                var go = new GameObject("Pack Part - " + Path.GetFileNameWithoutExtension(p.file));
                go.transform.SetParent(anchor, false);
                go.transform.localPosition = p.pos; go.transform.localRotation = p.rot; go.transform.localScale = p.scale;
                go.AddComponent<MeshFilter>().sharedMesh = KitMesh(p.file);
                go.AddComponent<MeshRenderer>().sharedMaterial = KitMaterial(p.picture);
                d.parts.Add(go);
            }
            foreach (var m in kit.moves)
            {
                Transform t = owner.Find(m.path);
                if (t == null) { missing++; continue; }
                var was = new Matrix4x4(); was.SetColumn(0, t.localPosition); was.SetColumn(1, t.localEulerAngles); was.SetColumn(2, t.localScale);
                d.movedFrom.Add(new KeyValuePair<Transform, Matrix4x4>(t, was));
                d.moves.Add(new KeyValuePair<Transform, KitPart>(t, m));
            }
            LoggerInstance.Msg("Township Textures: dressed " + np.name + " at " + owner.position.ToString("F0") + " in " + kit.parts.Count + " kit parts" + (missing > 0 ? " (" + missing + " parts of it not found)" : ""));
            return d;
        }

        void HideUnder(Alta.Networking.NetworkPrefab np, Kit kit, KitDressing d)
        {
            Transform owner = np.transform;
            var keep = new List<Transform>();
            foreach (var k in kit.keeps) { var t = owner.Find(k); if (t != null) keep.Add(t); }
            foreach (var r in owner.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled || d.hidden.Contains(r)) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (r.name.StartsWith("Pack Part - ")) continue;
                if (r.GetComponentInParent<Alta.Networking.NetworkPrefab>() != np) continue;           // something docked in it
                if (r.GetComponentInParent<Alta.Inventory.DockVisual>() != null || r.name == "Bubble") continue;
                if (r.GetComponentInParent<TextRenderer>() != null) continue;                         // the game's numbers
                bool kept = false;
                foreach (var k in keep) if (r.transform == k || r.transform.IsChildOf(k)) { kept = true; break; }
                if (kept) continue;
                r.enabled = false;
                d.hidden.Add(r);
            }
        }

        void RestoreKits()
        {
            foreach (var d in dressed.Values) if (d != null) { try { d.Undress(); } catch { } }
            dressed.Clear();
            foreach (var m in kitMeshes.Values) if (m != null) UnityEngine.Object.Destroy(m);
            kitMeshes.Clear();
            foreach (var m in kitMats.Values) if (m != null) UnityEngine.Object.Destroy(m);
            kitMats.Clear();
        }

        // ---------------- Minecraft tools: pickaxes become the pack's 3D pixel pickaxe ----------------
        // From any active Minecraft pack, textures/item/*_pickaxe.png is turned into a chunky 1-pixel-thick model
        // (like Minecraft's held items) and drawn in place of ATT pickaxes, lined up along the handle.
        readonly Dictionary<string, KeyValuePair<string, string>> mcItems = new Dictionary<string, KeyValuePair<string, string>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Mesh> mcItemMesh = new Dictionary<string, Mesh>();
        readonly Dictionary<string, Texture2D> mcItemTex = new Dictionary<string, Texture2D>();
        class ToolSwap { public Transform owner, head; public GameObject standIn; public List<Renderer> hidden = new List<Renderer>(); public string item; }
        readonly Dictionary<Transform, ToolSwap> toolSwaps = new Dictionary<Transform, ToolSwap>();

        void AddItem(string pack, string norm, string where)
        {
            string l = norm.ToLowerInvariant();
            if (!l.EndsWith(".png")) return;
            if (l.IndexOf("assets/minecraft/textures/item/", StringComparison.Ordinal) < 0 && l.IndexOf("assets/minecraft/textures/items/", StringComparison.Ordinal) < 0) return;
            string name = Path.GetFileNameWithoutExtension(norm).ToLowerInvariant();
            if (name.StartsWith("gold_")) name = "golden_" + name.Substring(5);            // old packs
            if (name.StartsWith("wood_")) name = "wooden_" + name.Substring(5);
            if (name.EndsWith("_pickaxe")) mcItems[name] = new KeyValuePair<string, string>(pack, where);
        }

        byte[] ReadPackFile(string pack, string where)
        {
            if (File.Exists(pack) && pack.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using (var fs = File.OpenRead(pack))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                using (var st = zip.GetEntry(where).Open())
                using (var ms = new MemoryStream()) { st.CopyTo(ms); return ms.ToArray(); }
            }
            return File.ReadAllBytes(where);
        }

        // Which Minecraft pickaxe fits this ATT one (by the metal in its names), falling back to whatever the pack has.
        string PickTier(Transform head, Transform owner)
        {
            var names = new StringBuilder(head.name + " " + owner.name);
            foreach (var r in head.GetComponentsInChildren<Renderer>()) foreach (var m in r.sharedMaterials) if (m != null) names.Append(' ').Append(m.name);
            string n = names.ToString().ToLowerInvariant();
            string want =
                n.Contains("crystal") || n.Contains("mythril") ? "diamond_pickaxe" :
                n.Contains("darksteel") || n.Contains("evinon") ? "netherite_pickaxe" :
                n.Contains("gold") ? "golden_pickaxe" :
                n.Contains("copper") || n.Contains("bronze") ? "copper_pickaxe" :
                n.Contains("rusty") || n.Contains("stone") || n.Contains("flint") ? "stone_pickaxe" :
                "iron_pickaxe";
            if (mcItems.ContainsKey(want)) return want;
            foreach (var alt in new[] { "iron_pickaxe", "copper_pickaxe", "stone_pickaxe", "diamond_pickaxe", "golden_pickaxe", "wooden_pickaxe", "netherite_pickaxe" })
                if (mcItems.ContainsKey(alt)) return alt;
            foreach (var k in mcItems.Keys) return k;
            return null;
        }

        Texture2D McItemTexture(string item)
        {
            Texture2D t;
            if (mcItemTex.TryGetValue(item, out t) && t != null) return t;
            var src = mcItems[item];
            t = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            ImageConversion.LoadImage(t, ReadPackFile(src.Key, src.Value), false);   // stays readable: the model is built from its pixels
            t.filterMode = FilterMode.Point;
            t.wrapMode = TextureWrapMode.Clamp;
            t.name = item + " (Minecraft)";
            ourTextures.Add(t.GetInstanceID());
            mcItemTex[item] = t;
            return t;
        }

        // A 1-pixel-thick block model of the picture: front, back and the edges of every solid pixel.
        // Units: one pixel = 1, centred, x right, y up, z thickness.
        Mesh McItemMesh(string item)
        {
            Mesh mesh;
            if (mcItemMesh.TryGetValue(item, out mesh) && mesh != null) return mesh;
            var tex = McItemTexture(item);
            int w = tex.width, h = Mathf.Min(tex.height, tex.width);      // animated strips: first frame
            var px = tex.GetPixels32();
            int yOff = tex.height - h;
            System.Func<int, int, bool> solid = (x, y) => x >= 0 && y >= 0 && x < w && y < h && px[(y + yOff) * tex.width + x].a > 127;
            var verts = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            float cx = w / 2f, cy = h / 2f;
            System.Action<Vector3, Vector3, Vector3, Vector3, Vector2> quad = (a, b, c, d, uv) =>
            {
                int i0 = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                uvs.Add(uv); uvs.Add(uv); uvs.Add(uv); uvs.Add(uv);
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2); tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 3);
            };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!solid(x, y)) continue;
                    float x0 = x - cx, x1 = x + 1 - cx, y0 = y - cy, y1 = y + 1 - cy, zf = 0.5f, zb = -0.5f;
                    var uv = new Vector2((x + 0.5f) / tex.width, (y + yOff + 0.5f) / tex.height);
                    quad(new Vector3(x0, y0, zb), new Vector3(x0, y1, zb), new Vector3(x1, y1, zb), new Vector3(x1, y0, zb), uv);   // faces -z
                    quad(new Vector3(x1, y0, zf), new Vector3(x1, y1, zf), new Vector3(x0, y1, zf), new Vector3(x0, y0, zf), uv);   // faces +z
                    if (!solid(x - 1, y)) quad(new Vector3(x0, y0, zf), new Vector3(x0, y1, zf), new Vector3(x0, y1, zb), new Vector3(x0, y0, zb), uv);
                    if (!solid(x + 1, y)) quad(new Vector3(x1, y0, zb), new Vector3(x1, y1, zb), new Vector3(x1, y1, zf), new Vector3(x1, y0, zf), uv);
                    if (!solid(x, y - 1)) quad(new Vector3(x0, y0, zb), new Vector3(x1, y0, zb), new Vector3(x1, y0, zf), new Vector3(x0, y0, zf), uv);
                    if (!solid(x, y + 1)) quad(new Vector3(x0, y1, zf), new Vector3(x1, y1, zf), new Vector3(x1, y1, zb), new Vector3(x0, y1, zb), uv);
                }
            mesh = new Mesh { name = item + " (Minecraft 3D)" };
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            mcItemMesh[item] = mesh;
            return mesh;
        }

        static bool IsEntity(Transform t)
        {
            string n = t.name; int dash = n.IndexOf(" - ");
            if (dash <= 0 || dash > 8) return false;
            for (int i = 0; i < dash; i++) if (!char.IsDigit(n[i])) return false;
            return n.IndexOf("Player", StringComparison.OrdinalIgnoreCase) < 0;
        }

        static bool IsPickaxeHead(string n)
        {
            n = n.ToLowerInvariant();
            return n.Contains("pickaxe head") || n.Contains("rusty pickaxe") || n.Contains("crystal pick") || n.EndsWith(" - pick(clone)") || n.EndsWith(" - pick");
        }

        // longest axis of a renderer's model, in world space
        static Vector3 LongAxis(Renderer r, out float halfLen, out Vector3 center)
        {
            Bounds lb; Transform t = r.transform;
            var mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) lb = mf.sharedMesh.bounds;
            else { center = r.bounds.center; var s = r.bounds.size; halfLen = Mathf.Max(s.x, s.y, s.z) / 2; return s.x >= s.y && s.x >= s.z ? Vector3.right : s.y >= s.z ? Vector3.up : Vector3.forward; }
            Vector3 e = Vector3.Scale(lb.extents, t.lossyScale);
            Vector3 ax = e.x >= e.y && e.x >= e.z ? t.right : e.y >= e.z ? t.up : t.forward;
            halfLen = Mathf.Max(e.x, e.y, e.z);
            center = t.TransformPoint(lb.center);
            return ax.normalized;
        }

        class ToolLook { public int count; public List<Transform> heads; }
        readonly Dictionary<int, ToolLook> toolLooks = new Dictionary<int, ToolLook>();

        void ApplyMcTools()
        {
            // drop swaps whose tool came apart or vanished
            var gone = new List<Transform>();
            foreach (var kv in toolSwaps)
            {
                var sw = kv.Value;
                if (kv.Key == null || sw.head == null || !sw.head.IsChildOf(kv.Key) || !mcItems.ContainsKey(sw.item)) { UndoTool(sw); gone.Add(kv.Key); continue; }
                foreach (var r in sw.hidden) if (r != null && r.enabled) r.enabled = false;
            }
            foreach (var g in gone) toolSwaps.Remove(g);
            if (mcItems.Count == 0) return;

            // pickaxe heads are items (with a Rigidbody) or sit on a handle item: look at items only, not the whole world
            var heads = new List<Transform>();
            var seen = new HashSet<int>();
            foreach (var rb in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
            {
                if (rb == null) continue;
                var rt = rb.transform;
                int id = rt.GetInstanceID(); seen.Add(id);
                if (IsPickaxeHead(rt.name)) { heads.Add(rt); continue; }
                // only look inside an item again when pieces were added or removed since last time
                int count = rt.hierarchyCount;
                ToolLook look;
                if (!toolLooks.TryGetValue(id, out look) || look.count != count)
                {
                    look = new ToolLook { count = count, heads = null };
                    if (rt.name.IndexOf("Handle", StringComparison.OrdinalIgnoreCase) >= 0 || rt.name.IndexOf("Pick", StringComparison.OrdinalIgnoreCase) >= 0)
                        foreach (var ch in rt.GetComponentsInChildren<Transform>(true))
                            if (ch != rt && IsPickaxeHead(ch.name)) { if (look.heads == null) look.heads = new List<Transform>(); look.heads.Add(ch); }
                    toolLooks[id] = look;
                }
                if (look.heads != null) foreach (var h in look.heads) if (h != null) heads.Add(h);
            }
            if (toolLooks.Count > seen.Count + 200) { var drop = new List<int>(); foreach (var k in toolLooks.Keys) if (!seen.Contains(k)) drop.Add(k); foreach (var k in drop) toolLooks.Remove(k); }
            foreach (var t in heads)
            {
                if (t == null || !IsEntity(t) || !IsPickaxeHead(t.name)) continue;
                // the whole tool: the highest game object above the head that isn't a player
                Transform owner = t;
                for (var p = t.parent; p != null; p = p.parent) if (IsEntity(p)) owner = p;
                if (toolSwaps.ContainsKey(owner)) continue;
                bool single = t.name.IndexOf("pickaxe head", StringComparison.OrdinalIgnoreCase) < 0;   // rusty pickaxe / pick: one piece
                // a loose head with no handle stays as it is
                var all = new List<Renderer>();
                foreach (var r in owner.GetComponentsInChildren<Renderer>()) if (r != null && r.enabled && !(r is ParticleSystemRenderer) && !r.name.StartsWith("Minecraft ")) all.Add(r);
                var headR = new List<Renderer>();
                foreach (var r in t.GetComponentsInChildren<Renderer>()) if (all.Contains(r)) headR.Add(r);
                if (headR.Count == 0 || (!single && all.Count == headR.Count)) continue;
                string item = PickTier(t, owner);
                if (item == null) return;

                // line the picture's diagonal (grip bottom-left -> head top-right) up with the real tool
                Bounds hb = headR[0].bounds; foreach (var r in headR) hb.Encapsulate(r.bounds);
                Vector3 headC = hb.center, axis, grip, span;
                float hl; Vector3 hc;
                if (!single)
                {
                    // handle = the biggest renderer that isn't the head
                    Renderer handle = null; float best = -1;
                    foreach (var r in all) { if (headR.Contains(r)) continue; var sz = r.bounds.size; float v = sz.x * sz.y * sz.z; if (v > best) { best = v; handle = r; } }
                    Vector3 hax = LongAxis(handle, out hl, out hc);
                    Vector3 e1 = hc + hax * hl, e2 = hc - hax * hl;
                    grip = (e1 - headC).sqrMagnitude > (e2 - headC).sqrMagnitude ? e1 : e2;
                    axis = (headC - grip).normalized;
                    Vector3 spanAx = LongAxis(headR[0], out hl, out hc);
                    span = spanAx - axis * Vector3.Dot(spanAx, axis);
                }
                else
                {
                    // one-piece tool: assume handle along its own up axis, head at the top, head spread along its right axis
                    Bounds ab = all[0].bounds; foreach (var r in all) ab.Encapsulate(r.bounds);
                    axis = t.up;
                    float ext = Vector3.Dot(ab.extents, new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z)));
                    grip = ab.center - axis * ext;
                    headC = ab.center + axis * ext * 0.7f;
                    span = t.right - axis * Vector3.Dot(t.right, axis);
                }
                if (span.sqrMagnitude < 1e-6f) span = Vector3.Cross(axis, Vector3.up);
                if (span.sqrMagnitude < 1e-6f) span = Vector3.Cross(axis, Vector3.right);
                span.Normalize();

                var mesh = McItemMesh(item);
                Color metal = Color.white, glow = Color.black;
                var custom = FindCustomMetal(headR, t);
                Texture2D tex;
                if (custom != null) { metal = custom.colour; glow = custom.glow; tex = McItemTinted(item, metal); }
                else tex = MetalColour(headR, out metal) ? McItemTinted(item, metal) : McItemTexture(item);
                // picture space: diagonal a = (1,1), spread s = (1,-1); the grip is the solid pixel lowest along a
                Vector3 a = new Vector3(1, 1, 0).normalized, sdir = new Vector3(1, -1, 0).normalized;
                float minA = float.MaxValue, maxA = float.MinValue;
                foreach (var v in mesh.vertices) { float d = Vector3.Dot(v, a); if (d < minA) minA = d; if (d > maxA) maxA = d; }
                float toolLen = Vector3.Dot(headC - grip, axis) + Vector3.Dot(hb.extents, new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z)));
                float k = toolLen / Mathf.Max(1e-3f, maxA - minA);
                var worldRot = Quaternion.LookRotation(Vector3.Cross(axis, span), axis);          // world: up = axis
                var spriteRot = Quaternion.LookRotation(Vector3.forward, a);                      // sprite: up = a
                Quaternion rot = worldRot * Quaternion.Inverse(spriteRot);
                // make the sprite's spread line up with the head's spread
                Vector3 sWorld = rot * sdir;
                if (Vector3.Dot(sWorld, span) < 0) rot = Quaternion.AngleAxis(180f, axis) * rot;

                var go = new GameObject("Minecraft " + item);
                go.transform.SetParent(owner, true);
                go.transform.rotation = rot;
                Vector3 ls = owner.lossyScale;
                go.transform.localScale = new Vector3(k / Mathf.Max(Mathf.Abs(ls.x), 1e-4f), k / Mathf.Max(Mathf.Abs(ls.y), 1e-4f), k / Mathf.Max(Mathf.Abs(ls.z), 1e-4f));
                // put the picture's grip end on the real grip
                Vector3 gripLocal = a * minA;
                go.transform.position = grip - rot * (gripLocal * k);
                go.layer = headR[0].gameObject.layer;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var baseMat = headR[0].sharedMaterial;
                var mat = baseMat != null ? new Material(baseMat) : new Material(Shader.Find("Standard"));
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
                mat.DisableKeyword("_EMISSION");
                if (glow.maxColorComponent > 0.02f && mat.HasProperty("_EmissionColor"))
                {
                    // glowing custom metal: only the head glows, the stick doesn't
                    if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", McHeadMask(item));
                    mat.SetColor("_EmissionColor", glow);
                    mat.EnableKeyword("_EMISSION");
                }
                go.AddComponent<MeshRenderer>().sharedMaterial = mat;

                var swap = new ToolSwap { owner = owner, head = t, standIn = go, item = item };
                foreach (var r in all) { r.enabled = false; swap.hidden.Add(r); }
                toolSwaps[owner] = swap;
                LoggerInstance.Msg("Township Textures: " + owner.name + " now looks like a Minecraft " + item.Replace('_', ' ') + " (" + (single ? "one piece" : "head on a handle") + ", " + (custom != null ? custom.name + ", " : "") + "metal colour #" + ColorUtility.ToHtmlStringRGB(metal) + (glow.maxColorComponent > 0.02f ? ", glows" : "") + ")");
            }
        }

        // ---- custom metals from the Custom Ingots mod (UserData/CustomIngots/ingots.json) ----
        [Serializable] public class CiColor { public float r, g, b, a = 1; }
        [Serializable] public class CiIngot { public string itemName, materialName; public CiColor tint, emission; }
        [Serializable] public class CiFile { public CiIngot[] ingots; }
        class CustomMetal { public string name, item; public Color colour, glow; }
        readonly List<CustomMetal> customMetals = new List<CustomMetal>();

        void ReadCustomMetals()
        {
            customMetals.Clear();
            try
            {
                string f = Path.Combine(Path.GetDirectoryName(root), Path.Combine("CustomIngots", "ingots.json"));
                if (!File.Exists(f)) return;
                var data = JsonUtility.FromJson<CiFile>(File.ReadAllText(f));
                if (data == null || data.ingots == null) return;
                foreach (var i in data.ingots)
                {
                    if (i == null || string.IsNullOrEmpty(i.materialName) || i.tint == null) continue;
                    var m = new CustomMetal { name = i.materialName, item = (i.itemName ?? "").Replace(" Ingot", ""), colour = new Color(i.tint.r, i.tint.g, i.tint.b, 1) };
                    m.glow = i.emission != null ? new Color(i.emission.r, i.emission.g, i.emission.b, 1) : Color.black;
                    customMetals.Add(m);
                }
                // longest names first, so "Crysteel" isn't mistaken for "Crystal" and the like
                customMetals.Sort((x, y) => y.name.Length.CompareTo(x.name.Length));
                LoggerInstance.Msg("Township Textures: " + customMetals.Count + " custom metals from Custom Ingots");
            }
            catch (Exception e) { LoggerInstance.Warning("Township Textures: couldn't read Custom Ingots metals - " + e.GetBaseException().Message); }
        }

        static string Squash(string s) { var sb = new StringBuilder(); foreach (char c in s.ToLowerInvariant()) if (char.IsLetterOrDigit(c)) sb.Append(c); return sb.ToString(); }

        CustomMetal FindCustomMetal(List<Renderer> headR, Transform head)
        {
            if (customMetals.Count == 0) return null;
            var names = new StringBuilder();
            for (var p = head; p != null; p = p.parent) names.Append(' ').Append(p.name);
            foreach (var r in headR)
            {
                foreach (var m in r.sharedMaterials) if (m != null) names.Append(' ').Append(m.name);
                foreach (var c in r.GetComponents<Component>()) if (c != null) names.Append(' ').Append(c.GetType().Name);
            }
            string all = Squash(names.ToString());
            foreach (var cm in customMetals)
                if (all.Contains(Squash(cm.name)) || (cm.item.Length > 2 && all.Contains(Squash(cm.item)))) return cm;
            return null;
        }

        // ---- metal colour: what colour the game actually draws this pickaxe head ----
        readonly Dictionary<int, Color> texAverage = new Dictionary<int, Color>();

        Color AverageColour(Texture t)
        {
            Color c;
            if (texAverage.TryGetValue(t.GetInstanceID(), out c)) return c;
            var rt = RenderTexture.GetTemporary(16, 16, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(t, rt);
            RenderTexture.active = rt;
            var small = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            small.ReadPixels(new Rect(0, 0, 16, 16), 0, 0);
            small.Apply(false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            float r = 0, g = 0, b = 0;
            foreach (var p in small.GetPixels()) { r += p.r; g += p.g; b += p.b; }
            UnityEngine.Object.Destroy(small);
            c = new Color(r / 256f, g / 256f, b / 256f, 1);
            texAverage[t.GetInstanceID()] = c;
            return c;
        }

        bool MetalColour(List<Renderer> headR, out Color metal)
        {
            metal = Color.white;
            Renderer r = headR[0]; float best = -1;
            foreach (var x in headR) { var sz = x.bounds.size; float v = sz.x * sz.y * sz.z; if (v > best) { best = v; r = x; } }
            var m = r.sharedMaterial;
            if (m == null) return false;
            Color tint = Color.white; bool any = false;
            foreach (var prop in new[] { "_Color", "_BaseColor", "_MainColor", "_Tint" })
                if (m.HasProperty(prop)) { tint = m.GetColor(prop); any = true; break; }
            if (r.HasPropertyBlock())
            {
                var mpb = new MaterialPropertyBlock();
                r.GetPropertyBlock(mpb);
                foreach (var prop in new[] { "_Color", "_BaseColor", "_MainColor", "_Tint" })
                {
                    var c = mpb.GetColor(prop);
                    if (c.r + c.g + c.b > 0.01f) { tint = c; any = true; break; }
                }
            }
            Texture main = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
            Color avg = main != null ? AverageColour(main) : Color.white;
            if (main == null && !any) return false;
            metal = new Color(avg.r * tint.r, avg.g * tint.g, avg.b * tint.b, 1);
            return true;
        }

        // The pack's pickaxe with its head pixels repainted in the metal colour (shading kept); the stick stays as drawn.
        Texture2D McItemTinted(string item, Color metal)
        {
            string key = item + "#" + ColorUtility.ToHtmlStringRGB(metal);
            Texture2D t;
            if (mcItemTex.TryGetValue(key, out t) && t != null) return t;
            var src = McItemTexture(item);
            int w = src.width, h = Mathf.Min(src.height, src.width), yOff = src.height - h;
            var px = src.GetPixels32();
            // the stick: pixels on the main diagonal in the lower-left half, and anything coloured like them
            var stick = new List<Color32>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = px[(y + yOff) * src.width + x];
                    if (c.a < 128) continue;
                    if (Mathf.Abs(y - x) <= 1 && x + y < w * 0.75f) stick.Add(c);
                }
            System.Func<Color32, bool> isStick = c =>
            {
                foreach (var s2 in stick) if (Mathf.Abs(c.r - s2.r) + Mathf.Abs(c.g - s2.g) + Mathf.Abs(c.b - s2.b) < 40) return true;
                return false;
            };
            float sum = 0; int n = 0;
            var head = new bool[px.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y + yOff) * src.width + x;
                    var c = px[i];
                    if (c.a < 128) continue;
                    bool onStick = Mathf.Abs(y - x) <= 1 && isStick(c);
                    if (onStick) continue;
                    head[i] = true;
                    sum += (c.r * 0.299f + c.g * 0.587f + c.b * 0.114f) / 255f; n++;
                }
            float mean = n > 0 ? Mathf.Max(0.05f, sum / n) : 0.5f;
            var outPx = (Color32[])px.Clone();
            for (int i = 0; i < px.Length; i++)
            {
                if (!head[i]) continue;
                var c = px[i];
                float l = (c.r * 0.299f + c.g * 0.587f + c.b * 0.114f) / 255f;
                float k = Mathf.Clamp(0.55f + (l / mean - 1f) * 0.9f + 0.45f, 0.25f, 1.8f);    // keep Minecraft's light and dark
                outPx[i] = new Color32((byte)Mathf.Clamp(metal.r * k * 255f, 0, 255), (byte)Mathf.Clamp(metal.g * k * 255f, 0, 255), (byte)Mathf.Clamp(metal.b * k * 255f, 0, 255), c.a);
            }
            t = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, false);
            t.SetPixels32(outPx);
            t.Apply(false);
            t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Clamp;
            t.name = key;
            ourTextures.Add(t.GetInstanceID());
            mcItemTex[key] = t;
            return t;
        }

        // white where the head is, black elsewhere: used as the glow map so only the metal glows
        Texture2D McHeadMask(string item)
        {
            string key = item + "#mask";
            Texture2D t;
            if (mcItemTex.TryGetValue(key, out t) && t != null) return t;
            var tinted = McItemTinted(item, new Color(1, 0, 1, 1));        // magenta marks the head pixels
            var px = tinted.GetPixels32();
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                bool head = c.a > 127 && c.g < 40 && c.r > 30 && c.b > 30 && Mathf.Abs(c.r - c.b) < 12;
                byte v = (byte)(head ? Mathf.Clamp((c.r + c.b) / 2, 90, 255) : 0);
                px[i] = new Color32(v, v, v, 255);
            }
            t = new Texture2D(tinted.width, tinted.height, TextureFormat.RGBA32, false, false);
            t.SetPixels32(px); t.Apply(false);
            t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Clamp; t.name = key;
            ourTextures.Add(t.GetInstanceID());
            mcItemTex[key] = t;
            return t;
        }

        void UndoTool(ToolSwap sw)
        {
            foreach (var r in sw.hidden) if (r != null) { try { r.enabled = true; } catch { } }
            if (sw.standIn != null) UnityEngine.Object.Destroy(sw.standIn);
        }

        void RestoreMcTools()
        {
            foreach (var sw in toolSwaps.Values) UndoTool(sw);
            toolSwaps.Clear();
            foreach (var m in mcItemMesh.Values) if (m != null) UnityEngine.Object.Destroy(m);
            mcItemMesh.Clear();
            mcItemTex.Clear();
            texAverage.Clear();
        }

        // ---------------- auto-rig: make a pack model move with the creature's own animations ----------------
        // Finds the creature's skeleton (the bones its animations move), and ties every point of the new model to
        // the nearest one or two bones, measured in the pose the creature is in right now.
        static bool LooksLikeBone(Transform t)
        {
            string n = t.name.ToLowerInvariant();
            return n.EndsWith("_jnt") || n.Contains("_jnt_") || n.Contains("joint") || n.Contains("bone") || n.StartsWith("bip") || n.Contains("mixamorig");
        }

        bool SkinToSkeleton(Transform owner, GameObject go, Mesh fitted, Material mat, ModelRule rule)
        {
            var bones = new List<Transform>();
            var seen = new HashSet<Transform>();
            foreach (var smr in owner.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr != null && smr.bones != null) foreach (var b in smr.bones) if (b != null && seen.Add(b)) bones.Add(b);
            foreach (var t in owner.GetComponentsInChildren<Transform>(true))
                if (LooksLikeBone(t) && seen.Add(t)) bones.Add(t);
            if (bones.Count < 2) { LoggerInstance.Msg("Township Textures: no skeleton found in " + owner.name + " - the model won't animate"); return false; }

            // each bone is a short line from itself to the middle of its child bones
            int nb = bones.Count;
            var a = new Vector3[nb]; var bEnd = new Vector3[nb];
            for (int i = 0; i < nb; i++)
            {
                a[i] = bones[i].position;
                Vector3 sum = Vector3.zero; int kids = 0;
                for (int c = 0; c < bones[i].childCount; c++) { var ch = bones[i].GetChild(c); if (seen.Contains(ch)) { sum += ch.position; kids++; } }
                bEnd[i] = kids > 0 ? sum / kids : a[i];
            }

            var mesh = UnityEngine.Object.Instantiate(fitted);       // this creature's own copy
            mesh.name = fitted.name + " (rigged)";
            var l2w = go.transform.localToWorldMatrix;
            var rigKey = new StringBuilder(rule.file);
            foreach (var b in bones) rigKey.Append('|').Append(b.name.Substring(Math.Max(0, b.name.IndexOf(" - ") + 1)));
            BoneWeight[] weights;
            bool reused = rigCache.TryGetValue(rigKey.ToString(), out weights) && weights.Length == fitted.vertexCount;
            if (!reused)
            {
            var verts = fitted.vertices;
            weights = new BoneWeight[verts.Length];
            for (int v = 0; v < verts.Length; v++)
            {
                Vector3 p = l2w.MultiplyPoint3x4(verts[v]);
                int i0 = 0, i1 = 0; float d0 = float.MaxValue, d1 = float.MaxValue;
                for (int i = 0; i < nb; i++)
                {
                    Vector3 ab = bEnd[i] - a[i];
                    float len2 = ab.sqrMagnitude;
                    float tt = len2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a[i], ab) / len2) : 0f;
                    float d = (p - (a[i] + ab * tt)).sqrMagnitude;
                    if (d < d0) { d1 = d0; i1 = i0; d0 = d; i0 = i; }
                    else if (d < d1) { d1 = d; i1 = i; }
                }
                float w0 = 1f / (Mathf.Sqrt(d0) + 0.02f), w1 = 1f / (Mathf.Sqrt(d1) + 0.02f);
                w0 *= w0 * w0; w1 *= w1 * w1;
                float sw = w0 + w1;
                weights[v] = new BoneWeight { boneIndex0 = i0, weight0 = w0 / sw, boneIndex1 = i1, weight1 = w1 / sw };
            }
            rigCache[rigKey.ToString()] = weights;
            }
            var bind = new Matrix4x4[nb];
            for (int i = 0; i < nb; i++) bind[i] = bones[i].worldToLocalMatrix * l2w;
            mesh.boneWeights = weights;
            mesh.bindposes = bind;

            var smrNew = go.AddComponent<SkinnedMeshRenderer>();
            smrNew.sharedMesh = mesh;
            smrNew.bones = bones.ToArray();
            smrNew.rootBone = bones[0];
            smrNew.sharedMaterial = mat;
            smrNew.updateWhenOffscreen = true;
            fittedMeshes[fitted.name + "|rig|" + go.GetInstanceID()] = mesh;    // freed with the others
            var names = new StringBuilder();
            for (int i = 0; i < Mathf.Min(nb, 40); i++) names.Append(i == 0 ? "" : ", ").Append(bones[i].name);
            LoggerInstance.Msg("Township Textures: rigged " + Path.GetFileName(rule.file) + " to " + nb + " bones of " + owner.name + (reused ? " (reused fit)" : ": " + names));
            return true;
        }

        void RestoreModels()
        {
            foreach (var kv in modelMeshOrig) if (kv.Key != null) { try { kv.Key.sharedMesh = kv.Value; } catch { } }
            modelMeshOrig.Clear(); modelTouched.Clear();
            foreach (var kv in painted) if (kv.Key != null) { try { kv.Key.SetPropertyBlock(null); } catch { } }
            painted.Clear(); repaints = 0;
            foreach (var kv in skinOrig) if (kv.Key != null) { try { kv.Key.sharedMesh = kv.Value; kv.Key.localBounds = kv.Value.bounds; } catch { } }
            skinOrig.Clear(); skinChecked.Clear(); skinMeshes.Clear(); skinMade.Clear();
            meshChecked.Clear(); modelCandSeen.Clear(); objCandSeen.Clear(); pendingCands.Clear(); modelsPending = false;
            foreach (var h in modelHidden) if (h != null) { try { h.enabled = true; } catch { } }
            modelHidden.Clear();
            foreach (var go in modelStandIns.Values) if (go != null) UnityEngine.Object.Destroy(go);
            modelStandIns.Clear();
            RestoreKits();
            foreach (var m in fittedMeshes.Values) if (m != null) UnityEngine.Object.Destroy(m);
            fittedMeshes.Clear();
            objFiles.Clear();
        }

        // ---------------- watching the TexturePacks folder ----------------
        // Add, remove or edit a pack while the game runs: once the folder has stopped changing for a moment
        // (so a big zip has finished copying), packs reload by themselves.
        string Signature()
        {
            var sb = new StringBuilder();
            try
            {
                foreach (var d in Directory.GetDirectories(root))
                {
                    if (Path.GetFileName(d).StartsWith("_")) continue;      // _Dump changes all the time
                    sb.Append(d).Append('|');
                    foreach (var f in Directory.GetFiles(d, "*.*", SearchOption.AllDirectories))
                    {
                        var fi = new FileInfo(f);
                        sb.Append(fi.Name).Append(fi.Length).Append(fi.LastWriteTimeUtc.Ticks).Append(';');
                    }
                }
                foreach (var z in Directory.GetFiles(root, "*.zip"))
                {
                    var fi = new FileInfo(z);
                    sb.Append(fi.Name).Append(fi.Length).Append(fi.LastWriteTimeUtc.Ticks).Append(';');
                }
            }
            catch { }
            return sb.ToString();
        }

        IEnumerator WatchFolder()
        {
            string known = Signature(), pendingSig = null;
            var before = new HashSet<string>(PackNames(), StringComparer.OrdinalIgnoreCase);
            while (true)
            {
                float until = Time.realtimeSinceStartup + 3f;
                while (Time.realtimeSinceStartup < until) yield return null;
                if (!WatchPacks.Value) continue;
                string now = Signature();
                if (now == known) { pendingSig = null; continue; }
                if (now != pendingSig) { pendingSig = now; continue; }   // still changing (copying) - wait one more round
                known = now; pendingSig = null;

                var after = new HashSet<string>(PackNames(), StringComparer.OrdinalIgnoreCase);
                var added = new List<string>();
                foreach (var n in after) if (!before.Contains(n)) added.Add(n);
                before = after;

                if (Enabled.Value) Reload();
                if (menuOpen) { packInfo.Clear(); OpenMenu(); }
                Toast(added.Count > 0 ? "New texture pack found: " + string.Join(", ", added.ToArray()) + (ActivePacks.Value.Trim() == "" ? " (loaded)" : " - add it in the Textures app on your tablet")
                                      : "Texture packs changed - reloaded");
            }
        }

        // ---------------- texture pack menu (Home) - laid out like Minecraft's resource pack screen ----------------
        // Left: Available packs. Right: Selected packs - the top one wins where packs overlap.
        // Each entry shows pack.png, the name and the description (pack.mcmeta for Minecraft packs, _ABOUT.txt for ours).
        // Clicks go through Unity's own buttons, with our own mouse reading as a backup; keyboard works too:
        // Up/Down move, Left/Right switch column, Enter adds/removes, Ctrl+Up/Down reorders, Esc or Done applies.
        class PackInfo { public string name, desc; public Texture2D icon; }
        readonly Dictionary<string, PackInfo> packInfo = new Dictionary<string, PackInfo>(StringComparer.OrdinalIgnoreCase);
        List<string> selList = new List<string>(), availList = new List<string>();
        bool menuOpen, imguiClicks;
        Action menuPending, backupAct; float backupAt;
        readonly List<KeyValuePair<Rect, Action>> hitAreas = new List<KeyValuePair<Rect, Action>>();
        int availTop, selTop, kbSide, kbIndex;      // scroll offsets, keyboard column (0 avail / 1 selected) and row
        float menuScale = 1f;
        Rect availRect, selRect;
        const float EntryH = 62f, PanelW = 400f, ListH = 372f;
        CursorLockMode prevLock = CursorLockMode.None; bool prevVisible = true, cursorTaken;

        void OpenMenu()
        {
            // with TabletUILib the menu lives on the in-game tablet instead of the monitor
            if (tabletApp) { try { OpenTabletApp(); return; } catch { } }
            BuildLists();
            menuOpen = true; MenuCursor(true);
        }

        void BuildLists()
        {
            var all = PackNames();
            selList = new List<string>();
            if (Enabled.Value)
            {
                string ap = ActivePacks.Value.Trim();
                if (ap == "")
                {
                    // "all packs" mode: show every pack, highest priority on top
                    var sorted = new List<string>(all);
                    sorted.Sort((a, b) =>
                    {
                        int c = PackPriority(Path.Combine(root, b)).CompareTo(PackPriority(Path.Combine(root, a)));
                        return c != 0 ? c : StringComparer.OrdinalIgnoreCase.Compare(b, a);
                    });
                    selList.AddRange(sorted);
                }
                else
                {
                    var order = new List<string>(ap.Split(','));   // load order: later wins -> reverse for top-wins
                    order.Reverse();
                    foreach (var o in order) { string n = o.Trim(); if (all.Exists(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)) && !selList.Contains(n)) selList.Add(n); }
                }
            }
            availList = all.FindAll(n => !selList.Exists(s => string.Equals(s, n, StringComparison.OrdinalIgnoreCase)));
            availTop = selTop = 0; kbSide = selList.Count > 0 ? 1 : 0; kbIndex = 0;
        }

        void ApplyMenu()
        {
            menuOpen = false; MenuCursor(false);
            ApplySelection();
        }

        void ApplySelection()
        {
            if (selList.Count == 0)
            {
                Enabled.Value = false; MelonPreferences.Save();
                generation++; RestoreAll();
                Toast("Texture packs: none selected (game's own textures)");
                return;
            }
            var order = new List<string>(selList); order.Reverse();   // top of the list loads last and wins
            Enabled.Value = true;
            ActivePacks.Value = string.Join(",", order.ToArray());
            MelonPreferences.Save();
            Reload();
            Toast("Texture packs: " + string.Join(" > ", selList.ToArray()));
        }

        void MenuUpdate()
        {
            if (Keys.Down(MenuKeyPref.Value)) { if (menuOpen) ApplyMenu(); else OpenMenu(); }
            if (!menuOpen) return;
            MenuCursor(true);   // the game re-locks the cursor; keep it free while the menu is open
            if (menuPending != null) { var a = menuPending; menuPending = null; backupAct = null; a(); }
            if (backupAct != null && Time.realtimeSinceStartup - backupAt > 0.35f) { var b = backupAct; backupAct = null; if (!imguiClicks) b(); }

            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
                var list = kbSide == 0 ? availList : selList;
                if (kb.leftArrowKey.wasPressedThisFrame) { kbSide = 0; kbIndex = 0; }
                if (kb.rightArrowKey.wasPressedThisFrame) { kbSide = 1; kbIndex = 0; }
                if (kb.downArrowKey.wasPressedThisFrame) { if (ctrl && kbSide == 1) MoveSel(kbIndex, 1); else kbIndex = Mathf.Min(kbIndex + 1, Mathf.Max(0, list.Count - 1)); }
                if (kb.upArrowKey.wasPressedThisFrame) { if (ctrl && kbSide == 1) MoveSel(kbIndex, -1); else kbIndex = Mathf.Max(0, kbIndex - 1); }
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                {
                    if (kbSide == 0 && kbIndex < availList.Count) AddPack(availList[kbIndex]);
                    else if (kbSide == 1 && kbIndex < selList.Count) RemovePack(selList[kbIndex]);
                }
                if (kb.escapeKey.wasPressedThisFrame) ApplyMenu();
                KeepVisible();
            }

            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null)
            {
                Vector2 p = mouse.position.ReadValue();
                Vector2 g = new Vector2(p.x / menuScale, (Screen.height - p.y) / menuScale);
                float wheel = mouse.scroll.ReadValue().y;
                int max = (int)(ListH / EntryH);
                if (Mathf.Abs(wheel) > 0.1f)
                {
                    int d = wheel > 0 ? -1 : 1;
                    if (availRect.Contains(g)) availTop = Mathf.Clamp(availTop + d, 0, Mathf.Max(0, availList.Count - max));
                    if (selRect.Contains(g)) selTop = Mathf.Clamp(selTop + d, 0, Mathf.Max(0, selList.Count - max));
                }
                if (!imguiClicks && mouse.leftButton.wasPressedThisFrame)
                    foreach (var h in hitAreas) if (h.Key.Contains(g)) { backupAct = h.Value; backupAt = Time.realtimeSinceStartup; break; }
            }
        }

        void KeepVisible()
        {
            int max = (int)(ListH / EntryH);
            var list = kbSide == 0 ? availList : selList;
            kbIndex = Mathf.Clamp(kbIndex, 0, Mathf.Max(0, list.Count - 1));
            if (kbSide == 0) { if (kbIndex < availTop) availTop = kbIndex; if (kbIndex >= availTop + max) availTop = kbIndex - max + 1; }
            else { if (kbIndex < selTop) selTop = kbIndex; if (kbIndex >= selTop + max) selTop = kbIndex - max + 1; }
        }

        void AddPack(string n) { availList.Remove(n); selList.Insert(0, n); }            // new packs go on top, like Minecraft
        void RemovePack(string n) { selList.Remove(n); if (!availList.Contains(n)) availList.Add(n); availList.Sort(StringComparer.OrdinalIgnoreCase); }
        void MoveSel(int i, int d)
        {
            int j = i + d;
            if (i < 0 || j < 0 || i >= selList.Count || j >= selList.Count) return;
            var t = selList[i]; selList[i] = selList[j]; selList[j] = t;
            if (kbSide == 1 && kbIndex == i) kbIndex = j;
        }


        // ---------------- texture packs on the in-game tablet (TabletUILib) ----------------
        // A "Textures" app on the tablet wheel: see the selected packs (top one wins), add, remove, reorder,
        // turn packs off, reload. Every change applies straight away.
        bool tabletApp;

        [MethodImpl(MethodImplOptions.NoInlining)]
        void AddTabletApp()
        {
            var mods = GriffinShared.ModsBubble.Get("Griffin.mods.png");      // shared "Mods" bubble on the wheel
            mods.App("Textures", "Textures", TabletHome);
            try { mods.Image("TownshipTextures.textures.png", "Textures"); } catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void OpenTabletApp() { TabletUILib.TabletUI.Go(TabletHome); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void TabletRefresh() { try { TabletUILib.TabletUI.Refresh(); } catch { } }

        static string Short(string t, int n) { t = (t ?? "").Replace("\n", " ").Replace("\r", ""); return t.Length > n ? t.Substring(0, n - 1) + "…" : t; }

        TabletUILib.Page TabletHome()
        {
            BuildLists();
            string status = !Enabled.Value || selList.Count == 0 ? "Using the game's own textures" : "Using " + selList.Count + (selList.Count == 1 ? " pack" : " packs");
            var p = new TabletUILib.Page("Texture Packs", status);
            p.Toggle("Texture packs on", () => Enabled.Value, v =>
            {
                if (v) { Enabled.Value = true; MelonPreferences.Save(); Reload(); Toast("Texture packs on"); }
                else { Enabled.Value = false; MelonPreferences.Save(); generation++; RestoreAll(); Toast("Texture packs off (game's own textures)"); }
                TabletRefresh();
            });
            if (selList.Count == 0) p.Text("No packs selected", "Add one below");
            else
            {
                p.Text("Selected packs", "The top one wins where packs overlap");
                for (int i = 0; i < selList.Count; i++)
                {
                    string n = selList[i];
                    p.Link((i + 1) + ". " + n, Short(GetPackInfo(n).desc, 60), () => TabletPack(n));
                }
            }
            p.Link("Add a pack", availList.Count == 0 ? "All packs are already selected" : availList.Count + " more in your TexturePacks folder", TabletAvailable);
            p.Button("Reload packs", "Pick up edited or new files", () => { Reload(); Toast("Texture packs reloaded"); });
            return p;
        }

        TabletUILib.Page TabletAvailable()
        {
            BuildLists();
            var p = new TabletUILib.Page("Add a Pack", availList.Count + " available");
            if (availList.Count == 0) p.Text("Nothing to add", "Put pack folders or Minecraft .zip packs in UserData\\TexturePacks");
            foreach (var n in availList)
            {
                string name = n;
                p.Button(name, Short(GetPackInfo(name).desc, 60), () =>
                {
                    BuildLists(); AddPack(name); ApplySelection();
                    try { TabletUILib.TabletUI.Back(); } catch { }
                    TabletRefresh();
                });
            }
            return p;
        }

        TabletUILib.Page TabletPack(string name)
        {
            BuildLists();
            int i = selList.FindIndex(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
            var p = new TabletUILib.Page(name, i < 0 ? "Not selected" : "Position " + (i + 1) + " of " + selList.Count);
            p.Text(Short(GetPackInfo(name).desc, 90));
            if (i < 0) return p;
            if (i > 0) p.Button("Move up", "Wins over more packs", () => { BuildLists(); MoveSel(i, -1); ApplySelection(); TabletRefresh(); });
            if (i < selList.Count - 1) p.Button("Move down", "Loses to more packs", () => { BuildLists(); MoveSel(i, 1); ApplySelection(); TabletRefresh(); });
            p.Button("Remove", "Stop using this pack", () =>
            {
                BuildLists(); RemovePack(name); ApplySelection();
                try { TabletUILib.TabletUI.Back(); } catch { }
                TabletRefresh();
            });
            return p;
        }

        void OpenFolder()
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "\"" + root + "\""); }
            catch { try { Application.OpenURL("file:///" + root.Replace('\\', '/')); } catch { } }
        }

        void MenuCursor(bool free)
        {
            if (free)
            {
                if (!cursorTaken) { prevLock = Cursor.lockState; prevVisible = Cursor.visible; cursorTaken = true; }
                Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            }
            else if (cursorTaken) { Cursor.lockState = prevLock; Cursor.visible = prevVisible; cursorTaken = false; }
        }

        // ---- pack icon / name / description ----
        PackInfo GetPackInfo(string pack)
        {
            PackInfo pi;
            if (packInfo.TryGetValue(pack, out pi)) return pi;
            pi = new PackInfo { name = pack.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? pack.Substring(0, pack.Length - 4) : pack };
            string path = Path.Combine(root, pack);
            byte[] iconBytes = null; string meta = null, about = null;
            try
            {
                if (File.Exists(path))
                {
                    using (var fs = File.OpenRead(path))
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                    {
                        ZipArchiveEntry png = null, mc = null;
                        foreach (var e in zip.Entries)
                        {
                            string fn = e.FullName.Replace('\\', '/');
                            int depth = fn.Split('/').Length;
                            if (e.Name.Equals("pack.png", StringComparison.OrdinalIgnoreCase) && depth <= 2 && (png == null || fn.Length < png.FullName.Length)) png = e;
                            if (e.Name.Equals("pack.mcmeta", StringComparison.OrdinalIgnoreCase) && depth <= 2 && (mc == null || fn.Length < mc.FullName.Length)) mc = e;
                        }
                        if (png != null) using (var s = png.Open()) using (var ms = new MemoryStream()) { s.CopyTo(ms); iconBytes = ms.ToArray(); }
                        if (mc != null) using (var s = mc.Open()) using (var r = new StreamReader(s)) meta = r.ReadToEnd();
                    }
                }
                else if (Directory.Exists(path))
                {
                    string png = Path.Combine(path, "pack.png");
                    if (File.Exists(png)) iconBytes = File.ReadAllBytes(png);
                    string mc = Path.Combine(path, "pack.mcmeta");
                    if (File.Exists(mc)) meta = File.ReadAllText(mc);
                    string ab = Path.Combine(path, "_ABOUT.txt");
                    if (File.Exists(ab)) about = File.ReadAllText(ab);
                    if (iconBytes == null)                                   // no pack.png: use one of the pack's own images
                        foreach (var f in Directory.GetFiles(path, "*.png", SearchOption.AllDirectories))
                            if (!Path.GetFileName(f).StartsWith("ColorPalette", StringComparison.OrdinalIgnoreCase) && new FileInfo(f).Length < 4000000) { iconBytes = File.ReadAllBytes(f); break; }
                }
            }
            catch { }

            if (iconBytes != null)
            {
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (ImageConversion.LoadImage(t, iconBytes, true)) { t.filterMode = t.width <= 128 ? FilterMode.Point : FilterMode.Bilinear; pi.icon = t; }
                else UnityEngine.Object.Destroy(t);
            }
            if (meta != null) pi.desc = McDescription(meta);
            if (pi.desc == null && about != null)
            {
                var lines = about.Replace("\r", "").Split('\n');
                pi.desc = lines.Length > 1 ? lines[1].Trim() : lines[0].Trim();
            }
            if (string.IsNullOrEmpty(pi.desc)) pi.desc = File.Exists(path) ? "Minecraft resource pack" : "Texture pack";
            packInfo[pack] = pi;
            return pi;
        }

        static string McDescription(string json)
        {
            var m = System.Text.RegularExpressions.Regex.Match(json, "\"description\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            string d = null;
            if (m.Success) d = m.Groups[1].Value;
            else
            {
                var parts = System.Text.RegularExpressions.Regex.Matches(json, "\"text\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
                var sb = new StringBuilder();
                foreach (System.Text.RegularExpressions.Match p in parts) sb.Append(p.Groups[1].Value);
                if (sb.Length > 0) d = sb.ToString();
            }
            if (d == null) return null;
            d = System.Text.RegularExpressions.Regex.Replace(d, "\u00a7.|\\\\u00a7.", "");   // Minecraft colour codes
            return d.Replace("\\n", " ").Replace("\\\"", "\"").Trim();
        }

        // ---- drawing ----
        void DrawMenu()
        {
            if (!menuOpen) return;
            if (Event.current != null && Event.current.type == EventType.MouseDown) imguiClicks = true;
            menuScale = Mathf.Max(1f, Screen.height / 900f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(menuScale, menuScale, 1));
            if (Event.current.type == EventType.Repaint) hitAreas.Clear();

            float sw = Screen.width / menuScale;
            float W = PanelW * 2 + 60, x0 = Mathf.Max(10, (sw - W) / 2), y0 = 30;
            var dark = new Color(0.07f, 0.07f, 0.08f, 0.94f);
            GUI.color = dark; GUI.DrawTexture(new Rect(x0, y0, W, ListH + 150), Texture2D.whiteTexture); GUI.color = Color.white;

            var title = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(x0, y0 + 6, W, 26), "Select Texture Packs", title);
            var hint = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleCenter };
            GUI.color = new Color(0.75f, 0.75f, 0.75f);
            GUI.Label(new Rect(x0, y0 + 30, W, 18), "Top of Selected wins where packs overlap.  Keys: arrows, Enter, Ctrl+Up/Down, Esc = Done", hint);
            GUI.color = Color.white;

            availRect = new Rect(x0 + 20, y0 + 74, PanelW, ListH);
            selRect = new Rect(x0 + 40 + PanelW, y0 + 74, PanelW, ListH);
            DrawColumn("Available", availRect, availList, ref availTop, false);
            DrawColumn("Selected", selRect, selList, ref selTop, true);

            float by = y0 + 74 + ListH + 16;
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 13 };
            var openR = new Rect(x0 + 20 + PanelW / 2 - 110, by, 220, 30);
            var doneR = new Rect(x0 + 40 + PanelW + PanelW / 2 - 110, by, 220, 30);
            Button(openR, "Open Pack Folder", btn, OpenFolder);
            Button(doneR, "Done", btn, ApplyMenu);
            GUI.matrix = Matrix4x4.identity;
        }

        void DrawColumn(string heading, Rect r, List<string> list, ref int top, bool selected)
        {
            var head = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(r.x, r.y - 24, r.width, 22), heading, head);
            GUI.color = new Color(0, 0, 0, 0.55f); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white;

            int max = (int)(ListH / EntryH);
            top = Mathf.Clamp(top, 0, Mathf.Max(0, list.Count - max));
            var name = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, clipping = TextClipping.Clip };
            var desc = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true, clipping = TextClipping.Clip };
            var small = new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold, padding = new RectOffset(0, 0, 0, 0) };

            if (list.Count == 0)
            {
                GUI.color = new Color(0.6f, 0.6f, 0.6f);
                GUI.Label(new Rect(r.x + 12, r.y + 12, r.width - 24, 40), selected ? "Nothing selected - the game's own textures" : "All packs are selected", desc);
                GUI.color = Color.white;
            }

            for (int i = top; i < list.Count && i < top + max; i++)
            {
                string pack = list[i];
                var pi = GetPackInfo(pack);
                float y = r.y + (i - top) * EntryH;
                var row = new Rect(r.x + 2, y + 2, r.width - 4, EntryH - 4);
                bool kbHere = (kbSide == (selected ? 1 : 0)) && kbIndex == i;
                GUI.color = kbHere ? new Color(1f, 1f, 1f, 0.18f) : new Color(1f, 1f, 1f, 0.05f);
                GUI.DrawTexture(row, Texture2D.whiteTexture);
                GUI.color = Color.white;

                var iconR = new Rect(row.x + 6, row.y + 5, 48, 48);
                if (pi.icon != null) GUI.DrawTexture(iconR, pi.icon, ScaleMode.ScaleToFit);
                else { GUI.color = new Color(0.3f, 0.3f, 0.35f); GUI.DrawTexture(iconR, Texture2D.whiteTexture); GUI.color = Color.white; GUI.Label(iconR, pi.name.Substring(0, 1).ToUpperInvariant(), new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter }); }

                float bw = 26;
                int buttons = selected ? 3 : 1;
                float textW = row.width - 66 - buttons * (bw + 4) - 6;
                GUI.Label(new Rect(row.x + 62, row.y + 3, textW, 20), pi.name, name);
                GUI.color = new Color(0.72f, 0.72f, 0.72f);
                GUI.Label(new Rect(row.x + 62, row.y + 22, textW, 34), pi.desc, desc);
                GUI.color = Color.white;

                float bx = row.xMax - (bw + 4) * buttons;
                float byy = row.y + (row.height - 26) / 2;
                if (!selected) Button(new Rect(bx, byy, bw, 26), ">", small, () => AddPack(pack));
                else
                {
                    int idx = i;
                    Button(new Rect(bx, byy, bw, 26), "<", small, () => RemovePack(pack));
                    if (idx > 0) Button(new Rect(bx + bw + 4, byy, bw, 26), "^", small, () => MoveSel(idx, -1));
                    if (idx < list.Count - 1) Button(new Rect(bx + (bw + 4) * 2, byy, bw, 26), "v", small, () => MoveSel(idx, 1));
                }
            }
            if (list.Count > max)
            {
                var s = new GUIStyle(GUI.skin.label) { fontSize = 10, alignment = TextAnchor.MiddleRight };
                GUI.Label(new Rect(r.x, r.yMax + 1, r.width - 4, 14), (top + 1) + "-" + Mathf.Min(list.Count, top + max) + " of " + list.Count + "  (scroll)", s);
            }
        }

        void Button(Rect r, string text, GUIStyle style, Action act)
        {
            if (Event.current.type == EventType.Repaint) hitAreas.Add(new KeyValuePair<Rect, Action>(r, act));
            if (GUI.Button(r, text, style) && menuPending == null) menuPending = act;
        }

        void DrawToast()
        {
            if (Time.realtimeSinceStartup > toastUntil) return;
            float sc = Mathf.Max(1f, Screen.height / 900f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1));
            var r = new Rect(20, 20, 700, 40);
            GUI.color = new Color(0, 0, 0, 0.7f); GUI.Box(r, "");
            GUI.color = Color.black; GUI.Label(new Rect(r.x + 11, r.y + 11, r.width, r.height), toast);
            GUI.color = Color.yellow; GUI.Label(new Rect(r.x + 10, r.y + 10, r.width, r.height), toast);
        }

        // ---------------- diagnose ----------------
        void Diagnose()
        {
            var sb = new StringBuilder();
            var cam = Camera.main;
            if (cam == null) foreach (var c in Camera.allCameras) if (c != null && c.stereoTargetEye != StereoTargetEyeMask.None) { cam = c; break; }
            Vector3 eye = cam != null ? cam.transform.position : Vector3.zero;
            sb.Append("Township Textures diagnose  ").Append(DateTime.Now.ToString("u")).Append("  camera ").Append(cam != null ? cam.name : "none").Append(" at ").Append(eye).Append("\r\n\r\n");

            var done = new HashSet<int>();
            RaycastHit hit;
            if (FirstHitNotPlayer(eye, Vector3.down, 50f, out hit))
            { sb.Append("=== UNDER YOUR FEET: ").Append(ObjPath(hit.collider.transform)).Append("\r\n"); DescribeAround(sb, hit.collider, hit.point, done); }
            if (cam != null && FirstHitNotPlayer(eye, cam.transform.forward, 30f, out hit))
            { sb.Append("=== IN FRONT OF YOU: ").Append(ObjPath(hit.collider.transform)).Append("\r\n"); DescribeAround(sb, hit.collider, hit.point, done); }

            sb.Append("=== THINGS IN YOUR HANDS AND CLOSE BY (1.5 m, nearest first; your own body, armour and stat bars left out)\r\n");
            var near = new List<KeyValuePair<float, Renderer>>();
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.enabled) continue;
                float dist = (r.bounds.ClosestPoint(eye) - eye).magnitude;
                if (dist > 1.5f) continue;
                string root = r.transform.root.name.ToLowerInvariant();
                string path = ObjPath(r.transform).ToLowerInvariant();
                if (path.Contains("stat bars") || path.Contains("playerarmor") || path.Contains("weightindicator")) continue;
                if (root.Contains("player") && !HeldItem(r.transform)) continue;   // your body, but keep what your hands hold
                near.Add(new KeyValuePair<float, Renderer>(dist, r));
            }
            near.Sort((a, b) => a.Key.CompareTo(b.Key));
            int k = 0;
            foreach (var kv in near)
            {
                if (k >= 40) break;
                if (done.Add(kv.Value.GetInstanceID())) { sb.Append("  (").Append(kv.Key.ToString("0.00")).Append(" m) ").Append(ObjPath(kv.Value.transform.root)).Append("\r\n"); Describe(sb, kv.Value); k++; }
            }

            sb.Append("\r\n=== CREATURES WITHIN 20 m (every texture each one uses)\r\n");
            var roots = new HashSet<Transform>();
            foreach (var a in UnityEngine.Object.FindObjectsOfType<Animator>())
            {
                if (a == null) continue;
                Transform root = a.transform.root;
                string rn = root.name.ToLowerInvariant();
                if (rn.Contains("player") || (root.position - eye).sqrMagnitude > 20f * 20f || !roots.Add(root)) continue;
                if (root.GetComponentsInChildren<Renderer>().Length == 0) continue;
                sb.Append("--- ").Append(root.name).Append("  (").Append(((root.position - eye).magnitude).ToString("0.0")).Append(" m)\r\n");
                int n = 0;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    if (r != null && n++ < 30 && done.Add(r.GetInstanceID())) Describe(sb, r);
            }

            sb.Append("\r\n=== LOADED MATERIALS THAT LOOK LIKE GROUND / WORLD (name or shader)\r\n");
            int gm = 0;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || gm >= 80) continue;
                string key = (m.name + " " + (m.shader != null ? m.shader.name : "")).ToLowerInvariant();
                if (key.Contains("terrain") || key.Contains("ground") || key.Contains("forest") || key.Contains("soil") || key.Contains("splat")
                    || key.Contains("biome") || key.Contains("landscape") || key.Contains("world") || key.Contains("dirt") || key.Contains("grass"))
                { DescribeMaterial(sb, m, null); gm++; }
            }

            sb.Append("\r\n=== TERRAINS\r\n");
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null) continue;
                sb.Append("Terrain ").Append(ObjPath(t.transform)).Append("  material ").Append(t.materialTemplate != null ? t.materialTemplate.name + " / " + t.materialTemplate.shader.name : "(built-in)").Append("\r\n");
                if (t.materialTemplate != null) DescribeMaterial(sb, t.materialTemplate, null);
                if (t.terrainData != null)
                    foreach (var l in t.terrainData.terrainLayers)
                        if (l != null) sb.Append("    layer ").Append(l.name).Append(": diffuse=").Append(TexName(l.diffuseTexture)).Append("\r\n");
            }

            Directory.CreateDirectory(dumpDir);
            string file = System.IO.Path.Combine(dumpDir, "diagnose.txt");
            File.WriteAllText(file, sb.ToString());
            LoggerInstance.Msg("Township Textures: diagnose written to " + file);
        }

        // A held item is its own game object (named like "12345 - Gotera Core(Clone)") attached under the player.
        static bool HeldItem(Transform t)
        {
            for (var p = t; p != null && p.parent != null; p = p.parent)
            {
                string n = p.name;
                int dash = n.IndexOf(" - ");
                if (dash > 0 && dash < 9)
                {
                    bool digits = true;
                    for (int i = 0; i < dash; i++) if (!char.IsDigit(n[i])) { digits = false; break; }
                    if (digits && n.IndexOf("Player", StringComparison.OrdinalIgnoreCase) < 0) return true;
                }
            }
            return false;
        }

        static bool FirstHitNotPlayer(Vector3 from, Vector3 dir, float dist, out RaycastHit best)
        {
            best = new RaycastHit();
            var hits = Physics.RaycastAll(from, dir, dist, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                string root = h.collider.transform.root.name.ToLowerInvariant();
                if (root.Contains("player") || root.Contains("vr player")) continue;
                best = h; return true;
            }
            return false;
        }

        void DescribeAround(StringBuilder sb, Collider c, Vector3 point, HashSet<int> done)
        {
            var list = new List<Renderer>();
            list.AddRange(c.GetComponentsInChildren<Renderer>());
            var parent = c.GetComponentInParent<Renderer>();
            if (parent != null) list.Add(parent);
            if (c.transform.parent != null) list.AddRange(c.transform.parent.GetComponentsInChildren<Renderer>());
            int k = 0;
            foreach (var r in list) if (r != null && k < 12 && done.Add(r.GetInstanceID())) { Describe(sb, r); k++; }
            if (k == 0) sb.Append("  (no renderer on this collider - it may be drawn by a separate object)\r\n");
            sb.Append("\r\n");
        }

        void Describe(StringBuilder sb, Renderer r)
        {
            sb.Append("  Renderer ").Append(ObjPath(r.transform)).Append(" (").Append(r.GetType().Name).Append(")").Append(r.HasPropertyBlock() ? " [has per-object overrides]" : "").Append("\r\n");
            Mesh shownMesh = null;
            var smr = r as SkinnedMeshRenderer;
            if (smr != null) shownMesh = smr.sharedMesh; else { var mf0 = r.GetComponent<MeshFilter>(); if (mf0 != null) shownMesh = mf0.sharedMesh; }
            if (shownMesh != null) sb.Append("    model ").Append(shownMesh.name).Append(smr != null ? "  (animated - replace it with an object: line)" : "").Append("\r\n");
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                MaterialPropertyBlock b = null;
                if (r.HasPropertyBlock()) { b = new MaterialPropertyBlock(); r.GetPropertyBlock(b, i); if (b.isEmpty) r.GetPropertyBlock(b); }
                DescribeMaterial(sb, mats[i], b);
            }
        }

        void DescribeMaterial(StringBuilder sb, Material m, MaterialPropertyBlock b)
        {
            sb.Append("    material ").Append(m.name).Append("  shader ").Append(m.shader != null ? m.shader.name : "?").Append("\r\n");
            foreach (var pn in m.GetTexturePropertyNames())
            {
                Texture t = m.GetTexture(pn);
                Texture o = b != null ? b.GetTexture(pn) : null;
                if (t == null && o == null) continue;
                sb.Append("      ").Append(pn).Append(" = ").Append(TexName(t));
                if (o != null) sb.Append("   override = ").Append(TexName(o));
                sb.Append("\r\n");
            }
        }

        string TexName(Texture t)
        {
            if (t == null) return "none";
            string n = t.name;
            string tag = ourTextures.Contains(t.GetInstanceID()) ? "  [PACK]" : (index.ContainsKey(Norm(n)) ? "  [in pack, not applied yet]" : "  [not in pack]");
            return "'" + n + "' " + t.GetType().Name + " " + t.width + "x" + t.height + tag;
        }

        static string ObjPath(Transform t)
        {
            string s = t.name;
            for (int i = 0; i < 3 && t.parent != null; i++) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }

        // ---------------- dump ----------------
        IEnumerator Dump(bool auto)
        {
            busyDump = true;
            Directory.CreateDirectory(dumpDir);
            if (!auto) LoggerInstance.Msg("Township Textures: dumping...");

            // 1. every loaded texture name (auto mode: at most once a minute)
            var names = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool writeNames = !auto || Time.realtimeSinceStartup >= nextNamesWrite;
            if (writeNames) foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                if (t == null || string.IsNullOrEmpty(t.name) || ourTextures.Contains(t.GetInstanceID())) continue;
                names[t.name] = t.width + "x" + t.height + (IsLinear(t) ? "  linear (normal/mask map?)" : "");
            }
            var sb = new StringBuilder("Texture names currently loaded. Name your PNG exactly like this (plus .png).\r\n\r\n");
            foreach (var kv in names) sb.Append(kv.Key).Append("    ").Append(kv.Value).Append("\r\n");
            if (writeNames)
            {
                File.WriteAllText(Path.Combine(dumpDir, "texture_names.txt"), sb.ToString());
                nextNamesWrite = Time.realtimeSinceStartup + 60f;
            }
            yield return null;

            // 2. PNGs of what's near you
            var cam = Camera.main;
            Vector3 here = cam != null ? cam.transform.position : Vector3.zero;
            float r = Mathf.Max(1f, auto ? AutoDumpRadius.Value : DumpRadius.Value);
            var near = new Dictionary<int, Texture>();
            var props = new List<int>();
            foreach (var rend in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (rend == null || !rend.enabled) continue;
                if ((rend.bounds.ClosestPoint(here) - here).sqrMagnitude > r * r) continue;
                foreach (var m in rend.sharedMaterials)
                {
                    if (m == null) continue;
                    props.Clear();
                    try { m.GetTexturePropertyNameIDs(props); } catch { continue; }
                    foreach (int id in props)
                    {
                        var t = m.GetTexture(id);
                        if (t is Texture2D && !string.IsNullOrEmpty(t.name) && !ourTextures.Contains(t.GetInstanceID())
                            && t.width >= 32 && t.height >= 32 && !dumpedNames.Contains(t.name)) near[t.GetInstanceID()] = t;
                    }
                }
            }

            int saved = 0;
            foreach (var t in near.Values)
            {
                if (t == null) continue;
                dumpedNames.Add(t.name);
                string file = Path.Combine(dumpDir, Norm(t.name) + ".png");
                if (!File.Exists(file))
                {
                    try { File.WriteAllBytes(file, ToPng(t)); saved++; }
                    catch (Exception e) { LoggerInstance.Warning("Township Textures: couldn't save " + t.name + " - " + e.GetBaseException().Message); }
                    if (auto || saved % 4 == 0) yield return null;   // auto: one per frame, so no big hitch
                }
            }
            if (!auto || saved > 0) LoggerInstance.Msg("Township Textures: " + (auto ? "auto-saved" : "dump done -") + " " + saved + " new PNGs from " + near.Count + " textures near you, in " + dumpDir + (writeNames ? " (" + names.Count + " names listed)" : ""));
            busyDump = false;
        }

        static readonly string[] SkipWords = { "glyph_", "landmark", "ldr_lll", "ramp", "mappiece", "font", "sdf", "pico4", "emoji", "normal", "bumpmap", "_metal", "occlusion", "emission", "spritesheet", "launcher_", "gridbox", "lut", "noise", "perlin", "clouds", "gradient" };

        static bool WorthDumping(Texture2D t)
        {
            if (t == null || string.IsNullOrEmpty(t.name) || t.width < 8 || t.height < 8) return false;
            string n = t.name.ToLowerInvariant();
            foreach (var w in SkipWords) if (n.Contains(w)) return false;
            return true;
        }

        // One-time export of every useful texture the game has, so packs can be made without walking around.
        IEnumerator FullDumpRun()
        {
            float until = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < until) yield return null;
            while (busyDump) yield return null;
            busyDump = true;
            Directory.CreateDirectory(dumpDir);
            LoggerInstance.Msg("Township Textures: FULL DUMP starting - this takes a few minutes, stay at the main menu");
            yield return null;

            var all = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            Texture2D[] fromResources = new Texture2D[0];
            try { fromResources = Resources.LoadAll<Texture2D>(""); } catch (Exception e) { LoggerInstance.Warning("Township Textures: Resources load failed - " + e.GetBaseException().Message); }
            foreach (var t in fromResources) Consider(all, t);
            foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>()) Consider(all, t);

            int done = 0, saved = 0;
            var listing = new StringBuilder();
            foreach (var t in all.Values)
            {
                done++;
                if (t == null) continue;
                listing.Append(t.name).Append("    ").Append(t.width).Append('x').Append(t.height).Append("\r\n");
                string file = Path.Combine(dumpDir, Norm(t.name) + ".png");
                if (!File.Exists(file))
                {
                    try { File.WriteAllBytes(file, ToPng(t)); saved++; }
                    catch (Exception e) { LoggerInstance.Warning("Township Textures: couldn't save " + t.name + " - " + e.GetBaseException().Message); }
                }
                dumpedNames.Add(t.name);
                if (done % 50 == 0) LoggerInstance.Msg("Township Textures: full dump " + done + "/" + all.Count);
                yield return null;
            }
            File.WriteAllText(Path.Combine(dumpDir, "full_dump_list.txt"), listing.ToString());
            File.WriteAllText(Path.Combine(dumpDir, "FULL_DUMP_DONE.txt"), DateTime.Now.ToString("u") + "  " + saved + " textures saved\r\n");
            FullDump.Value = false;
            MelonPreferences.Save();
            LoggerInstance.Msg("Township Textures: FULL DUMP DONE - " + saved + " textures saved to " + dumpDir);
            busyDump = false;
        }

        static void Consider(Dictionary<string, Texture2D> all, Texture2D t)
        {
            if (!WorthDumping(t)) return;
            Texture2D have;
            if (all.TryGetValue(t.name, out have) && have != null && have.width * have.height >= t.width * t.height) return;
            all[t.name] = t;
        }

        IEnumerator AutoDumpLoop()
        {
            float wait = 15f;   // let the world load first
            while (true)
            {
                float until = Time.realtimeSinceStartup + wait;
                while (Time.realtimeSinceStartup < until) yield return null;
                wait = 8f;
                if (!AutoDump.Value || busyDump || Camera.main == null) continue;
                IEnumerator run = null;
                try { run = Dump(true); } catch { }
                if (run == null) continue;
                while (true)
                {
                    bool more;
                    try { more = run.MoveNext(); }
                    catch (Exception e) { LoggerInstance.Warning("Township Textures: auto-save hiccup - " + e.GetBaseException().Message); more = false; busyDump = false; }
                    if (!more) break;
                    yield return run.Current;
                }
            }
        }

        static byte[] ToPng(Texture src)
        {
            bool linear = IsLinear(src);
            var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32,
                linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Texture2D tmp = null;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                tmp = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, linear);
                tmp.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
                tmp.Apply();
                return ImageConversion.EncodeToPNG(tmp);
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                if (tmp != null) UnityEngine.Object.Destroy(tmp);
            }
        }

        void WriteReadme()
        {
            string p = Path.Combine(root, "README.txt");
            if (File.Exists(p)) return;
            File.WriteAllText(p,
"TEXTURE PACKS for A Township Tale (Township Textures mod)\r\n\r\n" +
"1. Make a folder in here for your pack, e.g.  TexturePacks\\My Pack\\\r\n" +
"2. Put .png or .jpg files in it, named exactly like the game texture they replace,\r\n" +
"   OR use simple names: dirt, stone, rock, cliff, cave, boulder, cobblestone, snow, planks, wood, log, bark,\r\n" +
"   timber, fence, brick, stonebrick, wall, ruins, roof, thatch, hay, straw, iron, metal, cloth, canvas, wool,\r\n" +
"   leather, sandstone, pot, clay, crystal, coal, ore, gravestone, mud, gravel  (e.g. stone.png).\r\n" +
"   Minecraft block names work too (oak_planks.png, cobblestone.png ...). Exact game names win over simple ones.\r\n" +
"   Subfolders inside a pack are fine.\r\n" +
"3. In game, press Home to reload packs after editing (ReloadKey in MelonPreferences.cfg). No restart needed.\r\n\r\n" +
"FINDING NAMES: stand near something and press F6. _Dump\\texture_names.txt lists every\r\n" +
"loaded texture, and _Dump\\ gets PNGs of the textures on things near you. Copy one into your\r\n" +
"pack folder, edit it, press Home.\r\n\r\n" +
"NOTES\r\n" +
"- Folders starting with _ are ignored.\r\n" +
"- Several packs load alphabetically; later ones win. Set ActivePacks in MelonPreferences.cfg to pick.\r\n" +
"- Dumped normal maps (names with Normal/Bump, marked 'linear' in the list) may look odd; that's\r\n" +
"  how the game stores them. Edit them as normal maps (blue-ish RGB) and they'll still work.\r\n" +
"- Bigger textures use more video memory. Keep sizes powers of two (512, 1024, 2048).\r\n");
        }
    }

    // ATT uses Unity's new Input System, so the old UnityEngine.Input class throws. Read the keyboard here instead.
    static class Keys
    {
        static readonly System.Collections.Generic.Dictionary<string, UnityEngine.InputSystem.Key> cache =
            new System.Collections.Generic.Dictionary<string, UnityEngine.InputSystem.Key>(System.StringComparer.OrdinalIgnoreCase);

        public static bool Down(string name)
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null || string.IsNullOrEmpty(name)) return false;
            UnityEngine.InputSystem.Key k;
            if (!cache.TryGetValue(name, out k))
            {
                string n = name.Trim().Replace("Keypad", "Numpad").Replace("Alpha", "Digit");
                try { k = (UnityEngine.InputSystem.Key)System.Enum.Parse(typeof(UnityEngine.InputSystem.Key), n, true); }
                catch { k = UnityEngine.InputSystem.Key.None; MelonLoader.MelonLogger.Warning("Unknown key name '" + name + "'"); }
                cache[name] = k;
            }
            return k != UnityEngine.InputSystem.Key.None && kb[k].wasPressedThisFrame;
        }
    }
    // Reads Wavefront .obj files: points, picture coordinates, normals, faces of any size (split into triangles).
    // Turned from the .obj right-handed layout into Unity's left-handed one.
    public class ObjModel
    {
        public readonly List<Vector3> positions = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<int> indices = new List<int>();
        public readonly List<int> subStarts = new List<int>();          // where each 'usemtl' group starts in indices
        public readonly List<BoneWeight> weights = new List<BoneWeight>(); // from 'bw' lines, one per point
        public readonly List<Matrix4x4> bindposes = new List<Matrix4x4>(); // from 'bp' lines (16 numbers, row by row)

        public static ObjModel Parse(string[] lines)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var fs = System.Globalization.NumberStyles.Float;
            var v = new List<Vector3>(); var vt = new List<Vector2>(); var vn = new List<Vector3>();
            var bw = new List<BoneWeight>();
            var m = new ObjModel();
            var map = new Dictionary<string, int>();
            var face = new List<int>();
            char[] sp = { ' ', '\t' };
            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (line.Length < 2 || line[0] == '#') continue;
                var a = line.Split(sp, StringSplitOptions.RemoveEmptyEntries);
                switch (a[0])
                {
                    case "v": if (a.Length >= 4) v.Add(new Vector3(-float.Parse(a[1], fs, ci), float.Parse(a[2], fs, ci), float.Parse(a[3], fs, ci))); break;
                    case "vt": if (a.Length >= 3) vt.Add(new Vector2(float.Parse(a[1], fs, ci), float.Parse(a[2], fs, ci))); break;
                    case "vn": if (a.Length >= 4) vn.Add(new Vector3(-float.Parse(a[1], fs, ci), float.Parse(a[2], fs, ci), float.Parse(a[3], fs, ci))); break;
                    case "usemtl":
                        if (m.subStarts.Count == 0 || m.subStarts[m.subStarts.Count - 1] != m.indices.Count) m.subStarts.Add(m.indices.Count);
                        break;
                    case "bw":
                        if (a.Length >= 9)
                            bw.Add(new BoneWeight
                            {
                                boneIndex0 = int.Parse(a[1], ci), boneIndex1 = int.Parse(a[2], ci), boneIndex2 = int.Parse(a[3], ci), boneIndex3 = int.Parse(a[4], ci),
                                weight0 = float.Parse(a[5], fs, ci), weight1 = float.Parse(a[6], fs, ci), weight2 = float.Parse(a[7], fs, ci), weight3 = float.Parse(a[8], fs, ci)
                            });
                        break;
                    case "bp":
                        if (a.Length >= 17)
                        {
                            var mx = new Matrix4x4();
                            for (int k = 0; k < 16; k++) mx[k / 4, k % 4] = float.Parse(a[k + 1], fs, ci);
                            m.bindposes.Add(mx);
                        }
                        break;
                    case "f":
                        face.Clear();
                        for (int i = 1; i < a.Length; i++)
                        {
                            int idx;
                            if (!map.TryGetValue(a[i], out idx))
                            {
                                var c = a[i].Split('/');
                                int pi = Fix(int.Parse(c[0], ci), v.Count);
                                int ti = c.Length > 1 && c[1].Length > 0 ? Fix(int.Parse(c[1], ci), vt.Count) : -1;
                                int ni = c.Length > 2 && c[2].Length > 0 ? Fix(int.Parse(c[2], ci), vn.Count) : -1;
                                idx = m.positions.Count;
                                m.positions.Add(v[pi]);
                                if (ti >= 0 && ti < vt.Count) m.uvs.Add(vt[ti]);
                                if (ni >= 0 && ni < vn.Count) m.normals.Add(vn[ni]);
                                if (pi < bw.Count) m.weights.Add(bw[pi]);
                                map[a[i]] = idx;
                            }
                            face.Add(idx);
                        }
                        for (int i = 1; i + 1 < face.Count; i++) { m.indices.Add(face[0]); m.indices.Add(face[i + 1]); m.indices.Add(face[i]); }  // reversed for Unity
                        break;
                }
            }
            if (m.uvs.Count != m.positions.Count) m.uvs.Clear();
            if (m.normals.Count != m.positions.Count) m.normals.Clear();
            if (m.weights.Count != m.positions.Count) m.weights.Clear();
            if (m.subStarts.Count > 0 && m.subStarts[0] != 0) m.subStarts.Insert(0, 0);
            return m;
        }

        static int Fix(int i, int count) { return i < 0 ? count + i : i - 1; }
    }
}
