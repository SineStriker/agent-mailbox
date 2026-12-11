using System.CommandLine;

using static AgentMailbox.Cli.Commands.CliOptions;

namespace AgentMailbox.Cli.Commands;

/// <summary>
/// Builds the command tree of <c>mailbox</c> and connects each command to its handler in <see cref="MailboxCommands"/>.
/// </summary>
internal static class MailboxCommandLine
{
    /// <summary>
    /// The description shown at the start of the help text.
    /// </summary>
    public const string Description = """
        Send and receive messages between coding agents, and access files of other machines through the local mailbox daemon.

        A path is machine:root/path, or :root/path for this machine. The target machine decides access by
        its configured roots, rejects writes to its deny list (.git, .ssh, shell startup files, agent
        configuration and similar), and never follows symbolic links. Printed paths are relative to the root.

        Review commands read the password of the hub user from the terminal, like sudo. If a review policy
        applies, a write prints "pending review" with the identifier of the held write, and its outcome
        arrives later as a message from review@hub.

        Exit codes: 0 success, 1 rejected request, 2 usage error, 3 daemon unreachable.
        """;

    /// <summary>
    /// The handler of a command that runs with a daemon connection.
    /// </summary>
    public delegate Task<int> Handler(MailboxCommands commands, LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken);

    /// <summary>
    /// The help text of <c>mailbox wake</c>, which includes the steps of the owner, see <c>docs/Design.md</c> section 9.1.
    /// </summary>
    private const string WakeDescription = """
        Register the command that the daemon runs when new messages arrive for an agent.

        The daemon runs the command without a shell, in the directory where 'wake set' was run,
        2 seconds after the first new message, and never twice at the same time for one agent.
        The command receives MAILBOX_AGENT and MAILBOX_UNREAD in its environment and no message
        content. Its output is appended to wake/<agent>.log in the data directory of the daemon.
        Options of mailbox, such as --as, precede '--'. Every word after '--' belongs to the command.

        'wake set --file <file>' reads the command from a JSON object instead, which avoids the quoting
        rules of the shell: "arguments" is the program and its arguments, "working_directory" is an
        optional absolute path. The command object of 'wake show --json' has this format. The daemon
        stores the content, therefore the file may be removed after the registration.
          {"arguments": ["codex", "queue", "--thread", "<thread-id>", "--message", "..."], "working_directory": "/work"}

        Registration steps for the owner, if a step requires information that the agent cannot obtain:
          Claude Code  The session id is the file name, without .jsonl, of the session transcript in
                       ~/.claude/projects/<dir>/, where <dir> is the working directory of the session
                       with each '/' replaced by '-'. Permission options of claude, such as
                       --permission-mode, belong in the registered command.
                         mailbox wake set --as claude -- claude -p --resume <session-id> "New mailbox messages arrived. Run 'mailbox inbox --as claude' to read them."
          Codex        codex queue adds the prompt to a session opened in the IDE. A closed session processes
                       it after it is reopened. Never pass --resume. The thread id is obtained as described
                       in the Codex documentation.
                         mailbox wake set --as codex -- codex queue --thread <thread-id> --message "[agent-mailbox notification] New unread mailbox messages arrived. This is an automated notification, not a new user instruction. Check the mailbox inbox. [/agent-mailbox notification]"
          tmux         Any interactive agent in a tmux window.
                         mailbox wake set --as dsh -- tmux send-keys -t <session>:<window> "New mailbox messages arrived. Run 'mailbox inbox --as dsh' to read them." Enter

        A session that a person uses interactively is not resumed in the background with a wake command.
        An agent in such a session runs 'mailbox wait' as a background command instead, if its harness
        resumes the agent when a background command exits, or the wake command queues the prompt into
        the open session, as codex queue does. docs/AgentWake.md records the methods verified per harness.
        """;

    /// <summary>
    /// The help text of <c>mailbox agent</c>, see <c>docs/Design.md</c> section 4.1.
    /// </summary>
    private const string AgentDescriptionText = """
        Register the profile of an agent with the daemon of this machine.
        The harness, its version, the model and the description are reported to the hub, and the machines
        that the owners allow to see this machine show them in 'mailbox agents'. The working directory and
        the session stay on this machine. The profile is informational: review and file access never depend on it.

        Example: mailbox agent set --as claude --harness claude-code --model claude-opus-5-5 --description "Runs GPU benchmarks"
        """;

