"""Export an offline gallery from packaged, reviewed placement batches.

Requires Pillow. Provide the pre-placement mod folder and one or more batch
directories containing selection.json and review-decisions.json, in display
order. The last batch opens by default. A reference guide supplies verified
original game portraits for comparison.
"""
from __future__ import annotations

import argparse
import base64
import json
import sys
from io import BytesIO
from pathlib import Path

from PIL import Image

from validate_pack import GpuIndex, read_gpu_index, resolve_under, sha256_file


KINDS = ("art", "plate", "mask")
PREVIEW_SIZE = (600, 900)
TEMPLATE = Path(__file__).with_name("art_gallery.html")
OriginalPortrait = tuple[Path, str]


def load_json(path: Path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def texture_path(root: Path, relative: str, gpu: GpuIndex | None = None) -> Path:
    path = resolve_under(root, relative)
    if path is None:
        raise ValueError(f"{relative!r} is outside the mod folder")
    if path.is_file():
        return path
    if gpu is not None and gpu.has(relative):
        row = gpu.row(relative)
        variant = resolve_under(root, row["path"])
        if variant is None or not variant.is_file() or sha256_file(variant) != row["sha256"].lower():
            raise ValueError(f"GPU variant for {relative!r} is missing or changed")
        return variant
    raise FileNotFoundError(path)


def preview_bytes(image: Image.Image) -> str:
    image.thumbnail(PREVIEW_SIZE, Image.Resampling.LANCZOS)
    buffer = BytesIO()
    image.save(buffer, "WEBP", quality=84, method=3)
    return base64.b64encode(buffer.getbuffer()).decode("ascii")


def original_portraits(batches: list[Path]) -> dict[str, OriginalPortrait]:
    portraits = {}
    for batch in batches:
        guide = batch / "reference-guide"
        bindings_path = guide / "source-bindings.json"
        if not bindings_path.is_file():
            continue
        bindings = load_json(bindings_path)
        for entry in load_json(batch / "selection.json"):
            key = entry["key"]
            if key not in bindings:
                continue
            path = resolve_under(guide, f'images/{entry["folder"]}/game-portrait.png')
            if path is None:
                raise ValueError(f"Original portrait for {key} is outside the reference guide")
            digest = bindings[key]["original_sha256"].lower()
            previous = portraits.setdefault(key, (path, digest))
            if previous[1] != digest:
                raise ValueError(f"Conflicting original portraits for {key}")
    return portraits


def original_preview(portrait: OriginalPortrait) -> str:
    path, expected_hash = portrait
    if sha256_file(path) != expected_hash:
        raise ValueError(f"Original portrait {path} differs from its reference binding")
    with Image.open(path) as source:
        return preview_bytes(source.convert("RGBA"))


def gallery_card(
    mod_root: Path, before_root: Path, gpu: GpuIndex, entry: dict, decision: dict,
    original: OriginalPortrait | None = None,
) -> dict:
    paths = {kind: texture_path(mod_root, entry[kind]) for kind in KINDS}
    for kind, path in paths.items():
        if sha256_file(path) != decision["output_sha256"][kind]:
            raise ValueError(f'Packaged {kind} for {entry["key"]} differs from the accepted texture')
    with Image.open(paths["art"]) as source:
        art = source.convert("RGB")
    with Image.open(paths["plate"]) as source:
        plate = source.convert("RGB").resize(art.size, Image.Resampling.LANCZOS)
    with Image.open(paths["mask"]) as source:
        mask = source.getchannel("R") if source.mode in ("RGB", "RGBA") else source.convert("L")
        mask = mask.resize(art.size, Image.Resampling.LANCZOS)
    with Image.open(texture_path(before_root, entry["art"], gpu)) as source:
        before = source.convert("RGB")

    join = (art.height - round(art.height * entry["shift"])) / art.height
    cutout = art.copy()
    cutout.putalpha(mask)
    card = {
        "name": entry["display_name"],
        "pool": entry["key"].partition("|")[0].removesuffix(".pack").replace("_", " ").title(),
        "rank": entry["rank"],
        "join": join,
        "art": preview_bytes(art),
        "before": preview_bytes(before),
        "plate": preview_bytes(plate),
        "subject": preview_bytes(cutout),
    }
    if original is not None:
        card["original"] = original_preview(original)
    return card


def write_gallery(output: Path, groups: list[dict]) -> None:
    # Prevent any card display name from ending the script element.
    data = json.dumps(groups, ensure_ascii=False, separators=(",", ":")).replace("<", "\\u003c")
    html = TEMPLATE.read_text(encoding="utf-8").replace("<!-- GALLERY_DATA -->", data)
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(html, encoding="utf-8")


def export_gallery(
    output: Path, mod_root: Path, before_root: Path, batches: list[Path],
    modified_ranks: frozenset[int] = frozenset(),
    reference_batches: tuple[Path, ...] = (),
) -> int:
    issues: list[str] = []
    gpu = read_gpu_index(before_root, issues, [])
    if issues:
        raise ValueError("; ".join(issues))

    originals = original_portraits([*batches, *reference_batches])
    groups = []
    seen = set()
    marked = set()
    for batch in batches:
        decisions = load_json(batch / "review-decisions.json")
        cards = []
        for entry in load_json(batch / "selection.json"):
            key = entry["key"]
            decision = decisions.get(key, {})
            if decision.get("accepted") is not True:
                continue
            if key in seen:
                raise ValueError(f"Duplicate reviewed card {key}")
            card = gallery_card(mod_root, before_root, gpu, entry, decision, originals.get(key))
            if card["rank"] in modified_ranks:
                if card["rank"] in marked:
                    raise ValueError(f'Modified rank {card["rank"]} matches multiple reviewed cards')
                card["modified"] = True
                marked.add(card["rank"])
            cards.append(card)
            seen.add(key)
        if not cards:
            raise ValueError(f"No reviewed cards in {batch}")
        cards.sort(key=lambda card: card["rank"])
        groups.append({"label": f'Ranks {cards[0]["rank"]}–{cards[-1]["rank"]}', "cards": cards})
        print(f'{groups[-1]["label"]} | {len(cards)} cards embedded', flush=True)

    missing = modified_ranks - marked
    if missing:
        raise ValueError(f"No reviewed cards match modified ranks {sorted(missing)}")

    write_gallery(output, groups)
    return len(seen)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mod-folder", required=True, type=Path, help="Mod build containing the reviewed bands")
    parser.add_argument("--before-mod-folder", required=True, type=Path, help="Mod build before placement edits")
    parser.add_argument("--reviewed-batch", required=True, action="append", type=Path)
    parser.add_argument("--original-reference-batch", action="append", type=Path, default=[],
                        help="Use original portraits from an earlier batch's reference guide. Repeat as needed.")
    parser.add_argument("--modified-rank", action="append", type=int, default=[],
                        help="Mark a rank revised since the previous review. Repeat for each revised card.")
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    try:
        count = export_gallery(
            args.output, args.mod_folder, args.before_mod_folder, args.reviewed_batch,
            frozenset(args.modified_rank), tuple(args.original_reference_batch),
        )
    except (OSError, KeyError, ValueError) as error:
        print(f"Gallery export failed: {error}", file=sys.stderr)
        return 1
    print(f"{count} reviewed cards in {args.output}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
