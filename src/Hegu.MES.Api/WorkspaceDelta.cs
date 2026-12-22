using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// The cache is an optimization only. It holds fingerprints and version vectors,
// never grant balances or row payloads. A miss rebuilds from the same SQL window.
sealed class WorkspaceDelta
{
    sealed record Snapshot(string Scope, string Vector, Dictionary<string, Guid[]> Sections);
    static readonly MemoryCache Cache = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });
    static readonly JsonSerializerOptions Wire = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static Guid Digest(string value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));
    readonly string scope;
    readonly string since;
    readonly Snapshot? baseline;

    public WorkspaceDelta(string since, object identity)
    {
        this.since = since;
        scope = Digest(JsonSerializer.Serialize(identity)).ToString("N");
        if (since.Length == 32 && Cache.TryGetValue<Snapshot>(since, out var hit) && hit?.Scope == scope)
            baseline = hit;
    }

    public string[] Prior => baseline?.Vector.Split('.') ?? [];

    // A range [offset, count] copies unchanged rows from the immutable base.
    // Row objects insert or replace. Omitted old positions are deletions.
    static List<object> Encode(JsonElement array, Guid[] previous, Guid[] current)
    {
        var positions = new Dictionary<Guid, int>();
        for (int i = 0; i < previous.Length; i++) positions[previous[i]] = i;
        var parts = new List<object>();
        int index = 0;
        foreach (var row in array.EnumerateArray())
        {
            if (!positions.TryGetValue(current[index++], out var position))
                parts.Add(row);
            else if (parts.LastOrDefault() is int[] range && range[0] + range[1] == position)
                range[1]++;
            else parts.Add(new[] { position, 1 });
        }
        return parts;
    }

    public string Render(string data, bool scoped)
    {
        using var document = JsonDocument.Parse(data);
        var root = document.RootElement;
        var vector = root.GetProperty("cursor").GetString()!;
        if (scoped)
            vector = Digest(root.GetProperty("access").GetRawText() + "|" + root.GetProperty("today").GetRawText()).ToString("N");
        var partial = baseline != null && (scoped ? baseline.Vector == vector : root.GetProperty("partial").GetBoolean());
        var next = partial ? new Dictionary<string, Guid[]>(baseline!.Sections) : new();
        var result = new Dictionary<string, object> {
            ["partial"] = partial, ["now"] = root.GetProperty("now"), ["today"] = root.GetProperty("today")
        };
        var delta = new Dictionary<string, List<object>>();
        bool changed = !partial || baseline!.Vector != vector;
        foreach (var field in root.EnumerateObject())
        {
            if (field.Name is "partial" or "now" or "today" or "cursor") continue;
            var value = field.Value;
            bool rows = value.ValueKind == JsonValueKind.Array &&
                value.EnumerateArray().All(x => x.ValueKind == JsonValueKind.Object);
            Guid[] hashes = rows ? value.EnumerateArray().Select(x => Digest(x.GetRawText())).ToArray()
                                 : [Digest(value.GetRawText())];
            if (next.TryGetValue(field.Name, out var old))
            {
                if (hashes.AsSpan().SequenceEqual(old)) continue;
                if (rows) delta[field.Name] = Encode(value, old, hashes);
                else result[field.Name] = value;
            }
            else result[field.Name] = value;
            next[field.Name] = hashes;
            changed = true;
        }
        var cursor = since;
        if (changed)
        {
            cursor = Guid.NewGuid().ToString("N");
            var size = 4096L + next.Sum(entry => 128L + 16L * entry.Value.Length);
            Cache.Set(cursor, new Snapshot(scope, vector, next),
                new MemoryCacheEntryOptions().SetSize(size).SetSlidingExpiration(TimeSpan.FromMinutes(10)));
        }
        result["cursor"] = cursor;
        if (partial) result["baseCursor"] = since;
        if (delta.Count > 0) result["delta"] = delta;
        return JsonSerializer.Serialize(result, Wire);
    }
}
