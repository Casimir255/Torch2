using System.Security.Cryptography;
using System.Text;

namespace IgniteWebUI.Services.Accounts
{
    /// <summary>
    /// Protects the page that creates the first user. The code is only in the website's console and log file, so
    /// whoever finds a fresh website first can't take it over.
    /// </summary>
    public class SetupCode
    {
        public string Value { get; } = RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 10);

        public bool Matches(string? code) => CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(Value), Encoding.UTF8.GetBytes((code ?? "").Trim().ToUpperInvariant()));
    }
}
