using PanguEngine.Chat;
using PanguEngine.Client.Game;

namespace PanguEngine.Tests.Client.Game;

public sealed class ChatHistoryTests
{
    [Fact]
    public void FiltersAreIndependentAndDoNotDiscardMessages()
    {
        var history = new ChatHistory();
        foreach (var category in new[] { BuiltinMessageCategories.Public, BuiltinMessageCategories.System,
                     BuiltinMessageCategories.Command })
        {
            Assert.True(history.IsAvailable(category));
            Assert.True(history.IsEnabled(category));
        }

        var chat = new ChatMessage(BuiltinMessageCategories.Public, "Alice: Hello");
        var command = new ChatMessage(BuiltinMessageCategories.Command, "Teleported.");
        history.SetEnabled(BuiltinMessageCategories.Public, false);
        history.Add(chat);
        history.Add(command);
        Assert.Equal(command, Assert.Single(history.VisibleMessages));

        history.SetEnabled(BuiltinMessageCategories.Command, false);
        history.SetEnabled(BuiltinMessageCategories.Public, true);
        Assert.Equal(chat, Assert.Single(history.VisibleMessages));
        history.SetEnabled(BuiltinMessageCategories.Command, true);
        Assert.Equal([chat, command], history.VisibleMessages);
    }

    [Fact]
    public void OptionalFilterAppearsIndependentlyAndSurvivesMessageEviction()
    {
        var category = new MessageCategory("Custom");
        var other = new MessageCategory("Custom");
        var history = new ChatHistory();
        Assert.False(history.IsAvailable(category));
        var message = new ChatMessage(category, "Message");
        history.Add(message);
        Assert.True(history.IsAvailable(category));
        Assert.False(history.IsAvailable(other));
        Assert.Equal(message, Assert.Single(history.VisibleMessages));
        history.SetEnabled(category, false);
        for (var index = 0; index < 200; index++)
            history.Add(new(BuiltinMessageCategories.Public, $"Alice: {index}"));
        history.SetEnabled(category, true);
        Assert.True(history.IsAvailable(category));
        Assert.Equal(200, history.VisibleMessages.Count());
        Assert.DoesNotContain(message, history.VisibleMessages);
    }

    [Fact]
    public void InputBrowsingRestoresDraftAndEvictsOldEntries()
    {
        var history = new ChatHistory();
        for (var index = 0; index <= 200; index++)
            history.RecordInput($"/tp {index} 0 0");

        history.BeginInput();
        var input = history.BrowseInput(-1, "draft");
        Assert.Equal("/tp 200 0 0", input);
        input = history.BrowseInput(-1, input);
        Assert.Equal("/tp 199 0 0", input);
        for (var index = 0; index < 200; index++)
            input = history.BrowseInput(-1, input);
        Assert.Equal("/tp 1 0 0", input);
        for (var index = 0; index < 200; index++)
            input = history.BrowseInput(1, input);
        Assert.Equal("draft", input);
        Assert.Empty(history.VisibleMessages);
    }
}
