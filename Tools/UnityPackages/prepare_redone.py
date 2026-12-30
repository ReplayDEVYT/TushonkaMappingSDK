"""Stage the SP Construct Redone 1.8.0 scene in a disposable Unity 6 project."""
import argparse
import hashlib
from pathlib import Path
import re

RELEASE_BLOB = "754c8012c15b0496ab7c1a2851888899cc8ba006"
SDK_BLOB = "9ae3aa281301cd782777a54da4ea74da4bf6ed81"
PREVIOUS_SDK_BLOB = "721bdc497c2aa83bd1c9a0f9a76482f48752db88"
TRAILER = b"10c2c3366b0313f4ca13a0ffe588e0d2"


def blob_id(data):
    header = f"blob {len(data)}\0".encode("ascii")
    return hashlib.sha1(header + data).hexdigest()


def prepare(project, source):
    scene = project / "Assets/Maps/sp_construct/sp_construct.unity"
    if (project / "Temp/UnityLockfile").exists():
        raise SystemExit("Close Unity before staging the scene.")
    if not scene.is_file() or scene.is_symlink() or not scene.resolve().is_relative_to(project.resolve()):
        raise SystemExit("Expected the SDK sample in a separate worktree.")
    if scene.samefile(source):
        raise SystemExit("Keep the original tag file outside the Unity project.")
    data = source.read_bytes().replace(b"\r\n", b"\n")
    if blob_id(data) != RELEASE_BLOB:
        raise SystemExit("Expected the original sp_construct.unity from SDK tag 1.9.1.")
    data, count = re.subn(rb"\{fileID: -?\d+, guid: " + TRAILER + rb", type: \d+\}", b"{fileID: 0}", data)
    if count != 1 or TRAILER in data:
        raise SystemExit("Unexpected sample audio reference.")
    # Meta XR validates on scene open, before Construct501 can migrate the scene.
    # TMP generates its label at runtime. Only the two static meshes are acoustic.
    text_component = b"  - component: {fileID: 44274922}\n"
    start = data.index(b"--- !u!114 &44274922\n")
    stop = data.index(b"\n--- !u!", start) + 1
    geometry = b"46bc5ac24d7ec0348bb607bf4ed1f00d"
    if (data.count(b"44274922") != 2 or data.count(text_component) != 1
            or geometry not in data[start:stop] or b"m_GameObject: {fileID: 44274917}" not in data[start:stop]):
        raise SystemExit("Unexpected acoustic component on the TMP label.")
    data = (data[:start] + data[stop:]).replace(text_component, b"", 1)
    old = scene.read_bytes().replace(b"\r\n", b"\n")
    if old == data:
        return
    if blob_id(old) not in (SDK_BLOB, PREVIOUS_SDK_BLOB, RELEASE_BLOB):
        raise SystemExit("Local scene changes detected. Use a fresh SDK worktree.")
    with scene.with_suffix(".unity.staging").open("xb") as tmp:
        tmp.write(data)
    Path(tmp.name).replace(scene)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", required=True, type=Path)
    parser.add_argument("--scene", required=True, type=Path)
    args = parser.parse_args()
    prepare(args.project, args.scene)
    print("Staged Redone 1.8.0 without the trailer audio reference.")
