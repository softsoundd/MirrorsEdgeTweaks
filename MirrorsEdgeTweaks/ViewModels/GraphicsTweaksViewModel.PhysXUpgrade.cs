using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Services;
using System.IO;
using System.Security;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;

namespace MirrorsEdgeTweaks.ViewModels
{
    public partial class GraphicsTweaksViewModel
    {
        private const string PhysXUpgradeTitle = "PhysX SSE2 Upgrade";
        private const string MissingExeMessage = "MirrorsEdge.exe was not found. Please select a valid game directory first.";

        // NVIDIA's driver portal links to this address, which redirects to its current PhysX System Software page.
        private const string PhysXSystemSoftwareUrl = "https://www.nvidia.com/en-us/drivers/physx-system-software/";

        [ObservableProperty] private string _physXUpgradeStatus = "N/A";
        [ObservableProperty] private Brush _physXUpgradeStatusForeground = Brushes.Gray;

        [RelayCommand]
        private async Task InstallPhysXUpgradeAsync()
        {
            string? binaries = GetBinariesDirectory();
            if (binaries == null)
            {
                _dialogService.ShowMessage("Error", MissingExeMessage, DialogMessageType.Error);
                return;
            }

            if (await DetectPhysXUpgradeAsync(binaries) == PhysXUpgradeState.Installed
                && !await _dialogService.ShowConfirmationAsync(PhysXUpgradeTitle,
                    "The PhysX SSE2 Upgrade is already installed. Download it again and reinstall it?"))
                return;

            await RunApplyAsync(InstallPhysXUpgradeCoreAsync);
        }

        [RelayCommand]
        private async Task UninstallPhysXUpgradeAsync()
        {
            string? binaries = GetBinariesDirectory();
            if (binaries == null)
            {
                _dialogService.ShowMessage("Error", MissingExeMessage, DialogMessageType.Error);
                return;
            }

            switch (await DetectPhysXUpgradeAsync(binaries))
            {
                case PhysXUpgradeState.NotInstalled:
                    await _dialogService.ShowMessageAsync(PhysXUpgradeTitle, "The PhysX SSE2 Upgrade is not installed.", DialogMessageType.Information);
                    return;
                case PhysXUpgradeState.OtherMod:
                    await _dialogService.ShowMessageAsync(PhysXUpgradeTitle, PhysXUpgradeHelper.OtherModMessage, DialogMessageType.Warning);
                    return;
            }

            if (!await _dialogService.ShowConfirmationAsync(PhysXUpgradeTitle,
                    "This removes the PhysX SSE2 Upgrade and puts back the game's original PhysX files.\n\nContinue?"))
                return;

            await RunApplyAsync(UninstallPhysXUpgradeCoreAsync);
        }

        // Runs once the game directory has loaded, while MainViewModel holds the apply gate, so it calls the cores directly.
        // A store verify or update can put back stock files beside the upgrade's, and the game may not start with that mix.
        public async Task OfferPhysXUpgradeRepairAsync()
        {
            string? binaries = GetBinariesDirectory();
            if (binaries == null || _gameStatus.IsGameRunning)
                return;

            if (await DetectPhysXUpgradeAsync(binaries) is not (PhysXUpgradeState.Incomplete or PhysXUpgradeState.PartlyRemoved))
                return;

            bool reinstall = await _dialogService.ShowConfirmationAsync(PhysXUpgradeTitle,
                "Part of the PhysX SSE2 Upgrade is missing or was replaced, usually by a game file verification or update, " +
                "and Mirror's Edge may not start like this.\n\n" +
                "Reinstall the PhysX SSE2 Upgrade? Select No to remove its remaining files and go back to the game's original PhysX.");
            if (reinstall)
                await InstallPhysXUpgradeCoreAsync();
            else
                await UninstallPhysXUpgradeCoreAsync();
        }

        public async Task RefreshPhysXUpgradeAsync()
        {
            string? binaries = GetBinariesDirectory();
            PhysXUpgradeState? state = binaries != null ? await DetectPhysXUpgradeAsync(binaries) : null;
            (PhysXUpgradeStatus, PhysXUpgradeStatusForeground) = state switch
            {
                PhysXUpgradeState.Installed => ("Installed", Brushes.Green),
                PhysXUpgradeState.NotInstalled => ("Not Installed", Brushes.Gray),
                PhysXUpgradeState.Incomplete or PhysXUpgradeState.PartlyRemoved => ("Repair Needed", Brushes.Orange),
                PhysXUpgradeState.OtherMod => ("Other Mod Installed", Brushes.Orange),
                _ => ("N/A", Brushes.Gray),
            };
        }

