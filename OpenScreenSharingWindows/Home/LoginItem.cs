using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class LoginItem(SavedLogin login)
{
    public SavedLogin Login { get; } = login;

    public string Username => Login.Username;

    // Screen readers name the list item by this.
    public override string ToString() => Username;
}
