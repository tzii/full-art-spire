# Release checklist

How a Full Art Spire release is assembled and checked. Artwork comes from the
art repository; this repository adds the runtime and assembles the mod folder.

## 1. Inputs

- **Runtime:** a clean, committed `main` (the receipt records the commit and
  warns about uncommitted changes).
- **Packs:** one or more pack sources built by the art repository: mod-shaped
  folders (`packs/*.pack` with `art/`, `layers/`, `effects/`, `gpu/` and
  `gpu-textures.audit`) or v2 pack folders (`pack.json`). A mod folder the art
  repository's packs were installed into works too. For packs of another
  mod's characters, that mod author's written permission.
  V2 packs use the same path and image checks as `tools/pack.py`. Keep author
  documentation in `docs/` or in root files such as `README.fr.md`, `LICENSE-MIT`
  and `CREDITS.txt`. The mod includes these documents alongside the manifest,
  referenced assets and GPU audit. Hidden documentation paths are excluded.
  Check the packaging warnings for other omitted documents.
  The output folder appears only after all requested packaging steps succeed.
  A failed build can be retried at the same path.
- **Versions:** set `version` in `mod/full_art_spire.json` and add the
  `CHANGELOG.md` entry; its bullets become the Workshop change note.
  `min_game_version` and the BaseLib `min_version` must match what was tested,
  and the BaseLib package version in `src/FullArtSpire/FullArtSpire.csproj`
  must equal that `min_version`.
- **Store text:** card counts, game versions and features in
  `mod/full_art_spire.json` (shown in game), `store/workshop-description.bbcode`,
  `store/workshop-description.schinese.bbcode` and
  `store/nexus-description.bbcode` match the release.

## 2. Build and test

```bash
dotnet build src/FullArtSpire -c Release
dotnet run --project src/FullArtSpire.Tests
python -m unittest discover -s tools/tests
```

Optionally check real packs with the runtime's own discovery:
`FULL_ART_SPIRE_TEST_MOD_FOLDER=<pack source> dotnet run --project src/FullArtSpire.Tests`.

## 3. Package

```bash
python tools/package_mod.py --build --zip --workshop --optimize-png --strip-content-credentials \
  --pack-source <pack source> [--pack-source <more>] \
  --output dist/<version>
```

- Writes `dist/<version>/full_art_spire/`, `FullArtSpire-<version>.zip` (one
  top-level `full_art_spire/` folder) and `package-receipt.json` (counts,
  runtime commit, DLL and archive hashes, every file's hash).
- `--workshop` also writes `dist/<version>/workshop/`, the workspace Mega
  Crit's uploader takes: `content/` (the mod folder's files, hard-linked),
  `workshop.json` (`store/workshop.json` plus the description from
  `store/workshop-description.bbcode` and this version's changelog as the change
  note), `image.png` (`store/workshop-image.png`, under 1 MB) and, once the item
  exists, `mod_id.txt` from `store/workshop-item-id.txt`. Without an item ID the
  upload creates a new, private item; with one it updates that item and leaves
  its visibility alone. The store inputs are checked before the build starts.
- Copies only what cards reference, hash-checks every GPU variant and merges
  the GPU indexes. A later `--pack-source` replaces an earlier one's pack of the
  same name; conflicting files fail the build.
- The DLL ships as `full_art_spire.dll` (the build output is
  `FullArtSpire.dll`), shaders under `shaders/`. There is no pack cfg.
- `--optimize-png` (needs Pillow) re-encodes every 8-bit PNG outside v2 packs
  losslessly and keeps the result only when it is smaller and decodes to the
  same pixels. Only files made of bare image data qualify: 16-bit files and
  files with colour chunks (gAMA, iCCP, sRGB, tRNS) or other metadata keep
  their bytes.
- `--strip-content-credentials` also re-encodes files whose only metadata is
  a C2PA Content Credentials manifest (`caBX`), which removes it. Most
  generated art and backgrounds carry OpenAI's; re-encoding them saves about a
  fifth of their installed size (211 MB on the QA build, 49 MB of the zip). Decided 2026-11-20 by the maintainer, on the condition
  that the README and the mod page say plainly that the art is AI-generated.
- `png-reencode.audit` maps each rewritten file to the hash it had before (and
  lists `removed_chunks`), so the art repo's recorded hashes (effect audits,
  `layer_audit`) still check out; the validator reads it, and packaging an
  optimized folder again carries it over. The art repo's own files are never
  touched, even with `--hardlink`.
