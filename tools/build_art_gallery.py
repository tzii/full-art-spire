"""Export an offline gallery from packaged, reviewed placement batches.

Requires Pillow. Provide the original mod folder and one or more batch
directories containing selection.json and review-decisions.json, in display
order. The last batch opens by default.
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


def gallery_card(mod_root: Path, before_root: Path, gpu: GpuIndex, entry: dict, decision: dict) -> dict:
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
    return {
        "name": entry["display_name"],
        "pool": entry["key"].partition("|")[0].removesuffix(".pack").replace("_", " ").title(),
        "rank": entry["rank"],
        "join": join,
        "art": preview_bytes(art),
        "before": preview_bytes(before),
        "plate": preview_bytes(plate),
        "subject": preview_bytes(cutout),
    }


def export_gallery(output: Path, mod_root: Path, before_root: Path, batches: list[Path]) -> int:
    issues: list[str] = []
    gpu = read_gpu_index(before_root, issues, [])
    if issues:
        raise ValueError("; ".join(issues))

    groups = []
    seen = set()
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
            cards.append(gallery_card(mod_root, before_root, gpu, entry, decision))
            seen.add(key)
        if not cards:
            raise ValueError(f"No reviewed cards in {batch}")
        cards.sort(key=lambda card: card["rank"])
        groups.append({"label": f'Ranks {cards[0]["rank"]}–{cards[-1]["rank"]}', "cards": cards})
        print(f'{groups[-1]["label"]} | {len(cards)} cards embedded', flush=True)

    # Prevent any card display name from ending the script element.
    data = json.dumps(groups, ensure_ascii=False, separators=(",", ":")).replace("<", "\\u003c")
    html = TEMPLATE.read_text(encoding="utf-8").replace("<!-- GALLERY_DATA -->", data)
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(html, encoding="utf-8")
    return len(seen)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mod-folder", required=True, type=Path, help="Mod build containing the reviewed bands")
    parser.add_argument("--before-mod-folder", required=True, type=Path, help="Mod build before placement edits")
    parser.add_argument("--reviewed-batch", required=True, action="append", type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    try:
        count = export_gallery(args.output, args.mod_folder, args.before_mod_folder, args.reviewed_batch)
    except (OSError, KeyError, ValueError) as error:
        print(f"Gallery export failed: {error}", file=sys.stderr)
        return 1
    print(f"{count} reviewed cards in {args.output}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
