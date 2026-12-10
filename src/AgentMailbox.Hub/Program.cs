using AgentMailbox.Hub.Authentication;
using AgentMailbox.Hub.Storage;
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

        Options:
          --data <dir>    Data directory. Default: $XDG_DATA_HOME/agent-mailbox/hub
          --urls <urls>   Listening URLs. Default: http://127.0.0.1:8765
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
}
