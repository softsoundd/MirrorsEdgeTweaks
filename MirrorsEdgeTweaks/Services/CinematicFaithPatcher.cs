using MirrorsEdgeTweaks.Helpers;
using System.IO;
using System.Security.Cryptography;

namespace MirrorsEdgeTweaks.Services
{
    public enum CinematicFaithState
    {
        NotApplied,
        Applied,
    }

    // Gives Faith the higher-quality materials of the game's final sequence, and fixes the inside-out armband on her first-person arms.
    // The cooked TdGame versions hold copies of Faith's meshes in TdGame.u, while the TdGame Fix imports them from the character packages.
    // Each change goes to the package that holds the mesh the player pawn loads.
    public static class CinematicFaithPatcher
    {
        private const string ThirdPersonPackage = "CH_TKY_Crim_Fixer";
        private const string FirstPersonPackage = "CH_TKY_Crim_Fixer_1P";
        private const string CinematicPackage = "CH_Faith_Cinematic";
        private const string MaterialsPackage = "CH_Materials";

        // TdGame.u's own copy of CH_Faith_Cinematic is renamed to this, so its name no longer stands in for the real package.
        private const string RenamedCinematicCopy = "CH_Faith_Cinematic_Local";

        private const string PackageClass = "Package";
        private const string MaterialClass = "Material";
        private const string MaterialInstanceClass = "MaterialInstanceConstant";
        private const string TextureClass = "Texture2D";
        private const string SkeletalMeshClass = "SkeletalMesh";
        private const string PawnDefaults = "Default__TdPlayerPawn";

        // An object's tagged properties follow its NetIndex.
        // A component template inside a class default object also starts with its TemplateOwnerClass and TemplateName.
        private const int ObjectPropertiesStart = 4;
        private const int ComponentTemplatePropertiesStart = 16;

        private const int FaceSize = 3 * sizeof(ushort);

        private const string LegacyFilesProblem =
            "The Cinematic Faith Model files from an older version of Mirror's Edge Tweaks are still installed. " +
            "Restart Mirror's Edge Tweaks and accept the prompt to restore the original files first.";

        private const string PawnProblem =
            "TdGame.u does not load Faith's models the way Mirror's Edge Tweaks expects, so the Cinematic Faith Model cannot be applied. " +
            "Verify your game files or reinstall your TdGame version.";

        private sealed record ObjectRef(string Package, string Name, string ClassName)
        {
            public string Path => Package + "." + Name;
        }

        private sealed record SlotSwap(int Slot, ObjectRef? Stock, ObjectRef Cinematic);

        private sealed record FaithMesh(string Component, ObjectRef Mesh, string Description, SlotSwap[] Slots, int SlotCount);

        private static ObjectRef StockMaterial(string name, string className = MaterialInstanceClass) =>
            new(ThirdPersonPackage, name, className);

        private static ObjectRef CinematicMaterial(string name, string className = MaterialInstanceClass) =>
            new(CinematicPackage, name, className);

        private const string GloveDescription = "Faith's glove material";
        private static readonly ObjectRef GloveMaterial = new(FirstPersonPackage, "MI_Faith_1P_Gloves", MaterialInstanceClass);

        // The game draws a material instance with the texture slots it was cooked with, so the glove must keep this parent.
        private static readonly ObjectRef GloveParent = new(MaterialsPackage, "M_Cloth_SH", MaterialClass);

        // M_Cloth_SH adds a fill light that makes the gloves glow in the dark.
        // The fill takes its colour from this texture parameter, so a black texture switches it off.
        private const string GloveFillParameter = "Southern hemisphere";
        private static readonly ObjectRef GloveFillOff = new(MaterialsPackage, "CH_Dummy_BLACK", TextureClass);

        private static readonly FaithMesh ThirdPersonMesh = new("TdPawnMesh3p",
            new ObjectRef(ThirdPersonPackage, "SK_TKY_Crim_Fixer", SkeletalMeshClass),
            "Faith's third-person model",
            new SlotSwap[]
            {
                new(0, null, CinematicMaterial("MI_FaithCine_Teeth")),
                new(1, StockMaterial("unlitAlpha", MaterialClass), CinematicMaterial("M_FaithCine_Unlit", MaterialClass)),
                new(2, StockMaterial("MI_Faith_Lowres_Face"), CinematicMaterial("MI_FaithCine_Face_Skin")),
                new(3, StockMaterial("MI_Faith_Lowres_Upper"), CinematicMaterial("MI_FaithCine_Arms_Skin")),
                new(4, StockMaterial("MI_Faith_Lowres_Lower"), CinematicMaterial("MI_FaithCine_Lower_Cloth")),
                new(5, StockMaterial("MI_Faith_Lowres_Upper"), CinematicMaterial("MI_FaithCine_Upper_Cloth")),
                // The final sequence's own model wears the first-person glove material.
                new(6, StockMaterial("MI_Faith_Lowres_Glove"), GloveMaterial),
                new(7, StockMaterial("M_Faith_Eyes"), CinematicMaterial("MI_FaithCine_Eyes")),
                new(8, StockMaterial("MI_Faith_Lowres_Hair"), CinematicMaterial("M_FaithCine_Hair_AlphaBlend", MaterialClass)),
                new(9, StockMaterial("MI_Faith_Lowres_Hair"), CinematicMaterial("MI_FaithCine_Hair")),
            },
            SlotCount: 10);

