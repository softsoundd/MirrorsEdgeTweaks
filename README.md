# Mirror's Edge Tweaks

A tool for modding, tweaking settings and providing game fixes for Mirror's Edge.

![Version](https://img.shields.io/badge/version-5.0.0-blue.svg)
![.NET](https://img.shields.io/badge/.NET-10.0-purple.svg)
![Platform](https://img.shields.io/badge/platform-Windows-lightgrey.svg)
![License](https://img.shields.io/badge/license-GPL--3.0-green.svg)

<img width="1280" height="720" alt="MET" src="https://github.com/user-attachments/assets/3c072b76-7266-4468-bda7-922386558c7c" />

&nbsp;

[![Ko-fi](https://img.shields.io/badge/support_me_on_ko--fi-F16061?style=for-the-badge&logo=kofi&logoColor=f5f5f5)](https://ko-fi.com/softsoundd)

If you like what I do and would like to support my work, please consider visiting my Ko-fi page.

## Features

**Game Tweaks**

- Developer console unlocker
- TdGame version selector
- Tweaks Scripts (custom UnrealScript package including cheats and trainer functions, Softimer, etc.)
- Command line argument unlocker
- Unlocked configs patch (a persistent alternative to [MEMLA](https://github.com/btbd/memla))
- Game language switcher
- OpenAL Soft audio upgrader + bespoke UE3 HRTF support
- Modding/developer-friendly patches (restored logging, multi-instance launching)

**Graphics Tweaks**

- Persistent FOV with additional viewmodel and input fixes
- Unlocked aspect ratios with HOR+/VERT+ scaling
- High-res UI fix for resolutions greater than 1080p
- Z-fighting fix (distant texture flickering removed)
- Highly configurable graphics settings
- DLSS, DLAA, XeSS and AMD FSR upscaling, DLSS and AMD FSR frame generation, NVIDIA Reflex, and HDR support
- PhysX SSE2 upgrade (PhysX 2.8.4 runtime with faster CPU physics, Alt+Tab freeze fix and framerate-independent cloth)
- Post-processing fixes ([Faithful Luma](https://softsoundd.github.io/posts/faithful-luma-overview/))
- Cinematic Faith model upgrade

**Other Tweaks**

- Custom keybind manager + speedrun macros
- Xbox/PS3 gamepad button prompt swapper
- Uniform mouse sensitivity, cm/360° converter
- Various other QoL

For further information and guides, refer to the [wiki](https://github.com/softsoundd/MirrorsEdgeTweaks/wiki).

## Requirements

- **OS**: Windows 10 or later
- **.NET Runtime**: .NET 10.0 or later
- **Game**: Mirror's Edge (Steam, GOG, EA App/Xbox Game Pass for PC, Retail platforms). All versions supported (1.0.0.0 - 1.1.0.0 DLC)

## Setup

1. Download the latest release from the [Releases](../../releases) page
2. Extract the zip to a location of your choice
3. Run `Mirror's Edge Tweaks.exe`
4. Click **"Select Game Directory"** and navigate to your Mirror's Edge installation folder. Typical install locations:
   - Steam: `C:\Program Files (x86)\Steam\steamapps\common\mirrors edge`
   - GOG: `C:\Program Files (x86)\GOG Galaxy\Games\Mirror's Edge`
   - EA: `C:\Program Files\EA Games\Mirrors Edge`

## Building from Source

### Prerequisites
- .NET 10.0 SDK
- Visual Studio 2026 or later (optional)
- Windows 10/11

### Build Steps
```bash
# Clone the repository
git clone https://github.com/softsoundd/MirrorsEdgeTweaks.git
cd MirrorsEdgeTweaks

# Restore NuGet packages
dotnet restore

# Build the solution
dotnet build --configuration Release

# Run the tests
dotnet test --configuration Release

# The executable will be in: MirrorsEdgeTweaks/bin/Release/net10.0-windows/

# Publish the single-file release executable, Mirror's Edge Tweaks.exe
dotnet publish MirrorsEdgeTweaks/MirrorsEdgeTweaks.csproj -p:PublishProfile=FolderProfile

# The published executable will be in: MirrorsEdgeTweaks/bin/Release/net10.0-windows/publish/win-x64/
```

Note that a few tests need the game's files, though these are optional. To run them, point `METWEAKS_GAME_EXES` at a folder of unmodified `MirrorsEdge.exe` files from any supported version, `METWEAKS_TDGAME_PACKAGES` at a folder of unmodified `TdGame.u` files, and `METWEAKS_GAME_DIR` at a game install with unmodified character packages (which the cinematic Faith model tests copy). For example:

```powershell
$env:METWEAKS_GAME_EXES = "D:\Mirror's Edge executables"
$env:METWEAKS_TDGAME_PACKAGES = "D:\Mirror's Edge TdGame packages"
$env:METWEAKS_GAME_DIR = "C:\Program Files (x86)\Steam\steamapps\common\mirrors edge"
dotnet test --configuration Release --explicit only
```

## Acknowledgments

### Third party software / libraries
- **[MEMID](https://github.com/connorfrancey/MEMID)** by Connor Francey - Embedded binary identity (`.memid`) and patch metadata (`.memidx`) format
- **[UELib](https://github.com/EliotVU/Unreal-Library)** by Eliot van Uytfanghe (EliotVU) - Unreal Engine package reading
- **[LZO](http://www.oberhumer.com/opensource/lzo/)** by Markus F. X. J. Oberhumer - Unreal Engine package compression format which Tweaks reads with its own decoder
- **[OpenAL Soft](https://github.com/kcat/openal-soft)** by Chris Robinson (kcat) - Audio backend upgrade
- **[DXVK](https://github.com/doitsujin/dxvk)** by Philip Rebohle (doitsujin) - Provides the 32-bit float depth for the Z-fighting fix
- **[RTX Remix](https://github.com/NVIDIAGameWorks/dxvk-remix)** by NVIDIA, through the [dxvk-remix-mirrorsedge](https://github.com/softsoundd/dxvk-remix-mirrorsedge/tree/mirrors-edge-ngx) fork - Passes the game's rendering through to DLSS, frame generation, XeSS, AMD FSR, and is made HDR compatible
- **Mirror's Edge PhysX SSE2 Upgrade**, with the **NVIDIA PhysX SDK 2.8.4** runtime by NVIDIA - Runs the game on PhysX 2.8.4 for faster physics and frame rate fixes
- **[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)** by the .NET Foundation - MVVM framework
- **[Microsoft.Extensions.DependencyInjection](https://github.com/dotnet/runtime)** by Microsoft - Dependency injection container
- **[Microsoft.Xaml.Behaviors.Wpf](https://github.com/microsoft/XamlBehaviorsWpf)** by Microsoft - XAML behaviors for WPF
- **[MaterialDesignThemes](https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit)** by James Willock - UI theming and controls

Licensing details for each component are listed in [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).

### Inspiration and thanks
- EA DICE for creating Mirror's Edge
- The Mirror's Edge community for your continued support and encouragement
- **[UE Viewer](https://github.com/gildor2/UEViewer)** by Konstantin Nosov (Gildor) - Conceptual inspiration for Unreal Engine package decompression

## Changelog

Refer to [CHANGELOG](CHANGELOG.md) for changes.
