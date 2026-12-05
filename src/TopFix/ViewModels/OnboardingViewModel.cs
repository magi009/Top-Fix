using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TopFix.Models;
using TopFix.Services;

namespace TopFix.ViewModels;

/// <summary>
/// First-run welcome overlay. Shown once (gated by <see cref="CacheService.OnboardingComplete"/>) over the
/// whole app: offers Discord sign-in, "apply recommended settings" (BetterSteamTools + FastFetch) and
/// "install the plugin", then applies the chosen actions on "Let's go!" and dismisses.
/// </summary>
public partial class OnboardingViewModel : ObservableObject
{
    private readonly AuthService _auth;
    private readonly CacheService _cache;
    private readonly AdminPolicyService _adminPolicy;
    private readonly SettingsService _settings;
    private readonly UnlockerService _unlocker;
    private readonly SteamService _steam;
    private readonly PluginInstallerService _installer;
    private readonly ToastService _toast;

    public OnboardingViewModel(AuthService auth, CacheService cache, AdminPolicyService adminPolicy, SettingsService settings,
        UnlockerService unlocker, SteamService steam, PluginInstallerService installer, ToastService toast)
    {
        _auth = auth;
        _cache = cache;
        _adminPolicy = adminPolicy;
        _settings = settings;
        _unlocker = unlocker;
        _steam = steam;
        _installer = installer;
        _toast = toast;
        _auth.AuthStateChanged += () => IsSignedIn = _auth.IsSignedIn;
        IsSignedIn = _auth.IsSignedIn;
        ProfileUsername = _cache.ProfileUsername;
        SelectedAvatarId = string.IsNullOrWhiteSpace(_cache.AvatarId) ? "fox" : _cache.AvatarId;
        IpLoggingAccepted = _cache.IpLoggingAccepted;
    }

    /// <summary>Whether the overlay is visible. Set true by App on a fresh first launch.</summary>
    [ObservableProperty] private bool _isOpen;

    /// <summary>Set by App: refresh the Home dashboard after onboarding applies its actions (so the mode
    /// and plugin status tiles reflect the fresh install).</summary>
    public Func<Task>? RefreshHome { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGuest))]
    [NotifyPropertyChangedFor(nameof(CanFinish))]
    private bool _isSignedIn;
    public bool IsGuest => !IsSignedIn;

    [ObservableProperty] private bool _isSigningIn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFinish))]
    private string _profileUsername = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFinish))]
    [NotifyPropertyChangedFor(nameof(SelectedAvatarEmoji))]
    private string _selectedAvatarId = "fox";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFinish))]
    private bool _ipLoggingAccepted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFinish))]
    private bool _profileSetupOnly;

    // The two yes/no choices: both default to "yes".
    [ObservableProperty] private bool _applyRecommended = true;
    [ObservableProperty] private bool _installPlugin = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotBusy))]
    [NotifyPropertyChangedFor(nameof(CanFinish))]
    private bool _isBusy;
    public bool NotBusy => !IsBusy;
    public bool CanFinish => IsSignedIn && !IsBusy &&
        System.Text.RegularExpressions.Regex.IsMatch(ProfileUsername.Trim(), "^[a-zA-Z0-9_]{3,24}$") &&
        !string.IsNullOrWhiteSpace(SelectedAvatarId) && IpLoggingAccepted;

    public IReadOnlyList<AvatarOption> AvatarOptions { get; } =
    [
        new("fox", "🦊"), new("cat", "🐱"), new("panda", "🐼"), new("frog", "🐸"),
        new("penguin", "🐧"), new("owl", "🦉"), new("robot", "🤖"), new("star", "⭐"),
    ];

    public string SelectedAvatarEmoji => AvatarOptions.FirstOrDefault(x => x.Id == SelectedAvatarId)?.Emoji ?? "🦊";

    /// <summary>Sign-in error text (shown under the sign-in button); null when none.</summary>
    [ObservableProperty] private string? _statusLine;

    [RelayCommand]
    private void SetApplyRecommended(bool value) => ApplyRecommended = value;

    [RelayCommand]
    private void SetInstallPlugin(bool value) => InstallPlugin = value;

    [RelayCommand]
    private void SelectAvatar(string avatarId) => SelectedAvatarId = avatarId;

    [RelayCommand]
    private async Task SignIn()
    {
        if (IsSigningIn) return;
        IsSigningIn = true;
        StatusLine = null;
        try { await _auth.SignInAsync(); }
        catch (Exception ex) { StatusLine = ex.Message; }
        finally { IsSigningIn = false; }
    }

    /// <summary>"Let's go!". Mark onboarding done, close the overlay immediately, then apply the chosen
    /// actions in the background. Closing first means a long-running (Steam-restarting) install can never
    /// leave the welcome dialog stuck.</summary>
    [RelayCommand]
    private async Task Finish()
    {
        if (!CanFinish) return;
        IsBusy = true;
        StatusLine = null;
        try
        {
            string? error = await _adminPolicy.SaveUserProfileAsync(
                ProfileUsername, SelectedAvatarId, IpLoggingAccepted);
            if (error is not null)
            {
                StatusLine = error;
                return;
            }
        }
        finally { IsBusy = false; }

        bool applyRecommended = ApplyRecommended;
        bool installPlugin = InstallPlugin;

        _cache.OnboardingComplete = true;
        IsOpen = false;                    // dismiss now, before any slow work

        if (!ProfileSetupOnly && (applyRecommended || installPlugin))
            _ = ApplyChoicesAsync(applyRecommended, installPlugin);
    }

    /// <summary>Applies the recommended-settings / plugin choices in the background (best-effort, with
    /// toasts). Runs after the overlay is already closed.</summary>
    private async Task ApplyChoicesAsync(bool applyRecommended, bool installPlugin)
    {
        IsBusy = true;
        _toast.Show(Resources.Strings.Onboarding_Title, Resources.Strings.Onboarding_Applying);
        try
        {
            // Close Steam ONCE up front so both installs run against a stopped Steam, then relaunch it once
            // at the end. Avoids the double restart of letting each installer manage Steam separately.
            // (The plugin installer only relaunches Steam if it was up when it ran; since we pre-stopped it,
            // it won't, and our StartSteam below is the single relaunch.)
            await Task.Run(_steam.StopSteam);

            if (applyRecommended)
            {
                _settings.FastFetch = true;
                var result = await _unlocker.InstallAsync(UnlockerMode.Bst); // the Recommended mode
                if (!result.Success)
                    _toast.Show(Resources.Strings.Onboarding_Title, result.Error ?? "", error: true);
            }

            if (installPlugin)
            {
                var (ok, error) = await _installer.InstallAsync(null);
                if (!ok)
                    _toast.Show(Resources.Strings.Onboarding_Title, error ?? "", error: true);
            }

            await Task.Run(_steam.StartSteam);
        }
        catch (Exception ex)
        {
            _toast.Show(Resources.Strings.Onboarding_Title, ex.Message, error: true);
        }
        finally
        {
            IsBusy = false;
            // Refresh the Home dashboard so the mode + plugin status tiles reflect what we just installed.
            if (RefreshHome is not null)
                try { await RefreshHome(); } catch { /* best effort */ }
        }
    }
}

public sealed record AvatarOption(string Id, string Emoji);
