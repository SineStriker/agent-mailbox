using AgentMailbox.FileSystem.Paths;

namespace AgentMailbox.FileSystem.Tests.Paths;

public sealed class RelativePathTests
{
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("./")]
    public void Parse_RootForms_ReturnsRoot(string value)
    {
        Assert.True(RelativePath.Parse(value, windows: false).IsRoot);
    }

    [Theory]
    [InlineData("src/main.cs", new[] { "src", "main.cs" })]
    [InlineData("src/", new[] { "src" })]
    [InlineData("a b/c:d", new[] { "a b", "c:d" })]
    [InlineData("名前/ファイル.txt", new[] { "名前", "ファイル.txt" })]
    public void Parse_ValidPath_ReturnsSegments(string value, string[] segments)
    {
        Assert.Equal(segments, RelativePath.Parse(value, windows: false).Segments);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../etc/passwd")]
    [InlineData("src/../../etc")]
    [InlineData("src/..")]
    [InlineData("/etc/passwd")]
    [InlineData("//etc")]
    [InlineData("src//main.cs")]
    [InlineData("src/./main.cs")]
    [InlineData("..\\etc")]
    [InlineData("src\\main.cs")]
    [InlineData("src/\0/x")]
    [InlineData("src/\n")]
    public void Parse_EscapeOrMalformed_IsRejected(string value)
    {
        var ex = Assert.Throws<FileSystemException>(() => RelativePath.Parse(value, windows: false));
        Assert.Equal(FileSystemErrorCode.InvalidPath, ex.Code);
    }

    [Theory]
    [InlineData("file.txt:stream")]
    [InlineData("C:/Windows")]
    [InlineData("a*b")]
    [InlineData("name.")]
    [InlineData("name ")]
    [InlineData(".git./hooks/pre-commit")]
    [InlineData("GIT~1/hooks")]
    [InlineData("src/CLAUDE~1.MD")]
    public void Parse_WindowsRules_RejectAliasesAndStreams(string value)
    {
        var ex = Assert.Throws<FileSystemException>(() => RelativePath.Parse(value, windows: true));
        Assert.Equal(FileSystemErrorCode.InvalidPath, ex.Code);
    }

    [Theory]
    [InlineData("~backup/file")]
    [InlineData("a~b.txt")]
    public void Parse_WindowsRules_AcceptTildeWithoutDigit(string value)
    {
        Assert.False(RelativePath.Parse(value, windows: true).IsRoot);
    }

    [Fact]
    public void Parse_LongComponent_IsRejected()
    {
        var ex = Assert.Throws<FileSystemException>(() => RelativePath.Parse(new string('a', 256), windows: false));
        Assert.Equal(FileSystemErrorCode.InvalidPath, ex.Code);
    }

    [Fact]
    public void Parse_LongPath_IsRejected()
    {
        string value = string.Join('/', Enumerable.Repeat(new string('a', 200), 21));
        var ex = Assert.Throws<FileSystemException>(() => RelativePath.Parse(value, windows: false));
        Assert.Equal(FileSystemErrorCode.InvalidPath, ex.Code);
    }

    [Fact]
    public void ParentAndName_ReturnComponents()
    {
        RelativePath path = RelativePath.Parse("a/b/c", windows: false);
        Assert.Equal("c", path.Name);
        Assert.Equal("a/b", path.Parent.ToString());
        Assert.True(RelativePath.Root.Parent.IsRoot);
        Assert.Equal(".", RelativePath.Root.ToString());
    }

    [Fact]
    public void Append_DotDot_IsRejected()
    {
        Assert.Throws<FileSystemException>(() => RelativePath.Root.Append(".."));
        Assert.Throws<FileSystemException>(() => RelativePath.Root.Append("a/b"));
    }
}
