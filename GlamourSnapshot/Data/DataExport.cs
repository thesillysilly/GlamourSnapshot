using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace GlamourSnapshot;

/// <summary>
/// Moves everything you have saved (snapped glams with their photos, Eorzea Collection outfits, wish list, favorites) in
/// and out of one file. It is a zip with a readable data.json and a photos folder, written and read on this computer only.
/// Importing adds to what you already have and skips anything that is already there.
/// </summary>
internal sealed class DataExport(Plugin plugin)
{
    private sealed class Bundle
    {
        public int Version { get; set; } = 1;
        public List<Snapshot> Snapshots { get; set; } = [];
        public List<ImportedGlam> Imports { get; set; } = [];
        public List<MyGlam> Mine { get; set; } = [];
        public List<uint> Wishes { get; set; } = [];
        public Dictionary<string, string> Settings { get; set; } = [];
    }

    private Bundle Collect() => new()
    {
        Snapshots = plugin.Database.All().ToList(),
        Imports = plugin.Database.Imports().ToList(),
        Mine = plugin.Database.MyGlams().ToList(),
        Wishes = plugin.Database.Wishes().Select(w => w.ItemId).ToList(),
        Settings = plugin.Database.Settings(),
    };

    /// <summary>The whole database as one plain JSON file, with no photos and no photo file names.</summary>
    public string ExportJson(string path)
    {
        // Work on a copy: the originals are the ones the list on screen is showing.
        var bundle = JsonSerializer.Deserialize<Bundle>(JsonSerializer.Serialize(Collect()))!;
        foreach (var snapshot in bundle.Snapshots)
            snapshot.PhotoFile = "";
        File.WriteAllText(path, JsonSerializer.Serialize(bundle, new JsonSerializerOptions { WriteIndented = true }));
        return $"Saved {Counts(bundle)} and {bundle.Settings.Count} settings, without photos.";
    }

    public string ImportJson(string path)
    {
        var bundle = JsonSerializer.Deserialize<Bundle>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty file.");
        return Merge(bundle, null);
    }

    private static string Counts(Bundle b)
        => $"{b.Snapshots.Count} glams, {b.Imports.Count} outfits, {b.Mine.Count} of your own, {b.Wishes.Count} wish list items";

    public string Export(string path)
    {
        var bundle = Collect();

        if (File.Exists(path))
            File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry("data.json").Open()))
            writer.Write(JsonSerializer.Serialize(bundle, new JsonSerializerOptions { WriteIndented = true }));

        var photos = 0;
        foreach (var snapshot in bundle.Snapshots.Where(s => s.PhotoFile.Length > 0))
        {
            var file = plugin.Photographer.PathOf(snapshot.PhotoFile);
            if (!File.Exists(file))
                continue;
            zip.CreateEntryFromFile(file, "photos/" + Path.GetFileName(snapshot.PhotoFile));
            photos++;
        }

        return $"Saved {bundle.Snapshots.Count} glams, {bundle.Imports.Count} outfits, {bundle.Mine.Count} of your own, {bundle.Wishes.Count} wish list items and {photos} photos.";
    }

    public string Import(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("data.json") ?? throw new InvalidDataException("This file has no data.json.");
        using var reader = new StreamReader(entry.Open());
        var bundle = JsonSerializer.Deserialize<Bundle>(reader.ReadToEnd()) ?? throw new InvalidDataException("Empty file.");
        return Merge(bundle, zip);
    }

    /// <summary>Adds what is not there yet. Photos come from the zip when there is one.</summary>
    private string Merge(Bundle bundle, ZipArchive? zip)
    {
        var db = plugin.Database;
        var glams = 0;
        var outfits = 0;
        var wishes = 0;

        foreach (var snapshot in bundle.Snapshots)
        {
            if (db.All().Any(s => s.CharacterName == snapshot.CharacterName && s.World == snapshot.World && s.CapturedAtUtc == snapshot.CapturedAtUtc))
                continue;

            if (zip != null && snapshot.PhotoFile.Length > 0 && zip.GetEntry("photos/" + Path.GetFileName(snapshot.PhotoFile)) is { } photo)
            {
                var target = plugin.Photographer.PathOf(Path.GetFileName(snapshot.PhotoFile));
                if (!File.Exists(target))
                    photo.ExtractToFile(target);
                snapshot.PhotoFile = Path.GetFileName(snapshot.PhotoFile);
            }
            else
            {
                snapshot.PhotoFile = "";
            }

            var wasFavorite = snapshot.Favorite;
            db.Add(snapshot);
            if (wasFavorite)
                db.SetFavorite(0, snapshot.Id, true);
            glams++;
        }

        foreach (var outfit in bundle.Imports)
        {
            var known = db.Imports().Any(i => outfit.Url.Length > 0
                ? i.Url == outfit.Url
                : i.Title == outfit.Title && i.Author == outfit.Author && i.ImportedAtUtc == outfit.ImportedAtUtc);
            if (known)
                continue;

            var saved = db.AddImport(outfit);
            if (outfit.Favorite)
                db.SetFavorite(1, saved.Id, true);
            outfits++;
        }

        var own = 0;
        foreach (var glam in bundle.Mine)
        {
            if (db.MyGlams().Any(g => g.Name == glam.Name && g.SavedAtUtc == glam.SavedAtUtc))
                continue;
            var wasFavorite = glam.Favorite;
            db.AddMine(glam);
            if (wasFavorite)
                db.SetFavorite(2, glam.Id, true);
            own++;
        }

        foreach (var id in bundle.Wishes)
            if (db.AddWish(id))
                wishes++;

        // Settings only fill in what you have not set yourself, and apply the next time the plugin loads.
        foreach (var (key, value) in bundle.Settings)
            if (!db.HasSetting(key))
                db.SetSetting(key, value);

        return $"Added {glams} glams, {outfits} outfits, {own} of your own and {wishes} wish list items. Anything already saved was skipped.";
    }
}
