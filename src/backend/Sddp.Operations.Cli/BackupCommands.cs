using System.ComponentModel;
using System.Diagnostics;
using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Invocation;

namespace Sddp.Operations.Cli;

internal static class BackupCommands
{
    internal static Command CreateCommand(Func<string, int>? validateRecoveryInstallation)
    {
        const string route = "/api/admin/recovery-jobs";
        var group = new Command("backup", "Queue server backups and inspect host recovery jobs.");
        var server = new Option<Uri>("--server", "SDDP site URL for online commands. HTTP is supported on loopback.")
            { ArgumentHelpName = "url" };
        var tenant = new Option<Guid>("--tenant", "Installation operator's tenant UUID for online commands.")
            { ArgumentHelpName = "tenant-id" };
        group.AddGlobalOption(server);
        group.AddGlobalOption(tenant);

        var restore = CreateRestoreCommand(validateRecoveryInstallation);
        restore.AddValidator(result =>
        {
            if (result.FindResultFor(server) is not null || result.FindResultFor(tenant) is not null)
                result.ErrorMessage = "Use --installation and --target for an offline restore.";
        });
        var credentials = OperationsApi.ConfigureCredentials(group, restore);

        var list = new Command("jobs", "List recent backup and verification jobs.");
        list.SetHandler(async (InvocationContext context) => context.ExitCode = await Send(context, HttpMethod.Get, route, null, true));
        group.AddCommand(list);

        var id = new Option<Guid>("--job", "Job UUID. Reuse it when retrying the same request.")
            { ArgumentHelpName = "job-id", IsRequired = true };
        var generation = new Option<Guid>("--generation", "Completed backup generation UUID.")
            { ArgumentHelpName = "generation-id", IsRequired = true };

        var show = new Command("show", "Show a job and its current state.");
        show.AddOption(id);
        show.SetHandler(async (InvocationContext context) =>
        {
            var jobId = context.ParseResult.GetValueForOption(id);
            context.ExitCode = jobId == Guid.Empty
                ? OperationsApi.Fail(2, "Provide a job UUID.")
                : await Send(context, HttpMethod.Get, route + $"/{jobId:D}", null);
        });
        group.AddCommand(show);

        var create = new Command("create", "Queue a backup for the host operator to run after fencing writers.");
        create.AddOption(id);
        create.SetHandler(async (InvocationContext context) => context.ExitCode = await Enqueue(context, "backup", null));
        group.AddCommand(create);

        var verify = new Command("verify", "Queue a restore rehearsal for a completed backup.");
        verify.AddOption(id);
        verify.AddOption(generation);
        verify.SetHandler(async (InvocationContext context) =>
        {
            var target = context.ParseResult.GetValueForOption(generation);
            context.ExitCode = target == Guid.Empty
                ? OperationsApi.Fail(2, "Provide a backup generation UUID.")
                : await Enqueue(context, "verify", target);
        });
        group.AddCommand(verify);
        group.AddCommand(restore);
        return group;

        Task<int> Enqueue(InvocationContext context, string kind, Guid? generationId)
        {
            var jobId = context.ParseResult.GetValueForOption(id);
            return jobId == Guid.Empty
                ? Task.FromResult(OperationsApi.Fail(2, "Provide a job UUID."))
                : Send(context, HttpMethod.Post, route, new { id = jobId, kind, generationId });
        }

        Task<int> Send(InvocationContext context, HttpMethod method, string path, object? body, bool array = false)
        {
            var address = context.ParseResult.GetValueForOption(server);
            var operatorTenant = context.ParseResult.GetValueForOption(tenant);
            if (address is null || operatorTenant == Guid.Empty)
                return Task.FromResult(OperationsApi.Fail(2, "Online backup commands require --server and --tenant."));
            return OperationsApi.InvokeAsync(context, address, operatorTenant, method, path, body, "Backup job", array, credentials);
        }
    }

