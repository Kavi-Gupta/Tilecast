using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class SavedAccountItem(Computer computer, SavedLogin login)
{
    public Computer Computer { get; } = computer;

    public string Name => Computer.DisplayName;

    public string Username => login.Username;

    public SessionCredentials Credentials => new SessionCredentials.Account(login.Username, login.Password);

    public static List<SavedAccountItem> FromStore(Guid? excludingComputerId = null)
    {
        var accounts = ComputerStore.Shared.Computers
            .SelectMany(computer => computer.Logins.Select(login => (Computer: computer, Login: login)))
            .Where(account => account.Login.Password.Length > 0)
            .ToArray();
        var seen = accounts
            .Where(account => account.Computer.Id == excludingComputerId)
            .Select(account => (account.Login.Username, account.Login.Password))
            .ToHashSet();
        return accounts
            .Where(account => seen.Add((account.Login.Username, account.Login.Password)))
            .Select(account => new SavedAccountItem(account.Computer, account.Login))
            .ToList();
    }
}
