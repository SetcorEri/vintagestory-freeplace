# Free Place

[简体中文](README.md)

Adjust the position and rotation of items on display in Vintage Story. Shift one knife along a tool rack, or line up a row of books by copying the pose from the first book to the others.

## Installation

Place `freeplace-<version>.zip` in the `Mods/` folder of your **game data directory** and restart the game. Keep the ZIP intact. In multiplayer, install the mod on both the server and the players’ clients so the server can save adjustments. The mod has no third-party mod dependencies.

The project targets Vintage Story 1.22 and 1.23 and has been compiled against the game assemblies from 1.22.7 and 1.23.0-pre.2.

## Adjusting an item

1. Aim at an item on a tool rack, in ground storage, in a display case, on a scroll rack or on a bookshelf. Press the default hotkey `[` or hold `Ctrl` and right-click to open the dialog.
2. Use `X`, `Y` and `Z` on the left to move the item in blocks. Use `RX`, `RY` and `RZ` on the right to rotate it around its center in degrees. Click `-` or `+` for one step. Hold a button for about 320 ms to repeat a step about every 40 ms.
3. To reuse a pose, click **Copy pose**, close the dialog, then open it for another item and click **Paste pose**. The server keeps a temporary clipboard for each player.
4. Click **Reset** to clear all six values for the item in its current display type.

The dialog selects a slot when it opens. The values are saved on the item stack in that slot, separately for each display type. Removing the mod leaves the items in their slots and restores their usual appearance. Reinstalling the mod makes it read the saved poses again.

Adjusting, copying, pasting and resetting require the display to be within reach in your current dimension. You must also have permission to use the block. The server checks each action, including after you move away or lose access to a claim.

## Configuration and commands

On first launch, the client creates `ModConfig/freeplace-client.json` in the game data directory. Restart the game after editing it.

```json
{
  "Hotkey": "BracketLeft",
  "MoveStep": 0.02,
  "RotStep": 1.0
}
```

| Setting | Purpose |
| --- | --- |
| `Hotkey` | The `GlKeys` name for opening the dialog, such as `BracketLeft`, `BracketRight` or `J`. The client migrates the old `H` setting to `BracketLeft` at startup. |
| `MoveStep` | Distance per step in blocks. Defaults to `0.02`. Custom values must exceed `0.0005`. |
| `RotStep` | Rotation per step in degrees. Defaults to `1`. Custom values must exceed `0.0005`. |

| Command | Action |
| --- | --- |
| `/freeplace` | Show the mod version and status. |
| `/freeplace ui` | Open the adjustment dialog for the item under the crosshair. |
| `/freeplace reset` | Restore that item’s default position and rotation for its current display type. |

## Known limitations

- The `Stacking` layout in ground storage uses a separate rendering path and does not support per-item adjustments.
- When any item in a ground storage block reaches 500 °C, the game switches renderers. Adjustments stay hidden for that block while the hot-item renderer is active.
- Cooking pots use a separate block entity and cannot be adjusted with this mod.

## Building from source

Use a .NET SDK that supports `net10.0` (such as the .NET 10 SDK) and the DLLs from a game installation. Run these PowerShell commands from the repository root, substituting your local game path.

```powershell
$gameDir = 'C:\Games\VintageStory'
dotnet build FreePlace.csproj -c Release "-p:GameDir=$gameDir"
```

The build produces `bin/Release/FreePlace.dll`. To create an installable ZIP with the language files, run the packaging script. It builds the mod and writes `dist/freeplace-<version>.zip`.

```powershell
.\build.ps1 -GameDir $gameDir
```

To install the package as well, append `-Install -DataDir 'C:\Games\VintageStoryData'`. The script verifies the new package in the destination `Mods/` folder and installs it before removing other Free Place releases. It checks each filename against the version and mod ID in the archive. Renamed backups are preserved. Installation stops if another mod occupies the destination filename.

This project is developed with AI assistance and released under the MIT license. [Changelog](CHANGELOG.md) · [License](LICENSE)
