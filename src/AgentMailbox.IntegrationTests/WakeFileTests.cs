using AgentMailbox.Cli.Commands;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the JSON file of <c>mailbox wake set --file</c>.
/// </summary>
public sealed class WakeFileTests
{
    private static readonly string Current = Path.GetFullPath(Path.GetTempPath());

    private static readonly string Absolute = OperatingSystem.IsWindows() ? @"C:\\work" : "/work";

    [Fact]
    public void TryParse_ReadsArgumentsLiterallyAndIgnoresRegistrationTime()
    {
        string json = $$"""{"arguments":["a b","it's","line\none",""],"working_directory":"{{Absolute}}","registered_at":"2026-12-11T10:00:00+00:00"}""";

        Assert.Null(WakeFile.TryParse(json, Current, out IReadOnlyList<string> arguments, out string directory));
        Assert.Equal(["a b", "it's", "line\none", ""], arguments);
        Assert.Equal(Absolute.Replace(@"\\", @"\", StringComparison.Ordinal), directory);
    }

    [Fact]
    public void TryParse_UsesCurrentDirectoryIfOmitted()
    {
        Assert.Null(WakeFile.TryParse("""{"arguments":["true"]}""", Current, out _, out string directory));
        Assert.Equal(Current, directory);
    }

    [Theory]
    [InlineData("", "not valid JSON")]
    [InlineData("[\"true\"]", "one JSON object")]
    [InlineData("{}", "\"arguments\" is required")]
    [InlineData("{\"arguments\":[]}", "\"arguments\" is required")]
    [InlineData("{\"arguments\":\"true\"}", "array of strings")]
    [InlineData("{\"arguments\":[\"true\",1]}", "array of strings")]
    [InlineData("{\"arguments\":[\"true\"],\"working_directory\":\"relative\"}", "absolute path")]
    [InlineData("{\"arguments\":[\"true\"],\"working_directory\":3}", "absolute path")]
    [InlineData("{\"arguments\":[\"true\"],\"env\":{}}", "Unknown key \"env\"")]
    public void TryParse_RejectsInvalidContent(string json, string reason)
    {
        string? error = WakeFile.TryParse(json, Current, out IReadOnlyList<string> arguments, out _);

        Assert.NotNull(error);
        Assert.Contains(reason, error, StringComparison.Ordinal);
        Assert.Empty(arguments);
    }

    [Fact]
    public void TryParse_RejectsFilesAbove64KiB()
    {
        string padding = new('x', WakeFile.MaxBytes);
        Assert.Contains("64 KiB", WakeFile.TryParse($$"""{"arguments":["{{padding}}"]}""", Current, out _, out _), StringComparison.Ordinal);
        Assert.Null(WakeFile.TryParse($$"""{"arguments":["{{padding[..(WakeFile.MaxBytes - 20)]}}"]}""", Current, out _, out _));
    }
}
