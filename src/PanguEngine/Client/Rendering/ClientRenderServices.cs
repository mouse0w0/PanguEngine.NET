using PanguEngine.Client.Resources.Items;

namespace PanguEngine.Client.Rendering;

public static class ClientRenderServices
{
    private static ItemIconCache? _itemIcons;

    /// <summary>The shared item icon cache used by this client's UI and renderer.</summary>
    public static ItemIconCache ItemIcons => _itemIcons ?? throw new InvalidOperationException(
        "Client render services have not been initialized.");

    internal static void Initialize()
    {
        if (_itemIcons is not null)
            throw new InvalidOperationException("Client render services are already initialized.");

        _itemIcons = new ItemIconCache();
    }

    internal static void Shutdown() => _itemIcons = null;
}