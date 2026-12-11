using System.CommandLine;
using System.CommandLine.Help;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Authentication;
using AgentMailbox.Hub.Relay;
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
        var urls = new Option<string>("--urls") { Description = $"Listening URLs, separated by ';'. Default: {HubOptions.DefaultUrls}", HelpName = "urls" };
        var certificate = new Option<string>("--certificate") { Description = "PEM file of the TLS certificate, required by https URLs", HelpName = "file" };
        var key = new Option<string>("--key") { Description = "PEM file of the private key of the certificate", HelpName = "file" };
        var allowHttp = new Option<bool>("--allow-http") { Description = "Accept http URLs on addresses other than loopback, if a reverse proxy in front of the hub provides TLS" };
        var names = new Option<string[]>("--name")
        {
            Description = "DNS name or IP address by which daemons and browsers reach the hub. Repeat for several names",
            HelpName = "name",
            Required = true,
            AllowMultipleArgumentsPerToken = false,
        };
        var days = new Option<int>("--days") { Description = "Validity in days", DefaultValueFactory = _ => 825 };
        days.Validators.Add(result =>
        {
            if (result.GetValueOrDefault<int>() < 1)
            {
                result.AddError("--days must be at least 1.");
            }
        });
        var sshKey = new Option<string>("--ssh-key")
        {
            Description = "Public key file (.pub) of the daemon for the SSH transport. Prints the authorized_keys line instead of a token",
            HelpName = "file",
        };
        var relayMachine = new Option<string>("--machine") { Description = "The machine that the SSH key authenticates", HelpName = "machine-id", Required = true };
        var output = new Option<string>("--out") { Description = "Directory of hub.crt and hub.key. Default: tls in the data directory", HelpName = "dir" };
        var machineId = new Argument<string>("machine-id") { Description = "Machine identifier" };
        var userName = new Argument<string>("user") { Description = "Hub user name" };
        var keysMachine = new Argument<string?>("machine-id") { Description = "Machine identifier. Default: all machines", Arity = ArgumentArity.ZeroOrOne };
        var keysFile = new Option<string>("--file") { Description = "The authorized_keys file. Default: ~/.ssh/authorized_keys of the current user", HelpName = "file" };
        var viewer = new Argument<string>("viewer") { Description = "The machine that may see the first machine" };
        var role = new Argument<string>("role") { Description = "root, admin or user, see docs/Review.md section 8.1. root transfers the root" };
        role.AcceptOnlyFromAmong(UserRole.Root, UserRole.Admin, UserRole.User);
        var ownedMachine = new Argument<string?>("machine-id") { Description = "Machine identifier. Default: all machines", Arity = ArgumentArity.ZeroOrOne };
        var policyFile = new Argument<string>("file") { Description = "Policy file in JSON, or - for standard input" };

        HubOptions Options(ParseResult parsed, string? listenUrls = null) =>
            new(Path.GetFullPath(parsed.GetValue(data) ?? HubOptions.DefaultDataDirectory()), listenUrls ?? HubOptions.DefaultUrls);

        static Command WithOptions(Command command, params Option[] options)
        {
            foreach (Option option in options)
            {
                command.Add(option);
            }

            return command;
        }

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

        var serve = new Command("serve", "Run the hub") { urls, certificate, key, allowHttp };
        serve.SetAction(async (parsed, _) =>
        {
            HubOptions options = Options(parsed, parsed.GetValue(urls)) with
            {
                CertificatePath = parsed.GetValue(certificate) is { } c ? Path.GetFullPath(c) : null,
                KeyPath = parsed.GetValue(key) is { } k ? Path.GetFullPath(k) : null,
                AllowHttp = parsed.GetValue(allowHttp),
            };
            WebApplication app;
            try
            {
                app = HubApplication.Create(options);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or CryptographicException)
            {
                Console.Error.WriteLine($"mailbox-hub: {ex.Message}");
                return 1;
            }

            await using (app)
            {
                await app.RunAsync();
            }

            return 0;
        });

        var root = new RootCommand(Description) { data };

        // Directives such as [suggest] would claim arguments that start with a bracket.
        root.Directives.Clear();
        root.Add(serve);
        root.Add(new Command("machine", "Register machines and issue their tokens")
        {
            WithOptions(Leaf("add", "Register a machine and print its token once", p => AddMachine(Options(p), p.GetValue(machineId)!, p.GetValue(sshKey)), machineId), sshKey),
            Leaf("list", "List the registered machines and whether they use a token or an SSH key", p => ListMachines(Options(p))),
            WithOptions(Leaf("keys", "Check the relay lines of authorized_keys without modifying the file, see docs/Design.md section 10",
                p => CheckKeys(Options(p), p.GetValue(keysMachine), p.GetValue(keysFile)), keysMachine), keysFile),
            Leaf("remove", "Remove a machine and revoke its token", p => RemoveMachine(Options(p), p.GetValue(machineId)!), machineId),
            Leaf("share", "Allow a machine to see the agents and roots of another machine, see docs/Design.md section 4.2",
                p => ChangeViewers(Options(p), p.GetValue(machineId)!, p.GetValue(viewer)!, add: true), machineId, viewer),
            Leaf("unshare", "Withdraw the permission of share", p => ChangeViewers(Options(p), p.GetValue(machineId)!, p.GetValue(viewer)!, add: false), machineId, viewer),
            Leaf("shares", "List the machines that may see a machine", p => WithStore(Options(p), store => PrintLines(store.Viewers(p.GetValue(machineId)!))), machineId),
        });
        root.Add(new Command("user", "Manage hub users, who review and sign in to the console")
        {
            Leaf("add", "Add a user and read the password", p => SetUser(Options(p), p.GetValue(userName)!, create: true), userName),
            Leaf("passwd", "Change the password of a user", p => SetUser(Options(p), p.GetValue(userName)!, create: false), userName),
            Leaf("list", "List the users and their roles", p => WithStore(Options(p), store => PrintLines(store.ListUserRecords().Select(u => $"{u.Name} {u.Role}")))),
            Leaf("role", "Set the role of a user. The first user is the root; root transfers the root, and the previous root becomes an administrator",
                p => WithStore(Options(p), store => SetRole(store, p.GetValue(userName)!, p.GetValue(role)!)), userName, role),
            Leaf("remove", "Remove a user. The root is removed only after a transfer", p => WithStore(Options(p), store =>
            {
                string user = p.GetValue(userName)!;
                if (store.FindRole(user) == UserRole.Root)
                {
                    Console.Error.WriteLine($"User '{user}' is the root. Transfer the root with 'mailbox-hub user role <user> root' first.");
                    return 1;
                }

                return Report(store.RemoveUser(user), $"User '{user}' removed.", $"User '{user}' does not exist.");
            }), userName),
        });
        root.Add(new Command("registration", "Allow or disallow registration in the console, see docs/Review.md section 8.1")
        {
            Leaf("on", "Allow registration. Registered users are ordinary users", p => WithStore(Options(p), store =>
            {
                store.SetRegistrationAllowed(true);
                Console.WriteLine("Registration is allowed.");
                return 0;
            })),
            Leaf("off", "Disallow registration. The first user of a hub without users may always register", p => WithStore(Options(p), store =>
            {
                store.SetRegistrationAllowed(false);
                Console.WriteLine("Registration is not allowed.");
                return 0;
            })),
            Leaf("status", "Show whether registration is possible", p => WithStore(Options(p), store =>
            {
                Console.WriteLine(store.HasNoUsers()
                    ? "Registration is possible: the hub has no users, and the first user becomes an administrator."
                    : store.RegistrationAllowed() ? "Registration is allowed." : "Registration is not allowed.");
                return 0;
            })),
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
        var relay = new Command("relay", "Forward one SSH connection of a daemon to the hub. Only the forced command of authorized_keys runs it") { relayMachine };
        relay.SetAction(async (p, ct) =>
        {
            await using Stream input = Console.OpenStandardInput();
            await using Stream stdout = Console.OpenStandardOutput();
            return await RelayCommand.RunAsync(Options(p).RelaySocketPath, p.GetValue(relayMachine)!, input, stdout, Console.Error, ct);
        });
        root.Add(relay);

        var create = new Command("create", "Create a self-signed TLS certificate for serve") { names, days, output };
        create.SetAction(p => CreateCertificate(Options(p), p.GetValue(names)!, p.GetValue(days), p.GetValue(output)));
        root.Add(new Command("cert", "Manage the TLS certificate of the hub") { create });
        root.Add(new Command("policy", "Show and set the review policy of a machine, see docs/Design.md section 7.2")
        {
            Leaf("show", "Print the policy of a machine", p => WithStore(Options(p), store => ShowPolicy(store, p.GetValue(machineId)!)), machineId),
            Leaf("set", "Replace the policy of a machine", p => WithStore(Options(p), store => SetPolicy(store, p.GetValue(machineId)!, p.GetValue(policyFile)!)), machineId, policyFile),
        });
        return root;
    }

    private static int CreateCertificate(HubOptions options, string[] names, int days, string? output)
    {
        string directory = Path.GetFullPath(output ?? Path.Combine(options.DataDirectory, "tls"));
        string certificatePath = Path.Combine(directory, "hub.crt");
        string keyPath = Path.Combine(directory, "hub.key");
        if (names.FirstOrDefault(name => !TlsCertificate.IsValidName(name)) is { } invalid)
        {
            Console.Error.WriteLine($"mailbox-hub: '{invalid}' is neither an IP address nor a DNS name.");
            return 2;
        }

        // The start lies in the past, therefore a clock that is slightly behind still accepts the certificate.
        using (X509Certificate2 certificate = TlsCertificate.CreateSelfSigned(names, DateTimeOffset.UtcNow.AddMinutes(-5), TimeSpan.FromDays(days)))
        {
            try
            {
                DataDirectory.Create(directory);
                TlsCertificate.WritePem(certificate, certificatePath, keyPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"mailbox-hub: {ex.Message} Existing certificate files are never replaced.");
                return 1;
            }

            Console.WriteLine($"certificate: {certificatePath}");
            Console.WriteLine($"key:         {keyPath}");
            Console.WriteLine($"sha256:      {TlsCertificate.Fingerprint(certificate)}");
            Console.WriteLine($"expires:     {certificate.NotAfter:yyyy-MM-dd}");
            Console.Error.WriteLine($"Run: mailbox-hub serve --urls https://0.0.0.0:8765 --certificate {certificatePath} --key {keyPath}");
            Console.Error.WriteLine("Copy the certificate, not the key, to each daemon and set hub_certificate in mailboxd.toml to its path.");
            return 0;
        }
    }

    private static int AddMachine(HubOptions options, string machineId, string? sshKeyFile)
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

        string? authorizedKey = null;
        string? fingerprint = null;
        if (sshKeyFile is not null)
        {
            try
            {
                string publicKey = File.ReadAllText(sshKeyFile);
                authorizedKey = AuthorizedKeyLine.Create(publicKey, machineId, AuthorizedKeyLine.HubExecutablePath(), options.DataDirectory);
                fingerprint = AuthorizedKeyLine.Fingerprint(publicKey);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                Console.Error.WriteLine($"mailbox-hub: {sshKeyFile}: {ex.Message}");
                return 1;
            }
        }

        DataDirectory.Create(options.DataDirectory);
        using var store = new HubStore(options.DatabasePath);
        string token = MachineToken.Generate();
        if (!store.AddMachine(machineId, MachineToken.Hash(token), fingerprint))
        {
            Console.Error.WriteLine($"Machine '{machineId}' already exists.");
            return 1;
        }

        if (authorizedKey is not null)
        {
            // The token is not shown, because the SSH key authenticates the machine.
            Console.WriteLine(authorizedKey);
            Console.Error.WriteLine($"Machine '{machineId}' added. Append the line above to ~/.ssh/authorized_keys of the system user that runs the hub,");
            Console.Error.WriteLine($"then check it with: mailbox-hub machine keys {machineId}");
            return 0;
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
        foreach ((string id, string? fingerprint) in store.MachineKeys())
        {
            Console.WriteLine(fingerprint is null ? $"{id} token" : $"{id} ssh {fingerprint}");
        }

        return 0;
    }

    private static int CheckKeys(HubOptions options, string? machine, string? file)
    {
        if (machine is not null && !Identifier.IsValid(machine))
        {
            Console.Error.WriteLine($"Invalid machine identifier '{machine}'.");
            return 2;
        }

        string path = file ?? AuthorizedKeysFile.DefaultPath();
        string[] lines;
        try
        {
            lines = AuthorizedKeysFile.ReadLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"mailbox-hub: {path}: {ex.Message}");
            return 1;
        }

        DataDirectory.Create(options.DataDirectory);
        using var store = new HubStore(options.DatabasePath);
        IReadOnlyList<KeyFinding> findings = AuthorizedKeysCheck.Check(store.MachineKeys(), options.DataDirectory, lines)
            .Where(f => machine is null || f.Machine == machine)
            .ToList();

        Console.WriteLine($"Checked {path}{(File.Exists(path) ? "" : " (does not exist)")}.");
        if (findings.Count == 0)
        {
            Console.WriteLine(machine is null ? "No machine uses the SSH transport." : $"Machine '{machine}' has no SSH key and no relay line.");
            return 0;
        }

        foreach (KeyFinding finding in findings)
        {
            string line = finding.Line is { } number ? $"line {number}" : "no line";
            string danger = KeyState.IsDanger(finding.State) ? "  DANGER" : "";
            Console.WriteLine($"{finding.Machine,-12} {finding.State,-13} {line,-9} {finding.Fingerprint}{danger}");
        }

        foreach (string state in findings.Select(f => f.State).Distinct().Where(s => s != KeyState.Installed))
        {
            Console.Error.WriteLine($"{state}: {KeyStateHelp(state)}");
        }

        return findings.All(f => f.State == KeyState.Installed) ? 0 : 1;
    }

    private static string KeyStateHelp(string state) => state switch
    {
        KeyState.Missing => "the machine was registered with a key, but no relay line contains it. Append the line that machine add printed.",
        KeyState.Mismatch => "the relay line of the machine contains another key than the registered one.",
        KeyState.Unverified => "the machine was registered without a recorded key, so the key of the line cannot be compared.",
        KeyState.Orphan => "the relay line names a machine that this hub does not have. Remove the line.",
        KeyState.OtherHub => "the relay line belongs to the hub of another data directory.",
        KeyState.Unrestricted => "the relay line lacks restrict, so the key may forward ports or allocate a terminal. Use the line that machine add printed.",
        KeyState.ShellAccess => "the key of a machine also appears in a line without a forced command, which lets the holder of the private key run commands on this host. Remove that line.",
        _ => state,
    };

    private static int ChangeViewers(HubOptions options, string machine, string viewer, bool add) => WithStore(options, store =>
    {
        if (store.FindUnknownMachines([machine, viewer]) is { Count: > 0 } unknown)
        {
            Console.Error.WriteLine($"Unknown machines: {string.Join(", ", unknown)}.");
            return 1;
        }

        if (machine == viewer)
        {
            Console.Error.WriteLine("A machine always sees itself.");
            return 2;
        }

        IReadOnlyList<string> viewers = store.Viewers(machine);
        store.SetViewers(machine, add ? [.. viewers, viewer] : viewers.Where(v => v != viewer));
        Console.WriteLine(add ? $"Machine '{viewer}' may now see machine '{machine}'." : $"Machine '{viewer}' may no longer see machine '{machine}', unless they have a common owner.");
        return 0;
    });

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
        // FindRole also finds a disabled user, whose password hash is hidden.
        if (create ? store.FindRole(userName) is not null : store.FindRole(userName) is null)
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

    /// <summary>
    /// Sets the role of a user for <c>mailbox-hub user role</c>, see <c>docs/Review.md</c> section 8.1.
    /// </summary>
    private static int SetRole(HubStore store, string user, string role)
    {
        string? previousRoot = store.ListUserRecords().FirstOrDefault(u => u.Role == UserRole.Root)?.Name;
        switch (store.SetRole(user, role))
        {
            case RoleChange.Changed when role == UserRole.Root && previousRoot is not null && previousRoot != user:
                Console.Error.WriteLine($"User '{user}' is now the root. User '{previousRoot}' is now an administrator.");
                return 0;
            case RoleChange.Changed:
                Console.Error.WriteLine($"User '{user}' now has the role {role}.");
                return 0;
            case RoleChange.RootKept:
                Console.Error.WriteLine($"User '{user}' is the root. Transfer the root with 'mailbox-hub user role <user> root' to change the role.");
                return 1;
            default:
                Console.Error.WriteLine($"User '{user}' does not exist.");
                return 1;
        }
    }

    private static int Report(bool success, string done, string failed)
    {
        Console.Error.WriteLine(success ? done : failed);
        return success ? 0 : 1;
    }
}