        private static readonly FaithMesh LowerBodyMesh = new("TdPawnMesh1pLowerBody",
            new ObjectRef(FirstPersonPackage, "SK_LowerBody", SkeletalMeshClass),
            "Faith's first-person body",
            new SlotSwap[]
            {
                new(0, StockMaterial("MI_Faith_Lowres_Upper"), CinematicMaterial("MI_FaithCine_Upper_Cloth")),
                new(2, StockMaterial("MI_Faith_Lowres_Upper"), CinematicMaterial("MI_FaithCine_Upper_Cloth")),
            },
            SlotCount: 3);

        private static readonly FaithMesh UpperBodyMesh = new("TdPawnMesh1p",
            new ObjectRef(FirstPersonPackage, "SK_UpperBody", SkeletalMeshClass),
            "Faith's first-person arms",
            Array.Empty<SlotSwap>(),
            SlotCount: 2);

        private static readonly string[] EmbeddedCinematicTextures =
            { "Faith_Cine_Lower_C", "Faith_Cine_Lower_Fresnel", "Faith_Cine_Lower_N", "Faith_Cine_Lower_S" };

        // These faces of SK_UpperBody's first LOD wind the wrong way in every release, which turns the armband inside out.
        private static readonly (int First, int Last)[] ArmbandFaces = { (5059, 5366), (5754, 5763), (6866, 6875) };
        private static readonly byte[] StockArmbandHash =
            Convert.FromHexString("B7143E73C0C0A4F33C735B07D50CAB65C862664525FEE689E0EC9DDCBDAAA770");
        private static readonly byte[] FixedArmbandHash =
            Convert.FromHexString("07FCF30179F0708732C0F73F3942D50B6E35F394E75EF5DF905F738086E9622B");

        // Removal takes these imports off the end of a table, together with the names that only they use.
        private static readonly HashSet<string> AddedImports = BuildAddedImports();
        private static readonly HashSet<string> AddedNames = BuildAddedNames();

        private enum Part
        {
            Stock,
            Cinematic,
            Unknown,
        }

        private sealed record MeshLocation(UePackageEditor Package, int Export);

        // Holds the file offsets of the glove material's Parent reference and of its fill texture's value.
        private readonly record struct GloveFields(int Parent, int Fill);

        private sealed record ApplyPlan(
            MeshLocation ThirdPerson, Part ThirdPersonState,
            MeshLocation LowerBody, Part LowerBodyState,
            MeshLocation UpperBody, Part ArmbandState,
            UePackageEditor FirstPerson, Part GloveState);

        // Offset is relative to the start of the export.
        private sealed record RemappedReference(int Export, int Offset, int Value);

        private sealed record PackageOutput(string Path, byte[] Original, byte[] Content);

        // The third-person mesh that the game loads decides the state.
        public static CinematicFaithState DetectState(string gameDirectoryPath)
        {
            try
            {
                MeshLocation thirdPerson = LocateRuntimeMesh(new FaithFiles(gameDirectoryPath), ThirdPersonMesh);
                return SafeSlotState(thirdPerson, ThirdPersonMesh) == Part.Cinematic
                    ? CinematicFaithState.Applied
                    : CinematicFaithState.NotApplied;
            }
            catch (Exception)
            {
                return CinematicFaithState.NotApplied;
            }
        }

        // Applies or removes every part of the setting, and returns whether any file changed.
        // Removal also covers packages that an earlier TdGame version used, so changing the TdGame version never strands a change.
        public static bool Reconcile(string gameDirectoryPath, bool enabled)
        {
            var files = new FaithFiles(gameDirectoryPath);
            var remapped = new List<RemappedReference>();
            if (enabled)
                Apply(files, PlanApply(files), remapped);
            else
                Remove(files);

            List<PackageOutput> outputs = BuildOutputs(files);
            if (outputs.Count == 0)
                return false;

            Validate(files, outputs, enabled, remapped);
            Write(outputs);
            return true;
        }

