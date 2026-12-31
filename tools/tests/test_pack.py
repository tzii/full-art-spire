"""Standalone author workflow, entirely in temporary directories."""
from __future__ import annotations

import contextlib
import hashlib
import io
import json
import os
import struct
import subprocess
import sys
import tempfile
import unittest
import zipfile
import zlib
from pathlib import Path
from unittest.mock import patch

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS))
sys.path.insert(0, str(TOOLS / "tests"))
import pack  # noqa: E402
import validate_pack  # noqa: E402
from test_validate_pack import WHIP, dds, write, write_json  # noqa: E402

PACK_ID = "example.lantern"
ART = "art/card.png"


def png() -> bytes:
    """A synthetic 64x96 portrait, independent of Pillow and the game."""
    def chunk(kind: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    header = struct.pack(">IIBBBBB", 64, 96, 8, 2, 0, 0, 0)
    pixels = (b"\0" + b"\x18\x83\xaa" * 64) * 96
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header)
            + chunk(b"IDAT", zlib.compress(pixels)) + chunk(b"IEND", b""))


class AuthorTests(unittest.TestCase):
    def setUp(self) -> None:
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.source = self.root / "author project"
        self.output = self.root / "out"
        self.manifest = self.source / "pack.json"
        self.zip = self.output / f"{PACK_ID}.zip"
        self.init_args = ["init", str(self.source), "--id", PACK_ID, "--model", WHIP,
                          "--name", "Lanterne", "--author", "André"]
        self.build_args = ["build", str(self.source), "--output", str(self.output)]

    def cli(self, *args: str, error: str | None = None) -> None:
        log = io.StringIO()
        with contextlib.redirect_stderr(log), contextlib.redirect_stdout(log):
            result = pack.main(list(args))
        self.assertEqual(result, int(error is not None), log.getvalue())
        if error:
            self.assertIn(error, log.getvalue())

    def populate(self) -> dict:
        self.cli(*self.init_args)
        write(self.source / ART, png())
        return json.loads(self.manifest.read_text(encoding="utf-8"))

    def reject(self, reason: str) -> None:
        self.cli("validate", str(self.source), error=reason)
        self.cli(*self.build_args, error=reason)
        self.assertFalse(self.output.exists())

    def gpu(self, payload: bytes, **overrides) -> None:
        target = "gpu/card.dds"
        write(self.source / target, payload)
        row = dict(source=ART, path=target, format="BC1_UNORM", width=4, height=6,
                   sha256=hashlib.sha256(payload).hexdigest(), source_sha256=hashlib.sha256(png()).hexdigest())
        row.update(overrides)
        write_json(self.source / "gpu-textures.audit", {"schema_version": 2, "textures": [row]})

    def test_clean_machine_player_install(self) -> None:
        def run(script: str, *args: str) -> None:
            result = subprocess.run([sys.executable, "-X", "utf8", "-S", str(TOOLS / script), *args],
                                    cwd=self.root, capture_output=True, encoding="utf-8")
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

        run("pack.py", *self.init_args)
        self.assertEqual([], list((self.source / "art").iterdir()))
        self.reject("file missing")
        write(self.source / ART, png())
        for stray in ("FullArtSpire.dll", "bin/Debug/game.pdb", ".env", "art/sketch.png",
                      "notes.txt", "old.zip", "layers/unused.dds"):
            write(self.source / stray, "unrelated")
        run("pack.py", "validate", str(self.source))
        run("pack.py", *self.build_args)
        self.assertEqual({PACK_ID, self.zip.name}, {p.name for p in self.output.iterdir()})
        with zipfile.ZipFile(self.zip) as archive:
            self.assertEqual([f"{PACK_ID}/{ART}", f"{PACK_ID}/pack.json"], archive.namelist())
            self.assertIsNone(archive.testzip())
            player = self.root / "user" / "full_art_spire" / "packs"
            archive.extractall(player)
        for folder in (player / PACK_ID, self.output / PACK_ID):
            run("validate_pack.py", "--pack", str(folder))
            self.assertEqual(png(), (folder / ART).read_bytes())
            self.assertEqual(self.manifest.read_bytes(), (folder / "pack.json").read_bytes())
        os.utime(self.source / ART, (1000, 1000))
        other = self.root / "other"
        run("pack.py", "build", str(self.source), "--output", str(other))
        self.assertEqual(self.zip.read_bytes(), (other / self.zip.name).read_bytes())

    def test_scaffold_matches_schema(self) -> None:
        data = self.populate()
        schema = json.loads(pack.SCHEMA.read_text(encoding="utf-8"))
        self.assertEqual(data["$schema"], schema["$id"])
        self.assertEqual(data["authors"], ["André"])
        self.assertIn("Mega Crit", data["credits"])
        self.assertEqual(data["cards"], [{"runtime_model": WHIP, "art": ART}])
        self.assertEqual([], validate_pack.validate_v2_pack(self.source).warnings)
        try:
            import jsonschema
        except ImportError:
            self.skipTest("jsonschema is not installed")
        jsonschema.Draft202012Validator(schema).validate(data)

    def test_bad_init_does_not_create_a_folder(self) -> None:
        for bad in ("upper.Case", "../bad", "nonamespace", "con.foo", "a." + "b" * 127):
            self.cli("init", str(self.source), "--id", bad, "--model", WHIP, error="pack id")
        for model in ("", "KiWhip", "A..B", "A.B C", "A./C"):
            self.cli("init", str(self.source), "--id", PACK_ID, "--model", model, error="runtime_model")
        self.assertFalse(self.source.exists())

    def test_no_overwrites_or_partial_output(self) -> None:
        self.populate()
        self.cli(*self.init_args, error="already exists")
        self.cli("build", str(self.source), "--output", str(self.source / "out"), error="outside")
        self.cli("build", str(self.source), "--output", str(self.root / "steamapps/pack"), error="game install")
        with patch.object(pack.package_mod, "zip_folder", side_effect=OSError("disk full")):
            self.cli(*self.build_args, error="disk full")
        self.assertEqual([self.source], list(self.root.iterdir()))
        self.cli(*self.build_args)
        before = self.zip.read_bytes()
        self.cli(*self.build_args, error="already exists")
        self.assertEqual(before, self.zip.read_bytes())
        self.assertEqual(png(), (self.source / ART).read_bytes())

    def test_bad_manifest_and_duplicate_identities(self) -> None:
        data = self.populate()
        card = data["cards"][0]
        for fields, reason in [
            ({"id": "../unsafe"}, "id must"),
            ({"format_version": 1}, "format_version"),
            ({"priority": True}, "priority"),
            ({"cards": []}, "at least one card"),
            ({"cards": [card, {**card, "runtime_model": WHIP.lower()}]}, "listed twice"),
            ({"cards": [{**card, "runtime_model": "KiWhip"}]}, "runtime_model"),
            ({"cards": [{**card, "Effects": {"mask": "../outside.png"}}]}, "lowercase field"),
            ({"ID": "other.pack"}, "duplicate field"),
        ]:
            with self.subTest(fields=fields):
                write_json(self.manifest, {**data, **fields})
                self.reject(reason)
        write(self.manifest, '{"id":"other.pack",' + json.dumps(data)[1:])
        self.reject("duplicate field")
        write(self.manifest, "{")
        self.reject("cannot be read")
        write_json(self.manifest, data)
        write_json(self.source / "another/pack.json", data)
        self.reject("single pack")

    def test_multiple_models_can_share_one_image(self) -> None:
        data = self.populate()
        data["cards"].append({"runtime_model": "Mod.Cards.Outer+Inner", "art": ART})
        write_json(self.manifest, data)
        self.cli(*self.build_args)
        with zipfile.ZipFile(self.zip) as archive:
            self.assertEqual(len(archive.namelist()), 2)
        self.assertEqual(validate_pack.validate_v2_pack(self.output / PACK_ID).cards, 2)

    def test_paths_and_optional_layers(self) -> None:
        data = self.populate()
        card = data["cards"][0]
        for path in ("../outside.png", "/outside.png", "C:/outside.png", "art/../card.png", r"art\card.png"):
            card["art"] = path
            write_json(self.manifest, data)
            self.reject("art must")
        card["art"] = "art/Card.png"
        write_json(self.manifest, data)
        self.reject("letter case")
        card["art"] = ART
        card["layers"] = {"background": "layers/background.png", "foreground": ART}
        card["effects"] = {"surface": "foil", "permission_mask": "../mask.png"}
        write(self.source / "layers/background.png", png())
        write_json(self.manifest, data)
        self.reject("permission_mask")
        card["effects"]["permission_mask"] = "effects/mask.png"
        write_json(self.manifest, data)
        write(self.source / "effects/mask.png", b"not an image")
        self.reject("expected a PNG")
        write(self.source / "effects/mask.png", png())
        self.cli(*self.build_args)
        with zipfile.ZipFile(self.zip) as archive:
            self.assertEqual(sorted(f"{PACK_ID}/{path}" for path in
                                    (ART, "pack.json", "layers/background.png", "effects/mask.png")),
                             archive.namelist())

    def test_link_escape_rejected_before_validation(self) -> None:
        self.populate()
        outside = self.root / "outside"
        art = self.source / "art"
        art.rename(outside)
        try:
            art.symlink_to(outside, target_is_directory=True)
        except OSError as error:
            if getattr(error, "winerror", None) != 1314:
                raise
            # Windows without the symlink privilege still permits directory junctions.
            subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
                            "New-Item -ItemType Junction -Path $env:LINK -Target $env:TARGET -ErrorAction Stop"],
                           env={**os.environ, "LINK": str(art), "TARGET": str(outside)}, check=True,
                           capture_output=True)
        with patch.object(validate_pack, "validate_v2_pack", side_effect=AssertionError("read outside pack")):
            self.reject("links are not allowed")

    def test_gpu_only_art_round_trip(self) -> None:
        self.populate()
        (self.source / ART).unlink()
        self.gpu(dds())
        self.cli(*self.build_args)
        with zipfile.ZipFile(self.zip) as archive:
            self.assertEqual([f"{PACK_ID}/{name}" for name in ("gpu-textures.audit", "gpu/card.dds", "pack.json")],
                             archive.namelist())
            archive.extractall(self.root / "packs")
        report = validate_pack.validate_v2_pack(self.root / "packs" / PACK_ID)
        self.assertEqual([], report.issues + report.warnings)
        self.assertEqual(1, report.gpu_only_art)

    def test_malformed_dds_fails_even_with_png_fallback(self) -> None:
        self.populate()
        for payload, reason in ((b"invalid", "not a DDS"), (dds()[:-1], "mip payload length"),
                                (dds(mipmaps=2), "incomplete or invalid mip chain")):
            self.gpu(payload)
            self.assertFalse(validate_pack.validate_v2_pack(self.source).issues)
            self.reject(reason)
        self.gpu(dds(), sha256="0" * 64)
        self.reject("does not match its sha256")
        self.gpu(dds(), source_sha256="0" * 64)
        self.reject("made from a different")
        self.gpu(dds(), path="../hidden.dds")
        self.reject("segments")
        self.gpu(dds(), format=[])
        self.reject("format")
        self.gpu(dds(), source="art/unrelated.png")
        self.reject("not referenced")
        self.gpu(dds())
        self.cli(*self.build_args)
        with zipfile.ZipFile(self.zip) as archive:
            self.assertEqual(archive.read(f"{PACK_ID}/{ART}"), png())
            self.assertEqual(archive.read(f"{PACK_ID}/gpu/card.dds"), dds())

    def test_changed_dds_during_copy_leaves_no_output(self) -> None:
        self.populate()
        self.gpu(dds())
        copy = pack.shutil.copyfile

        def copy_with_change(source: Path, target: Path) -> None:
            copy(source, target)
            if target.suffix == ".dds":
                target.write_bytes(dds()[:-1])

        with patch.object(pack.shutil, "copyfile", side_effect=copy_with_change):
            self.cli(*self.build_args, error="does not match its sha256")
        self.assertFalse(self.output.exists())


if __name__ == "__main__":
    unittest.main()
