using AgentMailbox.Hub.Review;

namespace AgentMailbox.Hub.Tests.Review;

public sealed class PolicySetTests
{
    private static PolicyRequest Request(string fromAgent = "claude", params string[] toAgents) =>
        new("ws1", fromAgent, toAgents.Length == 0 ? new HashSet<string> { "codex" } : toAgents.ToHashSet(), "task", PolicyRequest.MessageOp);

    [Fact]
    public void Evaluate_NoMatchingRule_ReturnsDefault()
    {
        var set = new PolicySet
        {
            Default = ReviewMode.Review,
            Rules = [new PolicyRule { Match = new PolicyMatch { FromAgent = "dsh" }, Policy = ReviewMode.Auto }],
        };

        Assert.Equal(ReviewMode.Review, set.Evaluate(Request("claude")));
    }

    [Fact]
    public void Evaluate_FirstMatchingRuleApplies()
    {
        var set = new PolicySet
        {
            Rules =
            [
                new PolicyRule { Match = new PolicyMatch { FromAgent = "dsh" }, Policy = ReviewMode.Review },
                new PolicyRule { Match = new PolicyMatch(), Policy = ReviewMode.Auto },
            ],
        };

        Assert.Equal(ReviewMode.Review, set.Evaluate(Request("dsh")));
        Assert.Equal(ReviewMode.Auto, set.Evaluate(Request("claude")));
    }
}
