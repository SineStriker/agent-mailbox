using AgentMailbox.FileSystem.Paths;

namespace AgentMailbox.FileSystem.Tests.Paths;

public sealed class GlobTests
{
    private static bool Matches(string pattern, string path, bool ignoreCase = false) =>
        Glob.Parse(pattern, ignoreCase).IsMatch(RelativePath.Parse(path, windows: false));

    [Theory]
    [InlineData("*.py", "train.py", true)]
    [InlineData("*.py", "src/model/train.py", true)]
    [InlineData("*.py", "train.pyc", false)]
    [InlineData("train.?y", "src/train.py", true)]
    [InlineData("[abc]*.txt", "dir/b1.txt", true)]
    [InlineData("[!abc]*.txt", "dir/b1.txt", false)]
    [InlineData("[a-c]x", "bx", true)]
    [InlineData("[a-c]x", "dx", false)]
    [InlineData("[]]", "]", true)]
    public void NameOnlyPattern_MatchesLastComponent(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, Matches(pattern, path));
    }

    [Theory]
    [InlineData("src/*.py", "src/train.py", true)]
    [InlineData("src/*.py", "src/model/train.py", false)]
    [InlineData("src/*.py", "lib/src/train.py", false)]
    [InlineData("src/**/*.py", "src/train.py", true)]
    [InlineData("src/**/*.py", "src/a/b/train.py", true)]
    [InlineData(".git/hooks/**", ".git/hooks/pre-commit", true)]
    [InlineData(".git/hooks/**", ".git/hooks", true)]
    [InlineData(".git/hooks/**", ".git/config", false)]
    [InlineData("**/.ssh/**", "home/.ssh/id_rsa", true)]
    [InlineData("**/.ssh/**", ".ssh/id_rsa", true)]
    [InlineData("data/raw/", "data/raw", true)]
    public void PathPattern_MatchesFromRoot(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, Matches(pattern, path));
    }

    [Fact]
    public void IgnoreCase_MatchesRegardlessOfCase()
    {
        Assert.False(Matches("CLAUDE.md", "claude.MD"));
        Assert.True(Matches("CLAUDE.md", "claude.MD", ignoreCase: true));
        Assert.True(Matches("[A-C]x", "bX", ignoreCase: true));
    }

    [Fact]
    public void Root_NeverMatches()
    {
        Assert.False(Glob.Parse("**").IsMatch(RelativePath.Root));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/abs")]
    [InlineData("a//b")]
    [InlineData("[abc")]
    public void Parse_Malformed_Throws(string pattern)
    {
        Assert.Throws<ArgumentException>(() => Glob.Parse(pattern));
    }

    [Fact]
    public void PathologicalPattern_CompletesInLinearTime()
    {
        string pattern = string.Concat(Enumerable.Repeat("*a", 50)) + "b";
        string deepPattern = string.Join('/', Enumerable.Repeat("**", 50)) + "/b";
        string name = new('a', 255);
        string deepPath = string.Join('/', Enumerable.Repeat("a", 2_000));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(Matches(pattern, name));
        Assert.False(Matches(deepPattern, deepPath));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Matching took {watch.Elapsed}.");
    }
}
