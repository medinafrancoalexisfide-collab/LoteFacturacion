using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using FacturacionLote.Config;
using FacturacionLote.Domain;

namespace FacturacionLote.Infrastructure;

/// <summary>Qué tan cerca está el vencimiento del certificado (para el aviso de la pantalla principal).</summary>
public enum NivelAviso { Normal, PorVencer, Vencido, SinCertificado }

/// <summary>Aviso de vencimiento: nivel y texto para mostrar.</summary>
public sealed record EstadoCertificado(NivelAviso Nivel, string Texto);

/// <summary>
/// Certificado de ARCA de UN ambiente, creado e importado desde la app, sin OpenSSL.
/// 1) CrearPedido: genera la clave (RSA 2048) y el pedido (CSR) que se sube en ARCA.
/// 2) Importar: junta el certificado que devuelve ARCA con esa clave y lo deja en uso.
/// La clave privada nunca se guarda en texto: siempre cifrada con DPAPI (mismo usuario de Windows, misma PC).
/// Al renovar, el certificado en uso sigue funcionando hasta que se importa el nuevo.
/// </summary>
public sealed class CertificadoArca
{
    /// <summary>Clave del último pedido, esperando el certificado de ARCA (cifrada con DPAPI).</summary>
    private const string ArchivoPendiente = "clave_pendiente.dat";
    /// <summary>Certificado en uso + su clave, en un solo archivo cifrado (así nunca quedan desparejos).</summary>
    private const string ArchivoEnUso = "certificado.dat";

    /// <summary>Días antes del vencimiento en que el aviso pasa a "por vencer".</summary>
    public const int DiasDeAviso = 30;

    private readonly string _carpeta;

    /// <param name="carpeta">Carpeta del ambiente (en la app: AppPaths.CertificadosDir). Las pruebas usan una temporal.</param>
    public CertificadoArca(string carpeta) => _carpeta = carpeta;

    private string RutaPendiente => Path.Combine(_carpeta, ArchivoPendiente);
    private string RutaEnUso => Path.Combine(_carpeta, ArchivoEnUso);

    /// <summary>true si hay un certificado importado en esa carpeta.</summary>
    public static bool Existe(string carpeta) => File.Exists(Path.Combine(carpeta, ArchivoEnUso));

    /// <summary>true si hay un pedido creado que todavía espera el certificado de ARCA.</summary>
    public bool HayPedidoPendiente => File.Exists(RutaPendiente);

    /// <summary>
    /// Genera una clave nueva y devuelve el pedido (CSR, en texto PEM) para subir en ARCA.
    /// Formato que pide ARCA: C=AR, O=razón social, CN=alias, serialNumber="CUIT nnnnnnnnnnn"; RSA 2048 y SHA-256.
    /// Si ya había un pedido pendiente, lo reemplaza. El certificado en uso no se toca.
    /// </summary>
    public string CrearPedido(long cuit, string razonSocial, string alias)
    {
        var cuitTexto = Cuit.Validar(cuit.ToString(CultureInfo.InvariantCulture))
            ?? throw new InvalidOperationException("El CUIT del emisor no es válido. Revisalo en Configuración.");
        if (string.IsNullOrWhiteSpace(razonSocial))
            throw new InvalidOperationException("Falta la razón social del emisor.");
        if (string.IsNullOrWhiteSpace(alias))
            throw new InvalidOperationException("Falta el nombre (alias) del certificado.");

        var sujeto = new X500DistinguishedNameBuilder();
        sujeto.AddCountryOrRegion("AR");
        sujeto.AddOrganizationName(razonSocial.Trim());
        sujeto.AddCommonName(alias.Trim());
        sujeto.Add("2.5.4.5", $"CUIT {cuitTexto}", UniversalTagNumber.PrintableString);   // 2.5.4.5 = serialNumber

        using var rsa = RSA.Create(2048);
        var pedido = new CertificateRequest(sujeto.Build(), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var csr = pedido.CreateSigningRequestPem();

        var clave = rsa.ExportPkcs8PrivateKey();
        try
        {
            GuardarCifrado(RutaPendiente, clave);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clave);   // no dejar la clave en memoria más de lo necesario
        }
        return csr;
    }

