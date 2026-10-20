extern alias ZetlApp;

using System.Net;
using System.Net.Http.Headers;
using Xunit;
using ZetlImageUrlResolver = ZetlApp::ZETL.ZetlImageUrlResolver;

namespace ZETL.Tests;

public sealed class ZetlImageUrlResolverTests
{
    private const string Png =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    [Fact]
    public async Task DownloadTimeoutUsesTheActiveProfileAndLaterInMemoryChanges()
    {
        using var temp = new TempStateFile();
        var settings = new ZetlAppSettingsStore(Path.Combine(Path.GetDirectoryName(temp.Path)!, "settings.json"));
        settings.Settings.DownloadTimeoutSeconds = 1;
        settings.Save();
        var timeouts = new List<TimeSpan>();
        using var client = new HttpClient(new Handler(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("A stalled request must end through cancellation.");
        }));
        var resolver = new ZetlImageUrlResolver(client, getDownloadTimeout: () =>
        {
            var timeout = TimeSpan.FromSeconds(settings.Settings.DownloadTimeoutSeconds);
            timeouts.Add(timeout);
            return timeout;
        });

        Assert.Null(await resolver.TryResolveAsync("https://example.test/slow").WaitAsync(TimeSpan.FromSeconds(5)));
        // No save: the next request must see the active in-memory value rather
        // than the older value on disk or another profile's settings file.
        settings.Settings.DownloadTimeoutSeconds = 0;
        Assert.Null(await resolver.TryResolveAsync("https://example.test/slow").WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(new[] { TimeSpan.FromSeconds(1), TimeSpan.Zero }, timeouts);
    }

    [Theory]
    [InlineData("image/png")]
    [InlineData("application/octet-stream")]
    [InlineData(null)]
    public async Task StandaloneResolverStillAcceptsImagesWithoutCurl(string? mediaType)
    {
        using var client = new HttpClient(new Handler((_, _) => Task.FromResult(ImageResponse(mediaType))));
        var resolver = new ZetlImageUrlResolver(client,
            curlDownloader: (_, _) => throw new InvalidOperationException("An image response must not use curl."));

        var result = await resolver.TryResolveAsync("https://example.test/image");

        Assert.NotNull(result);
        Assert.Equal(1, result.Image.Width);
        Assert.Equal(1, result.Image.Height);
        Assert.Equal("https://example.test/image", result.SourceUrl);
    }

    [Fact]
    public async Task BlockedHttpResponseCanStillResolveThroughCurl()
    {
        using var client = new HttpClient(new Handler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))));
        var resolver = new ZetlImageUrlResolver(client,
            curlDownloader: (_, _) => Task.FromResult<(byte[] Bytes, string FinalUrl)?>(
                (Convert.FromBase64String(Png), "https://cdn.example.test/final")));

        var result = await resolver.TryResolveAsync("https://example.test/blocked");

        Assert.NotNull(result);
        Assert.Equal(1, result.Image.Width);
        Assert.Equal("https://cdn.example.test/final", result.SourceUrl);
    }

    [Fact]
    public async Task CurlFallbackUsesTheSameRequestTimeoutBudget()
    {
        using var client = new HttpClient(new Handler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))));
        CancellationToken curlToken = default;
        var timeoutReads = 0;
        var resolver = new ZetlImageUrlResolver(client,
            curlDownloader: async (_, token) =>
            {
                curlToken = token;
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return null;
            },
            getDownloadTimeout: () =>
            {
                timeoutReads++;
                return TimeSpan.FromMilliseconds(100);
            });

        Assert.Null(await resolver.TryResolveAsync("https://example.test/blocked").WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(curlToken.IsCancellationRequested);
        Assert.Equal(1, timeoutReads);
    }

    [Fact]
    public async Task OversizedResponseIsRejectedWithoutCurl()
    {
        var curlCalls = 0;
        using var client = new HttpClient(new Handler((_, _) =>
        {
            var response = ImageResponse("image/png");
            response.Content.Headers.ContentLength = ZetlImageUrlResolver.MaximumDownloadBytes + 1L;
            return Task.FromResult(response);
        }));
        var resolver = new ZetlImageUrlResolver(client,
            curlDownloader: (_, _) =>
            {
                curlCalls++;
                return Task.FromResult<(byte[] Bytes, string FinalUrl)?>(null);
            });

        Assert.Null(await resolver.TryResolveAsync("https://example.test/large"));
        Assert.Equal(0, curlCalls);
    }

    [Fact]
    public async Task TextAndInlineImagesDoNotReadDownloadSettingsOrSendRequests()
    {
        using var client = new HttpClient(new Handler((_, _) =>
            throw new InvalidOperationException("This input must not send an HTTP request.")));
        var resolver = new ZetlImageUrlResolver(client,
            getDownloadTimeout: () => throw new InvalidOperationException("This input needs no download timeout."));

        Assert.Null(await resolver.TryResolveAsync("ordinary note"));
        Assert.Null(await resolver.TryResolveAsync("ftp://example.test/image.png"));
        var inline = await resolver.TryResolveAsync($"data:image/png;base64,{Png}");
        Assert.NotNull(inline);
        Assert.Null(inline.SourceUrl);
        Assert.Equal(1, inline.Image.Width);
    }

    private static HttpResponseMessage ImageResponse(string? mediaType)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Convert.FromBase64String(Png))
        };
        if (mediaType is not null)
        {
            response.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        }
        return response;
    }

    private sealed class Handler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
