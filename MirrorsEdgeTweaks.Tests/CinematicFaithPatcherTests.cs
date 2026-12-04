using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.Tests.TestSupport;

namespace MirrorsEdgeTweaks.Tests
{
    // CinematicFaithPackageTests covers the patch itself on the game's packages.
    public sealed class CinematicFaithPatcherTests : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public void Dispose() => _temp.Dispose();

        [Fact]
        public void Reconcile_LeavesAGameWithoutFaithsPackagesAlone()
        {
            Directory.CreateDirectory(Path.Combine(_temp.Path, "TdGame", "CookedPC"));

            Assert.False(CinematicFaithPatcher.Reconcile(_temp.Path, false));
        }

        [Fact]
        public void DetectState_ReportsNotApplied_WithoutTdGame()
        {
            Assert.Equal(CinematicFaithState.NotApplied, CinematicFaithPatcher.DetectState(_temp.Path));
        }

        [Fact]
        public void Reconcile_ExplainsAMissingTdGame()
        {
            var exception = Assert.Throws<FileNotFoundException>(() => CinematicFaithPatcher.Reconcile(_temp.Path, true));
            Assert.Contains("TdGame.u was not found", exception.Message);
        }

        [Fact]
        public void Reconcile_RefusesToApply_WhileTheOldModelFilesAreInstalled()
        {
            string characters = Directory.CreateDirectory(Path.Combine(_temp.Path, "TdGame", "CookedPC", "Characters")).FullName;
            using (FileStream stream = File.Create(Path.Combine(characters, "CH_TKY_Crim_Fixer.upk")))
                stream.SetLength(15063782);

            var exception = Assert.Throws<UserFacingException>(() => CinematicFaithPatcher.Reconcile(_temp.Path, true));
            Assert.Contains("older version of Mirror's Edge Tweaks", exception.Message);
        }
    }
}
