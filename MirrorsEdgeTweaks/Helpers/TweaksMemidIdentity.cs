using Memid;
using System.Reflection;

namespace MirrorsEdgeTweaks.Helpers
{
    // Canonical MEMID 1.1 identity for Mirror's Edge Tweaks.
    // Shared between the .memid descriptor embedded in Mirror's Edge Tweaks.exe and the .memidx metadata stamped into MirrorsEdge.exe.
    public static class TweaksMemidIdentity
    {
        public const string ModIdText = "8f3e9c4a-5b21-4d7e-9a16-2c8e4f1b7d30";
        public static readonly Guid ModId = Guid.Parse(ModIdText);

        public const string ReverseDomain = "io.github.softsoundd.mirrors-edge-tweaks";
        public const string Name = "Mirror's Edge Tweaks";
        public const string Publisher = "softsoundd";
        public const string Homepage = "https://github.com/softsoundd/MirrorsEdgeTweaks";

        public const uint MirrorsEdge2008PcGameId = 1;
        public const ushort DotNetToolchainFamily = 6;
        public const uint DebugBuildFlag = 1u << 0;

        public static string ToolVersion
        {
            get
            {
                Assembly assembly = typeof(TweaksMemidIdentity).Assembly;
                string? informational = assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                    ?.InformationalVersion;
                if (!string.IsNullOrWhiteSpace(informational))
                {
                    int plus = informational.IndexOf('+');
                    return plus >= 0 ? informational[..plus] : informational;
                }

                Version? version = assembly.GetName().Version;
                return version != null
                    ? $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}"
                    : "0.0.0";
            }
        }

        public static MemidDescriptor CreateDescriptor(
            Version? version = null,
            ReleaseChannel channel = ReleaseChannel.Stable,
            Architecture architecture = Architecture.X86_64,
            bool debugBuild = false)
        {
            Version resolvedVersion = version ?? ParseVersion(ToolVersion);
            return new MemidDescriptor
            {
                ModId = ModId,
                Version = new Version(resolvedVersion.Major, resolvedVersion.Minor, Math.Max(resolvedVersion.Build, 0)),
                Channel = channel,
                Architecture = architecture,
                OperatingSystem = OperatingSystemId.Windows,
                BinaryFormat = BinaryFormat.Pe,
                Language = Language.CSharp,
                Runtime = Runtime.DotNet,
                ToolchainId = PackToolchain(DotNetToolchainFamily, (ushort)Environment.Version.Major, (ushort)Environment.Version.Minor, 0),
                GameId = MirrorsEdge2008PcGameId,
                GameVersionMin = MemidDescriptor.PackGameVersion(1, 0, 0),
                GameVersionMax = MemidDescriptor.PackGameVersion(1, 1, 0),
                Capabilities = Capabilities.Tooling | Capabilities.NativeHooks,
                Flags = debugBuild ? DebugBuildFlag : 0u,
                ReverseDomain = ReverseDomain,
                Name = Name,
                Publisher = Publisher,
                Homepage = Homepage,
            };
        }

        public static ulong PackToolchain(ushort family, ushort major, ushort minor, ushort patch) =>
            ((ulong)family << 48) | ((ulong)major << 32) | ((ulong)minor << 16) | patch;

        internal static Version ParseVersion(string text)
        {
            int dash = text.IndexOf('-');
            string core = dash >= 0 ? text[..dash] : text;
            return Version.TryParse(core, out Version? parsed)
                ? new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0))
                : new Version(0, 0, 0);
        }
    }
}
