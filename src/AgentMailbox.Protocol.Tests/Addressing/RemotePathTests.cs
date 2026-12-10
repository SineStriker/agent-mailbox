using AgentMailbox.Protocol.Addressing;

namespace AgentMailbox.Protocol.Tests.Addressing;

public sealed class RemotePathTests
{
    [Theory]
    [InlineData("gpu2:repo/src/train.py", "gpu2", "repo", "src/train.py")]
    [InlineData("gpu2:repo", "gpu2", "repo", ".")]
    [InlineData("gpu2:repo/", "gpu2", "repo", ".")]
    [InlineData(":repo/a", "", "repo", "a")]
    [InlineData("gpu2:repo/a:b", "gpu2", "repo", "a:b")]
    public void TryParse_Valid_ReturnsParts(string text, string machine, string root, string path)
    {
        Assert.Equal(new RemotePath(machine, root, path), RemotePath.TryParse(text));
    }

    [Theory]
    [InlineData("repo/src")]
    [InlineData("gpu2:")]
    [InlineData("GPU2:repo")]
    [InlineData("gpu2:Repo/a")]
    [InlineData("/home/u:repo")]
    public void TryParse_Invalid_ReturnsNull(string text)
    {
        Assert.Null(RemotePath.TryParse(text));
    }

    [Fact]
    public void WithMachine_FillsOnlyLocal()
    {
        Assert.Equal("ws1:repo/a", RemotePath.TryParse(":repo/a")!.WithMachine("ws1").ToString());
        Assert.Equal("gpu2:repo", RemotePath.TryParse("gpu2:repo")!.WithMachine("ws1").ToString());
    }
}
