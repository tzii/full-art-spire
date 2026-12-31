"""Shared v2 checks for standalone builds and complete mod releases."""
from __future__ import annotations

import json
import ntpath
import os
import re
import shutil
import sys
from pathlib import Path, PureWindowsPath

import validate_pack as validator
from pack_png import PngInfo, read_png


def reserved(name: str) -> bool:
    if hasattr(ntpath, "isreserved"):  # Python 3.13+
        return ntpath.isreserved(name)
    return PureWindowsPath(name).is_reserved()


def check_model(model: str) -> None:
    # FullName uses '+' for nested .NET types.
    if "." not in model or not all(part.isidentifier() for part in model.replace("+", ".").split(".")):
        raise ValueError("supply the full runtime_model, e.g. MegaCrit.Sts2.Core.Models.Cards.KiWhip")


def read_unique(path: Path) -> dict:
    # The runtime reads manifest properties case-insensitively. Never let a
    # second spelling override the id or an asset path after validation.
    def unique(pairs: list[tuple[str, object]]) -> dict:
        seen = set()
        for key, _ in pairs:
            if key.casefold() in seen:
                raise ValueError(f"{path.name}: duplicate field {key!r}")
            seen.add(key.casefold())
        return dict(pairs)

    def invalid(value: str) -> None:
        raise ValueError(f"{path.name}: invalid JSON number {value}")

    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique, parse_constant=invalid)


def check_runtime_keys(data: dict) -> None:
    # The runtime can read e.g. Effects where the file collector expects effects.
    # Opaque metadata such as layer_audit has its own naming conventions.
    def check(obj: dict, fields: set[str]) -> None:
        for key in obj:
            if key.casefold() in fields and key != key.casefold():
                raise ValueError(f"pack.json: use lowercase field names, found {key!r}")

    check(data, validator.V2_FIELDS - {"$schema"})
    for requirement in data.get("requires") or []:
        if requirement is not None:
            check(requirement, {"mod", "min_version"})
    for card in data["cards"]:
        check(card, validator.RUNTIME_CARD_FIELDS)
        layers = card.get("layers") or {}
        check(layers, validator.LAYER_FIELDS)
        check(layers.get("registration") or {}, validator.REGISTRATION_FIELDS)
        check(card.get("effects") or {}, validator.RUNTIME_EFFECT_FIELDS)


def is_link(path: Path) -> bool:
    return path.is_symlink() or (os.name == "nt" and path.is_junction())


DOC_NAMES = {"readme", "license", "licence", "copying", "authors", "credits", "notice", "changelog", "attribution"}
DOC_EXTENSIONS = {".txt", ".md", ".markdown", ".mdown", ".rst", ".adoc", ".asciidoc", ".text"}


def documentation(relative: Path) -> bool:
    if any(part.startswith(".") for part in relative.parts):
        return False
    in_docs = len(relative.parts) > 1 and relative.parts[0].lower() == "docs"
    stem = re.split(r"[-_.]", relative.name.lower(), maxsplit=1)[0]
    named = len(relative.parts) == 1 and stem in DOC_NAMES
    suffix = relative.suffix.lower()
    # LICENSE-MIT and README.fr.md are documents, but README.exe is not.
    versioned_license = stem in {"license", "licence"} and re.search(r"\d+\.\d+$", relative.name)
    if (in_docs or named) and (not suffix or suffix in DOC_EXTENSIONS or versioned_license):
        return True
    if in_docs or named or suffix in DOC_EXTENSIONS:
        print(f"warning: omitted documentation candidate {relative.as_posix()}", file=sys.stderr)
    return False


def check_tree(folder: Path) -> set[str]:
    # The validator opens manifests, audits and textures. Check the boundary
    # before any of those reads, including directory junctions on Windows.
    def fail(error: OSError) -> None:
        raise error

    if is_link(folder) or folder.resolve(strict=True) != folder.absolute():
        raise ValueError(f"links are not allowed in a pack: {folder}")
    docs = set()
    for parent, directories, files in os.walk(folder, onerror=fail):
        for name in directories + files:
            path = Path(parent) / name
            if is_link(path):
                raise ValueError(f"links are not allowed in a pack: {path}")
            if name.lower() == "pack.json" and path != folder / "pack.json":
                raise ValueError(f"expected a single pack, found another manifest at {path}")
        for name in files:
            path = Path(parent) / name
            relative = path.relative_to(folder)
            if documentation(relative) and path.is_file():
                docs.add(relative.as_posix())
    return docs