        // Runs while the caller holds the apply gate, which is not reentrant.
        private async Task InstallPhysXUpgradeCoreAsync()
        {
            string? binaries = GetBinariesDirectory();
            if (binaries == null)
            {
                _dialogService.ShowMessage("Error", MissingExeMessage, DialogMessageType.Error);
                return;
            }
            if (!await EnsureGameClosedForPhysXAsync())
                return;

            string gameDirectory = Path.GetDirectoryName(binaries)!;
            Exception? failure = null;
            Exception? clothFailure = null;
            bool clothReset = false;
            _gameStatus.IsUiEnabled = false;
            try
            {
                await Task.Run(() => PhysXUpgradeHelper.EnsureInstallable(binaries));
                await _assetUrls.EnsureLoadedAsync();
                await RunDownloadAndExtractAsync(_download, _fileService, _assetUrls.For(PhysXUpgradeHelper.AssetFileName),
                    gameDirectory, "PhysX SSE2 Upgrade",
                    customExtract: (zip, destination) => Task.Run(() => PhysXUpgradeHelper.Install(zip, destination)));

                try
                {
                    clothReset = await Task.Run(() => PhysXTimingPatcher.RestoreStock(gameDirectory));
                }
                catch (Exception ex)
                {
                    clothFailure = ex;
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                _gameStatus.IsUiEnabled = true;
            }

            await RefreshPhysXUpgradeAsync();
            if (failure != null)
            {
                _gameStatus.Status = "Installation failed.";
                await _dialogService.ShowErrorAsync("Could not install the PhysX SSE2 Upgrade.", failure);
                return;
            }

            if (clothFailure != null)
            {
                await _dialogService.ShowMessageAsync(PhysXUpgradeTitle,
                    "PhysX SSE2 Upgrade installed, but Tweaks could not reset the cloth simulation rate in Engine.u, " +
                    "which the old PhysX FPS setting may have changed. If you used that setting, cloth may look softer than intended.\n\n" +
                    ErrorMessageHelper.Explain(clothFailure),
                    DialogMessageType.Warning, ErrorMessageHelper.Details(clothFailure));
            }
            else
            {
                string message = "PhysX SSE2 Upgrade installed.";
                if (clothReset)
                    message += "\n\nTweaks also reset the cloth simulation rate that the old PhysX FPS setting changed, " +
                        "because the upgrade now matches cloth to your frame rate.";
                await _dialogService.ShowMessageAsync(PhysXUpgradeTitle, message, DialogMessageType.Success);
            }

            await OfferPhysXSystemSoftwareAsync();
        }

        // Without a System Software core that it accepts, the upgrade runs PhysX on the CPU even on an NVIDIA graphics card.
        private async Task OfferPhysXSystemSoftwareAsync()
        {
            bool needed;
            try
            {
                needed = await Task.Run(PhysXUpgradeHelper.NeedsSystemSoftware);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                return;
            }

            if (!needed || !await _dialogService.ShowConfirmationAsync(PhysXUpgradeTitle,
                    "PhysX effects will run on the CPU, which the upgrade makes much faster. To run them on your NVIDIA graphics card instead, " +
                    "you can install a current version of NVIDIA's PhysX System Software.\n\n" +
                    "Open NVIDIA's download page now?"))
                return;

            try
            {
                UnelevatedLauncher.OpenUrl(PhysXSystemSoftwareUrl);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowMessageAsync(PhysXUpgradeTitle,
                    $"Tweaks could not open your web browser. The download page is at {PhysXSystemSoftwareUrl}",
                    DialogMessageType.Warning, ErrorMessageHelper.Details(ex));
            }
        }

        // Runs while the caller holds the apply gate, which is not reentrant.
        private async Task UninstallPhysXUpgradeCoreAsync()
        {
            string? binaries = GetBinariesDirectory();
            if (binaries == null)
            {
                _dialogService.ShowMessage("Error", MissingExeMessage, DialogMessageType.Error);
                return;
            }
            if (!await EnsureGameClosedForPhysXAsync())
                return;

            Exception? failure = null;
            bool removed = false;
            bool downloaded = false;
            _gameStatus.IsUiEnabled = false;
            try
            {
                if (await Task.Run(() => PhysXUpgradeHelper.HasUsableBackup(binaries)))
                {
                    removed = await RunBusyAsync("Removing the PhysX SSE2 Upgrade...", () => PhysXUpgradeHelper.Uninstall(binaries, null));
                }
                else
                {
                    await _assetUrls.EnsureLoadedAsync();
                    await RunDownloadAndExtractAsync(_download, _fileService, _assetUrls.For(PhysXUpgradeHelper.StockAssetFileName),
                        binaries, "the original PhysX files",
                        customExtract: (zip, _) => Task.Run(() => PhysXUpgradeHelper.Uninstall(binaries, zip)));
                    removed = downloaded = true;
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                _gameStatus.IsUiEnabled = true;
            }

            await RefreshPhysXUpgradeAsync();
            if (failure != null)
            {
                await _dialogService.ShowErrorAsync("Could not remove the PhysX SSE2 Upgrade.", failure);
                return;
            }
            if (!removed)
                return;

            string message = "PhysX SSE2 Upgrade removed. The game uses its original PhysX files again.";
            if (downloaded)
                message += "\n\nNo usable backup of the original files was found, so Tweaks downloaded them.";
            await _dialogService.ShowMessageAsync(PhysXUpgradeTitle, message, DialogMessageType.Success);
        }

        // The game holds its PhysX DLLs open while it runs, so a change would stop partway through.
        private async Task<bool> EnsureGameClosedForPhysXAsync()
        {
            if (!GameProcessMonitor.IsProcessRunning())
                return true;

            await _dialogService.ShowMessageAsync(PhysXUpgradeTitle,
                "Mirror's Edge is running, so its PhysX files cannot be changed. Close Mirror's Edge and try again.",
                DialogMessageType.Warning);
            return false;
        }

        // Returns null when the Binaries folder cannot be read.
        private static async Task<PhysXUpgradeState?> DetectPhysXUpgradeAsync(string binariesDirectory)
        {
            try
            {
                return await Task.Run(() => PhysXUpgradeHelper.Detect(binariesDirectory));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
