using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SQLite;

namespace GlamourSnapshot;

/// <summary>Local SQLite storage. All access is locked because photos finish on a background thread.</summary>
public sealed class Database : IDisposable
{
    // SQLite-net belongs to Dalamud and outlives plugin reloads. Its object mapping caches our types
    // by name, so after a reload it returns the old copy and the cast fails. Only plain SQL is used here.
    private sealed class Row
    {
        public int Id { get; set; }
        public string CharacterName { get; set; } = "";
        public string World { get; set; } = "";
        public string Job { get; set; } = "";
        public long CapturedAtTicks { get; set; }
        public string Note { get; set; } = "";
        public string PhotoFile { get; set; } = "";
        public string PiecesJson { get; set; } = "[]";
    }

    private const string Columns = "CharacterName, World, Job, CapturedAtTicks, Note, PhotoFile, PiecesJson";

    private readonly SQLiteConnection db;
    private readonly object gate = new();
    private List<Snapshot>? cache;
    private List<WishEntry>? wishCache;
    private List<ImportedGlam>? importCache;
    private List<MyGlam>? mineCache;
    private HashSet<(int Kind, int Id)>? favorites;

    public Database(string path)
    {
        db = new SQLiteConnection(path);
        db.Execute(
            "CREATE TABLE IF NOT EXISTS snapshots (Id integer primary key autoincrement not null, " +
            "CharacterName varchar, World varchar, Job varchar, CapturedAtTicks bigint, " +
            "Note varchar, PhotoFile varchar, PiecesJson varchar)");
        db.Execute("CREATE TABLE IF NOT EXISTS wishlist (ItemId integer primary key not null, AddedTicks bigint)");
        db.Execute(
            "CREATE TABLE IF NOT EXISTS imports (Id integer primary key autoincrement not null, Title varchar, Author varchar, " +
            "Url varchar, ImportedAtTicks bigint, Note varchar, PiecesJson varchar)");
        db.Execute(
            "CREATE TABLE IF NOT EXISTS mine (Id integer primary key autoincrement not null, Name varchar, Note varchar, " +
            "Source varchar, SavedAtTicks bigint, PiecesJson varchar)");
        db.Execute("CREATE TABLE IF NOT EXISTS flagged (Kind integer not null, Id integer not null, ItemId integer not null, primary key (Kind, Id, ItemId))");
        db.Execute("CREATE TABLE IF NOT EXISTS favorites (Kind integer not null, Id integer not null, primary key (Kind, Id))");
        db.Execute("CREATE TABLE IF NOT EXISTS settings (Key varchar primary key not null, Value varchar)");
        db.Execute("CREATE TABLE IF NOT EXISTS ownership_cache (Place integer primary key not null, SavedTicks bigint, ItemIds varchar)");

        // Flags from other plugins used to share kind 2 with My glams. Those that have a saved source name move to kind 3.
        db.Execute("UPDATE flagged SET Kind = 3 WHERE Kind = 2 AND Id IN " +
            "(SELECT CAST(substr(Key, 20) AS integer) FROM settings WHERE Key LIKE 'external-flag-name-%' AND Value <> '')");
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Snapshot> All()
    {
        lock (gate)
        {
            var stars = Favorites();
            return cache ??= ReadRows()
                .OrderByDescending(r => stars.Contains((0, r.Id)))
                .ThenByDescending(r => r.CapturedAtTicks)
                .ThenByDescending(r => r.Id)
                .Select(r => ToSnapshot(r, stars.Contains((0, r.Id))))
                .ToList();
        }
    }

    public void Add(Snapshot snapshot)
    {
        lock (gate)
        {
            var r = ToRow(snapshot);
            db.Execute($"INSERT INTO snapshots ({Columns}) VALUES (?, ?, ?, ?, ?, ?, ?)",
                r.CharacterName, r.World, r.Job, r.CapturedAtTicks, r.Note, r.PhotoFile, r.PiecesJson);
            snapshot.Id = db.ExecuteScalar<int>("SELECT last_insert_rowid()");
            cache = null;
        }
    }

    private List<Row> ReadRows()
    {
        // SQLite hands the whole table back as one JSON string.
        var pairs = string.Join(", ", $"Id, {Columns}".Split(", ").Select(c => $"'{c}', {c}"));
        var json = db.ExecuteScalar<string>($"SELECT json_group_array(json_object({pairs})) FROM snapshots");
        return JsonSerializer.Deserialize<List<Row>>(json) ?? [];
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<WishEntry> Wishes()
    {
        lock (gate)
        {
            return wishCache ??= JsonSerializer.Deserialize<List<WishEntry>>(
                    db.ExecuteScalar<string>("SELECT json_group_array(json_object('ItemId', ItemId, 'AddedTicks', AddedTicks)) FROM wishlist ORDER BY AddedTicks")
                    ?? "[]")
                ?? [];
        }
    }

    /// <summary>Returns false if the item was already on the list.</summary>
    public bool AddWish(uint itemId)
    {
        lock (gate)
        {
            var added = db.Execute("INSERT OR IGNORE INTO wishlist (ItemId, AddedTicks) VALUES (?, ?)", (int)itemId, DateTime.UtcNow.Ticks) > 0;
            wishCache = null;
            return added;
        }
    }

    public void RemoveWish(uint itemId)
    {
        lock (gate)
        {
            db.Execute("DELETE FROM wishlist WHERE ItemId = ?", (int)itemId);
            wishCache = null;
        }
    }

    private sealed class ImportRow
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public string? Author { get; set; }
        public string? Url { get; set; }
        public long ImportedAtTicks { get; set; }
        public string? Note { get; set; }
        public string? PiecesJson { get; set; }
    }

    /// <summary>Saved Eorzea Collection outfits, newest first.</summary>
    public IReadOnlyList<ImportedGlam> Imports()
    {
        lock (gate)
        {
            var stars = Favorites();
            return importCache ??= (JsonSerializer.Deserialize<List<ImportRow>>(db.ExecuteScalar<string>(
                        "SELECT json_group_array(json_object('Id', Id, 'Title', Title, 'Author', Author, 'Url', Url, " +
                        "'ImportedAtTicks', ImportedAtTicks, 'Note', Note, 'PiecesJson', PiecesJson)) FROM imports") ?? "[]") ?? [])
                .OrderByDescending(r => stars.Contains((1, r.Id))).ThenByDescending(r => r.ImportedAtTicks).ThenByDescending(r => r.Id)
                .Select(r => new ImportedGlam
                {
                    Id = r.Id,
                    Favorite = stars.Contains((1, r.Id)),
                    Title = r.Title ?? "",
                    Author = r.Author ?? "",
                    Url = r.Url ?? "",
                    ImportedAtUtc = new DateTime(r.ImportedAtTicks, DateTimeKind.Utc),
                    Note = r.Note ?? "",
                    Pieces = JsonSerializer.Deserialize<List<EcPiece>>(r.PiecesJson ?? "[]") ?? [],
                }).ToList();
        }
    }

    /// <summary>Saves the outfit unless one with the same link is already saved. Returns the saved or existing entry.</summary>
    public ImportedGlam AddImport(ImportedGlam glam)
    {
        lock (gate)
        {
            if (glam.Url.Length > 0 && Imports().FirstOrDefault(i => i.Url == glam.Url) is { } existing)
                return existing;

            db.Execute("INSERT INTO imports (Title, Author, Url, ImportedAtTicks, Note, PiecesJson) VALUES (?, ?, ?, ?, ?, ?)",
                glam.Title, glam.Author, glam.Url, glam.ImportedAtUtc.Ticks, glam.Note, JsonSerializer.Serialize(glam.Pieces));
            glam.Id = db.ExecuteScalar<int>("SELECT last_insert_rowid()");
            importCache = null;
            return glam;
        }
    }

    private List<(int Kind, int Id, uint ItemId)>? flags;
    private HashSet<uint>? flaggedItems;

    private List<(int Kind, int Id, uint ItemId)> Flags()
    {
        if (flags != null)
            return flags;
        var json = db.ExecuteScalar<string>("SELECT json_group_array(json_object('Kind', Kind, 'Id', Id, 'ItemId', ItemId)) FROM flagged") ?? "[]";
        using var doc = JsonDocument.Parse(json);
        return flags = doc.RootElement.EnumerateArray()
            .Select(e => (e.GetProperty("Kind").GetInt32(), e.GetProperty("Id").GetInt32(), e.GetProperty("ItemId").GetUInt32())).ToList();
    }

    /// <summary>Every item flagged from a glam. The same set object is returned until a flag changes.</summary>
    public HashSet<uint> FlaggedItems()
    {
        lock (gate)
            return flaggedItems ??= Flags().Select(f => f.ItemId).ToHashSet();
    }

    /// <summary>How many items of this glam are flagged. 0 means it is not flagged.</summary>
    public int FlagCount(int kind, int id)
    {
        lock (gate)
            return Flags().Count(f => f.Kind == kind && f.Id == id);
    }

    /// <summary>The items flagged for one glam or source.</summary>
    public List<uint> FlagItemIds(int kind, int id)
    {
        lock (gate)
            return Flags().Where(f => f.Kind == kind && f.Id == id).Select(f => f.ItemId).ToList();
    }

    /// <summary>The ids that have flags of the given kind (0 snapped glam, 1 Eorzea outfit, 2 My glam, 3 set by another plugin).</summary>
    public List<int> FlagIds(int kind)
    {
        lock (gate)
            return Flags().Where(f => f.Kind == kind).Select(f => f.Id).Distinct().ToList();
    }

    /// <summary>Flags the given items for a glam, or clears them when the list is empty.</summary>
    public void SetFlags(int kind, int id, IEnumerable<uint> items)
    {
        lock (gate)
        {
            db.Execute("DELETE FROM flagged WHERE Kind = ? AND Id = ?", kind, id);
            foreach (var item in items.Where(i => i != 0).Distinct())
                db.Execute("INSERT OR IGNORE INTO flagged (Kind, Id, ItemId) VALUES (?, ?, ?)", kind, id, (int)item);
            flags = null;
            flaggedItems = null;
        }
    }

    /// <summary>The pinned glams: kind 0 is a snapped glam, kind 1 an Eorzea Collection outfit. Call inside the lock.</summary>
    private HashSet<(int Kind, int Id)> Favorites()
    {
        if (favorites != null)
            return favorites;
        var json = db.ExecuteScalar<string>("SELECT json_group_array(json_object('Kind', Kind, 'Id', Id)) FROM favorites") ?? "[]";
        using var doc = JsonDocument.Parse(json);
        return favorites = doc.RootElement.EnumerateArray().Select(e => (e.GetProperty("Kind").GetInt32(), e.GetProperty("Id").GetInt32())).ToHashSet();
    }

    /// <summary>Pins or unpins a glam, which moves it to the top of its list.</summary>
    public void SetFavorite(int kind, int id, bool favorite)
    {
        lock (gate)
        {
            if (favorite)
                db.Execute("INSERT OR IGNORE INTO favorites (Kind, Id) VALUES (?, ?)", kind, id);
            else
                db.Execute("DELETE FROM favorites WHERE Kind = ? AND Id = ?", kind, id);
            favorites = null;
            cache = null;
            importCache = null;
            mineCache = null;
        }
    }

    private sealed class MineRow
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Note { get; set; }
        public string? Source { get; set; }
        public long SavedAtTicks { get; set; }
        public string? PiecesJson { get; set; }
    }

