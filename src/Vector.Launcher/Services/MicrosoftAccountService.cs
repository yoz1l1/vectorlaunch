using System.IO;
using CmlLib.Core.Auth;
using CmlLib.Core.Auth.Microsoft;

namespace Vector.Launcher.Services;

public sealed class MicrosoftAccountService
{
    private readonly JELoginHandler _loginHandler;

    public MicrosoftAccountService()
    {
        // Keep account data in the current user's local app-data directory,
        // never in the Git repository or application installation folder.
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var accountDirectory = Path.Combine(appData, "VectorLauncher");
        Directory.CreateDirectory(accountDirectory);

        var accountFile = Path.Combine(accountDirectory, "accounts.json");

        _loginHandler = new JELoginHandlerBuilder()
            .WithAccountManager(accountFile)
            .Build();
    }

    public Task<MSession> AuthenticateAsync()
    {
        // Uses the last saved account when possible; otherwise opens the
        // interactive Microsoft sign-in flow provided by CmlLib.
        return _loginHandler.Authenticate();
    }

    public async Task<MSession?> TryRestoreSessionAsync()
    {
        try
        {
            return await _loginHandler.AuthenticateSilently();
        }
        catch
        {
            // No saved session or the refresh token has expired.
            return null;
        }
    }

    public Task SignOutAsync()
    {
        return _loginHandler.SignoutWithBrowser();
    }
}
