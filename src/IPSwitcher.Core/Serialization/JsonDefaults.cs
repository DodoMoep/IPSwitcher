using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IPSwitcher.Core.Serialization;

public static class JsonDefaults
{
    /// <summary>For files. Unknown members are ignored so that additive changes stay compatible.</summary>
    public static JsonSerializerOptions Storage { get; } = Create(JsonUnmappedMemberHandling.Skip, indented: true);

    /// <summary>For messages between app and helper. Anything unexpected is rejected.</summary>
    public static JsonSerializerOptions Strict { get; } = Create(JsonUnmappedMemberHandling.Disallow, indented: false);

    private static JsonSerializerOptions Create(JsonUnmappedMemberHandling unmapped, bool indented)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = unmapped,
            RespectNullableAnnotations = true,
            IgnoreReadOnlyProperties = true,
            WriteIndented = indented,

            // The output never ends up in HTML; umlauts in profile names should stay readable.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
