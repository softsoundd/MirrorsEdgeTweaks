using System.IO;

namespace MirrorsEdgeTweaks.Helpers
{
    // The 4.5.0 betas and earlier releases installed the Cinematic Faith Model by replacing both of Faith's character packages.
    // The replacements differ in size from the stock packages, which FaithModelOriginal.zip holds.
    public static class CinematicFaithHelper
    {
        public const string OriginalAssetFileName = "FaithModelOriginal.zip";

        private static readonly (string FileName, long LegacySize)[] Packages =
        {
            ("CH_TKY_Crim_Fixer.upk", 15063782),
            ("CH_TKY_Crim_Fixer_1P.upk", 9458926),
        };

        public static IReadOnlyList<string> PackagePaths(string gameDirectoryPath) =>
            Packages.Select(package => PackagePath(gameDirectoryPath, package.FileName)).ToList();

        // Returns the file names of the replaced packages that are still installed.
        public static List<string> FindLegacyFiles(string gameDirectoryPath)
        {
            var found = new List<string>();
            foreach (var (fileName, legacySize) in Packages)
            {
                var file = new FileInfo(PackagePath(gameDirectoryPath, fileName));
                if (file.Exists && file.Length == legacySize)
                    found.Add(fileName);
            }
            return found;
        }

        private static string PackagePath(string gameDirectoryPath, string fileName) =>
            Path.Combine(gameDirectoryPath, "TdGame", "CookedPC", "Characters", fileName);
    }
}
