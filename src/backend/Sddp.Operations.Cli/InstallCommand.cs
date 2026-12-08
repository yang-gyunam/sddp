using System.CommandLine;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using System.ComponentModel;
using System.Diagnostics;

namespace Sddp.Operations.Cli;

internal static partial class InstallCommand
{
    private const string AdminPasswordInputOption = "--admin-password-stdin";
    private delegate Task<int> RunInstall(ParseResult parsed, string directory, ProcessStartInfo start);

    internal static Command Create(string edition)
    {
        var command = new Command("install", "Set up a fresh Docker installation from a matching SDDP release.");
        var installation = new Option<DirectoryInfo?>("--installation", "Trusted SDDP release directory. Defaults to the current directory.");
        var seedTest = new Option<bool>("--seed-test", "Include the test data for a disposable evaluation database.");
        var adminPassword = new Option<bool>(AdminPasswordInputOption, "Read the first DB administrator password as one line on standard input.");
        command.AddOption(installation);
        command.AddOption(seedTest);
        command.AddOption(adminPassword);
        RunInstall runInstall = static (_, _, start) => RunSetupAsync(start);
        ConfigureEdition(command, ref runInstall);
        command.SetHandler(async (InvocationContext context) =>
        {
            var parsed = context.ParseResult;
            var directory = parsed.GetValueForOption(installation)?.FullName ?? Directory.GetCurrentDirectory();
            context.ExitCode = await InstallAsync(directory, edition, parsed.GetValueForOption(seedTest),
                parsed.GetValueForOption(adminPassword), parsed, runInstall);
        });
        return command;
    }

    static partial void ConfigureEdition(Command command, ref RunInstall runInstall);

    internal static void AddEditionCommands(RootCommand root) => ConfigureEditionCommands(root);

    static partial void ConfigureEditionCommands(RootCommand root);

    private static async Task<int> InstallAsync(string directory, string edition, bool seedTest,
        bool readAdminPassword, ParseResult parsed, RunInstall runInstall)
    {
        var script = Path.Combine(directory, "scripts", "deploy", "docker-setup.sh");
        if (!File.Exists(script) || !File.Exists(Path.Combine(directory, "docker-compose.yml")))
            return OperationsApi.Fail(4, "Use --installation with an SDDP release directory containing the Docker setup files.");

        var editionResult = InstallationEdition.Validate(directory, edition);
        if (editionResult != 0)
            return editionResult;
        if (readAdminPassword && !Console.IsInputRedirected)
            return OperationsApi.Fail(2, "Supply the administrator password with redirected standard input.");

        var start = new ProcessStartInfo("/bin/sh") { WorkingDirectory = directory, UseShellExecute = false };
        start.ArgumentList.Add(script);
        if (seedTest)
            start.ArgumentList.Add("--seed-test");
        if (readAdminPassword)
            start.ArgumentList.Add(AdminPasswordInputOption);

        return await runInstall(parsed, directory, start);
    }

    private static async Task<int> RunSetupAsync(ProcessStartInfo start)
    {
        try
        {
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (Win32Exception)
        {
            return OperationsApi.Fail(1, "Could not start the Docker setup shell.");
        }
    }
}
