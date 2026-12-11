using System.Runtime.CompilerServices;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Marks a fact that applies to Unix only, and skips it on Windows before the test class is constructed.
/// </summary>
/// <remarks>
/// The SSH transport requires the local socket of the hub, which the hub does not provide on Windows, see <c>docs/Design.md</c> section 10.
/// </remarks>
internal sealed class UnixFactAttribute : FactAttribute
{
    /// <summary>
    /// Initializes the attribute, which records the source location of the test as <see cref="FactAttribute"/> does.
    /// </summary>
    public UnixFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "The test applies to Unix only.";
        }
    }
}

/// <summary>
/// Marks a theory that applies to Unix only, and skips it on Windows before the test class is constructed.
/// </summary>
internal sealed class UnixTheoryAttribute : TheoryAttribute
{
    /// <summary>
    /// Initializes the attribute, which records the source location of the test as <see cref="TheoryAttribute"/> does.
    /// </summary>
    public UnixTheoryAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "The test applies to Unix only.";
        }
    }
}
