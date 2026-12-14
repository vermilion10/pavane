using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

if (args.Length != 1)
{
    Console.Error.WriteLine("usage: certgen <output directory>");
    return 1;
}

var outDir = Directory.CreateDirectory(args[0]).FullName;
var now = DateTimeOffset.UtcNow.AddDays(-1);

using var caKey = RSA.Create(2048);
var caRequest = new CertificateRequest("CN=Pavane Local CA, O=Pavane", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
caRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(caRequest.PublicKey, false));
using var ca = caRequest.CreateSelfSigned(now, now.AddYears(10));

using var leafKey = RSA.Create(2048);
var leafRequest = new CertificateRequest("CN=*.mobage.world", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
leafRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
leafRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
var san = new SubjectAlternativeNameBuilder();
san.AddDnsName("*.mobage.world");
san.AddDnsName("mobage.world");
san.AddDnsName("localhost");
san.AddIpAddress(IPAddress.Loopback);
leafRequest.CertificateExtensions.Add(san.Build());

var serial = new byte[16];
RandomNumberGenerator.Fill(serial);
serial[0] &= 0x7F;
using var leaf = leafRequest.Create(ca, now, now.AddDays(820), serial);
using var leafWithKey = leaf.CopyWithPrivateKey(leafKey);

var caPem = ca.ExportCertificatePem() + "\n";
var androidHash = BitConverter.ToUInt32(MD5.HashData(ca.SubjectName.RawData), 0).ToString("x8");

File.WriteAllText(Path.Combine(outDir, "ca.crt"), caPem);
File.WriteAllText(Path.Combine(outDir, "ca.key"), caKey.ExportPkcs8PrivateKeyPem() + "\n");
File.WriteAllText(Path.Combine(outDir, androidHash + ".0"), caPem);
File.WriteAllBytes(Path.Combine(outDir, "pavane.pfx"), leafWithKey.Export(X509ContentType.Pfx));

Console.WriteLine($"wrote {outDir}");
Console.WriteLine($"  ca.crt, ca.key        local CA (keep ca.key private)");
Console.WriteLine($"  {androidHash}.0          CA for the Android system certificate store");
Console.WriteLine($"  pavane.pfx            server certificate for *.mobage.world, use as PAVANE_HTTPS_PFX");
return 0;
