"""Create, validate or build one standalone Full Art Spire v2 player pack."""
from __future__ import annotations

import argparse
import json
import ntpath
import os
import shutil
import sys
import tempfile
from pathlib import Path, PureWindowsPath

import package_mod
import validate_pack as validator


SCHEMA = Path(__file__).resolve().parents[1] / "docs" / "pack.schema.json"


def reserved(name: str) -> bool:
    if hasattr(ntpath, "isreserved"):  # Python 3.13+
        return ntpath.isreserved(name)
    return PureWindowsPath(name).is_reserved()


def check_model(model: str) -> None:
    # FullName uses '+' for nested .NET types.
    if "." not in model or not all(part.isidentifier() for part in model.replace("+", ".").split(".")):
        raise ValueError("supply the full runtime_model, e.g. MegaCrit.Sts2.Core.Models.Cards.KiWhip")


def init_pack(folder: Path, pack_id: str, model: str, name: str | None, author: str | None) -> None:
    schema = json.loads(SCHEMA.read_text(encoding="utf-8"))
    fields = schema["properties"]
    if (len(pack_id) > fields["id"]["maxLength"] or not validator.PACK_ID_RE.fullmatch(pack_id)
            or reserved(pack_id)):
        raise ValueError("use a portable lowercase pack id like artist.lantern")
    check_model(model)
    manifest = {
        "$schema": schema["$id"],
        "format": fields["format"]["const"],
        "format_version": fields["format_version"]["const"],
        "id": pack_id,
        "name": name or pack_id,
        "version": "1.0.0",
        "authors": [author] if author else [],
        "credits": "Original Slay the Spire 2 art and designs © Mega Crit.",
        "cards": [{"runtime_model": model, "art": "art/card.png"}],
    }
    package_mod.guard_output(folder)
    folder.mkdir(parents=True)
    (folder / "art").mkdir()
    (folder / "pack.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n",
                                      encoding="utf-8", newline="\n")
    print(f"Created {folder / 'pack.json'}. Add your PNG at {folder / 'art/card.png'}.")


def read_unique(path: Path) -> dict:
    # The runtime reads manifest properties case-insensitively. Never let a
    # second spelling override the id or an asset path after validation.
    def unique(pairs: list[tuple[str, object]]) -> dict:
        seen = set()
        for key, _ in pairs:
            if key.casefold() in seen:
                raise ValueError(f"{path.name}: duplicate field {key!r}")
            seen.add(key.casefold())
        # A miscapitalized Layers or Effects block would be absent from the
        # file list in Python but active in the runtime.
        if path.name == "pack.json":
            for key, _ in pairs:
                if key != key.lower():
                    raise ValueError(f"pack.json: use lowercase field names, found {key!r}")
        return dict(pairs)

    def invalid(value: str) -> None:
        raise ValueError(f"{path.name}: invalid JSON number {value}")

    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique, parse_constant=invalid)


def check_tree(folder: Path) -> None:
    # The validator opens manifests, audits and textures. Check the boundary
    # before any of those reads, including directory junctions on Windows.
    def fail(error: OSError) -> None:
        raise error

    for parent, directories, files in os.walk(folder, onerror=fail):
        for name in directories + files:
            path = Path(parent) / name
            if path.is_symlink() or (os.name == "nt" and path.is_junction()):
                raise ValueError(f"links are not allowed in a pack: {path}")
            if name.lower() == "pack.json" and path != folder / "pack.json":
                raise ValueError(f"expected a single pack, found another manifest at {path}")


