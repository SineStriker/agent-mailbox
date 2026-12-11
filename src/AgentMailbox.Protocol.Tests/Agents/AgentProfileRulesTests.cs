using System.Text.Json;

using AgentMailbox.Protocol.Agents;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Tests.Agents;

public sealed class AgentProfileRulesTests
{
    private static MachineInfo Info(ReportedAgent? agent = null, ReportedRoot? root = null) =>
        new(agent is null ? [] : [agent], root is null ? [] : [root], "1.0.0", "linux-x64");

    [Theory]
    [InlineData("claude-code", true)]
    [InlineData("claude-opus-5-5", true)]
    [InlineData("openai/gpt-x.1_b", true)]
    [InlineData("1.0.0+f5555a668cb9", true)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("new\nline", false)]
    [InlineData("模型", false)]
    public void IsToken_AcceptsOnlyRestrictedCharacters(string value, bool valid) => Assert.Equal(valid, AgentProfileRules.IsToken(value));

    [Fact]
    public void IsToken_RejectsMoreThan64Characters()
    {
        Assert.True(AgentProfileRules.IsToken(new string('a', 64)));
        Assert.False(AgentProfileRules.IsToken(new string('a', 65)));
    }

    [Theory]
    [InlineData("负责 GPU 基准测试", true)]
    [InlineData("line\nbreak", false)]
    [InlineData("escape\u001b[2J", false)]
    public void IsDescription_RejectsControlCharacters(string value, bool valid) => Assert.Equal(valid, AgentProfileRules.IsDescription(value));

    [Fact]
    public void IsDescription_RejectsMoreThanLimit()
    {
        Assert.True(AgentProfileRules.IsDescription(new string('x', AgentProfileRules.MaxDescriptionLength)));
        Assert.False(AgentProfileRules.IsDescription(new string('x', AgentProfileRules.MaxDescriptionLength + 1)));
    }

    [Fact]
    public void Validate_AcceptsValidReport()
    {
        MachineInfo info = Info(new ReportedAgent("codex", "codex", "0.9", "gpt-x", "Runs benchmarks", Wake: true), new ReportedRoot("repo", ["*"], ["ws1"], false));

        Assert.Null(AgentProfileRules.Validate(info));
    }

    [Theory]
    [InlineData("Bad Name", null, null)]
    [InlineData("codex", "bad harness", null)]
    [InlineData("codex", null, "line\nbreak")]
    public void Validate_RejectsInvalidAgent(string name, string? harness, string? description) =>
        Assert.NotNull(AgentProfileRules.Validate(Info(new ReportedAgent(name, harness, Description: description))));

    [Fact]
    public void Validate_RejectsDuplicateAgentsInvalidRootsAndVersions()
    {
        var agent = new ReportedAgent("codex");
        Assert.NotNull(AgentProfileRules.Validate(new MachineInfo([agent, agent], [], "1.0.0", "linux-x64")));
        Assert.NotNull(AgentProfileRules.Validate(Info(root: new ReportedRoot("../etc", [], [], false))));
        Assert.NotNull(AgentProfileRules.Validate(Info(root: new ReportedRoot("repo", ["Bad Machine"], [], false))));
        Assert.NotNull(AgentProfileRules.Validate(Info() with { DaemonVersion = "1.0 beta" }));
        Assert.NotNull(AgentProfileRules.Validate(Info() with { Agents = [.. Enumerable.Range(0, AgentProfileRules.MaxAgents + 1).Select(i => new ReportedAgent($"a{i}"))] }));
    }

    [Fact]
    public void MachineInfoFrame_RoundTrips()
    {
        Frame frame = new MachineInfoFrame(Info(new ReportedAgent("codex", Model: "gpt-x", Wake: true), new ReportedRoot("repo", ["*"], [], true)));

        string json = JsonSerializer.Serialize(frame, ProtocolJsonContext.Default.Frame);
        MachineInfoFrame back = Assert.IsType<MachineInfoFrame>(JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.Frame));

        Assert.StartsWith("""{"type":"machine.info","info":{"agents":[{"name":"codex",""", json, StringComparison.Ordinal);
        Assert.Contains("\"allow_remove\":true", json, StringComparison.Ordinal);
        Assert.Equal("gpt-x", back.Info.Agents[0].Model);
        Assert.True(back.Info.Agents[0].Wake);
    }

    [Fact]
    public void DirectoryResponse_OfMachineWithoutReport_RoundTrips()
    {
        Frame frame = new DirectoryResponseFrame("r1", [new DirectoryMachine("lab3", false, [], [])]);

        string json = JsonSerializer.Serialize(frame, ProtocolJsonContext.Default.Frame);
        DirectoryResponseFrame back = Assert.IsType<DirectoryResponseFrame>(JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.Frame));

        Assert.DoesNotContain("reported_at", json, StringComparison.Ordinal);
        Assert.Null(Assert.Single(back.Machines).ReportedAt);
    }

    [Fact]
    public void AgentResponse_WithPartialProfile_RoundTrips()
    {
        var at = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        LocalResponse response = new AgentResponse("codex", new AgentProfile(at, at, Model: "gpt-x"), Wake: true);

        string json = JsonSerializer.Serialize(response, ProtocolJsonContext.Default.LocalResponse);
        AgentResponse back = Assert.IsType<AgentResponse>(JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.LocalResponse));

        Assert.DoesNotContain("harness", json, StringComparison.Ordinal);
        Assert.Equal(new AgentProfile(at, at, Model: "gpt-x"), back.Profile);
    }
}
