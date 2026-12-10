using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

// Offline metadata reader. Never load or execute a game assembly.
internal static class Program
{
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "MainFlowCoordinator", "MainMenuViewController", "SoloFreePlayFlowCoordinator",
        "FlowCoordinator", "ViewController", "LevelSelectionNavigationController",
        "LevelFilteringNavigationController", "LevelCollectionNavigationController",
        "LevelCollectionViewController", "LevelCollectionTableView", "SelectLevelCategoryViewController",
        "LevelSearchViewController", "LevelDetailViewController", "StandardLevelDetailViewController",
        "StandardLevelDetailView", "LevelDetailView", "BeatmapCharacteristicSegmentedControlController",
        "BeatmapDifficultySegmentedControlController", "BeatmapCharacteristicSO", "BeatmapCharacteristicCollectionSO",
        "BeatmapDifficulty", "BeatmapKey", "BeatmapLevel", "BeatmapLevelData", "BeatmapLevelsModel",
        "BeatmapLevelPack", "BeatmapLevelsRepository", "GameplaySetupViewController", "GameplayModifiers",
        "PlayerDataModel", "PlayerData", "PlayerSpecificSettings", "MainSettingsModelSO", "PracticeSettings",
        "StandardLevelScenesTransitionSetupDataSO", "MenuTransitionsHelper", "GameScenesManager",
        "ResultsViewController", "LevelCompletionResults", "StandardLevelGameplayManager", "GameplayCoreSceneSetupData",
        "GameplayCoreInstaller", "AudioTimeSyncController", "ScoreController", "GameEnergyCounter", "GameOptions",
        "CommandLineArgs", "CommandLineArguments", "GameStartup", "Button", "ButtonBinder"
    };

    private static bool Matches(MetadataReader r, TypeDefinitionHandle h)
    {
        var t = r.GetTypeDefinition(h);
        string name = r.GetString(t.Name), ns = r.GetString(t.Namespace);
        if (Names.Contains(name) || name.Contains("AutoPlay", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("SoloFreePlay", StringComparison.Ordinal) || name.Contains("LevelSelection", StringComparison.Ordinal) ||
            (ns.StartsWith("SongCore", StringComparison.Ordinal) && (name == "Loader" || name == "Collections"))) return true;
        var parent = t.GetDeclaringType();
        return !parent.IsNil && Matches(r, parent);
    }

    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--autoplay")
            return AutoPlayProbe.Run(args[1], args[2]);
        if (args.Length != 2)
        {
            Console.Error.WriteLine("Usage: ApiProbe [--autoplay] <BeatSaberDir> <report.txt>");
            return 2;
        }
        try
        {
            string root = Path.GetFullPath(args[0]);
            string managed = Path.Combine(root, "Beat Saber_Data", "Managed");
            string songCore = Path.Combine(root, "Plugins", "SongCore.dll");
            if (!Directory.Exists(managed) || !File.Exists(Path.Combine(root, "Beat Saber.exe")))
                throw new DirectoryNotFoundException("Beat Saber installation not found.");
            string output = Path.GetFullPath(args[1]);
            var inputs = Directory.EnumerateFiles(managed, "*.dll", SearchOption.TopDirectoryOnly)
                .Concat(File.Exists(songCore) ? new[] { songCore } : Array.Empty<string>())
                .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).ToArray();
            int matched = 0, errors = 0;
            var found = new HashSet<string>(StringComparer.Ordinal);
            // Never overwrite an existing file (including a game DLL).
            using var report = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false));
            report.WriteLine("BSTestRunner ApiProbe v1: selected metadata signatures only");
            report.WriteLine("UTC: " + DateTime.UtcNow.ToString("O"));
            report.WriteLine("SongCore.dll present: " + File.Exists(songCore));
            foreach (string input in inputs)
            {
                try
                {
                    using var stream = File.OpenRead(input);
                    using var pe = new PEReader(stream, PEStreamOptions.PrefetchMetadata);
                    if (!pe.HasMetadata) continue;
                    var r = pe.GetMetadataReader();
                    if (!r.IsAssembly) continue;
                    var types = r.TypeDefinitions.Where(h => Matches(r, h)).ToArray();
                    if (types.Length == 0) continue;
                    using var hashStream = File.OpenRead(input);
                    report.WriteLine();
                    report.WriteLine($"ASSEMBLY {Path.GetFileName(input)} version={r.GetAssemblyDefinition().Version} " +
                        $"MVID={r.GetGuid(r.GetModuleDefinition().Mvid)} SHA256={Convert.ToHexString(SHA256.HashData(hashStream))}");
                    foreach (var h in types)
                    {
                        string name = r.GetString(r.GetTypeDefinition(h).Name);
                        matched++;
                        found.Add(name);
                        try { DumpType(report, r, h); }
                        catch (Exception ex) { errors++; report.WriteLine($"  TYPE ERROR {name}: {ex.GetType().Name}: {ex.Message}"); }
                    }
                }
                catch (BadImageFormatException ex)
                {
                    // Preserve evidence of unreadable/non-managed inputs rather than assuming success.
                    report.WriteLine($"SKIPPED IMAGE {Path.GetFileName(input)}: {ex.GetType().Name}");
                }
                catch (Exception ex) { errors++; report.WriteLine($"ASSEMBLY ERROR {Path.GetFileName(input)}: {ex.GetType().Name}: {ex.Message}"); }
            }
            report.WriteLine("UNMATCHED EXACT NAMES (optional/version-dependent): " + string.Join(", ", Names.Except(found).OrderBy(n => n, StringComparer.Ordinal)));
            report.WriteLine($"SUMMARY matched_types={matched}; errors={errors}");
            Console.WriteLine($"Report: {output}; matched types: {matched}; errors: {errors}");
            return matched == 0 || errors != 0 ? 1 : 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message); return 2; }
    }

    private static void DumpType(TextWriter w, MetadataReader r, TypeDefinitionHandle h)
    {
        var p = new SignatureNames();
        var t = r.GetTypeDefinition(h);
        w.WriteLine($"TYPE {p.Definition(r, h)} [{t.Attributes}] : {p.Entity(r, t.BaseType)}");
        foreach (var f in t.GetFields())
        {
            var field = r.GetFieldDefinition(f);
            string literal = "";
            var c = field.GetDefaultValue();
            if (!c.IsNil)
            {
                var value = r.GetConstant(c);
                literal = $" constant={value.TypeCode}:{Convert.ToHexString(r.GetBlobBytes(value.Value))}";
            }
            w.WriteLine($"  FIELD [{field.Attributes}] {field.DecodeSignature(p, null)} {r.GetString(field.Name)}{literal}");
        }
        foreach (var m in t.GetMethods())
        {
            var method = r.GetMethodDefinition(m);
            var sig = method.DecodeSignature(p, null);
            var parameters = method.GetParameters().Select(r.GetParameter).Where(x => x.SequenceNumber != 0).ToDictionary(x => (int)x.SequenceNumber);
            var args = sig.ParameterTypes.Select((name, i) => parameters.TryGetValue(i + 1, out var x)
                ? name + " " + r.GetString(x.Name) + " [" + x.Attributes + "]" : name);
            w.WriteLine($"  METHOD [{method.Attributes}] {sig.ReturnType} {r.GetString(method.Name)}`{sig.GenericParameterCount}({string.Join(", ", args)})");
        }
        foreach (var h2 in t.GetProperties())
        {
            var prop = r.GetPropertyDefinition(h2);
            var sig = prop.DecodeSignature(p, null);
            w.WriteLine($"  PROPERTY {sig.ReturnType} {r.GetString(prop.Name)}({string.Join(", ", sig.ParameterTypes)})");
        }
        foreach (var h2 in t.GetEvents())
        {
            var evt = r.GetEventDefinition(h2);
            w.WriteLine($"  EVENT {p.Entity(r, evt.Type)} {r.GetString(evt.Name)}");
        }
    }
}

