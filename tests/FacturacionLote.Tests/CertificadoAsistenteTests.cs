using System.Text;
using FacturacionLote.Infrastructure;

namespace FacturacionLote.Tests;

// Ficha: docs/features/crear-y-renovar-el-certificado-desde-la-app.md, ampliación "en pocos clics" (criterios 11 a 14).
// La carpeta "descargas" es temporal: nunca se toca la carpeta Descargas real.
public sealed class CertificadoAsistenteTests : IDisposable
{
    private const long CuitPrueba = 20123456786;   // CUIT inventado con dígito verificador correcto
    private const long OtroCuit = 30712345671;
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), "FacturacionLoteTests", Guid.NewGuid().ToString("N"));

    public CertificadoAsistenteTests() => Directory.CreateDirectory(Descargas);

    public void Dispose()
    {
        if (Directory.Exists(_raiz)) Directory.Delete(_raiz, recursive: true);
    }

    private string Descargas => Path.Combine(_raiz, "descargas");
    private string Sub(string nombre) => Path.Combine(_raiz, nombre);

    private string Guardar(string nombre, byte[] contenido, DateTime? modificado = null)
    {
        var ruta = Path.Combine(Descargas, nombre);
        File.WriteAllBytes(ruta, contenido);
        File.SetLastWriteTimeUtc(ruta, modificado ?? DateTime.UtcNow);
        return ruta;
    }

    private static byte[] Pem(System.Security.Cryptography.X509Certificates.X509Certificate2 c) =>
        Encoding.ASCII.GetBytes(c.ExportCertificatePem());

    // Criterio 11: entre varios archivos, encuentra el que corresponde (PEM o DER) e ignora el resto.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Buscar_EncuentraElCertificadoQueCorrespondeAlPedido(bool comoPem)
    {
        using var arca = new ArcaDePrueba();
        var certificado = new CertificadoArca(Sub("homo"));
        var emitido = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));
        var deOtraClave = arca.Firmar(new CertificadoArca(Sub("otra")).CrearPedido(CuitPrueba, "Empresa de Prueba SA", "otra"));

        var hace1Hora = DateTime.UtcNow.AddHours(-1);
        var correcto = Guardar(comoPem ? "facturacionlote.crt" : "facturacionlote.cer", comoPem ? Pem(emitido) : emitido.RawData, hace1Hora);
        // Más nuevos que el correcto: si no se ignoraran, la búsqueda los elegiría
        Guardar("otra.crt", Pem(deOtraClave));
        Guardar("danado.crt", Encoding.ASCII.GetBytes("esto no es un certificado"));
        Guardar("copia.txt", Pem(emitido));

        Assert.Equal(correcto, certificado.BuscarEnCarpeta(Descargas, CuitPrueba));
    }

    // Criterio 11: si hay dos que corresponden, devuelve el más nuevo.
    [Fact]
    public void Buscar_ConDosQueCorresponden_DevuelveElMasNuevo()
    {
        using var arca = new ArcaDePrueba();
        var certificado = new CertificadoArca(Sub("homo"));
        var emitido = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));

        Guardar("viejo.crt", Pem(emitido), DateTime.UtcNow.AddDays(-2));
        var nuevo = Guardar("nuevo.pem", Pem(emitido), DateTime.UtcNow.AddMinutes(-5));
        Guardar("medio.cer", emitido.RawData, DateTime.UtcNow.AddDays(-1));

        Assert.Equal(nuevo, certificado.BuscarEnCarpeta(Descargas, CuitPrueba));
    }

    // Criterio 11: lo que no sirve no se devuelve (cada caso, solo en la carpeta).
    [Theory]
    [InlineData("otraClave")]
    [InlineData("otroCuit")]
    [InlineData("danado")]
    [InlineData("grande")]
    [InlineData("extension")]
    public void Buscar_IgnoraLoQueNoSirve(string caso)
    {
        using var arca = new ArcaDePrueba();
        var certificado = new CertificadoArca(Sub("homo"));
        var emitido = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));
        var cuitBuscado = CuitPrueba;

        switch (caso)
        {
            case "otraClave":
                Guardar("otra.crt", Pem(arca.Firmar(new CertificadoArca(Sub("otra")).CrearPedido(CuitPrueba, "Empresa de Prueba SA", "otra"))));
                break;
            case "otroCuit":
                Guardar("facturacionlote.crt", Pem(emitido));
                cuitBuscado = OtroCuit;
                break;
            case "danado":
                Guardar("danado.crt", [0x30, 0x82, 0x01]);
                break;
            case "grande":
                // Un PEM válido con relleno al final: es el certificado correcto, pero pesa más del máximo
                var relleno = new string(' ', CertificadoArca.TamanoMaximoCertificado);
                Guardar("grande.crt", Encoding.ASCII.GetBytes(emitido.ExportCertificatePem() + relleno));
                break;
            case "extension":
                Guardar("facturacionlote.zip", Pem(emitido));
                break;
        }

        Assert.Null(certificado.BuscarEnCarpeta(Descargas, cuitBuscado));
    }

    // Criterio 11: sin pedido pendiente (o sin carpeta) no hay nada que buscar.
    [Fact]
    public void Buscar_SinPedidoPendienteOSinCarpeta_DevuelveNull()
    {
        using var arca = new ArcaDePrueba();
        var ajeno = arca.Firmar(new CertificadoArca(Sub("otra")).CrearPedido(CuitPrueba, "Empresa de Prueba SA", "otra"));
        Guardar("otra.crt", Pem(ajeno));

        Assert.Null(new CertificadoArca(Sub("homo")).BuscarEnCarpeta(Descargas, CuitPrueba));
        Assert.Null(new CertificadoArca(Sub("otra")).BuscarEnCarpeta(Sub("no-existe"), CuitPrueba));
    }

    // Criterio 12: buscar sólo devuelve la ruta; no toca el certificado en uso ni el pedido pendiente.
    [Fact]
    public void Buscar_NoImportaNiModificaNada()
    {
        using var arca = new ArcaDePrueba();
        var certificado = new CertificadoArca(Sub("homo"));
        var enUso = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));
        certificado.Importar(enUso.RawData, CuitPrueba);
        var nuevo = arca.Firmar(certificado.CrearPedido(CuitPrueba, "Empresa de Prueba SA", "facturacionlote"));
        Guardar("nuevo.crt", Pem(nuevo));

        var antes = Directory.GetFiles(Sub("homo")).ToDictionary(f => f, File.ReadAllBytes);

        Assert.NotNull(certificado.BuscarEnCarpeta(Descargas, CuitPrueba));

        Assert.True(certificado.HayPedidoPendiente);
        using (var cargado = certificado.Cargar())
            Assert.Equal(enUso.Thumbprint, cargado!.Thumbprint);
        var despues = Directory.GetFiles(Sub("homo"));
        Assert.Equal(antes.Keys.Order(), despues.Order());
        foreach (var archivo in despues)
            Assert.Equal(antes[archivo], File.ReadAllBytes(archivo));
    }

    // Criterio 13: la página de ARCA es https, de un dominio oficial y distinta por ambiente.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PaginaArca_EsHttpsDeUnDominioOficial(bool produccion)
    {
        var uri = new Uri(CertificadoArca.PaginaArca(produccion));

        Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
        Assert.True(uri.Host.EndsWith(".afip.gob.ar", StringComparison.OrdinalIgnoreCase)
                 || uri.Host.EndsWith(".arca.gob.ar", StringComparison.OrdinalIgnoreCase), uri.Host);
    }

    // ARCA no respeta el enlace directo a un servicio: después del login vuelve al inicio (visto en la prueba real,
    // 2026-12-08). Por eso los dos ambientes abren el ingreso con clave fiscal, y el servicio se busca desde el inicio.
    [Fact]
    public void PaginaArca_AbreElIngresoConClaveFiscalEnLosDosAmbientes()
    {
        Assert.Equal(CertificadoArca.PaginaArca(false), CertificadoArca.PaginaArca(true));
        Assert.Contains("login", CertificadoArca.PaginaArca(false), StringComparison.OrdinalIgnoreCase);
    }

    // Criterio 14: sin pedido arranca en el paso 1; con pedido pendiente, en el 3 (importar).
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public void PasoInicialAsistente_DependeDelPedidoPendiente(bool hayPedido, int pasoEsperado) =>
        Assert.Equal(pasoEsperado, CertificadoArca.PasoInicialAsistente(hayPedido));
}
