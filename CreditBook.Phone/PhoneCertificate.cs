using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CreditBook.Phone;

internal static class PhoneCertificate
{
    public static X509Certificate2 LoadOrCreate(string path, DateTimeOffset now)
    {
        if (File.Exists(path))
        {
            try
            {
                var existing = X509CertificateLoader.LoadPkcs12FromFile(path, null);
                if (existing.NotAfter > now.LocalDateTime) return existing;
                existing.Dispose();
            }
            catch (CryptographicException) { /* An unreadable file is replaced; phones will warn again. */ }
        }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=CreditBook", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        var host = Environment.MachineName.Split('.')[0];
        if (host.Length > 0 && host.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) names.AddDnsName(host + ".local");
        names.AddIpAddress(IPAddress.Loopback);
        foreach (var address in PhoneNetwork.Addresses()) names.AddIpAddress(IPAddress.Parse(address.Ip));
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        // Apple platforms reject server certificates valid for more than 825 days.
        using var created = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(824));
        var bytes = created.Export(X509ContentType.Pkcs12);
        PhoneFiles.Write(path, bytes);
        return X509CertificateLoader.LoadPkcs12(bytes, null);
    }

    public static string Fingerprint(X509Certificate2 certificate) =>
        string.Join(':', SHA256.HashData(certificate.RawData).Select(b => b.ToString("X2")));
}
