using System.Text;

namespace Argus.Web.Services;

public static class InitialAdminPasswordPrompt
{
    public static string Read()
    {
        var redirected = Console.IsInputRedirected || Console.IsOutputRedirected;
        if (redirected) return Read(() => Console.ReadKey(intercept: true), Console.Write, true);

        var previousControlC = Console.TreatControlCAsInput;
        try
        {
            Console.TreatControlCAsInput = true;
            // Initialize the terminal reader before publishing a prompt so an
            // immediately pasted first entry cannot race terminal echo setup.
            _ = Console.KeyAvailable;
            return Read(() => Console.ReadKey(intercept: true), Console.Write, false);
        }
        finally { Console.TreatControlCAsInput = previousControlC; }
    }

    public static string Read(Func<ConsoleKeyInfo> readKey, Action<string> write, bool redirected)
    {
        if (redirected)
            throw new InvalidOperationException("First-time administrator setup requires an interactive terminal. For unattended setup, provision Authentication:InitialAdminPasswordFile.");

        write("Create the initial Argus administrator (username: admin)." + Environment.NewLine);
        while (true)
        {
            var password = ReadSecret("Initial administrator password: ");
            var confirmation = ReadSecret("Confirm password: ");
            if (password is null || confirmation is null)
            {
                write("Use a password between 12 and 1024 characters." + Environment.NewLine);
                continue;
            }
            try { AccountService.ValidatePassword(password); }
            catch (ArgumentException error) { write(error.Message + Environment.NewLine); continue; }
            if (!string.Equals(password, confirmation, StringComparison.Ordinal))
            {
                write("Passwords do not match. Try again." + Environment.NewLine);
                continue;
            }
            return password;
        }

        string? ReadSecret(string label)
        {
            write(label);
            var value = new StringBuilder();
            var tooLong = false;
            while (true)
            {
                var key = readKey();
                if (key.Key == ConsoleKey.Escape || key.KeyChar == '\u0003')
                    throw new OperationCanceledException("Initial administrator setup cancelled.");
                if (key.Key == ConsoleKey.Enter)
                {
                    write(Environment.NewLine);
                    return tooLong ? null : value.ToString();
                }
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (value.Length > 0) value.Length--;
                }
                else if (!char.IsControl(key.KeyChar))
                {
                    if (value.Length < 1024) value.Append(key.KeyChar);
                    else tooLong = true;
                }
            }
        }
    }
}
