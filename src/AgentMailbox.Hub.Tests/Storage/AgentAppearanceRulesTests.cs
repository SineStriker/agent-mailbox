using AgentMailbox.Hub.Storage;

namespace AgentMailbox.Hub.Tests.Storage;

public sealed class AgentAppearanceRulesTests
{
    [Fact]
    public void Normalize_TrimsTheNameAndTurnsEmptyValuesIntoNull()
    {
        Assert.Equal(new AgentAppearance("Claude", 2, "claude"), AgentAppearanceRules.Normalize("  Claude ", 2, "claude").Appearance);
        Assert.Equal(new AgentAppearance(null, 0, null), AgentAppearanceRules.Normalize(" ", 0, "").Appearance);
        Assert.Equal(new AgentAppearance(new string('x', 40), 7, null), AgentAppearanceRules.Normalize(new string('x', 40), 7, null).Appearance);
    }

    [Theory]
    [InlineData("x\u0001", 0, null)]
    [InlineData("41 characters long name..................", 0, null)]
    [InlineData(null, -1, null)]
    [InlineData(null, 8, null)]
    [InlineData(null, 0, "Claude")]
    [InlineData(null, 0, "../x")]
    [InlineData(null, 0, "claude\n")]
    [InlineData(null, 0, "a-very-long-icon-name-of-33-chars")]
    public void Normalize_RejectsInvalidValues(string? name, int color, string? icon)
    {
        (AgentAppearance? appearance, string? reason) = AgentAppearanceRules.Normalize(name, color, icon);

        Assert.Null(appearance);
        Assert.NotNull(reason);
    }
}
