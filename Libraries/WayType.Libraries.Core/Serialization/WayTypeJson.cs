using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using WayType.Libraries.Core.CustomDictionary;
using WayType.Libraries.Core.History;
using WayType.Libraries.Core.Prompts;
using WayType.Libraries.Core.Settings;
using WayType.Libraries.Core.SpeechCommands;

namespace WayType.Libraries.Core.Serialization;

public static class WayTypeJson
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    // Typed metadata so the config stores can use the JsonTypeInfo overloads, matching Spat. WayType
    // ships self-contained but not AOT-trimmed, so these resolve through the reflection resolver
    // rather than a source-generated context.
    public static JsonTypeInfo<AppSettings> AppSettingsInfo { get; } =
        (JsonTypeInfo<AppSettings>)Options.GetTypeInfo(typeof(AppSettings));

    public static JsonTypeInfo<List<TranscriptionPrompt>> PromptsInfo { get; } =
        (JsonTypeInfo<List<TranscriptionPrompt>>)Options.GetTypeInfo(typeof(List<TranscriptionPrompt>));

    public static JsonTypeInfo<List<CustomDictionaryEntry>> DictionaryInfo { get; } =
        (JsonTypeInfo<List<CustomDictionaryEntry>>)Options.GetTypeInfo(typeof(List<CustomDictionaryEntry>));

    public static JsonTypeInfo<List<SpeechCommand>> SpeechCommandsInfo { get; } =
        (JsonTypeInfo<List<SpeechCommand>>)Options.GetTypeInfo(typeof(List<SpeechCommand>));

    public static JsonTypeInfo<List<HistoryEntry>> HistoryInfo { get; } =
        (JsonTypeInfo<List<HistoryEntry>>)Options.GetTypeInfo(typeof(List<HistoryEntry>));

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            // The JsonTypeInfo accessors below call GetTypeInfo, which needs an explicit resolver;
            // a bare options instance leaves it null and only supplies a default during Serialize.
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };

        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));

        return options;
    }
}
