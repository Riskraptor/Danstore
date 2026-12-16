using System.Text.Json.Serialization;
using DanStore.Core.Downloads;
using DanStore.Core.Feedback;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Settings;

namespace DanStore.Core.Serialization;

/// <summary>Compile-time JSON for everything DanStore saves (no reflection, so it works ahead-of-time compiled).</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(LibraryData))]
[JsonSerializable(typeof(DownloadState))]
[JsonSerializable(typeof(SavedQueue))]
[JsonSerializable(typeof(ReleaseManifest))]
[JsonSerializable(typeof(AppListExport))]
[JsonSerializable(typeof(FeedbackReport))]
[JsonSerializable(typeof(FeedbackOutboxFile))]
[JsonSerializable(typeof(FeedbackAnswer))]
[JsonSerializable(typeof(Sources.Catalog.CatalogDocument))]
internal sealed partial class CoreJson : JsonSerializerContext;
