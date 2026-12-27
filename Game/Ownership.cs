using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace GlamourSnapshot;

/// <summary>Where the player has an item.</summary>
[Flags]
public enum Place
{
    None = 0,
    Worn = 1,
    Bags = 2,
    Armoury = 4,
    Saddlebag = 8,
    Dresser = 16,
    Armoire = 32,
    Plate = 64,
    Retainer = 128,
}

/// <summary>
/// Reads, from the game's memory on your own computer, which items you have: equipped, bags, armoury chest, saddlebags,
/// Glamour Dresser, Armoire and glamour plates. Nothing is stored or sent. The game only loads the Glamour Dresser,
/// Armoire and saddlebags after you have opened them once in a session, so those are shown as unknown until then.
/// A retainer's bags are only loaded while you have that retainer open, so they are remembered like the Dresser.
/// </summary>
public sealed unsafe class Ownership
{
    private static readonly (InventoryType Type, Place Place)[] Containers =
    [
        (InventoryType.EquippedItems, Place.Worn),
        (InventoryType.Inventory1, Place.Bags), (InventoryType.Inventory2, Place.Bags),
        (InventoryType.Inventory3, Place.Bags), (InventoryType.Inventory4, Place.Bags),
        (InventoryType.ArmoryMainHand, Place.Armoury), (InventoryType.ArmoryOffHand, Place.Armoury),
        (InventoryType.ArmoryHead, Place.Armoury), (InventoryType.ArmoryBody, Place.Armoury),
        (InventoryType.ArmoryHands, Place.Armoury), (InventoryType.ArmoryLegs, Place.Armoury),
        (InventoryType.ArmoryFeets, Place.Armoury), (InventoryType.ArmoryEar, Place.Armoury),
        (InventoryType.ArmoryNeck, Place.Armoury), (InventoryType.ArmoryWrist, Place.Armoury),
        (InventoryType.ArmoryRings, Place.Armoury), (InventoryType.ArmoryWaist, Place.Armoury),
        (InventoryType.SaddleBag1, Place.Saddlebag), (InventoryType.SaddleBag2, Place.Saddlebag),
        (InventoryType.PremiumSaddleBag1, Place.Saddlebag), (InventoryType.PremiumSaddleBag2, Place.Saddlebag),
    ];

    private static readonly (Place Place, string Name)[] Names =
    [
        (Place.Worn, "worn"), (Place.Bags, "bags"), (Place.Armoury, "armoury chest"), (Place.Saddlebag, "saddlebag"),
        (Place.Dresser, "glamour dresser"), (Place.Armoire, "armoire"), (Place.Plate, "glamour plate"), (Place.Retainer, "retainer"),
    ];


    private readonly Dictionary<uint, uint> cabinetRows = []; // item id -> Armoire slot number
    private readonly Dictionary<uint, uint[]> outfitSets = []; // dresser outfit item id -> its pieces, in the game's slot order
    private int lastDresserEntries = -1;
    private Dictionary<uint, Place> have = [];
    private long nextScan;
    private bool dresserKnown;
    private bool armoireKnown;

    private sealed class Remembered
    {
        public bool Loaded;
        public uint[]? Ids;
        public DateTime SavedUtc;
        public int LastHash;
        public long LastSaveTick = long.MinValue / 2;
        public DateTime? ShownFrom; // set while this storage is being answered from the saved list
    }

    /// <summary>How long a remembered Glamour Dresser / Armoire stays in use. After that it is dropped until the storage is opened again.</summary>
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(7);

    private static readonly InventoryType[] RetainerContainers =
    [
        InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3, InventoryType.RetainerPage4,
        InventoryType.RetainerPage5, InventoryType.RetainerPage6, InventoryType.RetainerPage7, InventoryType.RetainerEquippedItems,
    ];

    /// <summary>Retainers are saved one by one under keys from this number up, so they never clash with a place.</summary>
    private const int RetainerKeyBase = 1000;

    private Dictionary<int, (DateTime SavedUtc, uint[] Ids)>? retainers;
    private readonly Dictionary<int, int> retainerHashes = [];
    private readonly Dictionary<int, long> retainerSaveTicks = [];

