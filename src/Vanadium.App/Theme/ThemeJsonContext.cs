using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vanadium.App.Theme;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(UiPreferences))]
[JsonSerializable(typeof(CustomThemeJson))]
internal sealed partial class ThemeJsonContext : JsonSerializerContext;
