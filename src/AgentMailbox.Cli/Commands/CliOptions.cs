using System.CommandLine;
using System.CommandLine.Parsing;

using AgentMailbox.Protocol;

namespace AgentMailbox.Cli.Commands;

/// <summary>
/// The options and arguments of <c>mailbox</c>. An option that several commands accept is one instance added to each of them.
/// </summary>
internal static class CliOptions
{
    /// <summary>
    /// The agent name, an option of every command.
    /// </summary>
    public static readonly Option<string> As = new("--as")
    {
        Description = $"Agent name. Default: ${ProtocolConstants.AgentEnvironmentVariable}",
        HelpName = "agent",
        Recursive = true,
    };

    /// <summary>
    /// The path of the daemon socket, an option of every command.
    /// </summary>
    public static readonly Option<string> Socket = new("--socket")
    {
        Description = $"Daemon socket. Default: ${ProtocolConstants.SocketEnvironmentVariable} or $XDG_RUNTIME_DIR/agent-mailbox/mailbox.sock",
        HelpName = "path",
        Recursive = true,
    };

    /// <summary>
    /// Prints the daemon response as JSON, an option of every command.
    /// </summary>
    public static readonly Option<bool> Json = new("--json")
    {
        Description = "Print the daemon response as JSON",
        Recursive = true,
    };

    public static readonly Option<string[]> To = new("--to")
    {
        Description = "Recipient agent@machine. Repeat the option or separate recipients by commas",
        HelpName = "agent@machine",
        Required = true,
    };

    public static readonly Option<string[]> ReplyTo = new("--to")
    {
        Description = "Additional recipient agent@machine, for example an agent joining the thread. Repeat the option or separate recipients by commas",
        HelpName = "agent@machine",
    };

    public static readonly Option<string[]> Cc = new("--cc")
    {
        Description = "Secondary recipient agent@machine. Repeat the option or separate recipients by commas",
        HelpName = "agent@machine",
    };

    public static readonly Option<string> Subject = new("--subject")
    {
        Description = "Subject line",
        HelpName = "text",
    };

    public static readonly Option<string> Kind = CreateKind();

    public static readonly Option<string> Body = new("--body")
    {
        Description = "Message body",
        HelpName = "text",
    };

    public static readonly Option<string> BodyFile = new("--body-file")
    {
        Description = "Read the body from a file, or from standard input for -",
        HelpName = "file|-",
    };

    public static readonly Option<bool> All = new("--all")
    {
        Description = "inbox: include read messages. reply: reply to the sender and every recipient, which is the default",
    };

    public static readonly Option<bool> SenderOnly = new("--sender-only")
    {
        Description = "Reply to the sender of the message only. Start a new thread with send for a private conversation",
    };

    public static readonly Option<int> Limit = CreateLimit();

    public static readonly Option<string> User = new("--user")
    {
        Description = $"Hub user. Default: ${ProtocolConstants.UserEnvironmentVariable}, then the login name",
        HelpName = "name",
        Recursive = true,
    };

    public static readonly Option<string> Comment = new("--comment", "-m")
    {
        Description = "Reason for the rejection, sent to the agent",
        HelpName = "text",
    };

    public static readonly Option<bool> Long = new("-l", "--long")
    {
        Description = "Show type, size and modification time",
    };

    public static readonly Option<int?> Depth = CreateDepth();

    public static readonly Option<string> Lines = new("--lines")
    {
        Description = "Print only the lines first to last, counted from 1",
        HelpName = "first-last",
    };

    public static readonly Option<bool> Number = new("-n", "--number")
    {
        Description = "Prefix each line with its number",
    };

    public static readonly Option<string> Glob = new("--glob")
    {
        Description = "Search only files whose path matches the glob, such as '*.py'",
        HelpName = "glob",
    };

    public static readonly Option<bool> FixedStrings = new("-F", "--fixed-strings")
    {
        Description = "Match the pattern literally",
    };

    public static readonly Option<bool> IgnoreCase = new("-i", "--ignore-case")
    {
        Description = "Ignore case",
    };

    public static readonly Option<string> FromFile = new("--from-file")
    {
        Description = "Read the content from a local file, or from standard input for -",
        HelpName = "file|-",
        Required = true,
    };

