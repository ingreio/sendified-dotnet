using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sendified;

public sealed class SendifiedClient
{
    public const string DefaultBaseUrl = "https://api.sendified.com";

    private static readonly HttpClient DefaultHttp = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient http;
    private readonly string baseUrl;
    private readonly string apiKey;

    public SendifiedClient(string apiKey, string? baseUrl = null, HttpClient? httpClient = null)
    {
        this.apiKey = apiKey;
        this.baseUrl = string.IsNullOrEmpty(baseUrl) ? DefaultBaseUrl : baseUrl!.TrimEnd('/');
        http = httpClient ?? DefaultHttp;
        Emails = new(this);
        Push = new(this);
        Messages = new(this);
    }

    public EmailsService Emails { get; }
    public PushService Push { get; }
    public MessagesService Messages { get; }

    public sealed class EmailsService
    {
        private readonly SendifiedClient client;
        internal EmailsService(SendifiedClient client) => this.client = client;

        public Task<SendResponse> SendAsync(EmailRequest request, CancellationToken cancellationToken = default) =>
            client.RequestAsync<SendResponse>(HttpMethod.Post, "/v1/emails", request, request.IdempotencyKey, cancellationToken);
    }

    public sealed class PushService
    {
        private readonly SendifiedClient client;
        internal PushService(SendifiedClient client) => this.client = client;

        public Task<SendResponse> SendAsync(PushRequest request, CancellationToken cancellationToken = default) =>
            client.RequestAsync<SendResponse>(HttpMethod.Post, "/v1/push", request, request.IdempotencyKey, cancellationToken);
    }

    public sealed class MessagesService
    {
        private readonly SendifiedClient client;
        internal MessagesService(SendifiedClient client) => this.client = client;

        public Task<MessageDetail> GetAsync(string id, CancellationToken cancellationToken = default) =>
            client.RequestAsync<MessageDetail>(HttpMethod.Get, "/v1/messages/" + Uri.EscapeDataString(id),
                null, null, cancellationToken);
    }

    private async Task<T> RequestAsync<T>(HttpMethod method, string path, object? body, string? key,
        CancellationToken cancellationToken) where T : class
    {
        using var request = new HttpRequestMessage(method, baseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.Accept.ParseAdd("application/json");
        if (!string.IsNullOrEmpty(key)) request.Headers.Add("Idempotency-Key", key);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body, Json));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return await JsonSerializer.DeserializeAsync<T>(stream, Json, cancellationToken).ConfigureAwait(false)
                ?? throw new JsonException("Missing Sendified response.");

        JsonElement error = default;
        try { error = await JsonSerializer.DeserializeAsync<JsonElement>(stream, Json, cancellationToken).ConfigureAwait(false); }
        catch (JsonException) { } // The HTTP status is still meaningful for a non-JSON response.
        JsonElement Field(string name) => error.ValueKind == JsonValueKind.Object &&
            error.TryGetProperty(name, out var value) ? value : default;
        static string? ReadString(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        int? retryAfter = Field("retryAfter") is { ValueKind: JsonValueKind.Number } seconds &&
            seconds.TryGetInt32(out int bodyDelay) ? bodyDelay : null;
        if (response.Headers.RetryAfter is { Delta: { } delay })
            retryAfter = (int)delay.TotalSeconds;
        else if (response.Headers.RetryAfter is { Date: { } date })
        {
            // A distant HTTP-date can exceed the range of the SDK's Int32 result.
            retryAfter = (int)Math.Min(int.MaxValue, Math.Max(0, (date - DateTimeOffset.UtcNow).TotalSeconds));
        }

        var suppressed = Field("suppressed");
        throw new SendifiedException((int)response.StatusCode, ReadString(Field("error")) ?? "",
            ReadString(Field("reason")), ReadString(Field("id")),
            suppressed.ValueKind == JsonValueKind.Array
                ? suppressed.EnumerateArray().Select(ReadString).OfType<string>().ToArray()
                : null,
            retryAfter);
    }
}
