using AgentMailbox.Hub.Review;

namespace AgentMailbox.Hub.Tests.Review;

public sealed class PolicyMatchTests
{
    private static readonly PolicyRequest Request = new(
        "home-bob", "claude", new HashSet<string> { "codex", "dsh" }, "task", PolicyRequest.MessageOp);

    [Fact]
    public void Matches_EmptyCondition_MatchesEveryRequest()
    {
        Assert.True(new PolicyMatch().Matches(Request));
    }

    [Fact]
    public void Matches_AllFieldsMustMatch()
    {
        Assert.True(new PolicyMatch { FromMachine = "home-bob", Kind = "task" }.Matches(Request));
        Assert.False(new PolicyMatch { FromMachine = "home-bob", Kind = "question" }.Matches(Request));
        Assert.False(new PolicyMatch { FromMachine = "ws1", Kind = "task" }.Matches(Request));
    }

    [Theory]
    [InlineData("codex", true)]
    [InlineData("dsh", true)]
    [InlineData("claude", false)]
    public void Matches_ToAgent_MatchesAnyRecipientInScope(string toAgent, bool expected)
    {
        Assert.Equal(expected, new PolicyMatch { ToAgent = toAgent }.Matches(Request));
    }

    [Fact]
    public void Matches_Op_ComparesOperation()
    {
        Assert.True(new PolicyMatch { Op = "message" }.Matches(Request));
        Assert.False(new PolicyMatch { Op = "fs_write" }.Matches(Request));
    }
}
