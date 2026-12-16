# Griffin's ATT Mod Pack

Thirteen MelonLoader mods for **A Township Tale** (PC VR), packed for Griffin's server.

| Mod | What it does | Keys |
| --- | --- | --- |
| **Township Textures** | A texture pack folder, with a **Textures** app in the **Mods** bubble on the in-game tablet wheel. Works with ATT texture packs and Minecraft resource packs, including the ground. | **Home** opens the app · **PageUp** next pack · **F6** save textures · **End** report |
| **Township Glow** | Better lighting: bloom, colour grading, ambient occlusion and softer sun shadows. | **F7** on/off · **F8** strength |
| **Township Tuner** | Performance presets for smoother frame rates. | **F11** next preset |
| **Township Lag Fix** | Fixes lag in the game and in other mods (fewer world searches, cheaper far lamps and water), plus a lag finder that writes a report of what's slow. | **Scroll Lock** lag finder |
| **Township Jump** | Jump with the right **A** button; keep holding **A** to glide down like a Spriggull, or press **A** again in the air for a backflip. Turn each on or off in the **Mods** bubble on your tablet wheel. | |
| **Township View Distance** | See further: pick Normal / Far / Very far / Max from **View** in the **Mods** bubble on your tablet wheel. On the server it also lets players see each other from much further away. | |
| **Cave Ore Veins** | In caves, ore shows as glowing veins in the walls instead of loose boulders. Hit a vein with a pickaxe and ore breaks off it. Ore outside caves is unchanged. **The server needs it too.** | |
| **Holiday Hats** | Gives creatures the game's own Christmas hat. | **PageDown** on/off |
| **Hearthscreen** 0.4.0 | An in-game TV that shows a web page. Everyone on the server sees the same page. | |
| **Emberwyrm** 0.4.8 | A hostile fire dragon that guards its lair and attacks players it can see. | |
| **Township Hunts** 2.1.0 | A hunt board in town. Grab a notice off the board and follow the ember to a monster: three new beasts of its own (**Bramblehorn**, **Shalecrawler**, **Gloomstalker**) or the Emberwyrm. Slay it together, then strike its remains with a blade to carve game materials. Also adds the **Hingeblade**, a two-handed weapon with two forms: tap the trigger to flip it between axe and blade; axe hits store Heat in its vial, blade hits spend it for harder strikes, and holding the trigger in blade form sets off a Heat Burst. `spawn <player> Hingeblade` · a second switching weapon, the **Twinedge**: `spawn <player> Twinedge` · **bow skills** for every bow: hold a full draw to charge (the arrow tip glows, three stages), let go at stage 2 or 3 for a fan of arrows, aim a full charge high to call a rain of arrows where it lands, and nock again quickly after a full shot to start the next draw charged · board: `hunts setboard <player>` | |
| **Township Hermit** 1.2.0 | A grumpy old Hermit guards his house and his strongbox. He does his chores, sees you if you're in front of him (crouch to stay hidden), hears you running and things you throw, opens and shuts his doors, and chases you. Lose him and he searches where he last saw you, checking the spots where he's caught people before. If he grabs you, he throws you out of his house. A hard hit or something thrown hard stuns him for a few seconds. Stand by the strongbox for a few seconds without him after you to raid it for gold. Set up: `hermit home <player>`, then `hermit point <player>` in each room and doorway, `hermit chore <player> sweep` (sweep / tinker / window / read / warm), `hermit chest <player>`, `hermit exit <player>`; `hermit marks on` shows them. Custom look: put a `.glb` in `UserData\TownshipHermit` and set `CustomModel` in MelonPreferences (only your own game shows it); its own skeleton and animations play, picked for idle, walk, run, search, chase, grab, stunned and chores. Gameplay based on NeighborLab (Bonelab). | |
| **Township Armory** 0.2.1 | Guns you craft at the workbench, in stages. | |

