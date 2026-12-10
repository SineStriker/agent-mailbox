using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;

namespace AgentMailbox.Hub.Accounts;

/// <summary>
/// Checks user passwords and locks a user name after repeated failures, as specified in <c>docs/Review.md</c> section 2.
/// </summary>
/// <remarks>
/// <para>
/// After <see cref="MaxConsecutiveFailures"/> consecutive failures for one user name, every check of
/// that name returns <see cref="LoginOutcome.Locked"/> for <see cref="LockDuration"/>, even with the
/// correct password. Unknown user names are counted and locked in the same way, therefore the outcome
/// does not reveal whether a name exists.
/// </para>
/// <para>
/// A check of an unknown user name verifies the password against a placeholder hash with the default
/// iteration count, so that the response time does not reveal whether the name exists either.
/// </para>
/// <para>
/// The failure counters are kept in memory and reset when the hub restarts.
/// </para>
/// </remarks>
internal sealed class PasswordAuthenticator
{
    /// <summary>
    /// The number of consecutive failures that locks a user name.
    /// </summary>
    public const int MaxConsecutiveFailures = 5;

    /// <summary>
    /// The duration of a lock.
    /// </summary>
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The number of tracked user names above which expired entries are removed.
    /// </summary>
    private const int PruneThreshold = 10_000;

    private readonly HubStore _store;
    private readonly TimeProvider _time;
    private readonly Lazy<string> _placeholderHash = new(() => PasswordHasher.Hash(Guid.NewGuid().ToString()));
    private readonly Dictionary<string, FailureState> _failures = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes an authenticator.
    /// </summary>
    public PasswordAuthenticator(HubStore store, TimeProvider time)
    {
        _store = store;
        _time = time;
    }

    /// <summary>
    /// Checks <paramref name="password"/> for <paramref name="userName"/>.
    /// </summary>
    public LoginOutcome Check(string userName, string password)
    {
        DateTimeOffset now = _time.GetUtcNow();
        lock (_lock)
        {
            if (_failures.TryGetValue(userName, out FailureState? state) && state.LockedUntil > now)
            {
                return LoginOutcome.Locked;
            }
        }

        bool valid = Identifier.IsValid(userName) && password.Length <= ProtocolConstants.MaxPasswordLength;
        string? stored = valid ? _store.FindPasswordHash(userName) : null;
        bool matches = PasswordHasher.Verify(valid ? password : "", stored ?? _placeholderHash.Value) && stored is not null;

        lock (_lock)
        {
            if (matches)
            {
                _failures.Remove(userName);
                return LoginOutcome.Success;
            }

            if (!_failures.TryGetValue(userName, out FailureState? state))
            {
                if (_failures.Count >= PruneThreshold)
                {
                    Prune(now);
                }

                state = new FailureState();
                _failures[userName] = state;
            }

            state.Count++;
            if (state.Count >= MaxConsecutiveFailures)
            {
                state.Count = 0;
                state.LockedUntil = now + LockDuration;
            }

            return LoginOutcome.Failed;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (string name in _failures.Where(pair => pair.Value.LockedUntil <= now).Select(pair => pair.Key).ToList())
        {
            _failures.Remove(name);
        }
    }

    private sealed class FailureState
    {
        public int Count { get; set; }

        public DateTimeOffset LockedUntil { get; set; }
    }
}
