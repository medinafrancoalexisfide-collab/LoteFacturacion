using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace FacturacionLote.Infrastructure;

/// <summary>Dónde están los datos que entran en la copia. La app usa AppPaths.RutasDeLaApp; las pruebas, carpetas temporales.</summary>
public sealed record RutasDatos(string Db, string Settings, string Facturas);

/// <summary>
/// Copias de seguridad de la base, la configuración y los PDF, en un .zip por copia.
/// La base se copia con la copia en caliente de SQLite (segura aunque la app la esté usando).
/// Las contraseñas viajan cifradas con DPAPI dentro de settings.json: en otra PC no se pueden leer y se vuelven a cargar.
/// Ficha: docs/features/copias-de-seguridad.md
/// </summary>
public static partial class CopiaSeguridad
{
    public const int CopiasAConservar = 30;

    private const string EntradaDb = "datos.db";
    private const string EntradaSettings = "settings.json";
    private const string PrefijoFacturas = "Facturas/";

    [GeneratedRegex(@"^copia-\d{8}-\d{6}\.zip$")]
    private static partial Regex PatronCopia();

    /// <summary>Crea la copia en la carpeta destino y devuelve la ruta del .zip. Después borra las más viejas.</summary>
    public static string Crear(RutasDatos rutas, string carpetaDestino, DateTime ahora)
    {
        var zip = CrearZip(rutas, carpetaDestino, $"copia-{Sello(ahora)}.zip");
        Podar(carpetaDestino, CopiasAConservar);
        return zip;
    }

    /// <summary>Deja sólo las <paramref name="conservar"/> copias más nuevas. No toca otros archivos.</summary>
    public static void Podar(string carpetaDestino, int conservar)
    {
        if (!Directory.Exists(carpetaDestino)) return;
        var sobrantes = new DirectoryInfo(carpetaDestino).GetFiles("copia-*.zip")
            .Where(f => PatronCopia().IsMatch(f.Name))
            .OrderByDescending(f => f.Name, StringComparer.Ordinal)   // el nombre lleva la fecha: ordenar por nombre = por fecha
            .Skip(conservar);
        foreach (var f in sobrantes) f.Delete();
    }

    /// <summary>
    /// Restaura una copia. Antes guarda el estado actual en "antes-de-restaurar-….zip" (en la carpeta destino).
    /// Lanza InvalidOperationException, sin cambiar nada, si la copia no es válida.
    /// </summary>
    public static void Restaurar(string zip, RutasDatos rutas, string carpetaDestino, DateTime ahora)
    {
        var temporal = Path.Combine(Path.GetTempPath(), $"FacturacionLote-restaurar-{Guid.NewGuid():N}");
        try
        {
            // 1) Revisar y extraer la copia en una carpeta temporal (todavía no se toca nada de la app)
            ExtraerValidando(zip, temporal);
            var dbCopia = Path.Combine(temporal, EntradaDb);
            ValidarBase(dbCopia);

            // 2) Guardar el estado actual, para poder deshacer
            CrearZip(rutas, carpetaDestino, $"antes-de-restaurar-{Sello(ahora)}.zip");

            // 3) Reemplazar: base (copia en caliente), configuración y PDF
            CopiarBase(dbCopia, rutas.Db);

            var settingsCopia = Path.Combine(temporal, EntradaSettings);
            if (File.Exists(settingsCopia))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(rutas.Settings)!);
                File.Copy(settingsCopia, rutas.Settings, overwrite: true);
            }

