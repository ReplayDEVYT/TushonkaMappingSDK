# Build maps for SPT 5.0.1

This SDK targets the Windows x64 player for EFT 1.3.5.1.48982, Unity **6000.5.7f1**, and the matching SPT 5.0.1 port of CustomMapLoader. The editor can package the example without installing either the player or the loader. To play a map, install both halves of the matching loader. Its Meta XR path fix is needed for baked acoustics.

## Build the matching loader from source

Use a checkout that includes the SPT 5.0.1 loader port and the Meta XR path correction. Install the .NET 10 SDK and start an unmodified SPT 5.0.1 client once so BepInEx can generate its IL2CPP interop assemblies. Close the game and server, set `SPT_ROOT` to the game directory containing `BepInEx` and `SPT_Runtime`, and run these commands from the repository root.

```powershell
dotnet build Client/CustomMapLoader.csproj -c Release
if ($LASTEXITCODE) { throw "Client build failed" }
$client = (Resolve-Path 'Client/bin/Release/CustomMapLoader.dll').Path
dotnet build Server/CustomMapLoader.csproj -c Release -p:PackageMod=true "-p:ClientDll=$client"
if ($LASTEXITCODE) { throw "Server build failed" }
```

Extract `CustomMapLoader.zip` into a test installation. The loader archive and the map archive are separate. Map authors can skip these steps when they already have a compatible loader.

## Set up the editor

1. Keep a separate copy of your Unity 2022 project. Unity 6 rewrites project and scene data on import and save. Use a short checkout path such as `D:\Mapping` on Windows. Some Unity package importers still hit the Windows path length limit.
2. Install Unity **6000.5.7f1** with Windows build support, Python 3.12 or newer, and Git LFS. Check out the actual LFS assets for the project you intend to build. The example uses the core SDK, TextMesh Pro and `Assets/Maps/sdk_example`. It can be built without the optional `sp_construct` project or debug packs.
3. Close Unity and run `python -B Tools/UnityPackages/prepare.py` from the repository root. See [package preparation](Tools/UnityPackages/README.md) for the offline procedure. Leave the local embedded packages out of commits.
4. Open `Unity/TushonkaMappingSDK`. Let the Package Manager finish and check the Console for import and compile errors. The project still uses the built-in render pipeline.
5. Select `Assets/Maps/sdk_example/sdk_example.asset` and click **Build Map**. Keep **Deploy To Game** off and the SPT root empty for the first build. The sample reads its server files from `Server/maps/sdk_example`. With **Create Package** on, the result is `Build/sdk_example.zip` under the Unity project.

## Choose a RenderStack profile

In **Tarkov SDK > Map Settings > New Map...**, select **Outdoor (Dynamic Sky)** or **Factory Day (FactoryStaticSky)**. The map skeleton offers the same choice. To switch later, open the first scene in your Map Definition and use **Tarkov SDK > Generation > Time > Time of Day / Weather...**.

| Profile | Empty root saved in the scene bundle | What CustomMapLoader requests in SPT 5.0.1 |
| --- | --- | --- |
| Outdoor (Dynamic Sky) | `SDK_RenderStack_DynamicSky` | The outdoor sky from `Sandbox_Scripts` |
| Factory Day (FactoryStaticSky) | `SDK_RenderStack_FactoryDay` | The static sky and sun direction from `Factory_Rework_Day_Scripts` |

Keep exactly one active marker in the first scene alongside `LevelSettings`. Leave the marker empty, with no children or extra components. Leave the `LevelSettings` skybox blank. The SDK adds Outdoor when it prepares a scene with neither a marker nor a legacy sky.

The installed game supplies the profile at raid start. Your scene still controls its local lights and indoor volumes. Factory Day leaves the raid time unchanged. Check the result in a raid because the Scene view cannot reproduce the live renderer.

Neither profile requires baked shadows. For switchable lamps, check both states in a raid. A baked contribution can remain visible after a lamp is switched off. Rebuild or remove old lighting data in a working copy when moving a scene to Unity 6.

### Existing maps

Build Map keeps a legacy lighting rig unless you migrate it. In **Time of Day / Weather**, select a profile and confirm **Migrate**. The editor disables the old `Weather` or `SDK_Weather` hierarchy, tags it `EditorOnly` and clears the old `LevelSettings` skybox. Move any unrelated children out first. Review the result before saving. Undo reverses the migration.

For a bundle without a marker, the loader falls back to Outdoor only when the scene has `LevelSettings` with no `Common` and no `RenderStackController`. Existing native controllers take precedence. See the [loader notes](PORT-SPT5.md) for details.

## Command-line build

Run this from the repository root in PowerShell. Set `UNITY_EDITOR` to the full path of Unity.exe. Build from a working copy because scene preparation saves changes.

```powershell
$project = (Resolve-Path 'Unity/TushonkaMappingSDK').Path
$log = Join-Path $project 'build.log'
$argsUnity = "-batchmode -nographics -quit -buildTarget StandaloneWindows64 " +
    "-projectPath `"$project`" -logFile `"$log`" " +
    "-executeMethod TarkovSDK.Editor.TarkovBatchBuild.Build " +
    "-sdkMap Assets/Maps/sdk_example/sdk_example.asset -sdkPackage"
