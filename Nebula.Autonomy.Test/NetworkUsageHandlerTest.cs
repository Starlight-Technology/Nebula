using System.Net;
using System.Text;

using Nebula.Core.Autonomy;
using Nebula.Services.Autonomy;

namespace Nebula.Autonomy.Test;

public sealed class NetworkUsageHandlerTest
{
    [Fact]
    public async Task Active_scope_counts_request_and_response_payload_bytes()
    {
        var body = Encoding.UTF8.GetBytes("response-body");
        var inner = new StubHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(body))
        });
        using var client = new HttpClient(new NetworkUsageHandler { InnerHandler = inner });
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://example.test/")
        {
            Content = new StringContent("hello", Encoding.UTF8, "text/plain")
        };

        var reported = 0L;
        using (NetworkUsageTracking.Begin(bytes => reported += bytes))
        {
            using var response = await client.SendAsync(request);
        }

        Assert.Equal(5 + body.Length, reported);
    }

    [Fact]
    public async Task Response_headers_read_reports_bytes_as_the_stream_is_consumed()
    {
        var inner = new StubHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes("streamed")))
        });
        using var client = new HttpClient(new NetworkUsageHandler { InnerHandler = inner });

        var reported = 0L;
        using (NetworkUsageTracking.Begin(bytes => reported += bytes))
        {
            using var response = await client.GetAsync(
                "http://example.test/",
                HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(0, reported);

            using var stream = await response.Content.ReadAsStreamAsync();
            var buffer = new byte[4];
            _ = await stream.ReadAsync(buffer);
        }

        Assert.Equal(4, reported);
    }

    [Fact]
    public async Task Inactive_scope_does_not_report_bytes()
    {
        var inner = new StubHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1, 2, 3])
        });
        using var client = new HttpClient(new NetworkUsageHandler { InnerHandler = inner });

        using var response = await client.GetAsync("http://example.test/");

        Assert.False(NetworkUsageTracking.IsActive);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed class StubHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(response);
    }
}
