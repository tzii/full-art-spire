"""Create, validate or build one standalone Full Art Spire v2 player pack."""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import package_mod
import validate_pack as validator
from pack_v2 import check_model, checked_pack, copy_asset, reserved


SCHEMA = Path(__file__).resolve().parents[1] / "docs" / "pack.schema.json"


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
    with (folder / "pack.json").open("x", encoding="utf-8", newline="\n") as stream:
        stream.write(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n")
    print(f"Created {folder / 'pack.json'}. Add your PNG at {folder / 'art/card.png'}.")


def build_pack(folder: Path, output: Path) -> None:
    folder, output = folder.resolve(strict=True), output.resolve()
    if output.is_relative_to(folder):
        raise ValueError("choose an output directory outside the source pack")
    # Publish both outputs together, after every copy and the ZIP have succeeded.
    with package_mod.staged_output(output) as stage:
        pack_id, files, cards = checked_pack(folder)
        pack = stage / pack_id
        for relative in sorted(files):
            target = pack / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            copy_asset(folder / relative, target)
        # Check the copied files as an independent pack. An artist may still be
        # exporting textures while the build is copying them.
        if checked_pack(pack, quiet=True) != (pack_id, files, cards):
            raise ValueError("pack id or referenced files changed during the build")
        package_mod.zip_folder(pack, stage / f"{pack_id}.zip", prefix=pack_id)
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
            build_pack(folder, args.output)
    except (OSError, ValueError, package_mod.PackageError) as error:
        print(f"error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