    private readonly Database database;
    private readonly Remembered dresser = new();
    private readonly Remembered armoire = new();

    public Ownership(Database database)
    {
        this.database = database;
        foreach (var row in Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Cabinet>())
            if (row.Item.RowId != 0)
                cabinetRows[row.Item.RowId] = row.RowId;

        // An outfit stored in the Glamour Dresser takes one entry but holds several pieces.
        foreach (var set in Plugin.Data.GetExcelSheet<MirageStoreSetItem>())
            outfitSets[set.RowId] =
            [
                set.MainHand.RowId, set.OffHand.RowId, set.Head.RowId, set.Body.RowId, set.Hands.RowId, set.Legs.RowId,
                set.Feet.RowId, set.Earrings.RowId, set.Necklace.RowId, set.Bracelets.RowId, set.Ring.RowId,
            ];
    }

    public Place Where(uint itemId)
    {
        Refresh();
        return have.GetValueOrDefault(ItemResolver.Normalise(itemId));
    }

    public static string Describe(Place place)
        => string.Join(", ", Names.Where(n => place.HasFlag(n.Place)).Select(n => n.Name));

    /// <summary>
    /// A note for the tab when the Glamour Dresser or Armoire is not loaded by the game right now: either it is answered
    /// from the saved list (with its date), or there is nothing saved and it asks you to open it once.
    /// </summary>
    public string Hint()
    {
        Refresh();
        var unknown = new List<string>();
        var saved = new List<string>();
        foreach (var (name, live, state) in new[] { ("glamour dresser", dresserKnown, dresser), ("armoire", armoireKnown, armoire) })
        {
            if (live)
                continue;
            if (state.ShownFrom is { } from)
                saved.Add($"{name} from {from.ToLocalTime():yyyy-MM-dd}");
            else
                unknown.Add(name);
        }

        var text = new List<string>();
        if (saved.Count > 0)
            text.Add($"Using the saved list of your {string.Join(" and ", saved)}. Open it to refresh.");
        if (unknown.Count > 0)
            text.Add($"Open your {string.Join(" and ", unknown)} once to include it here.");
        return string.Join(" ", text);
    }

    private readonly Dictionary<Place, uint> iconIds = [];

    /// <summary>
    /// The game's own icon for each place: the system menu's Character, Inventory, Armoury Chest and Chocobo Saddlebag
    /// icons, and the item icons of a dresser, the Armoire and a Glamour Prism. Read from the game data, with the
    /// known numbers as a fallback.
    /// </summary>
    private void LoadIcons()
    {
        uint Menu(uint row, uint fallback)
            => Plugin.Data.GetExcelSheet<MainCommand>().TryGetRow(row, out var r) && r.Icon > 0 ? (uint)r.Icon : fallback;

        uint ItemIcon(uint row, uint fallback)
            => Plugin.Data.GetExcelSheet<Item>().TryGetRow(row, out var r) && r.Icon > 0 ? r.Icon : fallback;

        iconIds[Place.Worn] = Menu(2, 1);        // Character
        iconIds[Place.Bags] = Menu(10, 2);       // Inventory
        iconIds[Place.Armoury] = Menu(25, 32);   // Armoury Chest
        iconIds[Place.Saddlebag] = Menu(77, 74); // Chocobo Saddlebag
        iconIds[Place.Dresser] = ItemIcon(37347, 51710); // Classic Dresser
        iconIds[Place.Armoire] = ItemIcon(8789, 52536);  // Armoire
        iconIds[Place.Plate] = ItemIcon(21800, 26235);   // Glamour Prism
        iconIds[Place.Retainer] = Plugin.Data.GetExcelSheet<Item>().FirstOrDefault(i => i.Name.ExtractText() == "Summoning Bell") is { Icon: > 0 } bell
            ? bell.Icon
            : iconIds[Place.Bags];
    }

