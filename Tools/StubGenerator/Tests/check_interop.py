"""Black-box checks for StubGenerator. All writes stay in a fresh test directory."""

import argparse
import hashlib
from pathlib import Path
import re
import shutil
import subprocess
import sys
import zipfile


TOOL = Path(__file__).resolve().parents[1]
SCHEMA = TOOL.parents[1] / "Unity/TushonkaMappingSDK/Assets/TarkovSDK/GameStubs"
REPORT = "_StubReport.txt"


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def snapshot(directory):
    return {p.relative_to(directory): hashlib.sha256(p.read_bytes()).digest()
            for p in directory.rglob("*") if p.is_file() and p.suffix in {".cs", ".meta", ".asmdef"}}


def metadata(pairs):
    result = {}
    for name, raw in pairs:
        match = re.search(rb"(?m)^guid: ([0-9a-f]{32})", raw)
        require(match, f"Bad metadata in {name}")
        guid = match[1]
        require(guid not in result, f"Duplicate GUID in {name}")
        result[guid] = (name, raw.replace(b"\r\n", b"\n"))
    require(result, "No metadata found")
    return result


def compare_baseline(archive, directory):
    # A Git archive restricted to GameStubs. Unity also ships a GameStubs.meta next to that folder.
    with zipfile.ZipFile(archive) as files:
        previous = metadata((n.split("GameStubs/", 1)[1], files.read(n)) for n in files.namelist()
                            if "GameStubs/" in n and n.endswith(".meta"))
    current = metadata((p.relative_to(directory).as_posix(), p.read_bytes()) for p in directory.rglob("*.meta"))
    moves = []
    for guid, (name, raw) in previous.items():
        require(guid in current, f"Lost GUID for {name}")
        new_name, new_raw = current[guid]
        require(raw == new_raw, f"Metadata changed for {name}")
        if name != new_name:
            moves.append((name, new_name))
    print(f"Metadata retained {len(previous)}/{len(previous)}, moved {len(moves)}, new {len(current) - len(previous)}")
    for old, new in sorted(moves):
        print(f"  {old} -> {new}")


