# CustomMapLoader for SPT 5.0.1

Community test build based on [TushonkaMappingSDK 1.10.0](https://github.com/ReplayDEVYT/TushonkaMappingSDK/tree/106b699656209b8abc09fbb86946c6f6527b0bd2). This branch includes the client, server, Unity editor project and stub generator. See the [SDK guide](SDK-SPT5.md) to build the example or migrate an existing project.

## Installation

1. Close the game and server. Extract the loader ZIP into the SPT 5.0.1 root alongside `EscapeFromTarkov.exe` and `SPT_Runtime`.
2. Verify that only one copy of each loader is installed. The two DLLs share a filename and have different contents.
   - Client — `BepInEx/plugins/CustomMapLoader/CustomMapLoader.dll`
   - Server — `SPT_Runtime/user/mods/CustomMapLoader/CustomMapLoader.dll`
3. Add a compatible map. The client reads `bundles/maps/<id>.bundle` and `bundles/maps/<id>_scenes.bundle` relative to the client DLL. Keep the matching `maps/<id>/` directory with the map JSON, locale and optional images beside the server DLL.
4. Start the server and then the launcher. Check the server log for the registered map and `BepInEx/LogOutput.log` for the client map count and patch failures. An empty map folder produces a warning. The loader still initializes its hooks.

Existing map-specific SPT 4.x managed plugins require individual ports. Keep them out of the IL2CPP plugin directory.

## Building the loader

Use .NET SDK 10 and a local SPT 5.0.1 installation. Start the client once to populate `BepInEx/interop`. The client also references BepInEx core, RenderStack and SPTushonka plugins from your installation. The server references the assemblies under `SPT_Runtime`. From the patched SDK checkout run

```powershell
dotnet build Loader-SPT5.slnx -c Release -p:GameRoot=D:\BE
```

You can set `SPT_ROOT` to the game directory instead. Use `Client/bin/Release/CustomMapLoader.dll` for the client and `Server/bin/Release/CustomMapLoader.dll` for the server. Keep dependencies in their original installation.

## Scope of verification

The target is Windows x64, SPT 5.0.1 at `e29211c`, EFT 1.3.5.1.48982 and Unity 6000.5.7f1. An additive smoke scene was built with Unity 2022.3.43f1. Compatibility depends on the scripts, serialized fields, render pipeline and assets used by each scene. Fika, other game builds and every third-party map require separate testing.

The initial port initialized 53 loader patches with no failures in a local test installation. The same client ran Passage and SP Construct Redone in succession. Passage loaded its Unity 6 scene, showed the search inventory, cycled a door and returned through Passage Square. A separate SDK fixture exercised a key, door handles, lamp toggles, an ordinary exit and a paid car. Redone ran the elevator, BTR and mortar events and transferred the player to Customs.

After adding profile selection we built the SDK Example with each profile and checked both in local raids. The loader reported Dynamic Sky for Outdoor and FactoryStaticSky for Factory Day. A separate Unity 6 map also completed repeated Factory Day raids with no baked lightmaps.

These checks used a separate profile with local automation. A spot check of interactions and visual output cannot cover every material, sound or route. Other installed plugins can affect spawn schedules. We saw the same 13 AI angle messages on stock maps including Factory Day. The roles, difficulties and angles match entries in the SPT 5.0.1 bot presets. The loader leaves those values untouched.

## Older maps on Unity 6

- For a [map with a RenderStack profile](SDK-SPT5.md#choose-a-renderstack-profile), the client reads the active root marker from the scene bundle and loads the matching support scene additively from the installed game. Outdoor requests `Sandbox_Scripts`. Factory Day requests `Factory_Rework_Day_Scripts` and uses the static sky's sun direction.
- A scene with its own `RenderStackController` takes precedence. Without a marker the Outdoor fallback requires `LevelSettings` with `Common == null`. The loader filters unrelated support objects and ties the native controller's lifetime to the map. The original game files must match SPT 5.0.1. Local lights, volumes and baked lighting still come from your map.
- For scenes without a usable spatial audio bake, the loader uses environment triggers and skips the portal-dependent ambient layer. This path does not reproduce baked acoustic occlusion.
- Legacy AI data can need rebuilding at load time. On this test map, rebuilding took about six seconds within the measured startup time. The loader also reconnects spawn and patrol references. Empty door-handle animation curves can be restored from compatible handles in the same scene.
- An earlier Unity 2022 compatibility test logged 55 missing-script warnings. Use a fresh Unity 6 export where possible. A single time choice uses the game clock unless the map provides its own implementation.

The release ZIP contains the two loader binaries and their empty map directories. Install each map separately. The source branch includes the project license and build instructions. Diagnostics in the loader require an explicit development build with `EnableSdkDiagnostics=true`. Keep that property unset for distribution.