- `dist/` is ignored by git. The script refuses to write into a game install.
- **Update size:** the receipt records every file's hash and size. For an
  update, add `--compare-receipt dist/<previous>/package-receipt.json` and a
  limit such as `--max-update-bytes 50000000` (the run fails above it), or run
  `python tools/compare_receipts.py <old receipt> <new receipt> --list`
  afterwards. Steam sends only files whose bytes changed, so build from the
  previous release's pack source: an update that changes only the runtime
  should list the DLL, manifest, changelog and shaders, and art folders only
  for cards whose art was revised. 1.1.0 against 1.0.0: 4 of 2288 files,
  about 0.2 MB. Hundreds of changed images mean the art was re-exported and
  every player downloads it again.

Then validate the result; warnings are worth reading, issues block the release:

```bash
python tools/validate_pack.py --mod-folder dist/<version>/full_art_spire
```

## 4. Check in the game

Done by a person on a real install. Only then may release notes claim in-game
QA.

For a placement batch, export an offline artwork gallery before checking the
game. The exporter checks the packaged textures against the accepted review
hashes. Each batch directory supplies `selection.json` and
`review-decisions.json`. Repeat `--reviewed-batch` to include multiple batches
in the same file.

```bash
python tools/build_art_gallery.py --mod-folder <reviewed mod folder> \
  --before-mod-folder <mod folder before placement edits> \
  --reviewed-batch <batch directory> --output dist/placement-gallery.html
```

Copy the HTML file to the review device and open it in a browser. It embeds all
images. The layered preview approximates depth for visual inspection.

For private review, a batch's `reference-guide` can supply original game
portraits. The exporter checks each portrait against its recorded hash before
embedding it. Open a card and select **Compare original** to see Mega Crit's
portrait alongside the updated full art. For a revised batch that uses an
earlier reference guide, pass `--original-reference-batch <earlier batch directory>`.

For a follow-up gallery, pass `--modified-rank <rank>` once per card revised
since the prior review, including edits to the mask or rear plate. Select
**Order → Modified first** to bring those cards to the front of the current
batch, pool, and search results. Select **All batches** to review across batches.

### Placement and parallax review

- Start with Mega Crit's original in-game portrait. Identify the main subject
  or action and its important details before choosing a placement shift.
- Check the composition with the full card UI. Keep the focal subject readable
  above the text and away from the top crop. Reduce or skip the planned shift
  when it would hide a key detail or weaken the composition.
- Put the focal subject on the foreground parallax layer when the illustration
  supports it. A large shape near the viewer can stay on the rear layer when
  it frames the subject. On Deathbringer, isolate the Necrobinder and scythe
  and keep the surrounding monsters on the rear plate.
- Inspect the layered composite at rest and in motion. At the paint join,
  follow limb articulation and character overlaps from the source portrait.
  Check for seams, clipped silhouettes, and duplicate shapes on the rear plate.

### In-game checks

1. Back up `mods/`. Copy `full_art_spire/` in; BaseLib must be installed.
2. **With the old mod still installed:** the main menu shows the Full Art
   Spire warning, cards look as with 0.3.x, and there is no Full Art Spire
   settings page.
3. **Old mod removed:** settings carried over (compare a changed slider),
   packs switched off in the old cfg are off, and the log lists every pack.
4. **Card packs section:** every pack has a switch. Switching one off removes
   its art at once, including from cards already on screen (open a run's deck
   view or the Compendium behind the settings); switching it on brings the art
   back. Restore defaults switches all on. After a restart the choice holds.
   Toggle **Enable full art** off and on with an individual pack disabled:
   all cards revert while off, and the previous pack choices return when on.
   **Individual cards:** open a pack's list (it fills at once, names match the
   game's language), switch a card off with it on screen and back on: only that
   card changes. Restore defaults switches it on; the choice survives a restart.
   With another mod that changes one card's art, switching that card off shows
   the other mod's art. Collapse a group while the pointer is over its rows: no
   hover tip stays on screen.
5. Compendium and a run: full art, depth, finishes and Reduced Motion on a
   sample of every pool. Unknown cards show blurred art, not flat blocks. Inspect a card and hold V to check the art is unobstructed;
   release V, switch cards and close inspection to check restoration. Compare
   upgraded and ordinary cards with the upgrade finish boost on and off.
   With Depth Layers on, move the pointer to each corner of an inspected card:
   no gray line or darker band shows just inside the frame (compare with
   Depth Layers off). With Depth Layers off, inspect a real Ancient card: it
   shows its full art. The log has no "showed the standard frame" line.
