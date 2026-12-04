using Memid;
using MirrorsEdgeTweaks.Services;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MirrorsEdgeTweaks.Helpers
{
    public sealed class TweaksExePatchMetadata
    {
        [JsonPropertyName("tool")]
        public string Tool { get; init; } = TweaksMemidIdentity.Name;

        [JsonPropertyName("version")]
        public string Version { get; init; } = TweaksMemidIdentity.ToolVersion;

        [JsonPropertyName("mod_id")]
        public string ModId { get; init; } = TweaksMemidIdentity.ModIdText;

        [JsonPropertyName("game_version")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? GameVersion { get; init; }

        [JsonPropertyName("patches")]
        public IReadOnlyList<string> Patches { get; init; } = Array.Empty<string>();
    }

    // Reads, writes and removes Mirror's Edge Tweaks's .memidx custom metadata section on MirrorsEdge.exe.
    // Foreign .memidx entries from other tools are preserved when updating or removing Tweaks's own entry.
    public static class ExeMemidMetadata
    {
        public const string SectionName = ".memidx";
        public const string Namespace = TweaksMemidIdentity.ReverseDomain;

        private const int ContainerHeaderSize = 24;
        private const int EntryHeaderSize = 12;
        private const int MaxEntries = 4096;
        private const int MaxNamespaceBytes = 128;
        private const int MaxPayloadBytes = 1024 * 1024;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = false,
        };

        // Parses one or more .memidx containers from a section payload, skipping zero padding between containers.
        public static List<MemidEntry> ParseEntries(ReadOnlySpan<byte> section)
        {
            var entries = new List<MemidEntry>();
            int pos = 0;

            while (pos < section.Length)
            {
                while (pos < section.Length && section[pos] == 0)
                    pos++;
                if (pos >= section.Length)
                    break;

                if (section.Length - pos < ContainerHeaderSize)
                    break;
                if (!section.Slice(pos, 8).SequenceEqual(MemidCustomMetadata.Magic))
                    break;

                ushort version = BinaryPrimitives.ReadUInt16LittleEndian(section.Slice(pos + 8, 2));
                ushort headerSize = BinaryPrimitives.ReadUInt16LittleEndian(section.Slice(pos + 10, 2));
                uint totalSize = BinaryPrimitives.ReadUInt32LittleEndian(section.Slice(pos + 12, 4));
                uint entryCount = BinaryPrimitives.ReadUInt32LittleEndian(section.Slice(pos + 16, 4));

                if (headerSize < ContainerHeaderSize || totalSize < headerSize || totalSize > (uint)(section.Length - pos))
                    break;

                int containerEnd = pos + (int)totalSize;
                if (version != 1)
                {
                    pos = containerEnd;
                    continue;
                }

                int cursor = pos + headerSize;
                for (uint i = 0; i < entryCount && entries.Count < MaxEntries; i++)
                {
                    if (containerEnd - cursor < EntryHeaderSize)
                        return entries;

                    ushort nsLen = BinaryPrimitives.ReadUInt16LittleEndian(section.Slice(cursor, 2));
                    ushort format = BinaryPrimitives.ReadUInt16LittleEndian(section.Slice(cursor + 2, 2));
                    uint payloadLen = BinaryPrimitives.ReadUInt32LittleEndian(section.Slice(cursor + 4, 4));
                    ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(section.Slice(cursor + 8, 2));
                    cursor += EntryHeaderSize;

                    if (nsLen > containerEnd - cursor)
                        return entries;
                    string ns = Encoding.UTF8.GetString(section.Slice(cursor, nsLen));
                    cursor += nsLen;

                    if (payloadLen > (uint)(containerEnd - cursor))
                        return entries;
                    byte[] payload = section.Slice(cursor, (int)payloadLen).ToArray();
                    cursor += (int)payloadLen;

                    if (nsLen is >= 1 and <= MaxNamespaceBytes && payloadLen <= MaxPayloadBytes && ns.Contains('.'))
                        entries.Add(new MemidEntry(ns, format, payload, flags));
                }

                pos = containerEnd;
            }

            return entries;
        }

        public static TweaksExePatchMetadata? ReadTweaksMetadata(byte[] peData)
        {
            byte[]? raw;
            try
            {
                raw = PeSections.Read(peData, SectionName);
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
            {
                return null;
            }

            if (raw is not { Length: > 0 })
                return null;

            foreach (MemidEntry entry in ParseEntries(raw))
            {
                if (entry.Namespace == Namespace && entry.Format == (ushort)MetadataFormat.Json)
                {
                    try
                    {
                        return JsonSerializer.Deserialize<TweaksExePatchMetadata>(entry.Payload, JsonOptions);
                    }
                    catch (JsonException)
                    {
                        return null;
                    }
                }
            }

            return null;
        }

        // Stamps or updates Mirror's Edge Tweaks's .memidx entry on peData, preserving any foreign entries.
        // Removes Tweaks's entry (and the whole .memidx section if no foreign entries remain) when patches is empty.
        public static byte[] Stamp(byte[] peData, string? gameVersion, IReadOnlyList<string> patches, string? toolVersion = null)
        {
            List<MemidEntry> preserved = ReadForeignEntries(peData);
            var metadata = new MemidCustomMetadata();
            foreach (MemidEntry entry in preserved)
                metadata.Entries.Add(entry);

            if (patches.Count > 0)
            {
                var record = new TweaksExePatchMetadata
                {
                    Tool = TweaksMemidIdentity.Name,
                    Version = toolVersion ?? TweaksMemidIdentity.ToolVersion,
                    ModId = TweaksMemidIdentity.ModIdText,
                    GameVersion = gameVersion,
                    Patches = patches.Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToArray(),
                };
                string json = JsonSerializer.Serialize(record, JsonOptions);
                metadata.Add(Namespace, MetadataFormat.Json, json);
            }

            if (metadata.Entries.Count == 0)
                return PeSections.Remove(peData, SectionName);

            return PeSections.Set(peData, SectionName, metadata.Serialize());
        }

        // Inspects peData in memory for active Tweaks patches and updates its .memidx section when possible.
        // Returns peData unchanged if it is not a PE32 executable or cannot hold a trailing .memidx section
        // (such as SecuROM builds with a full section table, or images with an intact Authenticode certificate).
        internal static byte[] TryUpdateForExeWrite(byte[] peData, string exePath)
        {
            if (!Path.GetExtension(exePath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                return peData;
            if (peData.Length < 0x40 || peData[0] != (byte)'M' || peData[1] != (byte)'Z')
                return peData;

            try
            {
                PeImageLayout.Parse(peData);
            }
            catch
            {
                return peData;
            }

            var (gameVersion, patches) = DetectActivePatches(peData, exePath);
            try
            {
                return Stamp(peData, gameVersion, patches);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException)
            {
                return peData;
            }
        }

        internal static (string? GameVersion, List<string> Patches) DetectActivePatches(byte[] peData, string exePath)
        {
            var patches = new List<string>();
            string? version;

            using (GameFileReadScope.BeginInMemoryExe(exePath, peData))
            {
                ExeImage exe = GameFileReadScope.ReadExe(exePath);
                version = exe.Version;

                TryCheck(() => LoggingPatchHelper.GetPatchState(exePath) == LoggingPatchState.Patched, "logging", patches);
                TryCheck(() => ReversedDepthPatcher.GetState(exePath) == ReversedDepthState.Patched, "reversed_depth", patches);
                TryCheck(() => SupersamplePatchHelper.GetPatchState(exePath) == SupersamplePatchState.Patched, "supersampling", patches);
                TryCheck(() => SubtitleRegionPatcher.IsApplied(exePath) == true, "subtitle_region", patches);
                TryCheck(() => MultiFontScalePatcher.DetectState(exePath) == MultiFontScaleState.Patched, "high_res_ui", patches);
                TryCheck(() => RenderTargetPatcher.IsApplied(exePath) == true, "render_target", patches);
                TryCheck(() => ShadowFilterPatcher.IsApplied(exePath) == true, "shadow_filter", patches);
                TryCheck(() => SetCommandPatchHelper.IsPatched(exePath) == true, "developer_console_set_commands", patches);
                TryCheck(() => InlineVaPatchHelper.GetPatchState(exePath, InlineVaPatchHelper.MultiInstanceKey) == InlinePatchState.Patched, "multi_instance", patches);
                TryCheck(() => InlineVaPatchHelper.GetPatchState(exePath, InlineVaPatchHelper.AmbiguousPackageKey) == InlinePatchState.Patched, "ambiguous_package_bypass", patches);
                TryCheck(() => InlineVaPatchHelper.GetPatchState(exePath, InlineVaPatchHelper.LanguageRegistryBypassKey) == InlinePatchState.Patched, "language_registry_bypass", patches);
                TryCheck(() => CommandLineUnlockHelper.GetUnlockMode(exePath) == CommandLineUnlockMode.PersistentFilePatch
                    && CommandLineUnlockHelper.IsUnlocked(exePath), "launch_arguments", patches);
                TryCheck(() => ConfigUnlockHelper.GetState(exePath) is ConfigUnlockState.Patched or ConfigUnlockState.Mixed, "unlocked_configs", patches);
            }

            return (version, patches);
        }

        private static List<MemidEntry> ReadForeignEntries(byte[] peData)
        {
            var foreign = new List<MemidEntry>();
            byte[]? raw = PeSections.Read(peData, SectionName);
            if (raw is not { Length: > 0 })
                return foreign;

            foreach (MemidEntry entry in ParseEntries(raw))
            {
                if (entry.Namespace != Namespace)
                    foreign.Add(entry);
            }

            return foreign;
        }

        private static void TryCheck(Func<bool> predicate, string patchId, List<string> patches)
        {
            try
            {
                if (predicate())
                    patches.Add(patchId);
            }
            catch
            {
                // Unknown/synthetic executables or missing OOA license should not block patching.
            }
        }
    }
}
