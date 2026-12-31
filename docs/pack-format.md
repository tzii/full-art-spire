# Pack format

## Build a player pack

Run these commands from the repository root with Python 3.12 or newer.
The tools need only the standard library. The game, the mod build and the
separate artwork collection are unnecessary for this walkthrough.

1. Pick your own lowercase `namespace.name`. Use the card's full .NET type
   name. With Full Art Spire installed, hover a visible card and press F8 to
   find `runtime_model` in `user://full_art_spire/card-reports.jsonl`.

   ```sh
   python -X utf8 tools/pack.py init demo --id example.lantern --name Lantern --author Artist --model MegaCrit.Sts2.Core.Models.Cards.KiWhip
   ```

2. Put your portrait PNG at `demo/art/card.png`. For a **synthetic test**,
   this optional command uses Pillow to make a solid blue card in the empty
   scaffold. Skip it if you already supplied art.

   ```sh
   python -X utf8 -c "from PIL import Image; Image.new('RGB', (512, 768), '#1883aa').save('demo/art/card.png')"
   ```

3. Edit `demo/pack.json` for more cards, one entry per unique `runtime_model`.
   Keep paths relative and match filename case. Credit Mega Crit and the
   artists, and obtain permission for any borrowed art before sharing.

   ```sh
   python -X utf8 tools/pack.py validate demo
   python -X utf8 tools/pack.py build demo --output dist/lantern
   python -X utf8 tools/validate_pack.py --pack dist/lantern/example.lantern
   ```

The build validates again and writes **`example.lantern/`** and
**`example.lantern.zip`** into a new output directory outside your source.
Choose a fresh directory for each build. Only the manifest, referenced PNGs
and any matching `gpu-textures.audit` and DDS files ship. Keep one pack per
source folder, without links. Every GPU row must belong to a card and pass
hash, header and mipmap checks, even with a fallback PNG. DDS-only art works.
The standalone commands check PNG checksums, compressed scanlines and layer
dimensions. Unmasked foregrounds and alpha masks need transparency. Preview the actual
composition in game to check mask coverage, opacity and alignment.

