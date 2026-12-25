using Microsoft.Extensions.Logging;
using PanguEngine.Modding;

namespace PanguEngine.Mods.Shanhe;

/// <summary>Provides the entry point for the Shanhe mod.</summary>
public sealed class ShanheMod : IMod
{
    /// <inheritdoc />
    public void Configure(ModConfigureContext context)
    {
        var mod = context.Mod;
        mod.Logger.LogInformation("Loaded mod {Id} {Version}.", mod.Info.Id, mod.Info.Version);
    }
}