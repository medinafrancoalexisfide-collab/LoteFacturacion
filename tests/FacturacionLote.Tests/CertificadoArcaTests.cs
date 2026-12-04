using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using FacturacionLote.Config;
using FacturacionLote.Infrastructure;

namespace FacturacionLote.Tests;

// Ficha: docs/features/crear-y-renovar-el-certificado-desde-la-app.md
// Sin red y sin certificados reales: "ArcaDePrueba" es una autoridad certificante creada en memoria
// que firma el pedido (CSR) como lo haría ARCA. Todo se guarda en una carpeta temporal (criterio 9).
public sealed class CertificadoArcaTests : IDisposable
{
    private const long CuitPrueba = 20123456786;   // CUIT inventado con dígito verificador correcto
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "FacturacionLoteTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, recursive: true);
    }

    private string Sub(string nombre) => Path.Combine(_carpeta, nombre);

    // Criterio 1: CSR válido con el formato que pide ARCA.
    [Fact]
    public void CrearPedido_GeneraUnCsrConElFormatoDeArca()
    {
        var pem = new CertificadoArca(Sub("homo")).CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote");

        Assert.StartsWith("-----BEGIN CERTIFICATE REQUEST-----", pem);
        // Cargarlo valida la firma del pedido (si estuviera mal firmado, lanza una excepción)
        var csr = CertificateRequest.LoadSigningRequestPem(pem, HashAlgorithmName.SHA256);
        var sujeto = csr.SubjectName.Name;
        Assert.Contains("C=AR", sujeto);
        Assert.Contains("O=Empresa de Prueba SA", sujeto);
        Assert.Contains("CN=facturacionlote", sujeto);
        Assert.Contains("SERIALNUMBER=CUIT 20123456786", sujeto);
        Assert.Equal(2048, csr.PublicKey.GetRSAPublicKey()!.KeySize);
        Assert.True(ContieneOidSha256ConRsa(pem), "el pedido debe firmarse con SHA-256");
    }

    // Criterio 2: la clave privada queda cifrada con DPAPI; ningún archivo la guarda en texto.
    [Fact]
    public void CrearPedido_GuardaLaClaveCifradaConDpapi()
    {
        new CertificadoArca(Sub("homo")).CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote");

        var archivos = Directory.GetFiles(Sub("homo"), "*", SearchOption.AllDirectories);
        Assert.NotEmpty(archivos);
        foreach (var archivo in archivos)
        {
            var bytes = File.ReadAllBytes(archivo);
            Assert.DoesNotContain("PRIVATE KEY", Encoding.ASCII.GetString(bytes));
        }

        var clave = archivos.Single(a => Path.GetFileName(a).StartsWith("clave", StringComparison.Ordinal));
        var descifrada = Secretos.DesprotegerBytes(File.ReadAllBytes(clave));   // solo funciona si se cifró con DPAPI
        using var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(descifrada, out _);
        Assert.Equal(2048, rsa.KeySize);
    }

    // Criterio 3: importar el .crt (PEM o DER) deja un certificado con clave que firma el pedido de login.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Importar_ElCertificadoDeArca_PermiteFirmarElLogin(bool comoPem)
    {
        using var arca = new ArcaDePrueba();
        var certificado = new CertificadoArca(Sub("homo"));
        var emitido = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));

        certificado.Importar(comoPem ? Encoding.ASCII.GetBytes(emitido.ExportCertificatePem()) : emitido.RawData, CuitPrueba);

        using var enUso = certificado.Cargar();
        Assert.NotNull(enUso);
        Assert.True(enUso!.HasPrivateKey);
        Assert.Equal(emitido.Thumbprint, enUso.Thumbprint);

        var cms = new SignedCms();
        cms.Decode(Convert.FromBase64String(ArcaClient.FirmarCms("<loginTicketRequest/>", enUso)));
        cms.CheckSignature(verifySignatureOnly: true);   // lanza si la firma no es válida
        Assert.Equal("<loginTicketRequest/>", Encoding.UTF8.GetString(cms.ContentInfo.Content));
    }

    // Criterio 4: un .crt que no corresponde a la clave pendiente da error y no toca el certificado en uso.
    [Fact]
    public void Importar_UnCertificadoDeOtraClave_FallaYNoTocaElQueEstaEnUso()
    {
        using var arca = new ArcaDePrueba();
        var certificado = new CertificadoArca(Sub("homo"));
        var primero = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));
        certificado.Importar(primero.RawData, CuitPrueba);
        certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote");   // pedido nuevo pendiente

        var deOtraClave = arca.Firmar(new CertificadoArca(Sub("otra")).CrearPedido(CuitPrueba, "Empresa de Prueba SA", "otra"));

        var ex = Assert.Throws<InvalidOperationException>(() => certificado.Importar(deOtraClave.RawData, CuitPrueba));
        Assert.Contains("no corresponde", ex.Message);
        using var enUso = certificado.Cargar();
        Assert.Equal(primero.Thumbprint, enUso!.Thumbprint);
    }

    // Criterio 4 (CUIT): un certificado emitido para otro CUIT da error.
    [Fact]
    public void Importar_UnCertificadoDeOtroCuit_Falla()
    {
        using var arca = new ArcaDePrueba();
        var certificado = new CertificadoArca(Sub("homo"));
        var emitido = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));

        var ex = Assert.Throws<InvalidOperationException>(() => certificado.Importar(emitido.RawData, 30712345671));

        Assert.Contains("CUIT", ex.Message);
        Assert.Null(certificado.Cargar());
    }

    // Criterio 4 (sin pedido): importar sin haber creado un pedido en esta PC da un error claro.
    [Fact]
    public void Importar_SinPedidoPendiente_Falla()
    {
        using var arca = new ArcaDePrueba();
        var ajeno = arca.Firmar(new CertificadoArca(Sub("otra")).CrearPedido(CuitPrueba, "Empresa de Prueba SA", "otra"));

        Assert.Throws<InvalidOperationException>(() => new CertificadoArca(Sub("homo")).Importar(ajeno.RawData, CuitPrueba));
    }

    // Criterio 5: al renovar, el certificado en uso sigue firmando hasta que se importa el nuevo.
    [Fact]
    public void Renovar_ElCertificadoAnteriorSigueHastaImportarElNuevo()
    {
        using var arca = new ArcaDePrueba();
        var certificado = new CertificadoArca(Sub("homo"));
        var viejo = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));
        certificado.Importar(viejo.RawData, CuitPrueba);

        var nuevo = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));
        using (var mientras = certificado.Cargar())
            Assert.Equal(viejo.Thumbprint, mientras!.Thumbprint);

        certificado.Importar(nuevo.RawData, CuitPrueba);
        using var despues = certificado.Cargar();
        Assert.Equal(nuevo.Thumbprint, despues!.Thumbprint);
        Assert.True(despues.HasPrivateKey);
    }

    // Criterio 6: los certificados de homologación y producción viven separados.
    [Fact]
    public void Ambientes_TienenCarpetasDistintasYNoSePisan()
    {
        Assert.NotEqual(AppPaths.CertificadosDir("HOMOLOGACION"), AppPaths.CertificadosDir("PRODUCCION"));

        using var arca = new ArcaDePrueba();
        var homo = new CertificadoArca(Sub("HOMOLOGACION"));
        var prod = new CertificadoArca(Sub("PRODUCCION"));
        homo.Importar(arca.Firmar(homo.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "homo")).RawData, CuitPrueba);

        Assert.NotNull(homo.Cargar());
        Assert.Null(prod.Cargar());
    }

    // Criterio 7: aviso de vencimiento.
    [Theory]
    [InlineData("2027-06-30", "2026-12-04", NivelAviso.Normal, "Certificado: vence el 30/06/2027")]
    [InlineData("2027-01-03", "2026-12-04", NivelAviso.PorVencer, "Certificado: vence en 30 días (03/01/2027)")]
    [InlineData("2026-12-05", "2026-12-04", NivelAviso.PorVencer, "Certificado: vence en 1 día (05/12/2026)")]
    [InlineData("2026-12-04", "2026-12-04", NivelAviso.PorVencer, "Certificado: vence hoy (04/12/2026)")]
    [InlineData("2026-12-03", "2026-12-04", NivelAviso.Vencido, "Certificado VENCIDO el 03/12/2026")]
    public void Estado_AvisaSegunLosDiasQueFaltan(string vence, string hoy, NivelAviso nivel, string texto)
    {
        var estado = CertificadoArca.Estado(DateOnly.Parse(vence), DateOnly.Parse(hoy));

        Assert.Equal(nivel, estado.Nivel);
        Assert.Equal(texto, estado.Texto);
    }

    [Fact]
    public void Estado_SinCertificado()
    {
        var estado = CertificadoArca.Estado(null, new DateOnly(2026, 12, 4));

        Assert.Equal(NivelAviso.SinCertificado, estado.Nivel);
        Assert.Equal("Sin certificado", estado.Texto);
    }

    // Criterio 8: un .pfx configurado como hoy se sigue usando si no hay certificado creado desde la app;
    // si lo hay, manda el de la app.
    [Fact]
    public void Compatibilidad_ElPfxDeHoySigueFuncionando_YElDeLaAppTienePrioridad()
    {
        Directory.CreateDirectory(_carpeta);
        var rutaPfx = Path.Combine(_carpeta, "viejo.pfx");
        using (var rsa = RSA.Create(2048))
        {
            var req = new CertificateRequest("CN=pfx de prueba", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var autofirmado = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
            File.WriteAllBytes(rutaPfx, autofirmado.Export(X509ContentType.Pfx, "clave-de-prueba"));
        }
        var ajustes = new AppSettings { RutaCertificado = rutaPfx, CertPassword = "clave-de-prueba" };

        using (var desdePfx = ArcaClient.CargarCertificado(ajustes, Sub("homo")))
        {
            Assert.Equal("CN=pfx de prueba", desdePfx.Subject);
            Assert.True(desdePfx.HasPrivateKey);
        }

        using var arca = new ArcaDePrueba();
        var certificado = new CertificadoArca(Sub("homo"));
        var emitido = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));
        certificado.Importar(emitido.RawData, CuitPrueba);

        using var desdeApp = ArcaClient.CargarCertificado(ajustes, Sub("homo"));
        Assert.Equal(emitido.Thumbprint, desdeApp.Thumbprint);
    }

    [Fact]
    public void SinNingunCertificado_ElErrorLoExplica()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ArcaClient.CargarCertificado(new AppSettings(), Sub("homo")));

        Assert.Contains("certificado", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------
    //  Ayudas
    // ------------------------------------------------------------------

    // OID de "sha256WithRSAEncryption" (1.2.840.113549.1.1.11) codificado en DER
    private static readonly byte[] OidSha256ConRsa = { 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x0B };

    private static bool ContieneOidSha256ConRsa(string pem)
    {
        var der = Convert.FromBase64String(string.Concat(pem.Split('\n')
            .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("-----", StringComparison.Ordinal))));
        return der.AsSpan().IndexOf(OidSha256ConRsa) >= 0;
    }
}

/// <summary>Autoridad certificante de prueba: firma pedidos (CSR) como lo haría ARCA, todo en memoria.</summary>
internal sealed class ArcaDePrueba : IDisposable
{
    private readonly RSA _clave = RSA.Create(2048);
    private readonly X509Certificate2 _raiz;
    private long _serie = 1;

    public ArcaDePrueba()
    {
        var req = new CertificateRequest("CN=Autoridad de prueba, O=Pruebas, C=AR", _clave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        _raiz = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5));
    }

    public X509Certificate2 Firmar(string csrPem)
    {
        var csr = CertificateRequest.LoadSigningRequestPem(csrPem, HashAlgorithmName.SHA256,
            CertificateRequestLoadOptions.UnsafeLoadCertificateExtensions, RSASignaturePadding.Pkcs1);
        var serie = BitConverter.GetBytes(_serie++);
        return csr.Create(_raiz, DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(2), serie);
    }

    public void Dispose()
    {
        _raiz.Dispose();
        _clave.Dispose();
    }
}
