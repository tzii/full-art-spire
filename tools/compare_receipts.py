"""Compare two package receipts: what a player who has the older release downloads.

Steam Workshop updates send only the files whose bytes changed (often only the
changed parts of them). A small runtime update should change the DLL, shaders,
manifest and changelog, not hundreds of images. Run this before uploading:

    python tools/compare_receipts.py dist/1.0.0/package-receipt.json dist/1.1.0/package-receipt.json

Sizes come from the newer receipt's file_bytes (package_mod.py records it from
1.1.0), or else from the files in its mod folder. --max-update-bytes makes the
check fail (exit status 1) above a limit; --list prints every changed path.
Standard library only.
"""
from __future__ import annotations

import argparse
import json
import sys
from dataclasses import dataclass, field
from pathlib import Path, PurePosixPath

MOD_ID = "full_art_spire"
# Folders that hold card artwork; a runtime-only release should change none of them.
ART_FOLDERS = ("art", "layers", "effects", "gpu")


class ReceiptError(Exception):
    pass


@dataclass
class Comparison:
    old_version: str
    new_version: str
    unchanged: list[str] = field(default_factory=list)
    changed: list[str] = field(default_factory=list)
    added: list[str] = field(default_factory=list)
    removed: list[str] = field(default_factory=list)
    sizes: dict[str, int] = field(default_factory=dict)
    missing_sizes: list[str] = field(default_factory=list)

    @property
    def update_paths(self) -> list[str]:
        return sorted(self.changed + self.added)

    @property
    def update_bytes(self) -> int:
        return sum(self.sizes.get(path, 0) for path in self.update_paths)

    @property
    def art_paths(self) -> list[str]:
        return [path for path in self.update_paths + self.removed if top_folder(path) in ART_FOLDERS]


def inside(folder: Path, path: str) -> Path | None:
    """folder/path, or None when a receipt path is absolute or leaves the folder."""
    relative = PurePosixPath(path)
    if relative.is_absolute() or ".." in relative.parts or ":" in path or "\\" in path:
        return None
    return folder / relative


def top_folder(path: str) -> str:
    parts = PurePosixPath(path).parts
    return parts[0] if len(parts) > 1 else "(mod folder)"


def read_receipt(path: Path) -> dict:
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        raise ReceiptError(f"{path}: {error}") from None
    files = data.get("files") if isinstance(data, dict) else None
    if not isinstance(files, dict) or not all(isinstance(k, str) and isinstance(v, str) for k, v in files.items()):
        raise ReceiptError(f"{path}: not a package receipt (no files map)")
    return data


def compare(old: dict, new: dict, mod_folder: Path | None = None) -> Comparison:
    old_files: dict[str, str] = old["files"]
    new_files: dict[str, str] = new["files"]
    result = Comparison(str(old.get("version", "?")), str(new.get("version", "?")))
    for path in sorted(set(old_files) | set(new_files)):
        if path not in new_files:
            result.removed.append(path)
        elif path not in old_files:
            result.added.append(path)
        elif old_files[path].lower() == new_files[path].lower():
            result.unchanged.append(path)
        else:
            result.changed.append(path)
    recorded = new.get("file_bytes") if isinstance(new.get("file_bytes"), dict) else {}
    for path in result.update_paths:
        size = recorded.get(path)
        local = inside(mod_folder, path) if mod_folder is not None else None
        if not isinstance(size, int) and local is not None and local.is_file():
            size = local.stat().st_size
        if isinstance(size, int) and not isinstance(size, bool) and size >= 0:
            result.sizes[path] = size
        else:
            result.missing_sizes.append(path)
    return result


def files(count: int) -> str:
    return "1 file" if count == 1 else f"{count} files"


def limit_error(result: Comparison, limit: int) -> str | None:
    """Why the update fails a --max-update-bytes limit, or None when it passes."""
    if result.missing_sizes:
        return f"{files(len(result.missing_sizes))} changed with no known size, so --max-update-bytes cannot be checked"
    if result.update_bytes > limit:
        return f"the update sends {result.update_bytes:,} bytes, over --max-update-bytes {limit:,}"
    return None


def megabytes(size: int) -> str:
    return f"{size / 1e6:,.1f} MB" if size >= 100_000 else f"{size / 1e3:,.1f} kB"


def report(result: Comparison, list_paths: bool = False) -> str:
    lines = [f"{result.old_version} -> {result.new_version}: {files(len(result.unchanged))} unchanged, "
             f"{len(result.changed)} changed, {len(result.added)} added, {len(result.removed)} removed"]
    groups: dict[str, list[str]] = {}
    for path in result.update_paths + result.removed:
        groups.setdefault(top_folder(path), []).append(path)
    for group in sorted(groups):
        paths = groups[group]
        counts = [f"{sum(p in result.changed for p in paths)} changed", f"{sum(p in result.added for p in paths)} added",
                  f"{sum(p in result.removed for p in paths)} removed"]
        size = sum(result.sizes.get(path, 0) for path in paths)
        lines.append(f"  {group + '/' if group != '(mod folder)' else group}: {', '.join(counts)}"
                     + (f" ({megabytes(size)} to send)" if size else ""))
        if list_paths:
            for path in paths:
                kind = "changed" if path in result.changed else "added" if path in result.added else "removed"
                lines.append(f"      {kind:7} {path}")
    if result.missing_sizes:
        lines.append(f"Players who have {result.old_version} download {files(len(result.update_paths))}: "
                     f"{megabytes(result.update_bytes)} in those of known size, plus {len(result.missing_sizes)} "
                     "of unknown size (pass --mod-folder with the newer mod folder).")
    else:
        lines.append(f"Players who have {result.old_version} download at most {megabytes(result.update_bytes)} "
                     f"in {files(len(result.update_paths))} (Steam may send less: it skips unchanged chunks).")
    if result.art_paths:
        lines.append(f"note: artwork differs in {files(len(result.art_paths))} (art/, layers/, effects/, gpu/). Expected only "
                     "for cards whose art was revised; otherwise reuse the previous release's files at the same paths.")
    return "\n".join(lines)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("old", type=Path, help="package-receipt.json of the release players have")
    parser.add_argument("new", type=Path, help="package-receipt.json of the release to upload")
    parser.add_argument("--mod-folder", type=Path,
                        help=f"the newer mod folder, for sizes (default: {MOD_ID}/ next to the newer receipt)")
    parser.add_argument("--max-update-bytes", type=int, help="fail when the update would send more than this")
    parser.add_argument("--list", action="store_true", help="list every changed, added and removed path")
    args = parser.parse_args(argv)
    try:
        old, new = read_receipt(args.old), read_receipt(args.new)
    except ReceiptError as error:
        print(f"error: {error}", file=sys.stderr)
        return 2
    folder = args.mod_folder or args.new.parent / MOD_ID
    result = compare(old, new, folder if folder.is_dir() else None)
    print(report(result, args.list))
    if args.max_update_bytes is not None and (error := limit_error(result, args.max_update_bytes)):
        print(f"error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
