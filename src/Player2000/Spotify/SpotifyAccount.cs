using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Player2000.Music;
using Player2000.Security;

namespace Player2000.Spotify;

/// <summary>
/// Spotify login: Authorization Code with PKCE. It needs no client secret, so the client ID below is
/// safe to publish.
/// </summary>
public sealed class SpotifyAccount(
    HttpClient http, ITokenStore store, TimeProvider clock, Action<string> openBrowser) : IAccount
{
    public const string ClientId = "a46aa5a988d54098ac55c73a2151d8b0";

    /// <summary>Must match the address in the Spotify dashboard exactly.</summary>
    public const string RedirectUri = "http://127.0.0.1:5543/callback";

    private const string TokenUrl = "https://accounts.spotify.com/api/token";
    private static readonly string[] Scopes =
    [
        "playlist-read-private",
        "playlist-read-collaborative",
        "user-library-read",
        "user-read-playback-state",
        "user-modify-playback-state",
    ];

    private readonly SemaphoreSlim gate = new(1, 1);
    private string? refreshToken;
    private string? accessToken;
    private DateTimeOffset accessExpires;

    public Task<bool> IsConnectedAsync(CancellationToken cancel = default) => Task.Run(() =>
    {
        refreshToken ??= store.Load();
        return refreshToken is not null;
    }, cancel);

    public async Task ConnectAsync(CancellationToken cancel = default)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(64));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));

        using var listener = new HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:5543/");
        try
        {
            listener.Start();
        }
        catch (HttpListenerException e)
        {
            throw new PlayerException("Port 5543 is busy, so the login cannot finish", e);
        }

        openBrowser(BuildLoginUrl(verifier, state));

        var code = await WaitForCodeAsync(listener, state, cancel);
        await gate.WaitAsync(cancel);
        try
        {
            await RequestTokenAsync(new()
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
                ["client_id"] = ClientId,
                ["code_verifier"] = verifier,
            }, cancel);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <param name="rejected">A token Spotify just refused, so it must not be handed out again.</param>
    public async Task<string> GetAccessTokenAsync(string? rejected = null, CancellationToken cancel = default)
    {
        await gate.WaitAsync(cancel);
        try
        {
            if (accessToken is not null && accessToken != rejected && clock.GetUtcNow() < accessExpires)
            {
                return accessToken;
            }

            refreshToken ??= await Task.Run(store.Load, cancel)
                ?? throw new PlayerException("Connect to Spotify first");
            await RequestTokenAsync(new()
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
                ["client_id"] = ClientId,
            }, cancel);
            return accessToken!;
        }
        finally
        {
            gate.Release();
        }
    }

    internal static string BuildLoginUrl(string verifier, string state)
    {
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return "https://accounts.spotify.com/authorize?response_type=code"
            + $"&client_id={ClientId}"
            + $"&scope={Uri.EscapeDataString(string.Join(' ', Scopes))}"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}"
            + $"&state={state}&code_challenge_method=S256&code_challenge={challenge}";
    }

    private static async Task<string> WaitForCodeAsync(HttpListener listener, string state, CancellationToken cancel)
    {
        while (true)
        {
            var context = await listener.GetContextAsync().WaitAsync(cancel);
            var query = context.Request.QueryString;

            // Anything without our state (a favicon request, another page) is not the answer we wait for.
            if (context.Request.Url?.AbsolutePath != "/callback" || query["state"] != state)
            {
                context.Response.StatusCode = 404;
                context.Response.Close();
                continue;
            }

            var code = query["code"];
            await ReplyAsync(context.Response, code is null
                ? "Spotify did not connect. You can close this tab and try again."
                : "Player 2000 is connected. You can close this tab.");
            return code ?? throw new PlayerException("The Spotify login was cancelled");
        }
    }

    private static async Task ReplyAsync(HttpListenerResponse response, string text)
    {
        var body = Encoding.UTF8.GetBytes(
            $"<!doctype html><meta charset=utf-8><title>Player 2000</title>"
            + "<body style='background:#2f3140;color:#d9dce8;font:18px sans-serif;display:grid;place-items:center;height:90vh'>"
            + $"<p>{text}</p>");
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = body.Length;
        await response.OutputStream.WriteAsync(body);
        response.Close();
    }

    private async Task RequestTokenAsync(Dictionary<string, string> form, CancellationToken cancel)
    {
        using var response = await http.PostAsync(TokenUrl, new FormUrlEncodedContent(form), cancel);
        if (response.StatusCode == HttpStatusCode.BadRequest
            && (await response.Content.ReadAsStringAsync(cancel)).Contains("invalid_grant"))
        {
            // The saved login was revoked or has expired: forget it, so the app offers to connect again.
            refreshToken = accessToken = null;
            await Task.Run(store.Clear, cancel);
            throw new LoginExpiredException();
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new PlayerException($"Spotify login failed ({(int)response.StatusCode})");
        }

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancel)
            ?? throw new PlayerException("Spotify sent an empty login answer");
        accessToken = token.AccessToken;
        accessExpires = clock.GetUtcNow().AddSeconds(token.ExpiresIn - 60);

        // Spotify may replace the refresh token on every use, and then the old one stops working.
        if (token.RefreshToken is { } replacement && replacement != refreshToken)
        {
            refreshToken = replacement;
            await Task.Run(() => store.Save(replacement), cancel);
        }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken);
}

public sealed class LoginExpiredException() : Exception("Spotify asks you to connect again");
