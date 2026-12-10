using System.CommandLine;
using System.CommandLine.Help;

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
    private const string Description = """
        The hub of agent-mailbox. It routes messages and file requests between machines and enforces review.

        Passwords are read from the terminal without echo, or as one line from redirected standard input.
        """;

    private static async Task<int> Main(string[] args)
    {
        RootCommand root = CreateCommand();
        ParseResult parsed = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        if (parsed.Errors.Count > 0 && parsed.Action is not HelpAction)
        {
            Console.Error.WriteLine($"mailbox-hub: {parsed.Errors[0].Message}");
            Console.Error.WriteLine("Run 'mailbox-hub --help' for usage.");
            return 2;
        }

        // ASP.NET Core handles termination signals of serve itself.
        return await parsed.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null });
    }

    private static RootCommand CreateCommand()
    {
        var data = new Option<string>("--data")
        {
            Description = "Data directory. Default: $XDG_DATA_HOME/agent-mailbox/hub",
            HelpName = "dir",
            Recursive = true,
        };
        var urls = new Option<string>("--urls") { Description = $"Listening URLs. Default: {HubOptions.DefaultUrls}", HelpName = "urls" };
        var machineId = new Argument<string>("machine-id") { Description = "Machine identifier" };
        var userName = new Argument<string>("user") { Description = "Hub user name" };
        var ownedMachine = new Argument<string?>("machine-id") { Description = "Machine identifier. Default: all machines", Arity = ArgumentArity.ZeroOrOne };
        var policyFile = new Argument<string>("file") { Description = "Policy file in JSON, or - for standard input" };

        HubOptions Options(ParseResult parsed, string? listenUrls = null) =>
            new(Path.GetFullPath(parsed.GetValue(data) ?? HubOptions.DefaultDataDirectory()), listenUrls ?? HubOptions.DefaultUrls);

        static Command Leaf(string name, string description, Func<ParseResult, int> action, params Argument[] arguments)
        {
            var command = new Command(name, description);
            foreach (Argument argument in arguments)
            {
                command.Add(argument);
            }

            command.SetAction(action);
            return command;
        }

        var serve = new Command("serve", "Run the hub") { urls };
        serve.SetAction(async (parsed, _) =>
        {
            await using WebApplication app = HubApplication.Create(Options(parsed, parsed.GetValue(urls)));
            await app.RunAsync();
            return 0;
        });

        var root = new RootCommand(Description) { data };

        // Directives such as [suggest] would claim arguments that start with a bracket.
        root.Directives.Clear();
        root.Add(serve);
        root.Add(new Command("machine", "Register machines and issue their tokens")
        {
            Leaf("add", "Register a machine and print its token once", p => AddMachine(Options(p), p.GetValue(machineId)!), machineId),
            Leaf("list", "List the registered machines", p => ListMachines(Options(p))),
            Leaf("remove", "Remove a machine and revoke its token", p => RemoveMachine(Options(p), p.GetValue(machineId)!), machineId),
        });
        root.Add(new Command("user", "Manage hub users, who review and sign in to the console")
        {
            Leaf("add", "Add a user and read the password", p => SetUser(Options(p), p.GetValue(userName)!, create: true), userName),
            Leaf("passwd", "Change the password of a user", p => SetUser(Options(p), p.GetValue(userName)!, create: false), userName),
            Leaf("list", "List the users", p => WithStore(Options(p), store => PrintLines(store.ListUsers()))),
            Leaf("remove", "Remove a user", p => WithStore(Options(p), store =>
            {
                string user = p.GetValue(userName)!;
                return Report(store.RemoveUser(user), $"User '{user}' removed.", $"User '{user}' does not exist.");
            }), userName),
        });
        root.Add(new Command("owner", "Assign the owners who review the items of a machine")
        {
            Leaf("add", "Make a user an owner of a machine", p => WithStore(Options(p), store =>
            {
                (string machine, string user) = (p.GetValue(machineId)!, p.GetValue(userName)!);
                return Report(store.AddOwner(machine, user),
                    $"User '{user}' now owns machine '{machine}'.",
                    "Cannot add the ownership: the machine or the user does not exist, or the user already owns the machine.");
            }), machineId, userName),
            Leaf("remove", "Remove an owner of a machine", p => WithStore(Options(p), store =>
            {
                (string machine, string user) = (p.GetValue(machineId)!, p.GetValue(userName)!);
                return Report(store.RemoveOwner(machine, user), $"User '{user}' no longer owns machine '{machine}'.", "The ownership does not exist.");
            }), machineId, userName),
            Leaf("list", "List the owners", p => WithStore(Options(p), store =>
            {
                string? machine = p.GetValue(ownedMachine);
                var owners = machine is null ? store.ListOwners() : store.ListOwners(machine);
                return PrintLines(owners.Select(o => $"{o.Machine} {o.User}"));
            }), ownedMachine),
        });
        root.Add(new Command("policy", "Show and set the review policy of a machine, see docs/Design.md section 7.2")
        {
            Leaf("show", "Print the policy of a machine", p => WithStore(Options(p), store => ShowPolicy(store, p.GetValue(machineId)!)), machineId),
            Leaf("set", "Replace the policy of a machine", p => WithStore(Options(p), store => SetPolicy(store, p.GetValue(machineId)!, p.GetValue(policyFile)!)), machineId, policyFile),
        });
        return root;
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
