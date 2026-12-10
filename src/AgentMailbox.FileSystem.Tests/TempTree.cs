using AgentMailbox.FileSystem.Roots;

namespace AgentMailbox.FileSystem.Tests;

/// <summary>
/// A temporary directory with a root directory and a sibling directory outside the root that holds a secret file.
/// </summary>
internal sealed class TempTree : IDisposable
{
    public const string Secret = "secret-outside-root";

    public TempTree()
    {
        Base = Directory.CreateTempSubdirectory("amb-fs-").FullName;
        RootPath = Path.Combine(Base, "root");
        OutsidePath = Path.Combine(Base, "outside");
        Directory.CreateDirectory(RootPath);
        Directory.CreateDirectory(OutsidePath);
        File.WriteAllText(Path.Combine(OutsidePath, "secret.txt"), Secret);
    }

    public string Base { get; }

    public string RootPath { get; }

    public string OutsidePath { get; }

    public string Write(string relative, string content)
    {
        string path = Path.Combine(RootPath, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public void Link(string relative, string target)
    {
        string path = Path.Combine(RootPath, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.CreateSymbolicLink(path, target);
    }

    public RootSet Roots(string? path = null, string read = "*") =>
        RootSet.Create([new RootOptions("repo", path ?? RootPath, [read], [], [])]);

    public FileRoot Root(string? path = null) => Roots(path).Get("repo", "ws1", RootAccess.Read);

    public FileRoot WritableRoot(string? path = null, bool allowRemove = false, params string[] denyExtra) =>
        RootSet.Create([new RootOptions("repo", path ?? RootPath, [], ["*"], denyExtra) { AllowRemove = allowRemove }])
            .Get("repo", "ws1", RootAccess.Write);

    public void Dispose()
    {
        Directory.Delete(Base, recursive: true);
    }
}