    /// <summary>
    /// Importa el certificado que entregó ARCA (.crt/.cer, en PEM o DER) y lo deja en uso junto con la clave del pedido.
    /// Falla (sin tocar el certificado en uso) si no hay pedido, si no corresponde a esa clave o si es de otro CUIT.
    /// </summary>
    public void Importar(byte[] certificadoDeArca, long cuitEsperado)
    {
        using var cert = LeerCertificado(certificadoDeArca);

        var cuitDelCertificado = CuitDelSujeto(cert);
        if (cuitDelCertificado != null && cuitDelCertificado != cuitEsperado.ToString(CultureInfo.InvariantCulture))
            throw new InvalidOperationException(
                $"El certificado es para otro CUIT ({cuitDelCertificado}); en Configuración figura {cuitEsperado}. No se importó.");

        if (!HayPedidoPendiente)
            throw new InvalidOperationException(
                "No hay un pedido de certificado pendiente en esta PC para este ambiente. " +
                "Primero usá \"Crear pedido de certificado\" y subí ese pedido en ARCA.");

        var clave = Secretos.DesprotegerBytes(File.ReadAllBytes(RutaPendiente));
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(clave, out _);
            using var publica = cert.GetRSAPublicKey()
                ?? throw new InvalidOperationException("El certificado no tiene una clave RSA. No se importó.");
            if (!publica.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(rsa.ExportSubjectPublicKeyInfo()))
                throw new InvalidOperationException(
                    "El certificado no corresponde al último pedido creado en esta PC (la clave no coincide). " +
                    "Revisá que sea el que descargaste para ese pedido y para este ambiente. No se importó.");

            // Certificado + clave en un solo archivo cifrado; recién después se borra el pedido pendiente
            var paquete = Empaquetar(cert.RawData, clave);
            try
            {
                GuardarCifrado(RutaEnUso, paquete);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(paquete);
            }
            File.Delete(RutaPendiente);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clave);
        }
    }

    /// <summary>El certificado en uso con su clave, listo para firmar; null si todavía no se importó ninguno.</summary>
    public X509Certificate2? Cargar()
    {
        if (!File.Exists(RutaEnUso)) return null;

        var paquete = Secretos.DesprotegerBytes(File.ReadAllBytes(RutaEnUso));
        try
        {
            var (der, clave) = Desempaquetar(paquete);
            try
            {
                using var publico = X509CertificateLoader.LoadCertificate(der);
                using var rsa = RSA.Create();
                rsa.ImportPkcs8PrivateKey(clave, out _);
                return publico.CopyWithPrivateKey(rsa);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clave);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(paquete);
        }
    }

    /// <summary>Tamaño máximo de un archivo de certificado que se revisa al buscar en Descargas (uno real pesa ~2 KB).</summary>
    public const int TamanoMaximoCertificado = 64 * 1024;

    /// <summary>
    /// Busca en una carpeta (en la app: Descargas) el certificado que corresponde al pedido pendiente y al CUIT.
    /// Devuelve la ruta del más nuevo, o null. Sólo lee: no importa ni modifica nada.
    /// </summary>
    public string? BuscarEnCarpeta(string carpeta, long cuitEsperado)
    {
        if (!HayPedidoPendiente || !Directory.Exists(carpeta)) return null;

        var clavePublica = ClavePublicaPendiente();
        var cuitTexto = cuitEsperado.ToString(CultureInfo.InvariantCulture);

        var candidatos = new DirectoryInfo(carpeta).EnumerateFiles()
            .Where(f => ExtensionesCertificado.Contains(f.Extension) && f.Length <= TamanoMaximoCertificado)
            .OrderByDescending(f => f.LastWriteTimeUtc);

        foreach (var archivo in candidatos)
        {
            try
            {
                using var cert = LeerCertificado(File.ReadAllBytes(archivo.FullName));
                var cuit = CuitDelSujeto(cert);
                if (cuit != null && cuit != cuitTexto) continue;
                using var publica = cert.GetRSAPublicKey();
                if (publica != null && publica.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(clavePublica))
                    return archivo.FullName;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or CryptographicException)
            {
                // Archivo dañado, en uso o sin permiso: no es el que buscamos, se sigue con el próximo
            }
        }
        return null;
    }

    private static readonly HashSet<string> ExtensionesCertificado = new(StringComparer.OrdinalIgnoreCase) { ".crt", ".cer", ".pem" };

    // Páginas de ARCA para el navegador (no son servicios que llame la app).
    // WSASS abre directo si ya hay sesión iniciada en ARCA; si no, ARCA pide la clave fiscal y deja en el inicio.
    private const string PaginaWsassHomologacion = "https://wsass-homo.afip.gob.ar/wsass/portal/main.aspx";
    private const string PaginaIngreso = "https://auth.afip.gob.ar/contribuyente_/login.xhtml";

    /// <summary>Página de ARCA que abre el asistente: WSASS en homologación, ingreso con clave fiscal en producción.</summary>
    public static string PaginaArca(bool produccion) => produccion ? PaginaIngreso : PaginaWsassHomologacion;

    /// <summary>Paso en el que arranca el asistente: 1 (crear pedido) o 3 (importar), si ya hay un pedido esperando.</summary>
    public static int PasoInicialAsistente(bool hayPedidoPendiente) => hayPedidoPendiente ? 3 : 1;

    /// <summary>La clave pública (SubjectPublicKeyInfo) del pedido pendiente. La privada se descifra y se borra enseguida.</summary>
    private byte[] ClavePublicaPendiente()
    {
        var clave = Secretos.DesprotegerBytes(File.ReadAllBytes(RutaPendiente));
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(clave, out _);
            return rsa.ExportSubjectPublicKeyInfo();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clave);
        }
    }

    /// <summary>Texto y nivel del aviso de vencimiento.</summary>
    public static EstadoCertificado Estado(DateOnly? vence, DateOnly hoy)
    {
        if (vence is null) return new EstadoCertificado(NivelAviso.SinCertificado, "Sin certificado");

        var fecha = vence.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var dias = vence.Value.DayNumber - hoy.DayNumber;

        if (dias < 0) return new EstadoCertificado(NivelAviso.Vencido, $"Certificado VENCIDO el {fecha}");
        if (dias == 0) return new EstadoCertificado(NivelAviso.PorVencer, $"Certificado: vence hoy ({fecha})");
        if (dias <= DiasDeAviso)
            return new EstadoCertificado(NivelAviso.PorVencer, $"Certificado: vence en {dias} {(dias == 1 ? "día" : "días")} ({fecha})");
        return new EstadoCertificado(NivelAviso.Normal, $"Certificado: vence el {fecha}");
    }

    // ------------------------------------------------------------------
    //  Internos
    // ------------------------------------------------------------------

    /// <summary>Acepta el certificado en texto PEM (-----BEGIN CERTIFICATE-----) o en binario DER.</summary>
    private static X509Certificate2 LeerCertificado(byte[] contenido)
    {
        try
        {
            var texto = Encoding.ASCII.GetString(contenido);
            if (texto.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal))
            {
                var pem = PemEncoding.Find(texto);
                return X509CertificateLoader.LoadCertificate(Convert.FromBase64String(texto[pem.Base64Data]));
            }
            return X509CertificateLoader.LoadCertificate(contenido);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            throw new InvalidOperationException("El archivo elegido no es un certificado válido (.crt, .cer o .pem). No se importó.", ex);
        }
    }

    /// <summary>Los 11 dígitos del "serialNumber=CUIT ..." del sujeto, o null si el certificado no lo trae.</summary>
    private static string? CuitDelSujeto(X509Certificate2 cert)
    {
        foreach (var rdn in cert.SubjectName.EnumerateRelativeDistinguishedNames())
        {
            if (rdn.GetSingleElementType().Value != "2.5.4.5") continue;
            var digitos = new string((rdn.GetSingleElementValue() ?? "").Where(char.IsDigit).ToArray());
            return digitos.Length > 0 ? digitos : null;
        }
        return null;
    }

    /// <summary>Escribe cifrado con DPAPI, primero en un temporal y después lo reemplaza (no queda un archivo a medias).</summary>
    private static void GuardarCifrado(string ruta, byte[] datos)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        var temporal = ruta + ".tmp";
        File.WriteAllBytes(temporal, Secretos.ProtegerBytes(datos));
        File.Move(temporal, ruta, overwrite: true);
    }

    // Formato del paquete: [largo del certificado: 4 bytes][certificado DER][clave PKCS#8]
    private static byte[] Empaquetar(byte[] der, byte[] clave)
    {
        var paquete = new byte[4 + der.Length + clave.Length];
        BitConverter.TryWriteBytes(paquete.AsSpan(0, 4), der.Length);
        der.CopyTo(paquete, 4);
        clave.CopyTo(paquete, 4 + der.Length);
        return paquete;
    }

    private static (byte[] Der, byte[] Clave) Desempaquetar(byte[] paquete)
    {
        var largo = BitConverter.ToInt32(paquete, 0);
        if (largo <= 0 || 4 + largo >= paquete.Length)
            throw new InvalidOperationException("El archivo del certificado está dañado. Volvé a crearlo e importarlo.");
        return (paquete.AsSpan(4, largo).ToArray(), paquete.AsSpan(4 + largo).ToArray());
    }
}
