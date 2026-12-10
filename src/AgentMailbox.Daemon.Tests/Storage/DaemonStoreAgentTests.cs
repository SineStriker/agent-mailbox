using AgentMailbox.Daemon.Storage;
using AgentMailbox.Protocol.Agents;
using AgentMailbox.Protocol.Local;

namespace AgentMailbox.Daemon.Tests.Storage;

public sealed class DaemonStoreAgentTests : IDisposable
{
    private static readonly DateTimeOffset First = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = First.AddHours(1);

    private readonly string _dir = Directory.CreateTempSubdirectory("amb-agents-").FullName;
    private readonly DaemonStore _store;

    public DaemonStoreAgentTests()
    {
        _store = new DaemonStore(Path.Combine(_dir, "daemon.db"));
    }

    public void Dispose()
    {
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void SetProfile_KeepsOmittedFields_ClearsEmptyFields_AndKeepsRegistrationTime()
    {
        _store.SetProfile(new AgentSetRequest("codex", Harness: "codex", Model: "gpt-x", Workdir: "/work"), First);

        AgentProfile changed = _store.SetProfile(new AgentSetRequest("codex", Model: "gpt-y", Workdir: ""), Later);

        Assert.Equal("codex", changed.Harness);
        Assert.Equal("gpt-y", changed.Model);
        Assert.Null(changed.Workdir);
        Assert.Equal(First, changed.RegisteredAt);
        Assert.Equal(Later, changed.UpdatedAt);
        Assert.Equal(changed, _store.GetProfile("codex"));
    }

    [Fact]
    public void ClearProfile_ReturnsRemovedProfile_AndKeepsWake()
    {
        _store.SetProfile(new AgentSetRequest("codex", Model: "gpt-x"), First);
        _store.SetWake("codex", new WakeCommand(["true"], "/", First));

        Assert.Equal("gpt-x", _store.ClearProfile("codex")?.Model);
        Assert.Null(_store.GetProfile("codex"));
        Assert.Null(_store.ClearProfile("codex"));
        Assert.NotNull(_store.GetWake("codex"));
    }

    [Fact]
    public void ReportedAgents_IncludesWakeOnlyAgents_AndOmitsLocalFields()
    {
        _store.SetProfile(new AgentSetRequest("codex", Harness: "codex", Description: "Runs benchmarks", Workdir: "/secret/work", Session: "session-secret"), First);
        _store.SetWake("dsh", new WakeCommand(["tmux", "send-keys", "wake-secret"], "/", First));

        IReadOnlyList<ReportedAgent> agents = _store.ReportedAgents();

        Assert.Equal(["codex", "dsh"], agents.Select(a => a.Name));
        Assert.Equal(new ReportedAgent("codex", "codex", Description: "Runs benchmarks", Wake: false, RegisteredAt: First, UpdatedAt: First), agents[0]);
        Assert.Equal(new ReportedAgent("dsh", Wake: true), agents[1]);
    }
}
