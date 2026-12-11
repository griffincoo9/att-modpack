# Griffin's ATT Mod Pack

Four MelonLoader mods for **A Township Tale** (PC VR), packed for Griffin's server. Everything here runs on your own PC only: it changes how the game looks and runs for you, not the server or other players.

| Mod | What it does | Keys |
| --- | --- | --- |
| **Township Textures** | A texture pack folder, with a Minecraft-style pack menu. Works with ATT texture packs and Minecraft resource packs, including the ground. | **Home** pack menu · **PageUp** next pack · **F6** save textures · **End** report |
| **Township Glow** | Better lighting: bloom, colour grading, ambient occlusion and softer sun shadows. | **F7** on/off · **F8** strength |
| **Township Tuner** | Performance presets for smoother frame rates. | **F11** next preset |
| **Holiday Hats** | Gives creatures the game's own Christmas hat. | **PageDown** on/off |

## Get it (players)

You need MelonLoader and [Cheetos Mod Manager](https://github.com/Cheeto35/CheetosModManager) in the Tavern launcher.

1. In Mod Manager, open **Modpacks** and choose **Join a server's pack…**, then type the server's address. Or just join the server: Mod Manager asks to set the pack up.
2. Start the game. Mod Manager puts these mods in `Mods` only while you play on this server.

Or install by hand: download the `.dll` files from the [`mods`](mods) folder and put them in `A Township Tale\Mods`.

## Texture packs

Township Textures starts with no packs. Put packs in `A Township Tale\UserData\TexturePacks`: a folder of `.png` files, or a Minecraft resource pack `.zip`. Then press **Home** in game to choose them. New packs show up while the game runs.

## Build

Each mod is one C# file in `src`. Build it against the game's `A Township Tale_Data\Managed` DLLs and `MelonLoader\net35\MelonLoader.dll` (net35, Unity 2020.3).

## Server pack links

For the server launcher's **Server pack** tab (Mod Manager → Server pack → add a direct `.dll` link):

```
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipTextures.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipGlow.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipTuner.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/HolidayHats.dll
```
