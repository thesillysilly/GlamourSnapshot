using System;
using System.Collections.Generic;

namespace GlamourSnapshot;

/// <summary>Order matches the game's equipment window. Values are stored in the database, so do not renumber.</summary>
public enum Slot
{
    MainHand = 0,
    OffHand = 1,
    Head = 2,
    Body = 3,
    Hands = 4,
    Legs = 5,
    Feet = 6,
    Ears = 7,
    Neck = 8,
    Wrists = 9,
    RightRing = 10,
    LeftRing = 11,
    Facewear = 12,
}

/// <summary>One worn piece, stored as the raw model numbers so names can always be looked up again.</summary>
public sealed class Piece
{
    public Slot Slot { get; set; }
    public ushort Model { get; set; }
    public ushort Type { get; set; }    // weapons only
    public ushort Variant { get; set; } // for facewear: unused
    public byte Dye1 { get; set; }
    public byte Dye2 { get; set; }

    public bool Hidden { get; set; }   // worn but not shown (headgear toggled off)

    /// <summary>Best matching item name at capture time (kept so the database is readable on its own).</summary>
    public string Name { get; set; } = "";
}

public sealed class Snapshot
{
    public int Id { get; set; }
    public bool Favorite { get; set; }
    public string CharacterName { get; set; } = "";
    public string World { get; set; } = "";
    public string Job { get; set; } = "";
    public DateTime CapturedAtUtc { get; set; }
    public string Note { get; set; } = "";
    public string PhotoFile { get; set; } = ""; // file name inside the photos folder, or empty
    public List<Piece> Pieces { get; set; } = [];
}

/// <summary>The groups used to organise and filter the wish list. Rings are one group.</summary>
public enum Gear
{
    MainHand = 0,
    OffHand = 1,
    Head = 2,
    Body = 3,
    Hands = 4,
    Legs = 5,
    Feet = 6,
    Ears = 7,
    Neck = 8,
    Wrists = 9,
    Ring = 10,
}

public sealed class WishEntry
{
    public uint ItemId { get; set; }
    public long AddedTicks { get; set; }
}

/// <summary>An Eorzea Collection outfit saved to the local list. Pieces are kept as names, so they stay readable.</summary>
public sealed class ImportedGlam
{
    public int Id { get; set; }
    public bool Favorite { get; set; }
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime ImportedAtUtc { get; set; }
    public string Note { get; set; } = "";
    public List<EcPiece> Pieces { get; set; } = [];
}

/// <summary>One piece of a glam you saved or built yourself: the item and its two dyes.</summary>
public sealed class MyPiece
{
    public Slot Slot { get; set; }
    public uint ItemId { get; set; }
    public byte Dye1 { get; set; }
    public byte Dye2 { get; set; }
}

/// <summary>A glam of your own: read from what you wear, a glamour plate or the Fitting Room, or built by hand.</summary>
public sealed class MyGlam
{
    public int Id { get; set; }
    public bool Favorite { get; set; }
    public string Name { get; set; } = "";
    public string Note { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTime SavedAtUtc { get; set; }
    public List<MyPiece> Pieces { get; set; } = [];
}
