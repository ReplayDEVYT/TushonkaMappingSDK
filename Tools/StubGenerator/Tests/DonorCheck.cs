using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TarkovSDK.Editor;

// Compile the emitted authoring contracts and use the SDK's real donor reader.
// No game code is executed. No editor or player is launched.
try
{
    if (args.Length < 1 || args.Length > 2 || (args.Length == 2 && args[1] != "--full"))
        throw new ArgumentException("Expected the game's EscapeFromTarkov_Data directory and optional --full.");
    var full = args.Length == 2;
    var data = Path.GetFullPath(args[0]);
    using var files = new GameFiles(data);
    var assembly = Assembly.GetExecutingAssembly();
    var names = new[]
    {
        "LevelSettings", "HysteresisFilter", "EFT.Weather.TODSkySimple", "EFT.Weather.WeatherControllerMono",
        "CloudController", "RainController", "RainSplashController", "BotZone",
        "Audio.AmbientSubsystem.AmbientSoundBlender", "SpatialAudioRoom", "Audio.SpatialSystem.SpatialAudioPortal"
    };
    if (full)
        names = names.Concat(new[]
        {
            "CullingLightObject", "CullingAdvancedLightObject", "ControlledLampGroup", "EFT.Interactive.LampController",
            "RenderStackStructure.Features.CustomLights.AreaLight", "RenderStackStructure.Features.CustomLights.TubeLight",
            "RenderStackStructure.VolumetricsStructure.VolumetricLight", "RenderStackStructure.FlaresStructure.FlareLight",
            "QueuePlayer", "SnowFlakes", "ShadowMapExtractor"
        }).ToArray();
    var types = names.ToDictionary(n => n, n => assembly.GetType(n, throwOnError: true));
    var totals = names.ToDictionary(n => n, _ => 0);
    var failures = names.ToDictionary(n => n, _ => 0);
    // SPT 5.0.1, EFT 48982. Customs and Factory plus all sound and AI scenes.
    var levels = new[]
    {
        15, 67, 525,
        397, 398, 399, 400, 401, 402, 403, 404, 509, 511, 537, 556, 598, 636, 707, 712, 761, 769,
        1, 4, 24, 42, 66, 113, 136, 184, 212, 508, 512, 536, 555, 596, 635, 706, 710, 760, 768
    };
    foreach (var level in full ? Enumerable.Range(0, files.Scenes().Count) : levels.AsEnumerable())
    {
        using var file = GameSerializedFile.Open(Path.Combine(data, "level" + level));
        foreach (var item in file.ObjectList)
        {
            if (item.ClassId != 114 || !file.ScriptHeader(item.PathId, out _, out _, out var ptr)) continue;
            var name = files.Script(file, ptr).Name;
            if (name == null || !types.TryGetValue(name, out var type)) continue;
            totals[name]++;
            var parser = new GameScriptReader();
            if (file.ReadScript(item.PathId, out _, (reader, size) => parser.Read(reader, size, type, null))) continue;
            if (failures[name]++ == 0)
                Console.Error.WriteLine($"First error for {name} in level{level} object {item.PathId}: {parser.Error}");
        }
    }

    foreach (var name in names)
        Console.WriteLine($"{name} {totals[name] - failures[name]}/{totals[name]}");
    return totals.Values.Min() > 0 && failures.Values.Sum() == 0 ? 0 : 1;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 2;
}
