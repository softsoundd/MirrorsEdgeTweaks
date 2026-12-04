using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.Tests.TestSupport;

namespace MirrorsEdgeTweaks.Tests
{
    public class UePackageEditorTests
    {
        private const string PackageName = "Sample";

        // The sample's summary holds the package flags after the "None" folder name.
        private const int PackageFlagsPosition = 21;

        // The material's Parent value follows its NetIndex and the 24-byte tag header.
        private const int ParentValue = 4 + 24;

        [Fact]
        public void Saves_ReturnTheSameBytes_WithoutChanges()
        {
            var sample = new Sample();

            Assert.Equal(sample.Package, Open(sample.Package).SaveGrowingHeader());
            Assert.Equal(sample.Package, Open(sample.Package).SaveTablesAtEnd());
        }

        [Fact]
        public void SaveGrowingHeader_MakesRoomForNewImports_AndRemovingThemRestoresThePackage()
        {
            var sample = new Sample();
            UePackageEditor editor = Open(sample.Package);
            int import = AddMaterialImport(editor, sample);

            byte[] grown = editor.SaveGrowingHeader();

            UePackageEditor saved = Open(grown);
            int shift = saved.HeaderSize - editor.HeaderSize;
            Assert.True(shift > 0);
            Assert.False(saved.TablesAtEnd);
            Assert.Equal("Other.NewMaterial", saved.QualifiedPath(import));
            Assert.Equal(import, saved.ReadInt32(saved.SerialOffset(sample.Material) + ParentValue));
            Assert.Equal(SyntheticTablesPackage.Guid, saved.SummaryGuid);
            for (int export = 1; export <= saved.ExportCount; export++)
            {
                Assert.Equal(editor.SerialOffset(export) + shift, saved.SerialOffset(export));
                if (export != sample.Material)
                    Assert.Equal(Data(sample.Package, editor, export), Data(grown, saved, export));
            }

            UePackageEditor reverting = Open(grown);
            RevertMaterialImport(reverting, sample);
            Assert.Equal(sample.Package, reverting.SaveGrowingHeader());
        }

        [Fact]
        public void SaveTablesAtEnd_KeepsTheExportData_AndRemovingTheImportsRestoresThePackage()
        {
            var sample = new Sample();
            UePackageEditor editor = Open(sample.Package);
            int import = AddMaterialImport(editor, sample);

            byte[] moved = editor.SaveTablesAtEnd();

            UePackageEditor saved = Open(moved);
            Assert.True(saved.TablesAtEnd);
            Assert.Equal(editor.HeaderSize, saved.HeaderSize);
            Assert.Equal("Other.NewMaterial", saved.QualifiedPath(import));
            Assert.Equal(sample.Package[..editor.HeaderSize], moved[..editor.HeaderSize].Select((b, i) => IsSummaryTableField(i) ? sample.Package[i] : b).ToArray());
            for (int export = 1; export <= saved.ExportCount; export++)
                Assert.Equal(editor.SerialOffset(export), saved.SerialOffset(export));

            UePackageEditor reverting = Open(moved);
            RevertMaterialImport(reverting, sample);
            Assert.Equal(sample.Package, reverting.SaveTablesAtEnd());
        }

        [Fact]
        public void SaveGrowingHeader_MovesTablesBackFromTheEndOfTheFile()
        {
            var sample = new Sample();
            UePackageEditor moving = Open(sample.Package);
            AddMaterialImport(moving, sample);
            UePackageEditor growing = Open(sample.Package);
            AddMaterialImport(growing, sample);

            byte[] restored = Open(moving.SaveTablesAtEnd()).SaveGrowingHeader();

            Assert.Equal(growing.SaveGrowingHeader(), restored);
        }

        [Fact]
        public void RenameExport_RenamesThePathsOfTheExportsInside()
        {
            var sample = new Sample();
            UePackageEditor editor = Open(sample.Package);
            Assert.Equal("Embedded.Texture", editor.QualifiedPath(sample.Texture));
            Assert.Equal($"{PackageName}.Material", editor.QualifiedPath(sample.Material));

            editor.RenameExport(sample.Embedded, "Embedded_Local");
            UePackageEditor saved = Open(editor.SaveGrowingHeader());

            Assert.Equal("Embedded_Local.Texture", saved.QualifiedPath(sample.Texture));
            Assert.Equal(sample.Texture, saved.FindExportByPath("Embedded_Local.Texture", "Texture2D"));
            Assert.Equal(0, saved.FindObject("Embedded.Texture", "Texture2D"));
        }

        [Fact]
        public void ReadProperties_ReadsObjectStructAndBoolTags()
        {
            var sample = new Sample();
            UePackageEditor editor = Open(sample.Package);

            List<PropertyTag> tags = editor.ReadProperties(sample.Material, 4, out int end);

            Assert.Equal(new[] { "Parent", "Offset", "Enabled" }, tags.Select(t => t.Name));
            Assert.Equal(sample.Embedded, editor.ReadInt32(tags[0].ValueOffset));
            Assert.Equal(1f, BitConverter.ToSingle(editor.ReadBytes(tags[1].ValueOffset, 4)));
            Assert.Equal(1, editor.ReadInt32(tags[2].ValueOffset));
            Assert.Equal(editor.SerialOffset(sample.Material) + editor.SerialSize(sample.Material), end);
        }

