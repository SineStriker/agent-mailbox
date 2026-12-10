using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// The source-generated JSON context of review policies.
/// </summary>
/// <remarks>
/// <para>
/// Unknown properties are rejected because a misspelled condition such as <c>from_agnet</c> would
/// otherwise be ignored and widen the rule to every request.
/// </para>
/// <para>
/// Properties with a default value use <see langword="set"/> instead of <see langword="init"/>. The source
/// generator assigns every init-only property in one object initializer and overwrites the default of a
/// property missing from the document with <see langword="null"/>. An earlier version used init-only
/// properties and failed with a <see cref="NullReferenceException"/> on <c>{}</c>.
/// </para>
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true)]
[JsonSerializable(typeof(ReviewPolicy))]
internal sealed partial class ReviewPolicyJsonContext : JsonSerializerContext;
