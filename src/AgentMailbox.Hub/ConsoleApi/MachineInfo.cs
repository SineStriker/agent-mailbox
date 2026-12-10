namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// Describes a machine that the logged-in user owns.
/// </summary>
/// <param name="Id">The machine identifier.</param>
/// <param name="Online">Whether the daemon of the machine is connected.</param>
/// <param name="PendingReviews">The number of pending review items of the machine.</param>
internal sealed record MachineInfo(string Id, bool Online, int PendingReviews);
