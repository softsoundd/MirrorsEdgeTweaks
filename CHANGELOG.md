## Changelog

## [5.0.0] - 2026-12-09

> [!IMPORTANT]
> - Mirror's Edge Tweaks now requires the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
> - If you've used an older version of Tweaks, 5.0.0 may ask to restore some game files (and automatically reapply your tweaks) when it first starts.

- Graphics Tweaks
  - Added a **Renderer** setting which can switch the game to DXVK (Vulkan) or RTX Remix NGX. RTX Remix NGX is a cut down version of RTX Remix that adds DLSS, DLAA, XeSS and AMD FSR upscaling, DLSS and AMD FSR frame generation, NVIDIA Reflex and HDR. Press Alt + X in-game to open the Remix menu.
  - A new **Reversed Depth** setting (DXVK or RTX Remix NGX required), which reduces Z-fighting (flickering textures), especially on distant buildings.
  - Added a **PhysX Upgrade** setting which runs the game on NVIDIA's PhysX 2.8.4 runtime. This gets rid of the large frame rate drops in PhysX-heavy scenes when physics simulations are ran on the CPU, and also fixes the softlock after Alt+Tab with PhysX enabled. Note that it replaces the old PhysX FPS Tweaks setting, as cloth now behaves the same at any frame rate with this upgrade.
  - The high-res UI fix system is now fully complete. The HUD, subtitles, lists and every other UI element now keep 1080p-like scaling at higher resolutions (instead of growing smaller), and the fix self-corrects whenever you change resolution in-game.
  - Added an installer for the [Faithful Luma](https://softsoundd.github.io/posts/faithful-luma-overview/) tone mapper in the new **Shaders & Models** section. It better retains highlight detail and colour and fixes the raised black floor.
  - The **Cinematic Faith Model** has moved to Shaders & Models and is no longer dependent on TdGame Fix being installed.
  - Added a **HQ Lightmaps** setting, and reworked **HQ Dynamic Shadows** so it doubles shadow detail at every distance and lets distant shadows fade out instead of disappearing abruptly.
  - Fixed the sun haze and first person self-shadowing drifting out of place at render resolutions below 100%.

- Game Tweaks
  - Changing the game language no longer needs administrator rights, and Steam no longer reverts the set language when you press Play.
  - Further additions to the logging patch - script warnings now reach the log, and the `DumpMemoryAllocations` command now works.

- Other Tweaks
  - Added a **Softimer Menu** keybind which opens the new in-game Softimer Menu, with shortcuts for loading any chapter or checkpoint and toggles for speedrunning-related gameplay modifiers.
  - You can now toggle Softimer's settings from the new **Softimer Keybinds/Settings** section.
  - **Skip Online Check** no longer locks the Pure Time Trials DLC maps.

- General
  - Added a **Restore Settings** button which resets everything Tweaks has changed back to stock.
  - You can now click the **User Folder** status to override the default user folder location (e.g. for `-NOHOMEDIR` launches or Linux setups).
  - Launching the Steam version from Tweaks no longer shows the "Application Load Error 5:0000065434" Steam dialog.
  - Tweaks now uses less memory and starts faster.

Plus many more fixes.

## [4.4.2] - 2026-04-24

### Fixed
- Fixed a regression introduced with the new TdGame patcher infrastructure where FOV unzooms would become stuck.

## [4.4.1] - 2026-04-23

### Fixed
- Fixed an oversight where the new TdGame patcher infrastructure was not accounting for file edits made from earlier Tweaks versions

## [4.4.0] - 2026-04-22

### Added
- Graphics Tweaks
  - Supersampling rendering has been introduced. The render resolution slider can now be increased up to 200% to provide downscaling at 4x pixel density for even further reduced aliasing. The supersampling patch will automatically apply when setting a render resolution value above 100%.
- A new "Other Patches" section for power users has been introduced
  - Logging - Restores the game's disabled logging system
  - Multi-instance - Allows multiple instances of the game to be running at the same time
  - Ambiguous package warning message bypasser
- A new Audio Backend option - OpenAL Soft HRTF
  - The HRTF option provides realistic 3D spatial audio through stereo headphones, and utilises a special proxy that intercepts UE3's audio stream by splitting the signal path so that HRTF is only applied to actual 3D world sounds. Without the proxy, standard OpenAL Soft HRTF colours everything - including music, dialogue, and Ul effects - which can sound unnatural. With the proxy, non-spatial audio bypasses HRTF entirely and plays back cleanly, while world-space sounds keep their full HRTF spatialisation.

- Other Tweaks
  - A patch for skipping the dead EA online login attempt for Time Trials and Speedruns has been added. With this enabled, the three intermediate connection scenes are skipped and the game goes straight to the offline mode.

### Changed

- Graphics Tweaks
  - New implementation of the FOV and Resolution settings which now handles camera properties dynamically. As a result, the manual aspect ratio entry is no longer required when entering FOV - instead, aspect ratio and HOR+/VERT+ scaling are now automatically computed based on the selected resolution and dynamically adjust when changing resolution mid-game.
    - FOV-agnostic sensitivity and near-clip plane compensation are also handled dynamically.
    - A render target fix is also applied to address the long-standing white screen issue at narrow aspect ratios when the resolution exceeds 720p. For example, Steam Deck users can now play the game at their display's native resolution and with an unlocked aspect ratio without these issues anymore.

## [4.3.0] - 2026-04-11

### Added
- Added a `set`/`setnopec` executable patcher for the `1.1.0.0` DLC game version (both `PerformSetCommand` calls were removed only in this version for whatever reason)
  - Tweaks Scripts features (e.g. Softimer) that relied on `set`, and user-called `set` commands are now supported in the DLC
  - Automatically applies when installing the Developer Console or Tweaks Scripts if a DLC executable is detected
- Added automatic reapplication for TdGame-linked tweaks when installing/swapping TdGame versions

### Changed
- Integrated Unreal package decompression directly into Mirror's Edge Tweaks. Ported the UEViewer/UModel decompression behavior into native C#
  - Added handling for fully compressed and chunked UE3 package layouts used by Mirror's Edge
  - Switched LZO block decoding to `NativeSharpLzo`
  - Removed the standalone `decompress.exe` dependency
- Refined some areas of the UI

## [4.2.0] - 2026-03-18

### Changed
- Replaced the old `-CmdLineArgs` hijack workaround with an improved command line unlock patch, allowing Mirror's Edge to forward the raw Windows command line directly to UE3
  - The old method limited you to a max of 135 characters and did not support URL-specific paramaters - the new method does not have these limitations
  - Launch arguments can now be entered normally in your game library's launch options/other shortcuts while the patch is active. Launch arguments entered in Tweaks are now stored in `metweaksconfig.ini` instead of being baked into the executable
  - Note: The EA App/Xbox Game Pass for PC executable ships with with OOA-protected .text/.data which does not allow the patch to be written to the executable directly. To circumvent this, enter the arguments in Tweaks and use the 'Launch Game w/ Args' button which will apply the patch in memory during launch
- Reworked the `Unlocked Configs` patch to disable signed config file verification through the executable's embedded SHA hash resource. This replaces the previous version-specific byte patch
  - This makes the patch version-agnostic across all game versions, including the protected EA App/Xbox Game Pass for PC executable.

### Fixed
- Fixed the cm/360° converter writing `MinSensitivityMultiplier` and `MaxSensitivityMultiplier` with the current Windows decimal separator instead of the `.` format expected by `TdInput.ini`, which could break mouse input in some regions

## [4.1.0] - 2026-01-03

### Added
- Added logic to preserve existing `TweaksScriptsSettings` values when updating/reinstalling Tweaks Scripts
- Published folder now gets created if the game hadn't done so

### Changed
- Now using package GUID detection for more reliable identification of TdGame versions
- Improved Developer Console status detection
- Fixed UI freezing issues during certain download/patching operations and other interaction improvements

## [4.0.0] - 2025-10-26 (initial public, open source release)

### Added

- Added command line argument patching
- Added Tweaks Scripts and Tweaks Scripts UI installers
- Added cm/360° converter
- Added adjustable time trial count down delay

### Changed

- Complete codebase rewrite and UI redesign
- Now leveraging UELib for Unreal Package reading
- Changed macro keybindings from the TdInput file to the TweaksScriptsSettings file

