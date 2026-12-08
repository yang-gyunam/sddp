using System.CommandLine;
using System.CommandLine.Builder;
using System.CommandLine.Help;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;

namespace Sddp.Operations.Cli;

public static class SnapshotCommands
{
    public static Task<int> InvokeCliAsync(RootCommand root, string[] args) => InvokeCliAsync(root, args, null);

    internal static Task<int> InvokeCliAsync(RootCommand root, string[] args, Func<string, int>? validateRecoveryInstallation)
    {
        var snapshot = CreateCommand();
        root.AddCommand(snapshot);
        var backups = BackupCommands.CreateCommand(validateRecoveryInstallation);
        root.AddCommand(backups);
        var parser = new CommandLineBuilder(root)
            .UseDefaults()
            .UseHelp(context => context.HelpBuilder.CustomizeLayout(
                _ => HelpBuilder.Default.GetLayout().Append(help =>
                {
                    WriteHelp(help, root, snapshot);
                    BackupCommands.WriteHelp(help, backups);
                })))
            .Build();
        return parser.InvokeAsync(args);
    }

    private static Command CreateCommand()
    {
        var snapshots = new Command("snapshot", "Manage project snapshots through the SDDP API.");
        var server = new Option<Uri>("--server", "SDDP site URL. HTTP is supported on loopback.")
            { ArgumentHelpName = "url", IsRequired = true };
        var tenant = new Option<Guid>("--tenant", "Tenant UUID.")
            { ArgumentHelpName = "tenant-id", IsRequired = true };
        var project = new Option<Guid>("--project", "Project UUID.")
            { ArgumentHelpName = "project-id", IsRequired = true };
        snapshots.AddGlobalOption(server);
        snapshots.AddGlobalOption(tenant);
        snapshots.AddGlobalOption(project);
        var credentials = OperationsApi.ConfigureCredentials(snapshots);

        var name = new Option<string>("--name", "Name shown in the snapshot list.")
            { ArgumentHelpName = "name", IsRequired = true };
        var description = new Option<string?>("--description", "Optional note describing this snapshot.")
            { ArgumentHelpName = "text" };
        var snapshot = new Option<Guid>("--snapshot", "Snapshot UUID from the snapshot list.")
            { ArgumentHelpName = "snapshot-id", IsRequired = true };
        var confirm = new Option<bool>("--confirm", "Required to replace the current project data.");

        var list = new Command("list", "List project snapshots.");
        list.SetHandler(async (InvocationContext context) =>
            context.ExitCode = await InvokeAsync(context, HttpMethod.Get, "", null));
        snapshots.AddCommand(list);

        var create = new Command("create", "Create a project snapshot.");
        create.AddOption(name);
        create.AddOption(description);
        create.SetHandler(async (InvocationContext context) =>
        {
            var snapshotName = context.ParseResult.GetValueForOption(name)?.Trim();
            if (string.IsNullOrEmpty(snapshotName))
            {
                context.ExitCode = Fail(2, "Enter a snapshot name.");
                return;
            }

            var body = new { name = snapshotName, description = context.ParseResult.GetValueForOption(description) };
            context.ExitCode = await InvokeAsync(context, HttpMethod.Post, "", body);
        });
        snapshots.AddCommand(create);

        var restore = new Command("restore", "Restore data from a project snapshot.");
        restore.AddOption(snapshot);
        restore.AddOption(confirm);
        restore.SetHandler(async (InvocationContext context) =>
        {
            var snapshotId = context.ParseResult.GetValueForOption(snapshot);
            if (snapshotId == Guid.Empty || !context.ParseResult.GetValueForOption(confirm))
            {
                context.ExitCode = Fail(2, "Restore requires a snapshot ID and --confirm.");
                return;
            }

            context.ExitCode = await InvokeAsync(context, HttpMethod.Post, $"/{snapshotId:D}/restore", null);
        });
        snapshots.AddCommand(restore);
        return snapshots;

        async Task<int> InvokeAsync(InvocationContext context, HttpMethod method, string suffix, object? body)
        {
            var parsed = context.ParseResult;
            var projectId = parsed.GetValueForOption(project);
            if (projectId == Guid.Empty)
                return Fail(2, "Tenant and project IDs are required.");

            return await OperationsApi.InvokeAsync(context, parsed.GetValueForOption(server),
                parsed.GetValueForOption(tenant), method, $"/api/projects/{projectId:D}/snapshots" + suffix,
                body, "Snapshot", method == HttpMethod.Get, credentials);
        }
    }

    private static void WriteHelp(HelpContext help, RootCommand root, Command snapshot)
    {
        var output = help.Output;
        if (help.Command == root || help.Command == snapshot)
        {
            output.WriteLine("Examples:");
            output.WriteLine("  sddp-cli snapshot list --help");
            output.WriteLine("  sddp-cli snapshot restore --help");
            if (help.Command == root) output.WriteLine("  sddp-cli backup jobs --help");
            return;
        }

        if (!snapshot.Subcommands.Contains(help.Command))
            return;

        var name = help.Command.Name;
        output.WriteLine("Example (POSIX shell):");
        output.WriteLine($"""  printf '%s\n' "$SDDP_ACCESS_TOKEN" | sddp-cli snapshot {name} \""");
        const string scope = """    --server "$SDDP_URL" --tenant "$TENANT_ID" --project "$PROJECT_ID" """;
        output.WriteLine(scope.TrimEnd() +
            (name == "list" ? "" : " \\"));
        if (name == "create")
            output.WriteLine("    --name \"Before migration\" --description \"Project baseline\"");
        if (name == "restore")
            output.WriteLine("""    --snapshot "$SNAPSHOT_ID" --confirm""");

        output.WriteLine();
        output.WriteLine("Authentication:");
        output.WriteLine("  Provide one SDDP bearer access token on standard input.");
        output.WriteLine();
        output.WriteLine("Output:");
        output.WriteLine(name == "list"
            ? "  On success, standard output contains a JSON array of snapshot summaries."
            : "  On success, standard output contains one JSON snapshot result.");
        output.WriteLine("  Errors are written to standard error.");

        if (name == "restore")
        {
            output.WriteLine();
            output.WriteLine("Safety:");
            output.WriteLine("  --confirm authorizes replacement of the selected project's current data.");
            output.WriteLine("  The server creates a safety snapshot before restoring.");
        }

        output.WriteLine();
        output.WriteLine("Exit codes:");
        output.WriteLine("  0  Success");
        output.WriteLine("  1  Command syntax, connection or other API error");
        output.WriteLine("  2  Invalid input or missing confirmation");
        output.WriteLine("  3  Authentication or permission denied (HTTP 401/403)");
        output.WriteLine("  4  Resource missing (HTTP 404)");
        output.WriteLine("  5  Conflict (HTTP 409)");
    }

    private static int Fail(int code, string message)
    {
        Console.Error.WriteLine(message);
        return code;
    }
}
