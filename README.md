# VynTools

Small Windows tools for gaming. Each kind of tool has its own folder.

| Folder | Tool | What it does |
|---|---|---|
| `Recolor` | [Huewake](Recolor/Huewake) | Changes your screen colors for games: saturation, light, tone and night light, with presets that can switch by themselves when a game opens |

## Download

[![Download Huewake](images/download-huewake.svg)](https://github.com/vincenthuss/VynTools/releases/download/huewake-v1.0/Huewake.zip)

Version 1.0, for 64-bit Windows. Nothing else to install.

1. Unzip the file.
2. Start `Huewake.exe` in the `Huewake` folder.
3. If Windows shows "Windows protected your PC", click "More info", then "Run anyway". It appears because the app is not signed.

## Building
Needs Windows (64-bit) and the .NET 11 SDK.

    cd Recolor/Huewake
    dotnet publish -c Release --no-self-contained -o app

Then start `app\Huewake.exe`.

## Credits
Icons: [Phosphor Icons](https://phosphoricons.com), MIT license.
