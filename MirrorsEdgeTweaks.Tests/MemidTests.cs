using Memid;
using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.Tests.TestSupport;
using System.Buffers.Binary;
using System.Text;

namespace MirrorsEdgeTweaks.Tests
{
    [Collection("BackupRoot")]
    public sealed class MemidTests : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public MemidTests() => PatchUtility.BackupRootOverrideForTests = Path.Combine(_temp.Path, "backups");

        public void Dispose()
        {
            PatchUtility.BackupRootOverrideForTests = null;
            _temp.Dispose();
        }

        [Fact]
        public void TweaksDescriptor_SerializesValidMemidV11Layout()
        {
            MemidDescriptor descriptor = TweaksMemidIdentity.CreateDescriptor(
                version: new Version(4, 5, 0),
                channel: ReleaseChannel.Stable,
                architecture: Architecture.X86_64,
                debugBuild: false);

            byte[] bytes = descriptor.Serialize();

            Assert.Equal(MemidDescriptor.Size, bytes.Length);
            Assert.True(bytes.AsSpan(0, 8).SequenceEqual(MemidDescriptor.Magic));
            Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8, 2)));
            Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10, 2)));
            Assert.Equal((uint)MemidDescriptor.Size, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12, 4)));
            Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16, 4)));
            Assert.Equal(TweaksMemidIdentity.ModId, new Guid(bytes.AsSpan(20, 16), bigEndian: true));
            Assert.Equal((ushort)4, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(52, 2)));
            Assert.Equal((ushort)5, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(54, 2)));
            Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(56, 2)));
            Assert.Equal((ushort)ReleaseChannel.Stable, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(58, 2)));
            Assert.Equal((ushort)Architecture.X86_64, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(60, 2)));
            Assert.Equal((ushort)OperatingSystemId.Windows, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(62, 2)));
            Assert.Equal((byte)BinaryFormat.Pe, bytes[64]);
            Assert.Equal((byte)Language.CSharp, bytes[65]);
            Assert.Equal((ushort)Runtime.DotNet, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(66, 2)));
            Assert.Equal(0ul, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(84, 8))); // Deterministic build timestamp
            Assert.Equal(TweaksMemidIdentity.MirrorsEdge2008PcGameId, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(100, 4)));
            Assert.Equal(MemidDescriptor.PackGameVersion(1, 0, 0), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(104, 4)));
            Assert.Equal(MemidDescriptor.PackGameVersion(1, 1, 0), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(108, 4)));
            Assert.Equal((ulong)(Capabilities.Tooling | Capabilities.NativeHooks), BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(128, 8)));
            Assert.Equal(TweaksMemidIdentity.ReverseDomain, ReadNulPaddedUtf8(bytes.AsSpan(144, 96)));
            Assert.Equal(TweaksMemidIdentity.Name, ReadNulPaddedUtf8(bytes.AsSpan(240, 64)));
            Assert.Equal(TweaksMemidIdentity.Publisher, ReadNulPaddedUtf8(bytes.AsSpan(304, 48)));
            Assert.Equal(TweaksMemidIdentity.Homepage, ReadNulPaddedUtf8(bytes.AsSpan(352, 64)));
        }

        [Fact]
        public void CustomMetadata_RoundTripsThroughParseEntries()
        {
            var custom = new MemidCustomMetadata()
                .Add("com.example.other-tool", MetadataFormat.Text, "hello")
                .Add(ExeMemidMetadata.Namespace, MetadataFormat.Json, "{\"patches\":[\"shadow_filter\"]}");

            byte[] serialized = custom.Serialize();
            List<MemidEntry> parsed = ExeMemidMetadata.ParseEntries(serialized);

            Assert.Equal(2, parsed.Count);
            Assert.Equal("com.example.other-tool", parsed[0].Namespace);
            Assert.Equal((ushort)MetadataFormat.Text, parsed[0].Format);
            Assert.Equal("hello", Encoding.UTF8.GetString(parsed[0].Payload));
            Assert.Equal(ExeMemidMetadata.Namespace, parsed[1].Namespace);
            Assert.Equal((ushort)MetadataFormat.Json, parsed[1].Format);
            Assert.Equal("{\"patches\":[\"shadow_filter\"]}", Encoding.UTF8.GetString(parsed[1].Payload));
        }

        [Fact]
        public void PeSections_AddReadSetRemove_RestoresOriginalImage()
        {
            byte[] stock = SyntheticPe.Build();
            byte[] payload1 = TweaksMemidIdentity.CreateDescriptor().Serialize();
            byte[] payload2 = new MemidCustomMetadata().Add(ExeMemidMetadata.Namespace, MetadataFormat.Text, "v2").Serialize();

            byte[] withSection = PeSections.Add(stock, ".memid", payload1);
            Assert.Equal(payload1, PeSections.Read(withSection, ".memid"));

            byte[] replaced = PeSections.Set(withSection, ".memid", payload2);
            Assert.Equal(payload2, PeSections.Read(replaced, ".memid"));

            byte[] removed = PeSections.Remove(replaced, ".memid");
            Assert.Null(PeSections.Read(removed, ".memid"));
            Assert.Equal(stock, removed);
        }

        [Fact]
        public void ExeMemidMetadata_StampPreservesForeignEntries_AndRemovesSectionWhenEmpty()
        {
            byte[] stock = SyntheticPe.Build();
            byte[] foreign = new MemidCustomMetadata()
                .Add("com.example.foreign", MetadataFormat.Text, "keep-me")
                .Serialize();
            byte[] withForeign = PeSections.Add(stock, ExeMemidMetadata.SectionName, foreign);

            byte[] stamped = ExeMemidMetadata.Stamp(withForeign, "gog", new[] { "shadow_filter", "reversed_depth" }, toolVersion: "4.5.0");

            TweaksExePatchMetadata? meta = ExeMemidMetadata.ReadTweaksMetadata(stamped);
            Assert.NotNull(meta);
            Assert.Equal(TweaksMemidIdentity.Name, meta.Tool);
            Assert.Equal("4.5.0", meta.Version);
            Assert.Equal(TweaksMemidIdentity.ModIdText, meta.ModId);
            Assert.Equal("gog", meta.GameVersion);
            Assert.Equal(new[] { "reversed_depth", "shadow_filter" }, meta.Patches);

            // Clearing Tweaks's patches keeps the foreign entry intact.
            byte[] cleared = ExeMemidMetadata.Stamp(stamped, "gog", Array.Empty<string>());
            Assert.Null(ExeMemidMetadata.ReadTweaksMetadata(cleared));
            List<MemidEntry> remaining = ExeMemidMetadata.ParseEntries(PeSections.Read(cleared, ExeMemidMetadata.SectionName)!);
            MemidEntry kept = Assert.Single(remaining);
            Assert.Equal("com.example.foreign", kept.Namespace);
            Assert.Equal("keep-me", Encoding.UTF8.GetString(kept.Payload));

            // Without foreign entries, clearing patches removes .memidx completely and restores stock bytes.
            byte[] tweaksOnly = ExeMemidMetadata.Stamp(stock, "gog", new[] { "shadow_filter" });
            byte[] restored = ExeMemidMetadata.Stamp(tweaksOnly, "gog", Array.Empty<string>());
            Assert.Null(PeSections.Read(restored, ExeMemidMetadata.SectionName));
            Assert.Equal(stock, restored);
        }

        [Fact]
        public void CaveSection_CreatesAndExtendsCave_WithTrailingMemidxIntact()
        {
            byte[] stock = SyntheticPe.BuildFlat();
            byte[] withMemidx = ExeMemidMetadata.Stamp(stock, "gog", new[] { "shadow_filter" }, toolVersion: "4.5.0");

            // Creating .cave while .memidx is present places .cave before .memidx.
            CaveSection cave = CaveSection.Open(withMemidx, versionTag: "gog");
            uint first = cave.Alloc(64);
            cave.Write(first, Enumerable.Repeat((byte)0x90, 64).ToArray());
            byte[] afterCreate = cave.Finalize();

            PeImageLayout layoutAfterCreate = PeImageLayout.Parse(afterCreate);
            Assert.Equal(".cave", layoutAfterCreate.Sections[^2].Name);
            Assert.Equal(".memidx", layoutAfterCreate.Sections[^1].Name);
            Assert.Equal("4.5.0", ExeMemidMetadata.ReadTweaksMetadata(afterCreate)?.Version);

            // Growing .cave past a page still keeps .memidx as the last section and readable.
            CaveSection grown = CaveSection.Open(afterCreate, versionTag: "gog");
            uint big = grown.Alloc(0x1200);
            grown.Write(big, Enumerable.Repeat((byte)0xCC, 0x1200).ToArray());
            byte[] afterGrow = grown.Finalize();

            PeImageLayout layoutAfterGrow = PeImageLayout.Parse(afterGrow);
            Assert.Equal(".cave", layoutAfterGrow.Sections[^2].Name);
            Assert.Equal(".memidx", layoutAfterGrow.Sections[^1].Name);
            Assert.Equal(new[] { "shadow_filter" }, ExeMemidMetadata.ReadTweaksMetadata(afterGrow)?.Patches);
        }

        [Fact]
        public void ShadowFilterPatcher_StampsAndRemovesMemidxAutomatically()
        {
            byte[] stock = ShadowFilterPatcherTests.BuildImage(5);
            string exe = Path.Combine(_temp.Path, "MirrorsEdge.exe");
            File.WriteAllBytes(exe, stock);

            ShadowFilterPatcher.Apply(exe);
            byte[] patchedBytes = File.ReadAllBytes(exe);
            TweaksExePatchMetadata? meta = ExeMemidMetadata.ReadTweaksMetadata(patchedBytes);
            Assert.NotNull(meta);
            Assert.Contains("shadow_filter", meta.Patches);

            ShadowFilterPatcher.Remove(exe);
            byte[] restoredBytes = File.ReadAllBytes(exe);
            Assert.Null(PeSections.Read(restoredBytes, ExeMemidMetadata.SectionName));
            Assert.Equal(stock, restoredBytes);
        }

        [Fact]
        public void TryUpdateForExeWrite_IgnoresFullSectionTableAndSignedImagesGracefully()
        {
            byte[] fullTable = SyntheticPe.BuildFixedCave(256, rdataTailBytes: 0x400);
            Assert.Equal(fullTable, ExeMemidMetadata.TryUpdateForExeWrite(fullTable, Path.Combine(_temp.Path, "MirrorsEdge.exe")));

            byte[] signed = SyntheticPe.Build(certificateSize: 0x200);
            Assert.Equal(signed, ExeMemidMetadata.TryUpdateForExeWrite(signed, Path.Combine(_temp.Path, "MirrorsEdge.exe")));
        }

        [Fact]
        public void MemidResources_WritesResWithMemidAndMemidxEntries()
        {
            byte[] id = TweaksMemidIdentity.CreateDescriptor().Serialize();
            byte[] custom = new MemidCustomMetadata().Add(ExeMemidMetadata.Namespace, MetadataFormat.Text, "ok").Serialize();

            byte[] res = MemidResources.WriteRes(id, custom);

            Assert.True(res.Length > 32 + id.Length + custom.Length);
            Assert.Contains(id[0], res);
        }

        private static string ReadNulPaddedUtf8(ReadOnlySpan<byte> field)
        {
            int nul = field.IndexOf((byte)0);
            return Encoding.UTF8.GetString(nul >= 0 ? field[..nul] : field);
        }
    }
}
