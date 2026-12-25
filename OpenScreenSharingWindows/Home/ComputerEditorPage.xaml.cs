using System.Collections.ObjectModel;
using System.Globalization;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed record ComputerEditorContext(Computer Computer, Action<Computer>? Connect = null);

public sealed partial class ComputerEditorPage : SheetPage
{
    private enum ServerChoice
    {
        Vnc,
        AppleVnc,
        Rdp,
    }

    private ComputerEditorContext _context = null!;
    private List<ComputerEndpoint> _endpoints = [];
    private string _name = "";
    private bool _authenticates;
    private string _username = "";
    private string _password = "";
    private UndecryptablePassword? _undecryptablePassword;
    private ServerChoice _choice;
    private bool _keepsAlive;
    private bool _disablesUdp;
    private bool _reversesScrolling;
    private bool _isNameMissing;

    public ComputerEditorPage()
    {
        InitializeComponent();
    }

    public bool IsEditing => _context.Connect is null;

    public string ComputerName
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
            {
                IsNameMissing = false;
            }
        }
    }

    public bool IsNameMissing
    {
        get => _isNameMissing;
        private set => SetProperty(ref _isNameMissing, value);
    }

    public string EndpointsSummary => _endpoints is [var endpoint]
        ? endpoint.Address.Description(SelectedProtocol.DefaultPort())
        : _endpoints.Count.ToString(CultureInfo.InvariantCulture);

    public int ChoiceIndex
    {
        get => (int)_choice;
        set
        {
            if (value < 0 || (ServerChoice)value == _choice)
            {
                return;
            }
            var oldDefaultPort = SelectedProtocol.DefaultPort();
            _choice = (ServerChoice)value;
            var newDefaultPort = SelectedProtocol.DefaultPort();
            if (oldDefaultPort != newDefaultPort)
            {
                for (var index = 0; index < _endpoints.Count; index++)
                {
                    var endpoint = _endpoints[index];
                    if (endpoint.Address.Port == oldDefaultPort)
                    {
                        _endpoints[index] = endpoint with { Address = endpoint.Address with { Port = newDefaultPort } };
                    }
                }
            }
            OnPropertyChanged(nameof(ChoiceIndex));
            OnPropertyChanged(nameof(EndpointsSummary));
            OnPropertyChanged(nameof(IsRdp));
            OnPropertyChanged(nameof(ShowsConnectionSection));
            OnPropertyChanged(nameof(ShowsControlSection));
        }
    }

    public bool Authenticates
    {
        get => _authenticates;
        set
        {
            if (SetProperty(ref _authenticates, value))
            {
                OnPropertyChanged(nameof(ShowsLogins));
                UpdateState();
            }
        }
    }

    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value))
            {
                UpdateState();
            }
        }
    }

    public string Password
    {
        get => _password;
        set => SetProperty(ref _password, value ?? "");
    }

    public ObservableCollection<LoginItem> OtherLogins { get; } = [];

    public string OtherLoginsHint =>
        L.Tr("Connect uses the login above. To use another one, right-click the connection and choose Connect As.");

    public bool HasOtherLogins => OtherLogins.Count > 0;

    public bool ShowsLogins => IsEditing && (_authenticates || HasOtherLogins);

    public bool IsRdp => _choice == ServerChoice.Rdp;

    public bool ShowsConnectionSection => _choice is ServerChoice.Rdp or ServerChoice.AppleVnc;

    public bool ShowsControlSection => _choice != ServerChoice.AppleVnc;

    public bool KeepsAlive
    {
        get => _keepsAlive;
        set => SetProperty(ref _keepsAlive, value);
    }

    public bool DisablesUdp
    {
        get => _disablesUdp;
        set => SetProperty(ref _disablesUdp, value);
    }

    public bool ReversesScrolling
    {
        get => _reversesScrolling;
        set => SetProperty(ref _reversesScrolling, value);
    }

    private RemoteProtocol SelectedProtocol => _choice == ServerChoice.Rdp ? RemoteProtocol.Rdp : RemoteProtocol.Vnc;

    private string TrimmedUsername => _username.Trim();

    protected override void Open(object? parameter)
    {
        _context = (ComputerEditorContext)parameter!;
        var computer = _context.Computer;
        _endpoints = computer.Endpoints.ToList();
        _name = computer.DisplayName;
        _authenticates = computer.Authenticates;
        _username = computer.Username;
        _password = computer.Password;
        _undecryptablePassword = computer.UndecryptablePassword;
        OtherLogins.Clear();
        foreach (var login in computer.AdditionalLogins)
        {
            OtherLogins.Add(new LoginItem(login));
        }
        _choice = computer.RemoteProtocol == RemoteProtocol.Rdp
            ? ServerChoice.Rdp
            : computer.UsesHighPerformance ? ServerChoice.AppleVnc : ServerChoice.Vnc;
        _keepsAlive = computer.KeepsAlive;
        _disablesUdp = computer.DisablesUdp;
        _reversesScrolling = computer.ReversesScrolling;
        _isNameMissing = false;
        SheetTitle = IsEditing ? L.Tr("Edit Connection") : L.Tr("New Connection");
        ShowsBackButton = !IsEditing;
        CloseButtonText = L.Tr("Cancel");
        PrimaryButtonText = IsEditing ? L.Tr("Save") : L.Tr("Connect");
        OnPropertyChanged(string.Empty);
        UpdateState();
    }

    protected override void Reopen()
    {
        OnPropertyChanged(string.Empty);
        UpdateState();
    }

    public override void OnPrimaryButtonClick()
    {
        var name = _name.Trim();
        if (name.Length == 0)
        {
            IsNameMissing = true;
            NameBox.Focus(FocusState.Programmatic);
            return;
        }

        Computer saved;
        try
        {
            saved = ComputerStore.Shared.Save(_context.Computer, current =>
            {
                var fingerprint = current.TrustedFingerprint;
                if (IsEditing &&
                    (current.RemoteProtocol != SelectedProtocol ||
                     !_endpoints.Any(candidate => current.Endpoints.Any(previous => previous.Address.Matches(candidate.Address)))))
                {
                    fingerprint = "";
                }
                return current.WithEndpoints(_endpoints) with
                {
                    Name = name,
                    TrustedFingerprint = fingerprint,
                    Authenticates = _authenticates,
                    Username = _authenticates ? TrimmedUsername : "",
                    Password = _authenticates ? _password : "",
                    UndecryptablePassword = _undecryptablePassword,
                    AdditionalLogins = OtherLogins
                        .Select(item => item.Login)
                        .Where(login => !_authenticates || login.Username != TrimmedUsername)
                        .ToArray(),
                    RemoteProtocol = SelectedProtocol,
                    UsesHighPerformance = _choice == ServerChoice.AppleVnc,
                    KeepsAlive = _keepsAlive,
                    DisablesUdp = _disablesUdp,
                    ReversesScrolling = _choice != ServerChoice.AppleVnc && _reversesScrolling,
                };
            });
        }
        catch (Exception error)
        {
            _ = Sheet.ShowAlertAsync(AlertState.Failure(L.Tr("Save Failed"), error));
            return;
        }

        _context.Connect?.Invoke(saved);
        Sheet.Dismiss();
    }

    private void UpdateState() => IsPrimaryButtonEnabled = !_authenticates || TrimmedUsername.Length > 0;

    private void OnAddressesClick(object sender, RoutedEventArgs e)
    {
        var trimmedName = _name.Trim();
        var credentials = _authenticates && TrimmedUsername.Length > 0 && _password.Length > 0
            ? new SessionCredentials.Account(TrimmedUsername, _password)
            : null;
        Sheet.Push(typeof(AddressesPage), new AddressesContext(
            _endpoints,
            trimmedName.Length == 0 ? _context.Computer.DisplayName : trimmedName,
            SelectedProtocol,
            _choice == ServerChoice.AppleVnc,
            _context.Computer.TrustedFingerprint,
            credentials));
    }

    private void OnAddLoginClick(object sender, RoutedEventArgs e) => EditLogin(null);

    private void OnLoginClick(object sender, ItemClickEventArgs e) => EditLogin((LoginItem)e.ClickedItem);

    private void EditLogin(LoginItem? item)
    {
        var others = OtherLogins.Where(other => other != item).Select(other => other.Username);
        Sheet.Push(typeof(LoginEditorPage), new LoginEditorContext(
            item?.Login,
            _authenticates ? [TrimmedUsername, .. others] : others.ToArray(),
            Save: login =>
            {
                if (item is null)
                {
                    OtherLogins.Add(new LoginItem(login));
                }
                else
                {
                    OtherLogins[OtherLogins.IndexOf(item)] = new LoginItem(login);
                }
            },
            MakeDefault: login =>
            {
                var index = OtherLogins.IndexOf(item!);
                if (_authenticates && TrimmedUsername.Length > 0)
                {
                    OtherLogins[index] = new LoginItem(new SavedLogin(TrimmedUsername, _password)
                    {
                        UndecryptableData = _password.Length == 0 && _undecryptablePassword?.Username == TrimmedUsername
                            ? _undecryptablePassword.Data
                            : null,
                    });
                }
                else
                {
                    OtherLogins.RemoveAt(index);
                }
                _authenticates = true;
                _username = login.Username;
                _password = login.Password;
                _undecryptablePassword = login.UndecryptableData is { } data ? new UndecryptablePassword(login.Username, data) : null;
            },
            Delete: () => OtherLogins.Remove(item!)));
    }

    private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && IsEditing && _authenticates)
        {
            UsernameBox.Focus(FocusState.Keyboard);
            e.Handled = true;
        }
    }

    private void OnPasswordGotFocus(object sender, RoutedEventArgs e) => PasswordField.PasswordRevealMode = PasswordRevealMode.Visible;

    private void OnPasswordLostFocus(object sender, RoutedEventArgs e) => PasswordField.PasswordRevealMode = PasswordRevealMode.Hidden;

    private void OnUsernameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            PasswordField.Focus(FocusState.Keyboard);
            e.Handled = true;
        }
    }
}