        private static ApplyPlan PlanApply(FaithFiles files)
        {
            if (CinematicFaithHelper.FindLegacyFiles(files.GameDirectoryPath).Count > 0)
                throw new UserFacingException(LegacyFilesProblem);

            ApplyPlan plan = PlanStates(files);
            if (plan.ThirdPersonState == Part.Unknown)
                throw new UserFacingException(ChangedProblem(ThirdPersonMesh.Description));
            if (plan.LowerBodyState == Part.Unknown)
                throw new UserFacingException(ChangedProblem(LowerBodyMesh.Description));
            if (plan.ArmbandState == Part.Unknown)
                throw new UserFacingException(ChangedProblem(UpperBodyMesh.Description));
            if (plan.GloveState == Part.Unknown || plan.FirstPerson.FindObject(GloveFillOff.Path, GloveFillOff.ClassName) == 0)
                throw new UserFacingException(ChangedProblem(GloveDescription));

            CheckInstalledObjects(files);
            return plan;
        }

        private static ApplyPlan PlanStates(FaithFiles files)
        {
            MeshLocation thirdPerson = LocateRuntimeMesh(files, ThirdPersonMesh);
            MeshLocation lowerBody = LocateRuntimeMesh(files, LowerBodyMesh);
            MeshLocation upperBody = LocateRuntimeMesh(files, UpperBodyMesh);
            UePackageEditor firstPerson = files.Open(files.PackageFile(FirstPersonPackage));
            return new ApplyPlan(
                thirdPerson, SafeSlotState(thirdPerson, ThirdPersonMesh),
                lowerBody, SafeSlotState(lowerBody, LowerBodyMesh),
                upperBody, SafeArmbandState(upperBody),
                firstPerson, SafeGloveState(firstPerson));
        }

        private static void Apply(FaithFiles files, ApplyPlan plan, List<RemappedReference> remapped)
        {
            UePackageEditor tdGame = files.TdGame;
            if (plan.ThirdPerson.Package == tdGame || plan.LowerBody.Package == tdGame)
                remapped.AddRange(PrepareTdGame(tdGame));

            if (plan.ThirdPersonState == Part.Stock)
                SetSlots(plan.ThirdPerson, ThirdPersonMesh, cinematic: true);
            if (plan.LowerBodyState == Part.Stock)
                SetSlots(plan.LowerBody, LowerBodyMesh, cinematic: true);
            if (plan.ArmbandState == Part.Stock)
                FlipArmband(plan.UpperBody);
            if (plan.GloveState == Part.Stock)
                SetGlove(plan.FirstPerson, cinematic: true);
        }

        private static void Remove(FaithFiles files)
        {
            foreach (FaithMesh mesh in new[] { ThirdPersonMesh, LowerBodyMesh })
            {
                foreach (MeshLocation copy in KnownCopies(files, mesh))
                {
                    if (SafeSlotState(copy, mesh) == Part.Cinematic)
                        SetSlots(copy, mesh, cinematic: false);
                }
            }

            foreach (MeshLocation copy in KnownCopies(files, UpperBodyMesh))
            {
                if (SafeArmbandState(copy) == Part.Cinematic)
                    FlipArmband(copy);
            }

            if (files.TryOpen(files.PackageFile(FirstPersonPackage)) is { } firstPerson && SafeGloveState(firstPerson) == Part.Cinematic)
                SetGlove(firstPerson, cinematic: false);

            if (files.TryOpen(files.TdGamePath) is { } tdGame)
                RestoreTdGame(tdGame);
            foreach (string packageName in new[] { ThirdPersonPackage, FirstPersonPackage })
            {
                if (files.TryOpen(files.PackageFile(packageName)) is { } package)
                    RemoveAddedTables(package);
            }
        }

        // Finds the copy of the mesh that the player pawn's component uses.
        private static MeshLocation LocateRuntimeMesh(FaithFiles files, FaithMesh mesh)
        {
            UePackageEditor tdGame = files.TdGame;
            int defaults = tdGame.FindExport(PawnDefaults, 0);
            int component = defaults == 0 ? 0 : tdGame.FindExport(mesh.Component, defaults);
            if (component == 0)
                throw new UserFacingException(PawnProblem);

            PropertyTag tag = FindTag(tdGame.ReadProperties(component, ComponentTemplatePropertiesStart, out _), "SkeletalMesh", "ObjectProperty", 4);
            int meshRef = tag.Name == null ? 0 : tdGame.ReadInt32(tag.ValueOffset);
            if (meshRef == 0)
                throw new UserFacingException(PawnProblem);
            if (!tdGame.ClassName(meshRef).Equals(SkeletalMeshClass, StringComparison.OrdinalIgnoreCase)
                || !tdGame.QualifiedPath(meshRef).Equals(mesh.Mesh.Path, StringComparison.OrdinalIgnoreCase))
                throw new UserFacingException(ChangedProblem(mesh.Description));

            if (meshRef > 0)
                return new MeshLocation(tdGame, meshRef);

            string path = files.PackageFile(mesh.Mesh.Package);
            UePackageEditor package = files.Open(path);
            int export = package.FindExportByPath(mesh.Mesh.Path, SkeletalMeshClass);
            if (export <= 0)
                throw new UserFacingException(MissingObjectProblem(path, mesh.Mesh.Name));
            return new MeshLocation(package, export);
        }

