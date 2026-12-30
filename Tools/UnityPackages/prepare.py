"""Embed two compatible Unity packages before opening the SDK in Unity 6000.5."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import tarfile
import tempfile
import urllib.request

# Immutable registry tarballs. The offline filenames are the last URL components.
PACKAGES = (
    ("com.meta.xr.sdk.audio", "71.0.0", "npm.developer.oculus.com",
     "97524f4c983c2ae77ece5e21a8ce544f972691a371c36c2d4289d9ca5cf1aa71"),
    ("com.unity.polybrush", "1.2.1", "download.packages.unity.com",
     "5301457572f17e32b4892b6cd782e43fb765a07771f29bffcd43b56fbbda3975"),
)


def edit(file, *changes):
    source = file.read_bytes()
    for before, after in changes:
        if before.encode() not in source:
            raise ValueError(f"Unexpected source in {file.name}: {before}")
        source = source.replace(before.encode(), after.encode())
    file.write_bytes(source)


def unicode_audio_read(file, api, handle, original):
    # The Windows native file reader cannot open non-ASCII editor project paths.
    # Use the same memory reader as the package's StreamingAssets code.
    call = f"Native.Interface.{api}File({handle}, AbsoluteFilePath)"
    statement = original.format(call)
    patched = f"""int readResult;
#if UNITY_EDITOR_WIN
            if (!Application.isPlaying && System.Array.Exists(AbsoluteFilePath.ToCharArray(), c => c > 127)
                && System.IO.File.Exists(AbsoluteFilePath))
            {{
                var bytes = System.IO.File.ReadAllBytes(AbsoluteFilePath);
                var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try
                {{
                    readResult = Native.Interface.{api}Memory({handle}, pin.AddrOfPinnedObject(), (ulong)bytes.Length);
                }}
                finally {{ pin.Free(); }}
            }}
            else
