# Glamour Snapshot

A [Dalamud](https://github.com/goatcorp/Dalamud) plugin for Final Fantasy XIV that keeps your glamours in a local database.
Right-click a player to save what they are wearing, import outfits from Eorzea Collection, save your own looks, and keep
a wish list that follows you into loot windows, the Market board and vendors.

Everything you save stays on your computer. The only thing that goes online is fetching an Eorzea Collection link you pasted.

## Features

**Snapped glams**
- Right-click a player and choose **Save glamour** (or target them and type `/glamsnap save`). The plugin saves their name,
  world, job, every piece with its dyes, and a photo.
- Search by name, world, note or item. A search for an item shows every set that uses it.
- **Try on** in the Fitting room, **Apply with Glamourer**, **Copy names**, **Retake photo**, notes, favorites.
- Share a glam as one line of text (`GS1-...`). A friend imports it with **Import share code**.

**Eorzea collection**
- Paste a glamour link and press **Fetch**, or turn on mass import and copy links one after another.
- **Try on all** (dyes included), add all pieces to your wish list, notes, favorites, and `EC1-...` share codes.

**My glams**
- Save your current look, what the Fitting room shows, or any of your 20 glamour plates, with dyes.
- Build a glam slot by slot with an item search and two dyes per slot, then edit it later.
- A **Save look** panel also appears under the game's Fitting room window.

**Wish list**
- Items grouped by slot, with filters. Add by name or ID, from the clipboard, or by right-clicking an item in your
  inventory, the Market board, a recipe, the Fitting room or the Examine window.
- **Where to get it:** vendors with their price, the craft that makes it, and the Market board.
- **Shops:** a side panel listing every shop that sells the item, with the NPC, where it stands, the cost, a map link and a teleport button.
- **Used in:** a side panel that shows which saved glams and outfits use an item.
- A warning when an item is already in your glamour dresser or armoire.
- **Red dots** on wish list items in the dungeon loot window (on each item's icon), the Market board and vendor windows,
  and on coffers that can hold one. Hovering a coffer lists the wish list items it can hold and the jobs to open it on.
- An optional chat line when a wish list item, or a coffer that can hold one, is in the loot window.
- Other plugins can flag items with the same red dot, for example BiS Tracker for the BiS gear you still need.
  The Flagged tab lists everything that is flagged, from glams and from other plugins, with a Stop flagging button for each.

**Ownership**
- Every piece shows whether you own it: worn, bags, armoury chest, saddlebag, glamour dresser, armoire, glamour plate or
  retainer. This is read from the game on your computer. The game only loads the dresser, armoire, saddlebags and retainer
  bags when you open them, so the plugin remembers their contents for a week.

**Your data**
- Export everything to a zip (with photos) or to plain JSON (without photos) from the Settings tab, and import it again.

## Requirements

- [XIVLauncher](https://goatcorp.github.io/) with Dalamud (API 15)
- Optional: [Glamourer](https://github.com/Ottermandias/Glamourer) for **Apply with Glamourer**, Allagan Tools for the item
  window button (`/moreinfo`), and the Market Board plugin for the Market board button (`/pmb`)

## Install

1. Download `GlamourSnapshot.zip` and unzip it into a permanent folder, for example `C:\FFXIVPlugins\`.
   If Windows marks the zip as blocked, right-click it, choose Properties and tick Unblock before unzipping.
2. In game, open `/xlsettings`, go to Experimental, and add the full path to `GlamourSnapshot\GlamourSnapshot.dll` under
   Dev Plugin Locations. Press **+**, then **Save**.
3. Open `/xlplugins`, go to Dev Tools, then Installed Dev Plugins, and enable **Glamour Snapshot**.

Open the plugin with `/glamsnap`.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and XIVLauncher with Dalamud, run once so the Dalamud
libraries exist on your machine.

```
dotnet build GlamourSnapshot/GlamourSnapshot.csproj -c Release
```

Add the resulting `GlamourSnapshot.dll` (under `GlamourSnapshot/bin/`) as a dev plugin location, as in the install steps.

### Project layout

```
README.md, CHANGELOG.md         the only files at the root
GlamourSnapshot/
  GlamourSnapshot.sln           solution
  GlamourSnapshot.csproj        project file (Dalamud.NET.Sdk)
  GlamourSnapshot.json          plugin manifest
  Plugin.cs                     entry point, commands, right-click menu
  Windows/                      the main window and its tabs, and the shared look (Ui)
  Data/                         database, models, share codes, export and import, Eorzea collection fetching
  Game/                         everything that reads or drives the game: items, ownership, markers, Fitting room, photos,
                                and the flag API other plugins use (FlagApi)
  .gitignore, .gitattributes, .editorconfig
```

## For other plugins

Other plugins can flag items with the wish list's red dot through Dalamud IPC. It works on your computer only.

| Call | Type | What it does |
|---|---|---|
| `GlamourSnapshot.ApiVersion` | `Func<int>` | Returns the API version, currently `1`. |
| `GlamourSnapshot.SetFlags.V1` | `Func<string, uint[], int>` | Flags the item IDs for a source name, replacing that source's earlier flags. Returns how many are flagged. An empty array clears them. |
| `GlamourSnapshot.ClearFlags.V1` | `Action<string>` | Clears a source's flags. |

Use a source name that stays the same between runs, for example `BisTracker:RPR:<set id>`. Flags are kept in the database
under their own kind, apart from glam flags, and stay until the source clears them or you press Stop flagging in the Flagged tab.

## Data and privacy

Saved data lives in `%AppData%\XIVLauncher\pluginConfigs\GlamourSnapshot\`: `glamours.db` (SQLite) and a `photos` folder.
Back up that folder, or use the export buttons on the Settings tab, to keep your collection.

- The plugin reads the game's memory on your computer to find items, ownership and window text. It sends none of it anywhere.
- Fetching an Eorzea Collection link downloads that page from `ffxiv.eorzeacollection.com` over https. No data from your
  database is sent, and nothing else is requested.
- Share codes, exports and imports are plain text or files you move yourself.

## Limits

- The game exposes the *model* another player shows, not the item ID. Items that look identical are listed as
  "(+N alike)", and the first name shown may not be the one they used.
- You see what your client draws, so mods or sync plugins that change a player affect what is saved.
- The photo is a crop of your screen, so the camera angle, walls, other players and nameplates show up.
- Coffer matching goes by names ("Asphodelos Chest Gear Coffer"), so coffers that do not follow that pattern are not marked.
- The game's data does not say which duty drops an item, so "Where to get it" lists vendors, crafts and the Market board only.
- A Dalamud API bump will need a rebuild.

## Changelog and versions

See [CHANGELOG.md](CHANGELOG.md). Versions are `major.minor.patch`: a major number for big updates, a minor number for new small features, and the last number for bug fixes.
