using System.Text.Json.Serialization;

namespace Io.Nekohasekai.ScreenSharing.Model;

// A user of a computer. Without a password the app asks for it.
public sealed record SavedLogin(string Username, string Password)
{
    internal byte[]? UndecryptableData { get; init; }

    [JsonIgnore]
    public bool HasPassword => Password.Length > 0 || UndecryptableData is not null;
}

// A login as the database keeps it, with the password encrypted for this Windows account.
public sealed record StoredLogin(string Username, byte[]? Password)
{
    internal static StoredLogin From(SavedLogin login) =>
        new(login.Username, login.Password.Length > 0 ? CredentialProtection.Protect(login.Password) : login.UndecryptableData);
}
