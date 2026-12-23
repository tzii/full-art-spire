# Runtime architecture

State of the code in this repository: the 0.3.4 runtime, renamed to Full Art
Spire for 0.4.0.

## Startup

The game loads `<mod folder>/full_art_spire.dll` (the file name must match the
manifest id; the build produces `FullArtSpire.dll`, which packaging renames).

`MainFile.Initialize` (a `[ModInitializer]`) first checks for the old mod (see
Migration below). Then it registers the BaseLib settings (`FullArtModConfig`),
loads packs (`FullArtPackRegistry.Load`), starts the card report hotkey
(`CardReports`), initialises the effect renderer when effects are on, and
applies all Harmony patches under the id `full_art_spire`.

Fixed names (mod id, cfg and settings file names, user-data folder, and their
0.3.x counterparts) live in `ModIdentity`.

## Migration from 0.3.x — `LegacyMigration`

0.3.x was Full Art Card Packs (`full_art_card_packs`, assembly
`FullArtCardPacks`). Both mods patch the same cards.

- **Old mod present:** if the game's mod list (`ModManager.Mods`) has
  `full_art_card_packs` as loaded or still to load, this mod registers no
  settings and applies no patches. It logs a warning and queues a BaseLib
  main-menu popup asking the player to delete or disable the old folder.
  Disabled, failed or duplicate copies of the old mod do not count.
- **Pack choices:** on each such launch, the old folder's
  `full_art_card_packs.cfg` allow-list is turned into the packs that folder
  shipped but the player had not enabled, saved to
  `user://full_art_spire/legacy-pack-selection.json`. On the first active
  launch those pools are switched off as `megacrit.<pool>` and
  `LegacyPackSelectionImported` is set, so this happens once. Packs the old
  mod never had stay on. The old global
  `"enabled": false` is recorded but not carried over. A player who deletes the
  old folder before ever starting 0.4.0 keeps every pack on.
- **Settings:** before BaseLib reads its settings, `user://mod_configs/
  FullArtCardPacks.cfg` is copied to `FullArtSpire.cfg` if the latter does not
  exist yet. Property names are unchanged, so BaseLib reads the copy as its
  own. The old file is left in place.

## Pack loading — `PackDiscovery`, `FullArtPackRegistry`

- `PackDiscovery.Discover` finds v1 and v2 packs in this mod's `packs/`, in
  every other loaded (or still to load) mod's `full_art/`, and in the player's
  `user://full_art_spire/packs/` (see `pack-format.md`). It checks `requires`
  and `min_game_version`, and drops duplicate ids. It makes no Godot calls, so
  it runs in unit tests.
- `FullArtPackRegistry.Plan` applies the packs that are on, in conflict order,
  and indexes cards by `runtime_model` (case-insensitive).
- **Path roots:** card paths stay relative. Each pack gets a root index (0 is
  this mod's folder, which v1 packs use), and its card paths are rewritten to
  `@<index>/<path>`. `TryResolveModPath` maps the prefix back to that root and
  refuses anything outside it; unprefixed paths (shaders, the GPU index)
  resolve in the mod folder. Every manifest path is prefixed, so a manifest
  cannot forge a prefix into another pack's root. `PackPaths` holds this logic.
- `GpuTextureVariants` reads a `gpu-textures.audit` from each pack root.
- `HasReplacement(model)` is true when the entry exists, is not
  `preserve_original_layout`, and its art file (or a GPU variant) exists. A hit
  is remembered; a missing file is looked for again after two seconds.
- Mods later in the load order have not loaded when this one initialises, so
  their packs are found from the game's mod list before those mods load.

## Card hooks — `CardVisualPatches`

Harmony patches on the game's `NCard` (`UpdateVisuals`, `_EnterTree`, `Reload`,
`OnFreedToPool`) and on `CardModel.Rarity` and `CardModel.AncientTextBg` (so
spoofed Quest cards use the Skill text backing instead of the game's placeholder
sprite). `FullArtLayout.Ensure` runs before art is applied: a mapped card that
still shows any part of the standard frame gets the Ancient layout set directly
on its nodes, and the log names the other mods patching that code (once per
card). `InspectPortraitPatch` reapplies full art after the inspect screen sets
its large portrait, which otherwise replaces it on real Ancient cards. On cards
not seen yet, the game's blur is measured again for the full art, since it is
limited to the native portrait's part of its atlas. The card id is always `Model.GetType().FullName`, so any card built on
`CardModel`, including modded ones, reaches the same code path. The rarity
getter is briefly spoofed during reloads and library filtering so mapped cards
use the full-art frame. When **Classic title banner** is enabled,
`ClassicBannerPatch` hides the Ancient top banner (and its flame ornament) on
non-Ancient mapped cards and shows the standard rarity-tinted banner and type
plaque while keeping the full-art portrait, border, depth layers and finishes.

