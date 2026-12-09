// Copyright (c) Bartlow Enterprises. All rights reserved.
// Regenerates the Studio500 server's RSA application instance certificate in the
// server's own store (pkiRoot) with the stack's CertificateFactory. Used by
// `Studio500.Server --regenerate-cert` and the setup app's Regenerate certificate button.
//
// SAN: the application URI, this PC's host name, its current IPv4 addresses
// (up, non-loopback, non-link-local) and server.certificateExtraDomains. Nothing
// is hard coded, so a move to another subnet only needs a regenerate.
// Key RSA 2048, SHA256, valid 12 months from yesterday 00:00 UTC (the stack's
// own convention for its self-signed certificates).
// Before anything changes, the whole pki folder (own certificates, private keys,
// trusted, issuer, rejected) is copied to a timestamped backup folder. Only the
// RSA Studio500.Server certificate and key are replaced; ECC certificates stay.

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using Opc.Ua;
using Opc.Ua.Security.Certificates;

namespace Studio500.Ua;

public sealed record CertRegenResult(string BackupFolder, string Thumbprint, string Subject, IReadOnlyList<string> Domains,
    DateTime NotBeforeUtc, DateTime NotAfterUtc, IReadOnlyList<string> RemovedThumbprints);

public static class ServerCertificateTool
{
    public const string ApplicationName = "Studio500.Server";

    public static string ApplicationUri(string? host = null) => $"urn:{host ?? Dns.GetHostName()}:BartlowEnterprises:{ApplicationName}";

    /// <summary>Host name, current IPv4 addresses, then extras. Case-insensitive de-duplication.</summary>
    public static List<string> DefaultDomains(IEnumerable<string>? extras)
    {
        var list = new List<string> { Dns.GetHostName() };
        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (UnicastIPAddressInformation a in ni.GetIPProperties().UnicastAddresses)
            {
                if (a.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a.Address)) continue;
                byte[] b = a.Address.GetAddressBytes();
                if (b[0] == 169 && b[1] == 254) continue; // link-local (APIPA)
                list.Add(a.Address.ToString());
            }
        }
        foreach (string e in extras ?? []) if (!string.IsNullOrWhiteSpace(e)) list.Add(e.Trim());
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>True for the RSA application certificate files (the ECC ones carry a curve tag like "[NistP256]").</summary>
    private static bool IsRsaServerFile(string fileName) =>
        fileName.StartsWith(ApplicationName + " [", StringComparison.Ordinal) && fileName.Count(c => c == '[') == 1;

    public static async Task<CertRegenResult> RegenerateAsync(string pkiRoot, string backupParent, IEnumerable<string>? extraDomains, CancellationToken ct = default)
    {
        pkiRoot = Path.GetFullPath(pkiRoot);
        string certsDir = Path.Combine(pkiRoot, "certs"), privateDir = Path.Combine(pkiRoot, "private");
        string host = Dns.GetHostName();

        // 1. Backup first. Abort on any copy error, before touching the store.
        string backup = Path.Combine(Path.GetFullPath(backupParent), $"server-cert-{DateTime.Now:yyyyMMdd-HHmmss}");
        if (Directory.Exists(pkiRoot)) CopyTree(pkiRoot, Path.Combine(backup, "pki"));
        else Directory.CreateDirectory(backup);

        // Keep the subject of the current RSA certificate if there is one, so the stack keeps finding it.
        var removed = new List<string>();
        string subject = $"CN={ApplicationName}, O=OPC Foundation, DC={host}";
        if (Directory.Exists(certsDir))
        {
            foreach (string der in Directory.GetFiles(certsDir, "*.der").Where(f => IsRsaServerFile(Path.GetFileName(f))))
            {
                using var old = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificateFromFile(der);
                subject = old.Subject;
            }
        }

        // 2. New certificate from the stack's factory.
        List<string> domains = DefaultDomains(extraDomains);
        DateTime notBefore = DateTime.UtcNow.Date.AddDays(-1);
        Certificate cert = DefaultCertificateFactory.Instance.CreateApplicationCertificate(ApplicationUri(host), ApplicationName, subject, domains)
            .SetNotBefore(notBefore)
            .SetNotAfter(notBefore.AddMonths(12))
            .SetHashAlgorithm(HashAlgorithmName.SHA256)
            .SetRSAKeySize(2048)
            .CreateForRSA();

        // 3. Remove the old RSA certificate and key (backed up above), then add the new one.
        Directory.CreateDirectory(certsDir);
        Directory.CreateDirectory(privateDir);
        foreach (string f in Directory.GetFiles(certsDir).Concat(Directory.GetFiles(privateDir)).Where(f => IsRsaServerFile(Path.GetFileName(f))))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            string tp = name[(name.IndexOf('[') + 1)..name.IndexOf(']')];
            if (!removed.Contains(tp)) removed.Add(tp);
            File.Delete(f);
        }
        var telemetry = DefaultTelemetry.Create(_ => { });
        using (var store = new DirectoryCertificateStore(telemetry))
        {
            store.Open(pkiRoot, false);
            await store.AddAsync(cert, null, ct).ConfigureAwait(false);
        }
        return new CertRegenResult(backup, cert.Thumbprint, cert.Subject, domains, cert.NotBefore.ToUniversalTime(), cert.NotAfter.ToUniversalTime(), removed);
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (string d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
