using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace GlamourSnapshot;

/// <summary>
/// The "Eorzea Collection" tab: fetch outfits by link (one at a time or many by copying links), keep them in a saved
/// list, and try them on. Everything fetched is saved to the local database.
/// </summary>
public sealed class CollectionView : IDisposable
{
    private sealed record Row(EcPiece Piece, GearInfo? Item, byte Dye1, byte Dye2)
    {
        public IReadOnlyList<uint> Candidates { get; init; } = [];
    }

    private const int MaxPageBytes = 3_000_000;
    private const int MaxQueue = 100;
    private static readonly TimeSpan PauseBetweenRequests = TimeSpan.FromMilliseconds(1500);

    private static readonly Regex LinkPattern = new(@"https://ffxiv\.eorzeacollection\.com/glamour/\d+[^\s""<>]*", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));

    private readonly Plugin plugin;
    private readonly HttpClient http;
    private readonly CancellationTokenSource cancel = new();
    private readonly object gate = new();
    private readonly ConcurrentQueue<(string Url, bool Select)> queue = new();
    private readonly HashSet<string> queued = [];
    private readonly List<string> recent = [];

    private string url = "";
    private string search = "";
    private string note = "";
    private int noteFor = -1;
    private volatile int selectedId;

    /// <summary>Selects a saved outfit, for a jump from another tab.</summary>
    public void Show(int id) => selectedId = id;

    /// <summary>Draws one saved outfit the way this tab does, for another tab to embed.</summary>
    public void DrawSelected(ImportedGlam glam) => DrawDetail(glam);
    private int working;
    private bool hideUnused = true;

    private bool watch;
    private string lastClipboard = "";
    private long nextPoll;

    private int rowsFor = -1;
    private List<Row> rows = [];

    public CollectionView(Plugin plugin)
    {
        this.plugin = plugin;
        shops = new ShopsPanel(plugin);
        // Redirects are followed by hand below so they can never leave the site.
        http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        // The site's Cloudflare rules refuse the default .NET User-Agent, so this sends a browser one, the same string
        // Glamaholic uses. Requests are one per link, to the JSON endpoint only, with a pause between them.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public void Dispose()
    {
        watch = false;
        cancel.Cancel();
        http.Dispose();
        cancel.Dispose();
    }

    private readonly ShopsPanel shops;

    public void Draw() => shops.Draw(DrawContent);

    private void DrawContent()
    {
        WatchClipboard();
        DrawTop();
        ImGui.Separator();

        var scale = ImGuiHelpers.GlobalScale;
        var imports = plugin.Database.Imports();

        if (ImGui.BeginChild("importlist", new Vector2(230 * scale, 0), true))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##importsearch", "Title, author or item", ref search, 100);
            ImGui.Separator();
            var shown = imports.Where(Matches).ToList();
            if (search.Length > 0)
                ImGui.TextDisabled($"{shown.Count} of {imports.Count} match");
            foreach (var glam in shown)
            {
                var found = search.Length == 0 ? null : glam.Pieces.FirstOrDefault(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase))?.Name;
                if (Ui.ListCard($"i{glam.Id}", glam.Title, $"{glam.Author} · {glam.ImportedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}",
                        found == null ? null : $"Has: {found}", glam.Id == selectedId, glam.Favorite))
                    selectedId = glam.Id;
            }
        }

        ImGui.EndChild();
        ImGui.SameLine();

        if (ImGui.BeginChild("importdetail", Vector2.Zero, true))
        {
            var selected = imports.FirstOrDefault(g => g.Id == selectedId);
            if (selected != null)
                DrawDetail(selected);
            else if (imports.Count == 0)
                ImGui.TextWrapped("Nothing saved yet. Paste a link above and press Fetch, or turn on mass import and copy links one after another.");
            else
                ImGui.TextUnformatted("Pick an outfit on the left.");
        }

        ImGui.EndChild();
    }

    private bool Matches(ImportedGlam g)
    {
        bool Has(string text) => text.Contains(search, StringComparison.OrdinalIgnoreCase);
        return search.Length == 0 || Has(g.Title) || Has(g.Author) || Has(g.Note) || g.Pieces.Any(p => Has(p.Name));
    }

    private void DrawTop()
    {
        ImGui.SetNextItemWidth(-430 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##url", "Paste an Eorzea collection link", ref url, 300);
        ImGui.SameLine();
        if (ImGui.Button("Fetch"))
        {
            if (EorzeaCollection.TryParseUrl(url, out var uri))
                Enqueue(uri, select: true);
            else
                Log("That is not an Eorzea collection glamour link. It should start with https://ffxiv.eorzeacollection.com/glamour/");
        }

        Tooltip("Downloads that outfit from ffxiv.eorzeacollection.com and saves it to your list.");
        ImGui.SameLine();
        var validLink = EorzeaCollection.TryParseUrl(url, out var link);
        ImGui.BeginDisabled(!validLink);
        if (ImGui.Button("Open in browser"))
            Dalamud.Utility.Util.OpenLink(link.ToString());
        ImGui.EndDisabled();
        Tooltip("Step 1 if Fetch is refused: opens the glamour in your own browser.");
        ImGui.SameLine();
        if (ImGui.Button("Load copied page"))
            FromClipboardPage();
        Tooltip("Step 2: in the browser press Ctrl+U, then Ctrl+A, Ctrl+C, come back here and click this.\nNothing is downloaded by the plugin; it only reads what you copied.");

        ImGui.Checkbox("Mass import: watch the clipboard", ref watch);
        if (ImGui.IsItemEdited() && watch)
            lastClipboard = ImGui.GetClipboardText() ?? ""; // whatever is copied right now is not imported
        Tooltip("While this is on, every Eorzea collection link you copy is fetched and saved automatically.\n" +
                "Only links to this site are used; the rest of your clipboard is ignored and never stored.\n" +
                "It switches off when the plugin reloads.");
        ImGui.SameLine();
        if (ImGui.Button("Import links in clipboard"))
        {
            var found = EnqueueLinks(ImGui.GetClipboardText() ?? "", select: false);
            if (found == 0)
                Log("No Eorzea collection links found in the clipboard.");
        }

        Tooltip("Copy a text with several links (one per line is fine), then click this.");
        ImGui.SameLine();
        if (ImGui.Button("Import share code"))
            ImportShareCode();
        Tooltip("A friend sent you a code starting with EC1-? Copy it, then click this to add that outfit to your list.");

        if (watch)
            ImGui.TextColored(new Vector4(0.5f, 0.9f, 0.5f, 1), "Watching the clipboard: copy glamour links one after another. Untick when finished.");
        int waiting;
        List<string> lines;
        lock (gate)
        {
            waiting = queued.Count;
            lines = recent.ToList();
        }

        if (waiting > 0)
            ImGui.TextUnformatted($"Importing... {waiting} left");
        foreach (var line in lines)
            ImGui.TextDisabled(line);
    }

    private void DrawDetail(ImportedGlam glam)
    {
        if (rowsFor != glam.Id)
        {
            rows = glam.Pieces
                .Select(p => new Row(
                    p,
                    plugin.Resolver.WearableByName(p.Name),
                    p.Dyes.Count > 0 ? plugin.Resolver.DyeIdByName(p.Dyes[0]) : (byte)0,
                    p.Dyes.Count > 1 ? plugin.Resolver.DyeIdByName(p.Dyes[1]) : (byte)0)
                { Candidates = plugin.Resolver.IdsByName(p.Name) })
                .ToList();
            rowsFor = glam.Id;
        }

        if (noteFor != glam.Id)
        {
            note = glam.Note;
            noteFor = glam.Id;
        }

        ImGui.TextColored(Ui.Accent, glam.Title);
        ImGui.TextDisabled($"by {glam.Author}   saved {glam.ImportedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}");

        plugin.Ownership.DrawSummary(rows.Where(r => r.Item != null).Select(r => r.Candidates.Count > 0 ? r.Candidates : [r.Item!.ItemId]), "pieces of this outfit");

        if (Ui.Primary("Try on all"))
            Wearing.TryOnSet(rows.Where(r => r.Item != null).Select(r => (r.Item!.ItemId, r.Dye1, r.Dye2)), plugin.Resolver, hideUnused);

        Tooltip("Puts every recognised piece, with its dyes, into the Fitting room as one outfit.");
        ImGui.SameLine();
        ImGui.Checkbox("Hide unused slots", ref hideUnused);
        Tooltip("Blanks the slots this outfit does not use (head, body, accessories...), so only the outfit shows.\nWithout it, what you are wearing stays visible in those slots.");
        ImGui.SameLine();
        if (ImGui.Button("Add all to wish list"))
        {
            var added = rows.Where(r => r.Item != null).Count(r => plugin.Database.AddWish(r.Item!.ItemId));
            Log($"Added {added} new item(s) to your wish list.");
        }

        ImGui.SameLine();
        if (ImGui.Button("Copy list"))
            ImGui.SetClipboardText(string.Join("\n", rows.Select(RowText)));
        ImGui.SameLine();
        if (ImGui.Button("Copy share code"))
        {
            ImGui.SetClipboardText(CollectionShareCode.Encode(new SharedGlam(
                glam.Title, glam.Author, glam.Url,
                rows.Select(r => new SharedPiece(r.Item?.ItemId ?? 0, r.Piece.SlotLabel, r.Piece.Name, r.Dye1, r.Dye2)).ToList())));
            Log("Share code copied. A friend can paste it with Import share code.");
        }

        Tooltip("One line of text for a friend: the outfit's title, author, link, items and dyes.\nNo note. Nothing is sent anywhere by the plugin.");
        ImGui.SameLine();
        if (ImGui.Button(glam.Favorite ? "Unfavorite" : "Favorite"))
            plugin.Database.SetFavorite(1, glam.Id, !glam.Favorite);
        Tooltip("Pins this outfit to the top of the list.");
        ImGui.SameLine();
        if (ImGui.Button("Copy to My glams"))
        {
            var items = rows.Where(r => r.Item != null).Select(r => (r.Item!.Gear, r.Item.ItemId, r.Dye1, r.Dye2)).ToList();
            plugin.MyGlams.AddCopy(glam.Title, "Copied from Eorzea collection", items);
            if (items.Count != rows.Count)
                Log($"Copied. {rows.Count - items.Count} piece(s) not found in game data were left out.");
        }

        Tooltip("Saves a copy of this outfit in My glams, with the same name, so you can swap items and dyes by hand.");
        ImGui.SameLine();
        Ui.FlagButton(plugin, 1, glam.Id, () => rows.Select(r => r.Item?.ItemId ?? 0u));
        ImGui.SameLine();
        ImGui.BeginDisabled(glam.Url.Length == 0);
        if (ImGui.Button("Copy link"))
            ImGui.SetClipboardText(glam.Url);
        ImGui.EndDisabled();
        ImGui.SameLine();
        var confirm = ImGui.GetIO().KeyCtrl;
        ImGui.BeginDisabled(!confirm);
        var delete = ImGui.Button("Delete");
        ImGui.EndDisabled();
        if (!confirm && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Hold Ctrl to delete.");
        if (delete)
        {
            plugin.Database.DeleteImport(glam.Id);
            selectedId = 0;
            return;
        }

        var missing = rows.Count(r => r.Item == null);
        if (missing > 0)
            ImGui.TextDisabled($"{missing} piece(s) were not found in the game data (shown without Try on).");

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint($"##importnote{glam.Id}", "Add a note...", ref note, 500))
            plugin.Database.SetImportNote(glam.Id, note);
        ImGui.Separator();

        if (ImGui.BeginChild("importrows", Vector2.Zero, false))
        {
            ImGui.BeginGroup();
            foreach (var row in rows)
                DrawRow(row);
            ImGui.EndGroup();
        }

        ImGui.EndChild();
    }

    private void DrawRow(Row row)
    {
        var id = $"{row.Piece.SlotLabel}{row.Piece.Name}";
        Ui.Card(() =>
        {
            Ui.Icon(row.Item?.Icon ?? 0, 36 * ImGuiHelpers.GlobalScale);

            ImGui.SameLine();
            ImGui.BeginGroup();
            if (search.Length > 0 && row.Piece.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                ImGui.TextColored(Ui.Accent, row.Piece.Name);
            else
                ImGui.TextUnformatted(row.Piece.Name);
            if (row.Item == null)
            {
                ImGui.SameLine();
                ImGui.TextDisabled("(not found in game data)");
            }
            else
            {
                ImGui.SameLine();
                plugin.Ownership.DrawStatus(row.Candidates.Count > 0 ? row.Candidates : [row.Item.ItemId]);
            }

            Ui.Tag(row.Item != null ? WishlistView.GroupName(row.Item.Gear) : row.Piece.SlotLabel);
            DrawDye(row.Dye1);
            DrawDye(row.Dye2);

            if (row.Item != null)
            {
                if (ImGui.SmallButton($"Try on##try{id}"))
                    Wearing.TryOnItem(row.Item.ItemId, row.Dye1, row.Dye2);
                Tooltip("Opens the Fitting room with this piece and its dyes.");
                ImGui.SameLine();
                if (ImGui.SmallButton($"Copy##copy{id}"))
                    ImGui.SetClipboardText(RowText(row));
                ImGui.SameLine();
                if (ImGui.SmallButton($"Allagan Tools##at{id}"))
                {
                    if (!Plugin.Commands.ProcessCommand($"/moreinfo {row.Item.ItemId}"))
                        Log("Allagan Tools is not installed or not enabled.");
                }

                ImGui.SameLine();
                if (ImGui.SmallButton($"Market board##mb{id}"))
                {
                    if (!Plugin.Commands.ProcessCommand($"/pmb {row.Item.ItemId}"))
                        Log("The Market board plugin (/pmb) is not installed or not enabled.");
                }

                Tooltip($"Opens {row.Item.Name} in the Market board plugin (/pmb).");
                shops.Button(row.Item.ItemId, id);
                ImGui.SameLine();
                var listed = plugin.Database.Wishes().Any(w => w.ItemId == row.Item.ItemId);
                ImGui.BeginDisabled(listed);
                if (ImGui.SmallButton($"{(listed ? "On wish list" : "Wish list")}##wish{id}"))
                    plugin.Database.AddWish(row.Item.ItemId);
                ImGui.EndDisabled();
                Ui.GetIt(plugin.Sources, row.Item.ItemId);
            }

            ImGui.EndGroup();
        });
    }

    private void DrawDye(byte id) => Ui.Dye(plugin.Resolver.Dye(id));

    private static string RowText(Row row)
    {
        var dyes = row.Piece.Dyes.Distinct().ToList();
        return $"{row.Piece.SlotLabel}: {row.Piece.Name}" + (dyes.Count > 0 ? $" ({string.Join(", ", dyes)})" : "");
    }

    private void ImportShareCode()
    {
        if (!CollectionShareCode.TryDecode(ImGui.GetClipboardText() ?? "", out var shared, out var error))
        {
            Log(error);
            return;
        }

        var pieces = shared.Pieces.Select(p =>
        {
            var item = p.ItemId != 0 ? plugin.Resolver.Wearable(p.ItemId) : null;
            var dyes = new[] { p.Dye1, p.Dye2 }.Select(d => plugin.Resolver.Dye(d)?.Name).OfType<string>().ToList();
            return new EcPiece(
                item != null ? WishlistView.GroupName(item.Gear).ToUpperInvariant() : p.Slot,
                item?.Name ?? p.Name,
                dyes);
        }).Where(p => p.Name.Length > 0).ToList();

        var existed = shared.Url.Length > 0 && plugin.Database.Imports().Any(i => i.Url == shared.Url);
        var saved = plugin.Database.AddImport(new ImportedGlam
        {
            Title = shared.Title,
            Author = shared.Author,
            Url = shared.Url,
            ImportedAtUtc = DateTime.UtcNow,
            Note = "Imported from a share code",
            Pieces = pieces,
        });
        selectedId = saved.Id;
        Log(existed ? $"Already saved: {saved.Title}" : $"Imported \"{shared.Title}\" from a share code.");
    }

    // ---- mass import ----

    /// <summary>Checks the clipboard twice a second while watching, and queues any new glamour links in it.</summary>
    private void WatchClipboard()
    {
        if (!watch || Environment.TickCount64 < nextPoll)
            return;
        nextPoll = Environment.TickCount64 + 500;

        var text = ImGui.GetClipboardText() ?? "";
        if (text == lastClipboard)
            return;
        lastClipboard = text;
        EnqueueLinks(text, select: false);
    }

    private int EnqueueLinks(string text, bool select)
    {
        if (text.Length > 200_000)
            return 0;
        var found = 0;
        foreach (Match match in LinkPattern.Matches(text).Take(MaxQueue))
        {
            if (!EorzeaCollection.TryParseUrl(match.Value, out var uri))
                continue;
            Enqueue(uri, select && found == 0);
            found++;
        }

        return found;
    }

    private void Enqueue(Uri uri, bool select)
    {
        var normal = EorzeaCollection.NormalUrl(uri);
        if (normal == null)
        {
            Log("That link has no glamour number in it.");
            return;
        }

        if (plugin.Database.Imports().FirstOrDefault(i => i.Url == normal) is { } existing)
        {
            if (select)
                selectedId = existing.Id;
            Log($"Already saved: {existing.Title}");
            return;
        }

        lock (gate)
        {
            if (queued.Count >= MaxQueue || !queued.Add(normal))
                return;
        }

        queue.Enqueue((normal, select));
        if (Interlocked.Exchange(ref working, 1) == 0)
            _ = Task.Run(Work);
    }

    private async Task Work()
    {
        var token = cancel.Token;
        try
        {
            while (!token.IsCancellationRequested && queue.TryDequeue(out var item))
            {
                try
                {
                    await Import(item.Url, item.Select, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception e)
                {
                    Plugin.Log.Warning(e, "Eorzea Collection fetch failed");
                    Log(e is HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests }
                        ? "The site refused the request. Use Open in browser, copy the page source, then Load copied page."
                        : $"Could not fetch {item.Url}: {e.Message}");
                }
                finally
                {
                    lock (gate)
                        queued.Remove(item.Url);
                }

                if (!queue.IsEmpty)
                    await Task.Delay(PauseBetweenRequests, token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Interlocked.Exchange(ref working, 0);
            // Something may have been queued just as the loop ended.
            if (!queue.IsEmpty && !token.IsCancellationRequested && Interlocked.Exchange(ref working, 1) == 0)
                _ = Task.Run(Work);
        }
    }

    private async Task Import(string pageUrl, bool select, CancellationToken token)
    {
        var api = EorzeaCollection.ApiUrl(new Uri(pageUrl))!;
        var glamour = EorzeaCollection.ParseAny(await Download(api, token));
        if (glamour == null)
        {
            Log($"No outfit found at {pageUrl}");
            return;
        }

        await Save(glamour, pageUrl, select, token);
    }

    private void FromClipboardPage()
    {
        var text = ImGui.GetClipboardText();
        if (string.IsNullOrEmpty(text) || text.Length > MaxPageBytes)
        {
            Log("The clipboard does not hold a page source.");
            return;
        }

        var glamour = EorzeaCollection.ParseAny(text);
        if (glamour == null)
            Log("No equipment list found on that page.");
        else
            _ = Task.Run(() => Save(glamour, glamour.Url, true, cancel.Token));
    }

    private Task Save(EcGlamour glamour, string link, bool select, CancellationToken token)
    {
        var saved = plugin.Database.AddImport(new ImportedGlam
        {
            Title = glamour.Title,
            Author = glamour.Author,
            Url = glamour.Url.Length > 0 ? glamour.Url : link,
            ImportedAtUtc = DateTime.UtcNow,
            Pieces = glamour.Pieces.ToList(),
        });
        if (select)
            selectedId = saved.Id;
        return Task.CompletedTask;
    }

    private async Task<string> Download(Uri start, CancellationToken token, string accept = "application/json")
    {
        var current = start;
        for (var hop = 0; hop < 4; hop++)
        {
            using var get = new HttpRequestMessage(HttpMethod.Get, current);
            get.Headers.Accept.Clear();
            get.Headers.Accept.ParseAdd(accept);
            using var response = await http.SendAsync(get, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                var target = next.IsAbsoluteUri ? next : new Uri(current, next);
                if (target.Scheme != Uri.UriSchemeHttps || !target.Host.Equals(EorzeaCollection.Host, StringComparison.OrdinalIgnoreCase))
                    throw new HttpRequestException("The site redirected somewhere unexpected, so it was not followed.");
                current = target;
                continue;
            }

            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxPageBytes)
                throw new HttpRequestException("The page is unexpectedly large.");
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            using var buffer = new System.IO.MemoryStream();
            var chunk = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(chunk, token)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxPageBytes)
                    throw new HttpRequestException("The page is unexpectedly large.");
            }

            return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
        }

        throw new HttpRequestException("Too many redirects.");
    }

    /// <summary>A short message under the buttons. Only the latest few are kept.</summary>
    private void Log(string text)
    {
        lock (gate)
        {
            recent.Add(text);
            if (recent.Count > 5)
                recent.RemoveAt(0);
        }
    }

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(text);
    }
}
