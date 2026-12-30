# StubGenerator for SPT 5.0.1

Generate Unity authoring scripts from the SDK's reviewed GameStubs schema and check them against the local IL2CPP interop assemblies. The verification target is EFT build 48982 with Unity 6000.5.7f1. Newer builds need their own checks.

IL2CPP exposes many native fields as managed properties. The game also has computed properties, stripped editor fields and nonserialized runtime state. Interop alone cannot establish the exact on-disk layout. The authoring schema supplies field order, Unity attributes, default values, backing fields, enum storage, script GUIDs and assembly definitions. The generator verifies each contract using Cecil metadata without loading game code. It reads syntax using Roslyn from the installed .NET 10 SDK.

## Build and generate

Run the following PowerShell commands from the repository root with .NET 10 installed. The game needs to have produced its interop directory once. Generation works without an older Mono game installation.

~~~powershell
$tool = "Tools/StubGenerator"
# Set SPT_ROOT to your local installation first.
$interop = Join-Path $env:SPT_ROOT "BepInEx\interop"
$schema = "Unity/TushonkaMappingSDK/Assets/TarkovSDK/GameStubs"
$work = Join-Path $env:TEMP ("sdk-stubs-" + [guid]::NewGuid().ToString("N"))

dotnet build "$tool/StubGenerator.csproj" -c Release --artifacts-path "$work/build"
$dll = "$work/build/bin/StubGenerator/release/StubGenerator.dll"
dotnet $dll $interop "$tool/stub-roots.txt" "$work/generated" --schema $schema
Get-Content "$work/generated/_StubReport.txt"
~~~

The first argument can also be the IL2CPP wrapper at `$interop/Assembly-CSharp.dll`. Both forms require the same neighboring interop libraries. Keep the output separate from the schema and the game. Existing nonempty directories and in-place updates are rejected. Compare the output before updating an authoring project. Move each C# file together with its original metadata and ensure the old copy is gone. Keep folder metadata, assembly definitions and their metadata too.

For older managed inputs, the three-argument Mono generator is separate. Its game version, field layout and root list must match. Use a fresh output directory for that workflow as well.

## Interpret the report

| Exit | Meaning |
| --- | --- |
| 0 | All observed contracts matched or have an exact reviewed compatibility entry. The output contains C# files, assembly definitions, Unity metadata and the report. |
| 1 | An input, output, schema, metadata or I/O error interrupted the check. Read the console error. |
| 2 | At least one unreviewed compatibility difference was found. Only the report is emitted. |

The default mode compares the full reason, symbol, authored type or value, and observed interop result against `interop-5.0.1.tsv`. A property must also have the native field marker. The check handles inherited fields, closed generics, Unity arrays, lists, enum values and numeric storage. It verifies all schema types, including shallow references, and requires every requested root. To add a root, include its reviewed script, metadata and dependencies in the schema first.

Use strict mode to inspect every difference, including reviewed entries.

~~~powershell
dotnet $dll $interop "$tool/stub-roots.txt" "$work/strict" --schema $schema --strict
~~~

For this version strict mode deliberately returns 2. The compatibility list retains three old components for opening older scenes. The SDK's scene build processor strips them from exported scenes. None has a corresponding component with the same serialized contract in the 5.0.1 player.

| Editor component | Old fields | Reason for retention |
| --- | ---: | --- |
| `EFT.Weather.TodLightSetter` | 2 | Legacy indoor lighting controls. The new simple sky has no serialized indoor override. |
| `SnowWetRenderer` | 29 | The player has a separate wet renderer and snow rendering data with different types. |
| `WinterEventVisual` | 15 | The old event controller is absent from the player. |

Those three missing types plus 46 fields produce 49 report entries. Do not copy the exceptions wholesale to another game version. A successful metadata comparison cannot guarantee that a newly discovered field is serialized. Use real donor scenes and an editor build before accepting changes.

## Migrating an authoring project