    /// <summary>Glams you saved or built yourself, pinned ones first, then newest.</summary>
    public IReadOnlyList<MyGlam> MyGlams()
    {
        lock (gate)
        {
            var stars = Favorites();
            return mineCache ??= (JsonSerializer.Deserialize<List<MineRow>>(db.ExecuteScalar<string>(
                        "SELECT json_group_array(json_object('Id', Id, 'Name', Name, 'Note', Note, 'Source', Source, " +
                        "'SavedAtTicks', SavedAtTicks, 'PiecesJson', PiecesJson)) FROM mine") ?? "[]") ?? [])
                .OrderByDescending(r => stars.Contains((2, r.Id))).ThenByDescending(r => r.SavedAtTicks).ThenByDescending(r => r.Id)
                .Select(r => new MyGlam
                {
                    Id = r.Id,
                    Favorite = stars.Contains((2, r.Id)),
                    Name = r.Name ?? "",
                    Note = r.Note ?? "",
                    Source = r.Source ?? "",
                    SavedAtUtc = new DateTime(r.SavedAtTicks, DateTimeKind.Utc),
                    Pieces = JsonSerializer.Deserialize<List<MyPiece>>(r.PiecesJson ?? "[]") ?? [],
                }).ToList();
        }
    }

    public MyGlam AddMine(MyGlam glam)
    {
        lock (gate)
        {
            db.Execute("INSERT INTO mine (Name, Note, Source, SavedAtTicks, PiecesJson) VALUES (?, ?, ?, ?, ?)",
                glam.Name, glam.Note, glam.Source, glam.SavedAtUtc.Ticks, JsonSerializer.Serialize(glam.Pieces));
            glam.Id = db.ExecuteScalar<int>("SELECT last_insert_rowid()");
            mineCache = null;
            return glam;
        }
    }

