# Griffin's ATT Mod Pack

Seven MelonLoader mods for **A Township Tale** (PC VR), packed for Griffin's server.

| Mod | What it does | Keys |
| --- | --- | --- |
| **Township Textures** | A texture pack folder, with a Minecraft-style pack menu. Works with ATT texture packs and Minecraft resource packs, including the ground. | **Home** pack menu · **PageUp** next pack · **F6** save textures · **End** report |
| **Township Glow** | Better lighting: bloom, colour grading, ambient occlusion and softer sun shadows. | **F7** on/off · **F8** strength |
| **Township Tuner** | Performance presets for smoother frame rates. | **F11** next preset |
| **Holiday Hats** | Gives creatures the game's own Christmas hat. | **PageDown** on/off |
| **Hearthscreen** 0.4.0 | An in-game TV that shows a web page. Everyone on the server sees the same page. | |
| **Emberwyrm** 0.4.8 | A hostile fire dragon that guards its lair and attacks players it can see. | |
| **Township Armory** 0.2.1 | Guns you craft at the workbench, in stages. | |

Textures, Glow, Tuner and Holiday Hats only change your own game. Hearthscreen, Emberwyrm and Township Armory are multiplayer mods: the server needs them too, and every player needs the same version.

## Get it (players)

You need MelonLoader and [Cheetos Mod Manager](https://github.com/Cheeto35/CheetosModManager) in the Tavern launcher.

1. In Mod Manager, open **Modpacks** and add a pack from this link:

   ```
   https://raw.githubusercontent.com/griffincoo9/att-modpack/main/manifest.json
   ```

   Or choose **Join a server's pack…** and type the server's address, or just join the server: Mod Manager asks to set the pack up.
2. Start the game. Mod Manager puts these mods in `Mods` only while you play on this server.

Or install by hand: download the `.dll` files from the [`mods`](mods) folder and put them in `A Township Tale\Mods`.

## Texture packs

Township Textures starts with no packs. Put packs in `A Township Tale\UserData\TexturePacks`: a folder of `.png` files, or a Minecraft resource pack `.zip`. Then press **Home** in game to choose them. New packs show up while the game runs.

## Build

Township Textures, Glow, Tuner and Holiday Hats are one C# file each in `src`. Build it against the game's `A Township Tale_Data\Managed` DLLs and `MelonLoader\net35\MelonLoader.dll` (net35, Unity 2020.3).

## Server pack links

Updating a mod? Replace its file in `mods`, then run `python tools/make_manifest.py` so the one-link pack's checksums match.

For the server launcher's **Server pack** tab (Mod Manager → Server pack → add a direct `.dll` link):

```
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipTextures.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipGlow.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipTuner.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/HolidayHats.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/Hearthscreen.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/Emberwyrm.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipArmory.dll
```

## Credits

- **Emberwyrm**: the dragon model is "fire dragon" by [chengzijieczj](https://sketchfab.com/chengzijieczj) ([Sketchfab](https://sketchfab.com/3d-models/fire-dragon-cf745691e2734c94b7f416232c3d6955)), licensed [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/). Simplified, repainted in ATT's style and animated in code.
- **Township Armory**: 39 of the guns use "Low poly Colored Liberator gun pack" by blaze71643 ([Sketchfab](https://sketchfab.com/3d-models/low-poly-colored-liberator-gun-pack-7cb8f0f9f3834d4fa071ce9b9070b055)), licensed [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/). Scaled, re-oriented, split into workbench stages and renamed. Five guns are original.

Full credit files are in [`credits`](credits).
