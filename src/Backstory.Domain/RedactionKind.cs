using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>A category of secret that can be masked.</summary>
/// <remarks>
/// The seven patterns masked in V1. The user-editable deny list is Week 2. Values
/// are wire data and must stay snake_case.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<RedactionKind>))]
public enum RedactionKind
{
    [JsonStringEnumMemberName("connection_string")] ConnectionString,
    [JsonStringEnumMemberName("bearer_token")] BearerToken,
    [JsonStringEnumMemberName("api_key")] ApiKey,
    [JsonStringEnumMemberName("url_credentials")] UrlCredentials,
    [JsonStringEnumMemberName("private_key")] PrivateKey,
    [JsonStringEnumMemberName("jwt")] Jwt,
    [JsonStringEnumMemberName("cloud_key")] CloudKey,
}