    /// <summary>Saves the name, note and pieces of an existing glam.</summary>
    public void SaveMine(MyGlam glam)
        => Execute("UPDATE mine SET Name = ?, Note = ?, PiecesJson = ? WHERE Id = ?", glam.Name, glam.Note, JsonSerializer.Serialize(glam.Pieces), glam.Id);

    public void DeleteMine(int id)
    {
        Execute("DELETE FROM mine WHERE Id = ?", id);
        SetFavorite(2, id, false);
        SetFlags(2, id, []);
    }

    public void SetImportNote(int id, string note) => Execute("UPDATE imports SET Note = ? WHERE Id = ?", note, id);

    public string GetSetting(string key, string fallback)
    {
        lock (gate)
            return db.ExecuteScalar<string>("SELECT Value FROM settings WHERE Key = ?", key) ?? fallback;
    }

    public bool HasSetting(string key)
    {
        lock (gate)
            return db.ExecuteScalar<int>("SELECT COUNT(*) FROM settings WHERE Key = ?", key) > 0;
    }

    /// <summary>Every saved setting, by key.</summary>
    public Dictionary<string, string> Settings()
    {
        lock (gate)
        {
            var json = db.ExecuteScalar<string>("SELECT json_group_array(json_object('k', Key, 'v', Value)) FROM settings") ?? "[]";
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.EnumerateArray()
                .ToDictionary(e => e.GetProperty("k").GetString() ?? "", e => e.GetProperty("v").GetString() ?? "");
        }
    }

