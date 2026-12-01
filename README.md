# Landmark Tracker for Moon Sweepers

A BepInEx mod that lists every flag and space mission site you have not unlocked yet and guides you to the one you pick.

## Features

- **F6** opens a list of all flags and space mission sites you have not unlocked yet, sorted from nearest to farthest. Unlocked ones are left out.
- Click a row to track that target:
  - a soft glow (gold for a flag, light blue for a site) appears above it and slowly "breathes", without flashing;
  - its name and distance are shown on screen;
  - when it is off screen, an arrow on the screen edge shows which way to turn.
- Tracking stops by itself once you unlock the target.
- **F7** (or the "Arrêter" button in the list) stops tracking.
- The mouse wheel scrolls the list. The Tous / Drapeaux / Sites buttons filter it (all / flags / sites).

The in-game interface is in French.

## Release contents

```
BepInEx/plugins/LandmarkTracker/LandmarkTracker.dll   (the mod)
```

## Important before you start

Moon Sweepers is a recent Unity 6 game. **BepInEx alone does not work with it**: you **must** also install the Moon Sweepers Patcher. Without it, no BepInEx mod loads, this one included.

Tested working setup:

- BepInEx 6.0.0-be.793 (Unity.IL2CPP win-x64), installed by Vortex
- Moon Sweepers Patcher v1.0.2 (Nexus Mods)

## Installation

### Step 1: install BepInEx and the patcher with Vortex

1. Open Vortex and select Moon Sweepers (Games > search "Moon Sweepers" > Manage).
2. Go to the patcher's Nexus page: <https://www.nexusmods.com/moonsweepers/mods/9>
   and click "Mod Manager Download" (or "Vortex").
3. In Vortex, "Mods" tab: the patcher shows up. Click "Install", then "Enable" if it is not enabled yet. Vortex also offers to install BepInEx if it is missing: accept.
4. Click "Deploy" at the top if Vortex asks for it.

Check: in the game folder (see step 2 to find it), these must exist:

- `winhttp.dll`
- `BepInEx\core\`
- `BepInEx\patchers\MoonSweepers.ModEngine\MoonSweepers.ModEngine.dll`

### Step 2: find the game folder

In Steam: right-click Moon Sweepers > Manage > Browse local files. A window opens on the game folder, the one containing `MoonSweepers.exe`. Usually:

```
C:\Program Files (x86)\Steam\steamapps\common\Moon Sweepers
```

### Step 3: launch the game once (required)

1. Launch Moon Sweepers from Steam (or Vortex).
2. The first start takes longer (about a minute) while the patcher prepares files. This is normal; do not close the game.
3. Wait for the main menu, then quit the game.

Check: the `BepInEx\interop` folder must now exist in the game folder (it holds about a hundred `.dll` files). If it does not, step 1 is not right: go over it again.

### Step 4: install Landmark Tracker

**Recommended method (by hand, the safest):**

1. Close the game.
2. Open the release zip and copy the `BepInEx` folder inside it.
3. Paste it into the game folder (from step 2). When Windows asks whether to merge the folders, answer Yes. It may ask for administrator permission: accept.
4. Check that this file exists:
   ```
   <game folder>\BepInEx\plugins\LandmarkTracker\LandmarkTracker.dll
   ```

Be careful not to create a doubled folder such as `BepInEx\BepInEx\plugins\...` or `BepInEx\plugins\BepInEx\...`: the mod would not be found.

A file added by hand does not bother Vortex: Vortex only touches the files it installed itself.

**Vortex method (if you prefer):**

1. In Vortex, "Mods" tab, drag the zip onto the "Drop File" area at the bottom (or use "Install From File").
2. Install and enable the mod, then click "Deploy".
3. **Then check** that the file landed at this exact location:
   ```
   <game folder>\BepInEx\plugins\LandmarkTracker\LandmarkTracker.dll
   ```
   If Vortex put it somewhere else, uninstall it from Vortex and use the method by hand.

### Step 5: use the mod

1. Launch the game and enter a game session (not just the menu).
2. Press **F6**: the list opens and the mouse cursor shows.
3. Click a flag or a site to track it.
4. Press **F6** again to close the list and play.
5. **F7** stops tracking.

Optional setting: the glow strength is set in `BepInEx\config\moonsweepers.landmarktracker.cfg`, line `GlowStrength` (1.0 by default, 0.5 = fainter, 2.0 = stronger). This file appears after the first launch with the mod.

## Troubleshooting

The BepInEx log is at `<game folder>\BepInEx\LogOutput.log`. Open it with Notepad.

| What you see | Meaning |
|---|---|
| The line `Landmark Tracker loaded` is there | The mod is loaded. |
| The line `Landmark Tracker loaded` is missing | The `.dll` is in the wrong place (see step 4). |
| `Unsupported metadata version found! We support 23-106, got 108`, with nothing from the patcher after it | The patcher is not installed or not enabled (see step 1). |
| F6 shows "Monde lunaire pas encore chargé" | You are in a menu. Enter a game session. |
| F6 shows nothing at all | Open an issue and attach `LogOutput.log`. |

After a game update, you may need to delete the `BepInEx\interop` folder and launch the game once more (as in step 3). If an update breaks the patcher, you will have to wait for a new patcher version on Nexus.

## Good to know

- The mod only acts on your own screen: it changes neither your save nor the game files.
- In multiplayer, each player only sees the glow if they have the mod themselves. Use it solo or with friends who agree.
- To uninstall: delete the `BepInEx\plugins\LandmarkTracker` folder.

## Building from source

Requirements:

- .NET 8 SDK (`winget install Microsoft.DotNet.SDK.8`)
- Moon Sweepers with BepInEx and the patcher installed, and the game launched once so that `BepInEx\interop` exists (steps 1 to 3)

The project references the DLLs in the game's `BepInEx\core` and `BepInEx\interop` folders. If the game is not installed at the default Steam location, change `<GameDir>` in `LandmarkTracker.csproj`.

```powershell
dotnet build LandmarkTracker -c Release
```

The output is `LandmarkTracker\bin\Release\net6.0\LandmarkTracker.dll`.

Notes for contributors:

- The game build strips most of Unity's IMGUI (only `GUI.Label` and `GUI.DrawTexture` remain) and the `Object.FindFirstObjectByType(Type)` overload. The UI is drawn from labels and textures only, with clicks hit-tested by hand through the Input System, and the world is captured through a Harmony postfix on `MoonWorld.Update`.
- The game uses the new Input System; legacy `UnityEngine.Input` is not used.
