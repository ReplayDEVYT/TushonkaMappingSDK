# Unity 6000.5 package preparation

Close the Unity editor and run this command from the repository root with Python 3.12 or newer.

```sh
python Tools/UnityPackages/prepare.py
```

The script downloads [Meta XR Audio 71.0.0](https://npm.developer.oculus.com/com.meta.xr.sdk.audio/-/com.meta.xr.sdk.audio-71.0.0.tgz) and [Unity Polybrush 1.2.1](https://download.packages.unity.com/com.unity.polybrush/-/com.unity.polybrush-1.2.1.tgz), verifies their SHA-256 digests, updates the incompatible C# calls and embeds each package in `Unity/TushonkaMappingSDK/Packages`. It keeps the original licenses, package versions, Unity metadata and native libraries. The embedded directories are local build dependencies. Keep them out of source control.

To prepare a separate checkout offline, place both original archives in one directory and run the following command.

```sh
python Tools/UnityPackages/prepare.py --offline /path/to/archives --project /path/to/TushonkaMappingSDK
```

The expected filenames are `com.meta.xr.sdk.audio-71.0.0.tgz` and `com.unity.polybrush-1.2.1.tgz`. An identical embedded package is reused. If a checked file already differs, the script stops and identifies it. Review and preserve your edits before moving that directory aside and rerunning the script.

The Windows editor uses the Meta XR memory reader for existing acoustic maps and geometry on non-ASCII paths. Play mode, standalone clients and ordinary ASCII paths retain the original loading path.
