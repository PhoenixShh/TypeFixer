using System.IO.Compression;
using System.Text.Json;

namespace TypeFlow.Core;

/// <summary>
/// Keyboard layout tables for the supported LCIDs (the Hebrew table is not part of the product).
/// Each table maps a character produced on the US English layout to the character produced by the
/// same physical key on the target layout. <see cref="Inverse"/> holds the reverse-direction result
/// for every distinct target character, including the duplicate-resolution order.
/// </summary>
public static class KeyboardMaps
{
    private static readonly Lazy<IReadOnlyDictionary<int, IReadOnlyDictionary<char, char>>> Lazy = new(() => Load("TypeFlow.Core.keyboard-maps.json.gz"));
    private static readonly Lazy<IReadOnlyDictionary<int, IReadOnlyDictionary<char, char>>> LazyInverse = new(() => Load("TypeFlow.Core.inverse-probes.json.gz"));

    public static IReadOnlyDictionary<int, IReadOnlyDictionary<char, char>> All => Lazy.Value;
    public static IReadOnlyDictionary<int, IReadOnlyDictionary<char, char>> Inverse => LazyInverse.Value;

    public static IReadOnlyDictionary<char, char>? ForLcid(int lcid) =>
        All.TryGetValue(lcid, out var map) ? map : null;

    public static IReadOnlyDictionary<char, char>? InverseForLcid(int lcid) =>
        Inverse.TryGetValue(lcid, out var map) ? map : null;

    /// <summary>Warms both lazy map tables on a background thread after startup.</summary>
    public static void Preload()
    {
        _ = Lazy.Value;
        _ = LazyInverse.Value;
    }

    private static IReadOnlyDictionary<int, IReadOnlyDictionary<char, char>> Load(string resourceName)
    {
        var assembly = typeof(KeyboardMaps).Assembly;
        using Stream? resource = assembly.GetManifestResourceStream(resourceName);
        if (resource is null)
            throw new InvalidOperationException("Embedded keyboard map resource is missing: " + resourceName);

        using var gzip = new GZipStream(resource, CompressionMode.Decompress);
        var root = JsonSerializer.Deserialize<JsonElement>(gzip);
        var result = new Dictionary<int, IReadOnlyDictionary<char, char>>();

        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                if (!item.TryGetProperty("lcid", out var lcidProp) || !item.TryGetProperty("probes", out var probes)) continue;
                int lcid = lcidProp.GetInt32();
                var map = new Dictionary<char, char>();
                foreach (var probe in probes.EnumerateArray())
                {
                    if (!probe.TryGetProperty("input", out var input) || !probe.TryGetProperty("output", out var output)) continue;
                    string from = input.GetString() ?? string.Empty;
                    string to = output.GetString() ?? string.Empty;
                    if (from.Length == 0) continue;
                    map[from[0]] = to.Length == 0 ? '\0' : to[0];
                }
                result[lcid] = map;
            }
            return result;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (!int.TryParse(property.Name, out int lcid)) continue;
            var map = new Dictionary<char, char>();
            foreach (var pair in property.Value.EnumerateObject())
            {
                if (pair.Name.Length == 0) continue;
                string to = pair.Value.GetString() ?? string.Empty;
                map[pair.Name[0]] = to.Length == 0 ? '\0' : to[0];
            }
            result[lcid] = map;
        }
        return result;
    }
}
