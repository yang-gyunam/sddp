using System.Reflection;
using System.CommandLine;
using Sddp.Operations.Cli;

var edition = typeof(SnapshotCommands).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
    .Single(attribute => attribute.Key == "SddpEdition").Value!;
var label = edition == "ai" ? "Pro" : "Free";
var root = new RootCommand($"Install and manage SDDP ({label}) from the command line.");
root.AddCommand(InstallCommand.Create(edition));
InstallCommand.AddEditionCommands(root);
return await SnapshotCommands.InvokeCliAsync(root, args, directory => InstallationEdition.Validate(directory, edition));
