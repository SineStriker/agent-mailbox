using AgentMailbox.Hub.Review;

namespace AgentMailbox.Hub.Tests.Review;

public sealed class ReviewPolicyTests
{
    // The example of docs/Design.md section 7.2, including its comments.
    private const string DesignExample = """
        {
          "outbound": {
            "default": "auto",                                   // auto | review
            "rules": [
              { "match": { "from_agent": "dsh" }, "policy": "review" }
            ]
          },
          "inbound": {
            "default": "auto",
            "rules": [
              { "match": { "from_machine": "home-bob" }, "policy": "review" }
            ]
          }
        }
        """;

    [Fact]
    public void Parse_DesignExample_ReadsRules()
    {
        ReviewPolicy policy = ReviewPolicy.Parse(DesignExample);

        Assert.Equal(ReviewMode.Auto, policy.Outbound.Default);
        PolicyRule outbound = Assert.Single(policy.Outbound.Rules);
        Assert.Equal(("dsh", ReviewMode.Review), (outbound.Match.FromAgent, outbound.Policy));
        PolicyRule inbound = Assert.Single(policy.Inbound.Rules);
        Assert.Equal(("home-bob", ReviewMode.Review), (inbound.Match.FromMachine, inbound.Policy));
    }

    [Fact]
    public void Parse_EmptyObject_IsAllAuto()
    {
        ReviewPolicy policy = ReviewPolicy.Parse("{}");

        Assert.Equal(ReviewMode.Auto, policy.Outbound.Default);
        Assert.Equal(ReviewMode.Auto, policy.Inbound.Default);
        Assert.Empty(policy.Outbound.Rules);
    }

    [Fact]
    public void ToJson_RoundTrips()
    {
        ReviewPolicy policy = ReviewPolicy.Parse(DesignExample);

        ReviewPolicy reparsed = ReviewPolicy.Parse(policy.ToJson());

        Assert.Equal(policy.ToJson(), reparsed.ToJson());
        Assert.Contains("\"from_agent\": \"dsh\"", policy.ToJson(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "outbound": { "rules": [ { "match": { "from_agnet": "dsh" }, "policy": "review" } ] } }""", "from_agnet")]
    [InlineData("""{ "outbund": {} }""", "outbund")]
    [InlineData("""{ "outbound": { "default": "manual" } }""", "")]
    [InlineData("""{ "outbound": { "rules": [ { "match": {} } ] } }""", "policy")]
    [InlineData("""{ "inbound": { "rules": [ { "match": { "kind": "chat" }, "policy": "review" } ] } }""", "inbound.rules[0].match.kind")]
    [InlineData("""{ "inbound": { "rules": [ { "match": { "op": "exec" }, "policy": "review" } ] } }""", "inbound.rules[0].match.op")]
    [InlineData("""{ "inbound": { "rules": [ { "match": { "from_machine": "Home Bob" }, "policy": "review" } ] } }""", "from_machine")]
    [InlineData("""{ "inbound": { "rules": [ { "match": { "op": "fs_write" }, "policy": "auto" }, { "match": { "kind": "task" }, "policy": "review" } ] } }""", "inbound.rules[1].match can match only messages")]
    [InlineData("""{ "inbound": { "rules": [ { "match": { "to_agent": "codex", "op": "fs_write" }, "policy": "review" } ] } }""", "inbound.rules[0].match can match only messages")]
    [InlineData("""{ "inbound": { "rules": [ { "match": { "op": "message" }, "policy": "review" } ] } }""", "inbound.rules[0].match can match only messages")]
    [InlineData("null", "empty")]
    [InlineData("[]", "")]
    public void Parse_InvalidPolicy_Throws(string json, string expectedInMessage)
    {
        FormatException ex = Assert.Throws<FormatException>(() => ReviewPolicy.Parse(json));

        Assert.Contains(expectedInMessage, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_MessageFieldsInOutbound_AreAccepted()
    {
        ReviewPolicy policy = ReviewPolicy.Parse("""
            { "outbound": { "rules": [
                { "match": { "to_agent": "codex", "kind": "task" }, "policy": "review" },
                { "match": { "op": "message" }, "policy": "auto" } ] } }
            """);

        Assert.Equal(2, policy.Outbound.Rules.Count);
    }
}
