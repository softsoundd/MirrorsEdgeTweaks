using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace MirrorsEdgeTweaks.Services
{
    internal readonly record struct PropertyTag(string Name, string Type, int Size, int ValueOffset);

    // Edits the name, import and export tables of a decompressed Mirror's Edge package, and patches bytes inside its exports.
    // Export data never changes size, so no edit moves one export relative to another.
    internal sealed class UePackageEditor
    {
        public const uint PackageFlagRequireImportsAlreadyLoaded = 0x00800000;

        private const uint PackageFlagCooked = 0x00000008;
        private const uint PackageTag = 0x9E2A83C1;
        private const int MirrorsEdgeVersion = 536 | (43 << 16);
        private const uint PackageFlagStoreCompressed = 0x02000000;
        private const uint ExportFlagForcedExport = 0x00000001;
        private const int ImportEntrySize = 28;
        private const int ExportNameField = 12;
        private const int ExportSerialOffsetField = 36;
        private const int ExportFixedFieldsSize = 40;
        private const int MaxOuterDepth = 64;
        private const int MaxTableCount = 1_000_000;
        private const int MaxPropertyTags = 4096;
        private const ulong DefaultNameFlags = 0x0007001000000000;

        private readonly byte[] _originalData;
        private byte[] _data;
        private bool _ownsData;
        private readonly bool _headerOnly;

        private readonly int _headerSize;
        private readonly int _packageFlagsPosition;
        private readonly int _nameCountPosition;
        private readonly int _nameOffset;
        private readonly int _exportCountPosition;
        private readonly int _exportOffset;
        private readonly int _importCountPosition;
        private readonly int _importOffset;
        private readonly int _dependsOffsetPosition;
        private readonly int _dependsOffset;
        private readonly int _guidPosition;
        private readonly int _lastGenerationPosition;
        private readonly int _summaryEnd;

        private readonly int _originalNameCount;
        private readonly int _originalExportCount;
        private readonly int _exportTableLength;
        private readonly int _originalTablesLength;

        // The export data ends here, and tables that a save moved to the end of the file start here.
        private readonly int _dataEnd;
        private readonly bool _tablesAtEnd;

        private readonly List<NameEntry> _names;
        private readonly Dictionary<string, int> _nameLookup = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<ImportEntry> _imports;
        private readonly List<ExportEntry> _exports;
        private readonly ulong _newNameFlags;
        private uint _packageFlags;

        private UePackageEditor(byte[] data, string packageName, bool headerOnly)
        {
            PackageName = packageName;
            _originalData = data;
            _data = data;
            _headerOnly = headerOnly;

            if (data.Length < 12 || UInt32At(data, 0) != PackageTag)
                throw new InvalidDataException($"{packageName} is not an Unreal package.");
            if (Int32At(data, 4) != MirrorsEdgeVersion)
                throw new InvalidDataException($"{packageName} is not a Mirror's Edge package.");

            _headerSize = Int32At(data, 8);
            int pos = SkipString(data, 12);
            _packageFlagsPosition = pos;
            _packageFlags = UInt32At(data, pos);
            if ((_packageFlags & PackageFlagStoreCompressed) != 0)
                throw new InvalidDataException($"{packageName} is compressed.");
            pos += 4;

            _nameCountPosition = pos;
            int nameCount = Count(Int32At(data, pos), "name");
            _nameOffset = Int32At(data, pos + 4);
            _exportCountPosition = pos + 8;
            int exportCount = Count(Int32At(data, pos + 8), "export");
            _exportOffset = Int32At(data, pos + 12);
            _importCountPosition = pos + 16;
            int importCount = Count(Int32At(data, pos + 16), "import");
            _importOffset = Int32At(data, pos + 20);
            _dependsOffsetPosition = pos + 24;
            _dependsOffset = Int32At(data, pos + 24);
            pos += 28;

            _guidPosition = pos;
            pos += 16;
            int generationCount = Count(Int32At(data, pos), "generation");
            pos += 4;
            _lastGenerationPosition = generationCount > 0 ? pos + (generationCount - 1) * 12 : -1;
            pos += generationCount * 12;

            // EngineVersion and CookedContentVersion come before the compression fields.
            pos += 8;
            if (Int32At(data, pos + 4) != 0)
                throw new InvalidDataException($"{packageName} is compressed.");
            pos += 8;

            // PackageSource comes before AdditionalPackagesToCook.
            pos += 4;
            int additionalPackages = Count(Int32At(data, pos), "additional package");
            pos += 4;
            for (int i = 0; i < additionalPackages; i++)
                pos = SkipString(data, pos);
            _summaryEnd = pos;

            _names = ReadNames(data, _nameOffset, nameCount, out int nameTableLength);
            for (int i = 0; i < _names.Count; i++)
                _nameLookup.TryAdd(_names[i].Value, i);
            _imports = ReadImports(data, _importOffset, importCount);
            _exports = ReadExports(data, _exportOffset, exportCount, out _exportTableLength);
            _originalNameCount = nameCount;
            _originalExportCount = exportCount;
            _originalTablesLength = nameTableLength + importCount * ImportEntrySize + _exportTableLength;
            _newNameFlags = _names.Count > 0 ? BinaryPrimitives.ReadUInt64LittleEndian(_names[0].Raw.AsSpan(^8)) : DefaultNameFlags;

            if (_importOffset != _nameOffset + nameTableLength || _exportOffset != _importOffset + importCount * ImportEntrySize)
                throw new InvalidDataException($"{packageName} has its package tables in an unsupported order.");

            int exportTableEnd = _exportOffset + _exportTableLength;
            int serialEnd = _exports.Where(e => e.SerialSize > 0).Select(e => e.SerialOffset + e.SerialSize).DefaultIfEmpty(_headerSize).Max();
            if (exportTableEnd <= _headerSize && _nameOffset >= _summaryEnd)
            {
                _dataEnd = headerOnly ? int.MaxValue : data.Length;
            }
            else if (!headerOnly && _nameOffset >= _headerSize && _nameOffset >= serialEnd && exportTableEnd == data.Length)
            {
                _tablesAtEnd = true;
                _dataEnd = _nameOffset;
            }
            else
            {
                throw new InvalidDataException($"{packageName} has its package tables in an unsupported place.");
            }
        }

        public string PackageName { get; }

        // Holds the bytes the package was opened from, which edits never change.
        public byte[] OriginalData => _originalData;

        public bool IsModified { get; private set; }

        public bool TablesAtEnd => _tablesAtEnd;

        public int HeaderSize => _headerSize;

        public int ImportCount => _imports.Count;

        public int ExportCount => _exports.Count;

        public bool IsCooked => (_packageFlags & PackageFlagCooked) != 0;

        public uint PackageFlags
        {
            get => _packageFlags;
            set
            {
                if (value == _packageFlags)
                    return;
                _packageFlags = value;
                IsModified = true;
            }
        }

        public byte[] SummaryGuid => _data[_guidPosition..(_guidPosition + 16)];

        // Opens the package for reading and editing, sharing the bytes with an active GameFileReadScope until the first edit.
        public static UePackageEditor Open(string path) =>
            new(GameFileReadScope.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path), headerOnly: false);

        // Reads only the summary and the tables, so the export data cannot be read or edited.
        // A package whose tables were moved to the end of the file is read whole.
        public static UePackageEditor OpenHeader(string path)
        {
            long length = new FileInfo(path).Length;
            byte[] start = UePackageLocator.ReadRange(path, 0, (int)Math.Min(length, 4096));
            string packageName = Path.GetFileNameWithoutExtension(path);
            int headerSize = start.Length >= 12 ? Int32At(start, 8) : 0;
            if (headerSize <= 0 || headerSize >= length)
                return new UePackageEditor(File.ReadAllBytes(path), packageName, headerOnly: false);

            try
            {
                return new UePackageEditor(UePackageLocator.ReadRange(path, 0, headerSize), packageName, headerOnly: true);
            }
            catch (InvalidDataException)
            {
                return new UePackageEditor(File.ReadAllBytes(path), packageName, headerOnly: false);
            }
        }

        public static UePackageEditor FromBytes(byte[] data, string packageName) => new(data, packageName, headerOnly: false);

        public string NameAt(int index)
        {
            if (index < 0 || index >= _names.Count)
                throw new InvalidDataException($"{PackageName} refers to name {index}, which does not exist.");
            return _names[index].Value;
        }

        public int FindName(string value) => _nameLookup.TryGetValue(value, out int index) ? index : -1;

        public int EnsureName(string value)
        {
            int existing = FindName(value);
            if (existing >= 0)
                return existing;

            byte[] text = Encoding.Latin1.GetBytes(value + "\0");
            byte[] raw = new byte[4 + text.Length + 8];
            BinaryPrimitives.WriteInt32LittleEndian(raw, text.Length);
            text.CopyTo(raw, 4);
            BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(4 + text.Length), _newNameFlags);
            _names.Add(new NameEntry(value, raw));
            _nameLookup[value] = _names.Count - 1;
            IsModified = true;
            return _names.Count - 1;
        }

        public string ObjectName(int index) => index switch
        {
            0 => "None",
            > 0 => NameString(Export(index).ObjectName),
            _ => NameString(Import(index).ObjectName),
        };

        public string ClassName(int index)
        {
            if (index > 0)
            {
                int classIndex = Export(index).ClassIndex;
                return classIndex == 0 ? "Class" : ObjectName(classIndex);
            }
            return index < 0 ? NameString(Import(index).ClassName) : "None";
        }

        public int OuterOf(int index) => index > 0 ? Export(index).OuterIndex : index < 0 ? Import(index).OuterIndex : 0;

        // Joins the names of the object and its outers, as the package's tables store them.
        public string ObjectPath(int index)
        {
            var parts = new List<string>();
            for (int current = index, depth = 0; current != 0; current = OuterOf(current))
            {
                if (++depth > MaxOuterDepth)
                    throw new InvalidDataException($"{PackageName} has an outer chain that loops.");
                parts.Add(ObjectName(current));
            }
            parts.Reverse();
            return string.Join(".", parts);
        }

        // Names the object as the game does once the package is loaded.
        // The package's own exports sit inside it, except forced exports, which a cooked package copies in from other packages.
        public string QualifiedPath(int index)
        {
            string path = ObjectPath(index);
            if (index <= 0)
                return path;

            int root = index;
            for (int depth = 0; Export(root).OuterIndex > 0; depth++)
            {
                if (depth > MaxOuterDepth)
                    throw new InvalidDataException($"{PackageName} has an outer chain that loops.");
                root = Export(root).OuterIndex;
            }
            return (Export(root).ExportFlags & ExportFlagForcedExport) != 0 ? path : $"{PackageName}.{path}";
        }

        public int FindExport(string name, int outerIndex, string? className = null)
        {
            for (int i = 0; i < _exports.Count; i++)
            {
                int index = i + 1;
                if (_exports[i].OuterIndex == outerIndex
                    && ObjectName(index).Equals(name, StringComparison.OrdinalIgnoreCase)
                    && (className == null || ClassName(index).Equals(className, StringComparison.OrdinalIgnoreCase)))
                    return index;
            }
            return 0;
        }

        public int FindExportByPath(string qualifiedPath, string className)
        {
            string name = LastSegment(qualifiedPath);
            for (int i = 0; i < _exports.Count; i++)
            {
                int index = i + 1;
                if (ObjectName(index).Equals(name, StringComparison.OrdinalIgnoreCase)
                    && ClassName(index).Equals(className, StringComparison.OrdinalIgnoreCase)
                    && QualifiedPath(index).Equals(qualifiedPath, StringComparison.OrdinalIgnoreCase))
                    return index;
            }
            return 0;
        }

        // Returns the import or export with the path and class, checking the imports first.
        // Returns 0 when there is neither.
        public int FindObject(string qualifiedPath, string className)
        {
            string name = LastSegment(qualifiedPath);
            for (int i = 0; i < _imports.Count; i++)
            {
                int index = -(i + 1);
                if (ObjectName(index).Equals(name, StringComparison.OrdinalIgnoreCase)
                    && ClassName(index).Equals(className, StringComparison.OrdinalIgnoreCase)
                    && QualifiedPath(index).Equals(qualifiedPath, StringComparison.OrdinalIgnoreCase))
                    return index;
            }
            return FindExportByPath(qualifiedPath, className);
        }

        // Returns the import of the top-level package, adding it when the package has none.
        public int EnsurePackageImport(string packageName)
        {
            for (int i = 0; i < _imports.Count; i++)
            {
                int index = -(i + 1);
                if (_imports[i].OuterIndex == 0
                    && ClassName(index).Equals("Package", StringComparison.OrdinalIgnoreCase)
                    && ObjectName(index).Equals(packageName, StringComparison.OrdinalIgnoreCase))
                    return index;
            }
            return AddImport("Core", "Package", 0, packageName);
        }

        public int EnsureImport(string classPackage, string className, int outerIndex, string objectName)
        {
            for (int i = 0; i < _imports.Count; i++)
            {
                int index = -(i + 1);
                if (_imports[i].OuterIndex == outerIndex
                    && ClassName(index).Equals(className, StringComparison.OrdinalIgnoreCase)
                    && ObjectName(index).Equals(objectName, StringComparison.OrdinalIgnoreCase))
                    return index;
            }
            return AddImport(classPackage, className, outerIndex, objectName);
        }

        public void RenameExport(int exportIndex, string newName)
        {
            ExportEntry export = Export(exportIndex);
            var name = new FName(EnsureName(newName), 0);
            if (export.ObjectName == name)
                return;
            export.ObjectName = name;
            IsModified = true;
        }

        public int SerialOffset(int exportIndex) => Export(exportIndex).SerialOffset;

        public int SerialSize(int exportIndex) => Export(exportIndex).SerialSize;

        // Reads the export's tagged properties from startOffset, which is relative to the export.
        // endOffset receives the file offset after the None tag that ends them.
        public List<PropertyTag> ReadProperties(int exportIndex, int startOffset, out int endOffset)
        {
            ExportEntry export = Export(exportIndex);
            RequireData(export.SerialOffset, export.SerialSize);
            return ReadTags(exportIndex, export.SerialOffset + startOffset, export.SerialOffset + export.SerialSize, out endOffset);
        }

        // Reads an array property whose elements are structs, and returns the tagged properties of each element.
        public List<List<PropertyTag>> ReadStructArray(int exportIndex, PropertyTag array)
        {
            ExportEntry export = Export(exportIndex);
            int end = array.ValueOffset + array.Size;
            if (!array.Type.Equals("ArrayProperty", StringComparison.OrdinalIgnoreCase) || array.Size < 4
                || array.ValueOffset < export.SerialOffset || end > export.SerialOffset + export.SerialSize)
                throw new InvalidDataException($"{ObjectPath(exportIndex)} has no array called {array.Name}.");

            RequireData(array.ValueOffset, array.Size);
            int count = Int32At(_data, array.ValueOffset);
            if (count < 0 || count > MaxPropertyTags)
                throw new InvalidDataException($"{ObjectPath(exportIndex)} has an invalid {array.Name} count ({count}).");

            var elements = new List<List<PropertyTag>>(count);
            int pos = array.ValueOffset + 4;
            for (int i = 0; i < count; i++)
                elements.Add(ReadTags(exportIndex, pos, end, out pos));
            if (pos != end)
                throw new InvalidDataException($"{ObjectPath(exportIndex)} has a {array.Name} array whose elements do not fill it.");
            return elements;
        }

        private List<PropertyTag> ReadTags(int exportIndex, int pos, int end, out int endOffset)
        {
            var tags = new List<PropertyTag>();
            while (true)
            {
                if (pos + 8 > end)
                    throw new InvalidDataException($"{ObjectPath(exportIndex)} has no end to its properties.");
                string name = NameAt(Int32At(_data, pos));
                pos += 8;
                if (name.Equals("None", StringComparison.OrdinalIgnoreCase))
                    break;

                if (pos + 16 > end || tags.Count >= MaxPropertyTags)
                    throw new InvalidDataException($"{ObjectPath(exportIndex)} has a property that runs past its end.");
                string type = NameAt(Int32At(_data, pos));
                int size = Int32At(_data, pos + 8);
                pos += 16;

                if (type.Equals("StructProperty", StringComparison.OrdinalIgnoreCase))
                    pos += 8;

                // Before version 673, a BoolProperty's tag holds a size of 0 and is followed by a 4-byte value.
                int valueSize = type.Equals("BoolProperty", StringComparison.OrdinalIgnoreCase) ? 4 : size;
                if (size < 0 || pos + valueSize > end)
                    throw new InvalidDataException($"{ObjectPath(exportIndex)} has a property that runs past its end.");

                tags.Add(new PropertyTag(name, type, size, pos));
                pos += valueSize;
            }

            endOffset = pos;
            return tags;
        }

        public int ReadInt32(int offset)
        {
            RequireData(offset, 4);
            return Int32At(_data, offset);
        }

        public ushort ReadUInt16(int offset)
        {
            RequireData(offset, 2);
            return BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(offset));
        }

        // Reads a name as name properties store it, as a name table index followed by a number.
        public string ReadName(int offset)
        {
            RequireData(offset, 8);
            return NameString(new FName(Int32At(_data, offset), Int32At(_data, offset + 4)));
        }

        public ReadOnlySpan<byte> ReadBytes(int offset, int length)
        {
            RequireData(offset, length);
            return _data.AsSpan(offset, length);
        }

        public void WriteInt32(int offset, int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
            WriteBytes(offset, bytes);
        }

        public void WriteUInt16(int offset, ushort value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
            WriteBytes(offset, bytes);
        }

        // Only export data can be written, because the saves rebuild the summary and the tables.
        public void WriteBytes(int offset, ReadOnlySpan<byte> bytes)
        {
            if (_headerOnly || offset < _headerSize || offset + bytes.Length > _dataEnd)
                throw new InvalidOperationException($"Offset {offset} is outside the export data of {PackageName}.");
            if (_data.AsSpan(offset, bytes.Length).SequenceEqual(bytes))
                return;

            if (!_ownsData)
            {
                _data = (byte[])_data.Clone();
                _ownsData = true;
            }
            bytes.CopyTo(_data.AsSpan(offset));
            IsModified = true;
        }

        // Removes imports from the end of the table while canRemove accepts them and no table entry refers to them.
        // canRemove must check the export data, which this does not read.
        public int RemoveTailImports(Func<int, bool> canRemove)
        {
            int removed = 0;
            while (_imports.Count > 0)
            {
                int index = -_imports.Count;
                if (!canRemove(index) || IsImportReferencedByTables(index))
                    break;
                _imports.RemoveAt(_imports.Count - 1);
                removed++;
            }

            if (removed > 0)
                IsModified = true;
            return removed;
        }

        // Removes names from the end of the table while canRemove accepts them and no table entry refers to them.
        // canRemove must only accept names that nothing in the export data uses, which this does not read.
        public int RemoveTailNames(Func<string, bool> canRemove)
        {
            int removed = 0;
            while (_names.Count > 0)
            {
                int index = _names.Count - 1;
                string value = _names[index].Value;
                if (!canRemove(value) || IsNameReferencedByTables(index))
                    break;
                _names.RemoveAt(index);
                if (_nameLookup.TryGetValue(value, out int mapped) && mapped == index)
                    _nameLookup.Remove(value);
                removed++;
            }

            if (removed > 0)
                IsModified = true;
            return removed;
        }

        // Rewrites the tables in place and moves the export data to make room, as the game's own saves do.
        // Tables that an earlier save moved to the end of the file come back into the header.
        // Only use this on packages whose export data no other package reads by file offset.
        public byte[] SaveGrowingHeader()
        {
            RequireWholePackage();
            if (_exports.Any(e => e.SerialSize > 0 && e.SerialOffset < _headerSize))
                throw new InvalidDataException($"{PackageName} has export data inside its header.");

            byte[] names = SerializeNames();
            byte[] imports = SerializeImports();

            // The depends map and anything else after the export table stay in the header.
            int tablesStart = _tablesAtEnd ? _summaryEnd : _nameOffset;
            int keptStart = _tablesAtEnd ? _dependsOffset : _exportOffset + _exportTableLength;
            if (keptStart < tablesStart || keptStart > _headerSize
                || (_dependsOffset != 0 && (_dependsOffset < keptStart || _dependsOffset > _headerSize)))
                throw new InvalidDataException($"{PackageName} has its depends map in an unsupported place.");

            int keptLength = _headerSize - keptStart;
            int exportOffset = tablesStart + names.Length + imports.Length;
            int newKeptStart = exportOffset + _exportTableLength;
            int headerSize = newKeptStart + keptLength;
            int shift = headerSize - _headerSize;
            byte[] exports = SerializeExports(shift);
            int dataLength = _dataEnd - _headerSize;

            byte[] output = new byte[headerSize + dataLength];
            Buffer.BlockCopy(_data, 0, output, 0, tablesStart);
            names.CopyTo(output, tablesStart);
            imports.CopyTo(output, tablesStart + names.Length);
            exports.CopyTo(output, exportOffset);
            Buffer.BlockCopy(_data, keptStart, output, newKeptStart, keptLength);
            Buffer.BlockCopy(_data, _headerSize, output, headerSize, dataLength);

            int dependsOffset = _dependsOffset == 0 ? 0 : _dependsOffset - keptStart + newKeptStart;
            WriteSummary(output, headerSize, tablesStart, tablesStart + names.Length, exportOffset, dependsOffset);
            return output;
        }

        // Keeps every byte of export data where it is, because other packages read texture data from this file by offset.
        // Tables that grow go after the export data, replacing tables that an earlier save put there.
        // When the tables match the copy that is still in the header, the summary points back at that copy.
        public byte[] SaveTablesAtEnd()
        {
            RequireWholePackage();
            byte[] names = SerializeNames();
            byte[] imports = SerializeImports();
            byte[] exports = SerializeExports(0);
            int tablesLength = names.Length + imports.Length + exports.Length;

            int tablesStart;
            byte[] output;
            if (_tablesAtEnd && HeaderCopyMatches(names, imports, exports))
            {
                tablesStart = _summaryEnd;
                output = _data[.._dataEnd];
            }
            else if (tablesLength == _originalTablesLength && TablesMatch(_nameOffset, names, imports, exports))
            {
                tablesStart = _nameOffset;
                output = (byte[])_data.Clone();
            }
            else
            {
                tablesStart = _dataEnd;
                output = new byte[_dataEnd + tablesLength];
                Buffer.BlockCopy(_data, 0, output, 0, _dataEnd);
                names.CopyTo(output, tablesStart);
                imports.CopyTo(output, tablesStart + names.Length);
                exports.CopyTo(output, tablesStart + names.Length + imports.Length);
            }

            WriteSummary(output, _headerSize, tablesStart, tablesStart + names.Length,
                tablesStart + names.Length + imports.Length, _dependsOffset);
            return output;
        }

        private bool HeaderCopyMatches(byte[] names, byte[] imports, byte[] exports)
        {
            int copyEnd = _dependsOffset != 0 ? _dependsOffset : _headerSize;
            return _summaryEnd + names.Length + imports.Length + exports.Length == copyEnd
                && TablesMatch(_summaryEnd, names, imports, exports);
        }

        private bool TablesMatch(int offset, byte[] names, byte[] imports, byte[] exports)
        {
            int length = names.Length + imports.Length + exports.Length;
            if (offset < 0 || offset + length > _data.Length)
                return false;

            ReadOnlySpan<byte> current = _data.AsSpan(offset, length);
            return current[..names.Length].SequenceEqual(names)
                && current.Slice(names.Length, imports.Length).SequenceEqual(imports)
                && current[(names.Length + imports.Length)..].SequenceEqual(exports);
        }

        private void WriteSummary(byte[] output, int headerSize, int nameOffset, int importOffset, int exportOffset, int dependsOffset)
        {
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(8), headerSize);
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(_packageFlagsPosition), _packageFlags);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(_nameCountPosition), _names.Count);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(_nameCountPosition + 4), nameOffset);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(_exportCountPosition), _exports.Count);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(_exportCountPosition + 4), exportOffset);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(_importCountPosition), _imports.Count);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(_importCountPosition + 4), importOffset);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(_dependsOffsetPosition), dependsOffset);

            // The last generation repeats the export and name counts, so it is updated only when it matched them before.
            if (_lastGenerationPosition >= 0)
            {
                if (Int32At(_originalData, _lastGenerationPosition) == _originalExportCount)
                    BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(_lastGenerationPosition), _exports.Count);
                if (Int32At(_originalData, _lastGenerationPosition + 4) == _originalNameCount)
                    BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(_lastGenerationPosition + 4), _names.Count);
            }
        }

        private byte[] SerializeNames()
        {
            using var stream = new MemoryStream();
            foreach (NameEntry name in _names)
                stream.Write(name.Raw);
            return stream.ToArray();
        }

        private byte[] SerializeImports()
        {
            byte[] output = new byte[_imports.Count * ImportEntrySize];
            for (int i = 0; i < _imports.Count; i++)
            {
                Span<byte> entry = output.AsSpan(i * ImportEntrySize, ImportEntrySize);
                ImportEntry import = _imports[i];
                WriteName(entry, import.ClassPackage);
                WriteName(entry[8..], import.ClassName);
                BinaryPrimitives.WriteInt32LittleEndian(entry[16..], import.OuterIndex);
                WriteName(entry[20..], import.ObjectName);
            }
            return output;
        }

        private byte[] SerializeExports(int serialShift)
        {
            byte[] output = new byte[_exportTableLength];
            int pos = 0;
            foreach (ExportEntry export in _exports)
            {
                Span<byte> entry = output.AsSpan(pos, export.Raw.Length);
                export.Raw.CopyTo(entry);
                WriteName(entry[ExportNameField..], export.ObjectName);
                if (export.SerialSize > 0)
                    BinaryPrimitives.WriteInt32LittleEndian(entry[ExportSerialOffsetField..], export.SerialOffset + serialShift);
                pos += export.Raw.Length;
            }
            return output;
        }

        private int AddImport(string classPackage, string className, int outerIndex, string objectName)
        {
            _imports.Add(new ImportEntry(
                new FName(EnsureName(classPackage), 0),
                new FName(EnsureName(className), 0),
                outerIndex,
                new FName(EnsureName(objectName), 0)));
            IsModified = true;
            return -_imports.Count;
        }

        private bool IsImportReferencedByTables(int index)
        {
            for (int i = 0; i < _imports.Count - 1; i++)
            {
                if (_imports[i].OuterIndex == index)
                    return true;
            }
            return _exports.Any(e => e.ClassIndex == index || e.SuperIndex == index || e.OuterIndex == index || e.ArchetypeIndex == index);
        }

        private bool IsNameReferencedByTables(int index) =>
            _imports.Any(i => i.ClassPackage.Index == index || i.ClassName.Index == index || i.ObjectName.Index == index)
            || _exports.Any(e => e.ObjectName.Index == index);

        private string NameString(FName name) => name.Number == 0 ? NameAt(name.Index) : $"{NameAt(name.Index)}_{name.Number - 1}";

        private ExportEntry Export(int index)
        {
            if (index <= 0 || index > _exports.Count)
                throw new InvalidDataException($"{PackageName} refers to export {index}, which does not exist.");
            return _exports[index - 1];
        }

        private ImportEntry Import(int index)
        {
            if (index >= 0 || -index > _imports.Count)
                throw new InvalidDataException($"{PackageName} refers to import {index}, which does not exist.");
            return _imports[-index - 1];
        }

        private void RequireData(int offset, int length)
        {
            if (_headerOnly && offset + length > _headerSize)
                throw new InvalidOperationException($"Only the header of {PackageName} was read.");
            if (offset < 0 || length < 0 || offset > _data.Length - length)
                throw new InvalidDataException($"{PackageName} is shorter than one of its exports.");
        }

        private void RequireWholePackage()
        {
            if (_headerOnly)
                throw new InvalidOperationException($"Only the header of {PackageName} was read.");
        }

        private static string LastSegment(string path)
        {
            int dot = path.LastIndexOf('.');
            return dot < 0 ? path : path[(dot + 1)..];
        }

        private static void WriteName(Span<byte> destination, FName name)
        {
            BinaryPrimitives.WriteInt32LittleEndian(destination, name.Index);
            BinaryPrimitives.WriteInt32LittleEndian(destination[4..], name.Number);
        }

        private static List<NameEntry> ReadNames(byte[] data, int offset, int count, out int length)
        {
            var names = new List<NameEntry>(count);
            int pos = offset;
            for (int i = 0; i < count; i++)
            {
                int start = pos;
                int stringLength = Int32At(data, pos);
                pos += 4;
                string value;
                if (stringLength >= 0)
                {
                    Require(data, pos, stringLength);
                    value = Encoding.Latin1.GetString(data, pos, stringLength).TrimEnd('\0');
                    pos += stringLength;
                }
                else
                {
                    int byteLength = checked(-stringLength * 2);
                    Require(data, pos, byteLength);
                    value = Encoding.Unicode.GetString(data, pos, byteLength).TrimEnd('\0');
                    pos += byteLength;
                }

                Require(data, pos, 8);
                pos += 8;
                names.Add(new NameEntry(value, data[start..pos]));
            }

            length = pos - offset;
            return names;
        }

        private static List<ImportEntry> ReadImports(byte[] data, int offset, int count)
        {
            Require(data, offset, checked(count * ImportEntrySize));
            var imports = new List<ImportEntry>(count);
            for (int i = 0; i < count; i++)
            {
                int pos = offset + i * ImportEntrySize;
                imports.Add(new ImportEntry(
                    new FName(Int32At(data, pos), Int32At(data, pos + 4)),
                    new FName(Int32At(data, pos + 8), Int32At(data, pos + 12)),
                    Int32At(data, pos + 16),
                    new FName(Int32At(data, pos + 20), Int32At(data, pos + 24))));
            }
            return imports;
        }

        private static List<ExportEntry> ReadExports(byte[] data, int offset, int count, out int length)
        {
            var exports = new List<ExportEntry>(count);
            int pos = offset;
            for (int i = 0; i < count; i++)
            {
                int start = pos;
                Require(data, pos, ExportFixedFieldsSize + 4);
                int classIndex = Int32At(data, pos);
                int superIndex = Int32At(data, pos + 4);
                int outerIndex = Int32At(data, pos + 8);
                var objectName = new FName(Int32At(data, pos + 12), Int32At(data, pos + 16));
                int archetypeIndex = Int32At(data, pos + 20);
                int serialSize = Int32At(data, pos + 32);
                int serialOffset = Int32At(data, pos + 36);
                pos += ExportFixedFieldsSize;

                int componentCount = Count(Int32At(data, pos), "component");
                pos += 4 + componentCount * 12;
                uint exportFlags = UInt32At(data, pos);
                pos += 4;
                int netObjectCount = Count(Int32At(data, pos), "net object");
                pos += 4 + netObjectCount * 4;

                // PackageGuid and PackageFlags end the entry.
                pos += 20;
                Require(data, start, pos - start);

                exports.Add(new ExportEntry(data[start..pos])
                {
                    ClassIndex = classIndex,
                    SuperIndex = superIndex,
                    OuterIndex = outerIndex,
                    ObjectName = objectName,
                    ArchetypeIndex = archetypeIndex,
                    SerialSize = serialSize,
                    SerialOffset = serialOffset,
                    ExportFlags = exportFlags,
                });
            }

            length = pos - offset;
            return exports;
        }

        private static int SkipString(byte[] data, int pos)
        {
            int length = Int32At(data, pos);
            int byteLength = length >= 0 ? length : checked(-length * 2);
            Require(data, pos + 4, byteLength);
            return pos + 4 + byteLength;
        }

        private static int Count(int value, string what)
        {
            if (value < 0 || value > MaxTableCount)
                throw new InvalidDataException($"The package has an invalid {what} count ({value}).");
            return value;
        }

        private static void Require(byte[] data, int offset, int length)
        {
            if (offset < 0 || length < 0 || offset > data.Length - length)
                throw new InvalidDataException("The package is shorter than its summary says.");
        }

        private static int Int32At(byte[] data, int offset)
        {
            Require(data, offset, 4);
            return BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
        }

        private static uint UInt32At(byte[] data, int offset)
        {
            Require(data, offset, 4);
            return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        }

        private readonly record struct FName(int Index, int Number);

        private sealed record NameEntry(string Value, byte[] Raw);

        private sealed record ImportEntry(FName ClassPackage, FName ClassName, int OuterIndex, FName ObjectName);

        private sealed class ExportEntry(byte[] raw)
        {
            public byte[] Raw { get; } = raw;
            public int ClassIndex { get; init; }
            public int SuperIndex { get; init; }
            public int OuterIndex { get; init; }
            public FName ObjectName { get; set; }
            public int ArchetypeIndex { get; init; }
            public int SerialSize { get; init; }
            public int SerialOffset { get; init; }
            public uint ExportFlags { get; init; }
        }
    }
}
