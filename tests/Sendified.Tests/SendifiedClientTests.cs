using System.Net;
using System.Text.Json.Nodes;

namespace Sendified.Tests;

public sealed class SendifiedClientTests
{
    [Fact]
    public async Task SendsEmailWithBase64AttachmentsAndIdempotencyHeader()
    {
        using var http = new HttpClient(new Handler(async (request, _) =>
        {
            AssertRequest(request, HttpMethod.Post, "https://api.sendified.com/v1/emails", "email-idempotency");
            AssertJson("""
                {
                  "from":"sender@example.com","to":["ada@example.com","grace@example.com"],
                  "cc":["cc@example.com"],"bcc":["bcc@example.com"],"replyTo":["reply@example.com"],
                  "subject":"Hello","text":"Body","html":"<p>Body</p>","headers":{"X-Example":"conformance"},
                  "attachments":[
                    {"filename":"raw.bin","content":"AAEC/w==","contentType":"application/octet-stream"},
                    {"filename":"already-encoded.txt","content":"aGVsbG8="}
                  ]
                }
                """, await request.Content!.ReadAsStringAsync());
            return Response(HttpStatusCode.OK, """{"id":"eml_1","status":"sent","providerId":"ses_1"}""");
        }));
        var client = new SendifiedClient("conformance-key", httpClient: http);

        var result = await client.Emails.SendAsync(new EmailRequest(
            "sender@example.com", ["ada@example.com", "grace@example.com"], "Hello")
        {
            Cc = ["cc@example.com"], Bcc = ["bcc@example.com"], ReplyTo = ["reply@example.com"],
            Text = "Body", Html = "<p>Body</p>", Headers = new Dictionary<string, string> { ["X-Example"] = "conformance" },
            Attachments = [new("raw.bin", [0, 1, 2, 255], "application/octet-stream"), new("already-encoded.txt", "hello"u8.ToArray())],
            IdempotencyKey = "email-idempotency",
        });

        Assert.Equal(new SendResponse("eml_1", "sent", "ses_1"), result);
    }

    [Fact]
    public async Task SendsPushPreservingExplicitFalseZeroAndNestedData()
    {
        using var http = new HttpClient(new Handler(async (request, _) =>
        {
            AssertRequest(request, HttpMethod.Post, "https://fixture.example/v1/push", "push-idempotency");
            AssertJson("""
                {"app":"example","platform":"apns","token":"fixture-push-ok","sandbox":false,
                "alert":{"title":"Hello","body":"Body","subtitle":"Update"},"badge":0,"refresh":true,
                "category":"message","threadId":"thread","collapseId":"collapse","data":{"count":3,"extra":[true,null]}}
                """, await request.Content!.ReadAsStringAsync());
            return Response(HttpStatusCode.OK, """{"id":"psh_1","status":"delivered"}""");
        }));
        var client = new SendifiedClient("conformance-key", "https://fixture.example/", http);
        var result = await client.Push.SendAsync(new PushRequest("apns", "fixture-push-ok")
        {
            App = "example", Sandbox = false, Alert = new("Hello", "Body", "Update"), Badge = 0,
            Refresh = true, Category = "message", ThreadId = "thread", CollapseId = "collapse",
            Data = new { count = 3, extra = new bool?[] { true, null } }, IdempotencyKey = "push-idempotency",
        });

        Assert.Equal(new SendResponse("psh_1", "delivered", null), result);
    }

    [Fact]
    public async Task EscapesMessageIdAndReadsMessageAndEvents()
    {
        const string id = "eml_1/white space?#%";
        using var http = new HttpClient(new Handler((request, _) =>
        {
            AssertRequest(request, HttpMethod.Get, "https://api.sendified.com/v1/messages/eml_1%2Fwhite%20space%3F%23%25");
            Assert.Null(request.Content);
            return Task.FromResult(Response(HttpStatusCode.OK, """
                {"message":{"id":"eml_1/white space?#%","orgId":"org_1","appId":"app_1","environment":"test",
                "channel":"email","idempotencyKey":"email-idempotency","sender":"sender@example.com",
                "recipientRef":"ada@example.com","subject":"Hello","sandboxBodyJson":"{\"text\":\"Body\"}",
                "providerMessageId":"ses_1","status":"sent","errorCode":"fixture_error",
                "createdAt":1797292800,"updatedAt":1797292801},
                "events":[{"id":"evt_1","messageId":"eml_1/white space?#%","orgId":"org_1","eventType":"accepted",
                "providerEventId":"provider_evt_1","detailJson":"{\"accepted\":true}","createdAt":1797292801}]}
                """));
        }));
        var detail = await new SendifiedClient("conformance-key", httpClient: http).Messages.GetAsync(id);
        Assert.Equal(new Message(id, "org_1", "app_1", "test", "email", "email-idempotency", "sender@example.com",
            "ada@example.com", "Hello", """{"text":"Body"}""", "ses_1", "sent", "fixture_error",
            1797292800, 1797292801), detail.Message);
        Assert.Equal(new MessageEvent("evt_1", id, "org_1", "accepted", "provider_evt_1",
            """{"accepted":true}""", 1797292801), Assert.Single(detail.Events));
    }

