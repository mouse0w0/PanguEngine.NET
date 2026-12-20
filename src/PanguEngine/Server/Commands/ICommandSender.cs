using PanguEngine.Chat;

namespace PanguEngine.Server.Commands;

/// <summary>
/// Represents a source that can receive command feedback.
/// </summary>
public interface ICommandSender
{
    /// <summary>Sends a message to this command source.</summary>
    /// <param name="category">The category of the message.</param>
    /// <param name="text">The complete message text.</param>
    void SendMessage(MessageCategory category, string text);
}
