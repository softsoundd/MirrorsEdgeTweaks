namespace MirrorsEdgeTweaks.Tests.TestSupport
{
    // Copies Faith's character packages from the stock game install that METWEAKS_GAME_DIR names.
    // Tests that use it are explicit, so they only run when requested, and they never write to the install.
    internal static class StockGameInstall
    {
        private const string FolderVariable = "METWEAKS_GAME_DIR";

        public static readonly string[] CharacterPackages =
            { "CH_TKY_Crim_Fixer.upk", "CH_TKY_Crim_Fixer_1P.upk", "CH_Faith_Cinematic.upk", "CH_Materials.upk" };

        private static readonly string? Folder = Environment.GetEnvironmentVariable(FolderVariable);

        public static string RequireCharactersFolder()
        {
            if (string.IsNullOrWhiteSpace(Folder))
                Assert.Skip($"Set {FolderVariable} to a stock Mirror's Edge install to run this test.");

            string characters = Path.Combine(Folder, "TdGame", "CookedPC", "Characters");
            foreach (string package in CharacterPackages)
            {
                if (!File.Exists(Path.Combine(characters, package)))
                    Assert.Skip($"{FolderVariable} ({Folder}) has no {package}.");
            }
            return characters;
        }

        // Lays out a game directory holding the TdGame.u, decompressed, and copies of the character packages.
        public static string CreateGameDirectory(string tdGameSource, string gameDirectory)
        {
            string characters = RequireCharactersFolder();
            string cookedPc = Path.Combine(gameDirectory, "TdGame", "CookedPC");
            StockTdGamePackages.CopyTo(tdGameSource, cookedPc);

            string targetCharacters = Directory.CreateDirectory(Path.Combine(cookedPc, "Characters")).FullName;
            foreach (string package in CharacterPackages)
                File.Copy(Path.Combine(characters, package), Path.Combine(targetCharacters, package), overwrite: true);
            return gameDirectory;
        }
    }
}
