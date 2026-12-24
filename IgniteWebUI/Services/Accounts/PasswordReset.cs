using System.Security.Cryptography;

namespace IgniteWebUI.Services.Accounts
{
    /// <summary>
    /// Gives a user a new password from the website's own computer, for when nobody can sign in. Whoever can run this can
    /// also open the database, so it asks for nothing else.
    /// </summary>
    public static class PasswordReset
    {
        public const string Command = "reset-password";

        // Without letters and digits that look alike.
        private const string Characters = "abcdefghjkmnpqrstuvwxyz23456789";

        /// <returns>The program's exit code.</returns>
        public static async Task<int> RunAsync(AccountService accounts, string[] args, TextWriter output)
        {
            var users = await accounts.ListAsync();
            if (users.Count == 0)
            {
                await output.WriteLineAsync("There are no users yet. Start the website and create the first one with the code from its log.");
                return 1;
            }

            var user = args.Length == 1 ? users.FirstOrDefault(u => u.Name.Equals(args[0].Trim(), StringComparison.OrdinalIgnoreCase)) : null;
            if (user == null)
            {
                await output.WriteLineAsync($"Usage: IgniteWebUI {Command} <name>");
                await output.WriteLineAsync($"Users: {string.Join(", ", users.Select(u => u.Name))}");
                return 1;
            }

            var password = RandomNumberGenerator.GetString(Characters, 16);
            if (await accounts.ChangePasswordAsync(Caller.Website, user.Id, password) is { } problem)
            {
                await output.WriteLineAsync(problem);
                return 1;
            }

            await output.WriteLineAsync($"New password for {user.Name}: {password}");
            await output.WriteLineAsync("Sign in with it and then choose your own in the menu with your name.");
            return 0;
        }
    }
}