- Use the SDK's migrated schema as the source for 5.0.1. Stable Unity GUIDs preserve component references when scripts move into NetworkPackets, PlayerEnums, PerfectCulling.Shared and RenderStack. The tool preserves the assembly layout in the supplied schema. It does not infer a new assembly from a short class name.
- Known field spelling changes use `FormerlySerializedAs` and compatibility properties. The generator can apply these changes to fields with the old spelling in the corresponding migrated owner. Keep the attribute and the forwarding property together. Rebuilding the Unity bundle is necessary to update serialized types.
- Data specific to an older editor can remain in `UNITY_EDITOR` sections marked with `TarkovSDK.LegacyAuthoringField`. The SDK's donor reader skips those fields. They do not consume bytes in the new player layout. They include former camera references, obsolete shadow settings and old rain dependencies.
- For old LevelSettings, assign a real CommonGraphicsSettings donor and any required effect and volume assets. Existing CameraPrefab and PostProcessProfilePrefab values cannot be converted into those new object references automatically. CommonGraphicsSettings, Effects and VolumeRenderConfig are reference targets. Their full internal data is supplied by the game.
- Weather uses EFT.Weather.WeatherControllerMono and the global CloudController. The latter references RenderStack cloud settings. An existing donor may leave that reference empty. A sky or lamps should be verified in the target scene. In particular, check any custom lamp time windows and the now separate fade-in and fade-out parameters.
- The spatial audio preparation pass rebuilds the oriented collider cache from the current trigger list. Run scene preparation again after resizing, moving or reordering a room's areas.

## Reproduce the checks

Python 3.10 or later is sufficient for the black-box checks. An optional ZIP of the original GameStubs tree enables GUID and metadata comparisons across renamed scripts. The example uses the upstream snapshot against which this port was checked. Omit the archive line and the last argument pair if that snapshot is unavailable.

~~~powershell
git archive --format=zip --output="$work/original.zip" 106b699 Unity/TushonkaMappingSDK/Assets/TarkovSDK/GameStubs
python -B "$tool/Tests/check_interop.py" --dll $dll --interop $interop --work "$work/check" --baseline-zip "$work/original.zip"
~~~

The checks compare file digests, regenerate from a wrapper path, reconstruct old field spellings in a disposable copy, verify strict mode and inject bad types, missing roots, broken aliases and duplicate GUIDs. Every write goes to the test directory.

For an additional read-only check, compile the generated scripts alongside the actual SDK scene reader. Set the Unity paths to a matching editor and an already imported SDK project's post-processing package. Run this from the same PowerShell session.

~~~powershell
$unityRefs = "C:\Program Files\Unity\Hub\Editor\6000.5.7f1\Editor\Data\Managed\UnityEngine"
$postProcessing = (Resolve-Path "Unity/TushonkaMappingSDK/Library/ScriptAssemblies/Unity.Postprocessing.Runtime.dll").Path
foreach ($editor in "false","true") {
    $out = "$work/reader-$editor"
    dotnet build "$tool/Tests/DonorCheck.csproj" -c Release --artifacts-path $out `
        "-p:Stubs=$work/generated" "-p:UnityRefs=$unityRefs" "-p:PostProcessing=$postProcessing" "-p:EditorSchema=$editor"
    if ($LASTEXITCODE) { throw "Donor reader build failed" }
    dotnet "$out/bin/DonorCheck/release/DonorCheck.dll" (Join-Path $env:SPT_ROOT "EscapeFromTarkov_Data") --full
    if ($LASTEXITCODE) { throw "A donor contract failed" }
}
~~~

The default sample covers weather, AI and sound. `--full` scans the game scene list and checks light types as well. The reader requires complete payload consumption for each selected object. The initial full run on build 48982 passed for 159,924 instances across 22 types, with and without the editor define. This tests serialization boundaries. It does not measure rendered light, sound playback, AI behavior or performance in a raid.
