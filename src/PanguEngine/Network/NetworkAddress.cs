using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace PanguEngine.Network;

/// <summary>A remote host name or IP address and its port.</summary>
/// <param name="Host">The host name or IP address without IPv6 brackets.</param>
/// <param name="Port">The remote port.</param>
public readonly record struct NetworkAddress(string Host, int Port)
{
    /// <summary>The port used when an address omits its port.</summary>
    public const int DefaultPort = 20202;

    /// <summary>Parses a host name or IP address with an optional port.</summary>
    /// <param name="text">The address text, with IPv6 brackets when specifying a port.</param>
    /// <returns>The host and its effective port.</returns>
    /// <exception cref="FormatException">The host or port is invalid.</exception>
    public static NetworkAddress Parse(string text)
    {
        text = text.Trim();
        var host = text;
        string? portText = null;
        if (text.StartsWith('['))
        {
            var end = text.IndexOf(']');
            if (end < 0 || !IPAddress.TryParse(text[1..end], out var address) ||
                address.AddressFamily != AddressFamily.InterNetworkV6)
                throw new FormatException("Invalid IPv6 address format.");
            host = text[1..end];
            if (end + 1 < text.Length)
            {
                if (text[end + 1] != ':')
                    throw new FormatException("A colon must separate the IPv6 address from the port.");
                portText = text[(end + 2)..];
            }
        }
        else if (text.Count(character => character == ':') == 1)
        {
            var separator = text.IndexOf(':');
            host = text[..separator];
            portText = text[(separator + 1)..];
        }
        else if (text.Contains(':') &&
                 (!IPAddress.TryParse(text, out var bareAddress) ||
                  bareAddress.AddressFamily != AddressFamily.InterNetworkV6))
            throw new FormatException("Invalid IPv6 address format.");

        var hostType = Uri.CheckHostName(host);
        if (host.Length == 0 || hostType == UriHostNameType.Unknown)
            throw new FormatException("Enter a valid IP address or host name.");
        if (hostType == UriHostNameType.Dns && host.Length > (host.EndsWith('.') ? 254 : 253))
            throw new FormatException("The host name is too long.");
        var port = DefaultPort;
        if (portText is not null &&
            (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) ||
             port is < 1 or > 65535))
            throw new FormatException("The port must be an integer between 1 and 65535.");
        return new NetworkAddress(host, port);
    }

    /// <summary>Converts this address to an IP endpoint without resolving host names.</summary>
    /// <returns>The IP endpoint with this address's host and port.</returns>
    /// <exception cref="FormatException">The host is not an IP address.</exception>
    public IPEndPoint GetIPEndPoint()
    {
        if (!IPAddress.TryParse(Host, out var address))
            throw new FormatException("The host must be an IP address.");

        return new IPEndPoint(address, Port);
    }

    /// <summary>Formats the host and port as a reusable address string.</summary>
    /// <returns>The host and port, with brackets around IPv6 addresses.</returns>
    public override string ToString() => Host.Contains(':')
        ? $"[{Host}]:{Port.ToString(CultureInfo.InvariantCulture)}"
        : $"{Host}:{Port.ToString(CultureInfo.InvariantCulture)}";
}