using System.Text.Json;
using System.Text.Json.Serialization;
using NetNote.Core.Models;

namespace NetNote.Data.TypeHandlers;

/// <summary>
/// Converts BlockProps to and from the JSON stored in blocks.props.
/// Uses source-generated serialization (no reflection), so it works with NativeAOT.
/// </summary>
internal static class BlockPropsJson
{
    public static string Serialize(BlockProps props) =>
        JsonSerializer.Serialize(props, BlockPropsJsonContext.Default.BlockProps);

    public static BlockProps Deserialize(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? BlockProps.Empty
            : JsonSerializer.Deserialize(json, BlockPropsJsonContext.Default.BlockProps) ?? BlockProps.Empty;
}

// The compiler generates the serialization code for BlockProps from this declaration.
// Unset (null) fields are left out, so a paragraph stores "{}" and a todo stores {"checked":false}.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BlockProps))]
internal partial class BlockPropsJsonContext : JsonSerializerContext;