    [Theory]
    [InlineData(410, """{"error":"invalid_token","reason":"Unregistered","id":"psh_gone"}""",
        null, "invalid_token", "Unregistered", "psh_gone", null, null)]
    [InlineData(422, """{"error":"recipient_suppressed","id":"eml_suppressed","suppressed":["blocked@example.com"]}""",
        null, "recipient_suppressed", null, "eml_suppressed", "blocked@example.com", null)]
    [InlineData(429, """{"error":"rate_limited","reason":"Quota exceeded","retryAfter":90}""",
        "30", "rate_limited", "Quota exceeded", null, null, 30)]
    [InlineData(429, """{"error":"rate_limited","retryAfter":90}""",
        "Sun, 06 Nov 1994 08:49:37 GMT", "rate_limited", null, null, null, 0)]
    [InlineData(429, """{"error":"rate_limited","retryAfter":90}""",
        "Sunday, 06-Nov-94 08:49:37 GMT", "rate_limited", null, null, null, 0)]
    [InlineData(429, """{"error":"rate_limited","retryAfter":90}""",
        "Sun Nov  6 08:49:37 1994", "rate_limited", null, null, null, 0)]
    [InlineData(429, """{"error":"rate_limited","retryAfter":90}""",
        "-30", "rate_limited", null, null, null, 90)]
    [InlineData(429, """{"error":"rate_limited","retryAfter":90}""",
        null, "rate_limited", null, null, null, 90)]
    [InlineData(502, "<html>Bad gateway</html>", null, "", null, null, null, null)]
    public async Task MapsHttpErrors(int status, string body, string? retryHeader, string code, string? reason,
        string? id, string? suppressed, int? retryAfter)
    {
        using var http = new HttpClient(new Handler(async (request, _) =>
        {
            AssertRequest(request, HttpMethod.Post, "https://api.sendified.com/v1/push");
            AssertJson("""{"platform":"apns","token":"fixture-push-gone"}""", await request.Content!.ReadAsStringAsync());
            var response = Response((HttpStatusCode)status, body);
            if (retryHeader != null) Assert.True(response.Headers.TryAddWithoutValidation("Retry-After", retryHeader));
            return response;
        }));
        var client = new SendifiedClient("conformance-key", httpClient: http);
        var error = await Assert.ThrowsAsync<SendifiedException>(() => client.Push.SendAsync(new("apns", "fixture-push-gone")));
        Assert.Equal(status, error.Status);
        Assert.Equal(code, error.Code);
        Assert.Equal(reason, error.Reason);
        Assert.Equal(id, error.Id);
        Assert.Equal(suppressed, error.Suppressed?.Single());
        Assert.Equal(retryAfter, error.RetryAfter);
        Assert.Equal(status == 410, error.IsInvalidToken);
    }

    [Fact]
    public async Task ReportsSecondsUntilFutureRetryDate()
    {
        var before = DateTimeOffset.UtcNow;
        var retryAt = DateTimeOffset.FromUnixTimeSeconds(before.AddHours(1).ToUnixTimeSeconds());
        using var http = new HttpClient(new Handler((_, _) =>
        {
            var response = Response(HttpStatusCode.TooManyRequests, """{"error":"rate_limited"}""");
            response.Headers.TryAddWithoutValidation("Retry-After", retryAt.ToString("R"));
            return Task.FromResult(response);
        }));
        var client = new SendifiedClient("conformance-key", httpClient: http);
        var error = await Assert.ThrowsAsync<SendifiedException>(() => client.Messages.GetAsync("message"));
        var after = DateTimeOffset.UtcNow;
        Assert.NotNull(error.RetryAfter);
        Assert.InRange(error.RetryAfter.Value, (int)(retryAt - after).TotalSeconds, (int)(retryAt - before).TotalSeconds);
    }

    [Fact]
    public async Task PropagatesCancellationToHttpClient()
    {
        using var cancellation = new CancellationTokenSource();
        using var http = new HttpClient(new Handler((_, token) =>
        {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The HTTP request should have been canceled.");
        }));
        var client = new SendifiedClient("conformance-key", httpClient: http);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.Messages.GetAsync("eml_1", cancellation.Token));
    }

    private static void AssertRequest(HttpRequestMessage request, HttpMethod method, string uri, string? key = null)
    {
        Assert.Equal(method, request.Method);
        Assert.Equal(uri, request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer conformance-key", request.Headers.Authorization!.ToString());
        Assert.Equal("application/json", Assert.Single(request.Headers.Accept).MediaType);
        Assert.Equal(key, request.Headers.TryGetValues("Idempotency-Key", out var values) ? Assert.Single(values) : null);
        if (method == HttpMethod.Post) Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
    }

    private static void AssertJson(string expected, string actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)));

    private static HttpResponseMessage Response(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body) };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
