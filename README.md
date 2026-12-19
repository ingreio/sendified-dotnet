# Sendified for .NET

`dotnet add package Sendified --version 1.0.0`

```csharp
using Sendified;

var client = new SendifiedClient(Environment.GetEnvironmentVariable("SENDIFIED_API_KEY")!);
var sent = await client.Emails.SendAsync(
    new EmailRequest("sender@example.com", ["recipient@example.com"], "Welcome")
    {
        Text = "Thanks for signing up.",
        IdempotencyKey = "welcome-123",
    },
    cancellationToken);

var delivered = await client.Push.SendAsync(
    new PushRequest("apns", deviceToken) { Alert = new PushAlert("Welcome", "You're all set.") },
    cancellationToken);

var detail = await client.Messages.GetAsync(sent.Id, cancellationToken);
```

The default endpoint is `https://api.sendified.com`. Supply `baseUrl` and an
`HttpClient` when you need a different endpoint or transport configuration.
The default client has no request timeout. Pass a `CancellationToken` to
control each operation. Attachments accept raw `byte[]` and are base64-encoded
on the wire.

Non-success HTTP responses throw `SendifiedException` with `Status`, `Code`,
`Reason`, `Id`, `Suppressed`, and `RetryAfter` in seconds when available.
`IsInvalidToken` identifies HTTP 410.

Verify the raw request body before parsing it as JSON.

```csharp
bool valid = WebhookVerifier.VerifyWebhook(rawBody, signatureHeader, webhookSecret);
```

Read `signatureHeader` from `Sendified-Signature`. The default tolerance is
300 seconds in either direction. A negative `toleranceSeconds` disables the
timestamp check.

Targets .NET Standard 2.1 and .NET 8. The .NET 8 target uses the platform
libraries. The .NET Standard target brings in `System.Text.Json`.
