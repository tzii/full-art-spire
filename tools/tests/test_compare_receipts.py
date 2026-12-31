"""Tests for tools/compare_receipts.py. Run: python -m unittest discover -s tools/tests"""
from __future__ import annotations

import contextlib
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import compare_receipts  # noqa: E402
import package_mod  # noqa: E402
import test_package_mod  # noqa: E402
from test_package_mod import write  # noqa: E402


def receipt(version: str, files: dict[str, str], sizes: dict[str, int] | None = None) -> dict:
    data = {"version": version, "files": files}
    if sizes is not None:
        data["file_bytes"] = sizes
    return data


class CompareTests(unittest.TestCase):
    def setUp(self) -> None:
        self._temp = tempfile.TemporaryDirectory(prefix="fas-compare-")
        self.root = Path(self._temp.name)

    def tearDown(self) -> None:
        self._temp.cleanup()

    def run_main(self, *argv: str) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            status = compare_receipts.main(list(argv))
        return status, out.getvalue(), err.getvalue()

    def save(self, name: str, data: dict) -> Path:
        path = self.root / name / "package-receipt.json"
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(data), encoding="utf-8")
        return path

    def test_sorts_files_and_counts_only_what_players_download(self) -> None:
        old = receipt("1.0.0", {"full_art_spire.dll": "a", "art/x.png": "1", "art/gone.png": "2", "CHANGELOG.md": "c"})
        new = receipt("1.1.0", {"full_art_spire.dll": "B", "art/x.png": "1", "art/new.png": "3", "CHANGELOG.md": "d"},
                      {"full_art_spire.dll": 300_000, "art/x.png": 9_000_000, "art/new.png": 2_000_000,
                       "CHANGELOG.md": 40_000})
        result = compare_receipts.compare(old, new)
        self.assertEqual(["art/x.png"], result.unchanged)
        self.assertEqual(["CHANGELOG.md", "full_art_spire.dll"], result.changed)
        self.assertEqual(["art/new.png"], result.added)
        self.assertEqual(["art/gone.png"], result.removed)
        self.assertEqual(2_340_000, result.update_bytes, "unchanged and removed files are not downloaded")
        self.assertEqual(["art/new.png", "art/gone.png"], result.art_paths)
        text = compare_receipts.report(result)
        self.assertIn("1.0.0 -> 1.1.0: 1 file unchanged, 2 changed, 1 added, 1 removed", text)
        self.assertIn("art/: 0 changed, 1 added, 1 removed (2.0 MB to send)", text)
        self.assertIn("artwork differs in 2 files", text)

    def test_hash_case_does_not_count_as_a_change(self) -> None:
        result = compare_receipts.compare(receipt("1", {"a.dll": "ABCD"}), receipt("2", {"a.dll": "abcd"}, {}))
        self.assertEqual(["a.dll"], result.unchanged)

    def test_sizes_fall_back_to_the_mod_folder(self) -> None:
        old = self.save("old", receipt("1.0.0", {"full_art_spire.dll": "a"}))
        new = self.save("new", receipt("1.1.0", {"full_art_spire.dll": "b", "shaders/x.gdshader": "s"}))
        write(new.parent / "full_art_spire" / "full_art_spire.dll", b"x" * 1234)
        status, out, _ = self.run_main(str(old), str(new))
        self.assertEqual(0, status)
        self.assertIn("download 2 files: 1.2 kB in those of known size, plus 1 of unknown size", out,
                      "the shader is not in the folder")
        self.assertNotIn("at most", out, "an unknown size is never reported as a bound")
        self.assertNotIn("artwork", out)
        status, _, err = self.run_main(str(old), str(new), "--max-update-bytes", "1000000")
        self.assertEqual(1, status, "a size limit cannot pass with sizes missing")
        self.assertIn("no known size", err)

    def test_receipt_paths_stay_inside_the_mod_folder(self) -> None:
        outside = write(self.root / "secret.bin", b"x" * 5000)
        folder = self.root / "new" / "full_art_spire"
        write(folder / "ok.dll", b"x" * 10)
        new = receipt("1.1.0", {"ok.dll": "b", "../secret.bin": "s", str(outside): "s", "C:/x.bin": "s"})
        result = compare_receipts.compare(receipt("1.0.0", {}), new, folder)
        self.assertEqual({"ok.dll": 10}, result.sizes)
        self.assertEqual(3, len(result.missing_sizes))

    def test_limit_and_listing(self) -> None:
        old = self.save("old", receipt("1.0.0", {"gpu/a.dds": "1"}))
        new = self.save("new", receipt("1.1.0", {"gpu/a.dds": "2"}, {"gpu/a.dds": 5_000_000}))
        status, out, err = self.run_main(str(old), str(new), "--max-update-bytes", "1000000", "--list")
        self.assertEqual(1, status)
        self.assertIn("changed gpu/a.dds", out)
        self.assertIn("over --max-update-bytes", err)
        self.assertEqual(0, self.run_main(str(old), str(new), "--max-update-bytes", "5000000")[0])

    def test_rejects_files_that_are_not_receipts(self) -> None:
        good = self.save("good", receipt("1", {}))
        bad = self.root / "bad.json"
        bad.write_text('{"version": "1"}', encoding="utf-8")
        self.assertEqual(2, self.run_main(str(bad), str(good))[0])
        self.assertEqual(2, self.run_main(str(self.root / "missing.json"), str(good))[0])


