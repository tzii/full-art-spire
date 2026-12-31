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


def chunk(kind: bytes, data: bytes) -> bytes:
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


def png(width: int = 64, height: int = 96, *, cutout: bool = False) -> bytes:
    """A synthetic portrait, independent of Pillow and the game."""
    header = struct.pack(">IIBBBBB", width, height, 8, 6 if cutout else 2, 0, 0, 0)
    if cutout:
        pixels = (b"\0" + b"\x18\x83\xaa\xff" * (width - 1) + bytes(4)) * height
    else:
        pixels = (b"\0" + b"\x18\x83\xaa" * width) * height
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
            self.assertEqual(PACK_ID, pack.package_mod.collect_source(folder)[0].pack_id)
            self.assertEqual(png(), (folder / ART).read_bytes())
            self.assertEqual(self.manifest.read_bytes(), (folder / "pack.json").read_bytes())
        os.utime(self.source / ART, (1000, 1000))
        other = self.root / "other"
        run("pack.py", "build", str(self.source), "--output", str(other))
        self.assertEqual(self.zip.read_bytes(), (other / self.zip.name).read_bytes())

    def test_pack_suffix_directory_is_not_a_legacy_file(self) -> None:
        data = self.populate()
        data["id"] = "example.pack"
        write_json(self.manifest, data)
        self.cli(*self.build_args)
        mod = self.root / "mod"
        with zipfile.ZipFile(self.output / "example.pack.zip") as archive:
            archive.extractall(mod / "packs")
        reports, issues, _ = validate_pack.validate_mod_folder(mod, None, False, False)
        self.assertEqual([], issues)
        self.assertEqual(["v2"], [report.kind for report in reports])
        self.assertEqual(["v2"], [entry.kind for entry in pack.package_mod.collect_source(mod)])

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

    def test_scaffolding_does_not_replace_a_manifest_that_appears_during_init(self) -> None:
        mkdir = Path.mkdir

        def create_manifest(directory, *args, **kwargs):
            mkdir(directory, *args, **kwargs)
            if directory == self.source / "art":
                self.manifest.write_bytes(b"author's work")

        with patch.object(Path, "mkdir", create_manifest):
            self.cli(*self.init_args, error="pack.json")
        self.assertEqual(self.manifest.read_bytes(), b"author's work")

    @unittest.skipIf(os.name == "nt", "requires case-sensitive source directories")
    def test_file_cannot_double_as_directory_on_windows(self) -> None:
        data = self.populate()
        nested = "ART/Card.PNG/layer.png"
        data["cards"].append({"runtime_model": "Other.Example", "art": nested})
        write_json(self.manifest, data)
        if (self.source / "ART/Card.PNG").exists():
            self.skipTest("requires a case-sensitive file system")
        write(self.source / nested, png())
        self.reject("collide")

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

    def test_informational_keys_keep_their_case_only_outside_runtime_fields(self) -> None:
        data = self.populate()
        data["requires"] = [None, {"mod": "sample", "reviewedBy": "artist"}]
        card = data["cards"][0]
        card["layer_audit"] = {"reviewedBy": "artist", "Layers": {"Foreground": "notes"}}
        write_json(self.manifest, data)
        self.cli("validate", str(self.source))
        card["effects"] = {"Permission_Mask": "unexpected.png"}
        write_json(self.manifest, data)
        self.reject("lowercase field")
        card["effects"] = {"audit": {"reviewedBy": "artist", "ReviewedBy": "other"}}
        write_json(self.manifest, data)
        self.reject("duplicate field")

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
        self.reject("unmasked foreground")
        write(self.source / ART, png(cutout=True))
        self.cli(*self.build_args)
        with zipfile.ZipFile(self.zip) as archive:
            self.assertEqual(sorted(f"{PACK_ID}/{path}" for path in
                                    (ART, "pack.json", "layers/background.png", "effects/mask.png")),
                             archive.namelist())

    def test_bad_png_payloads_are_never_published(self) -> None:
        self.populate()
        good = png()
        header = good[:33]
        end = chunk(b"IEND", b"")
        for reason, bad in [
            ("truncated IHDR", good[:17]),
            ("corrupt checksum", good[:46] + bytes([good[46] ^ 1]) + good[47:]),
            ("truncated IEND", good[:-2]),
            ("invalid deflate", header + chunk(b"IDAT", b"not compressed") + end),
            ("missing scanlines", header + chunk(b"IDAT", zlib.compress(bytes(193))) + end),
            ("invalid filter", header + chunk(b"IDAT", zlib.compress((b"\x05" + bytes(192)) * 96)) + end),
        ]:
            with self.subTest(reason=reason):
                write(self.source / ART, bad)
                self.reject("expected a PNG")

    def test_interlaced_indexed_png_with_split_image_data(self) -> None:
        self.populate()
        # A 64x96 one-bit image. Each Adam7 pass pads the end of each row.
        passes = [(8, 12), (8, 12), (16, 12), (16, 24), (32, 24), (32, 48), (64, 48)]
        compressed = zlib.compress(b"".join(bytes((w // 8 + 1) * h) for w, h in passes))
        payload = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 64, 96, 1, 3, 0, 0, 1))
                   + chunk(b"PLTE", b"\x01\x02\x03\x04\x05\x06") + chunk(b"tRNS", bytes([255, 0]))
                   + chunk(b"IDAT", compressed[:7]) + chunk(b"IDAT", compressed[7:]) + chunk(b"IEND", b""))
        write(self.source / ART, payload)
        self.cli(*self.build_args)
        self.assertEqual(payload, (self.output / PACK_ID / ART).read_bytes())

    def test_large_png_crosses_inflater_buffer_boundaries(self) -> None:
        self.populate()
        write(self.source / ART, png(512, 768))
        self.cli(*self.build_args)

    def test_layer_dimensions_must_match_the_runtime(self) -> None:
        data = self.populate()
        layers = {"background": "layers/back.png", "foreground": ART, "foreground_mask": "layers/mask.png"}
        data["cards"][0]["layers"] = layers
        write_json(self.manifest, data)
        write(self.source / layers["background"], png(128, 192))
        write(self.source / layers["foreground_mask"], png())
        self.reject("dimensions")
        layers["registration"] = dict(mode="normalized_source_uv", source_dimensions=[64, 96],
                                      mask_dimensions=[64, 96], background_dimensions=[64, 96])
        write_json(self.manifest, data)
        self.reject("dimensions")

    def test_alpha_mask_needs_a_transparency_channel(self) -> None:
        data = self.populate()
        layers = {"background": "layers/back.png", "foreground": ART,
                  "foreground_mask": "layers/mask.png", "foreground_mask_channel": "alpha"}
        data["cards"][0]["layers"] = layers
        write_json(self.manifest, data)
        write(self.source / layers["background"], png())
        write(self.source / layers["foreground_mask"], png())
        self.reject("alpha mask")
        write(self.source / layers["foreground_mask"], png(cutout=True))
        self.cli(*self.build_args)

    def test_dds_only_sources_still_need_portable_paths(self) -> None:
        data = self.populate()
        data["cards"][0]["art"] = "art/con.png"
        write_json(self.manifest, data)
        self.gpu(dds(), source="art/con.png")
        self.reject("unsafe path")

    def link_directory(self, art: Path, outside: Path) -> None:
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

    def test_link_escape_rejected_before_validation(self) -> None:
        self.populate()
        outside = self.root / "outside"
        art = self.source / "art"
        art.rename(outside)
        self.link_directory(art, outside)
        with patch.object(validate_pack, "validate_v2_pack", side_effect=AssertionError("read outside pack")):
            self.reject("links are not allowed")

    def assemble_mod(self, *, hardlink: bool = False) -> dict:
        dll = self.root / "FullArtSpire.dll"
        write(dll, b"MZ test runtime")
        return pack.package_mod.assemble([self.source], dll, None, self.output, hardlink)

    def populate_mod_source(self) -> None:
        self.source = self.root / PACK_ID
        self.manifest = self.source / "pack.json"
        self.init_args[1] = str(self.source)
        self.populate()

    def test_mod_assembly_rejects_redirected_v2_art_and_private_files(self) -> None:
        self.populate_mod_source()
        outside = self.root / "outside"
        art = self.source / "art"
        art.rename(outside)
        write(outside / "private.txt", "do not ship")
        self.link_directory(art, outside)
        with self.assertRaisesRegex(pack.package_mod.PackageError, "links are not allowed"):
            self.assemble_mod()
        self.assertFalse(self.output.exists())

    def test_mod_assembly_checks_png_and_preserves_only_pack_files_and_docs(self) -> None:
        self.populate_mod_source()
        write(self.source / ART, png()[:-3])
        with self.assertRaisesRegex(pack.package_mod.PackageError, "expected a PNG"):
            self.assemble_mod()
        self.assertFalse(self.output.exists())
        write(self.source / ART, png())
        for path in ["LICENSE", "README.md", "docs/install.txt", "art/private.txt", "notes.txt", "unused.png"]:
            write(self.source / path, "test")
        receipt = self.assemble_mod(hardlink=True)
        prefix = f"packs/{PACK_ID}/"
        self.assertEqual({name.removeprefix(prefix) for name in receipt["files"] if name.startswith(prefix)},
                         {"pack.json", ART, "README.md", "LICENSE", "docs/install.txt"})

    def test_mod_keeps_qualified_documentation_and_reports_omissions(self) -> None:
        self.populate_mod_source()
        docs = ["LICENSE-MIT", "LICENSE-CC-BY-4.0.txt", "LICENSE-Apache-2.0", "README.fr.md", "docs/License.markdown"]
        for path in [*docs, "docs/manual.unsupported", "README.pdf"]:
            write(self.source / path, "author documentation")
        warnings = io.StringIO()
        with contextlib.redirect_stderr(warnings):
            receipt = self.assemble_mod()
        for path in docs:
            self.assertIn(f"packs/{PACK_ID}/{path}", receipt["files"])
        for path in ("docs/manual.unsupported", "README.pdf"):
            self.assertNotIn(f"packs/{PACK_ID}/{path}", receipt["files"])
            self.assertIn(path, warnings.getvalue())

    def test_mod_never_ships_hidden_documentation_paths(self) -> None:
        self.populate_mod_source()
        hidden = ["docs/.env", "docs/.private/license.txt", "docs/en/.draft.md"]
        for path in hidden:
            write(self.source / path, "private data")
        receipt = self.assemble_mod()
        for path in hidden:
            self.assertNotIn(f"packs/{PACK_ID}/{path}", receipt["files"])

    def test_mod_assembly_rechecks_sources_after_collection(self) -> None:
        self.populate_mod_source()
        outside = self.root / "outside"
        write(outside / "card.png", png(128, 192))
        collect = pack.package_mod.collect_source

        def redirected(folder):
            result = collect(folder)
            art = self.source / "art"
            art.rename(self.root / "old")
            self.link_directory(art, outside)
            return result

        with patch.object(pack.package_mod, "collect_source", side_effect=redirected):
            with self.assertRaisesRegex(pack.package_mod.PackageError, "outside"):
                self.assemble_mod(hardlink=True)
        self.assertFalse(self.output.exists())

    def test_redirected_source_after_validation_is_not_copied(self) -> None:
        self.populate()
        outside = self.root / "outside"
        write(outside / "card.png", png(128, 192))
        check = pack.checked_pack

        def redirect_after_check(folder: Path, *, quiet=False):
            result = check(folder, quiet=quiet)
            if folder == self.source:
                art = self.source / "art"
                art.rename(self.source / "old")
                self.link_directory(art, outside)
            return result

        with patch.object(pack, "checked_pack", side_effect=redirect_after_check):
            self.cli(*self.build_args, error="outside")
        self.assertFalse(self.output.exists())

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
        copy = pack.copy_asset

        def copy_with_change(source: Path, target: Path) -> None:
            copy(source, target)
            if target.suffix == ".dds":
                target.write_bytes(dds()[:-1])

        with patch.object(pack, "copy_asset", side_effect=copy_with_change):
            self.cli(*self.build_args, error="does not match its sha256")
        self.assertFalse(self.output.exists())


if __name__ == "__main__":
    unittest.main()
