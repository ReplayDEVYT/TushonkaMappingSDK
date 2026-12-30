using System.Globalization;
using Mono.Cecil;

namespace MappingSDK.StubGenerator;

internal sealed class InteropCatalog : IDisposable
{
    private readonly DefaultAssemblyResolver _resolver = new();
    private readonly List<ModuleDefinition> _modules = [];
    private readonly Dictionary<string, List<TypeDefinition>> _types = new(StringComparer.Ordinal);

    public InteropCatalog(string directory)
    {
        _resolver.AddSearchDirectory(directory);
        _resolver.AddSearchDirectory(Path.Combine(directory, "..", "core"));
        _resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location)!);
        foreach (var path in Directory.EnumerateFiles(directory, "*.dll").Order(StringComparer.Ordinal))
        {
            var module = ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = _resolver });
            _modules.Add(module);
            foreach (var type in module.GetTypes())
            {
                var name = type.FullName.Replace('/', '.');
                if (!_types.TryGetValue(name, out var matches)) _types[name] = matches = [];
                matches.Add(type);
            }
        }
        if (!_modules.Any(m => m.Assembly.Name.Name == "Assembly-CSharp" &&
            m.AssemblyReferences.Any(r => r.Name == "Il2CppInterop.Runtime")))
            throw new InvalidDataException("Expected IL2CPP interop assemblies for Assembly-CSharp.");
    }

    public void Dispose()
    {
        foreach (var module in _modules) module.Dispose();
        _resolver.Dispose();
    }

    private static string Name(TypeReference type, string[]? args = null)
    {
        if (type is GenericParameter parameter && args != null && parameter.Position < args.Length)
            return args[parameter.Position];
        if (type is ArrayType array) return Name(array.ElementType, args) + "[]";
        if (type is GenericInstanceType generic)
        {
            var raw = generic.ElementType.FullName.Split('\u0060')[0];
            var arguments = generic.GenericArguments.Select(t => Name(t, args)).ToArray();
            if (raw is "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray"
                or "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray"
                or "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase")
                return arguments.Single() + "[]";
            return Normalize(raw) + "<" + string.Join(",", arguments) + ">";
        }
        return Normalize(type.FullName);
    }

    private static string Normalize(string fullName)
    {
        if (fullName == "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStringArray") return "System.String[]";
        // The MonoScript in globalgamemanagers.assets uses Systems.Effects. Only the
        // interop wrapper prefixes this particular game namespace with Il2Cpp.
        if (fullName == "Il2CppSystems.Effects.Effects") return "Systems.Effects.Effects";
        if (fullName.StartsWith("Il2CppSystem.", StringComparison.Ordinal)) fullName = fullName[6..];
        return fullName.Replace('/', '.');
    }

    private IEnumerable<(TypeDefinition Type, string[] Args)> Hierarchy(TypeDefinition type)
    {
        var seen = new HashSet<string>();
        string[] context = [];
        while (seen.Add(type.FullName))
        {
            yield return (type, context);
            var parent = type.BaseType;
            if (parent == null) yield break;
            var raw = parent.GetElementType().FullName.Replace('/', '.');
            if (!_types.TryGetValue(raw, out var defs)) yield break;
            var assembly = parent.Scope is AssemblyNameReference ext ? ext.Name : type.Module.Assembly.Name.Name;
            var def = defs.FirstOrDefault(d => d.Module.Assembly.Name.Name == assembly);
            if (def == null) yield break;
            context = parent is GenericInstanceType generic
                ? generic.GenericArguments.Select(t => Name(t, context)).ToArray() : [];
            type = def;
        }
    }

    public readonly List<string> Issues = [];
    public int NativeFields, Proxies, Inherited, EnumEntries;

    public void Check(AuthoringSchema.Contract contract)
    {
        var key = contract.Name;
        var metadataKey = key == "Systems.Effects.Effects" ? "Il2CppSystems.Effects.Effects" : key;
        if (!_types.TryGetValue(metadataKey, out var options))
        {
            Issues.Add($"type-missing\t{key}\t{contract.Assembly}\t-");
            foreach (var member in contract.Fields.Concat(contract.Constants))
                Issues.Add($"no-owner\t{key}.{member.Name}\t{member.Type}\t-");
            return;
        }
        var def = options.FirstOrDefault(x => x.Module.Assembly.Name.Name == contract.Assembly);
        if (def == null)
        {
            Issues.Add($"assembly\t{key}\t{contract.Assembly}\t{string.Join(",", options.Select(x => x.Module.Assembly.Name.Name))}");
            if (options.Count != 1) return;
            def = options[0];
        }
        var kind = def.IsEnum ? "enum" : def.IsValueType || def.BaseType?.FullName == "Il2CppSystem.ValueType"
            ? "struct" : def.IsInterface ? "interface" : "class";
        if (kind != contract.Kind)
            Issues.Add($"kind\t{key}\t{contract.Kind}\t{kind}");

        if (contract.Kind == "enum")
        {
            var underlying = def.Fields.FirstOrDefault(f => f.Name == "value__")?.FieldType.FullName;
            if (underlying != (contract.Base ?? "System.Int32"))
                Issues.Add($"enum-storage\t{key}\t{contract.Base ?? "System.Int32"}\t{underlying ?? "-"}");
            foreach (var constant in contract.Constants)
            {
                var current = def.Fields.FirstOrDefault(f => f.Name == constant.Name && f.IsLiteral);
                var value = current == null ? "-" : Convert.ToString(current.Constant, CultureInfo.InvariantCulture);
                if (value != constant.Type)
                    Issues.Add($"enum-value\t{key}.{constant.Name}\t{constant.Type}\t{value}");
                else EnumEntries++;
            }
            return;
        }

        var bases = Hierarchy(def).ToArray();
        if (contract.Base != null && !bases.Skip(1).Any(x => Name(x.Type) == contract.Base))
            Issues.Add($"base\t{key}\t{contract.Base}\t{def.BaseType?.FullName ?? "-"}");
        foreach (var member in contract.Fields)
        {
            var expected = member.Backing ? $"_{member.Name}_k__BackingField" : member.Name;
            var native = member.Backing ? $"<{member.Name}>k__BackingField" : member.Name;
            var fieldKey = $"{key}.{member.Name}";
            string? found = null;
            bool proxyOnly = false;
            foreach (var (type, context) in bases)
            {
                var field = type.Fields.FirstOrDefault(f => !f.IsStatic && f.Name == native);
                var property = type.Properties.FirstOrDefault(p => p.Name == expected && p.GetMethod?.IsStatic == false);
                if (field == null && property == null) continue;
                if (field != null)
                {
                    found = Name(field.FieldType, context);
                    NativeFields++;
                }
                else
                {
                    found = Name(property!.PropertyType, context);
                    proxyOnly = !type.Fields.Any(f => f.Name == "NativeFieldInfoPtr_" + expected);
                    if (!proxyOnly) Proxies++;
                }
                if (def != type) Inherited++;
                break;
            }
            if (found != member.Type || proxyOnly)
            {
                var issue = found == null ? "missing" : found != member.Type ? "type" : "property-only";
                Issues.Add($"{issue}\t{fieldKey}\t{member.Type}\t{found ?? "-"}");
            }
        }
    }
}
