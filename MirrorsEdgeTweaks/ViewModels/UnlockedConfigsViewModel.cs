using CommunityToolkit.Mvvm.ComponentModel;

namespace MirrorsEdgeTweaks.ViewModels
{
    public partial class UnlockedConfigsViewModel : ObservableObject
    {
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsPatched))]
        [NotifyPropertyChangedFor(nameof(IsPatchIncomplete))]
        private string _unlockedConfigsStatus = "N/A";
        [ObservableProperty] private System.Windows.Media.Brush _unlockedConfigsStatusForeground = System.Windows.Media.Brushes.Gray;
        [ObservableProperty] private bool _isPatchConfigsEnabled = false;
        [ObservableProperty] private bool _isUnpatchConfigsEnabled = false;

        // Partially Patched is not treated as patched.
        public bool IsPatched => UnlockedConfigsStatus == "Patched";

        // Not Applicable stays false.
        // N/A and "Checking..." stay false until the result is known.
        public bool IsPatchIncomplete => UnlockedConfigsStatus is "Unpatched" or "Partially Patched";
    }
}
