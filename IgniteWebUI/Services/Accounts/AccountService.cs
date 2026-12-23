using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.SQL;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace IgniteWebUI.Services.Accounts
{
    /// <summary>The people who can sign in to the website.</summary>
    public class AccountService(IServiceScopeFactory scopes)
    {
        public const int MinimumPasswordLength = 10;

        private static readonly PasswordHasher<User> Hasher = new();

        // Checked when the name is unknown, so the time it takes doesn't show which names exist.
        private static readonly string UnknownUserHash = Hasher.HashPassword(new User(), Guid.NewGuid().ToString());

        // Creating the first user and deleting the last one depend on the number of users.
        private readonly SemaphoreSlim _changes = new(1, 1);

        public async Task<bool> AnyAsync()
        {
            using var scope = scopes.CreateScope();
            return await Database(scope).Users.AnyAsync();
        }

        public async Task<List<User>> ListAsync()
        {
            using var scope = scopes.CreateScope();
            return await Database(scope).Users.AsNoTracking().OrderBy(u => u.Name).ToListAsync();
        }

        public async Task<User?> FindAsync(int id)
        {
            using var scope = scopes.CreateScope();
            return await Database(scope).Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        }

        /// <summary>Returns the user when the name and password are right.</summary>
        public async Task<User?> VerifyAsync(string name, string password)
        {
            using var scope = scopes.CreateScope();
            var user = await Database(scope).Users.AsNoTracking().FirstOrDefaultAsync(u => u.Name == name.Trim());
            var result = Hasher.VerifyHashedPassword(user ?? new User(), user?.PasswordHash ?? UnknownUserHash, password);
            return result == PasswordVerificationResult.Failed ? null : user;
        }

        /// <summary>Adds a user, or returns why it can't.</summary>
        public async Task<(User? User, string? Error)> CreateAsync(string name, string password, bool onlyIfFirst = false)
        {
            name = name.Trim();
            if (name.Length is 0 or > 50)
                return (null, "Enter a name of up to 50 characters.");
            if (CheckPassword(password) is { } problem)
                return (null, problem);

            await _changes.WaitAsync();
            try
            {
                using var scope = scopes.CreateScope();
                var database = Database(scope);
                if (onlyIfFirst && await database.Users.AnyAsync())
                    return (null, "The first user already exists. Sign in instead.");
                if (await database.Users.AnyAsync(u => u.Name == name))
                    return (null, "That name is already taken.");

                var user = new User { Name = name, CreatedAt = DateTime.UtcNow };
                SetPassword(user, password);
                database.Users.Add(user);
                await database.SaveChangesAsync();
                return (user, null);
            }
            finally
            {
                _changes.Release();
            }
        }

        /// <summary>Sets a new password, which signs the user out everywhere. Returns why when it can't.</summary>
        public async Task<string?> ChangePasswordAsync(int id, string password)
        {
            if (CheckPassword(password) is { } problem)
                return problem;

            using var scope = scopes.CreateScope();
            var database = Database(scope);
            if (await database.Users.FindAsync(id) is not { } user)
                return "That user no longer exists.";

            SetPassword(user, password);
            await database.SaveChangesAsync();
            return null;
        }

        /// <summary>Ends every login of a user. The password stays the same.</summary>
        public async Task SignOutEverywhereAsync(int id)
        {
            using var scope = scopes.CreateScope();
            await Database(scope).Users.Where(u => u.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.SecurityStamp, NewStamp()));
        }

        public async Task<string?> DeleteAsync(int id)
        {
            await _changes.WaitAsync();
            try
            {
                using var scope = scopes.CreateScope();
                var database = Database(scope);
                if (await database.Users.CountAsync() <= 1)
                    return "The last user can't be removed, because nobody could sign in any more.";

                await database.Users.Where(u => u.Id == id).ExecuteDeleteAsync();
                return null;
            }
            finally
            {
                _changes.Release();
            }
        }

        private static string? CheckPassword(string password) =>
            password.Length < MinimumPasswordLength ? $"The password needs at least {MinimumPasswordLength} characters."
            : password.Length > 200 ? "The password can have at most 200 characters."
            : null;

        private static void SetPassword(User user, string password)
        {
            user.PasswordHash = Hasher.HashPassword(user, password);
            user.SecurityStamp = NewStamp();
        }

        private static string NewStamp() => Guid.NewGuid().ToString("N");

        private static AppDbContext Database(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<AppDbContext>();
    }
}
