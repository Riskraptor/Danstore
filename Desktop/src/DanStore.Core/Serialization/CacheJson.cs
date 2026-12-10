using System.Text.Json.Serialization;
using DanStore.Core.Store;

namespace DanStore.Core.Serialization;

/// <summary>Compile-time JSON for Store answers kept in <see cref="ResponseCache"/>.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(AppCollection))]
[JsonSerializable(typeof(List<ProductSummary>))]
[JsonSerializable(typeof(List<StoreCategory>))]
[JsonSerializable(typeof(CategoryCheck))]
internal sealed partial class CacheJson : JsonSerializerContext;
