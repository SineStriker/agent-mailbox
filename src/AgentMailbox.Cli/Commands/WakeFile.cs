using System.Text;
using System.Text.Json;

namespace AgentMailbox.Cli.Commands;

/// <summary>
/// Parses the JSON file of <c>mailbox wake set --file</c>, see <c>docs/Design.md</c> section 9.1.
/// </summary>
/// <remarks>
/// The format is the <c>command</c> object of <c>mailbox wake show --json</c>, therefore a shown registration can be saved, edited and registered again.
/// </remarks>
internal static class WakeFile
{
    /// <summary>
    /// The largest accepted file, in bytes of UTF-8.
    /// </summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>
    /// Parses <paramref name="json"/>.
    /// </summary>
    /// <param name="json">The content of the file.</param>
    /// <param name="currentDirectory">The working directory if the file has none.</param>
    /// <param name="arguments">The program and its arguments.</param>
    /// <param name="workingDirectory">The working directory of the command.</param>
    /// <returns><see langword="null"/> if the content is valid, otherwise the reason.</returns>
    public static string? TryParse(string json, string currentDirectory, out IReadOnlyList<string> arguments, out string workingDirectory)
    {
        arguments = [];
        workingDirectory = currentDirectory;
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            return $"The file exceeds {MaxBytes / 1024} KiB.";
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return $"The file is not valid JSON: {ex.Message}";
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return "The file must contain one JSON object.";
            }

            List<string>? parsed = null;
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "arguments":
                        if (property.Value.ValueKind != JsonValueKind.Array || property.Value.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
                        {
                            return "\"arguments\" must be an array of strings.";
                        }

                        parsed = [.. property.Value.EnumerateArray().Select(e => e.GetString()!)];
                        break;
                    case "working_directory":
                        if (property.Value.ValueKind != JsonValueKind.String || !Path.IsPathFullyQualified(property.Value.GetString()!))
                        {
                            return "\"working_directory\" must be an absolute path.";
                        }

                        workingDirectory = property.Value.GetString()!;
                        break;
                    case "registered_at":
                        // Present in the output of 'wake show --json'; the daemon sets the time of the new registration.
                        break;
                    default:
                        return $"Unknown key \"{property.Name}\". The file accepts \"arguments\" and \"working_directory\".";
                }
            }

            if (parsed is null || parsed.Count == 0)
            {
                return "\"arguments\" is required and must contain the program.";
            }

            arguments = parsed;
            return null;
        }
    }
}
