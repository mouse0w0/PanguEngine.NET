namespace PanguEngine.Server.Commands;

/// <summary>
/// Encapsulates the execution logic for a registered server command.
/// </summary>
/// <param name="execute">The action that executes the command.</param>
public sealed class Command(Action<ICommandSender, string[]> execute)
{
    /// <summary>Executes the command for the specified sender.</summary>
    /// <param name="sender">The source that invoked the command.</param>
    /// <param name="arguments">The command arguments after the command name.</param>
    public void Execute(ICommandSender sender, string[] arguments) => execute(sender, arguments);
}