$job = Start-Process -FilePath $env:UNITY_EDITOR -ArgumentList $argsUnity -WindowStyle Hidden -Wait -PassThru
if ($job.ExitCode -ne 0) { throw "Unity failed. See $log" }
```

Check the log for import failures even if Unity exits successfully. A clean example build reports two spawn points, five extracts and zero validation warnings. The standalone sample includes a quiet daytime air loop. You can replace it in **Ambient Sounds**. The moving parts of the sample door and switch already have the incompatible static flags cleared.

The batch entry point always disables direct deployment. Use `-sdkOutput` to override the output folder, `-sdkRoot` to read server data from an SPT installation, and `-sdkPackage` to request a ZIP. A missing base file or referenced map pack fails a batch package build. Keep your own map ID and server files together. Use **Edit Server Data** for new maps.

## Build SP Construct Redone 1.8.0

Use a fresh disposable checkout at a short path. This target follows the scene from [SDK tag 1.9.1](https://github.com/ReplayDEVYT/TushonkaMappingSDK/releases/tag/1.9.1) and the [Forge map](https://sp-mod.com/addon/171/sp-construct-redone). The SDK's later sample has different geometry. Preserve the newer scene and your own maps in your working copy.

Resolve the source assets for `Assets/Maps/sp_construct` and `Assets/Packs` with Git LFS, excluding the trailer audio and its metadata. Run the package preparation step above. Export the tagged scene as raw bytes in a separate file. The staging script checks the Git blob ID, drops the trailer clip reference and refuses to replace an edited scene. The sample's own map definition keeps direct deployment off.

```powershell
$project = (Resolve-Path 'Unity/TushonkaMappingSDK').Path
python -c "import pathlib,subprocess;pathlib.Path('Redone-1.8.unity').write_bytes(subprocess.check_output(['git','cat-file','blob','1ca4c3f3d64537e2d9f3d4d303c2c5e759704fdb:Unity/TushonkaMappingSDK/Assets/Maps/sp_construct/sp_construct.unity']))"
if ($LASTEXITCODE) { throw 'Check that SDK tag 1.9.1 is available locally' }
python -B Tools/UnityPackages/prepare_redone.py --project $project --scene Redone-1.8.unity
if ($LASTEXITCODE) { throw 'Redone staging failed' }
```

Open the worktree once. If prompted, import **TMP Essentials** from the installed Unity UI package. Verify `assetVersion: 2` in `Assets/TextMesh Pro/Resources/TMP Settings.asset`, then close the editor. For batch imports use Unity's `-importPackage` with that editor's local `TMP Essential Resources.unitypackage` before building. Keep the editor's graphics device available for this build.

```powershell
$out = Join-Path (Get-Location) 'build-redone'
$argsUnity = "-batchmode -quit -projectPath `"$project`" -buildTarget Win64 " +
    "-executeMethod Construct501.Build -sdkMap Assets/Maps/sp_construct/sp_construct.asset " +
    "-sdkOutput `"$out`" -sdkPackage -logFile `"$project/redone.log`""
$job = Start-Process -FilePath $env:UNITY_EDITOR -ArgumentList $argsUnity -WindowStyle Hidden -Wait -PassThru
if ($job.ExitCode) { throw 'See redone.log' }
```

The conversion saves materials, lighting, flight paths and occlusion data, runs BTR path validation and packages the map with its server definition and debug map pack. Check for both Meta XR geometry files and the acoustic map in `sp_construct.zip`. Run the migration once per clean scene. For subsequent editing use the normal map builder on the converted copy.

The sample registers a Scav wave and a group of one or two Raiders in `ZoneMain`. The latter uses `BossLocationSpawn` so its spawn depends on the raid's boss settings and installed spawn controllers. The sample has two direct exits and an elevator. Its original Sniper Bridge exit has no item requirement. The flare and sniper zones control the approach.

## Migrate a map

- Copy the map's own assets and their `.meta` files into a working copy of the updated SDK. Keep the new SDK's script assemblies and package versions. Retain the original GUIDs for components that moved into other assemblies.
- Open each scene and inspect missing scripts, references, lamp schedules, moving doors, triggers and spawn markers. Check custom lamp times against the new `Am` and `Pm` ranges.
- For random vehicle extracts set `CarExtraction.Delay` to at least four seconds. The driver puts the car to sleep on startup and removes the rigidbody. An immediate departure can start before that finishes, leaving steering without a rigidbody. New vehicle extracts and the example use a four-second delay. The payment and extraction timers are separate.
- Three legacy components have no matching runtime script in this build. The SDK keeps `SnowWetRenderer`, `WinterEventVisual` and `EFT.Weather.TodLightSetter` in the editor and omits them from the exported scene. Review weather effects manually. Rebuild the navmesh, spatial audio and Meta acoustics for the final geometry.
- You can select a RenderStack profile without extracting weather data. Optional ambient mixer extraction still uses `extract_weather.py --mixer-only`. Install its dependencies with `python -m pip install UnityPy==1.25.4 TypeTreeGeneratorAPI==0.0.10`. Keep extracted game data out of source control.
- For interop checks, generator usage, and known schema differences see [StubGenerator](Tools/StubGenerator/README.md). These checks require .NET 10 and a local game installation that has generated its IL2CPP interop assemblies.

For a play test, extract the package into a test SPT root with the matching loader and use a disposable profile. Select **SDK Example**, start a raid, and verify that the scene, audio geometry and spawn links load. Check the client log for missing scripts, invalid serialized objects and missing acoustic files. Return to the menu before testing another map.