        // Lists every copy of the mesh that an earlier change could be in, whichever TdGame version was installed when it was made.
        private static IEnumerable<MeshLocation> KnownCopies(FaithFiles files, FaithMesh mesh)
        {
            foreach (string path in new[] { files.TdGamePath, files.PackageFile(mesh.Mesh.Package) })
            {
                if (files.TryOpen(path) is not { } package)
                    continue;
                int export = package.FindExportByPath(mesh.Mesh.Path, SkeletalMeshClass);
                if (export > 0)
                    yield return new MeshLocation(package, export);
            }
        }

        private static Part SafeSlotState(MeshLocation location, FaithMesh mesh)
        {
            try
            {
                var (offset, count) = SkeletalMeshLayout.FindMaterials(location.Package, location.Export);
                if (count != mesh.SlotCount)
                    return Part.Unknown;

                bool stock = true;
                bool cinematic = true;
                foreach (SlotSwap swap in mesh.Slots)
                {
                    int reference = location.Package.ReadInt32(offset + swap.Slot * 4);
                    stock &= Matches(location.Package, reference, swap.Stock);
                    cinematic &= Matches(location.Package, reference, swap.Cinematic);
                }
                return stock ? Part.Stock : cinematic ? Part.Cinematic : Part.Unknown;
            }
            catch (InvalidDataException)
            {
                return Part.Unknown;
            }
        }

        private static void SetSlots(MeshLocation location, FaithMesh mesh, bool cinematic)
        {
            var (offset, _) = SkeletalMeshLayout.FindMaterials(location.Package, location.Export);
            foreach (SlotSwap swap in mesh.Slots)
            {
                ObjectRef? material = cinematic ? swap.Cinematic : swap.Stock;
                int reference = material == null ? 0
                    : cinematic ? EnsureObject(location.Package, material)
                    : FindExisting(location.Package, material, mesh.Description);
                location.Package.WriteInt32(offset + swap.Slot * 4, reference);
            }
        }

        // Returns Stock for the shipped winding.
        // Returns Cinematic for the fixed winding.
        private static Part SafeArmbandState(MeshLocation location)
        {
            try
            {
                var (indices, indexCount) = SkeletalMeshLayout.FindFirstLodIndices(location.Package, location.Export);
                if (ArmbandFaces[^1].Last >= indexCount / 3)
                    return Part.Unknown;

                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                foreach (var (first, last) in ArmbandFaces)
                    hash.AppendData(location.Package.ReadBytes(indices + first * FaceSize, (last - first + 1) * FaceSize));
                byte[] digest = hash.GetHashAndReset();

                return digest.AsSpan().SequenceEqual(StockArmbandHash) ? Part.Stock
                    : digest.AsSpan().SequenceEqual(FixedArmbandHash) ? Part.Cinematic
                    : Part.Unknown;
            }
            catch (InvalidDataException)
            {
                return Part.Unknown;
            }
        }

        // Reverses each armband face's winding by swapping its first and last vertex, which also undoes an earlier flip.
        private static void FlipArmband(MeshLocation location)
        {
            UePackageEditor package = location.Package;
            var (indices, _) = SkeletalMeshLayout.FindFirstLodIndices(package, location.Export);
            foreach (var (first, last) in ArmbandFaces)
            {
                for (int face = first; face <= last; face++)
                {
                    int offset = indices + face * FaceSize;
                    ushort firstVertex = package.ReadUInt16(offset);
                    package.WriteUInt16(offset, package.ReadUInt16(offset + 2 * sizeof(ushort)));
                    package.WriteUInt16(offset + 2 * sizeof(ushort), firstVertex);
                }
            }
        }

        private static Part SafeGloveState(UePackageEditor firstPerson)
        {
            try
            {
                if (LocateGlove(firstPerson) is not { } glove || !Matches(firstPerson, firstPerson.ReadInt32(glove.Parent), GloveParent))
                    return Part.Unknown;

                int fill = firstPerson.ReadInt32(glove.Fill);
                return fill == 0 ? Part.Stock
                    : Matches(firstPerson, fill, GloveFillOff) ? Part.Cinematic
                    : Part.Unknown;
            }
            catch (InvalidDataException)
            {
                return Part.Unknown;
            }
        }

        private static void SetGlove(UePackageEditor firstPerson, bool cinematic)
        {
            if (LocateGlove(firstPerson) is not { } glove)
                throw new UserFacingException(ChangedProblem(GloveDescription));
            firstPerson.WriteInt32(glove.Fill, cinematic ? FindExisting(firstPerson, GloveFillOff, GloveDescription) : 0);
        }

