using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

// Inspect only PE metadata and IL; never load the inspected assemblies.
internal static class AutoPlayProbe
{
    private const int F8 = 289; // UnityEngine.KeyCode.F8; candidate, not proof of binding.
    private const int MaxBodies = 250;
    private const int MaxInstructions = 240;
    private static readonly Regex Relevant = new(@"auto[ _-]?(play|cut)|bot[ _-]?play|auto[ _-]?saber|score[ _-]?submission|submit[ _-]?score|disable[ _-]?submission|submission[ _-]?disabled|no[ _-]?score|score[ _-]?disabled", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Dictionary<ushort, OpCode> Opcodes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!)
        .GroupBy(o => unchecked((ushort)o.Value)).ToDictionary(g => g.Key, g => g.First());

    private sealed record Instruction(int Offset, string Op, string Operand, int? Integer, bool RelevantText);

    public static int Run(string gameDir, string output)
    {
        try
        {
            string root = Path.GetFullPath(gameDir);
            string managed = Path.Combine(root, "Beat Saber_Data", "Managed");
            string plugins = Path.Combine(root, "Plugins");
            if (!Directory.Exists(managed) || !File.Exists(Path.Combine(root, "Beat Saber.exe")))
                throw new DirectoryNotFoundException("Beat Saber installation not found.");
            using var w = new StreamWriter(new FileStream(Path.GetFullPath(output), FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false));
            w.WriteLine("BSTestRunner ApiProbe AutoPlay candidates v1 (offline; no assembly execution)");
            w.WriteLine("UTC: " + DateTime.UtcNow.ToString("O"));
            int images = 0, methods = 0, candidates = 0, bodies = 0, errors = 0, skipped = 0;
            foreach (string file in Directory.EnumerateFiles(managed, "*.dll").OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Concat(Directory.Exists(plugins) ? Directory.EnumerateFiles(plugins, "*.dll").OrderBy(x => x, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<string>()))
            {
                try
                {
                    using var fs = File.OpenRead(file);
                    using var pe = new PEReader(fs);
                    if (!pe.HasMetadata) { skipped++; continue; }
                    var r = pe.GetMetadataReader();
                    if (!r.IsAssembly) { skipped++; continue; }
                    images++;
                    var names = new SignatureNames();
                    string label = (Path.GetDirectoryName(file) == managed ? "Managed/" : "Plugins/") + Path.GetFileName(file);
                    foreach (var th in r.TypeDefinitions)
                    {
                        var t = r.GetTypeDefinition(th);
                        string owner = names.Definition(r, th);
                        bool typeHit = Relevant.IsMatch(owner);
                        foreach (var fh in t.GetFields())
                        {
                            var f = r.GetFieldDefinition(fh);
                            string name = r.GetString(f.Name);
                            if (Relevant.IsMatch(name) || typeHit)
                                w.WriteLine($"FIELD {label} {owner}::{name} {f.DecodeSignature(names, null)} [{f.Attributes}]");
                        }
                        foreach (var mh in t.GetMethods())
                        {
                            var m = r.GetMethodDefinition(mh);
                            string name = r.GetString(m.Name);
                            bool nameHit = typeHit || Relevant.IsMatch(name);
                            List<Instruction> il = new();
                            if (m.RelativeVirtualAddress != 0)
                            {
                                methods++;
                                try { il = ReadIL(r, names, pe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes() ?? Array.Empty<byte>()); }
                                catch (Exception ex) { errors++; w.WriteLine($"IL ERROR {label} {owner}::{name}: {ex.GetType().Name}: {ex.Message}"); continue; }
                            }
                            bool f8 = il.Any(x => x.Integer == F8) && il.Any(x => x.Operand.Contains("GetKey", StringComparison.OrdinalIgnoreCase) || x.Operand.Contains("Keyboard", StringComparison.OrdinalIgnoreCase));
                            bool textHit = il.Any(x => x.RelevantText);
                            if (!nameHit && !f8 && !textHit) continue;
                            candidates++;
                            var sig = m.DecodeSignature(names, null);
                            w.WriteLine($"\nCANDIDATE {label} MVID={r.GetGuid(r.GetModuleDefinition().Mvid)} {owner}::{name} [{m.Attributes}] token=0x{MetadataTokens.GetToken(mh):X8}");
                            w.WriteLine($"  SIGNATURE {sig.ReturnType} ({string.Join(", ", sig.ParameterTypes)}) name={nameHit}; F8+input={f8}; text={textHit}");
                            if (il.Count == 0) continue;
                            if (bodies >= MaxBodies) { w.WriteLine("  IL OMITTED: global body limit"); continue; }
                            bodies++;
                            // Prefer windows around F8 and matching strings when the body is large.
                            var chosen = new SortedSet<int>();
                            if (il.Count <= MaxInstructions) for (int i = 0; i < il.Count; i++) chosen.Add(i);
                            else
                            {
                                for (int i = 0; i < il.Count && chosen.Count < MaxInstructions; i++)
                                    if (il[i].Integer == F8 || il[i].RelevantText)
                                        for (int j = Math.Max(0, i - 24); j < Math.Min(il.Count, i + 49) && chosen.Count < MaxInstructions; j++) chosen.Add(j);
                                for (int i = 0; i < il.Count && chosen.Count < MaxInstructions; i++) chosen.Add(i);
                                w.WriteLine($"  IL PARTIAL: {chosen.Count}/{il.Count} instructions");
                            }
                            foreach (int i in chosen)
                            {
                                var x = il[i]; w.WriteLine($"  IL_{x.Offset:X4}: {x.Op} {x.Operand}");
                            }
                        }
                    }
                }
                catch (BadImageFormatException) { skipped++; }
                catch (Exception ex) { errors++; w.WriteLine($"IMAGE ERROR {Path.GetFileName(file)}: {ex.GetType().Name}: {ex.Message}"); }
            }
            w.WriteLine($"SUMMARY images={images}; methods={methods}; candidates={candidates}; bodies={bodies}; errors={errors}; skipped={skipped}");
            Console.WriteLine($"Report: {Path.GetFullPath(output)}; candidates: {candidates}; errors: {errors}");
            return images == 0 || errors != 0 ? 1 : 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message); return 2; }
    }

