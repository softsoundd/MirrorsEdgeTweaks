using Microsoft.Win32;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace MirrorsEdgeTweaks.Helpers
{
    public enum PhysXUpgradeState
    {
        NotInstalled,
        Installed,
        // The upgrade's loader is installed, but a file it needs is missing or a store verify has put a stock file back.
        Incomplete,
        // The stock loader is back, usually after a store verify or update, but some of the upgrade's files remain.
        PartlyRemoved,
        // Another mod has replaced PhysXLoader.dll.
        OtherMod
    }

    public static class PhysXUpgradeHelper
    {
        public const string AssetFileName = "PhysXSSE2Upgrade.zip";

        // Holds the stock PhysXLoader.dll, PhysXExtensions.dll and PhysXCore.dll, for an uninstall without a usable backup.
        public const string StockAssetFileName = "PhysXStockRestore.zip";

        internal const string OtherModMessage =
            "Another mod has replaced PhysXLoader.dll in the game's Binaries folder. Uninstall that mod first, then try again.";

        private const string LoaderFileName = "PhysXLoader.dll";
        private const string ExtensionFileName = "PhysXExtensions.dll";
        private const string CoreFileName = "PhysXCore.dll";
        private const string RuntimeLoaderFileName = "PhysXLoader_284.dll";
        private const string BackupDirectoryName = "PhysXStockBackup";
        private const string BackupNoteFileName = "readme.txt";
        private const string StagingDirectoryName = ".metweaks-physx-staging";
        private const string PartialFileSuffix = ".metweaks.tmp";
        private const string UpgradeProductPrefix = "Mirror's Edge PhysX";

        // NVIDIA's loaders, including the stock AGEIA builds, name this as their product.
        private const string NvidiaLoaderProduct = "PhysXLoader";

        // The upgrade's 32-bit loader reads this key through the 32-bit registry view.
        private const string SystemCoreTableKey = @"SOFTWARE\NVIDIA Corporation\PhysXUpdateLoader\DllTable\";

        // The runtime goes in first and the loader last, so an interrupted install never leaves the loader without its runtime.
        private static readonly string[] BundleFileNames =
        {
            RuntimeLoaderFileName,
            CoreFileName,
            "PhysXCooking.dll",
            "cudart32_30_9.dll",
            ExtensionFileName,
            LoaderFileName,
        };

        private static readonly string[] StockFileNames = { CoreFileName, ExtensionFileName, LoaderFileName };

        // Only the upgrade's loader reads and writes these.
        private static readonly string[] SettingsFileNames = { "physx_shim.ini", "physx_shim.log" };

        // Only the upgrade's DLLs contain this name, which its loader exports.
        private static readonly byte[] UpgradeMarker = Encoding.ASCII.GetBytes("MEShim_LoaderActive");

        // The upgrade's loader ends the game in any other build of MirrorsEdge.exe.
        private static readonly HashSet<uint> SupportedBuildTimestamps = new()
        {
            0x4965FFF1, // 1.0.1.0 (Steam, GOG, EA app)
            0x4965BEEC, // 1.0.1.0 (retail disc)
            0x494014DA, // 1.0.0.0 (retail disc)
            0x498FF864, // 1.1.0.0 (Pure Time Trials map pack)
        };

        // An uninstall without a usable backup deletes these files only when their hashes match.
        // A bundle with other builds of these files needs their hashes here.
        private static readonly IReadOnlyDictionary<string, string> BundledRuntimeHashes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [RuntimeLoaderFileName] = "DB9EA1334A6364C4D02C2E3FE826AB48FB6B07242FFF00BD41FEB17524FDE4DE",
                ["PhysXCooking.dll"] = "C6A1A1F4127BEF756E8628775DE18C57F93BB7CCE22403EFB3B519EA1F26A28D",
                ["cudart32_30_9.dll"] = "08C137F66758B6C342C0DD32FA45E8FC8C9F0C287997E46E515610C2AA84D0ED",
            };

        // The upgrade's loader runs PhysX on the GPU only with one of these System Software cores, so this list must match the loader's.
        private static readonly string[] SystemCoreGuids =
        {
            "62849F71-B304-487f-BA78-82D8704BAB07", // 2.8.4.12
            "B7525822-D374-43c2-8843-B1E4CC1EB042", // 2.8.4.12
            "26097F37-C68B-4fc0-AA37-6FE164B5308A", // 2.8.4.10
        };

        public static PhysXUpgradeState Detect(string binariesDirectory)
        {
            if (HasUpgradeMarker(Path.Combine(binariesDirectory, LoaderFileName)))
                return IsCompleteInstall(binariesDirectory) ? PhysXUpgradeState.Installed : PhysXUpgradeState.Incomplete;

            if (HasOtherModLoader(binariesDirectory))
                return PhysXUpgradeState.OtherMod;

            bool leftovers = File.Exists(Path.Combine(binariesDirectory, RuntimeLoaderFileName))
                || Directory.Exists(Path.Combine(binariesDirectory, BackupDirectoryName));
            return leftovers ? PhysXUpgradeState.PartlyRemoved : PhysXUpgradeState.NotInstalled;
        }

        public static void EnsureInstallable(string binariesDirectory)
        {
            if (!IsSupportedBuild(Path.Combine(binariesDirectory, "MirrorsEdge.exe")))
                throw new UserFacingException(
                    "The PhysX SSE2 Upgrade does not support this version of MirrorsEdge.exe, so nothing was changed. " +
                    "It supports versions 1.0.0.0, 1.0.1.0 and 1.1.0.0 of the game from Steam, GOG, the EA app and retail discs.");

            if (HasOtherModLoader(binariesDirectory))
                throw new UserFacingException(OtherModMessage);
        }

        // The upgrade runs on its defaults without a physx_shim.ini, so none is installed.
        public static void Install(string zipPath, string gameDirectory)
        {
            string binaries = Path.Combine(gameDirectory, "Binaries");
            EnsureInstallable(binaries);

            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            if (BundleFileNames.Any(name => FindEntry(archive, name) == null))
                throw new UserFacingException("The PhysX SSE2 Upgrade download is incomplete. Please try again later.");

            // The staging folder sits in the game directory, so moving its files into Binaries renames them rather than copying them.
            string staging = Path.Combine(gameDirectory, StagingDirectoryName);
            ReadOnlyFileHelper.DeleteDirectory(staging);
            try
            {
                Directory.CreateDirectory(staging);
                foreach (string name in BundleFileNames)
                    FindEntry(archive, name)!.ExtractToFile(Path.Combine(staging, name));

                if (!HasUpgradeMarker(Path.Combine(staging, LoaderFileName)))
                    throw new UserFacingException("The PhysX SSE2 Upgrade download holds the wrong PhysXLoader.dll. Please try again later.");

                BackUpStockFiles(binaries, staging);
                foreach (string name in BundleFileNames)
                    ReadOnlyFileHelper.MoveOverwriting(Path.Combine(staging, name), Path.Combine(binaries, name));
            }
            finally
            {
                // A failed cleanup must not hide the install's own error, and the next install removes the folder.
                try { ReadOnlyFileHelper.DeleteDirectory(staging); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }

        // The upgrade always replaces PhysXExtensions.dll, which the game cannot start without, so a backup without one is incomplete.
        // A backup can lack PhysXLoader.dll and PhysXCore.dll, because some layouts have neither beside MirrorsEdge.exe.
        public static bool HasUsableBackup(string binariesDirectory)
        {
            string backup = Path.Combine(binariesDirectory, BackupDirectoryName);
            return File.Exists(Path.Combine(backup, ExtensionFileName))
                && !EnumerateBackedUpFiles(backup).Any(IsUpgradeFile);
        }

        // Restores the backup when it is usable.
        // Otherwise restores the stock files from stockZipPath, a download of StockAssetFileName.
        public static void Uninstall(string binariesDirectory, string? stockZipPath) =>
            Uninstall(binariesDirectory, stockZipPath, BundledRuntimeHashes);

        internal static void Uninstall(string binariesDirectory, string? stockZipPath, IReadOnlyDictionary<string, string> runtimeHashes)
        {
            if (HasOtherModLoader(binariesDirectory))
                throw new UserFacingException(OtherModMessage);

            string backup = Path.Combine(binariesDirectory, BackupDirectoryName);
            if (HasUsableBackup(binariesDirectory))
                RestoreBackup(binariesDirectory, backup);
            else
                RestoreStockFiles(binariesDirectory,
                    stockZipPath ?? throw new InvalidOperationException("The stock PhysX files have no usable backup, and none were downloaded."),
                    runtimeHashes);

            ReadOnlyFileHelper.DeleteDirectory(backup);
            foreach (string name in SettingsFileNames)
                ReadOnlyFileHelper.DeleteFile(Path.Combine(binariesDirectory, name));

            // An interrupted uninstall can leave unfinished copies beside the files it restores.
            foreach (string name in BundleFileNames)
                ReadOnlyFileHelper.DeleteFile(Path.Combine(binariesDirectory, name + PartialFileSuffix));
        }

        // Returns true when an NVIDIA graphics driver is installed but no System Software core that the upgrade accepts is registered.
        public static bool NeedsSystemSoftware() => HasNvidiaCudaDriver() && !HasSystemSoftwareCore();

        internal static bool IsAcceptedSystemCoreVersion(int major, int minor, int build, int privatePart) =>
            major == 2 && minor == 8 && build == 4 && privatePart >= 10;

        internal static bool IsUpgradeProduct(string? productName) =>
            productName?.Trim().StartsWith(UpgradeProductPrefix, StringComparison.OrdinalIgnoreCase) == true;

        // A loader without a product name counts as stock, and the backup still restores it.
        internal static bool IsOtherModLoaderProduct(string? productName) =>
            !string.IsNullOrWhiteSpace(productName)
            && !productName.Contains(NvidiaLoaderProduct, StringComparison.OrdinalIgnoreCase)
            && !IsUpgradeProduct(productName);

        internal static bool IsStockCoreVersion(int major, int minor, int build) => major == 2 && minor == 8 && build == 0;

        internal static bool IsSupportedBuild(string exePath) =>
            ReadPeTimestamp(exePath) is { } timestamp && SupportedBuildTimestamps.Contains(timestamp);

        // Returns null when the file is not a PE image.
        internal static uint? ReadPeTimestamp(string exePath)
        {
            using var stream = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> dosHeader = stackalloc byte[0x40];
            if (stream.ReadAtLeast(dosHeader, dosHeader.Length, throwOnEndOfStream: false) < dosHeader.Length
                || dosHeader[0] != (byte)'M' || dosHeader[1] != (byte)'Z')
                return null;

            int peOffset = BinaryPrimitives.ReadInt32LittleEndian(dosHeader[0x3C..]);
            Span<byte> peHeader = stackalloc byte[12];
            if (peOffset < dosHeader.Length || peOffset > stream.Length - peHeader.Length)
                return null;

            stream.Position = peOffset;
            if (stream.ReadAtLeast(peHeader, peHeader.Length, throwOnEndOfStream: false) < peHeader.Length
                || !peHeader[..4].SequenceEqual("PE\0\0"u8))
                return null;

            // The COFF header's TimeDateStamp follows the "PE\0\0" signature, the machine and the section count.
            return BinaryPrimitives.ReadUInt32LittleEndian(peHeader[8..]);
        }

        // A store verify can put the stock extension or core back beside the upgrade's loader, which cannot run with either.
        private static bool IsCompleteInstall(string binariesDirectory) =>
            BundleFileNames.All(name => File.Exists(Path.Combine(binariesDirectory, name)))
            && IsUpgradeFile(Path.Combine(binariesDirectory, ExtensionFileName))
            && !IsStockCore(Path.Combine(binariesDirectory, CoreFileName));

        // The game is 32-bit, so its GPU PhysX runs through the 32-bit CUDA driver that NVIDIA's graphics driver installs.
        private static bool HasNvidiaCudaDriver() =>
            File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "nvcuda.dll"));

        // Applies the loader's own rule, which needs dll_path to be a plain string naming an existing 2.8.4.10 or later core.
        private static bool HasSystemSoftwareCore()
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            foreach (string guid in SystemCoreGuids)
            {
                using RegistryKey? key = baseKey.OpenSubKey(SystemCoreTableKey + guid);
                if (key?.GetValue("dll_path") is not string path
                    || key.GetValueKind("dll_path") != RegistryValueKind.String
                    || !File.Exists(path))
                    continue;

                FileVersionInfo version = FileVersionInfo.GetVersionInfo(path);
                if (IsAcceptedSystemCoreVersion(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart, version.FilePrivatePart))
                    return true;
            }
            return false;
        }

        private static bool HasOtherModLoader(string binariesDirectory)
        {
            string loader = Path.Combine(binariesDirectory, LoaderFileName);
            return File.Exists(loader)
                && IsOtherModLoaderProduct(FileVersionInfo.GetVersionInfo(loader).ProductName)
                && !HasUpgradeMarker(loader);
        }

        // Keeps the copy that an earlier install saved, so a reinstall after a store verify still has the original files.
        // A folder whose loader is already the upgrade's has no stock loader or extension left to save.
        private static void BackUpStockFiles(string binariesDirectory, string stagingDirectory)
        {
            if (HasUpgradeMarker(Path.Combine(binariesDirectory, LoaderFileName)))
                return;

            string backup = Path.Combine(binariesDirectory, BackupDirectoryName);
            Directory.CreateDirectory(backup);
            string note = Path.Combine(backup, BackupNoteFileName);
            if (!File.Exists(note))
            {
                File.WriteAllLines(note, new[]
                {
                    "Stock files replaced by the Mirror's Edge PhysX SSE2 Upgrade.",
                    "Uninstalling the upgrade in Mirror's Edge Tweaks restores them and removes this folder.",
                });
            }

            foreach (string name in BundleFileNames)
            {
                string stock = Path.Combine(binariesDirectory, name);
                string saved = Path.Combine(backup, name);
                if (!File.Exists(stock) || IsUpgradeFile(stock) || IsSameContent(stock, Path.Combine(stagingDirectory, name)))
                    continue;

                // An upgrade DLL in the backup is never a stock file, so the file in Binaries replaces it.
                if (File.Exists(saved) && !IsUpgradeFile(saved))
                    continue;

                ReplaceAtomically(saved, partial => File.Copy(stock, partial));
            }
        }

        // Stock files go back first, so the game can start at every point of the removal.
        private static void RestoreBackup(string binariesDirectory, string backupDirectory)
        {
            var restored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string saved in EnumerateBackedUpFiles(backupDirectory).ToList())
            {
                string name = Path.GetFileName(saved);
                ReplaceAtomically(Path.Combine(binariesDirectory, name), partial => File.Copy(saved, partial));
                restored.Add(name);
            }

            foreach (string name in BundleFileNames.Where(name => !restored.Contains(name)))
                ReadOnlyFileHelper.DeleteFile(Path.Combine(binariesDirectory, name));
        }

        // Replaces only the upgrade's loader, extension and core, so stock files that a store verify has put back stay as they are.
        // The stock core replaces the upgrade's even on layouts that had none, so the game starts without NVIDIA's PhysX System Software.
        private static void RestoreStockFiles(string binariesDirectory, string stockZipPath, IReadOnlyDictionary<string, string> runtimeHashes)
        {
            using ZipArchive archive = ZipFile.OpenRead(stockZipPath);
            var entries = StockFileNames.ToDictionary(name => name, name => FindEntry(archive, name)
                ?? throw new UserFacingException("The download of the original PhysX files is incomplete. Please try again later."));
            if (ContainsUpgradeMarker(entries[LoaderFileName]))
                throw new UserFacingException("The download of the original PhysX files holds the wrong PhysXLoader.dll. Please try again later.");

            foreach (string name in StockFileNames)
            {
                string target = Path.Combine(binariesDirectory, name);
                if (!File.Exists(target) || IsUpgradeCopy(name, target))
                    ReplaceAtomically(target, partial => entries[name].ExtractToFile(partial));
            }

            foreach (var (name, hash) in runtimeHashes)
            {
                string path = Path.Combine(binariesDirectory, name);
                if (File.Exists(path) && Sha256Of(path).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    ReadOnlyFileHelper.DeleteFile(path);
            }
        }

        // The stock loader cannot run a core that is not a 2.8.0 build, so such a core counts as the upgrade's.
        private static bool IsUpgradeCopy(string name, string path) =>
            name.Equals(CoreFileName, StringComparison.OrdinalIgnoreCase) ? !IsStockCore(path) : IsUpgradeFile(path);

        private static void ReplaceAtomically(string destination, Action<string> write)
        {
            string partial = destination + PartialFileSuffix;
            ReadOnlyFileHelper.DeleteFile(partial);
            write(partial);
            ReadOnlyFileHelper.MoveOverwriting(partial, destination);
        }

        // Skips the note and any copy that an interrupted install left unfinished.
        private static IEnumerable<string> EnumerateBackedUpFiles(string backupDirectory) =>
            Directory.EnumerateFiles(backupDirectory).Where(path =>
                !Path.GetFileName(path).Equals(BackupNoteFileName, StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith(PartialFileSuffix, StringComparison.OrdinalIgnoreCase));

        // The upgrade's loader and extension carry its product name, and both contain its marker.
        private static bool IsUpgradeFile(string path) =>
            File.Exists(path) && (IsUpgradeProduct(FileVersionInfo.GetVersionInfo(path).ProductName) || HasUpgradeMarker(path));

        private static bool HasUpgradeMarker(string path) =>
            File.Exists(path) && File.ReadAllBytes(path).AsSpan().IndexOf(UpgradeMarker) >= 0;

        private static bool ContainsUpgradeMarker(ZipArchiveEntry entry)
        {
            using Stream stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.GetBuffer().AsSpan(0, (int)memory.Length).IndexOf(UpgradeMarker) >= 0;
        }

        private static bool IsStockCore(string path)
        {
            if (!File.Exists(path))
                return false;

            FileVersionInfo version = FileVersionInfo.GetVersionInfo(path);
            return IsStockCoreVersion(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart);
        }

        private static bool IsSameContent(string first, string second) =>
            new FileInfo(first).Length == new FileInfo(second).Length
            && File.ReadAllBytes(first).AsSpan().SequenceEqual(File.ReadAllBytes(second));

        private static string Sha256Of(string path)
        {
            using FileStream stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        private static ZipArchiveEntry? FindEntry(ZipArchive archive, string fileName) =>
            archive.Entries.FirstOrDefault(entry =>
                entry.FullName.Replace('\\', '/').Equals("Binaries/" + fileName, StringComparison.OrdinalIgnoreCase));
    }
}
