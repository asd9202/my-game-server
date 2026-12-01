using System.Net;
using MyGame.LoginServer.Http;

namespace MyGame.LoginServer.Tests.Http;

public sealed class RateLimitPartitionKeyTests
{
    [Fact]
    public void Ipv4_UsesFullAddress()
    {
        Assert.Equal("203.0.113.7", RateLimitPolicies.PartitionKeyFor(IPAddress.Parse("203.0.113.7")));
    }

    [Fact]
    public void Ipv4MappedIpv6_IsNormalizedToIpv4()
    {
        Assert.Equal("203.0.113.7", RateLimitPolicies.PartitionKeyFor(IPAddress.Parse("::ffff:203.0.113.7")));
    }

    [Fact]
    public void Ipv6_SameSlash64_SharesPartition()
    {
        // 2001:db8::/32 는 문서·예제용 대역이다.
        var a = RateLimitPolicies.PartitionKeyFor(IPAddress.Parse("2001:db8:1:2:aaaa::1"));
        var b = RateLimitPolicies.PartitionKeyFor(IPAddress.Parse("2001:db8:1:2:bbbb:cccc:dddd:eeee"));

        Assert.Equal("2001:db8:1:2::/64", a);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Ipv6_DifferentSlash64_UsesDifferentPartitions()
    {
        var a = RateLimitPolicies.PartitionKeyFor(IPAddress.Parse("2001:db8:1:2::1"));
        var b = RateLimitPolicies.PartitionKeyFor(IPAddress.Parse("2001:db8:1:3::1"));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void MissingAddress_UsesUnknownPartition()
    {
        Assert.Equal("unknown", RateLimitPolicies.PartitionKeyFor(null));
    }
}
