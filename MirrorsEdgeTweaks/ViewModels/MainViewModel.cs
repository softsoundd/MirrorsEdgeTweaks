using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Services;
using System.IO;
using Brushes = System.Windows.Media.Brushes;

namespace MirrorsEdgeTweaks.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        private readonly IGameDataService _gameData;
        private readonly IAppSettingsService _settings;
        private readonly IGameLauncher _gameLauncher;
        private readonly IDialogService _dialogService;
        private readonly IDecompressionService _decompressionService;
        private readonly IFileService _fileService;
        private readonly IFolderPickerService _folderPicker;
        private readonly IGameProcessMonitor _processMonitor;
        private readonly ISteamService _steamService;
        private readonly LegacyRestoreViewModel _legacyRestore;
        private readonly RestoreSettingsViewModel _restoreSettings;

        public GameSession Session { get; }

        public GameStatusViewModel GameStatus { get; }
        public ConsoleViewModel Console { get; }
        public TweaksScriptsViewModel TweaksScripts { get; }
        public UnlockedConfigsViewModel UnlockedConfigs { get; }
        public DownloadProgressViewModel DownloadProgress { get; }
        public TdGameVersionViewModel TdGameVersion { get; }

        public ModsViewModel Mods { get; }
        public PatchesViewModel Patches { get; }
        public AudioSettingsViewModel Audio { get; }
        public GraphicsTweaksViewModel Graphics { get; }
        public CinematicFaithViewModel CinematicFaith { get; }
        public InputSettingsViewModel Input { get; }
        public KeybindsViewModel Keybinds { get; }
        public InitialisationSettingsViewModel Init { get; }
        public LaunchArgumentsViewModel LaunchArguments { get; }
        public LanguageSettingsViewModel Language { get; }

        public MainViewModel(
            GameSession session,
            GameStatusViewModel gameStatus,
            ConsoleViewModel console,
            TweaksScriptsViewModel tweaksScripts,
            UnlockedConfigsViewModel unlockedConfigs,
            DownloadProgressViewModel downloadProgress,
            TdGameVersionViewModel tdGameVersion,
            ModsViewModel mods,
            PatchesViewModel patches,
            AudioSettingsViewModel audio,
            GraphicsTweaksViewModel graphics,
            CinematicFaithViewModel cinematicFaith,
            InputSettingsViewModel input,
            KeybindsViewModel keybinds,
            InitialisationSettingsViewModel init,
            LaunchArgumentsViewModel launchArguments,
            LanguageSettingsViewModel language,
            LegacyRestoreViewModel legacyRestore,
            RestoreSettingsViewModel restoreSettings,
            IGameDataService gameData,
            IAppSettingsService settings,
            IGameLauncher gameLauncher,
            IDialogService dialogService,
            IDecompressionService decompressionService,
            IFileService fileService,
            IFolderPickerService folderPicker,
            IGameProcessMonitor processMonitor,
            ISteamService steamService)
        {
            Session = session;
            GameStatus = gameStatus;
            Console = console;
            TweaksScripts = tweaksScripts;
            UnlockedConfigs = unlockedConfigs;
            DownloadProgress = downloadProgress;
            TdGameVersion = tdGameVersion;
            Mods = mods;
            Patches = patches;
            Audio = audio;
            Graphics = graphics;
            CinematicFaith = cinematicFaith;
            Input = input;
            Keybinds = keybinds;
            Init = init;
            LaunchArguments = launchArguments;
            Language = language;

            _gameData = gameData;
            _settings = settings;
            _gameLauncher = gameLauncher;
            _dialogService = dialogService;
            _decompressionService = decompressionService;
            _fileService = fileService;
            _folderPicker = folderPicker;
            _processMonitor = processMonitor;
            _steamService = steamService;
            _legacyRestore = legacyRestore;
            _restoreSettings = restoreSettings;

            _gameData.PackagesReloaded += OnPackagesReloaded;
            _processMonitor.RunningStateChanged += OnGameRunningChanged;
            Session.UserFolderContextChanged += OnUserFolderContextChanged;
            Session.TweaksScriptsChanged += OnTweaksScriptsChanged;
        }

        private void OnUserFolderContextChanged() => Dispatch(RefreshUserFolderDependentFeatures);

        private void OnTweaksScriptsChanged() => Dispatch(() =>
        {
            Keybinds.LoadMacroKeybinds();
            Keybinds.LoadSoftimerSettings();
        });

        private void OnGameRunningChanged(bool running) => Dispatch(() =>
        {
            GameStatus.IsGameRunning = running;
            if (running)
            {
                GameStatus.Status = "Tweaks locked. Close Mirror's Edge to continue.";
                MemoryTrimmer.RequestTrim();
            }
            else if (!string.IsNullOrEmpty(Session.Config.GameDirectoryPath))
            {
                GameStatus.Status = "Ready.";
            }
        });

        private static void Dispatch(Action action)
        {
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            if (dispatcher.CheckAccess()) action();
            else dispatcher.Invoke(action);
        }

        public async Task InitializeAsync()
        {
            LoadSettings();

            GameStatus.IsGameRunning = _processMonitor.IsGameRunning;
            _processMonitor.Start();

            if (!string.IsNullOrEmpty(Session.Config.GameDirectoryPath) && IsValidGameDirectory(Session.Config.GameDirectoryPath))
            {
                await ProcessGameDirectoryAsync(Session.Config.GameDirectoryPath);
                return;
            }

            _ = Task.Run(BackupRetentionService.PruneOrphanedBackups);

            Session.Config.GameDirectoryPath = null;
            GameStatus.GameDirectoryPath = "No valid directory selected.";
            DisplayGameVersion();
            GameStatus.IsMainTabEnabled = false;

            CheckForConfigFiles();
            Graphics.InitializeResolutions();
            Graphics.LoadFromIni();
            Graphics.RefreshFpsLimit();
            Mods.RefreshTweaksScriptsUIStatus();
            Input.RefreshMouseSmoothing();
            Input.RefreshUniformSensitivity();
            Input.RefreshGamepadButtons();
            Keybinds.LoadCustomKeybinds();
            Init.RefreshIntroVideo();
            Init.RefreshMainMenuDelay();
            Init.RefreshTimeTrialCountdown();
            Init.RefreshSkipOnlineCheck();
            Language.Refresh();
            Audio.RefreshAudioBackendSetting();
        }

        public async Task ProcessGameDirectoryAsync(string path) =>
            await Session.ApplyGate.RunAsync(async () =>
            {
                await ProcessGameDirectoryCoreAsync(path);

                // Restore Settings reloads without this offer, because its summary reports what it could not remove.
                await Graphics.OfferPhysXUpgradeRepairAsync();
            });

        private async Task ProcessGameDirectoryCoreAsync(string path, bool checkLegacyChanges = true)
        {
            _ = Task.Run(BackupRetentionService.PruneOrphanedBackups);

            Session.IsProcessingGameDirectory = true;
            Session.Config.GameDirectoryPath = path;
            GameStatus.GameDirectoryPath = path;

            SetTopStatusLoadingState();

            GameStatus.IsUiEnabled = false;
            GameStatus.Status = "Checking package compression...";
            DownloadProgress.IsDownloadProgressIndeterminate = true;
            DownloadProgress.IsDownloadProgressVisible = true;
            bool loadSucceeded = false;
            string readyStatus = "Ready.";
            IDisposable? readScope = null;

            try
            {
                SaveSettings();

                var decompressionFailures = await Task.Run(() =>
                {
                    var failures = new List<(string Package, Exception Error)>();
                    foreach (string package in new[] { "Engine.u", "TdGame.u" })
                    {
                        try
                        {
                            _decompressionService.RunDecompressor(Path.Combine(path, "TdGame", "CookedPC", package));
                        }
                        catch (Exception ex)
                        {
                            failures.Add((package, ex));
                        }
                    }
                    return failures;
                });

                if (decompressionFailures.Count > 0)
                {
                    readyStatus = "Could not decompress the game packages.";
                    string packages = string.Join(" and ", decompressionFailures.Select(failure => failure.Package));
                    string pronoun = decompressionFailures.Count == 1 ? "it" : "them";
                    _dialogService.ShowError(
                        $"Mirror's Edge Tweaks could not decompress {packages}, so it cannot apply the tweaks that change {pronoun}.",
                        decompressionFailures[0].Error, "Package Decompression", DialogMessageType.Warning);
                }

                if (checkLegacyChanges)
                {
                    try
                    {
                        await _legacyRestore.RunAsync(path);
                    }
                    catch (Exception ex)
                    {
                        await _dialogService.ShowErrorAsync(
                            "Could not check the game files for outdated patches from older versions of Tweaks.",
                            ex, "Older Tweaks Changes", DialogMessageType.Warning);
                    }
                }

                // The restore above rewrites game files, so the shared reads start after it.
                readScope = GameFileReadScope.Begin();

                // A restore hides the progress bar when its downloads finish.
                DownloadProgress.IsDownloadProgressIndeterminate = true;
                DownloadProgress.IsDownloadProgressVisible = true;

                GameStatus.Status = "Loading package data...";
                await Task.Run(() => _gameData.LoadPackages());

                // LoadPackages has already explained the failure in a dialog.
                if (!Session.PackagesLoaded)
                    readyStatus = "Failed to load packages.";

                if (_steamService.IsSteamGameDirectory(path))
                {
                    GameStatus.Status = "Applying Steam language fix...";
                    SteamInstallScriptFixResult steamFixResult = await Task.Run(() => _steamService.ApplyLanguageFix(path));
                    if (steamFixResult.AnyFailed)
                    {
                        string failedPaths = string.Join(Environment.NewLine, steamFixResult.FailedFiles.Select(f => f.Path));
                        _dialogService.ShowMessage(
                            "Steam Language Fix",
                            "Mirror's Edge Tweaks could not update some of Steam's files for Mirror's Edge, " +
                            "so language changes may revert when you launch the game through Steam.",
                            DialogMessageType.Warning,
                            failedPaths);
                    }
                }

                GameStatus.Status = "Checking game language...";
                await Language.CheckRegistryOverrideAsync();

                GameStatus.Status = "Refreshing status indicators...";
                CheckForConfigFiles();
                await Graphics.InitializeResolutionsAsync();
                Graphics.LoadFromIni();
                await CinematicFaith.RefreshAsync();
                Input.RefreshMouseSmoothing();
                Keybinds.LoadCustomKeybinds();
                Keybinds.LoadMacroKeybinds();
                Keybinds.LoadSoftimerSettings();
                Init.RefreshIntroVideo();
                Init.RefreshMainMenuDelay();
                Init.RefreshTimeTrialCountdown();
                Language.Refresh();
                Audio.RefreshAudioBackendSetting();
                await Input.RefreshUniformSensitivityAsync();
                await Input.RefreshGamepadButtonsAsync();
                await Init.RefreshSkipOnlineCheckAsync();
                loadSucceeded = true;
            }
            catch (Exception ex)
            {
                GameStatus.Status = $"Error loading game data: {ex.Message}";
            }
            finally
            {
                Session.IsProcessingGameDirectory = false;

                try { await RefreshStartupStatusIndicatorsAsync(); }
                catch { }

                readScope?.Dispose();

                DownloadProgress.IsDownloadProgressVisible = false;
                DownloadProgress.IsDownloadProgressIndeterminate = false;

                if (loadSucceeded)
                {
                    GameStatus.Status = readyStatus;
                }

                GameStatus.IsUiEnabled = true;
                GameStatus.IsMainTabEnabled = true;
            }
        }

        private void SetTopStatusLoadingState()
        {
            GameStatus.GameVersion = "Game Version: Loading...";

            GameStatus.ConfigStatus = "User Folder: Checking...";
            GameStatus.ConfigStatusForeground = Brushes.Gray;

            Console.ConsoleStatus = "Checking...";
            Console.ConsoleStatusForeground = Brushes.Gray;

            TweaksScripts.TweaksScriptsStatus = "Checking...";
            TweaksScripts.TweaksScriptsStatusForeground = Brushes.Gray;

            TweaksScripts.TweaksScriptsUIStatus = "Checking...";
            TweaksScripts.TweaksScriptsUIStatusForeground = Brushes.Gray;

            UnlockedConfigs.UnlockedConfigsStatus = "Checking...";
            UnlockedConfigs.UnlockedConfigsStatusForeground = Brushes.Gray;

            LaunchArguments.SetChecking();

            Graphics.HorPlusStatus = "";

            Graphics.HighResFixStatus = "High-Res Fix Checking...";
            Graphics.HighResFixStatusForeground = Brushes.Gray;

            Graphics.FpsLimitStatus = "Checking...";
            Graphics.FpsLimitStatusForeground = Brushes.Gray;

            Graphics.PhysXUpgradeStatus = "Checking...";
            Graphics.PhysXUpgradeStatusForeground = Brushes.Gray;
        }

        private async Task RefreshStartupStatusIndicatorsAsync()
        {
            await DisplayGameVersionAsync();
            CheckForConfigFiles();
            _gameData.UpdateConsoleStatus();
            Mods.RefreshTweaksScriptsStatus();
            _ = Mods.CheckForTweaksScriptsUpdateAsync();
            Mods.RefreshTweaksScriptsUIStatus();
            await Patches.RefreshUnlockedConfigsAsync();
            await Graphics.RefreshHighResFixAsync();
            Graphics.RefreshFpsLimit();
            Graphics.RefreshToneMapper();
            await Graphics.RefreshReversedDepthAsync();
            await Graphics.RefreshRuntimeAsync();
            await Graphics.RefreshPhysXUpgradeAsync();

            if (Session.PackagesLoaded)
            {
                await RefreshStatusDisplaysAsync();
            }
        }

        private void OnPackagesReloaded()
        {
            Dispatch(() =>
            {
                TdGameVersion.DetectVersion();
                Graphics.RefreshFovDisplay();
                Patches.RefreshUnlockedConfigs();
                Mods.RefreshTweaksScriptsStatus();

                if (!Session.IsProcessingGameDirectory)
                {
                    // Replacing TdGame.u, such as with another TdGame version, can change which package holds Faith's meshes.
                    _ = CinematicFaith.RefreshAsync();

                    if (GameStatus.IsGameTweaksEnabled)
                    {
                        RefreshStatusDisplays();
                    }
                    else
                    {
                        _dialogService.ShowMessage("Warning",
                            "Mirror's Edge Tweaks could not find the settings it edits in Engine.u and TdGame.u, so the Game Tweaks tab is disabled. " +
                            "Verifying your game files usually fixes this.",
                            DialogMessageType.Warning);
                    }
                    GameStatus.Status = "Ready.";
                }
            });
        }

        private void RefreshStatusDisplays()
        {
            try
            {
                var tdGamePath = Session.Config.TdGamePackagePath;
                if (tdGamePath != null && File.Exists(tdGamePath))
                {
                    var tdState = TdGamePatcher.DetectState(tdGamePath);
                    Graphics.CompensatedClip = tdState.ClipApplied;
                    Graphics.FovAgnosticSens = tdState.SensApplied;
                    Init.SetSkipOnlineFromState(tdState.OnlineSkipApplied);
                }

                Graphics.RefreshEnginePatchState();
            }
            catch
            {
            }
        }

        private async Task RefreshStatusDisplaysAsync()
        {
            try
            {
                var tdGamePath = Session.Config.TdGamePackagePath;
                if (tdGamePath != null && File.Exists(tdGamePath))
                {
                    var tdState = await Task.Run(() => TdGamePatcher.DetectState(tdGamePath));
                    Graphics.CompensatedClip = tdState.ClipApplied;
                    Graphics.FovAgnosticSens = tdState.SensApplied;
                    Init.SetSkipOnlineFromState(tdState.OnlineSkipApplied);
                }

                await Graphics.RefreshEnginePatchStateAsync();
            }
            catch
            {
            }
        }

        private void CheckForConfigFiles()
        {
            var config = Session.Config;
            try
            {
                string tdGamePath = UserTdGamePathHelper.ResolveTdGamePath(config);
                bool isCustomPath = UserTdGamePathHelper.IsUsingCustomPath(config.UserFolderPath);
                string customSuffix = isCustomPath ? " (Custom)" : string.Empty;

                string tdEngineIniPath = UserTdGamePathHelper.GetTdEngineIniPath(config);
                string tdInputIniPath = UserTdGamePathHelper.GetTdInputIniPath(config);
                config.TdEngineIniPath = tdEngineIniPath;
                config.TdInputIniPath = tdInputIniPath;
                GameStatus.ConfigPathTooltip = isCustomPath
                    ? $"Custom user folder:\n{tdGamePath}\n\nClick to change."
                    : $"Default user folder:\n{tdGamePath}\n\nClick to override.";

                if (_fileService.FileExists(config.TdEngineIniPath) && _fileService.FileExists(config.TdInputIniPath))
                {
                    GameStatus.ConfigStatus = $"User Folder: Found{customSuffix}";
                    GameStatus.ConfigStatusForeground = Brushes.Green;
                }
                else
                {
                    GameStatus.ConfigStatus = $"User Folder: Not Found{customSuffix}";
                    GameStatus.ConfigStatusForeground = Brushes.OrangeRed;
                    config.TdEngineIniPath = null;
                    config.TdInputIniPath = null;
                }
            }
            catch (Exception)
            {
                GameStatus.ConfigStatus = "User Folder: Error";
                GameStatus.ConfigStatusForeground = Brushes.Red;
                GameStatus.ConfigPathTooltip = "Failed to resolve the user folder. Click to select a folder.";
                config.TdEngineIniPath = null;
                config.TdInputIniPath = null;
            }
        }

        private bool IsValidGameDirectory(string path) =>
            _fileService.FileExists(Path.Combine(path, "TdGame", "CookedPC", "Engine.u")) &&
            _fileService.FileExists(Path.Combine(path, "TdGame", "CookedPC", "TdGame.u"));

        private void RefreshUserFolderDependentFeatures()
        {
            CheckForConfigFiles();
            Graphics.InitializeResolutions();
            Graphics.LoadFromIni();
            Input.RefreshMouseSmoothing();
            Keybinds.LoadCustomKeybinds();
            Keybinds.LoadMacroKeybinds();
            Keybinds.LoadSoftimerSettings();
            Init.RefreshIntroVideo();
            Init.RefreshMainMenuDelay();
            Init.RefreshTimeTrialCountdown();
            Language.Refresh();
            Audio.RefreshAudioBackendSetting();
            Mods.RefreshTweaksScriptsUIStatus();
            _gameData.UpdateConsoleStatus();
        }

        private void DisplayGameVersion()
        {
            var gameVersion = GameVersionHelper.GetGameVersion(Session.Config.GameDirectoryPath ?? string.Empty);
            GameStatus.GameVersion = gameVersion.DisplayText;

            LaunchArguments.RefreshPatchStatus();
            Patches.RefreshLoggingStatus();
            Patches.RefreshMultiInstanceStatus();
            Patches.RefreshAmbiguousBypassStatus();
        }

        private async Task DisplayGameVersionAsync()
        {
            var gameDir = Session.Config.GameDirectoryPath ?? string.Empty;
            var gameVersion = await Task.Run(() => GameVersionHelper.GetGameVersion(gameDir));
            GameStatus.GameVersion = gameVersion.DisplayText;

            await LaunchArguments.RefreshPatchStatusAsync();
            await Patches.RefreshLoggingStatusAsync();
            await Patches.RefreshMultiInstanceStatusAsync();
            await Patches.RefreshAmbiguousBypassStatusAsync();
        }

        private void LoadSettings()
        {
            _settings.Load();

            if (Session.Config.Fov != null)
            {
                Graphics.NewFovValue = Session.Config.Fov;
            }
            if (Session.Config.Dpi != null)
            {
                Input.Dpi = Session.Config.Dpi;
            }
            if (Session.Config.Cm360 != null)
            {
                Input.Cm360 = Session.Config.Cm360;
            }
            LaunchArguments.LaunchArguments = Session.Config.LaunchArguments;
        }

        private void SaveSettings()
        {
            Session.Config.LaunchArguments = (LaunchArguments.LaunchArguments ?? string.Empty).Trim();
            Session.Config.Fov = Graphics.NewFovValue;
            Session.Config.Dpi = Input.Dpi;
            Session.Config.Cm360 = Input.Cm360;
            _settings.Save();
        }

        [RelayCommand]
        private void LaunchGame()
        {
            try
            {
                var gameDir = Session.Config.GameDirectoryPath;
                if (string.IsNullOrEmpty(gameDir))
                {
                    _dialogService.ShowMessage("Error", "Please select a valid game directory first.", DialogMessageType.Error);
                    return;
                }

                string exePath = Path.Combine(gameDir, "Binaries", "MirrorsEdge.exe");
                if (!File.Exists(exePath))
                {
                    _dialogService.ShowMessage("Error", $"Game executable not found at: {exePath}", DialogMessageType.Error);
                    return;
                }

                _gameLauncher.Launch(exePath, string.Empty);
            }
            catch (Exception ex)
            {
                _dialogService.ShowError("Could not launch the game.", ex);
            }
        }

        [RelayCommand]
        private void LaunchGameWithArgs()
        {
            try
            {
                var gameDir = Session.Config.GameDirectoryPath;
                if (string.IsNullOrEmpty(gameDir))
                {
                    _dialogService.ShowMessage("Error", "Please select a valid game directory first.", DialogMessageType.Error);
                    return;
                }

                string exePath = Path.Combine(gameDir, "Binaries", "MirrorsEdge.exe");
                if (!File.Exists(exePath))
                {
                    _dialogService.ShowMessage("Error", $"Game executable not found at: {exePath}", DialogMessageType.Error);
                    return;
                }

                string launchArguments = (LaunchArguments.LaunchArguments ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(launchArguments))
                {
                    _dialogService.ShowMessage("Error", "Enter launch arguments first.", DialogMessageType.Error);
                    return;
                }

                CommandLineUnlockMode unlockMode = CommandLineUnlockHelper.GetUnlockMode(exePath);
                if (unlockMode == CommandLineUnlockMode.Unsupported)
                {
                    _dialogService.ShowMessage("Error",
                        "Launch arguments are not supported by this version of MirrorsEdge.exe.",
                        DialogMessageType.Error);
                    return;
                }

                if (!CommandLineUnlockHelper.IsUnlocked(exePath))
                {
                    _dialogService.ShowMessage("Error",
                        "Launch arguments are not unlocked yet.\n\nClick 'Patch' in the Launch Arguments section first.",
                        DialogMessageType.Error);
                    return;
                }

                _gameLauncher.Launch(exePath, launchArguments);
            }
            catch (Exception ex)
            {
                _dialogService.ShowError("Could not launch the game with launch arguments.", ex);
            }
        }

        [RelayCommand]
        private async Task RestoreSettingsAsync()
        {
            var gameDir = Session.Config.GameDirectoryPath;
            if (string.IsNullOrEmpty(gameDir) || !IsValidGameDirectory(gameDir))
            {
                _dialogService.ShowMessage("Error", "Please select a valid game directory first.", DialogMessageType.Error);
                return;
            }

            if (!await _restoreSettings.ConfirmAsync())
                return;

            // Mirror's Edge can start while the confirmation is open.
            if (_processMonitor.IsGameRunning)
            {
                _dialogService.ShowMessage("Error", "Close Mirror's Edge before restoring its settings.", DialogMessageType.Error);
                return;
            }

            RestoreSettingsReport? report = null;
            Exception? failure = null;

            // The reload runs inside the same gate hold, because the gate is not reentrant.
            await Session.ApplyGate.RunAsync(async () =>
            {
                try
                {
                    report = await _restoreSettings.RunAsync(gameDir);
                    ClearStoredTweakInputs();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                // The check for older changes would save tweaks to re-apply after a verification, which would undo the restore.
                await ProcessGameDirectoryCoreAsync(gameDir, checkLegacyChanges: false);
            });

            if (report != null)
                await _restoreSettings.ShowSummaryAsync(report);
            else if (failure != null)
                await _dialogService.ShowErrorAsync("Could not restore your settings.", failure);
        }

        // ProcessGameDirectoryCoreAsync saves these entries, which describe tweaks that the restore removed.
        private void ClearStoredTweakInputs()
        {
            Graphics.NewFovValue = string.Empty;
            Input.Cm360 = string.Empty;
            LaunchArguments.LaunchArguments = string.Empty;
        }

        [RelayCommand]
        private void ShowUserFolderInfo()
        {
            _dialogService.ShowMessage("User Folder Information",
                "Mirror's Edge Tweaks needs the folder where Mirror's Edge stores your game's user data for certain features to work correctly.\n\n" +
                "In the majority of cases, this is located at:\nDocuments\\EA Games\\Mirror's Edge\\TdGame.\n\n" +
                "Mirror's Edge Tweaks will default to this path, so no action is needed.\n\n" +
                "You can however override the user folder path if required.\n\n" +
                "Common reasons to override:\n\n" +
                "• You launch the game with the -NOHOMEDIR launch argument, so the user folder is inside your game install.\n\n" +
                "• You run Mirror's Edge via non-Windows operating systems, and the user folder is inside a prefix or other directory.",
                DialogMessageType.Information);
        }

        [RelayCommand]
        private async Task SelectUserFolderPath()
        {
            string currentPath = UserTdGamePathHelper.ResolveTdGamePath(Session.Config);
            string? selectedPath = _folderPicker.PickFolder(
                "Select the Mirror's Edge user folder",
                currentPath);
            if (selectedPath == null)
            {
                return;
            }

            if (!UserTdGamePathHelper.TryNormalizeSelectedPath(selectedPath, out string normalizedPath, out string? errorMessage))
            {
                _dialogService.ShowMessage("Invalid Directory", errorMessage!, DialogMessageType.Error);
                return;
            }

            Session.Config.UserFolderPath = UserTdGamePathHelper.IsDefaultPath(normalizedPath)
                ? null
                : normalizedPath;

            SaveSettings();
            RefreshUserFolderDependentFeatures();

            // The new folder's TdEngine.ini may name a language that the registry overrides.
            await Session.ApplyGate.RunAsync(Language.CheckRegistryOverrideAsync);
            Language.Refresh();
        }

        [RelayCommand]
        private async Task SelectGameDirectory()
        {
            string? selectedPath = _folderPicker.PickFolder("Select the main Mirror's Edge game directory", Session.Config.GameDirectoryPath);
            if (selectedPath == null)
            {
                return;
            }

            if (IsValidGameDirectory(selectedPath))
            {
                await ProcessGameDirectoryAsync(selectedPath);
            }
            else
            {
                _dialogService.ShowMessage("Invalid Directory",
                    "Invalid game directory.\n\nSelect the base folder where Mirror's Edge is installed.",
                    DialogMessageType.Error);
                GameStatus.IsMainTabEnabled = false;
            }
        }
    }
}
