using System.Xml.Linq;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Checks the project dependencies that <c>docs/Development.md</c> fixes for security.
/// </summary>
/// <remarks>
/// The CLI and the hub must not reference the file operations at compile time, directly or through
/// another project, therefore only the daemon of the target machine can execute them. The check reads
/// the project files, because the compiler omits unused references from the assembly metadata.
/// </remarks>
public sealed class ProjectReferenceTests
{
    private static readonly string SourceDirectory = FindSourceDirectory();

    private static string FindSourceDirectory()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgentMailbox.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The test does not run below the src directory.");
    }

    private static HashSet<string> ReferencesOf(string project)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>([project]);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            XDocument document = XDocument.Load(Path.Combine(SourceDirectory, current, current + ".csproj"));
            foreach (XElement reference in document.Descendants("ProjectReference"))
            {
                string name = Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!);
                if (found.Add(name))
                {
                    pending.Push(name);
                }
            }
        }

        return found;
    }

    [Theory]
    [InlineData("AgentMailbox.Cli")]
    [InlineData("AgentMailbox.Hub")]
    public void CliAndHub_DoNotReferenceFileOperations(string project)
    {
        HashSet<string> references = ReferencesOf(project);
        Assert.Contains("AgentMailbox.Protocol", references);
        Assert.DoesNotContain("AgentMailbox.FileSystem", references);
        Assert.DoesNotContain("AgentMailbox.Foundation.IO", references);
    }

    [Theory]
    [InlineData("AgentMailbox.Foundation.IO")]
    [InlineData("AgentMailbox.Foundation.Security")]
    [InlineData("AgentMailbox.Foundation.Text")]
    public void FoundationLibraries_ReferenceNoProject(string project) => Assert.Empty(ReferencesOf(project));

    [Fact]
    public void Daemon_ReachesFileOperationsThroughFileSystem()
    {
        HashSet<string> references = ReferencesOf("AgentMailbox.Daemon");
        Assert.Contains("AgentMailbox.FileSystem", references);
        Assert.Contains("AgentMailbox.Foundation.IO", references);
    }
}