    private static Command CreateRestoreCommand(Func<string, int>? validateRecoveryInstallation)
    {
        var restore = new Command("restore", "Plan or apply an offline server restore on the recovery host.");
        var installation = new Option<DirectoryInfo>("--installation", "Trusted recovery installation directory.")
            { ArgumentHelpName = "directory", IsRequired = true };
        var generation = new Option<DirectoryInfo?>("--generation", "Local completed backup generation.")
            { ArgumentHelpName = "directory" };
        var receipt = new Option<FileInfo?>("--receipt", "Receipt for an encrypted remote backup generation.")
            { ArgumentHelpName = "file" };
        var target = new Option<FileInfo>("--target", "Recovery target JSON file.")
            { ArgumentHelpName = "file", IsRequired = true };
        var confirm = new Option<string?>("--confirm", "Apply the plan with this exact confirmation value.")
            { ArgumentHelpName = "sha256" };
        var state = new Option<string?>("--state-dir", "New absolute directory for the local execution report.")
            { ArgumentHelpName = "directory" };
        restore.AddOption(installation);
        restore.AddOption(generation);
        restore.AddOption(receipt);
        restore.AddOption(target);
        restore.AddOption(confirm);
        restore.AddOption(state);
        restore.SetHandler(async (InvocationContext context) =>
        {
            var parsed = context.ParseResult;
            var local = parsed.GetValueForOption(generation);
            var remote = parsed.GetValueForOption(receipt);
            var confirmation = parsed.GetValueForOption(confirm);
            var stateDir = parsed.GetValueForOption(state);
            if ((local is null) == (remote is null) || (confirmation is null) != (stateDir is null))
            {
                context.ExitCode = OperationsApi.Fail(2, "Choose a generation or receipt. Use --confirm and --state-dir together.");
                return;
            }

            var root = parsed.GetValueForOption(installation)!.FullName;
            var tool = Path.Combine(root, "scripts", "upgrade", "restore-installation.py");
            if (!File.Exists(tool))
            {
                context.ExitCode = OperationsApi.Fail(4, "The recovery installation does not contain the host restore tool.");
                return;
            }

            if (validateRecoveryInstallation?.Invoke(root) is int editionResult && editionResult != 0)
            {
                context.ExitCode = editionResult;
                return;
            }

            var start = new ProcessStartInfo("python3") { UseShellExecute = false };
            start.ArgumentList.Add(tool);
            start.ArgumentList.Add(local is null ? "--receipt" : "--generation");
            start.ArgumentList.Add(local?.FullName ?? remote!.FullName);
            start.ArgumentList.Add("--target");
            start.ArgumentList.Add(parsed.GetValueForOption(target)!.FullName);
            if (confirmation is not null)
            {
                start.ArgumentList.Add("--confirm");
                start.ArgumentList.Add(confirmation);
                start.ArgumentList.Add("--state-dir");
                start.ArgumentList.Add(stateDir!);
            }

            try
            {
                using var process = Process.Start(start)!;
                // The host tool handles terminal signals and records any interrupted apply.
                await process.WaitForExitAsync();
                context.ExitCode = process.ExitCode;
            }
            catch (Win32Exception)
            {
                context.ExitCode = OperationsApi.Fail(1, "Could not start Python 3 on the recovery host.");
            }
        });
        return restore;
    }

    internal static void WriteHelp(HelpContext help, Command group)
    {
        var output = help.Output;
        if (help.Command == group)
        {
            output.WriteLine("Use backup jobs --help for online requests or backup restore --help for offline recovery.");
            return;
        }
        if (!group.Subcommands.Contains(help.Command))
            return;

        var action = help.Command.Name;
        if (action == "restore")
        {
            output.WriteLine("Print a recovery plan with --installation, --target, and either --generation or --receipt.");
            output.WriteLine("Repeat with the printed --confirm value and a new --state-dir to apply the plan.");
            output.WriteLine("Example: sddp-cli backup restore --installation /opt/sddp --target recovery.json --receipt receipt.json");
            output.WriteLine("Runs on the recovery host with an approved writer fence and independent security replay inputs.");
            return;
        }
        var arguments = action switch
        {
            "verify" => """ --job "$JOB_ID" --generation "$GENERATION_ID" """,
            "jobs" => "",
            _ => """ --job "$JOB_ID" """
        };
        output.WriteLine("Example (POSIX shell):");
        output.WriteLine($"""  printf '%s\n' "$SDDP_ACCESS_TOKEN" | sddp-cli backup {action} \""");
        output.WriteLine($"""    --server "$SDDP_URL" --tenant "$TENANT_ID"{arguments.TrimEnd()}""");
        output.WriteLine();
        output.WriteLine("Provide the installation operator's access token on standard input.");
        output.WriteLine("Successful requests print JSON. Queued jobs run through the host recovery tool.");
        output.WriteLine("Exit codes: 0 success, 1 request error, 2 invalid input, 3 denied, 4 missing, 5 conflict.");
    }
}
