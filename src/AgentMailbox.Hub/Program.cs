using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Authentication;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;

namespace AgentMailbox.Hub;

/// <summary>
/// The entry point of <c>mailbox-hub</c>.
/// </summary>
internal static class Program
{
    private const string Usage = """
        Usage:
          mailbox-hub serve [--data <dir>] [--urls <urls>]
          mailbox-hub machine add <machine-id> [--data <dir>]
          mailbox-hub machine list [--data <dir>]
          mailbox-hub machine remove <machine-id> [--data <dir>]
          mailbox-hub user add|passwd <user> [--data <dir>]
          mailbox-hub user list [--data <dir>]
          mailbox-hub user remove <user> [--data <dir>]
          mailbox-hub owner add|remove <machine-id> <user> [--data <dir>]
          mailbox-hub owner list [<machine-id>] [--data <dir>]
          mailbox-hub policy show <machine-id> [--data <dir>]
          mailbox-hub policy set <machine-id> <file|-> [--data <dir>]

        Options:
          --data <dir>    Data directory. Default: $XDG_DATA_HOME/agent-mailbox/hub
          --urls <urls>   Listening URLs. Default: http://127.0.0.1:8765

        Passwords are read from the terminal without echo, or as one line from redirected standard input.
        """;

    private static async Task<int> Main(string[] args)
    {
        var positional = new List<string>();
        string dataDirectory = HubOptions.DefaultDataDirectory();
        string urls = HubOptions.DefaultUrls;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--data" when i + 1 < args.Length:
                    dataDirectory = args[++i];
                    break;
                case "--urls" when i + 1 < args.Length:
                    urls = args[++i];
                    break;
                case "-h" or "--help":
                    Console.WriteLine(Usage);
                    return 0;
                default:
                    positional.Add(args[i]);
                    break;
            }
        }

        var options = new HubOptions(Path.GetFullPath(dataDirectory), urls);
        switch (positional)
        {
            case ["serve"]:
                await using (WebApplication app = HubApplication.Create(options))
                {
                    await app.RunAsync();
                }

                return 0;

            case ["machine", "add", string machineId]:
                return AddMachine(options, machineId);

            case ["machine", "list"]:
                return ListMachines(options);

            case ["machine", "remove", string machineId]:
                return RemoveMachine(options, machineId);

            case ["user", "add", string userName]:
                return SetUser(options, userName, create: true);

            case ["user", "passwd", string userName]:
                return SetUser(options, userName, create: false);

            case ["user", "list"]:
                return WithStore(options, store => PrintLines(store.ListUsers()));

            case ["user", "remove", string userName]:
                return WithStore(options, store => Report(store.RemoveUser(userName), $"User '{userName}' removed.", $"User '{userName}' does not exist."));

            case ["owner", "add", string machineId, string userName]:
                return WithStore(options, store => Report(store.AddOwner(machineId, userName),
                    $"User '{userName}' now owns machine '{machineId}'.",
                    $"Cannot add the ownership: the machine or the user does not exist, or the user already owns the machine."));

            case ["owner", "remove", string machineId, string userName]:
                return WithStore(options, store => Report(store.RemoveOwner(machineId, userName),
                    $"User '{userName}' no longer owns machine '{machineId}'.", "The ownership does not exist."));

            case ["owner", "list"]:
                return WithStore(options, store => PrintLines(store.ListOwners().Select(o => $"{o.Machine} {o.User}")));

            case ["owner", "list", string machineId]:
                return WithStore(options, store => PrintLines(store.ListOwners(machineId).Select(o => $"{o.Machine} {o.User}")));

            case ["policy", "show", string machineId]:
                return WithStore(options, store => ShowPolicy(store, machineId));

            case ["policy", "set", string machineId, string file]:
                return WithStore(options, store => SetPolicy(store, machineId, file));

            default:
                Console.Error.WriteLine(Usage);
                return 2;
        }
    }

    private static int AddMachine(HubOptions options, string machineId)
    {
        if (!Identifier.IsValid(machineId))
        {
            Console.Error.WriteLine($"Invalid machine identifier '{machineId}'. Use 1 to 32 characters from a-z, 0-9 and '-'.");
            return 2;
        }

        if (machineId == ProtocolConstants.HubMachineId)
        {
            Console.Error.WriteLine($"The machine identifier '{machineId}' is reserved for the hub.");
            return 2;
        }

        DataDirectory.Create(options.DataDirectory);
        using var store = new HubStore(options.DatabasePath);
        string token = MachineToken.Generate();
        if (!store.AddMachine(machineId, MachineToken.Hash(token)))
        {
            Console.Error.WriteLine($"Machine '{machineId}' already exists.");
            return 1;
        }

        // The token is shown once. The hub keeps only its hash.
        Console.WriteLine(token);
        Console.Error.WriteLine($"Machine '{machineId}' added. Store the token above in the token file of its daemon.");
        return 0;
    }

    private static int ListMachines(HubOptions options)
    {
        DataDirectory.Create(options.DataDirectory);
        using var store = new HubStore(options.DatabasePath);
        foreach (string id in store.ListMachines())
        {
            Console.WriteLine(id);
        }

        return 0;
    }

    private static int RemoveMachine(HubOptions options, string machineId)
    {
        DataDirectory.Create(options.DataDirectory);
        using var store = new HubStore(options.DatabasePath);
        if (!store.RemoveMachine(machineId))
        {
            Console.Error.WriteLine($"Machine '{machineId}' does not exist.");
            return 1;
        }

        Console.Error.WriteLine($"Machine '{machineId}' removed. Its token is no longer accepted.");
        return 0;
    }

    private static int SetUser(HubOptions options, string userName, bool create)
    {
        if (!Identifier.IsValid(userName))
        {
            Console.Error.WriteLine($"Invalid user name '{userName}'. Use 1 to 32 characters from a-z, 0-9 and '-'.");
            return 2;
        }

        DataDirectory.Create(options.DataDirectory);
        using var store = new HubStore(options.DatabasePath);
        if (create ? store.FindPasswordHash(userName) is not null : store.FindPasswordHash(userName) is null)
        {
            Console.Error.WriteLine(create ? $"User '{userName}' already exists." : $"User '{userName}' does not exist.");
            return 1;
        }

        string? password = PasswordPrompt.ReadNew(Console.Error);
        if (password is null)
        {
            return 1;
        }

        string hash = PasswordHasher.Hash(password);
        bool done = create ? store.AddUser(userName, hash) : store.SetPassword(userName, hash);
        return Report(done, create ? $"User '{userName}' added." : $"Password of '{userName}' changed.", $"User '{userName}' changed concurrently.");
    }

    private static int ShowPolicy(HubStore store, string machineId)
    {
        if (!store.ListMachines().Contains(machineId))
        {
            Console.Error.WriteLine($"Machine '{machineId}' does not exist.");
            return 1;
        }

        string? json = store.GetPolicy(machineId);
        Console.WriteLine(json ?? ReviewPolicy.AllAuto.ToJson());
        if (json is null)
        {
            Console.Error.WriteLine($"Machine '{machineId}' has no stored policy. The default above applies.");
        }

        return 0;
    }

    private static int SetPolicy(HubStore store, string machineId, string file)
    {
        string text;
        try
        {
            text = file == "-" ? Console.In.ReadToEnd() : File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Cannot read {file}: {ex.Message}");
            return 1;
        }

        ReviewPolicy policy;
        try
        {
            policy = ReviewPolicy.Parse(text);
        }
        catch (FormatException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        if (!store.SetPolicy(machineId, policy.ToJson()))
        {
            Console.Error.WriteLine($"Machine '{machineId}' does not exist.");
            return 1;
        }

        Console.Error.WriteLine($"Policy of '{machineId}' updated.");
        if (store.ListOwners(machineId).Count == 0)
        {
            Console.Error.WriteLine($"Warning: machine '{machineId}' has no owner. Items held for review on it cannot be decided until an owner is added.");
        }

        return 0;
    }

    private static int WithStore(HubOptions options, Func<HubStore, int> action)
    {
        DataDirectory.Create(options.DataDirectory);
        using var store = new HubStore(options.DatabasePath);
        return action(store);
    }

    private static int PrintLines(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            Console.WriteLine(line);
        }

        return 0;
    }

    private static int Report(bool success, string done, string failed)
    {
        Console.Error.WriteLine(success ? done : failed);
        return success ? 0 : 1;
    }
}
