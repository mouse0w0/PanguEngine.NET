namespace PanguEngine.Network;

/// <summary>Describes an online player independently of the player's current world and entity.</summary>
/// <param name="NetworkId">The server-wide identifier for this login, independent of the entity identifier.</param>
/// <param name="Username">The accepted username with its original casing.</param>
/// <param name="Ping">The last reported round-trip time, or null if no measurement is available.</param>
public readonly record struct PlayerInfo(uint NetworkId, string Username, TimeSpan? Ping);