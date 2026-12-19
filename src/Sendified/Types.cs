using System.Text.Json.Serialization;

namespace Sendified;

public sealed record EmailAttachment(string Filename, byte[] Content, string? ContentType = null);

public sealed record EmailRequest(string From, IReadOnlyList<string> To, string Subject)
{
    public IReadOnlyList<string>? Cc { get; init; }
    public IReadOnlyList<string>? Bcc { get; init; }
    public IReadOnlyList<string>? ReplyTo { get; init; }
    public string? Text { get; init; }
    public string? Html { get; init; }
    public IReadOnlyDictionary<string, string>? Headers { get; init; }
    public IReadOnlyList<EmailAttachment>? Attachments { get; init; }
    [JsonIgnore] public string? IdempotencyKey { get; init; }
}

public sealed record PushAlert(string Title, string Body, string? Subtitle = null);

public sealed record PushRequest(string Platform, string Token)
{
    public string? App { get; init; }
    public bool? Sandbox { get; init; }
    public PushAlert? Alert { get; init; }
    public int? Badge { get; init; }
    public bool? Refresh { get; init; }
    public string? Category { get; init; }
    public string? ThreadId { get; init; }
    public string? CollapseId { get; init; }
    public object? Data { get; init; }
    [JsonIgnore] public string? IdempotencyKey { get; init; }
}

public sealed record SendResponse(string Id, string Status, string? ProviderId);

public sealed record Message(
    string Id, string OrgId, string? AppId, string Environment, string Channel,
    string? IdempotencyKey, string Sender, string RecipientRef, string? Subject,
    string? SandboxBodyJson, string? ProviderMessageId, string Status, string? ErrorCode,
    long CreatedAt, long UpdatedAt);

public sealed record MessageEvent(
    string Id, string MessageId, string OrgId, string EventType,
    string? ProviderEventId, string? DetailJson, long CreatedAt);

public sealed record MessageDetail(Message Message, IReadOnlyList<MessageEvent> Events);

public sealed class SendifiedException : Exception
{
    internal SendifiedException(int status, string code, string? reason, string? id,
        IReadOnlyList<string>? suppressed, int? retryAfter)
        : base($"Sendified HTTP {status} {code} {reason}".TrimEnd())
    {
        Status = status;
        Code = code;
        Reason = reason;
        Id = id;
        Suppressed = suppressed;
        RetryAfter = retryAfter;
    }

    public int Status { get; }
    public string Code { get; }
    public string? Reason { get; }
    public string? Id { get; }
    public IReadOnlyList<string>? Suppressed { get; }
    public int? RetryAfter { get; }
    public bool IsInvalidToken => Status == 410;
}