#endif
            {{
                readResult = {call};
            }}
            {original.format('readResult')}"""
    edit(file, (statement, patched))


def update_apis(folder, name):
    if name == "com.meta.xr.sdk.audio":
        # Keep the serialized field name and the original .meta files.
        edit(folder / "Runtime/scripts/MetaXRAcousticMap.cs",
             ("UnityEditor.GUID", "UnityEngine.GUID"))
        unicode_audio_read(folder / "Runtime/scripts/MetaXRAcousticMap.cs",
                           "AudioSceneIRRead", "mapHandle", "int result = {};")
        unicode_audio_read(folder / "Runtime/scripts/MetaXRAcousticGeometry.cs",
                           "AudioGeometryReadMesh", "geometryHandle", "if ({} != Success)")
        edit(folder / "Runtime/scripts/MetaXRAcousticMaterialMapping.cs",
             ("PhysicMaterial pmat", "PhysicsMaterial pmat"),
             ("PhysicMaterial physicMaterial", "PhysicsMaterial physicMaterial"))
        edit(folder / "editor/MetaXRAcousticMaterialMappingEditor.cs",
             ("PhysicMaterial newPhysicMaterial", "PhysicsMaterial newPhysicMaterial"),
             ("typeof(PhysicMaterial)", "typeof(PhysicsMaterial)"),
             ("as PhysicMaterial;", "as PhysicsMaterial;"))
        edit(folder / "Runtime/scripts/MetaXRAudioRoomAcousticProperties.cs",
             ("FindObjectsOfType<MetaXRAudioRoomAcousticProperties>()",
              "FindObjectsByType<MetaXRAudioRoomAcousticProperties>()"),
             ("FindObjectOfType<AudioListener>()", "FindAnyObjectByType<AudioListener>()"))
        edit(folder / "editor/MetaXRAcousticMaterialPropertiesEditor.cs",
             ("FindObjectsOfType<MetaXRAcousticMaterial>()", "FindObjectsByType<MetaXRAcousticMaterial>()"))
        return

    editor = folder / "Editor"
    # Runtime GPU handles and blend shape scratch data are rebuilt in memory.
    # They are not serializable Unity fields.
    edit(folder / "Runtime/Scripts/Type/PolyMesh.cs",
         ("[SerializeField]\n        internal List<(string name, float weight, Vector3[] vertices, Vector3[] normals, Vector3[] tangents)> blendShapeFrames",
          "[System.NonSerialized]\n        internal List<(string name, float weight, Vector3[] vertices, Vector3[] normals, Vector3[] tangents)> blendShapeFrames"))
    edit(editor / "Brush Modes/BrushModePaint.cs",
         *((f"public ComputeBuffer {field};", f"[System.NonSerialized] public ComputeBuffer {field};")
           for field in ("OriginalColorsBuffer", "TargetColorsBuffer", "EraseColorsBuffer", "ColorsBuffer", "WeightsBuffer")))
    edit(editor / "Utility/SceneUtility.cs",
         ("FindObjectsByType<GameObject>(FindObjectsSortMode.None)", "FindObjectsByType<GameObject>()"))
    edit(editor / "Classes/PolyAsset.cs",
         ("AssetDatabase.GetAssetPath(this.GetInstanceID())", "AssetDatabase.GetAssetPath(this)"))
    # Polybrush stores its owner's id in the mesh name. Round-trip all 64 bits.
    edit(editor / "Classes/EditableObject.cs",
         ("gameObjectAttached.GetInstanceID()", "EntityId.ToULong(gameObjectAttached.GetEntityId())"),
         ("internal static int GetMeshId", "internal static EntityId GetMeshId"),
         ("return -1;", "return EntityId.None;"),
         ("int meshId = -1;", "ulong meshId = 0;"),
         ("int.TryParse(meshName", "ulong.TryParse(meshName"),
         ("return meshId;", "return EntityId.FromULong(meshId);"),
         ("int gameObjectId = go.GetInstanceID();", "var gameObjectId = go.GetEntityId();"),
         ("int meshId = GetMeshId(mesh);", "var meshId = GetMeshId(mesh);"),
         ("if(meshId == -1)", "if(meshId == EntityId.None)"),
         ("EditorUtility.InstanceIDToObject", "EditorUtility.EntityIdToObject"),
         ("go.GetInstanceID()", "EntityId.ToULong(go.GetEntityId())"))
    edit(editor / "Interface/HierarchyChanged.cs",
         ("if (id != -1)", "if (id != EntityId.None)"),
         ("id != gameObject.GetInstanceID()", "id != gameObject.GetEntityId()"),
         ("EditorUtility.InstanceIDToObject", "EditorUtility.EntityIdToObject"),
         ("+ gameObject.GetInstanceID()", "+ EntityId.ToULong(gameObject.GetEntityId())"))


def prepare(packages, offline, name, version, host, digest):
    target = packages / name
    filename = f"{name}-{version}.tgz"
    with tempfile.TemporaryDirectory(dir=packages, prefix=".sdk-") as tmp:
        stage = Path(tmp)
        if offline:
            archive = offline / filename
        else:
            archive = stage / filename
            url = f"https://{host}/{name}/-/{filename}"
            with urllib.request.urlopen(url, timeout=90) as response, archive.open("wb") as out:
                if not response.url.startswith("https://"):
                    raise ValueError(f"Insecure redirect for {name}")
                shutil.copyfileobj(response, out)
        with archive.open("rb") as source:
            if hashlib.file_digest(source, "sha256").hexdigest() != digest:
                raise ValueError(f"SHA256 mismatch for {filename}")
            source.seek(0)
            with tarfile.open(fileobj=source, mode="r:gz") as tar:
                if any(not m.name.startswith("package/") or not m.isfile() for m in tar):
                    raise ValueError(f"Unexpected entry in {filename}")
                tar.extractall(stage, filter="data")

        folder = stage / "package"
        metadata = json.loads((folder / "package.json").read_bytes())
        if (metadata["name"], metadata["version"]) != (name, version):
            raise ValueError(f"Unexpected package in {filename}")
        update_apis(folder, name)
        if target.exists():
            for path in folder.rglob("*"):
                other = target / path.relative_to(folder)
                if path.is_file() and (not other.is_file() or other.read_bytes() != path.read_bytes()):
                    raise FileExistsError(f"Local package differs at {other}. Move it aside before retrying.")
            print(f"Already prepared {name} {version}")
        else:
            folder.rename(target)
            print(f"Prepared {name} {version}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", type=Path,
                        default=Path(__file__).resolve().parents[2] / "Unity/TushonkaMappingSDK")
    parser.add_argument("--offline", type=Path, help="Directory containing both original .tgz files")
    args = parser.parse_args()
    packages = args.project.resolve() / "Packages"
    packages.mkdir(parents=True, exist_ok=True)
    for spec in PACKAGES:
        prepare(packages, args.offline, *spec)


if __name__ == "__main__":
    main()