    public static readonly Option<string> Expect = new("--expect")
    {
        Description = "Require that the file has this SHA-256",
        HelpName = "sha256",
    };

    public static readonly Option<bool> New = new("--new")
    {
        Description = "Require that the file does not exist",
    };

    public static readonly Option<bool> Parents = new("-p", "--parents")
    {
        Description = "Create missing parent directories, and succeed if the directory exists",
    };

    public static readonly Option<bool> DryRun = new("--dry-run")
    {
        Description = "Print the planned operations without changing files",
    };

    public static readonly Option<string> Harness = new("--harness")
    {
        Description = "The program that runs the agent, for example claude-code, codex or tmux. An empty value clears the field",
    };

    public static readonly Option<string> HarnessVersion = new("--harness-version")
    {
        Description = "The version of the harness",
    };

    public static readonly Option<string> Model = new("--model")
    {
        Description = "The model of the agent, for example claude-opus-5-5",
    };

    public static readonly Option<string> AgentDescription = new("--description")
    {
        Description = "One sentence about the duties of the agent, at most 200 characters. Other machines may see it",
    };

    public static readonly Option<string> Workdir = new("--workdir")
    {
        Description = "The absolute working directory of the agent. Not reported to the hub",
    };

    public static readonly Option<string> Session = new("--session")
    {
        Description = "The session identifier of the agent. Not reported to the hub",
    };

    public static readonly Argument<string> MessageId = new("message-id") { Description = "Message identifier" };

    public static readonly Argument<string> ItemId = new("item-id") { Description = "Review item identifier" };

    public static readonly Argument<string[]> WakeArguments = new("command")
    {
        Description = "The program and its arguments, after '--'",
        Arity = ArgumentArity.ZeroOrMore,
    };

    public static readonly Option<string> WakeCommandFile = new("--file")
    {
        Description = "Read the command from a JSON file, or from standard input for -. The format is the command object of 'wake show --json'",
        HelpName = "file|-",
    };

    public static readonly Argument<string[]> ItemIds = CreateItemIds();

    public static readonly Argument<string> FirstPath = new("path") { Description = "machine:root/path, or :root/path for this machine" };

    public static readonly Argument<string> SecondPath = new("path2")
    {
        Description = "machine:root/path, or :root/path for this machine",
        HelpName = "path",
    };

    public static readonly Argument<string> Pattern = new("pattern")
    {
        Description = ".NET regular expression without backreferences or lookarounds",
    };

    private static Argument<string[]> CreateItemIds()
    {
        var argument = new Argument<string[]>("item-id")
        {
            Description = "Review item identifiers",
            Arity = ArgumentArity.OneOrMore,
        };

        // A list argument takes every token that matches no option of the command. An identifier never
        // starts with -, therefore such a token is an option that the command does not accept.
        argument.Validators.Add(static result =>
        {
            if (result.Tokens.FirstOrDefault(token => token.Value.StartsWith('-')) is { } option)
            {
                result.AddError($"Unrecognized command or argument '{option.Value}'.");
            }
        });
        return argument;
    }

    private static Option<string> CreateKind()
    {
        var option = new Option<string>("--kind")
        {
            Description = "Message kind. send default: message. reply default: result for a task, otherwise message",
            HelpName = "message|task|result|question",
        };
        option.AcceptOnlyFromAmong("message", "task", "result", "question");
        return option;
    }

    private static Option<int> CreateLimit()
    {
        var option = new Option<int>("--limit")
        {
            Description = "Number of messages",
            HelpName = "n",
            DefaultValueFactory = _ => 20,
        };
        option.Validators.Add(static result => RequireAtLeast(result, 0));
        return option;
    }

    private static Option<int?> CreateDepth()
    {
        var option = new Option<int?>("--depth")
        {
            Description = "Number of directory levels. Default: unlimited",
            HelpName = "n",
        };
        option.Validators.Add(static result => RequireAtLeast(result, 1));
        return option;
    }

    private static void RequireAtLeast(OptionResult result, int minimum)
    {
        if (result.Tokens.Count > 0 && int.TryParse(result.Tokens[^1].Value, out int value) && value < minimum)
        {
            result.AddError($"Option '{result.Option.Name}' must be at least {minimum}.");
        }
    }
}
