using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MappingSDK.StubGenerator;

// Interop projects native fields as managed properties and generally removes
// Unity's serialization attributes. The authoring source owns the layout,
// defaults and attributes. An arbitrary get/set property is not evidence that
// the game ever stored it in a scene.
internal sealed class AuthoringSchema
{
    internal sealed record Member(string Name, string Type, bool Backing = false);
    internal sealed record Contract(string Name, string Assembly, string Kind,
        string? Base, List<Member> Fields, List<Member> Constants);

    public readonly Dictionary<string, Contract> Contracts = new(StringComparer.Ordinal);
    public readonly List<string> Files = [];
    public readonly Dictionary<string, string> UpdatedSources = new(StringComparer.Ordinal);
    public readonly List<string> Migrations = [];
    public int Scripts { get; private set; }

    // Explicit, type-preserving renames only. Their destinations must also
    // pass the native field check before any output scripts can be written.
    private static readonly Dictionary<(string Owner, string Old), string> Aliases = new()
    {
        [("BotZone", "DistanceCoef")] = "_distanceCoef",
        [("BotZone", "PatrolWays")] = "_patrolWays",
        [("BotZone", "SpawnPointMarkers")] = "_spawnPointMarkers",
        [("BotZone", "UnSpawnPoints")] = "_unSpawnPoints",
        [("TOD_CycleParameters", "Hour")] = "_hour",
        [("TOD_Time", "LockCurrentTime")] = "_lockCurrentTime",
        [("RenderStackStructure.Features.CustomLights.BaseLight", "m_Intensity")] = "_intensity",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "SampleCount")] = "_sampleCount",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "ScatteringCoef")] = "_scatteringCoef",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "ExtinctionCoef")] = "_extinctionCoef",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "SkyboxExtinctionCoef")] = "_skyboxExtinctionCoef",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "MieG")] = "_mieG",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "HeightFog")] = "_heightFog",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "HeightScale")] = "_heightScale",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "GroundLevel")] = "_groundLevel",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "Noise")] = "_noise",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "NoiseScale")] = "_noiseScale",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "NoiseIntensity")] = "_noiseIntensity",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "NoiseIntensityOffset")] = "_noiseIntensityOffset",
        [("RenderStackStructure.VolumetricsStructure.VolumetricLight", "NoiseVelocity")] = "_noiseVelocity",
        [("EFT.Weather.WeatherControllerMono", "WindController")] = "_windController",
        [("EFT.Weather.WeatherControllerMono", "RainController")] = "_rainController",
        [("EFT.Weather.WeatherControllerMono", "PlayerCamera")] = "_playerCamera",
        [("EFT.Weather.WeatherControllerMono", "CloudController")] = "_cloudController",
        [("EFT.Weather.WeatherControllerMono", "TimeOfDayController")] = "_timeOfDayController",
        [("EFT.Weather.WeatherControllerMono", "WeatherDebug")] = "_weatherDebug",
        [("EFT.Weather.WeatherDebug", "Fog")] = "_fog",
        [("EFT.Weather.WeatherDebug", "CloudDensity")] = "_cloudDensity",
        [("EFT.Weather.WeatherDebug", "Rain")] = "_rain",
        [("EFT.Weather.WeatherDebug", "LightningThunderProbability")] = "_lightningThunderProbability",
        [("EFT.Weather.WeatherDebug", "WindMagnitude")] = "_windMagnitude",
        [("EFT.Weather.WeatherDebug", "WindDirection")] = "_windDirection",
        [("EFT.Weather.WeatherDebug", "Date")] = "_date",
        [("Audio.AmbientSubsystem.RoomAmbientData", "OutdoorAmbientHighCutFreq")] = "OutdoorAmbientLowpassFreq"
    };

    public AuthoringSchema(string directory)
    {
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        var assemblies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                     .Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(directory, path);
            if (path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase))
            {
                using var asm = JsonDocument.Parse(File.ReadAllText(path));
                var name = asm.RootElement.GetProperty("name").GetString();
                if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException($"Empty assembly name: {relative}");
                assemblies.Add(Path.GetDirectoryName(path)!, name);
            }
            else if (path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
            {
                var guid = File.ReadLines(path).FirstOrDefault(l => l.StartsWith("guid:", StringComparison.Ordinal))?[5..].Trim();
                if (guid == null || !Guid.TryParseExact(guid, "N", out _) || !guids.Add(guid))
                    throw new InvalidDataException($"Missing or duplicate GUID: {relative}");
            }
            else if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
            Files.Add(relative);
        }

        foreach (var relative in Files.Where(p => p.EndsWith(".cs") || p.EndsWith(".asmdef")))
        {
            var path = Path.Combine(directory, relative);
            if (!File.Exists(path + ".meta"))
                throw new InvalidDataException($"Missing Unity metadata: {relative}.meta");
            if (!path.EndsWith(".cs")) continue;
            var assembly = "Assembly-CSharp";
            for (var folder = Path.GetDirectoryName(path); folder != null; folder = Path.GetDirectoryName(folder))
            {
                if (assemblies.TryGetValue(folder, out var owner)) { assembly = owner; break; }
                if (folder == directory) break;
            }
            ReadSource(path, relative, assembly);
            Scripts++;
        }
        if (Scripts == 0 || Contracts.Count == 0)
            throw new InvalidDataException("No C# authoring types in the schema directory.");
    }

    private void ReadSource(string path, string relative, string assembly)
    {
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), path: path);
        var source = tree.GetText();
        var edits = new List<TextChange>();
        var error = tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
        if (error != null) throw new InvalidDataException(error.ToString());
        var declarations = tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>();
        foreach (var declaration in declarations)
        {
            var parents = declaration.Ancestors().Reverse().Select(a => a switch
            {
                BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
                BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
                _ => null
            }).Where(n => n != null);
            var name = string.Join(".", parents.Append(declaration.Identifier.ValueText));
            string? parent = declaration.BaseList is { } list ? TypeName(list.Types[0].Type) : null;
            var kind = declaration is TypeDeclarationSyntax declaredType ? declaredType.Keyword.ValueText : "enum";
            var contract = new Contract(name, assembly, kind, parent, [], []);
            Contracts.Add(name, contract);
            if (declaration is EnumDeclarationSyntax enumeration)
            {
                foreach (var symbol in enumeration.Members)
                {
                    if (symbol.EqualsValue == null) throw new InvalidDataException($"Expected explicit enum value in {name}.");
                    contract.Constants.Add(new Member(symbol.Identifier.ValueText,
                        symbol.EqualsValue.Value.ToString().TrimEnd('U', 'u', 'L', 'l')));
                }
                continue;
            }

            var migrated = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in ((TypeDeclarationSyntax)declaration).Members)
            {
                switch (member)
                {
                    case FieldDeclarationSyntax field:
                        foreach (var variable in field.Declaration.Variables)
                        {
                            string id = variable.Identifier.ValueText;
                            if (Aliases.TryGetValue((name, id), out var destination))
                            {
                                if (field.Declaration.Variables.Count != 1 || !field.Modifiers.Any(SyntaxKind.PublicKeyword))
                                    throw new InvalidDataException($"Ambiguous field migration for {name}.{id}");
                                var line = source.Lines.GetLineFromPosition(field.Span.Start);
                                string indent = source.ToString(TextSpan.FromBounds(line.Start, field.Span.Start));
                                string newline = source.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak));
                                if (indent.Trim().Length != 0 || newline.Length == 0) throw new InvalidDataException($"Unexpected layout at {name}.{id}");
                                edits.Add(new(new TextSpan(field.Span.Start, 0),
                                    $"[global::UnityEngine.Serialization.FormerlySerializedAs(\"{id}\")]" + newline + indent));
                                edits.Add(new(variable.Identifier.Span, destination));
                                edits.Add(new(new TextSpan(field.Span.End, 0), newline + indent +
                                    $"public {field.Declaration.Type} {id} {{ get => {destination}; set => {destination} = value; }}"));
                                Migrations.Add($"{name}.{id} -> {destination}");
                                migrated.Add(destination);
                                id = destination;
                            }
                            contract.Fields.Add(new Member(id, TypeName(field.Declaration.Type)));
                        }
                        break;
                    case PropertyDeclarationSyntax property when property.AttributeLists.Any(a =>
                        a.Target?.Identifier.ValueText == "field" &&
                        a.Attributes.Any(x => x.Name.ToString().EndsWith("SerializeField", StringComparison.Ordinal))):
                        contract.Fields.Add(new Member(property.Identifier.ValueText, TypeName(property.Type), true));
                        break;
                    case PropertyDeclarationSyntax alias when Aliases.TryGetValue((name, alias.Identifier.ValueText), out var fieldName):
                        var expected = SyntaxFactory.ParseMemberDeclaration(
                            $"public {alias.Type} {alias.Identifier} {{ get => {fieldName}; set => {fieldName} = value; }}");
                        var destinationField = ((TypeDeclarationSyntax)declaration).Members.OfType<FieldDeclarationSyntax>()
                            .SingleOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
                        if (!SyntaxFactory.AreEquivalent(alias, expected) ||
                            !contract.Fields.Contains(new Member(fieldName, TypeName(alias.Type))) ||
                            destinationField == null || !destinationField.Modifiers.Any(SyntaxKind.PublicKeyword) ||
                            !destinationField.AttributeLists.SelectMany(l => l.Attributes).Any(a =>
                                a.Name.ToString() == "global::UnityEngine.Serialization.FormerlySerializedAs" &&
                                a.ArgumentList?.Arguments.SingleOrDefault()?.Expression is LiteralExpressionSyntax oldName &&
                                oldName.Token.ValueText == alias.Identifier.ValueText) ||
                            !migrated.Add(fieldName))
                            throw new InvalidDataException($"Invalid compatibility property {name}.{alias.Identifier}");
                        break;
                    case BaseTypeDeclarationSyntax:
                        break;
                    default:
                        throw new InvalidDataException($"Unexpected member {member.Kind()} in schema {name}.");
                }
            }
            if (contract.Fields.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != contract.Fields.Count)
                throw new InvalidDataException($"Duplicate field after migration in {name}.");
            foreach (var ((owner, old), current) in Aliases)
                if (owner == name && !migrated.Contains(current))
                    throw new InvalidDataException($"Missing migration {name}.{old} -> {current}.");
        }
        if (edits.Count != 0) UpdatedSources.Add(relative, source.WithChanges(edits).ToString());
    }

    private static string TypeName(TypeSyntax syntax) => syntax switch
    {
        ArrayTypeSyntax array when array.RankSpecifiers.All(x => x.Rank == 1) =>
            TypeName(array.ElementType) + string.Concat(Enumerable.Repeat("[]", array.RankSpecifiers.Count)),
        QualifiedNameSyntax qualified => TypeName(qualified.Left) + "." + TypeName(qualified.Right),
        AliasQualifiedNameSyntax alias when alias.Alias.Identifier.ValueText == "global" => TypeName(alias.Name),
        IdentifierNameSyntax id => id.Identifier.ValueText,
        GenericNameSyntax generic => generic.Identifier.ValueText + "<" +
            string.Join(",", generic.TypeArgumentList.Arguments.Select(TypeName)) + ">",
        PredefinedTypeSyntax builtin => builtin.Keyword.ValueText switch
        {
            "bool" => "System.Boolean", "byte" => "System.Byte", "sbyte" => "System.SByte",
            "short" => "System.Int16", "ushort" => "System.UInt16", "char" => "System.Char",
            "int" => "System.Int32", "uint" => "System.UInt32", "long" => "System.Int64",
            "ulong" => "System.UInt64", "float" => "System.Single", "double" => "System.Double",
            "string" => "System.String", "object" => "System.Object",
            _ => throw new InvalidDataException($"Unsupported type: {syntax}")
        },
        _ => throw new InvalidDataException($"Unsupported type: {syntax}")
    };
}
