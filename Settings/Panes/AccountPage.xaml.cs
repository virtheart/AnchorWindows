using System;
using AnchorWindows.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace AnchorWindows.Settings.Panes;

/// <summary>账号页（对标 Mac AccountPane）：账号密码登录 / 邮箱验证码注册；登录后显示同步状态。</summary>
public sealed partial class AccountPage : Page
{
    private readonly AccountService _account = AccountService.Shared;
    private readonly SyncService _sync = SyncService.Shared;
    private readonly Entitlements _entitlements = Entitlements.Shared;
    private bool _registering;

    public AccountPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _account.Changed += OnAccountChanged;
            _sync.StatusChanged += OnStatusChanged;
            _entitlements.Changed += OnEntitlementsChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            _account.Changed -= OnAccountChanged;
            _sync.StatusChanged -= OnStatusChanged;
            _entitlements.Changed -= OnEntitlementsChanged;
        };
    }

    private async void SavePhoneButton_Click(object sender, RoutedEventArgs e)
    {
        var err = await _account.UpdatePhoneAsync(PhoneBox.Text.Trim());
        if (err is null || XamlRoot is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("Phone"),
            Content = err,
            CloseButtonText = Loc.T("OK"),
        };
        await dialog.ShowAsync();
    }

    private void OnAccountChanged() => DispatcherQueue.TryEnqueue(Refresh);
    private void OnStatusChanged() => DispatcherQueue.TryEnqueue(UpdateStatus);
    private void OnEntitlementsChanged() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        TitleText.Text = Loc.T("Account");

        SignInPanel.Visibility = _account.IsSignedIn ? Visibility.Collapsed : Visibility.Visible;
        SignedInPanel.Visibility = _account.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;

        SignInHeader.Text = Loc.T(_registering ? "Create an account" : "Sign In");
        UsernameBox.Header = Loc.T("Username");
        PasswordBox.Header = Loc.T("Password");
        SubmitButton.Content = Loc.T(_registering ? "Sign Up" : "Sign In");
        ToggleModeButton.Content = Loc.T(_registering ? "I already have an account" : "Create an account");

        RegisterPanel.Visibility = _registering ? Visibility.Visible : Visibility.Collapsed;
        EmailBox.Header = Loc.T("Email");
        CodeBox.Header = Loc.T("6-digit code");
        SendCodeButton.Content = Loc.T("Send code");
        SignInHint.Text = Loc.T(_registering
            ? "A verification code will be sent to your email. New accounts require email verification. Login stays valid for 7 days of inactivity."
            : "An account is required to create reminders. Sign in to sync across Mac and Windows; the free plan allows 5 new reminders per day.");

        PlanCard.Title = Loc.T("Plan");
        PlanCard.Description = _entitlements.IsPro
            ? Loc.T("PRO — unlimited reminders")
            : Loc.T("Free — %lld active reminders", _entitlements.FreeActiveLimit);
        PhoneCard.Title = Loc.T("Phone");
        PhoneCard.Description = Loc.T("Optional. One phone number can only be linked to one account.");
        PhoneBox.PlaceholderText = Loc.T("Optional");
        SavePhoneButton.Content = Loc.T("Save");
        PhoneBox.Text = _account.User?.Phone ?? "";

        if (_account.User is { } u)
        {
            UserCard.Title = string.IsNullOrEmpty(u.Nickname) ? u.Username : u.Nickname;
            UserCard.Description = Loc.T("Signed in as %@", u.Username);
        }
        SignOutButton.Content = Loc.T("Sign Out");
        StatusCard.Title = Loc.T("Sync Status");
        SyncNowButton.Content = Loc.T("Sync Now");
        ConsoleLink.Content = Loc.T("Open Web Console");
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        StatusCard.Description = _sync.Status switch
        {
            SyncService.SyncStatus.Connected => Loc.T("Realtime sync connected"),
            SyncService.SyncStatus.Connecting => Loc.T("Connecting…"),
            _ => Loc.T("Not connected"),
        };
    }

    private async void SubmitButton_Click(object sender, RoutedEventArgs e) => await SubmitAsync();

    private async void PasswordBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            await SubmitAsync();
        }
    }

    private async void SendCodeButton_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        InfoText.Visibility = Visibility.Collapsed;
        SendCodeButton.IsEnabled = false;
        var error = await _account.SendEmailCodeAsync(EmailBox.Text);
        SendCodeButton.IsEnabled = true;
        if (error is not null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        InfoText.Text = Loc.T("A 6-digit code was sent to your email. Valid for 10 minutes.");
        InfoText.Visibility = Visibility.Visible;
    }

    private async System.Threading.Tasks.Task SubmitAsync()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        Busy.IsActive = true;
        SubmitButton.IsEnabled = false;
        var error = await _account.SignInAsync(
            UsernameBox.Text, PasswordBox.Password, _registering, EmailBox.Text, CodeBox.Text);
        Busy.IsActive = false;
        SubmitButton.IsEnabled = true;
        if (error is not null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        PasswordBox.Password = string.Empty;
        CodeBox.Text = string.Empty;
        Refresh();
    }

    private void ToggleModeButton_Click(object sender, RoutedEventArgs e)
    {
        _registering = !_registering;
        ErrorText.Visibility = Visibility.Collapsed;
        InfoText.Visibility = Visibility.Collapsed;
        Refresh();
    }

    private async void SignOutButton_Click(object sender, RoutedEventArgs e)
    {
        await _account.SignOutAsync();
        Refresh();
    }

    private void SyncNowButton_Click(object sender, RoutedEventArgs e) => _sync.SyncNow();

    private async void ConsoleLink_Click(object sender, RoutedEventArgs e)
    {
        if (_account.BaseUri is { } b)
        {
            await Launcher.LaunchUriAsync(new Uri(b, "console"));
        }
    }
}
