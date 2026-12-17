using System.Net;
using System.Security.Cryptography;
using FufuLauncher.Updates;
using Updater;
using Xunit;

namespace UpdateFufuLauncher.Tests;

public sealed class UpdateConfigTests
{
    private const string HardenedRepo = "rhli1327/FufuLauncher";

    [Fact]
    public void ManualDownloadUsesHardenedReleases()
    {
        Assert.Equal($"https://github.com/{HardenedRepo}/releases", ApiEndpoints.DownloadPageUrl);
    }

    [Theory]
    [InlineData(false, "releases/latest")]
    [InlineData(true, "releases?per_page=100")]
    public async Task MissingReleaseStaysOnSelectedChannel(bool preview, string endpoint)
    {
        var handler = new ConfigHandler(() => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var client = new HttpClient(handler);

        Assert.Null(await new ReleaseUpdateClient(client).GetLatestAsync(preview));
        Assert.Equal(new[] { $"https://api.github.com/repos/{HardenedRepo}/{endpoint}" }, handler.RequestedUrls);
    }

    [Theory]
    [InlineData(false, """{"draft":false,"prerelease":false,"assets":[]}""")]
    [InlineData(true, """[{"draft":false,"prerelease":true,"published_at":"2026-12-16T10:00:00Z","assets":[]}]""")]
    public async Task IncompleteReleaseCannotFallBackToUnverifiedMetadata(bool preview, string metadata)
    {
        var handler = new ConfigHandler(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(metadata)
        });
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseUpdateClient(client).GetLatestAsync(preview));
        Assert.Single(handler.RequestedUrls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransportCancellationNeverSwitchesUpdateSource(bool hasTransportError)
    {
        var cancellation = new TaskCanceledException("Request canceled",
            hasTransportError ? new HttpRequestException("Connection closed") : null);
        var handler = new ConfigHandler(() => throw cancellation);
        using var client = new HttpClient(handler);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReleaseUpdateClient(client).GetLatestAsync());
        Assert.Equal(new[] { $"https://api.github.com/repos/{HardenedRepo}/releases/latest" }, handler.RequestedUrls);
    }

    [Fact]
    public void InstallerRequiresMatchingDigestBeforeLaunch()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "installer fixture");
            var digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
            Assert.False(InstallerIntegrity.VerifyFileSha256(path, null));
            Assert.False(InstallerIntegrity.VerifyFileSha256(path, ""));
            Assert.True(InstallerIntegrity.VerifyFileSha256(path, digest));
            File.AppendAllText(path, "changed");
            Assert.False(InstallerIntegrity.VerifyFileSha256(path, digest));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class ConfigHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> RequestedUrls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestedUrls.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(respond());
        }
    }
}
