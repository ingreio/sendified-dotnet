namespace Sendified.Tests;

public sealed class WebhookVerifierTests
{
    private const string Secret = "whsec_test_sendified_secret";
    private const string Digest = "65b45a3dcb7238b9ff1965642b48d7204b07051bc582767eefd60538a49f8a38";
    private const string Header = "t=1797292800,v1=" + Digest;
    private const long Timestamp = 1797292800;
    private static readonly byte[] Payload = """{"id":"evt_1","type":"email.delivered"}"""u8.ToArray();

    [Theory]
    [InlineData(300, true)]
    [InlineData(-300, true)]
    [InlineData(301, false)]
    [InlineData(-301, false)]
    public void AppliesDefaultToleranceInBothDirections(int skew, bool expected)
    {
        Assert.Equal(expected, WebhookVerifier.VerifyWebhook(Payload, Header, Secret,
            now: DateTimeOffset.FromUnixTimeSeconds(Timestamp + skew)));
    }

    [Fact]
    public void SupportsCustomToleranceAndReplayCheckOptOut()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(Timestamp + 301);
        Assert.True(WebhookVerifier.VerifyWebhook(Payload, Header, Secret, 301, now));
        Assert.True(WebhookVerifier.VerifyWebhook(Payload, Header, Secret, -1, now.AddYears(1)));
        Assert.False(WebhookVerifier.VerifyWebhook(Payload, Header, Secret, 0, now));
    }

    [Fact]
    public void AcceptsRotatedSignaturesAndRepeatedMatchingTimestamp()
    {
        var header = $"t={Timestamp},t={Timestamp},v1=xyz,v1={new string('0', 64)},v1={Digest.ToUpperInvariant()}";
        Assert.True(WebhookVerifier.VerifyWebhook(Payload, header, Secret, -1));
    }

    [Theory]
    [InlineData("")]
    [InlineData(Header + ",t")]
    [InlineData(" t ," + Header)]
    [InlineData("v1=" + Digest)]
    [InlineData("t=broken,v1=" + Digest)]
    [InlineData("t=9223372036854775808,v1=" + Digest)]
    [InlineData("t=1797292800,t=1797292801,v1=" + Digest)]
    [InlineData("t=1797292800,t=01797292800,v1=" + Digest)]
    [InlineData("t=1797292800,v1=xyz")]
    [InlineData("t=1797292800,v1=0000000000000000000000000000000000000000000000000000000000000000")]
    public void RejectsMalformedConflictingOrWrongSignatures(string header) =>
        Assert.False(WebhookVerifier.VerifyWebhook(Payload, header, Secret, -1));

    [Fact]
    public void RejectsEvenAByteChangeAndRejectsEmptySecrets()
    {
        Assert.False(WebhookVerifier.VerifyWebhook([..Payload, 10], Header, Secret, -1));
        Assert.False(WebhookVerifier.VerifyWebhook(Payload, Header, "", -1));
    }
}
