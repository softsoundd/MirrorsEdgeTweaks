using System.Text;

namespace MirrorsEdgeTweaks.Tests.TestSupport
{
    // Lays out an uncompressed Mirror's Edge package (536, licensee 43) with its tables and depends map in the header,
    // followed by the export data in export order.
    internal sealed class SyntheticTablesPackage
    {
        public const uint CookedScriptFlags = 0x00A80009;
        public const uint ForcedExport = 0x00000001;
        private const ulong NameFlags = 0x0007001000000000;

        private readonly List<string> _names = new() { "None" };
        private readonly List<(int ClassPackage, int ClassName, int Outer, int ObjectName)> _imports = new();
        private readonly List<(int ClassIndex, int Outer, int Name, uint ExportFlags, byte[] Data)> _exports = new();

        public static readonly byte[] Guid = Enumerable.Range(1, 16).Select(i => (byte)(i * 11)).ToArray();

        public int Name(string value)
        {
            int index = _names.IndexOf(value);
            if (index >= 0)
                return index;
            _names.Add(value);
            return _names.Count - 1;
        }

        // Returns the import's object reference.
        public int Import(string classPackage, string className, int outer, string objectName)
        {
            _imports.Add((Name(classPackage), Name(className), outer, Name(objectName)));
            return -_imports.Count;
        }

        // Returns the export's object reference.
        public int Export(int classIndex, int outer, string name, byte[] data, uint exportFlags = 0)
        {
            _exports.Add((classIndex, outer, Name(name), exportFlags, data));
            return _exports.Count;
        }

        public byte[] Build(uint packageFlags = CookedScriptFlags)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(0x9E2A83C1u);
            writer.Write(536 | (43 << 16));
            long headerSizePosition = stream.Position;
            writer.Write(0);
            writer.Write(5);
            writer.Write("None\0"u8);
            writer.Write(packageFlags);
            long tablePositions = stream.Position;
            writer.Write(new byte[28]);
            writer.Write(Guid);
            writer.Write(1);                // GenerationCount
            writer.Write(_exports.Count);
            writer.Write(_names.Count);
            writer.Write(0);                // NetObjectCount
            writer.Write(3716);             // EngineVersion
            writer.Write(60);               // CookedContentVersion
            writer.Write(0);                // CompressionFlags
            writer.Write(0);                // CompressedChunks
            writer.Write(0x12345678);       // PackageSource
            writer.Write(0);                // AdditionalPackagesToCook

            int nameOffset = (int)stream.Position;
            foreach (string name in _names)
            {
                writer.Write(name.Length + 1);
                writer.Write(Encoding.ASCII.GetBytes(name + "\0"));
                writer.Write(NameFlags);
            }

            int importOffset = (int)stream.Position;
            foreach (var import in _imports)
            {
                writer.Write(import.ClassPackage);
                writer.Write(0);
                writer.Write(import.ClassName);
                writer.Write(0);
                writer.Write(import.Outer);
                writer.Write(import.ObjectName);
                writer.Write(0);
            }

            int exportOffset = (int)stream.Position;
            var serialOffsetPositions = new List<long>();
            foreach (var export in _exports)
            {
                writer.Write(export.ClassIndex);
                writer.Write(0);            // SuperIndex
                writer.Write(export.Outer);
                writer.Write(export.Name);
                writer.Write(0);
                writer.Write(0);            // ArchetypeIndex
                writer.Write(0L);           // ObjectFlags
                writer.Write(export.Data.Length);
                serialOffsetPositions.Add(stream.Position);
                writer.Write(0);
                writer.Write(0);            // ComponentMap
                writer.Write(export.ExportFlags);
                writer.Write(0);            // GenerationNetObjectCount
                writer.Write(new byte[16]); // PackageGuid
                writer.Write(0);            // PackageFlags
            }

            int dependsOffset = (int)stream.Position;
            foreach (var _ in _exports)
                writer.Write(0);

            int headerSize = (int)stream.Position;
            var serialOffsets = new List<int>();
            foreach (var export in _exports)
            {
                serialOffsets.Add((int)stream.Position);
                writer.Write(export.Data);
            }

            writer.Flush();
            byte[] package = stream.ToArray();
            BitConverter.GetBytes(headerSize).CopyTo(package, headerSizePosition);
            int[] tables = [_names.Count, nameOffset, _exports.Count, exportOffset, _imports.Count, importOffset, dependsOffset];
            for (int i = 0; i < tables.Length; i++)
                BitConverter.GetBytes(tables[i]).CopyTo(package, tablePositions + i * 4);
            for (int i = 0; i < serialOffsets.Count; i++)
                BitConverter.GetBytes(serialOffsets[i]).CopyTo(package, serialOffsetPositions[i]);
            return package;
        }

        // Writes a property tag's header: the name, the type, the size and the array index.
        public void WriteTag(BinaryWriter writer, string name, string type, int size)
        {
            writer.Write((long)Name(name));
            writer.Write((long)Name(type));
            writer.Write(size);
            writer.Write(0);
        }

        public void WriteNone(BinaryWriter writer) => writer.Write((long)Name("None"));
    }
}