    /// <summary>
    /// Owned: a tick and one small symbol per place, in green. Not owned: a cross. The words are in the tooltip.
    /// With several candidates (items that look alike) any one counts, shown in gold.
    /// </summary>
    public void DrawStatus(IReadOnlyList<uint> candidates)
    {
        var place = Where(candidates.FirstOrDefault());
        var alike = false;
        if (place == Place.None)
        {
            foreach (var id in candidates.Skip(1))
            {
                place = Where(id);
                if (place != Place.None)
                {
                    alike = true;
                    break;
                }
            }
        }

        if (place == Place.None)
        {
            Ui.Badge(SeIconChar.Cross.ToIconString(), Ui.Missing, right: true);
            var hint = Hint();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(hint.Length > 0 ? $"Not owned\n{hint}" : "Not owned");
            return;
        }

        if (iconIds.Count == 0)
            LoadIcons();
        Ui.GameIcons(alike ? Ui.Alike : Ui.Good, Names.Where(n => place.HasFlag(n.Place)).Select(n => iconIds[n.Place]).ToList());
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Owned: {Describe(place)}" + (alike ? "\n(an item that looks alike, not this exact one)" : ""));
    }

    public void DrawStatus(uint itemId) => DrawStatus([itemId]);

    /// <summary>"4 of 7 owned", with the hint about unloaded storage when there is one.</summary>
    public void DrawSummary(IEnumerable<IReadOnlyList<uint>> items, string what)
    {
        var list = items.Where(c => c.Count > 0).ToList();
        if (list.Count == 0)
            return;
        var owned = list.Count(c => c.Any(id => Where(id) != Place.None));
        Ui.Badge($"{owned} of {list.Count} owned", owned == list.Count ? Ui.Good : Ui.Accent);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"You have {owned} of {list.Count} {what}.");
        var hint = Hint();
        if (hint.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(hint);
        }
    }

    private void Refresh()
    {
        if (Environment.TickCount64 < nextScan)
            return;
        nextScan = Environment.TickCount64 + 1500;

        try
        {
            have = Scan();
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not read your inventory");
        }
    }

    private Dictionary<uint, Place> Scan()
    {
        var found = new Dictionary<uint, Place>();

        void Add(uint id, Place place)
        {
            if (id == 0)
                return;
            id = ItemResolver.Normalise(id);
            found[id] = found.GetValueOrDefault(id) | place;
        }

        var inventory = InventoryManager.Instance();
        if (inventory != null)
        {
            foreach (var (type, place) in Containers)
            {
                var container = inventory->GetInventoryContainer(type);
                if (container == null || !container->IsLoaded || container->Items == null)
                    continue;
                for (var i = 0; i < container->Size; i++)
                {
                    var item = container->Items + i;
                    Add(item->ItemId, place);
                    Add(item->GlamourId, place); // the look this item is projecting
                }
            }
        }

        SyncRetainers(found);

        var mirage = MirageManager.Instance();
        dresserKnown = mirage != null && mirage->PrismBoxLoaded;
        if (dresserKnown)
        {
            var entries = mirage->PrismBoxItemIds;
            var used = 0;
            for (var i = 0; i < entries.Length; i++)
            {
                var id = entries[i];
                if (id == 0)
                    continue;
                used++;
                Add(id, Place.Dresser);

                // A stored outfit: its pieces that are still in it count too.
                if (outfitSets.TryGetValue(ItemResolver.Normalise(id), out var parts))
                    for (var slot = 0; slot < parts.Length; slot++)
                        if (parts[slot] != 0 && mirage->IsSetSlotUnlocked((uint)i, slot))
                            Add(parts[slot], Place.Dresser);
            }

            if (used != lastDresserEntries)
            {
                lastDresserEntries = used;
                Plugin.Log.Information("Glamour Dresser read: {Count} entries", used);
            }
        }

        if (mirage != null && mirage->GlamourPlatesLoaded)
            foreach (var plate in mirage->GlamourPlates)
                foreach (var id in plate.ItemIds)
                    Add(id, Place.Plate);

        var ui = UIState.Instance();
        armoireKnown = ui != null && ui->Cabinet.IsCabinetLoaded();
        if (armoireKnown)
            foreach (var (itemId, row) in cabinetRows)
                if (ui->Cabinet.IsItemInCabinet(row))
                    Add(itemId, Place.Armoire);

        Sync(Place.Dresser, dresserKnown, found, dresser);
        Sync(Place.Armoire, armoireKnown, found, armoire);
        return found;
    }

    /// <summary>
    /// While the game has the storage loaded, remember its items (when they change, and every ten minutes so the week
    /// counts from the last time it was seen). While it is not loaded, answer from the remembered items if they are
    /// younger than a week.
    /// </summary>
    private void Sync(Place place, bool live, Dictionary<uint, Place> found, Remembered state)
    {
        if (live)
        {
            state.ShownFrom = null;
            var ids = found.Where(kv => kv.Value.HasFlag(place)).Select(kv => kv.Key).OrderBy(id => id).ToArray();
            if (ids.Length == 0)
                return; // an empty read is more likely "not filled in yet" than an empty storage, so keep what was saved

            var hash = ids.Aggregate(17, (h, id) => unchecked(h * 31 + (int)id));
            if (hash != state.LastHash || Environment.TickCount64 - state.LastSaveTick > 600_000)
            {
                database.SaveOwned((int)place, ids);
                state.LastHash = hash;
                state.LastSaveTick = Environment.TickCount64;
                state.Ids = ids;
                state.SavedUtc = DateTime.UtcNow;
                state.Loaded = true;
            }

            return;
        }

        if (!state.Loaded)
        {
            state.Loaded = true;
            if (database.LoadOwned((int)place) is { } saved)
            {
                state.Ids = saved.ItemIds;
                state.SavedUtc = saved.SavedUtc;
            }
        }

        if (state.Ids != null && DateTime.UtcNow - state.SavedUtc > CacheLifetime)
        {
            database.DeleteOwned((int)place);
            state.Ids = null;
        }

        if (state.Ids == null)
        {
            state.ShownFrom = null;
            return;
        }

        state.ShownFrom = state.SavedUtc;
        foreach (var id in state.Ids)
            found[id] = found.GetValueOrDefault(id) | place;
    }

    /// <summary>
    /// A retainer's bags are in memory only while that retainer is open. Remember them (per retainer) and add every
    /// remembered retainer's items that are younger than a week.
    /// </summary>
    private void SyncRetainers(Dictionary<uint, Place> found)
    {
        retainers ??= database.LoadRetainers(RetainerKeyBase);

        var inventory = InventoryManager.Instance();
        var manager = RetainerManager.Instance();
        var active = manager == null ? null : manager->GetActiveRetainer();
        if (inventory != null && active != null)
        {
            var ids = new SortedSet<uint>();
            foreach (var type in RetainerContainers)
            {
                var container = inventory->GetInventoryContainer(type);
                if (container == null || !container->IsLoaded || container->Items == null)
                    continue;
                for (var i = 0; i < container->Size; i++)
                {
                    var item = container->Items + i;
                    if (item->ItemId != 0)
                        ids.Add(ItemResolver.Normalise(item->ItemId));
                    if (item->GlamourId != 0)
                        ids.Add(ItemResolver.Normalise(item->GlamourId));
                }
            }

            if (ids.Count > 0)
            {
                var key = RetainerKeyBase + (int)(active->RetainerId % 1_000_000_000);
                var hash = ids.Aggregate(17, (h, id) => unchecked(h * 31 + (int)id));
                var due = Environment.TickCount64 - retainerSaveTicks.GetValueOrDefault(key, long.MinValue / 2) > 600_000;
                if (!retainerHashes.TryGetValue(key, out var last) || last != hash || due)
                {
                    database.SaveOwned(key, ids);
                    retainerHashes[key] = hash;
                    retainerSaveTicks[key] = Environment.TickCount64;
                    retainers[key] = (DateTime.UtcNow, ids.ToArray());
                }
            }
        }

        foreach (var (key, saved) in retainers.ToList())
        {
            if (DateTime.UtcNow - saved.SavedUtc > CacheLifetime)
            {
                database.DeleteOwned(key);
                retainers.Remove(key);
                continue;
            }

            foreach (var id in saved.Ids)
                found[id] = found.GetValueOrDefault(id) | Place.Retainer;
        }
    }
}
