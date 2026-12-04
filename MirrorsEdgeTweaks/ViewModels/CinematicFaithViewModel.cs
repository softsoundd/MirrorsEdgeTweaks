using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MirrorsEdgeTweaks.Services;

namespace MirrorsEdgeTweaks.ViewModels
{
    public partial class CinematicFaithViewModel : BusyViewModel
    {
        private readonly IDialogService _dialogService;
        private readonly IGameDataService _gameData;
        private bool _isLoading;

        protected override bool IsApplySuppressed => base.IsApplySuppressed || _isLoading;

        [ObservableProperty] private int _index = -1;

        public CinematicFaithViewModel(
            IDialogService dialogService,
            IGameDataService gameData,
            GameSession session,
            GameStatusViewModel gameStatus,
            DownloadProgressViewModel downloadProgress)
            : base(session, gameStatus, downloadProgress)
        {
            _dialogService = dialogService;
            _gameData = gameData;
        }

        partial void OnIndexChanged(int oldValue, int newValue) => EnqueueApply(() => OnIndexChangedAsync(oldValue, newValue));

        private async Task OnIndexChangedAsync(int previousIndex, int value)
        {
            if (_isLoading || value < 0)
                return;

            string? gameDirectoryPath = _session.Config.GameDirectoryPath;
            if (string.IsNullOrEmpty(gameDirectoryPath))
            {
                SetSilently(() => Index = previousIndex);
                return;
            }

            bool enabled = value == 1;
            bool failed = false;
            _gameStatus.IsUiEnabled = false;
            ShowProgress(enabled ? "Applying the Cinematic Faith Model..." : "Removing the Cinematic Faith Model...", isIndeterminate: true);
            try
            {
                // Growing TdGame.u's header moves the offsets that the package load found, so the packages are reloaded afterwards.
                await Task.Run(() =>
                {
                    _session.PackagesLoaded = false;
                    CinematicFaithPatcher.Reconcile(gameDirectoryPath, enabled);
                });
                HideProgress();
            }
            catch (Exception ex)
            {
                failed = true;
                HideProgress("Error applying changes.");
                await _dialogService.ShowErrorAsync("Could not apply the Cinematic Faith Model setting.", ex);
            }
            finally
            {
                // The reload refreshes the setting only when it succeeds, which a failed change cannot rely on.
                await _gameData.ReloadPackagesAsync();
                if (failed)
                    await RefreshAsync();

                _gameStatus.IsUiEnabled = true;
            }
        }

        public async Task RefreshAsync()
        {
            string? gameDirectoryPath = _session.Config.GameDirectoryPath;
            if (string.IsNullOrEmpty(gameDirectoryPath))
                return;

            CinematicFaithState state = await Task.Run(() => CinematicFaithPatcher.DetectState(gameDirectoryPath));
            SetSilently(() => Index = state == CinematicFaithState.Applied ? 1 : 0);
        }

        private void SetSilently(Action action)
        {
            bool previous = _isLoading;
            _isLoading = true;
            try { action(); }
            finally { _isLoading = previous; }
        }

        [RelayCommand]
        private void ShowInfo()
        {
            _dialogService.ShowMessage("Cinematic Faith Model Information",
                "Swaps the default third-person model for a higher quality version otherwise seen only in the game's final sequence. " +
                "It also fixes the inside-out armband on Faith's first-person arms.",
                DialogMessageType.Information);
        }
    }
}
