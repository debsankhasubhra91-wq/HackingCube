using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace desktop_csharp.Services
{
    /// <summary>
    /// Generates a local root CA and per-host leaf certificates for local
    /// developer proxy TLS inspection (similar to how Fiddler/Charles work).
    /// The user must install the CA certificate as trusted for HTTPS inspection.
    /// </summary>
    public static class SslCertificateService
    {
        private static X509Certificate2? _caCert;
        private static readonly ConcurrentDictionary<string, X509Certificate2> _hostCertCache = new();

        private static readonly string CertDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HackingCube");

        private static readonly string CaPfxPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HackingCube", "hkcube_ca.pfx");

        public static readonly string CaCrtPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HackingCube", "hkcube_ca.crt");

        public static bool IsInitialized => _caCert != null;

        public static void Initialize()
        {
            try
            {
                Directory.CreateDirectory(CertDir);

                // Try loading existing CA
                if (File.Exists(CaPfxPath))
                {
                    try
                    {
                        var caFlags = OperatingSystem.IsWindows()
                            ? (X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet)
                            : X509KeyStorageFlags.Exportable;
                        _caCert = X509CertificateLoader.LoadPkcs12FromFile(CaPfxPath, "hkcube", caFlags);
                        return;
                    }
                    catch { /* regenerate if corrupt */ }
                }

                // Generate new self-signed CA certificate
                using var rsa = RSA.Create(2048);
                var req = new CertificateRequest(
                    new X500DistinguishedName("CN=HackingCube Local CA,O=HackingCube Dev,C=US"),
                    rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

                req.CertificateExtensions.Add(
                    new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));
                req.CertificateExtensions.Add(
                    new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
                req.CertificateExtensions.Add(
                    new X509SubjectKeyIdentifierExtension(req.PublicKey, critical: false));

                var caCert = req.CreateSelfSigned(
                    DateTimeOffset.UtcNow.AddDays(-1),
                    DateTimeOffset.UtcNow.AddYears(10));

                // Save PFX (with private key) for reuse
                byte[] pfxBytes = caCert.Export(X509ContentType.Pfx, "hkcube");
                File.WriteAllBytes(CaPfxPath, pfxBytes);

                // Save CRT (public only) for user installation
                byte[] crtBytes = caCert.Export(X509ContentType.Cert);
                File.WriteAllBytes(CaCrtPath, crtBytes);

                _caCert = caCert;
            }
            catch
            {
                _caCert = null; // Initialization failed — fallback to tunnel mode
            }
        }

        public static X509Certificate2? GetOrCreateHostCertificate(string hostname)
        {
            if (_caCert == null) return null;

            string cleanHost = hostname.Split(':')[0].Trim();
            return _hostCertCache.GetOrAdd(cleanHost, host =>
            {
                using var hostRsa = RSA.Create(2048);
                var hostReq = new CertificateRequest(
                    $"CN={host}",
                    hostRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

                var san = new SubjectAlternativeNameBuilder();
                if (System.Net.IPAddress.TryParse(host, out var ip))
                    san.AddIpAddress(ip);
                else
                    san.AddDnsName(host);
                hostReq.CertificateExtensions.Add(san.Build());
                hostReq.CertificateExtensions.Add(
                    new X509BasicConstraintsExtension(false, false, 0, false));
                hostReq.CertificateExtensions.Add(
                    new X509KeyUsageExtension(
                        X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));

                var eku = new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }; // TLS Server Auth
                hostReq.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(eku, false));

                byte[] serial = new byte[8];
                RandomNumberGenerator.Fill(serial);
                serial[0] &= 0x7F; // Ensure positive ASN.1 serial

                var issued = hostReq.Create(
                    _caCert,
                    DateTimeOffset.UtcNow.AddDays(-1),
                    DateTimeOffset.UtcNow.AddYears(1),
                    serial);

                using var ephemeral = issued.CopyWithPrivateKey(hostRsa);
                // Export and re-import with UserKeySet on Windows so SChannel accepts the private key
                byte[] pfx = ephemeral.Export(X509ContentType.Pfx, "");
                var hostFlags = OperatingSystem.IsWindows()
                    ? (X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet)
                    : X509KeyStorageFlags.Exportable;
                return X509CertificateLoader.LoadPkcs12(pfx, "", hostFlags);
            });
        }
    }
}
