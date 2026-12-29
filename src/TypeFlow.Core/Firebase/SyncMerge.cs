using System.Text.Json;
using System.Text.Json.Nodes;

namespace TypeFlow.Core;

/// <summary>Pure three-way merge logic for E2E encrypted sync payloads.</summary>
public static class SyncMerge
{
    public const int MaxSnippets = SnippetStore.MaxItems;
    public const int MaxSnippetLength = SnippetStore.MaxTextLength;

    public static SyncableSettings MergeSettings(SyncableSettings baseSettings, SyncableSettings local, SyncableSettings remote)
    {
        ArgumentNullException.ThrowIfNull(baseSettings);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(remote);
        JsonObject baseMap = ToObject(baseSettings);
        JsonObject localMap = ToObject(local);
        JsonObject remoteMap = ToObject(remote);
        var merged = new JsonObject();
        foreach (string key in localMap.Select(p => p.Key).ToArray())
        {
            JsonNode? baseValue = baseMap[key];
            JsonNode? localValue = localMap[key];
            JsonNode? remoteValue = remoteMap[key];
            bool localChanged = !JsonNode.DeepEquals(localValue, baseValue);
            merged[key] = localChanged ? localValue?.DeepClone() : remoteValue?.DeepClone();
        }
        SyncableSettings? result = merged.Deserialize<SyncableSettings>(SyncJson.Options);
        return result ?? new SyncableSettings();
    }

    public static List<string> MergeSnippets(
        IReadOnlyList<string>? baseSnippets,
        IReadOnlyList<string>? local,
        IReadOnlyList<string>? remote)
    {
        List<string> baseList = Clean(baseSnippets);
        List<string> localList = Clean(local);
        List<string> remoteList = Clean(remote);

        var baseSet = new HashSet<string>(baseList, StringComparer.Ordinal);
        var localSet = new HashSet<string>(localList, StringComparer.Ordinal);
        var remoteSet = new HashSet<string>(remoteList, StringComparer.Ordinal);

        // An item is removed if either side deleted something that existed in the base snapshot.
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (string item in baseList)
        {
            if (!localSet.Contains(item) || !remoteSet.Contains(item)) removed.Add(item);
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void TryAdd(string item)
        {
            if (result.Count >= MaxSnippets || removed.Contains(item) || !seen.Add(item)) return;
            result.Add(item);
        }

        foreach (string item in baseList) TryAdd(item);
        foreach (string item in localList) if (!baseSet.Contains(item)) TryAdd(item);
        foreach (string item in remoteList) if (!baseSet.Contains(item)) TryAdd(item);
        // Fill remaining space with items both sides still have but that were not in base (e.g. edits).
        foreach (string item in localList) TryAdd(item);
        foreach (string item in remoteList) TryAdd(item);
        return result;
    }

    /// <summary>Merge used when a device links an account that already has cloud data and the user chose "merge".</summary>
    public static SyncPayload MergeInitial(SyncPayload local, SyncPayload remote)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(remote);
        // Treat defaults as the common ancestor: fields still at their default on this device keep
        // the remote value; locally customised fields win. Snippets are unioned.
        SyncableSettings settings = MergeSettings(new SyncableSettings(), local.Settings, remote.Settings);
        List<string> snippets = MergeSnippets(null, local.Snippets, remote.Snippets);
        return new SyncPayload
        {
            Settings = settings,
            Snippets = snippets,
            UpdatedAtUtc = string.IsNullOrWhiteSpace(remote.UpdatedAtUtc) ? local.UpdatedAtUtc : remote.UpdatedAtUtc,
            DeviceId = remote.DeviceId
        };
    }

    public static SyncPayload Merge(SyncPayload basePayload, SyncPayload local, SyncPayload remote)
    {
        ArgumentNullException.ThrowIfNull(basePayload);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(remote);
        return new SyncPayload
        {
            Settings = MergeSettings(basePayload.Settings, local.Settings, remote.Settings),
            Snippets = MergeSnippets(basePayload.Snippets, local.Snippets, remote.Snippets),
            UpdatedAtUtc = string.IsNullOrWhiteSpace(remote.UpdatedAtUtc) ? local.UpdatedAtUtc : remote.UpdatedAtUtc,
            DeviceId = remote.DeviceId
        };
    }

    public static SyncPayload ClonePayload(SyncPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        SyncableSettings settings = payload.Settings is null
            ? new SyncableSettings()
            : JsonSerializer.Deserialize<SyncableSettings>(JsonSerializer.SerializeToUtf8Bytes(payload.Settings, SyncJson.Options), SyncJson.Options) ?? new SyncableSettings();
        return new SyncPayload
        {
            Settings = settings,
            Snippets = new List<string>(payload.Snippets ?? new List<string>()),
            UpdatedAtUtc = payload.UpdatedAtUtc ?? string.Empty,
            DeviceId = payload.DeviceId ?? string.Empty
        };
    }

    public static bool PayloadEquals(SyncPayload? left, SyncPayload? right)    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        if (!JsonNode.DeepEquals(ToObject(left.Settings), ToObject(right.Settings))) return false;
        List<string> a = Clean(left.Snippets);
        List<string> b = Clean(right.Snippets);
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
        return true;
    }

    public static bool SettingsEqual(SyncableSettings? left, SyncableSettings? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        return JsonNode.DeepEquals(ToObject(left), ToObject(right));
    }

    public static List<string> Clean(IReadOnlyList<string>? snippets)
    {
        var clean = new List<string>();
        if (snippets is null) return clean;
        foreach (string raw in snippets)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string oneLine = SnippetStore.Collapse(raw);
            if (oneLine.Length > MaxSnippetLength) oneLine = oneLine[..MaxSnippetLength];
            clean.Add(oneLine);
            if (clean.Count >= MaxSnippets) break;
        }
        return clean;
    }

    private static JsonObject ToObject(SyncableSettings settings) =>
        JsonSerializer.SerializeToNode(settings, SyncJson.Options)?.AsObject()
        ?? throw new InvalidOperationException("Could not serialize sync settings.");
}
