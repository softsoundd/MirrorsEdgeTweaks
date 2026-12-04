using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.Tests.TestSupport;

namespace MirrorsEdgeTweaks.Tests
{
    // Each test copies every TdGame.u from METWEAKS_TDGAME_PACKAGES next to the character packages from METWEAKS_GAME_DIR.
    [Collection("BackupRoot")]
    public sealed class CinematicFaithPackageTests : IDisposable
    {
        private const string FirstPersonPackage = "CH_TKY_Crim_Fixer_1P";

        // The glove keeps its parent, and its fill light is switched off with a black texture.
        private static readonly (string Parent, string Fill) AppliedGlove = ("CH_Materials.M_Cloth_SH", "CH_Materials.CH_Dummy_BLACK");

        private readonly TempDirectory _temp = new();

        public CinematicFaithPackageTests() => PatchUtility.BackupRootOverrideForTests = Path.Combine(_temp.Path, "backups");

        public void Dispose()
        {
            PatchUtility.BackupRootOverrideForTests = null;
            _temp.Dispose();
        }

        [Fact(Explicit = true)]
        public void ApplyAndRemove_RestoresEveryPackage_OnEveryTdGameVersion()
        {
            var failures = new List<string>();
            foreach (string source in StockTdGamePackages.RequireAll())
            {
                var game = new GameCopy(source, Path.Combine(_temp.Path, "game"));
                Dictionary<string, byte[]> originals = game.ReadPackages();
                string version = TdGameVersionDetector.DetectTdGameVersion(game.TdGame);

                if (CinematicFaithPatcher.DetectState(game.Directory) != CinematicFaithState.NotApplied)
                    failures.Add($"{source}: the stock packages were not reported as unpatched.");

                CinematicFaithPatcher.Reconcile(game.Directory, true);

                if (CinematicFaithPatcher.DetectState(game.Directory) != CinematicFaithState.Applied)
                    failures.Add($"{source}: the patched packages were not reported as patched.");
                if (CinematicFaithPatcher.Reconcile(game.Directory, true))
                    failures.Add($"{source}: applying again changed the packages.");
                if (TdGameVersionDetector.DetectTdGameVersion(game.TdGame) != version)
                    failures.Add($"{source}: the TdGame version is no longer detected as {version}.");
                using (UePackageLocator.Load(game.TdGame))
                {
                }

                // The startup check for changes from older versions must not mistake the patch for one.
                var legacy = LegacyChangeDetector.DetectTdGame(game.TdGame).Concat(LegacyChangeDetector.DetectCharacters(game.Directory)).ToList();
                if (legacy.Count > 0)
                    failures.Add($"{source}: the startup check reports {string.Join(", ", legacy.Select(change => change.Description))}.");

                // The cooked versions hold the meshes in TdGame.u, and the TdGame Fix imports them from both character packages.
                Dictionary<string, byte[]> applied = game.ReadPackages();
                bool cooked = UePackageEditor.FromBytes(originals[game.TdGame], "TdGame").IsCooked;
                var expectedChanges = new[] { (game.TdGame, cooked), (game.ThirdPerson, !cooked), (game.FirstPerson, true) };
                foreach (var (path, changes) in expectedChanges)
                {
                    if (applied[path].AsSpan().SequenceEqual(originals[path]) == changes)
                        failures.Add($"{source}: {Path.GetFileName(path)} {(changes ? "did not change" : "changed")}.");
                }
                foreach (string path in new[] { game.ThirdPerson, game.FirstPerson })
                {
                    if (!SameExportData(originals[path], applied[path]))
                        failures.Add($"{source}: {Path.GetFileName(path)} has moved export data.");
                }
                if (GloveSettings(applied[game.FirstPerson]) is var glove && glove != AppliedGlove)
                    failures.Add($"{source}: the glove material has {glove}.");
                if (applied[game.FirstPerson].Length != originals[game.FirstPerson].Length)
                    failures.Add($"{source}: {Path.GetFileName(game.FirstPerson)} grew.");

                CinematicFaithPatcher.Reconcile(game.Directory, false);

                foreach (var (path, original) in originals)
                {
                    if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))
                        failures.Add($"{source}: removing left {Path.GetFileName(path)} different from stock.");
                }
                if (CinematicFaithPatcher.Reconcile(game.Directory, false))
                    failures.Add($"{source}: removing again changed the packages.");
            }

            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        }

        [Fact(Explicit = true)]
        public void TdGamePatchesAndTheCrosshairSplice_ApplyAndRemove_AroundTheModel()
        {
            var failures = new List<string>();
            foreach (string source in StockTdGamePackages.RequireAll())
            {
                var game = new GameCopy(source, Path.Combine(_temp.Path, "game"));
                Dictionary<string, byte[]> originals = game.ReadPackages();
                if (!UePackageEditor.FromBytes(originals[game.TdGame], "TdGame").IsCooked)
                    continue;

                // The model goes on before the splices, which must then come off without disturbing it.
                CinematicFaithPatcher.Reconcile(game.Directory, true);
                byte[] modelOnly = File.ReadAllBytes(game.TdGame);
                TdGamePatcher.Reconcile(game.TdGame, true, true, true);
                HighResUIDynamicPatcher.ApplyCrosshair(game.TdGame);
                if (CinematicFaithPatcher.DetectState(game.Directory) != CinematicFaithState.Applied)
                    failures.Add($"{source}: the splices undid the model.");
                HighResUIDynamicPatcher.RemoveCrosshair(game.TdGame);
                TdGamePatcher.Remove(game.TdGame);
                if (!File.ReadAllBytes(game.TdGame).AsSpan().SequenceEqual(modelOnly))
                    failures.Add($"{source}: removing the splices did not restore the patched TdGame.u.");

                // The splices go on before the model, which must then come off without disturbing them.
                CinematicFaithPatcher.Reconcile(game.Directory, false);
                TdGamePatcher.Reconcile(game.TdGame, true, true, true);
                byte[] splicesOnly = File.ReadAllBytes(game.TdGame);
                CinematicFaithPatcher.Reconcile(game.Directory, true);
                var state = TdGamePatcher.DetectState(game.TdGame);
                if (!state.CoreApplied || !state.SensApplied || !state.ClipApplied || !state.OnlineSkipApplied)
                    failures.Add($"{source}: the model undid the TdGame.u patches.");
                CinematicFaithPatcher.Reconcile(game.Directory, false);
                if (!File.ReadAllBytes(game.TdGame).AsSpan().SequenceEqual(splicesOnly))
                    failures.Add($"{source}: removing the model did not restore the spliced TdGame.u.");
                TdGamePatcher.Remove(game.TdGame);

                foreach (var (path, original) in originals)
                {
                    if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))
                        failures.Add($"{source}: {Path.GetFileName(path)} did not return to stock.");
                }
            }

            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        }

        private static (string Parent, string Fill) GloveSettings(byte[] firstPersonPackage)
        {
            UePackageEditor firstPerson = UePackageEditor.FromBytes(firstPersonPackage, FirstPersonPackage);
            int glove = firstPerson.FindExportByPath(FirstPersonPackage + ".MI_Faith_1P_Gloves", "MaterialInstanceConstant");
            List<PropertyTag> properties = firstPerson.ReadProperties(glove, 4, out _);
            int parent = firstPerson.ReadInt32(properties.Single(tag => tag.Name == "Parent").ValueOffset);

            PropertyTag textures = properties.Single(tag => tag.Name == "TextureParameterValues");
            List<PropertyTag> fillParameter = firstPerson.ReadStructArray(glove, textures)
                .Single(element => firstPerson.ReadName(element.Single(tag => tag.Name == "ParameterName").ValueOffset) == "Southern hemisphere");
            int fill = firstPerson.ReadInt32(fillParameter.Single(tag => tag.Name == "ParameterValue").ValueOffset);

            return (firstPerson.QualifiedPath(parent), fill == 0 ? "None" : firstPerson.QualifiedPath(fill));
        }

        private static bool SameExportData(byte[] original, byte[] patched)
        {
            var before = UePackageEditor.FromBytes(original, "Original");
            var after = UePackageEditor.FromBytes(patched, "Patched");
            if (before.ExportCount != after.ExportCount)
                return false;
            for (int export = 1; export <= before.ExportCount; export++)
            {
                if (before.SerialOffset(export) != after.SerialOffset(export) || before.SerialSize(export) != after.SerialSize(export))
                    return false;
            }
            return true;
        }

        private sealed class GameCopy
        {
            public GameCopy(string tdGameSource, string directory)
            {
                if (System.IO.Directory.Exists(directory))
                    System.IO.Directory.Delete(directory, recursive: true);
                Directory = StockGameInstall.CreateGameDirectory(tdGameSource, directory);
                string cookedPc = Path.Combine(directory, "TdGame", "CookedPC");
                TdGame = Path.Combine(cookedPc, "TdGame.u");
                ThirdPerson = Path.Combine(cookedPc, "Characters", "CH_TKY_Crim_Fixer.upk");
                FirstPerson = Path.Combine(cookedPc, "Characters", "CH_TKY_Crim_Fixer_1P.upk");
            }

            public string Directory { get; }

            public string TdGame { get; }

            public string ThirdPerson { get; }

            public string FirstPerson { get; }

            public Dictionary<string, byte[]> ReadPackages() =>
                new[] { TdGame, ThirdPerson, FirstPerson }.ToDictionary(path => path, File.ReadAllBytes);
        }
    }
}
