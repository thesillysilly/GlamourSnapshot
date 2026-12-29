# Changelog

All notable changes to Glamour Snapshot. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and the project uses [Semantic Versioning](https://semver.org/): a major number for big updates, a minor number for new small features, and the last number for bug fixes.

## [1.9.0] - 2026-12-29

### Added
- A Flagged tab that lists every flagged set, from glams in this plugin (snapped glams, Eorzea outfits and My glams) and from other plugins. Each set shows its item count, can show its items, can be opened (glams) and has a Stop flagging button. It replaces the list of other plugins' flags in Settings.

### Fixed
- Flags set by other plugins shared a kind number with My glams flags, so a flagged glam of yours showed up in Settings as if another plugin had flagged it, and its Clear button cleared the wrong thing. Flags from other plugins now have their own kind, and existing ones are moved on first start.

## [1.8.0] - 2026-12-29

### Added
- Other plugins can flag items with the same red dot the wish list uses in the loot window, Market board and vendors. BiS Tracker uses this to flag the BiS items you still need. The IPC calls are `GlamourSnapshot.ApiVersion`, `GlamourSnapshot.SetFlags.V1` and `GlamourSnapshot.ClearFlags.V1`, described in the README.
- Settings lists what other plugins have flagged, with a Clear button for each.

## [1.7.0] - 2026-12-27

### Added
- A Copy to My glams button on every glam in Snapped glams and Eorzea collection. It saves a copy under the same name, with items and dyes, and opens it in My glams so you can swap pieces by hand.

## [1.6.1] - 2026-12-27

### Fixed
- In vendor windows the red dot sat on top of the Owned or Available text at the end of the row. It now sits on the corner of the item's icon.

## [1.6.0] - 2026-12-27

### Added
- A Flag items button in the header of every glam (Snapped glams, Eorzea collection, My glams). It marks that glam's items with the same red dot as the wish list in the loot window, Market board and vendors, without adding them to the wish list. Flags are kept between sessions.

## [1.5.0] - 2026-12-27

### Changed
- The lists on the left of Snapped glams, Eorzea collection and My glams are drawn as glass cards, with the selected one tinted purple.

### Fixed
- The Shops panel's button column is sized to its buttons, so Map link is no longer cut off.

## [1.4.0] - 2026-12-27

### Changed
- The Shops panel draws each shop as a glass card with its details on one line, like the piece rows in every tab.
- Empty slots in a snapped glam are drawn as cards too, so every row in the plugin looks the same.

## [1.3.5] - 2026-12-27

### Fixed
- Shops are now found the way Allagan Tools finds them: fate shops, Grand Company seal shops, shops reached through scripts (every script argument is checked), shop menus, and bundled exchanges.
- NPC positions for zones with several map layers are read from the right layer.
- Exchange prices that cost a single item, or items with an unreadable count, now show the item name instead of "Exchange".

## [1.3.4] - 2026-12-27

### Fixed
- NPCs added in recent patches, such as Mewazunte in Tuliyollal, showed "Unknown" as their location because the game's Level table does not list them. Their position is now read from the zone layout files.

## [1.3.3] - 2026-12-27

### Changed
- The project now lives in a `GlamourSnapshot/` folder. The README and changelog stay at the root.

### Fixed
- Bundled exchange shops are now credited to the NPC that runs them, so the vendor no longer shows as "Exchange" and the inner shop no longer shows with no NPC.
- NPCs that exist under several ids no longer lose their location.
- Currency names are also read from the tomestone table, and shops no NPC runs are hidden when a real vendor exists.

## [1.3.2] - 2026-12-27

### Fixed
- Exchange shop items were dropped when the plugin could not read the price, so some vendors (for example the job gear exchange) never showed. They now always show, with the price or "Exchange" when it is unknown.

## [1.3.1] - 2026-12-27

### Fixed
- The Shops panel missed shops that an NPC reaches through a bundled exchange menu, a "which shop?" menu or a script, so it showed fewer shops than Allagan Tools and no NPC or location for them. Those are now followed, and Free Company credit shops are included.

## [1.3.0] - 2026-12-27

### Added
- The **Shops** button and its sliding panel now also appear on every piece in Snapped glams, Eorzea collection and My glams, so all rows have the same buttons.

## [1.2.0] - 2026-12-27

### Added
- **Shops** button on each wish list card. It slides in a panel with every shop that sells the item: shop, NPC, location, cost, and **Teleport** (to the closest aetheryte you have unlocked in that zone) and **Map link** buttons.

## [1.1.0] - 2026-12-27

### Added
- The "Get it" line (vendors, craft, Market board) now also shows on every piece in Snapped glams, Eorzea collection and My glams.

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
