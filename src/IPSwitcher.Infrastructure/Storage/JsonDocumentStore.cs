using System.Text.Json;
using System.Text.Json.Nodes;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Serialization;

namespace IPSwitcher.Infrastructure.Storage;

/// <summary>Stores one object as { "schemaVersion": n, "data": ... }.</summary>
/// <param name="migrations">
/// The entry at position 0 converts the data from version 1 to 2, the next one from 2 to 3, and so on.
/// The current version therefore is the number of migrations plus one.
/// </param>
public sealed class JsonDocumentStore<T>(string path, Func<T> createDefault, IReadOnlyList<Func<JsonNode, JsonNode>>? migrations = null)
    : IDocumentStore<T>
{
    private const string VersionProperty = "schemaVersion";
    private const string DataProperty = "data";

    private readonly IReadOnlyList<Func<JsonNode, JsonNode>> _migrations = migrations ?? [];

    private int CurrentVersion => _migrations.Count + 1;

    public async Task<LoadResult<T>> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return new(createDefault());
        }

        // I/O errors are passed on: the file may be fine and must not be replaced by defaults.
        var content = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        try
        {
            return new(Parse(path, content, _migrations));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            var preserved = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(path, preserved, overwrite: true);
            return new(createDefault(), preserved);
        }
    }

    public Task SaveAsync(T value, CancellationToken cancellationToken = default)
    {
        var document = new JsonObject
        {
            [VersionProperty] = CurrentVersion,
            [DataProperty] = JsonSerializer.SerializeToNode(value, JsonDefaults.Storage),
        };
        return AtomicFile.WriteAsync(path, JsonSerializer.SerializeToUtf8Bytes(document, JsonDefaults.Storage), cancellationToken);
    }

    /// <summary>Reads a document without any side effect on the file.</summary>
    internal static T Parse(string path, byte[] content, IReadOnlyList<Func<JsonNode, JsonNode>> migrations)
    {
        var currentVersion = migrations.Count + 1;

        // Parsing from a stream skips the byte order mark that some editors add.
        using var stream = new MemoryStream(content);
        var document = JsonNode.Parse(stream) as JsonObject ?? throw new JsonException("The document is not an object.");
        var version = document[VersionProperty]?.GetValue<int>() ?? throw new JsonException("The schema version is missing.");
        if (version > currentVersion)
        {
            throw new NewerSchemaException(path, version);
        }

        if (version < 1 || document[DataProperty] is not { } data)
        {
            throw new JsonException("The document is incomplete.");
        }

        for (; version < currentVersion; version++)
        {
            data = migrations[version - 1](data);
        }

        return data.Deserialize<T>(JsonDefaults.Storage) ?? throw new JsonException("The document is empty.");
    }
}
