namespace Player2000.Security;

/// <summary>Keeps the long-lived Spotify login between runs.</summary>
public interface ITokenStore
{
    string? Load();

    void Save(string token);

    void Clear();
}