def check_layer_images(card: dict, pngs: dict[str, PngInfo], variants: dict[str, tuple[int, int]]) -> None:
    """Mirror LayeredCardRenderer's canvas checks for every available representation."""
    layers = card.get("layers")
    if not layers:
        return
    mask = layers.get("foreground_mask")
    foreground = layers["foreground"]
    declared = layers.get("registration")
    expected = None
    for path, key in ((foreground, "source_dimensions"), (layers["background"], "background_dimensions"),
                      (mask, "mask_dimensions")):
        if not path:
            continue
        if declared:
            expected = tuple(declared[key])
        sizes = {pngs[path].size} if path in pngs else set()
        if path in variants:
            sizes.add(variants[path])
        for width, height in sizes:
            if expected is None:
                expected = (width, height)
            if (width, height) != expected or not validator.valid_canvas(width, height):
                raise ValueError(f"{path}: layer dimensions {width}x{height} do not match the required canvas")
            if width * 3 != height * 2 and (not mask or (path == foreground and foreground != card["art"])):
                raise ValueError(f"{path}: layer dimensions must be 2:3")
    if not mask and foreground in pngs and not pngs[foreground].has_alpha:
        raise ValueError(f"{foreground}: an unmasked foreground needs transparency")
    if mask in pngs and layers.get("foreground_mask_channel") == "alpha" and not pngs[mask].has_alpha:
        raise ValueError(f"{mask}: an alpha mask needs transparency")


def checked_pack(folder: Path, *, quiet: bool = False, include_docs: bool = False) -> tuple[str, set[str], int]:
    docs = check_tree(folder)
    report = validator.validate_v2_pack(folder, strict_gpu=True)
    if report.issues:
        raise ValueError("\n".join(report.issues))
    if not report.cards:
        raise ValueError("add at least one card before building")
    pack_id = report.pack_id
    if not pack_id or reserved(pack_id):
        raise ValueError(f"invalid player pack folder name: {pack_id}")

    data = read_unique(folder / "pack.json")
    check_runtime_keys(data)
    for card in data["cards"]:
        check_model(card["runtime_model"])
    textures = {path for card in data["cards"] for path in validator.card_file_paths(card)}
    files = {"pack.json"}
    if include_docs:
        files.update(docs)
    variants = {}
    if (folder / validator.GPU_AUDIT).is_file():
        audit = read_unique(folder / validator.GPU_AUDIT)
        files.add(validator.GPU_AUDIT)
        for row in audit["textures"]:
            if row["source"] not in textures:
                raise ValueError(f"GPU source is not referenced with this spelling: {row['source']}")
            if not row["path"].lower().endswith(".dds"):
                raise ValueError(f"GPU variant must be a .dds file: {row['path']}")
            files.add(row["path"])
            variants[row["source"]] = (row["width"], row["height"])

    # Require the spelling on disk even on case-insensitive development machines.
    lookup = validator.Files(folder)
    pngs = {}
    # Logical DDS-only source names also go through the runtime's path resolver.
    paths = files | textures
    folded = {path.casefold() for path in paths}
    for relative in sorted(paths):
        if (validator.path_problem(relative, png=False) or any(reserved(part) for part in relative.split("/"))):
            raise ValueError(f"unsafe path: {relative}")
        if len(folded) != len(paths) or any(parent.as_posix().casefold() in folded for parent in Path(relative).parents):
            raise ValueError("pack paths collide on a case-insensitive file system")
    for relative in sorted(textures):
        path, exact = lookup.find(relative)
        if path is None and relative in variants:
            continue  # DDS-only art
        if path is None or not exact:
            raise ValueError(f"missing PNG or letter case mismatch: {relative}")
        pngs[relative] = read_png(path)
        files.add(relative)
    for card in data["cards"]:
        check_layer_images(card, pngs, variants)
    for relative in sorted(files):
        if not lookup.find(relative)[1]:
            raise ValueError(f"letter case mismatch: {relative}")
    if not quiet:
        for warning in report.warnings:
            print(f"warning: {warning}", file=sys.stderr)
        print(f"Validated {pack_id} ({report.cards} cards, {len(files)} files).")
    return pack_id, files, report.cards


def copy_asset(source: Path, target: Path, *, hardlink: bool = False) -> None:
    # A directory can be redirected after the first tree walk. Check the path
    # and the opened file, then copy from that handle without reopening it.
    resolved = source.resolve(strict=True)
    if resolved != source:
        raise ValueError(f"asset points outside the checked tree or through a link: {source}")
    with source.open("rb") as stream:
        if (source.resolve(strict=True) != resolved
                or not os.path.samestat(os.fstat(stream.fileno()), source.lstat())):
            raise ValueError(f"asset changed while opening it: {source}")
        if hardlink:
            try:
                os.link(source, target, follow_symlinks=False)
            except OSError:
                pass  # Different volume or no hardlink support. Copy the checked handle.
            else:
                if not os.path.samestat(os.fstat(stream.fileno()), target.lstat()):
                    raise ValueError(f"asset changed while linking it: {source}")
                return
        with target.open("xb") as destination:
            shutil.copyfileobj(stream, destination)
