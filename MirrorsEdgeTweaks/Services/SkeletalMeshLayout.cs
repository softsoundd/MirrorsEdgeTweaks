using System.IO;

namespace MirrorsEdgeTweaks.Services
{
    // Finds the native fields of a Mirror's Edge SkeletalMesh export, which follow its tagged properties.
    internal static class SkeletalMeshLayout
    {
        // Mirror's Edge writes a licensee int and the FBoxSphereBounds between the tagged properties and the Materials array.
        private const int NativeBytesBeforeMaterials = 32;
        private const int OriginAndRotationSize = 24;
        private const int RefSkeletonBoneSize = 52;
        private const int LodSectionSize = 10;
        private const int MaxMaterials = 256;
        private const int MaxBones = 4096;
        private const int MaxSections = 4096;

        // Returns the file offset of the first material reference and the number of references.
        public static (int Offset, int Count) FindMaterials(UePackageEditor package, int meshExport)
        {
            package.ReadProperties(meshExport, 4, out int afterProperties);
            int countOffset = afterProperties + NativeBytesBeforeMaterials;
            int count = ReadCount(package, meshExport, countOffset, MaxMaterials, "material");
            RequireInside(package, meshExport, countOffset + 4, (long)count * 4);
            return (countOffset + 4, count);
        }

        // Returns the file offset of the first LOD's 16-bit index buffer and its index count, which is three per face.
        public static (int Offset, int IndexCount) FindFirstLodIndices(UePackageEditor package, int meshExport)
        {
            var (materials, materialCount) = FindMaterials(package, meshExport);
            int pos = materials + materialCount * 4 + OriginAndRotationSize;

            int boneCount = ReadCount(package, meshExport, pos, MaxBones, "bone");
            pos += 4 + boneCount * RefSkeletonBoneSize;

            // SkeletalDepth comes before the LOD count.
            pos += 4;
            if (ReadCount(package, meshExport, pos, int.MaxValue, "LOD") == 0)
                throw new InvalidDataException($"{package.ObjectPath(meshExport)} has no LODs.");
            pos += 4;

            int sectionCount = ReadCount(package, meshExport, pos, MaxSections, "section");
            pos += 4 + sectionCount * LodSectionSize;

            int indexSize = package.ReadInt32(pos);
            int indexCount = ReadCount(package, meshExport, pos + 4, int.MaxValue, "index");
            if (indexSize != sizeof(ushort) || indexCount == 0 || indexCount % 3 != 0)
                throw new InvalidDataException($"{package.ObjectPath(meshExport)} has an unexpected index buffer.");
            RequireInside(package, meshExport, pos + 8, (long)indexCount * sizeof(ushort));
            return (pos + 8, indexCount);
        }

        private static int ReadCount(UePackageEditor package, int meshExport, int offset, int max, string what)
        {
            RequireInside(package, meshExport, offset, 4);
            int count = package.ReadInt32(offset);
            if (count < 0 || count > max)
                throw new InvalidDataException($"{package.ObjectPath(meshExport)} has an invalid {what} count ({count}).");
            return count;
        }

        private static void RequireInside(UePackageEditor package, int meshExport, int offset, long length)
        {
            int start = package.SerialOffset(meshExport);
            if (offset < start || length < 0 || offset + length > start + package.SerialSize(meshExport))
                throw new InvalidDataException($"{package.ObjectPath(meshExport)} is shorter than its fields say.");
        }
    }
}