Textures, Glow, Tuner, Lag Fix, Jump and Holiday Hats only change your own game. View Distance works in your own game, and also on the server for seeing players further away. Cave Ore Veins must be on the server and every player's game. Hearthscreen, Emberwyrm, Township Hunts, Township Hermit and Township Armory are multiplayer mods: the server needs them too, and every player needs the same version.

## Get it (players)

You need MelonLoader and [Cheetos Mod Manager](https://github.com/Cheeto35/CheetosModManager) in the Tavern launcher.

1. In Mod Manager, open **Modpacks** and add a pack from this link:

   ```
   https://raw.githubusercontent.com/griffincoo9/att-modpack/main/manifest.json
   ```

   Or choose **Join a server's pack…** and type the server's address, or just join the server: Mod Manager asks to set the pack up.
2. Start the game. Mod Manager puts these mods in `Mods` only while you play on this server.

Or install by hand: download the `.dll` files from the [`mods`](mods) folder and put them in `A Township Tale\Mods`.

All the tablet buttons (Textures, Jump, Backflip, View) sit together in one **Mods** bubble on the tablet wheel. They use **TabletUILib**, which isn't included here. Without it the mods still work, just without their tablet buttons.

## Texture packs

Township Textures starts with no packs. Put packs in `A Township Tale\UserData\TexturePacks`: a folder of `.png` files, or a Minecraft resource pack `.zip`. Then open the **Textures** app on your tablet (or press **Home**) to choose them. New packs show up while the game runs.

## Build

Township Textures, Glow, Tuner, Lag Fix, Jump, View Distance, Cave Ore Veins and Holiday Hats are one C# file each in `src` (Township Hunts and Township Hermit are small projects in `src/TownshipHunts` and `src/TownshipHermit`) (Textures and Lag Fix also use `src/Shared/GameMessage.cs`; the tablet mods also reference `TabletUILib.dll`). Build it against the game's `A Township Tale_Data\Managed` DLLs and `MelonLoader\net35\MelonLoader.dll` (net35, Unity 2020.3).

## Server pack links

Updating a mod? Replace its file in `mods`, then run `python tools/make_manifest.py` so the one-link pack's checksums match.

For the server launcher's **Server pack** tab (Mod Manager → Server pack → add a direct `.dll` link):

```
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipTextures.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipGlow.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipTuner.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/LagFix.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipJump.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipView.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/CaveOreVeins.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/HolidayHats.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/Hearthscreen.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/Emberwyrm.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipHunts.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipHermit.dll
https://raw.githubusercontent.com/griffincoo9/att-modpack/main/mods/TownshipArmory.dll
```

## Credits

- **Emberwyrm**: the dragon model is "fire dragon" by [chengzijieczj](https://sketchfab.com/chengzijieczj) ([Sketchfab](https://sketchfab.com/3d-models/fire-dragon-cf745691e2734c94b7f416232c3d6955)), licensed [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/). Simplified, repainted in ATT's style and animated in code.
- **Township Hunts**: the Hingeblade model is "Switch Axe" by [KarlamArt3D](https://sketchfab.com/KarlamArt3D) ([Sketchfab](https://sketchfab.com/3d-models/switch-axe-0db6c00fba394005ae58fa4a33f21a10)), licensed [CC BY-NC 4.0](http://creativecommons.org/licenses/by-nc/4.0/). Converted and re-oriented; its own transform animation plays when it switches forms.
- **Township Hunts**: the Twinedge model is "Infected creature Switch Axe" by [Xuan_0408](https://sketchfab.com/Xuan_0408) ([Sketchfab](https://sketchfab.com/3d-models/infected-creature-switch-axe-9ef60c298dc449179660a4a792a18f37)), licensed [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/). Converted, re-oriented, textures packed into one, its own switching animation used.
- **Township Armory**: 39 of the guns use "Low poly Colored Liberator gun pack" by blaze71643 ([Sketchfab](https://sketchfab.com/3d-models/low-poly-colored-liberator-gun-pack-7cb8f0f9f3834d4fa071ce9b9070b055)), licensed [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/). Scaled, re-oriented, split into workbench stages and renamed. Five guns are original.

Full credit files are in [`credits`](credits).
