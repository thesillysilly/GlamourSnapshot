# Changelog

All notable changes to Glamour Snapshot. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and the project uses [Semantic Versioning](https://semver.org/).

## [1.0.0] - 2026-12-27

First stable release. Everything below was added after 0.9.27.

### Added
- **My glams** tab: save a look from what you are wearing, the Fitting room or any of the 20 glamour plates (dyes included),
  or build one slot by slot with an item search (with icons) and two dye pickers. Rename, add a note, favorite, edit,
  try on, copy and share with a share code.
- A **Save look** panel under the game's Fitting room window.
- **Where to get it** on every wish list card: vendors with their price, the craft that makes the item, and the Market board,
  all read from the game's own data.
- **Chat reminder** when a wish list item, or a coffer that can hold one, is in the loot window.
- **Coffer tooltips:** hovering a coffer lists the wish list items it can hold and the jobs to open it on.
- **Favorites** for snapped glams, Eorzea collection outfits and My glams, pinned to the top of the list with a star.
- **Already stored** warning on a wish list card when the item is in your glamour dresser or armoire.
- **Retainer inventories** are remembered (one retainer at a time, for a week) and count towards "Owned".
- **Export and import** on the Settings tab: a zip with photos, or plain JSON without photos. Importing adds what is missing.
- **Marker switches** on the Settings tab: loot window, Market board and vendors can be turned on or off separately.
- Item icons in the loot window now carry the wish list dot, so every item shows at once.
- Project files: changelog, `.gitignore`, `.gitattributes`, `.editorconfig` and a solution file (x64 only, like the Dalamud SDK).

### Changed
- The glam detail views keep the header, photo and owned count in place; only the item list scrolls.
- The wish list side panel shows the item's icon next to its name.
- All wording is sentence case, and the source names are shorter ("Current", "Fitting room", "Plate 1").
- Source files are grouped into `Windows`, `Data` and `Game`, and the project file now sits at the repository root.

### Removed
- The Fitting room "snap picture" feature added in 0.9.27.
- Unused code, unused `using` lines and leftover debug code.

## [0.9.x] - 2026

Development releases, summarised.

### Added
- Right-click a player and choose **Save glamour** (or `/glamsnap save`) to save their glamour with a photo, item names, icons and dyes in a local SQLite database.
- **Snapped glams** tab: search (names, worlds, notes and item names), notes, retake photo, show in folder, try on, apply with Glamourer, copy names, and `GS1-` share codes.
- **Eorzea collection** tab: fetch a glamour link, mass import from the clipboard, a saved list, try on all, add all to the wish list, and `EC1-` share codes.
- **Wish list** tab: grouped by slot, filters, add by name or ID or from the clipboard, right-click "Add to glam wish list", and a **Used in** side panel that shows which glams use an item.
- **Ownership badges** for every piece, read from your inventory, armoury chest, saddlebags, glamour dresser, armoire and glamour plates, with the dresser and armoire remembered for a week.
- **Wish list markers:** a red dot on wish list items in the loot window, the Market board and vendor windows, and on coffers that can hold one.
- **Settings** tab with an About section.
- A purple accent for the whole window.
