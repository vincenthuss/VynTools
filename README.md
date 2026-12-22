# VynTools

Small Windows tools for gaming. Each kind of tool has its own folder.

| Folder | Tool | What it does |
|---|---|---|
| `Recolor` | [Huewake](Recolor/Huewake) | Changes your screen colors for games: saturation, light, tone and night light, with presets that can switch by themselves when a game opens |

## Download

[![Download Huewake](images/download-huewake.svg)](https://github.com/vincenthuss/VynTools/releases/download/huewake-v1.1/Huewake.zip)

Version 1.1, for 64-bit Windows. There is no installer and nothing else to install.

1. Click the yellow button above. `Huewake.zip` lands in your Downloads folder.
2. Right-click the zip, choose **Extract All**, then **Extract**. Don't start the app from inside the zip.
3. Move the extracted `Huewake` folder to a place where it can stay, because Huewake starts with Windows from there.
4. Open the folder and double-click **Huewake.exe**. Leave the `files` folder next to it, the app needs it.
5. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**. It appears because the app is not signed.

The green **Code** button only downloads the source code, not the app.

**Updating from an older version?** Close Huewake from the icon next to the clock (right-click, **Quit**), then extract the new zip over the old folder and replace the files. Your presets stay.

**Moved the folder later?** Start Huewake once from the new place.

**Remove it:** untick "Start minimized when my PC starts", close Huewake from the icon next to the clock, then delete the folder.
## Building
Needs Windows (64-bit) and the .NET 11 SDK.

    cd Recolor/Huewake
    dotnet publish -c Release --no-self-contained -o app

Then start `app\Huewake.exe`.

## Credits
Icons: [Phosphor Icons](https://phosphoricons.com), MIT license.
