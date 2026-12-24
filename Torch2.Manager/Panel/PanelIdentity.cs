using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Torch2.API.Machines;
using Torch2.Manager.Configs;

namespace Torch2.Manager.Panel;

/// <summary>Which website this machine belongs to, and the key that proves it.</summary>
public class PanelIdentity
{
    public string PanelUrl { get; set; } = "";
    public string MachineId { get; set; } = "";
    public string Key { get; set; } = "";

    /// <summary>
    /// SHA-256 fingerprint of the website's certificate. Needed only when the certificate is self-signed, and
    /// then only that exact certificate is accepted.
    /// </summary>
    public string? CertificateFingerprint { get; set; }

    public static string FilePath => Path.Combine(ManagerConfig.Home, "machine.json");

    public static PanelIdentity? Load(string? path = null)
    {
        path ??= FilePath;
        return File.Exists(path)
            ? JsonSerializer.Deserialize<PanelIdentity>(File.ReadAllText(path), MachineProtocol.JsonOptions)
            : null;
    }

    public void Save(string? path = null) =>
        PrivateFile.Write(path ?? FilePath, JsonSerializer.Serialize(this, MachineProtocol.JsonOptions));

    /// <summary>Exchanges a one-time code from the website for this machine's own key.</summary>
    public static async Task<PanelIdentity> EnrollAsync(
        string panelUrl, string code, string machineName, string? fingerprint, bool allowHttp, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(panelUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Enter the website's full address, for example https://panel.example.com.");
        if (url.Scheme == "http" && !url.IsLoopback && !allowHttp)
            throw new InvalidOperationException(
                "That address isn't encrypted, so others on the network could steal this machine's key. Use https, or add --allow-http if you accept that.");

        fingerprint = NormalizeFingerprint(fingerprint);
        using var client = new HttpClient(ConfigureHandler(new HttpClientHandler(), fingerprint)) { Timeout = TimeSpan.FromSeconds(30) };
        using var response = await client.PostAsJsonAsync(
            new Uri(url, MachineProtocol.EnrollPath),
            new EnrollRequest { Code = code, MachineName = machineName }, MachineProtocol.JsonOptions, ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException((int)response.StatusCode switch
            {
                400 => "The website didn't accept that code. Codes work once and expire, so create a new one.",
                429 => "Too many attempts. Wait a minute and try again.",
                _ => $"The website answered with an error ({(int)response.StatusCode})."
            });
        }

        var enrolled = await response.Content.ReadFromJsonAsync<EnrollResponse>(MachineProtocol.JsonOptions, ct)
            ?? throw new InvalidOperationException("The website's answer was empty.");
        return new PanelIdentity
        {
            PanelUrl = url.GetLeftPart(UriPartial.Authority),
            MachineId = enrolled.MachineId,
            Key = enrolled.Key,
            CertificateFingerprint = fingerprint
        };
    }

    public static T ConfigureHandler<T>(T handler, string? fingerprint) where T : HttpMessageHandler
    {
        if (fingerprint != null && handler is HttpClientHandler client)
            client.ServerCertificateCustomValidationCallback = (_, certificate, _, _) => Matches(certificate, fingerprint);
        return handler;
    }

    public static bool Matches(X509Certificate? certificate, string fingerprint) =>
        certificate != null && certificate.GetCertHashString(HashAlgorithmName.SHA256)
            .Equals(fingerprint, StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeFingerprint(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
            return null;

        var hex = fingerprint.Replace(":", "").Replace(" ", "").ToUpperInvariant();
        return hex.Length == 64 && hex.All(char.IsAsciiHexDigit)
            ? hex
            : throw new InvalidOperationException("The certificate fingerprint must be a SHA-256 fingerprint of 64 letters and numbers.");
    }
}
