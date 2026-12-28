using System.Net;
using System.Text;
using Player2000.Security;

namespace Player2000.Tests;

internal sealed class MemoryTokenStore(string? token = null) : ITokenStore
{
    public string? Token { get; private set; } = token;

    public string? Load() => Token;

    public void Save(string token) => Token = token;

    public void Clear() => Token = null;
}

internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow() => now;

    public override long GetTimestamp() => now.UtcTicks;

    public void Advance(double seconds) => now += TimeSpan.FromSeconds(seconds);
}

/// <summary>Answers requests in order and remembers them.</summary>
internal sealed class FakeHttp(params (HttpStatusCode Status, string Body)[] answers) : HttpMessageHandler
{
    private readonly Queue<(HttpStatusCode Status, string Body)> answers = new(answers);

    public List<(string Method, string Url, string Body, string? Token)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel);
        Requests.Add((request.Method.Method, request.RequestUri!.ToString(), body, request.Headers.Authorization?.Parameter));
        var (status, answer) = answers.Dequeue();
        return new HttpResponseMessage(status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
    }
}