def reverse_aliases(directory):
    # Recreate old spelling in a copy. Preserve indentation, attributes and initializers.
    forwarding = re.compile(rb"public (\S+) (\w+) \{ get => (\w+); set => \3 = value; \}")
    count = 0
    for p in directory.rglob("*.cs"):
        lines = p.read_bytes().splitlines(keepends=True)
        changed = False
        for index in reversed(range(len(lines))):
            found = forwarding.fullmatch(lines[index].strip())
            if not found:
                continue
            field_type, old, target = found.groups()
            declaration = b"public " + field_type + b" " + target
            if declaration not in lines[index - 1]:
                continue
            attr = b'[global::UnityEngine.Serialization.FormerlySerializedAs("' + old + b'")]'
            marker = next((i for i in range(index - 2, max(index - 12, -1), -1) if lines[i].strip() == attr), None)
            if marker is None:
                continue
            lines[index - 1] = lines[index - 1].replace(declaration, b"public " + field_type + b" " + old, 1)
            del lines[index]
            del lines[marker]
            count += 1
            changed = True
        if changed:
            p.write_bytes(b"".join(lines))
    require(count >= 34, "Missing a documented migration")
    return count


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dll", type=Path, required=True)
    parser.add_argument("--interop", type=Path, required=True)
    parser.add_argument("--work", type=Path, required=True)
    parser.add_argument("--baseline-zip", type=Path, help="Optional git archive of the original GameStubs")
    args = parser.parse_args()
    dll, interop, work = args.dll.resolve(), args.interop.resolve(), args.work.resolve()
    roots = TOOL / "stub-roots.txt"
    wrapper = interop / "Assembly-CSharp.dll"
    require(wrapper.is_file() and dll.is_file(), "Missing compiler output or interop wrapper")
    for protected in (TOOL, SCHEMA, interop):
        require(not work.is_relative_to(protected), f"Use a new test directory outside {protected}")
    work.mkdir(parents=True, exist_ok=False)
    initial = snapshot(SCHEMA)
    if args.baseline_zip:
        compare_baseline(args.baseline_zip, SCHEMA)

    def invoke(label, expected, *flags, source=SCHEMA, root_list=roots, input_path=interop, output=None, reason=""):
        dest = output or work / label
        require(dest.resolve().is_relative_to(work), "Output must stay under --work")
        command = ["dotnet", dll, input_path, root_list, dest]
        if source is not None:
            command.extend(["--schema", source])
        result = subprocess.run([*command, *flags], capture_output=True, encoding="utf-8", errors="replace", timeout=90)
        log = result.stdout + result.stderr
        (work / f"{label}.log").write_text(log, encoding="utf-8")
        require(result.returncode == expected, f"{label}: expected {expected}, got {result.returncode}.\n{log}")
        if expected in (0, 2):
            report = (dest / REPORT).read_text(encoding="utf-8-sig")
            require(reason in report, f"{label}: no finding for {reason}")
            if expected == 2:
                require([p.name for p in dest.iterdir()] == [REPORT], f"{label}: partial output")
            print(f"{label} exit {expected}, {report.splitlines()[0]}")
        else:
            require(reason in log, f"{label}: expected {reason}, got {log}")
            print(f"{label} exit {expected}")
        return dest

    checked = invoke("checked", 0)
    require(snapshot(checked) == initial, "Edited a source, GUID or assembly definition in compatibility mode")
    again = invoke("again", 0, input_path=wrapper, source=checked)
    require(snapshot(again) == initial, "Non-idempotent output on direct wrapper input")
    strict = invoke("strict", 2, "--strict", reason="blocked\t")
    reviewed = {line for line in (TOOL / "interop-5.0.1.tsv").read_text(encoding="utf-8-sig").splitlines()
                if line and not line.startswith("#")}
    actual = {line.split("\t", 1)[1] for line in (strict / REPORT).read_text(encoding="utf-8-sig").splitlines()
              if line.startswith("blocked\t")}
    require(actual == reviewed, f"Compatibility list drift: {sorted(actual ^ reviewed)}")

    legacy = work / "spelling"
    shutil.copytree(checked, legacy)
    count = reverse_aliases(legacy)
    migrated = invoke("migrated", 0, source=legacy)
    require(snapshot(migrated) == initial, "A field, attribute, initializer or type changed during spelling migration")
    require((migrated / REPORT).read_text(encoding="utf-8-sig").count("Migration: ") == count,
            "Incomplete migration audit trail")
    print(f"Exact field migrations {count}/{count}")

    broken = work / "broken"
    shutil.copytree(checked, broken)
    bot = broken / "_Global/BotZone.cs"
    original = bot.read_bytes()
    for case, before, after, code, message in (
        ("bad-type", b"public int Id;", b"public long Id;", 2, "blocked\ttype\tBotZone.Id\tSystem.Int64"),
        ("unverified", b"public int Id;", b"public int NoSuchField;", 2, "blocked\tmissing\tBotZone.NoSuchField"),
        ("lost-alias", b'As("PatrolWays")', b'As("WrongName")', 1, "Invalid compatibility property"),
    ):
        require(original.count(before) == 1, f"Test fixture changed for {case}")
        bot.write_bytes(original.replace(before, after))
        invoke(case, code, source=broken, reason=message)
        bot.write_bytes(original)
    bad_roots = work / "bad-roots.txt"
    bad_roots.write_text(roots.read_text(encoding="utf-8-sig") + "\nMissingRequiredType\n", encoding="utf-8")
    invoke("missing-root", 2, root_list=bad_roots, reason="blocked\troot-missing\tMissingRequiredType")
    invoke("missing-schema", 1, input_path=wrapper, source=None, reason="--schema")
    invoke("in-place", 1, source=broken, output=broken, reason="empty output")
    invoke("existing", 1, output=checked, reason="empty output")
    require(snapshot(broken) == initial and snapshot(checked) == initial, "Output protection failed")
    shutil.copy2(bot.with_suffix(".cs.meta"), broken / "_Global/LevelSettings.cs.meta")
    invoke("duplicate-guid", 1, source=broken, reason="duplicate GUID")
    require(snapshot(SCHEMA) == initial, "Source schema changed during the tests")
    print("All checks passed")


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        print(error, file=sys.stderr)
        sys.exit(1)
