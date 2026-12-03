using System.CommandLine;
using Sddp.Operations.Cli;

var root = new RootCommand("Manage SDDP from the command line.");
return await SnapshotCommands.InvokeCliAsync(root, args);