6. **Card frame & hand layout:**
   - Switch **Classic title banner** on and off with the Compendium and a combat
     hand open: mapped cards swap between the Ancient flame banner and the
     rarity-tinted classic banner (with matching type plaque) at once; real
     Ancient, locked, not-seen and unmapped cards stay unchanged; Restore
     defaults switches it off. Verify title alignment and draw order against the
     Ancient border.
   - Set **Raise hand** (e.g. 60–100 px) in combat: resting cards rise while
     hovered and dragged cards keep a clear lift; drag to 0 and test **Restore
     defaults** (including after restarting with a saved non-zero value) to
     confirm resting cards drop back immediately.
7. **Settings language:** with the game in English, switch **Language · 语言**
   to 简体中文 and back. The page rebuilds at once: labels, group titles,
   dropdown entries, hover tips, pack names and the Clean Art (V) toggle change,
   Chinese characters render in labels and hover tips (no boxes), and the other
   settings keep their
   values. Restore defaults keeps the language. Set the game to 简体中文 with
   the row on Game language: the page is Chinese.
8. With a pack from another mod or the player folder (when one exists): it
   loads, and its overrides appear in the log.
9. **From the Workshop** (after the private upload in step 5):
   - Clean start: remove `full_art_spire/` and BaseLib from `mods/` and
     unsubscribe from both, then subscribe to the item alone. Steam must offer
     BaseLib as a required item. The mod loads from the Workshop folder (its
     log path) and steps 3 to 7 still hold.
   - Update: change a few settings (a slider, a pack switch, the language),
     publish the next build to the item, let Steam update it and restart. The
     settings are unchanged (they live in the game's user data, under
     `mod_configs/`, not in the mod folder).
   - Update size: Steam's Downloads page shows about what
     `compare_receipts.py` reported (section 3), not the full mod.

## 5. Publish

The Workshop item goes up first, private, so step 4.9 can run on it before
anything is public.

**Steam Workshop**

1. Get `ModUploader-win-x64.zip` from
   [megacrit/sts2-mod-uploader](https://github.com/megacrit/sts2-mod-uploader/releases)
   (outside this repository). Steam must be running and signed in.
2. `ModUploader.exe upload -w <repo>/dist/<version>/workshop`. Its log is
   `mod-uploader.log` next to the executable.
3. First upload only: the uploader writes the new item's ID to
   `dist/<version>/workshop/mod_id.txt`. Copy it to `store/workshop-item-id.txt`
   and commit it, or the next release creates a second item.
4. On the item's Steam page: check the text, image and BaseLib under Required
   items; add gallery images; paste `store/workshop-description.schinese.bbcode`
   as the Simplified Chinese description (the uploader sets only the English
   one; `--workshop` checks its length); run step 4.9; then set it public.

**Nexus Mods**

1. Upload the zip to the Full Art Spire page and paste
   `store/nexus-description.bbcode`; BaseLib (mods/103) is a requirement.
2. Choose the "AI-Generated Content" label: the full-art extensions and
   backgrounds are AI-generated from the original card art.
3. Permissions: asset use, uploading to other sites, commercial use and
   conversion to other games all off; point modders to the MIT code on GitHub.
4. The old Full Art Card Packs page links to the new one and tells players to
   delete the `full_art_card_packs` folder.

**GitHub**

1. Tag the release commit `v<version>` and push the tag.
2. `gh release create v<version> dist/<version>/FullArtSpire-<version>.zip
   --title "Full Art Spire <version>" --notes-file <this version's changelog section>`.
   Release files may be up to 2 GiB each.

Everywhere: credit Mega Crit and BaseLib, describe preview quality honestly,
and say that the full-art extensions and backgrounds are AI-generated from the
original card art and that the release strips the images' C2PA Content
Credentials to save space. The store files in `store/` already do.

Credit the image models generally: the art is AI-generated with image models on
various websites (OpenAI's, Google's Nano Banana 2.1 in Google Flow and others).
The beta v0.113.1 cards also used models the maintainer ran by hand on public
sites; the art repo's run evidence keeps each image's maker where the file
shows it. Re-encoding removes C2PA manifests, but Google's SynthID watermark
stays in the pixels.
