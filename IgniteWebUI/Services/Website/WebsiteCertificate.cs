using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace IgniteWebUI.Services.Website;

/// <summary>
/// The certificate somebody chose for the website's secure address. A first one opens that address at the next start.
/// Choosing another one later, for example because it expires, works at once.
/// </summary>
public sealed class WebsiteCertificate
{
    public const string Folder = "Certificate";

    private readonly string _file;
    private readonly ILogger _logger;

    // Stays in use after the certificate is removed, because the address is open until the website stops.
    private volatile SslStreamCertificateContext? _context;

    public WebsiteCertificate(string dataDirectory, ILogger logger)
    {
        _file = Path.Combine(dataDirectory, Folder, "website.pfx");
        _logger = logger;
        if (!File.Exists(_file))
            return;

        try
        {
            Use(File.ReadAllBytes(_file));
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Couldn't read the website's certificate, so the website has no secure address now");
        }
    }

    /// <summary>The certificate for this start and the next ones, or null when there is none.</summary>
    public X509Certificate2? Current { get; private set; }

    /// <summary>The port of the secure address this website opened with it, or null when it isn't open.</summary>
    public int? OpenPort { get; private set; }

    /// <summary>The names in the certificate, such as "panel.example.com".</summary>
    public static IReadOnlyList<string> Names(X509Certificate2 certificate)
    {
        var names = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>()
            .SelectMany(e => e.EnumerateDnsNames().Concat(e.EnumerateIPAddresses().Select(a => a.ToString()))).Distinct().ToList();
        return names.Count > 0 ? names : [certificate.GetNameInfo(X509NameType.SimpleName, false)];
    }

    /// <summary>Decides whether the secure address can open. A port that is taken must not keep the whole website from starting.</summary>
    public bool TryOpen(int port)
    {
        if (Current == null)
            return false;

        try
        {
            // The same addresses the website itself listens on.
            using var listener = Socket.OSSupportsIPv6 ? TcpListener.Create(port) : new TcpListener(IPAddress.Any, port);
            listener.Start();
        }
        catch (Exception ex) when (ex is SocketException or ArgumentOutOfRangeException)
        {
            _logger.LogError("The secure address can't use port {Port}, so the website has none now: {Reason}", port, ex.Message);
            return false;
        }

        OpenPort = port;
        return true;
    }

    public void Configure(HttpsConnectionAdapterOptions options)
    {
        // Only says that there is a certificate. What counts is below, which also sends the ones that vouch for it.
        options.ServerCertificateSelector = (_, _) => _context?.TargetCertificate;
        options.OnAuthenticate = (_, connection) =>
        {
            connection.ServerCertificateSelectionCallback = null;
            connection.ServerCertificateContext = _context;
        };
    }

    /// <summary>Checks and saves a certificate. Returns why when it can't be used.</summary>
    /// <param name="files">One .pfx file, or the text files with the certificate and its key.</param>
    public string? Save(IReadOnlyList<byte[]> files, string password)
    {
        X509Certificate2Collection chosen;
        try
        {
            chosen = Read(files, password);
        }
        catch (CryptographicException)
        {
            return "That certificate can't be read. Check the password, and choose the certificate and its key together when they are separate files.";
        }

        if (chosen.FirstOrDefault(c => c.HasPrivateKey) is not { } own)
            return "The key is missing. Choose the certificate and its key together, or a .pfx file that has both.";
        if (own.NotAfter < DateTime.Now)
            return $"That certificate expired on {own.NotAfter:yyyy-MM-dd}.";

        try
        {
            var data = chosen.Export(X509ContentType.Pfx)!;
            Write(data);
            Use(data);
            return null;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Couldn't save the website's certificate");
            return $"The certificate couldn't be saved: {ex.Message}";
        }
        finally
        {
            foreach (var certificate in chosen)
                certificate.Dispose();
        }
    }

    public void Remove()
    {
        File.Delete(_file);
        Current = null;
    }

    private static X509Certificate2Collection Read(IReadOnlyList<byte[]> files, string password)
    {
        var text = string.Join('\n', files.Select(Encoding.UTF8.GetString));
        if (!text.Contains("-----BEGIN "))
            return X509CertificateLoader.LoadPkcs12Collection(files.Single(), password, X509KeyStorageFlags.Exportable);

        var all = new X509Certificate2Collection();
        all.ImportFromPem(text);
        if (all.Count == 0 || !text.Contains("PRIVATE KEY-----"))
            return all;

        // The website's own certificate comes first in these files, and the ones that vouch for it after it.
        var own = password.Length > 0 ? X509Certificate2.CreateFromEncryptedPem(text, text, password) : X509Certificate2.CreateFromPem(text, text);
        all[0].Dispose();
        all[0] = own;
        return all;
    }

    private void Use(byte[] data)
    {
        var all = X509CertificateLoader.LoadPkcs12Collection(data, null);
        var own = all.First(c => c.HasPrivateKey);
        _context = SslStreamCertificateContext.Create(own, all, offline: true);
        Current = own;
    }

    // Whoever has the key can pretend to be this website.
    private void Write(byte[] data)
    {
        var folder = Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        if (!OperatingSystem.IsWindows())
            folder.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        File.WriteAllBytes(_file + ".tmp", data);
        File.Move(_file + ".tmp", _file, overwrite: true);
    }
}
