using System;
using System.IO;
using System.Linq;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace GlamourSnapshot;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface Interface { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static IObjectTable Objects { get; private set; } = null!;
    [PluginService] internal static ITargetManager Targets { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static ITextureProvider Textures { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider Readback { get; private set; } = null!;
    [PluginService] internal static IAetheryteList Aetherytes { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private const string Command = "/glamsnap";

    private readonly WindowSystem windows = new("GlamourSnapshot");
    private readonly MainWindow mainWindow;

    internal Database Database { get; }
    internal ItemResolver Resolver { get; }
    internal Ownership Ownership { get; }
    internal WishlistMarkers Markers { get; }
    internal FlagApi FlagApi { get; }
    internal ItemSources Sources { get; } = new();
    internal MyGlamsView MyGlams { get; }
    internal string DataFolder { get; }
    internal Photographer Photographer { get; }

    public Plugin()
    {
        var folder = Interface.GetPluginConfigDirectory();
        Directory.CreateDirectory(folder);
        DataFolder = folder;
        Resolver = new ItemResolver();
        Database = new Database(Path.Combine(folder, "glamours.db"));
        Ownership = new Ownership(Database);
        Markers = new WishlistMarkers(this);
        FlagApi = new FlagApi(Database);
        Photographer = new Photographer(Database, Path.Combine(folder, "photos"));
        MyGlams = new MyGlamsView(this);

        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);

        Commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open your saved glamours. \"/glamsnap save\" saves your current target.",
        });
        ContextMenu.OnMenuOpened += OnMenuOpened;
        GameGui.HoveredItemChanged += OnHoveredItemChanged;
        Interface.UiBuilder.Draw += windows.Draw;
        Interface.UiBuilder.Draw += Markers.Draw;
        Interface.UiBuilder.Draw += MyGlams.DrawFittingPanel;
        Interface.UiBuilder.OpenMainUi += Open;
        Interface.UiBuilder.OpenConfigUi += Open;
    }

    public void Dispose()
    {
        Interface.UiBuilder.OpenConfigUi -= Open;
        Interface.UiBuilder.OpenMainUi -= Open;
        Interface.UiBuilder.Draw -= windows.Draw;
        Interface.UiBuilder.Draw -= Markers.Draw;
        Interface.UiBuilder.Draw -= MyGlams.DrawFittingPanel;
        GameGui.HoveredItemChanged -= OnHoveredItemChanged;
        ContextMenu.OnMenuOpened -= OnMenuOpened;
        Commands.RemoveHandler(Command);
        windows.RemoveAllWindows();
        mainWindow.Dispose();
        FlagApi.Dispose();
        Database.Dispose();
    }

    internal IPlayerCharacter? FindPlayer(string name, string world)
        => Objects.OfType<IPlayerCharacter>().FirstOrDefault(p =>
            p.Name.TextValue == name && p.HomeWorld.ValueNullable?.Name.ExtractText() == world);

    private void Open() => mainWindow.IsOpen = true;

    private void OnCommand(string command, string args)
    {
        if (!args.Trim().Equals("save", StringComparison.OrdinalIgnoreCase))
            mainWindow.Toggle();
        else if (Targets.Target is IPlayerCharacter player)
            Save(player);
        else
            Chat.Print("[Glamour Snapshot] Target a player first.");
    }

    private unsafe void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (TryGetMenuItemId(args) is { } itemId && Resolver.Wearable(itemId) is { } gear)
            args.AddMenuItem(new MenuItem
            {
                Name = "Add to glam wish list",
                PrefixChar = 'W',
                PrefixColor = 541,
                OnClicked = _ => Chat.Print(Database.AddWish(gear.ItemId)
                    ? $"[Glamour Snapshot] Added {gear.Name} to your wish list."
                    : $"[Glamour Snapshot] {gear.Name} is already on your wish list."),
            });

        // Only players who are loaded around you have an appearance to read.
        if (args.Target is not MenuTargetDefault { TargetObject: IPlayerCharacter player })
            return;

        var id = player.GameObjectId;
        args.AddMenuItem(new MenuItem
        {
            Name = "Save glamour",
            PrefixChar = 'S',
            PrefixColor = 541,
            OnClicked = _ =>
            {
                // Look the player up again: they may have left while the menu was open.
                if (Objects.SearchById(id) is IPlayerCharacter current)
                    Save(current);
                else
                    Chat.Print("[Glamour Snapshot] That player is no longer nearby.");
            },
        });
    }

    /// <summary>The item a right-click menu is about, for the menus we know how to read.</summary>
    private unsafe uint? TryGetMenuItemId(IMenuOpenedArgs args)
    {
        if (args.MenuType is ContextMenuType.Inventory)
            return args.Target is MenuTargetInventory { TargetItem: { } item } ? ItemResolver.Normalise(item.ItemId) : null;

        switch (args.AddonName)
        {
            case "ItemSearch" when args.AgentPtr != nint.Zero:
                return ItemResolver.Normalise((uint)AgentContext.Instance()->UpdateCheckerParam);
            case "RecipeNote":
                var recipe = AgentRecipeNote.Instance();
                return recipe == null ? null : ItemResolver.Normalise(recipe->ContextMenuResultItemId);
            case "Tryon" or "CharacterInspect":
                // These windows keep no item in the menu data, so use the item the cursor was last over.
                // The menu itself takes over the hover, which is why the last non-empty value is remembered.
                var hovered = GameGui.HoveredItem != 0 ? GameGui.HoveredItem : lastHoveredItem;
                lastHoveredItem = 0;
                return hovered is 0 or >= 2_000_000 ? null : ItemResolver.Normalise((uint)hovered);
            default:
                return null;
        }
    }

    private ulong lastHoveredItem;

    private void OnHoveredItemChanged(object? sender, ulong id)
    {
        if (id != 0)
            lastHoveredItem = id;
    }

    private void Save(IPlayerCharacter player)
    {
        try
        {
            var snapshot = Capture.Read(player, Resolver);
            Database.Add(snapshot);
            mainWindow.Select(snapshot.Id);
            Photographer.Take(snapshot.Id, player.GameObjectId);
            Chat.Print($"[Glamour Snapshot] Saved {snapshot.CharacterName}'s glamour. /glamsnap to view.");
        }
        catch (Exception e)
        {
            Log.Error(e, "Could not save glamour");
            Chat.PrintError("[Glamour Snapshot] Could not save, see /xllog.");
        }
    }
}
