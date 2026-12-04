using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.Tests.TestSupport;

namespace MirrorsEdgeTweaks.Tests
{
    public class SkeletalMeshLayoutTests
    {
        private static readonly ushort[] Indices = [0, 1, 2, 2, 1, 3];

        [Fact]
        public void FindsTheMaterialsAndTheFirstLodIndices()
        {
            var (package, mesh, material) = BuildMesh(indexSize: sizeof(ushort));
            var editor = UePackageEditor.FromBytes(package, "Sample");

            var (materials, materialCount) = SkeletalMeshLayout.FindMaterials(editor, mesh);
            var (indices, indexCount) = SkeletalMeshLayout.FindFirstLodIndices(editor, mesh);

            Assert.Equal(2, materialCount);
            Assert.Equal(material, editor.ReadInt32(materials));
            Assert.Equal(0, editor.ReadInt32(materials + 4));
            Assert.Equal(Indices.Length, indexCount);
            Assert.Equal(Indices, Enumerable.Range(0, indexCount).Select(i => editor.ReadUInt16(indices + i * sizeof(ushort))));
        }

        [Fact]
        public void FindFirstLodIndices_RefusesAnIndexBufferThatIsNot16Bit()
        {
            var (package, mesh, _) = BuildMesh(indexSize: sizeof(uint));

            Assert.Throws<InvalidDataException>(() =>
                SkeletalMeshLayout.FindFirstLodIndices(UePackageEditor.FromBytes(package, "Sample"), mesh));
        }

        private static (byte[] Package, int Mesh, int Material) BuildMesh(int indexSize)
        {
            var builder = new SyntheticTablesPackage();
            int engine = builder.Import("Core", "Package", 0, "Engine");
            int meshClass = builder.Import("Core", "Class", engine, "SkeletalMesh");
            int material = builder.Import("Engine", "Material", engine, "SomeMaterial");

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(0);                    // NetIndex
            builder.WriteTag(writer, "NumUVSets", "IntProperty", 4);
            writer.Write(1);
            builder.WriteNone(writer);
            writer.Write(new byte[32]);         // Licensee int and FBoxSphereBounds
            writer.Write(2);
            writer.Write(material);
            writer.Write(0);
            writer.Write(new byte[24]);         // Origin and RotOrigin
            writer.Write(1);
            writer.Write(new byte[52]);         // One bone
            writer.Write(0);                    // SkeletalDepth
            writer.Write(1);                    // LOD count
            writer.Write(1);
            writer.Write(new byte[10]);         // One section
            writer.Write(indexSize);
            writer.Write(Indices.Length);
            foreach (ushort index in Indices)
                writer.Write(index);
            writer.Write(new byte[16]);         // The rest of the LOD
            writer.Flush();

            int mesh = builder.Export(meshClass, 0, "Mesh", stream.ToArray());
            return (builder.Build(), mesh, material);
        }
    }
}
