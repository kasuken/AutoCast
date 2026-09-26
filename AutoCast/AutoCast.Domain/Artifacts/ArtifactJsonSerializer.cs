using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoCast.Domain.Artifacts;

/// <summary>
/// Serializes and deserializes <see cref="IArtifactDocument"/> artifacts to/from their canonical JSON
/// representation. Deserialization is strict: unknown fields, an unsupported schema version, and
/// business-rule violations all fail explicitly via <see cref="ArtifactContractException"/> rather
/// than silently accepting a malformed or drifted payload.
/// </summary>
public static class ArtifactJsonSerializer
{
    private const int SupportedSchemaVersion = 1;

    private static readonly JsonSerializerOptions Options = CreateOptions();

    /// <summary>Serializes <paramref name="artifact"/> to its canonical JSON representation.</summary>
    public static string Serialize<TArtifact>(TArtifact artifact)
        where TArtifact : IArtifactDocument
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return JsonSerializer.Serialize(artifact, Options);
    }

    /// <summary>
    /// Deserializes and validates <paramref name="json"/> as a <typeparamref name="TArtifact"/>.
    /// </summary>
    /// <exception cref="ArtifactContractException">
    /// The JSON is malformed or carries an unknown field, its schema version is unsupported, or the
    /// deserialized artifact fails <see cref="IArtifactDocument.Validate"/>.
    /// </exception>
    public static TArtifact Deserialize<TArtifact>(string json)
        where TArtifact : class, IArtifactDocument
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        TArtifact? artifact;
        try
        {
            artifact = JsonSerializer.Deserialize<TArtifact>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new ArtifactContractException([$"Artifact JSON is invalid: {exception.Message}"]);
        }

        if (artifact is null)
        {
            throw new ArtifactContractException(["Artifact JSON is invalid: the payload was empty."]);
        }

        if (artifact.SchemaVersion != SupportedSchemaVersion)
        {
            throw new ArtifactContractException([$"schemaVersion must be {SupportedSchemaVersion}."]);
        }

        artifact.Validate();
        return artifact;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
