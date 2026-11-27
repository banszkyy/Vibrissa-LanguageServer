using System.Text.Json.Serialization;

namespace Vibrissa.LanguageServer;

sealed class CompilerStatusNotificationArgs
{
    [JsonPropertyName("status")] public required string Status { get; set; }
    [JsonPropertyName("details")] public string? Details { get; set; }
}
