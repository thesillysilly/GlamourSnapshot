using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Ipc;

namespace GlamourSnapshot;

/// <summary>
/// Lets other plugins flag items with the same red dot the wish list uses (loot window, Market board, vendors).
/// Each plugin flags under its own source name, e.g. "BisTracker:RPR:2.49 Relic"; setting a source again replaces
/// its items, and an empty list clears it. Flags are kept in the database under their own kind, apart from glam flags.
///
/// IPC (all on the local game client, nothing goes online):
///   GlamourSnapshot.ApiVersion        Func&lt;int&gt;                     returns the API version (1)
///   GlamourSnapshot.SetFlags.V1       Func&lt;string, uint[], int&gt;     flags items for a source, returns how many are flagged
///   GlamourSnapshot.ClearFlags.V1     Action&lt;string&gt;                 clears a source's flags
/// </summary>
internal sealed class FlagApi : IDisposable
{
    /// <summary>Flag kind for items flagged by other plugins (0 = snapped glam, 1 = Eorzea Collection outfit, 2 = My glam).</summary>
    public const int ExternalKind = 3;
    public const int Version = 1;

    private const string NameKeyPrefix = "external-flag-name-";

    private readonly Database database;
    private readonly ICallGateProvider<int> apiVersion;
    private readonly ICallGateProvider<string, uint[], int> setFlags;
    private readonly ICallGateProvider<string, object> clearFlags;

    public FlagApi(Database database)
    {
        this.database = database;

        apiVersion = Plugin.Interface.GetIpcProvider<int>("GlamourSnapshot.ApiVersion");
        apiVersion.RegisterFunc(() => Version);

        setFlags = Plugin.Interface.GetIpcProvider<string, uint[], int>("GlamourSnapshot.SetFlags.V1");
        setFlags.RegisterFunc(Set);

        clearFlags = Plugin.Interface.GetIpcProvider<string, object>("GlamourSnapshot.ClearFlags.V1");
        clearFlags.RegisterAction(Clear);
    }

    /// <summary>Flags <paramref name="items"/> for <paramref name="source"/>, replacing what it flagged before.</summary>
    public int Set(string source, uint[] items)
    {
        if (string.IsNullOrWhiteSpace(source))
            return 0;
        int id = StableId(source);
        var list = (items ?? []).Select(ItemResolver.Normalise).Where(i => i != 0).Distinct().ToList();
        database.SetFlags(ExternalKind, id, list);
        database.SetSetting(NameKeyPrefix + id, list.Count > 0 ? source : "");
        return list.Count;
    }

    public void Clear(string source)
    {
        if (!string.IsNullOrWhiteSpace(source))
            Set(source, []);
    }

    /// <summary>Every source that currently has flags, with its item count (for the Settings tab).</summary>
    public List<(int Id, string Name, int Count)> Sources()
        => database.FlagIds(ExternalKind)
            .Select(id => (id, Name: database.GetSetting(NameKeyPrefix + id, $"#{id}"), Count: database.FlagCount(ExternalKind, id)))
            .Where(s => s.Count > 0)
            .OrderBy(s => s.Name)
            .ToList();

    /// <summary>Removes one source's flags from the Settings tab.</summary>
    public void Clear(int id)
    {
        database.SetFlags(ExternalKind, id, []);
        database.SetSetting(NameKeyPrefix + id, "");
    }

    public void Dispose()
    {
        apiVersion.UnregisterFunc();
        setFlags.UnregisterFunc();
        clearFlags.UnregisterAction();
    }

    /// <summary>Same number for the same name on every run (string.GetHashCode changes between runs).</summary>
    private static int StableId(string source)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in source)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return (int)(hash & 0x7FFFFFFF);
        }
    }
}