        // Returns null when MI_Faith_1P_Gloves or one of its fields is missing.
        private static GloveFields? LocateGlove(UePackageEditor firstPerson)
        {
            int glove = firstPerson.FindExportByPath(GloveMaterial.Path, GloveMaterial.ClassName);
            if (glove <= 0)
                return null;

            List<PropertyTag> properties = firstPerson.ReadProperties(glove, ObjectPropertiesStart, out _);
            PropertyTag parent = FindTag(properties, "Parent", "ObjectProperty", 4);
            int fill = TextureParameterOffset(firstPerson, glove, properties, GloveFillParameter);
            return parent.Name == null || fill < 0 ? null : new GloveFields(parent.ValueOffset, fill);
        }

        // Returns the file offset of the texture parameter's value.
        // Returns -1 when the material instance has no such parameter.
        private static int TextureParameterOffset(UePackageEditor package, int material, List<PropertyTag> properties, string parameterName)
        {
            PropertyTag array = FindTag(properties, "TextureParameterValues", "ArrayProperty");
            if (array.Name == null)
                return -1;

            foreach (List<PropertyTag> parameter in package.ReadStructArray(material, array))
            {
                PropertyTag name = FindTag(parameter, "ParameterName", "NameProperty", 8);
                PropertyTag value = FindTag(parameter, "ParameterValue", "ObjectProperty", 4);
                if (name.Name != null && value.Name != null
                    && package.ReadName(name.ValueOffset).Equals(parameterName, StringComparison.OrdinalIgnoreCase))
                    return value.ValueOffset;
            }
            return -1;
        }

        // A cooked package never loads an import whose outer is one of its own exports, so the new imports need a real CH_Faith_Cinematic package import.
        // TdGame.u's own copy of that package holds four lower-body textures, so the copy is renamed and its users import the textures instead.
        private static List<RemappedReference> PrepareTdGame(UePackageEditor tdGame)
        {
            int copy = tdGame.FindExport(CinematicPackage, 0, PackageClass);
            if (copy != 0)
                tdGame.RenameExport(copy, RenamedCinematicCopy);
            else
                copy = tdGame.FindExport(RenamedCinematicCopy, 0, PackageClass);

            tdGame.EnsurePackageImport(CinematicPackage);
            List<RemappedReference> remapped = copy == 0 ? new List<RemappedReference>() : RemapEmbeddedTextures(tdGame, copy, toImports: true);

            // A package with this flag never loads its imports from disk, so the cinematic materials would not load.
            if (tdGame.IsCooked)
                tdGame.PackageFlags &= ~UePackageEditor.PackageFlagRequireImportsAlreadyLoaded;

            return remapped;
        }

        private static void RestoreTdGame(UePackageEditor tdGame)
        {
            int copy = tdGame.FindExport(RenamedCinematicCopy, 0, PackageClass);
            if (copy == 0 && !HasAddedTailImport(tdGame))
                return;

            if (copy != 0)
            {
                RemapEmbeddedTextures(tdGame, copy, toImports: false);
                tdGame.RenameExport(copy, CinematicPackage);
            }

            if (tdGame.IsCooked)
                tdGame.PackageFlags |= UePackageEditor.PackageFlagRequireImportsAlreadyLoaded;
            RemoveAddedTables(tdGame);
        }

        // Every TdGame version refers to these textures only from MI_SHtest, with 4-byte aligned object indices.
        private static List<RemappedReference> RemapEmbeddedTextures(UePackageEditor tdGame, int copy, bool toImports)
        {
            var replacements = new Dictionary<int, int>();
            foreach (string name in EmbeddedCinematicTextures)
            {
                int local = tdGame.FindExport(name, copy, TextureClass);
                if (local == 0)
                    continue;

                var texture = new ObjectRef(CinematicPackage, name, TextureClass);
                int imported = toImports ? EnsureObject(tdGame, texture) : tdGame.FindObject(texture.Path, TextureClass);
                if (imported >= 0)
                    continue;

                if (toImports)
                    replacements[local] = imported;
                else
                    replacements[imported] = local;
            }

            var remapped = new List<RemappedReference>();
            if (replacements.Count == 0)
                return remapped;

            for (int export = 1; export <= tdGame.ExportCount; export++)
            {
                if (!IsMaterialClass(tdGame.ClassName(export)) || IsInside(tdGame, export, copy))
                    continue;

                int start = tdGame.SerialOffset(export);
                int size = tdGame.SerialSize(export);
                for (int relative = 0; relative + 4 <= size; relative += 4)
                {
                    if (!replacements.TryGetValue(tdGame.ReadInt32(start + relative), out int replacement))
                        continue;
                    tdGame.WriteInt32(start + relative, replacement);
                    remapped.Add(new RemappedReference(export, relative, replacement));
                }
            }
            return remapped;
        }