    private static List<Instruction> ReadIL(MetadataReader r, SignatureNames names, byte[] bytes)
    {
        var result = new List<Instruction>();
        int p = 0;
        int I4() { int n = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(p, 4)); p += 4; return n; }
        while (p < bytes.Length)
        {
            int offset = p;
            ushort code = bytes[p++];
            if (code == 0xfe) code = (ushort)(0xfe00 | bytes[p++]);
            if (!Opcodes.TryGetValue(code, out var op)) throw new BadImageFormatException("Unknown IL opcode");
            string operand = "";
            int? integer = null;
            bool hit = false;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineI: integer = unchecked((sbyte)bytes[p++]); operand = integer.ToString()!; break;
                case OperandType.InlineI: integer = I4(); operand = integer.ToString()!; break;
                case OperandType.ShortInlineVar: operand = bytes[p++].ToString(); break;
                case OperandType.InlineVar: operand = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(p, 2)).ToString(); p += 2; break;
                case OperandType.InlineI8: operand = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(p, 8)).ToString(); p += 8; break;
                case OperandType.ShortInlineR: operand = BitConverter.Int32BitsToSingle(I4()).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                case OperandType.InlineR: operand = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(p, 8))).ToString(System.Globalization.CultureInfo.InvariantCulture); p += 8; break;
                case OperandType.ShortInlineBrTarget: int s = unchecked((sbyte)bytes[p++]); operand = $"IL_{p+s:X4}"; break;
                case OperandType.InlineBrTarget: int d = I4(); operand = $"IL_{p+d:X4}"; break;
                case OperandType.InlineSwitch:
                    int count = I4();
                    if (count < 0 || count > (bytes.Length - p) / 4) throw new BadImageFormatException("Invalid switch");
                    int end = p + count * 4;
                    var targets = new List<string>();
                    for (int j = 0; j < count; j++) { int delta = I4(); if (j < 64) targets.Add($"IL_{end+delta:X4}"); }
                    operand = string.Join(",", targets) + (count > 64 ? ",..." : ""); break;
                case OperandType.InlineString:
                    int token = I4();
                    string value = r.GetUserString(MetadataTokens.UserStringHandle(token & 0x00ffffff));
                    hit = Relevant.IsMatch(value) || value.Equals("F8", StringComparison.OrdinalIgnoreCase);
                    operand = hit ? System.Text.Json.JsonSerializer.Serialize(value.Length > 256 ? value[..256] : value) : "[other string]"; break;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineSig:
                    int tok = I4(); operand = EntityName(r, names, MetadataTokens.EntityHandle(tok)); break;
                default: throw new BadImageFormatException("Unsupported operand " + op.OperandType);
            }
            result.Add(new Instruction(offset, op.Name ?? "?", operand, integer, hit));
        }
        return result;
    }

    private static string EntityName(MetadataReader r, SignatureNames names, EntityHandle h)
    {
        switch (h.Kind)
        {
            case HandleKind.MethodDefinition:
                var m = r.GetMethodDefinition((MethodDefinitionHandle)h);
                return names.Definition(r, m.GetDeclaringType()) + "::" + r.GetString(m.Name);
            case HandleKind.FieldDefinition:
                var f = r.GetFieldDefinition((FieldDefinitionHandle)h);
                return names.Definition(r, f.GetDeclaringType()) + "::" + r.GetString(f.Name);
            case HandleKind.MemberReference:
                var mr = r.GetMemberReference((MemberReferenceHandle)h);
                return names.Entity(r, mr.Parent) + "::" + r.GetString(mr.Name);
            case HandleKind.MethodSpecification:
                return EntityName(r, names, r.GetMethodSpecification((MethodSpecificationHandle)h).Method);
            default: return names.Entity(r, h);
        }
    }
}
