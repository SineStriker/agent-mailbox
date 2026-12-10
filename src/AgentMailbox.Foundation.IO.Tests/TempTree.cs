namespace AgentMailbox.Foundation.IO.Tests;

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

    public void Dispose()
    {
        Directory.Delete(Base, recursive: true);
    }
}
