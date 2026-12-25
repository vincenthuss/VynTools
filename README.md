# VynTools

Small Windows tools for gaming. Each kind of tool has its own folder.

| Folder | Tool | What it does |
|---|---|---|
| `Recolor` | [Huewake](Recolor/Huewake) | Changes your screen colors for games: saturation, light, tone and night light, with presets that can switch by themselves when a game opens |
| `Macro` | [Chainwake](Macro/Chainwake) | Runs programs and scripts one after another as a chain, with presets and a shortcut to start and stop it |

## Download

### Huewake

**[See before and after, and get presets](https://vincenthuss.github.io/VynTools/)**

[![Download Huewake](images/download-huewake.svg)](https://github.com/vincenthuss/VynTools/releases/download/huewake-v1.5/Huewake.zip)

Version 1.5, for 64-bit Windows. There is no installer and nothing else to install.

1. Click the yellow button above. `Huewake.zip` lands in your Downloads folder.
2. Right-click the zip, choose **Extract All**, then **Extract**. Don't start the app from inside the zip.
3. Move the extracted `Huewake` folder to a place where it can stay, because Huewake starts with Windows from there.
4. Open the folder and double-click **Huewake.exe**. Leave the `files` folder next to it, the app needs it.
5. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**. It appears because the app is not signed.

The green **Code** button only downloads the source code, not the app.

**Updating from an older version?** Close Huewake from the icon next to the clock (right-click, **Quit**), then extract the new zip over the old folder and replace the files. Your presets stay.

**Moved the folder later?** Start Huewake once from the new place.

**Remove it:** untick "Start minimized when my PC starts", close Huewake from the icon next to the clock, then delete the folder.

### Chainwake

[![Download Chainwake](images/download-chainwake.svg)](https://github.com/vincenthuss/VynTools/releases/download/chainwake-v1.2/Chainwake.zip)

Version 1.2, for 64-bit Windows. There is no installer and nothing else to install.

1. Click the green button above. `Chainwake.zip` lands in your Downloads folder.
2. Right-click the zip, choose **Extract All**, then **Extract**. Don't start the app from inside the zip.
3. Move the extracted `Chainwake` folder to a place where it can stay. Your presets are saved in it.
4. Open the folder and double-click **Chainwake.exe**. Leave the `files` folder next to it, the app needs it.
5. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**. It appears because the app is not signed.

The green **Code** button only downloads the source code, not the app.

**How to use it:** drop files into the window, put them in order and click **Run chain**. For each step you choose when the next one starts: when it closes, right away, or after some seconds. Save the chain as a preset to use it again.

**Bat files with a `scripts` folder next to them** show what is in that folder. Scripts you drop there are copied into it and numbered. A `tools` folder is shown too if the bat file uses it. Tools and their files are copied into it and keep their names. The bat file itself has to run them.

**Bat files with a menu:** click **Open** next to a bat file, then **Run**. You see the files it uses, and its menu and questions become buttons. **Run all in order** runs all ticked steps of the menu one after another and waits for you only when a step asks something. **Cancel** stops it.

**Remove it:** close Chainwake, then delete the folder.

## Building
Needs Windows (64-bit) and the .NET 11 SDK.

    cd Recolor/Huewake
    dotnet publish -c Release --no-self-contained -o app

Then start `app\Huewake.exe`. Chainwake is built the same way in `Macro/Chainwake`.

## Credits
Icons: [Phosphor Icons](https://phosphoricons.com), MIT license.