`PortraitResolver` finds the portrait `TextureRect` (normal or ancient) and
skips effects inside known external viewports.

## Rendering

- `LayeredCardRenderer` + `Shaders/CardLayerShader.gdshader`: background plate,
  foreground cutout and mask with depth, parallax and subject lift, validated by
  `LayerPolicy` (registration, aspect checks; malformed cards fail flat).
- `EffectRenderer`, `EffectOverlayManager`, `EffectPolicy`,
  `EffectFinishSelector`, `RarityShowcase` + `CardEffectShader.gdshader`:
  rarity finishes (satin → prismatic), pointer follow, Reduced Motion.
- `TextureCache` (LRU), `BackgroundLoader`, `PendingArtRefresh`: texture loading
  off the main thread and refresh when it lands. Requests made in one frame
  load in order and newer frames go first, so a new grid fills from the top
  and rows scrolled into view beat rows scrolled past. Single textures and
  layer sets have separate workers: a new layer set is decompressed and
  pixel-checked, which is slow, and must not hold up plain texture loads.
- `RevealHold`: a card whose art and depth layers are both still loading keeps
  its native portrait until both are in, then shows them in the same frame, so
  the character does not shift a moment after the flat art appears. The hold
  lasts at most 600 ms (then flat art first, depth when ready) and never
  applies to a card whose art is already loaded.
- `LayerVerdictStore`: layer sets that passed the check are remembered in
  `user://full_art_spire/layer-checks.json` as SHA-256 hashes of their file
  identity (paths, sizes, write times, GPU variant hashes, layer spec and the
  compressed-texture setting), so each card is checked once rather than every
  session. Only passes are stored; bump `RulesVersion` when admission rules
  change.
- `GpuTextureVariants`: optional `gpu-textures.audit` at the mod root binds
  pre-compressed DDS variants to source PNG hashes.

## Settings

All user settings are BaseLib `SimpleModConfig` properties in
`FullArtModConfig` (layers, depth, parallax, effects, finish assignment,
Reduced Motion, classic title banner, hand raise, background loading, GPU
textures, card reports).
`HandLayout` applies the hand raise with a postfix on
`HandPosHelper.GetPosition`, the game's table of resting hand slots; the hovered
card keeps its own placement, and a change relays out the hand on screen.
Toggling `ClassicTitleBanner` bumps `FullArtPackRegistry.Generation` so
`LiveCardRefresh` reloads live cards immediately and pooled cards when next
shown.
Properties are
declared in page order; `[ConfigSection]` starts each group and
`[ConfigVisibleIf]` hides options the current choices make moot. Saved values
are keyed by property name, so names never change.

