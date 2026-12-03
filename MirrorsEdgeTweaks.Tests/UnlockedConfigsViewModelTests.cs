using MirrorsEdgeTweaks.ViewModels;

namespace MirrorsEdgeTweaks.Tests
{
    public class UnlockedConfigsViewModelTests
    {
        [Theory]
        [InlineData("N/A", false, false)]
        [InlineData("Checking...", false, false)]
        [InlineData("Patched", true, false)]
        [InlineData("Unpatched", false, true)]
        [InlineData("Partially Patched", false, true)]
        [InlineData("Not Applicable", false, false)]
        [InlineData("Error reading EXE", false, false)]
        public void Status_DistinguishesACompletePatchFromAMissingOne(string status, bool isPatched, bool isPatchIncomplete)
        {
            var viewModel = new UnlockedConfigsViewModel();
            if (viewModel.UnlockedConfigsStatus == status)
                viewModel.UnlockedConfigsStatus = "other";

            var notified = new List<string?>();
            viewModel.PropertyChanged += (_, args) => notified.Add(args.PropertyName);
            viewModel.UnlockedConfigsStatus = status;

            Assert.Equal(isPatched, viewModel.IsPatched);
            Assert.Equal(isPatchIncomplete, viewModel.IsPatchIncomplete);
            Assert.Contains(nameof(UnlockedConfigsViewModel.IsPatched), notified);
            Assert.Contains(nameof(UnlockedConfigsViewModel.IsPatchIncomplete), notified);
        }
    }
}
