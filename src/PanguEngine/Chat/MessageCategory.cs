namespace PanguEngine.Chat;

/// <summary>
/// Identifies a category of chat or system message.
/// </summary>
/// <param name="displayName">The label shown for the category in the chat filter.</param>
/// <param name="alwaysVisible">Whether the category is available before a message is received.</param>
public sealed class MessageCategory(string displayName, bool alwaysVisible = false)
{
    /// <summary>Gets the label shown for this category.</summary>
    public string DisplayName { get; } = displayName;

    /// <summary>Gets whether this category is available before a message is received.</summary>
    public bool AlwaysVisible { get; } = alwaysVisible;
}
