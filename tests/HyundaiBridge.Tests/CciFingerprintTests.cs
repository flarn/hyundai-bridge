using System.Text;
using HyundaiBridge.Hyundai;
using Xunit;

namespace HyundaiBridge.Tests;

public sealed class CciFingerprintTests
{
    [Fact]
    public void MatchesIndependentLiveVerifiedHyundaiVector()
    {
        Assert.Equal("df04e3dadd52288ce5b280b368af261272556b5360adbc90a817a167526e2946",
            CciFingerprint.Compute("1792000084084", ""));
    }

    [Fact]
    public async Task SignatureCoversTheActualBodyAndPreservesCredentials()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://cci-api-eu.hyundai.com/auth/v2/token-refresh");
        request.Headers.TryAddWithoutValidation("client-device-id", "test-device");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer synthetic-access");
        request.Headers.TryAddWithoutValidation("exchangeable-token", "synthetic-exchange");
        request.Content = new StringContent("{\"refreshToken\": \"synthetic\"}", Encoding.UTF8, "application/json");
        var body = await request.Content.ReadAsStringAsync();
        CciFingerprint.Sign(request, DateTimeOffset.FromUnixTimeMilliseconds(1792000084084), body);
        Assert.Equal(CciFingerprint.Compute("1792000084084", body), request.Headers.GetValues("X-Fingerprint").Single());
        Assert.Equal("synthetic-access", request.Headers.Authorization!.Parameter);
        Assert.Equal("synthetic-exchange", request.Headers.GetValues("exchangeable-token").Single());
        Assert.Equal("HyundaiEU", request.Headers.GetValues("client-name").Single());
        Assert.Equal("1.4.0", request.Headers.GetValues("client-version").Single());
        Assert.Equal("android", request.Headers.GetValues("client-os-code").Single());
        Assert.Equal(body, await request.Content.ReadAsStringAsync());
        Assert.NotEqual(CciFingerprint.Compute("1792000084084", ""), request.Headers.GetValues("X-Fingerprint").Single());
    }

    [Fact]
    public void RemovesOnlyAsciiWhitespaceAndKeepsUnicodeWhitespace()
    {
        Assert.Equal(CciFingerprint.Compute("1", "{}"), CciFingerprint.Compute("1", " \t\r\n\f\v{ }"));
        Assert.NotEqual(CciFingerprint.Compute("1", ""), CciFingerprint.Compute("1", "\u00a0"));
        Assert.NotEqual(CciFingerprint.Compute("1", "{}"), CciFingerprint.Compute("2", "{}"));
    }
}