Text: BaseLib reads labels, group titles, dropdown entries and hover tips
(`[ConfigHoverTipsByDefault]`) from the game's `settings_ui` table, normally
filled from a mod's `.pck`. The mod ships none; `SettingsText` holds the text
in English and Simplified Chinese (1.1.0) and merges one language into the
loaded table. Mods start before the game loads its text, so a postfix on
`LocManager.Initialize` merges it as soon as the table exists (before BaseLib
lists the mod by its `mod_title`); it is merged again on every locale change
and whenever the page is built. The hidden `SettingsLanguage` setting (Auto,
English, Simplified Chinese; kept by Restore defaults) picks the language;
Auto follows the game (Chinese for `zhs` and `zht`). The mod title is the same
in both languages, because BaseLib finds its highlighted list entry by title.
Tests check that every visible option has a label and a hover tip in both
languages, that both have the same keys, and that no text has braces
(SmartFormat reads it).

Page: `FullArtModConfig` overrides `SetupConfigUI`: the bilingual
**Language · 语言** row, a version line (the
manifest version, read back from the game's mod list, and the live card
count), the **Card packs** group, the generated groups, then an **Advanced**
group built by hand so it starts collapsed. Each pack switch is BaseLib's own
`NConfigTickbox` bound to a `PackToggleProperty`, a synthetic bool
`PropertyInfo` that reads and writes the hidden `DisabledPacks` setting
(comma-separated ids). BaseLib saves it on change.
The **Individual cards** group holds one collapsed list per pack with a
`CardToggleProperty` switch per card, backed by the hidden `DisabledCards`
setting (comma-separated runtime models). A list's rows are built when it is
first opened, and each card is listed under the pack that supplies its art. A card switched off is left out of the plan whichever pack has it,
so the game or another mod draws it.
BaseLib's rows follow the pointer only while visible, so a row hidden by a
collapsing group has its hover tip removed (`ClearTipsOfHiddenRows`).
Changing the language row merges the other language and, one frame later,
rebuilds the page through BaseLib's private `NModConfigSubmenu.LoadModConfig`
(it saves, frees the old rows and calls `SetupConfigUI` again); if a BaseLib
update removes it, only a warning is logged and the page switches when next
opened. A rebuild starts at the top with groups at their default state (the
language row is the first row), and a controller or keyboard player is put
back on it. When the page is Chinese but the game is not, the page's labels get
the game's own Chinese fonts (`FontManager.GetSubstituteFont("zhs", …)`),
which the game otherwise applies only when it runs in Chinese. Hover tips are
built by the game outside the page and keep its font; Godot's system font
fallback draws their Chinese, as it does for the game's own language menu.

Switches apply while the game runs. On BaseLib's `ConfigChanged` (a tickbox)
or `OnConfigReloaded` (Restore defaults), `FullArtPackRegistry.ApplySwitches`
re-plans the card table from the packs found at startup, without reading disk,
and bumps `Generation`. Pack roots are numbered from every usable pack, on or
off, so path prefixes, cached textures, layer verdicts and GPU variants stay
valid. `LiveCardRefresh` then calls the private `NCard.Reload()` on every card
node in the scene tree shown under an older generation: Reload rebuilds the
frame from the (spoofed) rarity and resets the native portrait, and the Reload
postfix applies the new art, layers and finish. Nodes outside the tree catch up
in their `_EnterTree` or `UpdateVisuals` postfix. When a card loses its art,
the portrait's native stretch mode and filter (kept as metadata on the
`TextureRect`) are restored.

Per-frame work (layer pointer easing, finish tilt and dimming) passes cached
`ShaderNames` rather than strings: each string argument would allocate a new
`StringName` per call, per visible card, per frame.

## Diagnostics

`CardReports`: a hotkey appends the hovered card's model, pack id, pack entry, layers
and current settings to `user://full_art_spire/card-reports.jsonl`. It is
the natural base for an exporter of every loaded card (roadmap phase 2).

## Tests

`src/FullArtSpire.Tests` is a console runner (`Program.cs`) covering the
background loader, legacy-mod migration, pack discovery and path roots,
game API shape (`GameApiTests`,
checks the patched members exist in the installed game), layer policy, LRU cache
and rarity spoofing.
Native rendering tests that need prepared artwork stay in the art repository.
