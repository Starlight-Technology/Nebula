using System.Net;
using System.Net.Http.Headers;

using Nebula.Core.Learning;
using Nebula.Core.Web;
using Nebula.Services.Learning;
using Nebula.Services.Web;

namespace Nebula.Agent.Test.Web;

public sealed class NebulaWebRequestServiceTest
{
    [Fact]
    public async Task send_posts_body_to_public_endpoint()
    {
        var handler = new CapturingHandler(
            new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(
                    "{\"id\":1}",
                    System.Text.Encoding.UTF8,
                    "application/json")
            });
        var service = CreateService(handler);

        var response = await service.SendAsync(
            new NebulaWebRequest(
                NebulaWebRequestMethod.Post,
                "https://1.1.1.1/items",
                "name=nebula",
                "application/x-www-form-urlencoded"));

        Assert.True(response.IsSuccess);
        Assert.Equal(201, response.StatusCode);
        Assert.Contains("nebula", handler.LastBody);
        Assert.Equal(HttpMethod.Post, handler.LastRequest?.Method);
    }

    [Fact]
    public async Task send_blocks_loopback_before_network()
    {
        var handler = new CapturingHandler(
            new HttpResponseMessage(HttpStatusCode.OK));
        var service = CreateService(handler);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.SendAsync(
                new NebulaWebRequest(
                    NebulaWebRequestMethod.Post,
                    "http://127.0.0.1/admin")));

        Assert.Contains("blocked", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task send_does_not_follow_redirects()
    {
        var handler = new CapturingHandler(
            new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("http://127.0.0.1/private") }
            });
        var service = CreateService(handler);

        var response = await service.SendAsync(
            new NebulaWebRequest(
                NebulaWebRequestMethod.Post,
                "https://1.1.1.1/submit"));

        Assert.True(response.IsRedirect);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal("http://127.0.0.1/private", response.Location?.ToString());
    }

    [Fact]
    public async Task send_blocks_sensitive_upload()
    {
        var path = Path.Combine(Path.GetTempPath(), $".env-{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(path, "SECRET=1");
        try
        {
            var service = CreateService(
                new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK)));

            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.SendAsync(
                    new NebulaWebRequest(
                        NebulaWebRequestMethod.Post,
                        "https://1.1.1.1/upload",
                        UploadPath: path)));

            Assert.Contains("blocked", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task send_uploads_one_workspace_file_as_multipart()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nebula-upload-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(path, "hello");
        try
        {
            var handler = new CapturingHandler(
                new HttpResponseMessage(HttpStatusCode.Accepted)
                {
                    Content = new StringContent("ok")
                });
            var service = CreateService(handler);

            var response = await service.SendAsync(
                new NebulaWebRequest(
                    NebulaWebRequestMethod.Put,
                    "https://1.1.1.1/upload",
                    Body: "description=test",
                    UploadPath: path,
                    UploadFieldName: "attachment"));

            Assert.True(response.IsSuccess);
            Assert.Equal("multipart/form-data", handler.LastRequestContentType?.MediaType);
            Assert.Contains("hello", handler.LastBody);
            Assert.Contains("description=test", handler.LastBody);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task send_rejects_unsupported_content_type()
    {
        var service = CreateService(
            new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK)));

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.SendAsync(
                new NebulaWebRequest(
                    NebulaWebRequestMethod.Post,
                    "https://1.1.1.1/submit",
                    Body: "x",
                    ContentType: "text/html")));
    }

    private static NebulaWebRequestService CreateService(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        return new NebulaWebRequestService(
            client,
            new WebResearchOptions { TimeoutSeconds = 10 },
            new NoopRateLimiter());
    }

    private sealed class NoopRateLimiter : IDomainRateLimiter
    {
        public Task WaitAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class CapturingHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        public HttpRequestMessage? LastRequest { get; private set; }

        public string LastBody { get; private set; } = string.Empty;

        public MediaTypeHeaderValue? LastRequestContentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequest = request;
            LastRequestContentType = request.Content?.Headers.ContentType;
            if (request.Content is not null)
            {
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return response;
        }
    }
}
