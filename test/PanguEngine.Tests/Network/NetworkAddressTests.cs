using PanguEngine.Network;

namespace PanguEngine.Tests.Network;

public sealed class NetworkAddressTests
{
    [Fact]
    public void RejectsDnsNamesBeyondTheResolverLengthLimit()
    {
        var label = new string('a', 63);
        var host = $"{label}.{label}.{label}.{label}";
        Assert.Throws<FormatException>(() => NetworkAddress.Parse(host));
        Assert.Throws<FormatException>(() => NetworkAddress.Parse(host + "."));
        Assert.Throws<FormatException>(() => NetworkAddress.Parse(host[..^1]));
        Assert.Throws<FormatException>(() => NetworkAddress.Parse(host[..^1] + "."));
        var longest = host[..^2];
        Assert.Equal(longest, NetworkAddress.Parse(longest).Host);
        Assert.Equal(longest + ".", NetworkAddress.Parse(longest + ".").Host);
    }

    [Theory]
    [InlineData("example.org:25565", "example.org", 25565)]
    [InlineData("127.0.0.1", "127.0.0.1", 20202)]
    [InlineData("::1", "::1", 20202)]
    [InlineData("[::1]:25565", "::1", 25565)]
    public void ParsesHostAndPortWithoutTreatingIPv6SegmentsAsPorts(string text, string host, int port)
    {
        var address = NetworkAddress.Parse(text);
        Assert.Equal(host, address.Host);
        Assert.Equal(port, address.Port);
    }

    [Fact]
    public void FormattedIPv6AddressCanBeParsedWithItsPort()
    {
        var address = NetworkAddress.Parse("[::1]:25000");
        var parsed = NetworkAddress.Parse(address.ToString());
        Assert.Equal(address, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[::1")]
    [InlineData("[127.0.0.1]:20202")]
    [InlineData("[::1]garbage")]
    [InlineData("host:0")]
    [InlineData("host:65536")]
    [InlineData("host:")]
    [InlineData("host:abc")]
    [InlineData("2001:db8::1/64")]
    public void RejectsMalformedAddressOrPort(string text)
    {
        Assert.Throws<FormatException>(() => NetworkAddress.Parse(text));
    }

    [Fact]
    public void GettingIPEndPointRejectsHostNames()
    {
        var address = NetworkAddress.Parse("localhost:25000");

        Assert.Throws<FormatException>(() => address.GetIPEndPoint());
    }
}