            var facturasCopia = Path.Combine(temporal, "Facturas");
            if (Directory.Exists(facturasCopia))
                foreach (var archivo in Directory.EnumerateFiles(facturasCopia, "*", SearchOption.AllDirectories))
                {
                    var destino = Path.Combine(rutas.Facturas, Path.GetRelativePath(facturasCopia, archivo));
                    Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
                    File.Copy(archivo, destino, overwrite: true);
                }
        }
        finally
        {
            if (Directory.Exists(temporal)) Directory.Delete(temporal, recursive: true);
        }
    }

    // ------------------------------------------------------------------
    //  Internos
    // ------------------------------------------------------------------

    private static string Sello(DateTime t) => t.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    private static string CrearZip(RutasDatos rutas, string carpetaDestino, string nombre)
    {
        Directory.CreateDirectory(carpetaDestino);
        var destino = Path.Combine(carpetaDestino, nombre);
        var zipTemporal = destino + ".tmp";
        var dbTemporal = Path.Combine(Path.GetTempPath(), $"FacturacionLote-copia-{Guid.NewGuid():N}.db");
        try
        {
            CopiarBase(rutas.Db, dbTemporal);
            using (var zip = ZipFile.Open(zipTemporal, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(dbTemporal, EntradaDb);
                if (File.Exists(rutas.Settings)) zip.CreateEntryFromFile(rutas.Settings, EntradaSettings);
                if (Directory.Exists(rutas.Facturas))
                    foreach (var archivo in Directory.EnumerateFiles(rutas.Facturas, "*", SearchOption.AllDirectories))
                        zip.CreateEntryFromFile(archivo, PrefijoFacturas + Path.GetRelativePath(rutas.Facturas, archivo).Replace('\\', '/'));
            }
            File.Move(zipTemporal, destino, overwrite: true);   // no queda una copia a medias con el nombre final
            return destino;
        }
        finally
        {
            if (File.Exists(dbTemporal)) File.Delete(dbTemporal);
            if (File.Exists(zipTemporal)) File.Delete(zipTemporal);
        }
    }

    /// <summary>Copia en caliente de SQLite: consistente aunque otra conexión esté usando la base.</summary>
    private static void CopiarBase(string origen, string destino)
    {
        using var o = Abrir(origen);
        using var d = Abrir(destino);
        o.BackupDatabase(d);
    }

    // Sin pool de conexiones: así el archivo queda libre al terminar (se puede borrar o reemplazar)
    private static SqliteConnection Abrir(string ruta)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = ruta, Pooling = false }.ToString());
        c.Open();
        return c;
    }

    /// <summary>Extrae sólo datos.db, settings.json y Facturas/…; cualquier ruta que salga de la carpeta invalida la copia.</summary>
    private static void ExtraerValidando(string zip, string carpeta)
    {
        ZipArchive archivo;
        try
        {
            archivo = ZipFile.OpenRead(zip);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("El archivo elegido no es una copia de seguridad válida (no se pudo abrir el .zip). No se cambió nada.", ex);
        }

        using (archivo)
        {
            if (archivo.GetEntry(EntradaDb) is null)
                throw new InvalidOperationException("La copia no tiene la base de datos (datos.db). No se cambió nada.");

            var raiz = Path.GetFullPath(carpeta) + Path.DirectorySeparatorChar;
            foreach (var entrada in archivo.Entries)
            {
                var nombre = entrada.FullName.Replace('\\', '/');
                if (nombre.EndsWith('/')) continue;   // carpeta

                var permitida = nombre == EntradaDb || nombre == EntradaSettings || nombre.StartsWith(PrefijoFacturas, StringComparison.Ordinal);
                var destino = Path.GetFullPath(Path.Combine(carpeta, nombre));
                if (!permitida || Path.IsPathRooted(nombre) || !destino.StartsWith(raiz, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"La copia tiene un archivo con una ruta no válida ({nombre}). No se cambió nada.");

                Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
                entrada.ExtractToFile(destino, overwrite: true);
            }
        }
    }

    /// <summary>La base tiene que ser de esta app: se controla que tenga sus tablas principales.</summary>
    private static void ValidarBase(string ruta)
    {
        try
        {
            using var c = Abrir(ruta);
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Factura', 'Lote', 'ClienteConfig');";
            if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) != 3)
                throw new InvalidOperationException("La base de la copia no es de esta aplicación. No se cambió nada.");
        }
        catch (SqliteException ex)
        {
            throw new InvalidOperationException("La base de la copia está dañada. No se cambió nada.", ex);
        }
    }
}