def checked_pack(folder: Path, *, quiet: bool = False) -> tuple[str, set[str]]:
    check_tree(folder)
    report = validator.validate_v2_pack(folder, strict_gpu=True)
    if report.issues:
        raise ValueError("\n".join(report.issues))
    if not report.cards:
        raise ValueError("add at least one card before building")
    pack_id = report.pack_id
    if not pack_id or reserved(pack_id):
        raise ValueError(f"invalid player pack folder name: {pack_id}")

    data = read_unique(folder / "pack.json")
    for card in data["cards"]:
        check_model(card["runtime_model"])
    textures = {path for card in data["cards"] for path in validator.card_file_paths(card)}
    files = {"pack.json"}
    variants = set()
    if (folder / validator.GPU_AUDIT).is_file():
        audit = read_unique(folder / validator.GPU_AUDIT)
        files.add(validator.GPU_AUDIT)
        for row in audit["textures"]:
            if row["source"] not in textures:
                raise ValueError(f"GPU source is not referenced with this spelling: {row['source']}")
            if not row["path"].lower().endswith(".dds"):
                raise ValueError(f"GPU variant must be a .dds file: {row['path']}")
            files.add(row["path"])
            variants.add(row["source"])

    # Require the spelling on disk even on case-insensitive development machines.
    lookup = validator.Files(folder)
    for relative in sorted(textures):
        path, exact = lookup.find(relative)
        if path is None and relative in variants:
            continue  # DDS-only art
        if path is None or not exact:
            raise ValueError(f"missing PNG or letter case mismatch: {relative}")
        header = package_mod.png_header(path.read_bytes())
        if not header or not {b"IDAT", b"IEND"} <= header[-1]:
            raise ValueError(f"expected a PNG image: {relative}")
        files.add(relative)
    if len({path.casefold() for path in files}) != len(files):
        raise ValueError("pack paths collide on a case-insensitive file system")
    for relative in sorted(files):
        if (validator.path_problem(relative, png=False) or not lookup.find(relative)[1]
                or any(reserved(part) for part in relative.split("/"))):
            raise ValueError(f"unsafe path or letter case mismatch: {relative}")
    if not quiet:
        for warning in report.warnings:
            print(f"warning: {warning}", file=sys.stderr)
        print(f"Validated {pack_id} ({report.cards} cards, {len(files)} files).")
    return pack_id, files


def build_pack(folder: Path, output: Path) -> None:
    if output.is_relative_to(folder):
        raise ValueError("choose an output directory outside the source pack")
    package_mod.guard_output(output)
    pack_id, files = checked_pack(folder)
    output.parent.mkdir(parents=True, exist_ok=True)
    # Publish both outputs together, after every copy and the ZIP have succeeded.
    with tempfile.TemporaryDirectory(dir=output.parent) as temp:
        stage = Path(temp) / "build"
        pack = stage / pack_id
        for relative in sorted(files):
            target = pack / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(folder / relative, target)
        # Check the copied files as an independent pack. An artist may still be
        # exporting textures while the build is copying them.
        if checked_pack(pack, quiet=True) != (pack_id, files):
            raise ValueError("pack id or referenced files changed during the build")
        package_mod.zip_folder(pack, stage / f"{pack_id}.zip", prefix=pack_id)
        stage.rename(output)
    print(f"Built {output / pack_id} and {output / (pack_id + '.zip')}")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    init = commands.add_parser("init", help="create a new one-card pack with an empty art folder")
    init.add_argument("folder", type=Path)
    init.add_argument("--id", required=True, help="unique lowercase namespace.name")
    init.add_argument("--model", required=True, help="full .NET runtime_model from an F8 report")
    init.add_argument("--name", help="pack name shown in settings")
    init.add_argument("--author", help="name to credit")
    check = commands.add_parser("validate", help="check the pack and its referenced files")
    check.add_argument("folder", type=Path)
    build = commands.add_parser("build", help="validate and write a player pack folder and ZIP")
    build.add_argument("folder", type=Path)
    build.add_argument("--output", type=Path, required=True, help="new directory outside the source pack")
    args = parser.parse_args(argv)
    try:
        folder = args.folder.resolve()
        if args.command == "init":
            init_pack(folder, args.id, args.model, args.name, args.author)
        elif args.command == "validate":
            checked_pack(folder)
        else:
            build_pack(folder, args.output.resolve())
    except (OSError, ValueError, package_mod.PackageError) as error:
        print(f"error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
