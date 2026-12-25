using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed record LoginEditorContext(
    SavedLogin? Login,
    IReadOnlyList<string> OtherUsernames,
    Action<SavedLogin> Save,
    Action<SavedLogin> MakeDefault,
    Action Delete);

public sealed partial class LoginEditorPage : SheetPage
{
    private LoginEditorContext _context = null!;
    private string _username = "";
    private string _password = "";
    private bool _isTaken;

    public LoginEditorPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (!IsExisting)
            {
                UsernameBox.Focus(FocusState.Programmatic);
            }
        };
    }

    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value))
            {
                IsTaken = false;
                IsPrimaryButtonEnabled = TrimmedUsername.Length > 0;
            }
        }
    }

    public string Password
    {
        get => _password;
        set => SetProperty(ref _password, value ?? "");
    }

    public bool IsTaken
    {
        get => _isTaken;
        private set => SetProperty(ref _isTaken, value);
    }

    public bool IsExisting => _context.Login is not null;

    private string TrimmedUsername => _username.Trim();

    protected override void Open(object? parameter)
    {
        _context = (LoginEditorContext)parameter!;
        _username = _context.Login?.Username ?? "";
        _password = _context.Login?.Password ?? "";
        SheetTitle = IsExisting ? L.Tr("Edit Login") : L.Tr("New Login");
        CloseButtonText = L.Tr("Cancel");
        PrimaryButtonText = IsExisting ? L.Tr("Done") : L.Tr("Add");
        IsPrimaryButtonEnabled = TrimmedUsername.Length > 0;
        OnPropertyChanged(string.Empty);
    }

    public override void OnPrimaryButtonClick() => Finish(_context.Save);

    private void Finish(Action<SavedLogin> action)
    {
        if (TrimmedUsername.Length == 0)
        {
            return;
        }
        if (_context.OtherUsernames.Contains(TrimmedUsername))
        {
            IsTaken = true;
            UsernameBox.Focus(FocusState.Programmatic);
            return;
        }
        // A password that this Windows account cannot read stays as it is until another one replaces it.
        action(new SavedLogin(TrimmedUsername, _password)
        {
            UndecryptableData = _password.Length == 0 && _context.Login?.Username == TrimmedUsername
                ? _context.Login.UndecryptableData
                : null,
        });
        Sheet.GoBack();
    }

    private void OnMakeDefaultClick(object sender, RoutedEventArgs e) => Finish(_context.MakeDefault);

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        _context.Delete();
        Sheet.GoBack();
    }

    private void OnUsernameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            PasswordField.Focus(FocusState.Keyboard);
            e.Handled = true;
        }
    }
}
