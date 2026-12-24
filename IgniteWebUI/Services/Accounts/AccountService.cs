using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.SQL;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace IgniteWebUI.Services.Accounts
{
    /// <summary>The people who can sign in to the website.</summary>
    public class AccountService(IServiceScopeFactory scopes, AccessService access, HistoryService history)
    {
        public const int MinimumPasswordLength = 10;

        private static readonly PasswordHasher<User> Hasher = new();

        // Checked when the name is unknown, so the time it takes doesn't show which names exist.
        private static readonly string UnknownUserHash = Hasher.HashPassword(new User(), Guid.NewGuid().ToString());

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

        /// <summary>Adds a user, or returns why it can't. The first one becomes the owner. Later ones have no roles yet.</summary>
        public async Task<(User? User, string? Error)> CreateAsync(Caller caller, string name, string password, bool onlyIfFirst = false)
        {
            if (access.Refuse(caller, Permissions.ManageUsers) is { } refused)
                return (null, refused);
            name = name.Trim();
            if (name.Length is 0 or > 50)
                return (null, "Enter a name of up to 50 characters.");
            if (CheckPassword(password) is { } problem)
                return (null, problem);

            (User? User, string? Error) result = default;
            await access.ChangeAsync(async database =>
            {
                var any = await database.Users.AnyAsync();
                if (onlyIfFirst && any)
                    result = (null, "The first user already exists. Sign in instead.");
                else if (await database.Users.AnyAsync(u => u.Name == name))
                    result = (null, "That name is already taken.");
                else
                {
                    var user = new User { Name = name, IsOwner = !any, CreatedAt = DateTime.UtcNow };
                    SetPassword(user, password);
                    database.Users.Add(user);
                    await database.SaveChangesAsync();
                    result = (user, null);
                }
            });

            if (result.User != null)
                await history.AddAsync(caller, $"added the user {name}");
            return result;
        }

        /// <summary>Sets a new password, which signs the user out everywhere. Returns why when it can't.</summary>
        public async Task<string?> ChangePasswordAsync(Caller caller, int id, string password)
        {
            if (access.RefuseAccount(caller, id, withLogin: true) is { } refused)
                return refused;
            if (CheckPassword(password) is { } problem)
                return problem;

            using var scope = scopes.CreateScope();
            var database = Database(scope);
            if (await database.Users.FindAsync(id) is not { } user)
                return "That user no longer exists.";

            SetPassword(user, password);
            await database.SaveChangesAsync();
            await history.AddAsync(caller, caller.UserId == id ? "changed their own password" : $"set a new password for {user.Name}");
            return null;
        }

        /// <summary>Ends every login of a user. The password stays the same.</summary>
        public async Task<string?> SignOutEverywhereAsync(Caller caller, int id)
        {
            if (caller.UserId != id && access.RefuseAccount(caller, id, withLogin: false) is { } refused)
                return refused;
            if (caller.Preview != null)
                return AccessService.OnlyLooking;

            using var scope = scopes.CreateScope();
            await Database(scope).Users.Where(u => u.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.SecurityStamp, NewStamp()));
            await history.AddAsync(caller, $"signed {NameOf(id)} out everywhere");
            return null;
        }

        public async Task<string?> DeleteAsync(Caller caller, int id)
        {
            if (access.RefuseAccount(caller, id, withLogin: false) is { } refused)
                return refused;

            var name = NameOf(id);
            string? problem = null;
            await access.ChangeAsync(async database =>
            {
                // Asked again here, because ownership can change hands meanwhile.
                if (await database.Users.AnyAsync(u => u.Id == id && u.IsOwner))
                    problem = "The owner can't be removed. Hand over the ownership first.";
                else
                {
                    await database.UserRoles.Where(r => r.UserId == id).ExecuteDeleteAsync();
                    await database.Users.Where(u => u.Id == id).ExecuteDeleteAsync();
                }
            });

            if (problem == null)
                await history.AddAsync(caller, $"removed the user {name}");
            return problem;
        }

        private string NameOf(int id) => access.Rules.People.GetValueOrDefault(id)?.Name ?? "a user";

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
