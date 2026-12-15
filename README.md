# Geareo Mod Loader

Download **GeareoModLoader-Setup.exe** from [Releases](https://github.com/NyxefTheRealOne/Geareo_Modding/releases). Close Geareo, run setup, and select the folder containing `geareo.exe`. On a fresh Windows installation, setup downloads BepInEx 6 for Unity IL2CPP.

Open **Mods → Mod repo** on the title screen to install a mod. Enable it under **Installed**, then restart Geareo. [Python Circuits](GeareoModLoader/PythonCircuits) adds Python scripting and Stepper Motors. To install a local package, put its folder inside `Mods` beside `geareo.exe` and choose **Refresh**.

The loader checks GitHub Releases on the title screen. When a newer installer is available, choose **Update** to download it and close Geareo for installation.

## Build from source

Run Geareo with BepInEx 6 for Windows x64 Unity IL2CPP to generate the game references. With the .NET 6 targeting pack installed, run `dotnet build GeareoModLoader/GeareoModLoader.csproj -c Release -p:BepInExRoot="<absolute path to BepInEx>"`. Close Geareo before copying the DLL to `BepInEx/plugins/GeareoModLoader`. The loader and Python Circuits target Geareo 0.12.0.

The setup source is in `GeareoModLoader/Installer/Setup.cs`. Compile it as a .NET Framework 4.8 Windows executable, reference `System.Windows.Forms`, `System.IO.Compression`, and `System.IO.Compression.FileSystem`, and embed the built loader DLL as a resource named `Loader`.

## Make a mod

Reference the loader DLL and implement `IGeareoMod.Load(ModContext context)`. Put the compiled DLL, runtime dependencies, and a `mod.json` manifest in the package folder. Include a landscape `cover.png` (up to 1 MiB) for the in-game list. See the [catalog guide](mods) for publication.

### Manifest and API

| Field | Meaning |
| --- | --- |
| `apiVersion` | `1`. |
| `id` | Unique, stable lowercase ID, such as `author.mod-name`. Saved preferences and data use this ID. |
| `name`, `version`, `description` | Name and version are required. The description is optional. |
| `creator` | Display name of the creator. Required for catalog entries. |
| `assembly` | Entry DLL filename in the package folder. |
| `entryType` | Fully qualified name of a concrete `IGeareoMod` with a public parameterless constructor. |
| `priority` | Default priority from −999 to 999. The player can override it. Optional, defaults to 0. |
| `exclusiveClaims` | Optional list of resource keys that this mod needs to own exclusively. |

`context.Patch` accepts a game method and standard Harmony patch methods with loader-controlled ordering. Use `context.Harmony` for direct Harmony operations, including `PatchAll` with attributes and custom patch ordering. Mods can reference Unity, the generated Geareo assemblies, Il2CppInterop, and other libraries directly. Add references to the project's `.csproj` and put private managed dependencies beside the entry DLL. Native DLLs can go there or in `runtimes/win-x64/native`. The loader shares the game's interop assemblies and BepInEx libraries with each mod. Its startup entry point runs on the game thread during BepInEx initialization. Hook a scene or game method for work that needs Unity objects to exist. Build each mod with its own entry DLL so Harmony can identify its patch methods.

`context.Directory` is the package folder. Store per-mod settings and user data in `context.DataDirectory` under `BepInEx/config/GeareoMods/<id>`. When mod startup throws, the loader removes that mod's Harmony patches and calls any cleanup registered with `context.OnLoadFailure` in reverse order. Use this for startup side effects such as subscriptions or files you create. Use mod DLLs from authors you trust.

### Priority and conflicts

- Mods start in descending priority. Equal priorities use ascending mod ID.
- For a method shared through `context.Patch`, the highest-ranked prefix runs first. The highest-ranked postfix runs last, so it gets the final say when compatible patches write the same result. Transpilers and finalizers use the same ordering as postfixes. Harmony's normal skip and execution rules apply.
- For incompatible replacements, declare the same exclusive key, such as `geareo:main-menu.layout`, in each package's `exclusiveClaims`. The first successfully loaded package owns the key. A lower-ranked package that claims the same key is skipped as a whole, and the menu names the winning mod. A failed package leaves its claims available to other packages.
- Direct Harmony calls keep their own ordering rules. Changes made through arbitrary code, standalone plugins, and native hooks need coordination by their authors, such as an agreed exclusive claim for managed packages.
