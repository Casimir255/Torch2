using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using IgniteAPI.Machines;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.SQL;
using Microsoft.EntityFrameworkCore;

namespace IgniteWebUI.Services.Machines
{
    /// <summary>
    /// Decides which machines may connect. A one-time code, shown on the Machines page, is exchanged for a key that
    /// only that machine knows.
    /// </summary>
    public class MachineKeys(IServiceScopeFactory scopes, TimeProvider clock)
    {
        public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);

        // No letters or digits that are easily mixed up.
        private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

        private readonly ConcurrentDictionary<string, DateTimeOffset> _codes = new();

        /// <summary>Raised with the name of a machine that got its key. It connects later, when its manager starts.</summary>
        public event Action<string>? Enrolled;

        public string CreateCode()
        {
            var now = clock.GetUtcNow();
            foreach (var expired in _codes.Where(c => c.Value <= now))
                _codes.TryRemove(expired.Key, out _);

            var code = RandomNumberGenerator.GetString(CodeAlphabet, 12);
            _codes[code] = now + CodeLifetime;
            return $"{code[..4]}-{code[4..8]}-{code[8..]}";
        }

        /// <summary>Returns null when the code is wrong, used or expired.</summary>
        public async Task<EnrollResponse?> EnrollAsync(EnrollRequest request)
        {
            var code = (request.Code ?? "").Replace("-", "").Trim().ToUpperInvariant();
            if (!_codes.TryRemove(code, out var expires) || expires <= clock.GetUtcNow())
                return null;

            var name = (request.MachineName ?? "").Trim();
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var machine = new Machine
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name.Length == 0 ? "Machine" : name[..Math.Min(name.Length, 100)],
                KeyHash = Hash(key),
                CreatedAt = clock.GetUtcNow().UtcDateTime
            };

            using var scope = scopes.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            database.Machines.Add(machine);
            await database.SaveChangesAsync();
            Enrolled?.Invoke(machine.Name);
            return new EnrollResponse { MachineId = machine.Id, Key = key };
        }

        /// <summary>Checks a "machineId.key" token and returns the machine it belongs to.</summary>
        public async Task<Machine?> VerifyAsync(string token)
        {
            var separator = token.IndexOf('.');
            if (separator < 0)
                return null;

            using var scope = scopes.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var machine = await database.Machines.AsNoTracking().FirstOrDefaultAsync(m => m.Id == token.Substring(0, separator));
            var presented = Encoding.ASCII.GetBytes(Hash(token[(separator + 1)..]));
            return machine != null && CryptographicOperations.FixedTimeEquals(presented, Encoding.ASCII.GetBytes(machine.KeyHash))
                ? machine
                : null;
        }

        public async Task<List<Machine>> ListAsync()
        {
            using var scope = scopes.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Machines.AsNoTracking().OrderBy(m => m.Name).ToListAsync();
        }

        /// <summary>Remembers when the machine was last connected, and its new name if it has one.</summary>
        public async Task SeenAsync(string machineId, string? name = null)
        {
            using var scope = scopes.CreateScope();
            var now = clock.GetUtcNow().UtcDateTime;
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Machines.Where(m => m.Id == machineId)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.LastSeen, now).SetProperty(m => m.Name, m => name ?? m.Name));
        }

        public async Task RemoveAsync(string machineId)
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Machines.Where(m => m.Id == machineId).ExecuteDeleteAsync();
        }

        private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }
}
