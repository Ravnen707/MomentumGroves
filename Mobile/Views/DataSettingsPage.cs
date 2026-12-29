using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using static MomentumGroves.Mobile.Configuration.DataProvider;

namespace MomentumGroves.Mobile.Views;

public sealed class DataSettingsPage : ContentPage
{
    private readonly Func<SupabaseSessionService?> _session;
    private readonly DataProvider _provider;
    private readonly Action _startNutritionSync;
    private bool _signedOut;
    private readonly Label _account = new();
    private readonly Label _status = new();
    private readonly VerticalStackLayout _actions = new() { Spacing = 12 };

    /// <summary>
    /// Builds provider configuration and authorized account sign-in.
    /// </summary>
    /// <param name="provider">The active data provider.</param>
    /// <param name="preferences">The app connection preferences.</param>
    /// <param name="session">The factory for the shared authenticated session.</param>
    /// <param name="startNutritionSync">Schedules account-scoped nutrition synchronization after sign-in.</param>
    internal DataSettingsPage(DataProvider provider, IPreferences preferences, Func<SupabaseSessionService?> session,
        Action startNutritionSync)
    {
        _provider = provider;
        _session = session;
        _startNutritionSync = startNutritionSync;
        Title = "Account Settings";
        _status.SetDynamicResource(Label.TextColorProperty, Nutrition.NutritionLayout.Warning);
        var url = Input("Supabase project URL", preferences.Get(ProjectUrlKey, ""));
        var key = Input("Supabase publishable key", preferences.Get(PublishableKey, ""));
        var email = Input("Email");
        email.Keyboard = Keyboard.Email;
        var password = Input("Password");
        password.IsPassword = true;

        _actions.Children.Add(new Label { Text = $"Active data provider: {provider.Name}" });
        _actions.Children.Add(new Label
        {
            Text =
                "The full training editor requires the PC. Cloud training refreshes exercise images from Supabase. Manual PC sync is available in standalone mode."
        });
        _actions.Children.Add(url);
        _actions.Children.Add(key);
        AddAction("Use Supabase after restart", () =>
        {
            var config = SupabaseConfiguration.Parse(url.Text ?? "", key.Text ?? "");
            if (provider.IsCloud && !string.Equals(config.Url, preferences.Get(ProjectUrlKey, ""),
                                     StringComparison.Ordinal)
                                 && !_signedOut)
            {
                throw new DataStoreException("Sign out before switching Supabase projects.");
            }

            preferences.Set(ProjectUrlKey, config.Url);
            preferences.Set(PublishableKey, config.Key);
            preferences.Set(CloudEnabledKey, true);
            _status.Text = "Force stop the app in Android App info, then reopen it to use these settings.";
            return Task.CompletedTask;
        });
        AddAction("Use standalone after restart", async () =>
        {
            preferences.Set(CloudEnabledKey, false);
            if (provider.IsCloud)
            {
                await SignOutAsync();
            }

            _status.Text = "Force stop the app in Android App info, then reopen it to return to standalone storage.";
        });

        if (provider.IsCloud)
        {
            _actions.Children.Add(_account);
            _actions.Children.Add(email);
            _actions.Children.Add(password);
            AddAction("Sign in", async () =>
            {
                try
                {
                    var auth = _session()!;
                    await auth.SignInAsync(email.Text ?? "", password.Text ?? "");
                    _provider.AccountRevision++;
                    _startNutritionSync();
                    await UpdateAccountAsync();
                    _status.Text = "Signed in. Open Foods, Training or Nutrition to refresh shared data.";
                }
                finally
                {
                    password.Text = "";
                }
            });
            AddAction("Sign out", SignOutAsync);
        }

        _actions.Children.Add(_status);
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = 20, Children = { _actions } } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RunAsync(UpdateAccountAsync);
    }

    /// <summary>Allows project changes only after confirming the local session is absent.</summary>
    /// <returns>Completion of the secure account lookup.</returns>
    /// <exception cref="DataStoreException">The account could not be restored.</exception>
    private async Task UpdateAccountAsync()
    {
        if (_session() is { } auth)
        {
            _signedOut = false;
            _account.Text = "Account status unavailable";
            var email = await auth.AccountAsync();
            _signedOut = email is null;
            _account.Text = email is null ? "Signed out" : $"Signed in as {email}";
        }
    }

    /// <summary>Rechecks device credentials even if the remote logout could not be confirmed.</summary>
    /// <returns>Completion of sign-out and local account verification.</returns>
    /// <exception cref="DataStoreException">Local removal or remote revocation failed.</exception>
    private async Task SignOutAsync()
    {
        try
        {
            await _session()!.SignOutAsync();
        }
        finally
        {
            _provider.AccountRevision++;
            await UpdateAccountAsync();
        }
    }

    /// <summary>Adds an account action with shared validation feedback.</summary>
    /// <param name="text">The button label.</param>
    /// <param name="action">The settings operation.</param>
    private void AddAction(string text, Func<Task> action)
    {
        var button = Nutrition.NutritionControls.Action(text, () => RunAsync(action));
        _actions.Children.Add(button);
    }

    /// <summary>Keeps the active account stable until the settings operation has finished.</summary>
    /// <param name="action">The account or configuration operation.</param>
    /// <returns>The guarded operation and status update.</returns>
    private async Task RunAsync(Func<Task> action)
    {
        NavigationPage.SetHasBackButton(this, false);
        _actions.IsEnabled = false;
        try
        {
            await action();
        }
        catch (DataStoreException exception)
        {
            _status.Text = exception.Message;
        }
        catch (Exception)
        {
            _status.Text = "Could not complete the settings operation.";
        }
        finally
        {
            _actions.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    /// <summary>Creates a themed connection or account field.</summary>
    /// <param name="label">The field hint.</param>
    /// <param name="value">The existing setting.</param>
    /// <returns>The editable field.</returns>
    private static Entry Input(string label, string value = "")
    {
        return new Entry { Placeholder = label, Text = value };
    }
}