        private static void RemoveAddedTables(UePackageEditor package)
        {
            var candidates = new HashSet<int>();
            for (int index = -package.ImportCount; index < 0 && IsAddedImport(package, index); index++)
                candidates.Add(index);

            if (candidates.Count > 0)
            {
                HashSet<int> used = FindImportsUsedByExports(package, candidates);
                package.RemoveTailImports(index => candidates.Contains(index) && !used.Contains(index));
            }
            package.RemoveTailNames(AddedNames.Contains);
        }

        // Material slots and materials are the only exports that refer to the added imports.
        private static HashSet<int> FindImportsUsedByExports(UePackageEditor package, HashSet<int> candidates)
        {
            var used = new HashSet<int>();
            for (int export = 1; export <= package.ExportCount; export++)
            {
                string className = package.ClassName(export);
                bool isMesh = className.Equals(SkeletalMeshClass, StringComparison.OrdinalIgnoreCase);
                if (!isMesh && !IsMaterialClass(className))
                    continue;

                if (isMesh)
                {
                    try
                    {
                        var (offset, count) = SkeletalMeshLayout.FindMaterials(package, export);
                        for (int slot = 0; slot < count; slot++)
                        {
                            int reference = package.ReadInt32(offset + slot * 4);
                            if (candidates.Contains(reference))
                                used.Add(reference);
                        }
                        continue;
                    }
                    catch (InvalidDataException)
                    {
                        // A mesh with an unexpected layout is searched like a material.
                    }
                }

                ReadOnlySpan<byte> data = package.ReadBytes(package.SerialOffset(export), package.SerialSize(export));
                foreach (int candidate in candidates)
                {
                    if (data.IndexOf(BitConverter.GetBytes(candidate)) >= 0)
                        used.Add(candidate);
                }
            }
            return used;
        }

        private static void CheckInstalledObjects(FaithFiles files)
        {
            IEnumerable<ObjectRef> required = ThirdPersonMesh.Slots.Select(slot => slot.Cinematic)
                .Concat(LowerBodyMesh.Slots.Select(slot => slot.Cinematic))
                .Concat(EmbeddedCinematicTextures.Select(name => new ObjectRef(CinematicPackage, name, TextureClass)));

            foreach (IGrouping<string, ObjectRef> group in required.GroupBy(reference => reference.Package, StringComparer.OrdinalIgnoreCase))
            {
                string path = files.PackageFile(group.Key);
                UePackageEditor package = files.OpenHeader(path);
                foreach (ObjectRef reference in group)
                {
                    if (package.FindExportByPath(reference.Path, reference.ClassName) <= 0)
                        throw new UserFacingException(MissingObjectProblem(path, reference.Name));
                }
            }
        }

        private static List<PackageOutput> BuildOutputs(FaithFiles files)
        {
            var outputs = new List<PackageOutput>();
            foreach (var (path, package) in files.Opened)
            {
                if (!package.IsModified)
                    continue;

                // Other packages read texture data from the character packages by file offset, so only TdGame.u's export data may move.
                byte[] content = IsTdGame(files, path) ? package.SaveGrowingHeader() : package.SaveTablesAtEnd();
                if (!content.AsSpan().SequenceEqual(package.OriginalData))
                    outputs.Add(new PackageOutput(path, package.OriginalData, content));
            }
            return outputs.OrderBy(output => IsTdGame(files, output.Path)).ToList();
        }

