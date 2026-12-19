using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MacControlServer.Services;

public sealed class MacTlsCertificateManager : IDisposable
{
    private readonly X509Certificate2 _certificate;

    public string Sha256Fingerprint { get; }
    public X509Certificate2 Certificate => _certificate;

    public MacTlsCertificateManager(string pfxPassword)
    {
        string certPath = Path.Combine(AppContext.BaseDirectory, "server-cert.pfx");
        _certificate = LoadOrCreateCertificate(certPath, pfxPassword);
        byte[] hash = SHA256.HashData(_certificate.RawData);
        Sha256Fingerprint = Convert.ToHexString(hash);
    }

    private static X509Certificate2 LoadOrCreateCertificate(string certPath, string password)
    {
        if (File.Exists(certPath))
        {
            try
            {
                byte[] existingBytes = File.ReadAllBytes(certPath);
                var loaded = new X509Certificate2(existingBytes, password, X509KeyStorageFlags.Exportable);
                if (loaded.NotAfter > DateTime.UtcNow.AddDays(7) && loaded.HasPrivateKey)
                {
                    return loaded;
                }
                loaded.Dispose();
            }
            catch
            {
                // Regenerate below
            }
        }

        using RSA rsa = RSA.Create(2048);
        string hostName = Environment.MachineName;
        var req = new CertificateRequest(
            $"CN={hostName}, O=PC Control Hub Mac",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            critical: true));

        var ekuOids = new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") };
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(ekuOids, critical: false));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        if (!string.IsNullOrWhiteSpace(hostName))
        {
            sanBuilder.AddDnsName(hostName);
        }
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        foreach (IPAddress ip in GetLocalIPv4Addresses())
        {
            sanBuilder.AddIpAddress(ip);
        }
        req.CertificateExtensions.Add(sanBuilder.Build());

        using X509Certificate2 ephemeral = req.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-10),
            DateTimeOffset.UtcNow.AddYears(10));

        byte[] pfxBytes = ephemeral.Export(X509ContentType.Pfx, password);
        try
        {
            File.WriteAllBytes(certPath, pfxBytes);
        }
        catch
        {
            // Keep in memory if read-only
        }

        return new X509Certificate2(pfxBytes, password, X509KeyStorageFlags.Exportable);
    }

    public static IReadOnlyList<IPAddress> GetLocalIPv4Addresses()
    {
        List<IPAddress> list = [];
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                if (nic.Name.StartsWith("utun", StringComparison.OrdinalIgnoreCase)) continue;

                foreach (UnicastIPAddressInformation ip in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        string s = ip.Address.ToString();
                        if (!s.StartsWith("169.254.", StringComparison.Ordinal))
                        {
                            list.Add(ip.Address);
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore
        }
        return list;
    }

    public void Dispose()
    {
        _certificate.Dispose();
    }
}
