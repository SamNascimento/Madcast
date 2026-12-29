using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Madcast.Core.Rooms;

namespace Madcast.Server;

/// <summary>
/// Certificado TLS da mesa, assinado por ela mesma. O app não confia nele por uma autoridade, e
/// sim pela chave, que confere com o código do endereço.
/// </summary>
public sealed class RoomCertificate : IDisposable
{
    private const string DocumentKind = "key";

    private RoomCertificate(X509Certificate2 certificate)
    {
        Certificate = certificate;
        Code = RoomKey.CodeFor(certificate.PublicKey.ExportSubjectPublicKeyInfo());
    }

    public X509Certificate2 Certificate { get; }
    public string Code { get; }

    /// <summary>
    /// A chave nasce com a mesa e fica no banco dela: trocá-la mudaria o código do endereço e a
    /// identidade de todos os jogadores.
    /// </summary>
    public static RoomCertificate Load(RoomStore store)
    {
        using var key = RSA.Create(2048);
        if (store.LoadAll<string>(DocumentKind).FirstOrDefault() is { } saved)
            key.ImportPkcs8PrivateKey(Convert.FromBase64String(saved), out _);
        else
            store.Save(DocumentKind, "current", Convert.ToBase64String(key.ExportPkcs8PrivateKey()));

        var request = new CertificateRequest("CN=Madcast", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        using var temporary = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));

        // O TLS do Windows não usa chaves que só existem na memória; reimportar resolve.
        return new RoomCertificate(X509CertificateLoader.LoadPkcs12(temporary.Export(X509ContentType.Pkcs12), password: null));
    }

    public void Dispose() => Certificate.Dispose();
}