        [Fact]
        public void ReadStructArray_ReadsEachElement()
        {
            var sample = new Sample();
            UePackageEditor editor = Open(sample.Package);
            PropertyTag array = Assert.Single(editor.ReadProperties(sample.Instance, 4, out _));

            List<List<PropertyTag>> elements = editor.ReadStructArray(sample.Instance, array);

            Assert.Equal(new[] { "Brightness", "Contrast" }, elements.Select(element => editor.ReadName(element[0].ValueOffset)));
            Assert.Equal(new[] { 1.2f, 0.5f }, elements.Select(element => BitConverter.ToSingle(editor.ReadBytes(element[1].ValueOffset, 4))));
        }

        [Fact]
        public void ReadStructArray_RefusesAPropertyThatIsNotAnArray()
        {
            var sample = new Sample();
            UePackageEditor editor = Open(sample.Package);
            PropertyTag parent = editor.ReadProperties(sample.Material, 4, out _)[0];

            Assert.Throws<InvalidDataException>(() => editor.ReadStructArray(sample.Material, parent));
        }

        [Fact]
        public void WriteBytes_RefusesTheHeader()
        {
            UePackageEditor editor = Open(new Sample().Package);

            Assert.Throws<InvalidOperationException>(() => editor.WriteInt32(editor.HeaderSize - 4, 1));
        }

        [Fact]
        public void FromBytes_RefusesACompressedPackage()
        {
            byte[] package = new Sample().Package;
            BitConverter.GetBytes(SyntheticTablesPackage.CookedScriptFlags | 0x02000000).CopyTo(package, PackageFlagsPosition);

            Assert.Throws<InvalidDataException>(() => Open(package));
        }

        private static UePackageEditor Open(byte[] package) => UePackageEditor.FromBytes(package, PackageName);

        // Points the material's Parent at a new import of a package that the sample does not import yet.
        private static int AddMaterialImport(UePackageEditor editor, Sample sample)
        {
            int import = editor.EnsureImport("Engine", "Material", editor.EnsurePackageImport("Other"), "NewMaterial");
            editor.WriteInt32(editor.SerialOffset(sample.Material) + ParentValue, import);
            return import;
        }

        private static void RevertMaterialImport(UePackageEditor editor, Sample sample)
        {
            editor.WriteInt32(editor.SerialOffset(sample.Material) + ParentValue, sample.Embedded);
            Assert.Equal(2, editor.RemoveTailImports(index => index < -sample.ImportCount));
            Assert.Equal(2, editor.RemoveTailNames(name => name is "Other" or "NewMaterial"));
        }

        private static byte[] Data(byte[] package, UePackageEditor editor, int export) =>
            package[editor.SerialOffset(export)..(editor.SerialOffset(export) + editor.SerialSize(export))];

        // The sample's summary holds its table counts and offsets in bytes 25 to 52, and its generation counts in bytes 73 to 80.
        private static bool IsSummaryTableField(int position) => position is >= 25 and < 53 or >= 73 and < 81;

        private sealed class Sample
        {
            public Sample()
            {
                var builder = new SyntheticTablesPackage();
                int core = builder.Import("Core", "Package", 0, "Core");
                int engine = builder.Import("Core", "Package", 0, "Engine");
                int packageClass = builder.Import("Core", "Class", core, "Package");
                int materialClass = builder.Import("Core", "Class", engine, "Material");
                int textureClass = builder.Import("Core", "Class", engine, "Texture2D");
                int instanceClass = builder.Import("Core", "Class", engine, "MaterialInstanceConstant");
                ImportCount = 6;

                Embedded = builder.Export(packageClass, 0, "Embedded", new byte[12], SyntheticTablesPackage.ForcedExport);
                Texture = builder.Export(textureClass, Embedded, "Texture", Enumerable.Range(0, 64).Select(i => (byte)i).ToArray());

                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write(0);                                    // NetIndex
                builder.WriteTag(writer, "Parent", "ObjectProperty", 4);
                writer.Write(Embedded);
                builder.WriteTag(writer, "Offset", "StructProperty", 4);
                writer.Write((long)builder.Name("Vector2D"));
                writer.Write(1f);
                builder.WriteTag(writer, "Enabled", "BoolProperty", 0);
                writer.Write(1);
                builder.WriteNone(writer);
                writer.Flush();
                Material = builder.Export(materialClass, 0, "Material", stream.ToArray());
                Instance = builder.Export(instanceClass, 0, "Instance", ScalarParameters(builder, ("Brightness", 1.2f), ("Contrast", 0.5f)));

                Package = builder.Build();
            }

            // Writes the NetIndex and an array of scalar parameter structs, as material instances store them.
            private static byte[] ScalarParameters(SyntheticTablesPackage builder, params (string Name, float Value)[] parameters)
            {
                using var elements = new MemoryStream();
                using var elementWriter = new BinaryWriter(elements);
                foreach (var (name, value) in parameters)
                {
                    builder.WriteTag(elementWriter, "ParameterName", "NameProperty", 8);
                    elementWriter.Write((long)builder.Name(name));
                    builder.WriteTag(elementWriter, "ParameterValue", "FloatProperty", 4);
                    elementWriter.Write(value);
                    builder.WriteNone(elementWriter);
                }
                elementWriter.Flush();

                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write(0);                                    // NetIndex
                builder.WriteTag(writer, "ScalarParameterValues", "ArrayProperty", 4 + (int)elements.Length);
                writer.Write(parameters.Length);
                writer.Write(elements.ToArray());
                builder.WriteNone(writer);
                writer.Flush();
                return stream.ToArray();
            }

            public byte[] Package { get; }

            public int ImportCount { get; }

            public int Embedded { get; }

            public int Texture { get; }

            public int Material { get; }

            public int Instance { get; }
        }
    }
}
