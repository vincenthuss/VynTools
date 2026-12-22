# VynTools

Small Windows tools for gaming. Each kind of tool has its own folder.

| Folder | Tool | What it does |
|---|---|---|
| `Recolor` | [Huewake](Recolor/Huewake) | Changes your screen colors for games: saturation, light, tone and night light, with presets that can switch by themselves when a game opens |

## Building
Needs Windows (64-bit) and the .NET 11 SDK.

    cd Recolor/Huewake
    dotnet publish -c Release --no-self-contained -o app

Then start `app\Huewake.exe`.

## Credits
Icons: [Phosphor Icons](https://phosphoricons.com), MIT license.
