using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Tests.TestSupport;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace MirrorsEdgeTweaks.Tests
{
    public class PhysXUpgradeHelperTests
    {
        private const uint GogBuild = 0x4965FFF1;

        // The upgrade's loader and extension both contain the name that its loader exports.
        private static readonly byte[] UpgradeLoader = "MZ\0MEShim_LoaderActive\0upgrade loader"u8.ToArray();
        private static readonly byte[] UpgradeExtension = "MZ\0MEShim_LoaderActive\0upgrade extension"u8.ToArray();
        private static readonly byte[] RuntimeLoader = "MZ\0PhysXLoader 2.8.4.6"u8.ToArray();
        private static readonly byte[] UpgradeCore = "MZ\0PhysXCore 2.8.4.6"u8.ToArray();
        private static readonly byte[] Cooking = "MZ\0PhysXCooking 2.8.4.6"u8.ToArray();
        private static readonly byte[] Cudart = "MZ\0cudart 3.0.9"u8.ToArray();

        private static readonly byte[] StockLoader = "MZ\0PhysXLoader 2.8.0.7"u8.ToArray();
        private static readonly byte[] StockExtension = "MZ\0QuickLoad extension"u8.ToArray();
        private static readonly byte[] StockCore = "MZ\0PhysXCore 2.8.0.7"u8.ToArray();

        // Matches the layout of the published asset.
        private static readonly Dictionary<string, byte[]> Bundle = new()
        {
            ["PhysXLoader_284.dll"] = RuntimeLoader,
            ["PhysXCore.dll"] = UpgradeCore,
            ["PhysXCooking.dll"] = Cooking,
            ["cudart32_30_9.dll"] = Cudart,
            ["PhysXExtensions.dll"] = UpgradeExtension,
            ["PhysXLoader.dll"] = UpgradeLoader,
        };

        // The synthetic runtime files stand in for NVIDIA's, whose hashes the helper knows.
        private static readonly Dictionary<string, string> RuntimeHashes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["PhysXLoader_284.dll"] = Sha256(RuntimeLoader),
            ["PhysXCooking.dll"] = Sha256(Cooking),
            ["cudart32_30_9.dll"] = Sha256(Cudart),
        };

        // Has its own core beside the loader, as some store layouts do.
        private static readonly Dictionary<string, byte[]> StockLayout = new()
        {
            ["PhysXLoader.dll"] = StockLoader,
            ["PhysXExtensions.dll"] = StockExtension,
            ["PhysXCore.dll"] = StockCore,
        };

        // Has no core beside the loader, as other store layouts do.
        private static readonly Dictionary<string, byte[]> CorelessLayout = new()
        {
            ["PhysXLoader.dll"] = StockLoader,
            ["PhysXExtensions.dll"] = StockExtension,
        };

        // Matches the layout of the published stock asset, with bytes that differ from the game's stock files.
        private static readonly Dictionary<string, byte[]> StockDownload = new()
        {
            ["PhysXLoader.dll"] = "MZ\0downloaded PhysXLoader 2.8.0.7"u8.ToArray(),
            ["PhysXExtensions.dll"] = "MZ\0downloaded QuickLoad extension"u8.ToArray(),
            ["PhysXCore.dll"] = "MZ\0downloaded PhysXCore 2.8.0.7"u8.ToArray(),
        };

        [Fact]
        public void Install_IntoAStockFolder_SavesTheStockFiles_AndInstallsTheBundleWithoutASettingsFile()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, new Dictionary<string, byte[]>(StockLayout) { ["cudart32_30_9.dll"] = Cudart });

            PhysXUpgradeHelper.Install(zip, game);

            foreach (var (name, bytes) in Bundle)
                Assert.Equal(bytes, ReadBinaries(game, name));
            AssertFiles(Backup(game), "PhysXCore.dll", "PhysXExtensions.dll", "PhysXLoader.dll", "readme.txt");
            foreach (var (name, bytes) in StockLayout)
                Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(Backup(game), name)));
            Assert.False(File.Exists(Path.Combine(Binaries(game), "physx_shim.ini")));
            Assert.Equal([Binaries(game)], Directory.GetDirectories(game));
            Assert.Equal(PhysXUpgradeState.Installed, PhysXUpgradeHelper.Detect(Binaries(game)));
        }

        [Fact]
        public void Install_KeepsAnExistingSettingsFile()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            string settings = Path.Combine(Binaries(game), "physx_shim.ini");
            File.WriteAllText(settings, "Log = on");

            PhysXUpgradeHelper.Install(zip, game);

            Assert.Equal("Log = on", File.ReadAllText(settings));
        }

        [Fact]
        public void Install_RejectsAnIncompleteDownload_WithoutChangingTheGameFiles()
        {
            using var temp = new TempDirectory();
            var incomplete = new Dictionary<string, byte[]>(Bundle);
            incomplete.Remove("PhysXCore.dll");
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, incomplete);
            string game = CreateGame(temp.Path, StockLayout);
            var before = Snapshot(game);

            Assert.Throws<UserFacingException>(() => PhysXUpgradeHelper.Install(zip, game));

            Assert.Equal(before, Snapshot(game));
            Assert.Equal([Binaries(game)], Directory.GetDirectories(game));
        }

        [Fact]
        public void Install_RejectsADownloadWithoutTheUpgradesLoader_WithoutChangingTheGameFiles()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName,
                new Dictionary<string, byte[]>(Bundle) { ["PhysXLoader.dll"] = StockLoader });
            string game = CreateGame(temp.Path, StockLayout);
            var before = Snapshot(game);

            Assert.Throws<UserFacingException>(() => PhysXUpgradeHelper.Install(zip, game));

            Assert.Equal(before, Snapshot(game));
            Assert.Equal([Binaries(game)], Directory.GetDirectories(game));
        }

        [Fact]
        public void Install_RejectsAnUnknownBuild_WithoutChangingTheGameFiles()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout, build: 0x4965FFF2);
            var before = Snapshot(game);

            Assert.Throws<UserFacingException>(() => PhysXUpgradeHelper.Install(zip, game));

            Assert.Equal(before, Snapshot(game));
            Assert.Equal([Binaries(game)], Directory.GetDirectories(game));
        }

        [Fact]
        public void Install_RefusesAFolderWhereAnotherModReplacedTheLoader_WithoutChangingTheGameFiles()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            InstallOtherModLoader(game);
            var before = Snapshot(game);

            Assert.Throws<UserFacingException>(() => PhysXUpgradeHelper.Install(zip, game));

            Assert.Equal(before, Snapshot(game));
            Assert.Equal([Binaries(game)], Directory.GetDirectories(game));
            Assert.Equal(PhysXUpgradeState.OtherMod, PhysXUpgradeHelper.Detect(Binaries(game)));
        }

        [Fact]
        public void Uninstall_RefusesWhenAnotherModReplacedTheUpgradesLoader_WithoutChangingTheGameFiles()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            InstallOtherModLoader(game);
            var before = Snapshot(game);

            Assert.Throws<UserFacingException>(() => PhysXUpgradeHelper.Uninstall(Binaries(game), null, RuntimeHashes));

            Assert.Equal(before, Snapshot(game));
        }

        [Fact]
        public void Install_AgainOverAnInstall_KeepsTheOriginalBackup()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            var backup = Snapshot(Backup(game));

            PhysXUpgradeHelper.Install(zip, game);

            Assert.Equal(backup, Snapshot(Backup(game)));
            Assert.Equal(PhysXUpgradeState.Installed, PhysXUpgradeHelper.Detect(Binaries(game)));
        }

        // A verify on a layout with its own core puts back the stock loader, extension and core together.
        [Fact]
        public void Install_AfterAVerifyPutBackTheStockFiles_KeepsTheOriginalBackup()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            var backup = Snapshot(Backup(game));
            WriteBinaries(game, StockLayout);
            Assert.Equal(PhysXUpgradeState.PartlyRemoved, PhysXUpgradeHelper.Detect(Binaries(game)));

            PhysXUpgradeHelper.Install(zip, game);

            Assert.Equal(backup, Snapshot(Backup(game)));
            Assert.Equal(PhysXUpgradeState.Installed, PhysXUpgradeHelper.Detect(Binaries(game)));
        }

        // A verify on a layout without PhysXLoader.dll beside the exe leaves the upgrade's loader and puts back the rest.
        [Fact]
        public void Install_OverAnIncompleteInstall_KeepsTheOriginalBackup()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            var backup = Snapshot(Backup(game));
            WriteBinaries(game, new Dictionary<string, byte[]> { ["PhysXExtensions.dll"] = StockExtension, ["PhysXCore.dll"] = StockCore });
            Assert.Equal(PhysXUpgradeState.Incomplete, PhysXUpgradeHelper.Detect(Binaries(game)));

            PhysXUpgradeHelper.Install(zip, game);

            Assert.Equal(backup, Snapshot(Backup(game)));
            Assert.Equal(UpgradeCore, ReadBinaries(game, "PhysXCore.dll"));
            Assert.Equal(PhysXUpgradeState.Installed, PhysXUpgradeHelper.Detect(Binaries(game)));
        }

        [Fact]
        public void Install_ReplacesACopyThatAnInterruptedInstallLeftUnfinished()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            Directory.CreateDirectory(Backup(game));
            File.WriteAllBytes(Path.Combine(Backup(game), "PhysXCore.dll.metweaks.tmp"), StockCore[..3]);

            PhysXUpgradeHelper.Install(zip, game);

            Assert.Equal(StockCore, File.ReadAllBytes(Path.Combine(Backup(game), "PhysXCore.dll")));
            AssertFiles(Backup(game), "PhysXCore.dll", "PhysXExtensions.dll", "PhysXLoader.dll", "readme.txt");
        }

        [Fact]
        public void Uninstall_RestoresTheBackup_AndLeavesTheFolderAsItStarted()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            string extension = Path.Combine(Binaries(game), "PhysXExtensions.dll");
            File.SetAttributes(extension, FileAttributes.ReadOnly);
            var before = Snapshot(game);
            PhysXUpgradeHelper.Install(zip, game);
            File.WriteAllText(Path.Combine(Binaries(game), "physx_shim.ini"), "Log = on");
            File.WriteAllText(Path.Combine(Binaries(game), "physx_shim.log"), "core: bundled 2.8.4.6");
            File.WriteAllBytes(Path.Combine(Backup(game), "PhysXCooking.dll.metweaks.tmp"), Cooking[..3]);
            File.WriteAllBytes(Path.Combine(Binaries(game), "PhysXLoader.dll.metweaks.tmp"), StockLoader[..3]);
            File.SetAttributes(Path.Combine(Binaries(game), "PhysXLoader_284.dll"), FileAttributes.ReadOnly);

            PhysXUpgradeHelper.Uninstall(Binaries(game), null, RuntimeHashes);

            Assert.Equal(before, Snapshot(game));
            Assert.False(Directory.Exists(Backup(game)));
            File.SetAttributes(extension, FileAttributes.Normal);
        }

        [Fact]
        public void Uninstall_FromALayoutWithoutACore_DeletesTheUpgradesCore()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, CorelessLayout);
            var before = Snapshot(game);
            PhysXUpgradeHelper.Install(zip, game);

            PhysXUpgradeHelper.Uninstall(Binaries(game), null, RuntimeHashes);

            Assert.Equal(before, Snapshot(game));
        }

        // On a layout without its own core, a verify leaves the upgrade's core beside the stock loader.
        [Fact]
        public void Uninstall_AfterAVerifyPutBackTheStockLoader_RestoresTheBackupAndRemovesTheLeftovers()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, CorelessLayout);
            var before = Snapshot(game);
            PhysXUpgradeHelper.Install(zip, game);
            WriteBinaries(game, CorelessLayout);
            Assert.Equal(PhysXUpgradeState.PartlyRemoved, PhysXUpgradeHelper.Detect(Binaries(game)));
            Assert.True(PhysXUpgradeHelper.HasUsableBackup(Binaries(game)));

            PhysXUpgradeHelper.Uninstall(Binaries(game), null, RuntimeHashes);

            Assert.Equal(before, Snapshot(game));
        }

        [Fact]
        public void HasUsableBackup_IsFalse_WithoutABackupFolder()
        {
            using var temp = new TempDirectory();
            string game = CreateGame(temp.Path, StockLayout);

            Assert.False(PhysXUpgradeHelper.HasUsableBackup(Binaries(game)));
        }

        [Fact]
        public void HasUsableBackup_IsFalse_WithoutTheStockExtension()
        {
            using var temp = new TempDirectory();
            string game = CreateGame(temp.Path, StockLayout);
            WriteBackup(game, new Dictionary<string, byte[]> { ["PhysXLoader.dll"] = StockLoader, ["PhysXCore.dll"] = StockCore });

            Assert.False(PhysXUpgradeHelper.HasUsableBackup(Binaries(game)));
        }

        [Theory]
        [InlineData("PhysXExtensions.dll")]
        [InlineData("PhysXLoader.dll")]
        public void HasUsableBackup_IsFalse_WhenTheBackupHoldsAnUpgradeDll(string upgradeFileName)
        {
            using var temp = new TempDirectory();
            string game = CreateGame(temp.Path, StockLayout);
            WriteBackup(game, new Dictionary<string, byte[]>(StockLayout) { [upgradeFileName] = Bundle[upgradeFileName] });

            Assert.False(PhysXUpgradeHelper.HasUsableBackup(Binaries(game)));
        }

        [Fact]
        public void HasUsableBackup_IsTrue_ForAStockExtensionWithoutALoaderOrCore()
        {
            using var temp = new TempDirectory();
            string game = CreateGame(temp.Path, StockLayout);
            WriteBackup(game, new Dictionary<string, byte[]> { ["PhysXExtensions.dll"] = StockExtension });

            Assert.True(PhysXUpgradeHelper.HasUsableBackup(Binaries(game)));
        }

        [Fact]
        public void Uninstall_WithoutABackup_ReplacesTheUpgradesFilesWithTheStockDownload()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string stockZip = WriteZip(temp.Path, PhysXUpgradeHelper.StockAssetFileName, StockDownload);
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            Directory.Delete(Backup(game), recursive: true);
            File.WriteAllText(Path.Combine(Binaries(game), "physx_shim.log"), "core: bundled 2.8.4.6");

            PhysXUpgradeHelper.Uninstall(Binaries(game), stockZip, RuntimeHashes);

            AssertFiles(Binaries(game), "MirrorsEdge.exe", "PhysXCore.dll", "PhysXExtensions.dll", "PhysXLoader.dll");
            foreach (var (name, bytes) in StockDownload)
                Assert.Equal(bytes, ReadBinaries(game, name));
        }

        // On a layout without its own core, a verify puts back the stock loader and extension and leaves the upgrade's core.
        [Fact]
        public void Uninstall_WithAnUnusableBackup_KeepsTheStockFilesThatAVerifyPutBack()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string stockZip = WriteZip(temp.Path, PhysXUpgradeHelper.StockAssetFileName, StockDownload);
            string game = CreateGame(temp.Path, CorelessLayout);
            PhysXUpgradeHelper.Install(zip, game);
            WriteBinaries(game, CorelessLayout);
            WriteBackup(game, new Dictionary<string, byte[]> { ["PhysXExtensions.dll"] = UpgradeExtension });

            PhysXUpgradeHelper.Uninstall(Binaries(game), stockZip, RuntimeHashes);

            AssertFiles(Binaries(game), "MirrorsEdge.exe", "PhysXCore.dll", "PhysXExtensions.dll", "PhysXLoader.dll");
            Assert.Equal(StockLoader, ReadBinaries(game, "PhysXLoader.dll"));
            Assert.Equal(StockExtension, ReadBinaries(game, "PhysXExtensions.dll"));
            Assert.Equal(StockDownload["PhysXCore.dll"], ReadBinaries(game, "PhysXCore.dll"));
            Assert.False(Directory.Exists(Backup(game)));
        }

        [Fact]
        public void Uninstall_WithoutABackup_KeepsARuntimeFileThatIsNotTheBundles()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string stockZip = WriteZip(temp.Path, PhysXUpgradeHelper.StockAssetFileName, StockDownload);
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            Directory.Delete(Backup(game), recursive: true);
            byte[] otherCooking = "MZ\0another PhysXCooking"u8.ToArray();
            WriteBinaries(game, new Dictionary<string, byte[]> { ["PhysXCooking.dll"] = otherCooking });

            PhysXUpgradeHelper.Uninstall(Binaries(game), stockZip, RuntimeHashes);

            AssertFiles(Binaries(game), "MirrorsEdge.exe", "PhysXCooking.dll", "PhysXCore.dll", "PhysXExtensions.dll", "PhysXLoader.dll");
            Assert.Equal(otherCooking, ReadBinaries(game, "PhysXCooking.dll"));
        }

        [Fact]
        public void Uninstall_WithoutABackupOrAStockDownload_ThrowsAndChangesNothing()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            Directory.Delete(Backup(game), recursive: true);
            var before = Snapshot(game);

            Assert.Throws<InvalidOperationException>(() => PhysXUpgradeHelper.Uninstall(Binaries(game), null, RuntimeHashes));

            Assert.Equal(before, Snapshot(game));
        }

        [Fact]
        public void Uninstall_RejectsAnIncompleteStockDownload_WithoutChangingTheGameFiles()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            var incomplete = new Dictionary<string, byte[]>(StockDownload);
            incomplete.Remove("PhysXCore.dll");
            string stockZip = WriteZip(temp.Path, PhysXUpgradeHelper.StockAssetFileName, incomplete);
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            Directory.Delete(Backup(game), recursive: true);
            var before = Snapshot(game);

            Assert.Throws<UserFacingException>(() => PhysXUpgradeHelper.Uninstall(Binaries(game), stockZip, RuntimeHashes));

            Assert.Equal(before, Snapshot(game));
        }

        [Fact]
        public void Uninstall_RejectsAStockDownloadWithTheUpgradesLoader_WithoutChangingTheGameFiles()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string stockZip = WriteZip(temp.Path, PhysXUpgradeHelper.StockAssetFileName,
                new Dictionary<string, byte[]>(StockDownload) { ["PhysXLoader.dll"] = UpgradeLoader });
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            Directory.Delete(Backup(game), recursive: true);
            var before = Snapshot(game);

            Assert.Throws<UserFacingException>(() => PhysXUpgradeHelper.Uninstall(Binaries(game), stockZip, RuntimeHashes));

            Assert.Equal(before, Snapshot(game));
        }

        [Fact]
        public void Detect_IsNotInstalled_InAStockFolder()
        {
            using var temp = new TempDirectory();
            string game = CreateGame(temp.Path, StockLayout);

            Assert.Equal(PhysXUpgradeState.NotInstalled, PhysXUpgradeHelper.Detect(Binaries(game)));
        }

        [Fact]
        public void Detect_IsIncomplete_WhenAFileOfTheUpgradeIsMissing()
        {
            using var temp = new TempDirectory();
            string zip = WriteZip(temp.Path, PhysXUpgradeHelper.AssetFileName, Bundle);
            string game = CreateGame(temp.Path, StockLayout);
            PhysXUpgradeHelper.Install(zip, game);
            File.Delete(Path.Combine(Binaries(game), "PhysXLoader_284.dll"));

            Assert.Equal(PhysXUpgradeState.Incomplete, PhysXUpgradeHelper.Detect(Binaries(game)));
        }

        [Theory]
        [InlineData("Another PhysX Mod", true)]
        [InlineData(" PhysXLoader Dynamic Link Library", false)]
        [InlineData("Mirror's Edge PhysX SSE2 Upgrade", false)]
        [InlineData(" ", false)]
        [InlineData(null, false)]
        public void IsOtherModLoaderProduct_IsTrueForAProductThatIsNeitherNvidiasLoaderNorTheUpgrade(string? product, bool expected)
        {
            Assert.Equal(expected, PhysXUpgradeHelper.IsOtherModLoaderProduct(product));
        }

        [Theory]
        [InlineData("Mirror's Edge PhysX SSE2 Upgrade", true)]
        [InlineData("MIRROR'S EDGE PHYSX", true)]
        [InlineData(" PhysXLoader Dynamic Link Library", false)]
        [InlineData(null, false)]
        public void IsUpgradeProduct_ComparesTheStartOfTheProductName(string? product, bool expected)
        {
            Assert.Equal(expected, PhysXUpgradeHelper.IsUpgradeProduct(product));
        }

        [Theory]
        [InlineData(2, 8, 0, true)]
        [InlineData(2, 8, 4, false)]
        [InlineData(0, 0, 0, false)]
        public void IsStockCoreVersion_IsTrueOnlyForThe280Sdk(int major, int minor, int build, bool expected)
        {
            Assert.Equal(expected, PhysXUpgradeHelper.IsStockCoreVersion(major, minor, build));
        }

        [Theory]
        [InlineData(2, 8, 4, 12, true)]
        [InlineData(2, 8, 4, 10, true)]
        [InlineData(2, 8, 4, 6, false)]
        [InlineData(2, 8, 0, 46, false)]
        [InlineData(0, 0, 0, 0, false)]
        public void IsAcceptedSystemCoreVersion_AcceptsThe284BuildsFrom10On(int major, int minor, int build, int privatePart, bool expected)
        {
            Assert.Equal(expected, PhysXUpgradeHelper.IsAcceptedSystemCoreVersion(major, minor, build, privatePart));
        }

        [Theory]
        [InlineData(0x4965FFF1u, true)]
        [InlineData(0x4965BEECu, true)]
        [InlineData(0x494014DAu, true)]
        [InlineData(0x498FF864u, true)]
        [InlineData(0x4965FFF2u, false)]
        public void IsSupportedBuild_KnowsTheFourBuildsByTheirTimestamp(uint timestamp, bool expected)
        {
            using var temp = new TempDirectory();
            string exe = Path.Combine(temp.Path, "MirrorsEdge.exe");
            File.WriteAllBytes(exe, Exe(timestamp));

            Assert.Equal(expected, PhysXUpgradeHelper.IsSupportedBuild(exe));
        }

        [Fact]
        public void ReadPeTimestamp_IsNull_ForAFileThatIsNotAPeImage()
        {
            using var temp = new TempDirectory();
            string text = Path.Combine(temp.Path, "notes.txt");
            File.WriteAllText(text, "not an executable");
            string truncated = Path.Combine(temp.Path, "truncated.exe");
            File.WriteAllBytes(truncated, Exe(GogBuild)[..0x84]);

            Assert.Null(PhysXUpgradeHelper.ReadPeTimestamp(text));
            Assert.Null(PhysXUpgradeHelper.ReadPeTimestamp(truncated));
        }

        private static string CreateGame(string root, IReadOnlyDictionary<string, byte[]> files, uint build = GogBuild)
        {
            string game = Path.Combine(root, "game");
            Directory.CreateDirectory(Binaries(game));
            File.WriteAllBytes(Path.Combine(Binaries(game), "MirrorsEdge.exe"), Exe(build));
            WriteBinaries(game, files);
            return game;
        }

        // Builds the start of a PE image, which is all the build check reads.
        private static byte[] Exe(uint timestamp)
        {
            byte[] exe = new byte[0x200];
            exe[0] = (byte)'M';
            exe[1] = (byte)'Z';
            BinaryPrimitives.WriteInt32LittleEndian(exe.AsSpan(0x3C), 0x80);
            "PE\0\0"u8.CopyTo(exe.AsSpan(0x80));
            BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x88), timestamp);
            return exe;
        }

        private static string WriteZip(string directory, string fileName, IReadOnlyDictionary<string, byte[]> files)
        {
            string zip = Path.Combine(directory, fileName);
            using ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create);
            archive.CreateEntry("Binaries/");
            foreach (var (name, bytes) in files)
            {
                using Stream stream = archive.CreateEntry("Binaries/" + name).Open();
                stream.Write(bytes);
            }
            return zip;
        }

        // Windows' version.dll names a product other than NVIDIA's loader, as another mod's loader does.
        private static void InstallOtherModLoader(string game) =>
            File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), Path.Combine(Binaries(game), "PhysXLoader.dll"), overwrite: true);

        private static string Binaries(string game) => Path.Combine(game, "Binaries");

        private static string Backup(string game) => Path.Combine(game, "Binaries", "PhysXStockBackup");

        private static byte[] ReadBinaries(string game, string fileName) => File.ReadAllBytes(Path.Combine(Binaries(game), fileName));

        private static void WriteBinaries(string game, IReadOnlyDictionary<string, byte[]> files)
        {
            foreach (var (name, bytes) in files)
                File.WriteAllBytes(Path.Combine(Binaries(game), name), bytes);
        }

        private static void WriteBackup(string game, IReadOnlyDictionary<string, byte[]> files)
        {
            Directory.CreateDirectory(Backup(game));
            foreach (var (name, bytes) in files)
                File.WriteAllBytes(Path.Combine(Backup(game), name), bytes);
        }

        private static void AssertFiles(string directory, params string[] expected) =>
            Assert.Equal(
                expected.Order(StringComparer.Ordinal),
                Directory.GetFiles(directory).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));

        // Maps each file under the directory to a hash of its contents, so a test can tell that nothing changed.
        private static Dictionary<string, string> Snapshot(string directory) =>
            Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .ToDictionary(path => Path.GetRelativePath(directory, path), path => Sha256(File.ReadAllBytes(path)));

        private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    }
}