class PackagedUpdateTests(unittest.TestCase):
    """Two real packages of the same art: only runtime files may differ."""

    # Borrow the fixtures without importing PackageTests here (discovery would run it twice).
    setUp = test_package_mod.PackageTests.setUp
    tearDown = test_package_mod.PackageTests.tearDown
    mod_source = test_package_mod.PackageTests.mod_source

    def main(self, *argv: str) -> tuple[int, str]:
        out = io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(io.StringIO()):
            status = package_mod.main(["--dll", str(self.dll), *argv])
        return status, out.getvalue()

    def test_runtime_update_reuses_every_art_file(self) -> None:
        source = self.mod_source()
        first = package_mod.assemble([source], self.dll, "1.0.0", self.root / "v1", False)
        self.dll.write_bytes(b"MZ newer runtime")
        second = package_mod.assemble([source], self.dll, "1.1.0", self.root / "v2", False)
        result = compare_receipts.compare(first, second)
        self.assertEqual(["full_art_spire.dll", "full_art_spire.json"], result.changed)
        self.assertEqual([], result.added + result.removed + result.art_paths)
        self.assertEqual(second["file_bytes"]["full_art_spire.dll"] + second["file_bytes"]["full_art_spire.json"],
                         result.update_bytes)

    def test_package_mod_reports_the_comparison(self) -> None:
        source = self.mod_source()
        self.assertEqual(0, self.main("--pack-source", str(source), "--version", "1.0.0", "--output", str(self.root / "v1"))[0])
        write(source / "art" / "strike.png", b"repainted strike")
        status, out = self.main("--pack-source", str(source), "--version", "1.1.0", "--output", str(self.root / "v2"),
                                "--compare-receipt", str(self.root / "v1" / "package-receipt.json"))
        self.assertEqual(0, status)
        self.assertIn("1.0.0 -> 1.1.0", out)
        self.assertIn("art/: 1 changed", out)
        self.assertIn("artwork differs in 1 file", out)
        old = str(self.root / "v1" / "package-receipt.json")
        status, _ = self.main("--pack-source", str(source), "--version", "1.1.0", "--output", str(self.root / "v3"),
                              "--compare-receipt", old, "--max-update-bytes", "10")
        self.assertEqual(1, status, "an update over the limit fails the packaging run")
        self.assertFalse((self.root / "v3").exists())
        status, _ = self.main("--pack-source", str(source), "--version", "1.1.0", "--output", str(self.root / "v4"),
                              "--compare-receipt", old, "--max-update-bytes", "10000000")
        self.assertEqual(0, status)

    def test_size_limit_needs_an_old_receipt(self) -> None:
        with self.assertRaises(SystemExit), contextlib.redirect_stderr(io.StringIO()):
            package_mod.main(["--pack-source", "x", "--output", str(self.root / "v2"), "--max-update-bytes", "1"])

    def test_package_mod_checks_the_old_receipt_first(self) -> None:
        status, _ = self.main("--pack-source", str(self.mod_source()), "--output", str(self.root / "v2"),
                              "--compare-receipt", str(self.root / "missing.json"))
        self.assertEqual(1, status)
        self.assertFalse((self.root / "v2").exists(), "nothing is packaged when the old receipt is unreadable")


if __name__ == "__main__":
    unittest.main()