        // Reads the rewritten packages back before anything is written, so a mistake never reaches the game files.
        private static void Validate(FaithFiles before, List<PackageOutput> outputs, bool enabled, List<RemappedReference> remapped)
        {
            var after = new FaithFiles(before.GameDirectoryPath,
                outputs.ToDictionary(output => output.Path, output => output.Content, StringComparer.OrdinalIgnoreCase));

            foreach (PackageOutput output in outputs)
            {
                UePackageEditor original = before.Open(output.Path);
                UePackageEditor saved = after.Open(output.Path);
                if (!saved.SummaryGuid.AsSpan().SequenceEqual(original.SummaryGuid) || saved.ExportCount != original.ExportCount)
                    throw ValidationFailure(output.Path, "its summary or export table changed");

                if (IsTdGame(before, output.Path))
                    continue;
                for (int export = 1; export <= saved.ExportCount; export++)
                {
                    if (saved.SerialOffset(export) != original.SerialOffset(export) || saved.SerialSize(export) != original.SerialSize(export))
                        throw ValidationFailure(output.Path, "its export data moved");
                }
            }

            if (enabled)
            {
                ApplyPlan plan = PlanStates(after);
                if (plan.ThirdPersonState != Part.Cinematic || plan.LowerBodyState != Part.Cinematic
                    || plan.ArmbandState != Part.Cinematic || plan.GloveState != Part.Cinematic)
                    throw ValidationFailure(before.TdGamePath, "Faith's materials or armband did not change");

                UePackageEditor tdGame = after.TdGame;
                foreach (RemappedReference reference in remapped)
                {
                    int value = tdGame.ReadInt32(tdGame.SerialOffset(reference.Export) + reference.Offset);
                    if (value != reference.Value || value >= 0
                        || !tdGame.ClassName(value).Equals(TextureClass, StringComparison.OrdinalIgnoreCase)
                        || !tdGame.QualifiedPath(value).StartsWith(CinematicPackage + ".", StringComparison.OrdinalIgnoreCase))
                        throw ValidationFailure(before.TdGamePath, "a material does not point at the imported cinematic textures");
                }

                bool tdGameHoldsMaterials = plan.ThirdPerson.Package == tdGame || plan.LowerBody.Package == tdGame;
                if (tdGameHoldsMaterials && tdGame.IsCooked
                    && (tdGame.PackageFlags & UePackageEditor.PackageFlagRequireImportsAlreadyLoaded) != 0)
                    throw ValidationFailure(before.TdGamePath, "it still refuses to load imports");
            }
            else
            {
                bool slotsRemain = new[] { ThirdPersonMesh, LowerBodyMesh }
                    .Any(mesh => KnownCopies(after, mesh).Any(copy => SafeSlotState(copy, mesh) == Part.Cinematic));
                bool armbandRemains = KnownCopies(after, UpperBodyMesh).Any(copy => SafeArmbandState(copy) == Part.Cinematic);
                bool gloveRemains = after.TryOpen(after.PackageFile(FirstPersonPackage)) is { } firstPerson
                                    && SafeGloveState(firstPerson) == Part.Cinematic;
                bool copyRenamed = after.TryOpen(after.TdGamePath) is { } tdGame
                                   && tdGame.FindExport(RenamedCinematicCopy, 0, PackageClass) != 0;
                if (slotsRemain || armbandRemains || gloveRemains || copyRenamed)
                    throw ValidationFailure(before.TdGamePath, "part of the Cinematic Faith Model is still applied");
            }
        }

        private static void Write(List<PackageOutput> outputs)
        {
            using var backupOperation = PatchUtility.BeginBackupOperation();
            var written = new List<PackageOutput>();
            try
            {
                foreach (PackageOutput output in outputs)
                {
                    PatchUtility.WritePreservingAttributes(output.Path, output.Content);
                    written.Add(output);
                }
            }
            catch
            {
                // The packages refer to each other's materials, so the ones already written are put back.
                for (int i = written.Count - 1; i >= 0; i--)
                {
                    try { PatchUtility.WritePreservingAttributes(written[i].Path, written[i].Original); }
                    catch { }
                }
                throw;
            }
            backupOperation.Complete();
        }

        // Returns the default tag, whose Name is null, when there is no such property.
        private static PropertyTag FindTag(IEnumerable<PropertyTag> tags, string name, string type, int size = -1) =>
            tags.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                                     && t.Type.Equals(type, StringComparison.OrdinalIgnoreCase)
                                     && (size < 0 || t.Size == size));

        private static bool Matches(UePackageEditor package, int reference, ObjectRef? expected)
        {
            if (expected == null)
                return reference == 0;
            return reference != 0
                && package.ClassName(reference).Equals(expected.ClassName, StringComparison.OrdinalIgnoreCase)
                && package.QualifiedPath(reference).Equals(expected.Path, StringComparison.OrdinalIgnoreCase);
        }

        private static int EnsureObject(UePackageEditor package, ObjectRef reference)
        {
            int existing = package.FindObject(reference.Path, reference.ClassName);
            return existing != 0
                ? existing
                : package.EnsureImport("Engine", reference.ClassName, package.EnsurePackageImport(reference.Package), reference.Name);
        }

        private static int FindExisting(UePackageEditor package, ObjectRef reference, string description)
        {
            int existing = package.FindObject(reference.Path, reference.ClassName);
            if (existing == 0)
                throw new UserFacingException(ChangedProblem(description));
            return existing;
        }

        private static bool HasAddedTailImport(UePackageEditor package) =>
            package.ImportCount > 0 && IsAddedImport(package, -package.ImportCount);

        private static bool IsAddedImport(UePackageEditor package, int index) =>
            AddedImports.Contains(ImportKey(package.QualifiedPath(index), package.ClassName(index)));

        private static bool IsInside(UePackageEditor package, int export, int outer)
        {
            for (int current = package.OuterOf(export), depth = 0; current > 0 && depth < 64; current = package.OuterOf(current), depth++)
            {
                if (current == outer)
                    return true;
            }
            return false;
        }

        private static bool IsMaterialClass(string className) =>
            className.Equals(MaterialClass, StringComparison.OrdinalIgnoreCase)
            || className.Equals(MaterialInstanceClass, StringComparison.OrdinalIgnoreCase);

        private static bool IsTdGame(FaithFiles files, string path) =>
            path.Equals(files.TdGamePath, StringComparison.OrdinalIgnoreCase);

        private static string ImportKey(string path, string className) => path + "|" + className;