internal sealed class SignatureNames : ISignatureTypeProvider<string, object?>
{
    private static string Join(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;
    public string Definition(MetadataReader r, TypeDefinitionHandle h)
    {
        var t = r.GetTypeDefinition(h);
        var parent = t.GetDeclaringType();
        string name = r.GetString(t.Name);
        return parent.IsNil ? Join(r.GetString(t.Namespace), name) : Definition(r, parent) + "+" + name;
    }
    private string Reference(MetadataReader r, TypeReferenceHandle h)
    {
        var t = r.GetTypeReference(h);
        string name = r.GetString(t.Name);
        return t.ResolutionScope.Kind == HandleKind.TypeReference
            ? Reference(r, (TypeReferenceHandle)t.ResolutionScope) + "+" + name : Join(r.GetString(t.Namespace), name);
    }
    public string Entity(MetadataReader r, EntityHandle h) => h.IsNil ? "-" : h.Kind switch
    {
        HandleKind.TypeDefinition => Definition(r, (TypeDefinitionHandle)h),
        HandleKind.TypeReference => Reference(r, (TypeReferenceHandle)h),
        HandleKind.TypeSpecification => r.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(this, null),
        _ => h.Kind.ToString()
    };
    public string GetArrayType(string e, ArrayShape s) => e + "[" + new string(',', Math.Max(0, s.Rank - 1)) + "]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr(" + string.Join(",", s.ParameterTypes) + ")->" + s.ReturnType;
    public string GetGenericInstantiation(string t, ImmutableArray<string> args) => t + "<" + string.Join(",", args) + ">";
    public string GetGenericMethodParameter(object? c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object? c, int i) => "!" + i;
    public string GetModifiedType(string m, string t, bool required) => t + (required ? " modreq(" : " modopt(") + m + ")";
    public string GetPinnedType(string e) => e + " pinned";
    public string GetPointerType(string e) => e + "*";
    public string GetPrimitiveType(PrimitiveTypeCode code) => code.ToString();
    public string GetSZArrayType(string e) => e + "[]";
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => Definition(r, h);
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => Reference(r, h);
    public string GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
}