**Clean install check.** Extract the ZIP into an empty
`user://full_art_spire/packs/` directory (on Windows,
`%APPDATA%\SlayTheSpire2\full_art_spire\packs\`). Expect
`packs/example.lantern/pack.json` and `packs/example.lantern/art/card.png`.
You can test extraction in a temporary directory and run `validate_pack.py --pack`
on the extracted folder without a game. For a visual check, install BaseLib and
Full Art Spire separately, restart the game and toggle **Lantern** under
**Card packs** while viewing Ki Whip. Remove the test folder and restart
when finished.

## v1 — still read (0.3.x format)

Location: `<mod folder>/packs/<pool>.pack`. From 0.4.0 every such file loads as
pack `megacrit.<pool>`, switched on unless the player turns it off; the pack
cfg is gone. (0.3.x loaded only the pools listed in `full_art_card_packs.cfg`,
in listed order.)

Pool names use `a-z`, `0-9` and `_` only.

The runtime reads `cards` (and parses `format`/`pool`). Other top-level fields
written by the art repo's builder (`version`, `display_name`, `roster`,
`card_count`, `intended_mod_version`, …) are informational.

Per card:

| Field | Required | Meaning |
|---|---|---|
| `runtime_model` | yes | Full .NET type name of the card model, e.g. `MegaCrit.Sts2.Core.Models.Cards.KiWhip` |
| `art` | yes | Relative PNG path under the mod folder |
| `canonical_asset_name`, `display_name`, `pool` | no | Labels for logs and reports |
| `preserve_original_layout` | no | `true` keeps the game's normal frame |
| `layers` | no | `background`, `foreground`, `foreground_mask`, `foreground_mask_channel` (`red`), `finish_mask`, `registration`, `depth` (1.0), `background_shift` (0.010), `foreground_shift` (0.022), `foreground_scale` (1.035), `subject_scale` (1), `subject_offset_x`/`_y` (0), `shadow_strength` (0.28), `frame_inset` (0.055; accepted and range-checked, draws nothing since 1.1.0) |
| `effects` | no | `surface`, `rarity_policy` (`rare_first`), `mask`, `effect_mask`, `protection_mask`, `permission_mask`, `intensity` (1.0), `phase_seed` |

All paths are relative, use `/`, and must resolve inside the mod folder.

## v2 — implemented (0.4.0)

Any installed mod, or the player, can supply packs, including for other mods'
characters, without editing this mod's folder.

### Pack folder

```text
<pack root>/
  pack.json
  art/…  layers/…
  gpu-textures.audit   (optional, paths relative to the pack root)
```

All card paths in `pack.json` resolve inside `<pack root>`; a card whose `art`
escapes it is dropped.

```json
{
  "format": "full_art_pack",
  "format_version": 2,
  "id": "megacrit.fool",
  "name": "The Fool",
  "version": "1.0.0",
  "authors": ["tzii"],
  "credits": "Original art © Mega Crit",
  "requires": [{ "mod": "some_character_mod", "min_version": "1.2.0" }],
  "min_game_version": "0.113.1",
  "priority": 0,
  "cards": [ { "runtime_model": "…", "art": "art/ki_whip.png", "layers": { } } ]
}
```

- `format` must be `full_art_pack` and `format_version` exactly `2`;
  anything else is skipped with a warning.
- `id`: `<namespace>.<name>`, lowercase `a-z`, `0-9`, `_`, at least one dot.
  Base-game packs use `megacrit.<pool>`, which is also the id a v1
  `<pool>.pack` gets, so a v2 pack with that id replaces the v1 file.
  Third-party packs use their author's or mod's namespace.
- `requires` (optional): the pack is skipped, with a log line, unless every
  listed mod is loaded (or still to load) and, if `min_version` is given, at
  least that version. Same shape as the game's mod `dependencies`.
- `min_game_version` (optional): skipped on older games. Not checked when the
  game version cannot be read, as the game does for mods.
- `name`, `version`, `authors`, `credits`: shown in the settings and logs.
- Per-card fields are unchanged from v1.

### Discovery

In this order (later sources win ties, see below):

1. Legacy v1: `<this mod>/packs/<pool>.pack`.
2. Bundled: `<this mod>/packs/*/pack.json`.
3. Other mods: `<that mod's folder>/full_art/*/pack.json`, for every mod the
   game lists as loaded or still to load (`ModManager.Mods`, which includes
   Workshop installs outside `mods/`).
4. Player packs: `user://full_art_spire/packs/*/pack.json`
   (`%APPDATA%/SlayTheSpire2/full_art_spire/packs` on Windows).

Folders without `pack.json` are noted and ignored.

### Switching packs and conflicts

- Every pack is on unless the player switches it off. Each pack gets a switch
  under **Card packs** in the BaseLib settings; switched-off ids are stored in
  the hidden `DisabledPacks` setting. Changes apply right away, including to
  cards on screen; adding or removing pack folders still needs a restart.
- One id found twice: the copy that would win a conflict is used, the other is
  skipped with a log line.
- One `runtime_model` claimed by several packs: highest `priority` wins, then
  the later source (player > other mods > bundled > v1), then the later
  discovery. Every override is logged.

### Not settled yet

- Whether modded cards' portraits behave like the base game's in `NCard`
  (needs a pilot with one modded character).
- Pack-author permission: art derived from another mod's portraits needs that
  mod author's consent before distribution.

### Validating

`python tools/validate_pack.py --pack <pack folder>` reports what the runtime
would do with a v2 pack: values of the wrong type (which make the whole pack
unreadable), invalid ids and versions, unsafe or missing paths, letter-case
mismatches, layers the runtime would ignore (ranges, mask channel,
registration), unknown finishes, broken GPU variants, and files no card uses.
`--mod-folder` checks every pack in a mod folder and reports which pack wins
each card.

[`pack.schema.json`](pack.schema.json) describes the shape of `pack.json` for
editors: point a `"$schema"` field at a copy of it (the runtime ignores that
field) for completion and inline errors. The schema cannot see files, GPU
variants or rules that span fields (a canvas taller than wide, background and
foreground being different files), so run the validator before shipping.
`tools/tests/test_pack_schema.py` fails when the schema and the validator
disagree.