    public void SetSetting(string key, string value)
    {
        lock (gate)
            db.Execute("INSERT OR REPLACE INTO settings (Key, Value) VALUES (?, ?)", key, value);
    }

    /// <summary>Remembers which items were in a storage the game only loads when opened (Glamour Dresser, Armoire).</summary>
    public void SaveOwned(int place, IReadOnlyCollection<uint> itemIds)
    {
        lock (gate)
            db.Execute("INSERT OR REPLACE INTO ownership_cache (Place, SavedTicks, ItemIds) VALUES (?, ?, ?)",
                place, DateTime.UtcNow.Ticks, JsonSerializer.Serialize(itemIds));
    }

    /// <summary>The remembered items and when they were saved, or null if nothing is saved.</summary>
    public (DateTime SavedUtc, uint[] ItemIds)? LoadOwned(int place)
    {
        string? json;
        lock (gate)
            json = db.ExecuteScalar<string>("SELECT json_object('t', SavedTicks, 'ids', json(ItemIds)) FROM ownership_cache WHERE Place = ?", place);
        if (string.IsNullOrEmpty(json))
            return null;

        using var doc = JsonDocument.Parse(json);
        var ids = doc.RootElement.GetProperty("ids").EnumerateArray().Select(e => e.GetUInt32()).ToArray();
        return (new DateTime(doc.RootElement.GetProperty("t").GetInt64(), DateTimeKind.Utc), ids);
    }

    /// <summary>Every saved retainer (keys from <paramref name="firstKey"/> up) with its items and when they were saved.</summary>
    public Dictionary<int, (DateTime SavedUtc, uint[] Ids)> LoadRetainers(int firstKey)
    {
        string? json;
        lock (gate)
            json = db.ExecuteScalar<string>("SELECT json_group_array(json_object('k', Place, 't', SavedTicks, 'ids', json(ItemIds))) FROM ownership_cache WHERE Place >= ?", firstKey);
        var result = new Dictionary<int, (DateTime, uint[])>();
        if (string.IsNullOrEmpty(json))
            return result;

        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.EnumerateArray())
            result[e.GetProperty("k").GetInt32()] = (
                new DateTime(e.GetProperty("t").GetInt64(), DateTimeKind.Utc),
                e.GetProperty("ids").EnumerateArray().Select(x => x.GetUInt32()).ToArray());
        return result;
    }

    public void DeleteOwned(int place)
    {
        lock (gate)
            db.Execute("DELETE FROM ownership_cache WHERE Place = ?", place);
    }

    public void DeleteImport(int id)
    {
        Execute("DELETE FROM imports WHERE Id = ?", id);
        SetFavorite(1, id, false);
        SetFlags(1, id, []);
    }

    public void SetNote(int id, string note) => Execute("UPDATE snapshots SET Note = ? WHERE Id = ?", note, id);

    public void SetPhoto(int id, string file) => Execute("UPDATE snapshots SET PhotoFile = ? WHERE Id = ?", file, id);

    public void Delete(int id)
    {
        Execute("DELETE FROM snapshots WHERE Id = ?", id);
        SetFavorite(0, id, false);
        SetFlags(0, id, []);
    }

    private void Execute(string sql, params object[] args)
    {
        lock (gate)
        {
            db.Execute(sql, args);
            cache = null;
            importCache = null;
            mineCache = null;
        }
    }

    private static Row ToRow(Snapshot s) => new()
    {
        CharacterName = s.CharacterName,
        World = s.World,
        Job = s.Job,
        CapturedAtTicks = s.CapturedAtUtc.Ticks,
        Note = s.Note,
        PhotoFile = s.PhotoFile,
        PiecesJson = JsonSerializer.Serialize(s.Pieces),
    };

    private static Snapshot ToSnapshot(Row r, bool favorite) => new()
    {
        Id = r.Id,
        Favorite = favorite,
        CharacterName = r.CharacterName,
        World = r.World,
        Job = r.Job,
        CapturedAtUtc = new DateTime(r.CapturedAtTicks, DateTimeKind.Utc),
        Note = r.Note,
        PhotoFile = r.PhotoFile,
        Pieces = JsonSerializer.Deserialize<List<Piece>>(r.PiecesJson) ?? [],
    };

    public void Dispose()
    {
        lock (gate)
            db.Dispose();
    }
}