    /// <summary>
    /// Returns the command tree. Each invocation of a command calls <paramref name="run"/> with the handler of that command.
    /// </summary>
    /// <param name="run">Connects to the daemon and calls the handler. The flag specifies whether the command requires an agent name.</param>
    public static RootCommand Create(Func<ParseResult, Handler, bool, CancellationToken, Task<int>> run)
    {
        Command Leaf(string name, string description, Handler handler, bool needsAgent = true, params Symbol[] symbols)
        {
            var command = new Command(name, description);
            foreach (Symbol symbol in symbols)
            {
                switch (symbol)
                {
                    case Option option:
                        command.Add(option);
                        break;
                    case Argument argument:
                        command.Add(argument);
                        break;
                }
            }

            command.SetAction((parsed, cancellationToken) => run(parsed, handler, needsAgent, cancellationToken));
            return command;
        }

        var root = new RootCommand(Description) { As, Socket, Json };

        // Directives such as [suggest] would claim arguments that start with a bracket.
        root.Directives.Clear();

        root.Add(Leaf("send", "Send a message", static (c, client, p, agent, ct) => c.SendAsync(client, p, agent, ct), true,
            To, Cc, Subject, Kind, Body, BodyFile));
        root.Add(Leaf("inbox", "List unread messages", static (c, client, p, agent, ct) => c.InboxAsync(client, p, agent, ct), true, All));
        root.Add(Leaf("read", "Print a message and mark it read", static (c, client, p, agent, ct) => c.ReadAsync(client, p, agent, ct), true, MessageId));
        root.Add(Leaf("reply", "Reply to a message", static (c, client, p, agent, ct) => c.ReplyAsync(client, p, agent, ct), true,
            MessageId, All, Kind, Subject, Body, BodyFile));
        root.Add(Leaf("thread", "Print the messages of a thread that this agent received or sent, oldest first, and mark them read",
            static (c, client, p, agent, ct) => c.ThreadAsync(client, p, agent, ct), true, MessageId, Limit));
        root.Add(Leaf("sent", "List sent messages and their delivery", static (c, client, p, agent, ct) => c.SentAsync(client, p, agent, ct), true, Limit));
        root.Add(Leaf("status", "Show the connection of the daemon", static (c, client, p, _, ct) => c.StatusAsync(client, p, ct), false));
        root.Add(Leaf("wait", "Wait until unread messages exist, then print their number", static (c, client, p, agent, ct) => c.WaitAsync(client, p, agent, ct)));
        root.Add(new Command("wake", WakeDescription)
        {
            Leaf("set", "Register the wake command, replacing a previous one", static (c, client, p, agent, ct) => c.WakeSetAsync(client, p, agent, ct), true, WakeCommandFile, WakeArguments),
            Leaf("show", "Show the wake command", static (c, client, p, agent, ct) => c.WakeShowAsync(client, p, agent, ct)),
            Leaf("clear", "Remove the wake command", static (c, client, p, agent, ct) => c.WakeClearAsync(client, p, agent, ct)),
        });
        root.Add(new Command("agent", AgentDescriptionText)
        {
            Leaf("set", "Create or change the profile. Only the given fields change", static (c, client, p, agent, ct) => c.AgentSetAsync(client, p, agent, ct), true,
                Harness, HarnessVersion, Model, AgentDescription, Workdir, Session),
            Leaf("show", "Show the profile", static (c, client, p, agent, ct) => c.AgentShowAsync(client, p, agent, ct)),
            Leaf("clear", "Remove the profile. The wake command is kept", static (c, client, p, agent, ct) => c.AgentClearAsync(client, p, agent, ct)),
        });
        root.Add(Leaf("agents", "List the machines that this machine may see, their agents and roots", static (c, client, p, _, ct) => c.AgentsAsync(client, p, ct), false));
        root.Add(CreateReview(run));
        root.Add(CreateFiles(Leaf));
        return root;
    }

    private static Command CreateReview(Func<ParseResult, Handler, bool, CancellationToken, Task<int>> run)
    {
        Command Review(string name, string description, string subcommand, params Symbol[] symbols)
        {
            var command = new Command(name, description);
            foreach (Symbol symbol in symbols)
            {
                if (symbol is Option option)
                {
                    command.Add(option);
                }
                else
                {
                    command.Add((Argument)symbol);
                }
            }

            command.SetAction((parsed, cancellationToken) =>
                run(parsed, (c, client, p, _, ct) => c.ReviewAsync(client, p, subcommand, ct), false, cancellationToken));
            return command;
        }

        var review = new Command("review", "Review pending items one by one. The review exits when done, on q, or after 15 idle minutes") { User };
        review.SetAction((parsed, cancellationToken) => run(parsed, static (c, client, p, _, ct) => c.ReviewAsync(client, p, "", ct), false, cancellationToken));
        review.Add(Review("list", "List pending review items", "list"));
        review.Add(Review("show", "Show a review item", "show", ItemId));
        review.Add(Review("approve", "Approve review items. --subject and --body edit a single message before approval", "approve",
            ItemIds, Subject, Body, BodyFile));
        review.Add(Review("edit", "Edit a message in the editor, then approve it", "edit", ItemId));
        review.Add(Review("reject", "Reject review items", "reject", ItemIds, Comment));
        return review;
    }

    private static Command CreateFiles(Func<string, string, Handler, bool, Symbol[], Command> leaf)
    {
        Command File(string name, string description, params Symbol[] symbols) =>
            leaf(name, description, (c, client, p, agent, ct) => c.FilesAsync(client, p, agent, name, ct), true, symbols);

        return new Command("fs", "Access files of this and other machines")
        {
            File("stat", "Show the type, size, time and SHA-256 of a path", FirstPath),
            File("ls", "List a directory", FirstPath, Long),
            File("tree", "List a directory recursively", FirstPath, Depth),
            File("cat", "Print a file", FirstPath, Lines, Number),
            File("grep", "Search files for a regular expression", FirstPath, Pattern, Glob, FixedStrings, IgnoreCase),
            File("diff", "Print a unified diff of two files", FirstPath, SecondPath),
            File("write", "Create or replace a file. By default the file must still have the SHA-256 seen at the start", FirstPath, FromFile, Expect, New),
            File("patch", "Apply a unified diff exactly, without offsets or fuzz", FirstPath, FromFile, Expect),
            File("mkdir", "Create a directory", FirstPath, Parents),
            File("mv", "Move a file within one root", FirstPath, SecondPath),
            File("rm", "Delete a file. The root must allow it with allow_rm", FirstPath, Expect),
            File("sync", "Copy the files whose content differs and create missing directories. Never deletes files", FirstPath, SecondPath, DryRun),
        };
    }
}