        private static HashSet<string> BuildAddedImports()
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IEnumerable<ObjectRef> references = ThirdPersonMesh.Slots.Select(slot => slot.Cinematic)
                .Concat(LowerBodyMesh.Slots.Select(slot => slot.Cinematic))
                .Concat(EmbeddedCinematicTextures.Select(name => new ObjectRef(CinematicPackage, name, TextureClass)));
            foreach (ObjectRef reference in references)
            {
                keys.Add(ImportKey(reference.Path, reference.ClassName));
                keys.Add(ImportKey(reference.Package, PackageClass));
            }
            return keys;
        }

        // Removal only takes these names off the end of a name table, where no stock package has them.
        private static HashSet<string> BuildAddedNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { RenamedCinematicCopy };
            foreach (SlotSwap swap in ThirdPersonMesh.Slots.Concat(LowerBodyMesh.Slots))
                names.Add(swap.Cinematic.Name);
            return names;
        }

        private static string ChangedProblem(string description) =>
            $"{description} has been changed by another mod, so the Cinematic Faith Model cannot be applied. Verify your game files to restore it.";

        private static string MissingObjectProblem(string path, string objectName) =>
            $"{Path.GetFileName(path)} does not contain {objectName}, which the Cinematic Faith Model needs. Verify your game files to restore it.";

        private static InvalidOperationException ValidationFailure(string path, string reason) =>
            new($"The rewritten {Path.GetFileName(path)} failed its check: {reason}.");

        // Opens each package once, so the changes to it build on each other.
        private sealed class FaithFiles
        {
            private readonly Dictionary<string, UePackageEditor> _packages = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, UePackageEditor> _headers = new(StringComparer.OrdinalIgnoreCase);
            private readonly IReadOnlyDictionary<string, byte[]>? _replacements;

            // replacements stands in for files on disk, so rewritten packages can be read back before they are written.
            public FaithFiles(string gameDirectoryPath, IReadOnlyDictionary<string, byte[]>? replacements = null)
            {
                GameDirectoryPath = gameDirectoryPath;
                CookedPc = Path.Combine(gameDirectoryPath, "TdGame", "CookedPC");
                TdGamePath = Path.Combine(CookedPc, "TdGame.u");
                _replacements = replacements;
            }

            public string GameDirectoryPath { get; }

            public string CookedPc { get; }

            public string TdGamePath { get; }

            public IEnumerable<KeyValuePair<string, UePackageEditor>> Opened => _packages;

            public UePackageEditor TdGame => Open(TdGamePath);

            // Faith's packages normally sit in the Characters folder, but the game also finds packages directly in CookedPC.
            public string PackageFile(string packageName)
            {
                string characters = Path.Combine(CookedPc, "Characters", packageName + ".upk");
                if (File.Exists(characters))
                    return characters;
                string cookedPc = Path.Combine(CookedPc, packageName + ".upk");
                return File.Exists(cookedPc) ? cookedPc : characters;
            }

            public UePackageEditor Open(string path)
            {
                if (_packages.TryGetValue(path, out UePackageEditor? package))
                    return package;

                if (_replacements != null && _replacements.TryGetValue(path, out byte[]? content))
                {
                    package = UePackageEditor.FromBytes(content, Path.GetFileNameWithoutExtension(path));
                }
                else
                {
                    RequireReadable(path);
                    package = UePackageEditor.Open(path);
                }
                _packages[path] = package;
                return package;
            }

            // Returns null for a package that is missing or cannot be read, which removal leaves alone.
            public UePackageEditor? TryOpen(string path)
            {
                try
                {
                    return Open(path);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UserFacingException)
                {
                    return null;
                }
            }

            // Reads only the tables, for packages that are checked but never changed.
            public UePackageEditor OpenHeader(string path)
            {
                if (_packages.TryGetValue(path, out UePackageEditor? package) || _headers.TryGetValue(path, out package))
                    return package;

                RequireReadable(path);
                package = UePackageEditor.OpenHeader(path);
                _headers[path] = package;
                return package;
            }

            // Tweaks decompresses TdGame.u when it loads the game directory, but never the character packages, which ship uncompressed.
            private void RequireReadable(string path)
            {
                string fileName = Path.GetFileName(path);
                if (!File.Exists(path))
                    throw new FileNotFoundException($"{fileName} was not found. Verify your game files to restore it.", path);
                if (!DecompressionService.IsCompressed(path))
                    return;

                throw new UserFacingException(path.Equals(TdGamePath, StringComparison.OrdinalIgnoreCase)
                    ? "TdGame.u is still compressed, so Mirror's Edge Tweaks cannot change it. " +
                      "Select your game directory again so that Tweaks can decompress it. If that does not help, verify your game files."
                    : $"{fileName} is compressed, so Mirror's Edge Tweaks cannot change it. Verify your game files to restore it.");
            }
        }
    }
}
