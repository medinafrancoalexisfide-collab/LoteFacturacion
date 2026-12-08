using System.IO.Compression;
using FacturacionLote.Infrastructure;
using Microsoft.Data.Sqlite;

namespace FacturacionLote.Tests;

// Ficha: docs/features/copias-de-seguridad.md. Todo en carpetas temporales: nunca se toca la base real.
public sealed class CopiaSeguridadTests : IDisposable
{
    private static readonly DateTime Ahora = new(2026, 12, 8, 14, 30, 5);
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), "FacturacionLoteTests", Guid.NewGuid().ToString("N"));
    private readonly RutasDatos _rutas;
    private string Destino => Path.Combine(_raiz, "copias");

    public CopiaSeguridadTests()
    {
        _rutas = new RutasDatos(Path.Combine(_raiz, "datos", "datos.db"), Path.Combine(_raiz, "datos", "settings.json"), Path.Combine(_raiz, "facturas"));
        var db = new Database(_rutas.Db);
        db.GuardarCondIva("HOMOLOGACION", 10, 1);
        db.GuardarCondIva("PRODUCCION", 20, 5);
        File.WriteAllText(_rutas.Settings, "{\"CuitEmisor\": 20123456786}");
        Directory.CreateDirectory(Path.Combine(_rutas.Facturas, "HOMOLOGACION"));
        File.WriteAllBytes(Path.Combine(_rutas.Facturas, "HOMOLOGACION", "factura-1.pdf"), [1, 2, 3]);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_raiz)) Directory.Delete(_raiz, recursive: true);
    }

    // Criterio 1: el .zip tiene la base (con los datos), la configuración y los PDF.
    [Fact]
    public void Crear_GuardaBaseConfiguracionYPdf()
    {
        var zip = CopiaSeguridad.Crear(_rutas, Destino, Ahora);

        Assert.Equal(Path.Combine(Destino, "copia-20261208-143005.zip"), zip);
        using var archivo = ZipFile.OpenRead(zip);
        var nombres = archivo.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
        Assert.Contains("datos.db", nombres);
        Assert.Contains("settings.json", nombres);
        Assert.Contains("Facturas/HOMOLOGACION/factura-1.pdf", nombres);

        var extraida = Path.Combine(_raiz, "extraida.db");
        archivo.GetEntry("datos.db")!.ExtractToFile(extraida);
        var copia = new Database(extraida);
        Assert.Equal(1, copia.CondicionesIva("HOMOLOGACION")[10]);
        Assert.Equal(5, copia.CondicionesIva("PRODUCCION")[20]);
    }

    // Criterio 2: funciona con la base abierta (una conexión en uso durante la copia).
    [Fact]
    public void Crear_ConLaBaseAbierta_Funciona()
    {
        using var abierta = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rutas.Db }.ToString());
        abierta.Open();
        using var tx = abierta.BeginTransaction();   // una lectura/escritura en curso

        var zip = CopiaSeguridad.Crear(_rutas, Destino, Ahora);

        Assert.True(File.Exists(zip));
    }

    // Criterio 1: sin PDF ni configuración todavía (instalación nueva), igual se copia la base.
    [Fact]
    public void Crear_SinPdfNiConfiguracion_CopiaLaBase()
    {
        File.Delete(_rutas.Settings);
        Directory.Delete(_rutas.Facturas, recursive: true);

        using var archivo = ZipFile.OpenRead(CopiaSeguridad.Crear(_rutas, Destino, Ahora));

        Assert.Equal(["datos.db"], archivo.Entries.Select(e => e.FullName).ToArray());
    }

    // Criterio 3: sólo las últimas 30; los demás archivos de la carpeta no se tocan.
    [Fact]
    public void Podar_DejaLasUltimas30_YNoTocaOtrosArchivos()
    {
        Directory.CreateDirectory(Destino);
        for (var i = 0; i < 35; i++)
            File.WriteAllText(Path.Combine(Destino, $"copia-{Ahora.AddDays(-i):yyyyMMdd-HHmmss}.zip"), "x");
        File.WriteAllText(Path.Combine(Destino, "mis-notas.txt"), "no borrar");
        File.WriteAllText(Path.Combine(Destino, "antes-de-restaurar-20200101-000000.zip"), "no borrar");

        CopiaSeguridad.Podar(Destino, 30);

        var copias = Directory.GetFiles(Destino, "copia-*.zip").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(30, copias.Count);
        Assert.Equal($"copia-{Ahora.AddDays(-29):yyyyMMdd-HHmmss}.zip", copias.First());   // se borraron las 5 más viejas
        Assert.True(File.Exists(Path.Combine(Destino, "mis-notas.txt")));
        Assert.True(File.Exists(Path.Combine(Destino, "antes-de-restaurar-20200101-000000.zip")));
    }

    [Fact]
    public void Crear_PodaAutomaticamente()
    {
        Directory.CreateDirectory(Destino);
        for (var i = 1; i <= 30; i++)
            File.WriteAllText(Path.Combine(Destino, $"copia-{Ahora.AddDays(-i):yyyyMMdd-HHmmss}.zip"), "x");

        CopiaSeguridad.Crear(_rutas, Destino, Ahora);

        Assert.Equal(CopiaSeguridad.CopiasAConservar, Directory.GetFiles(Destino, "copia-*.zip").Length);
        Assert.True(File.Exists(Path.Combine(Destino, "copia-20261208-143005.zip")));
    }

    // Criterio 4: restaurar vuelve todo al estado de la copia, y antes guarda el estado actual.
    [Fact]
    public void Restaurar_VuelveAlEstadoDeLaCopia_YGuardaElEstadoActual()
    {
        var zip = CopiaSeguridad.Crear(_rutas, Destino, Ahora);

        // Cambios después de la copia
        new Database(_rutas.Db).GuardarCondIva("HOMOLOGACION", 10, 6);
        File.WriteAllText(_rutas.Settings, "{\"CuitEmisor\": 1}");
        File.Delete(Path.Combine(_rutas.Facturas, "HOMOLOGACION", "factura-1.pdf"));

        CopiaSeguridad.Restaurar(zip, _rutas, Destino, Ahora.AddHours(1));

        Assert.Equal(1, new Database(_rutas.Db).CondicionesIva("HOMOLOGACION")[10]);
        Assert.Contains("20123456786", File.ReadAllText(_rutas.Settings));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(_rutas.Facturas, "HOMOLOGACION", "factura-1.pdf")));

        var antes = Path.Combine(Destino, "antes-de-restaurar-20261208-153005.zip");
        Assert.True(File.Exists(antes));
        using var archivo = ZipFile.OpenRead(antes);
        var extraida = Path.Combine(_raiz, "antes.db");
        archivo.GetEntry("datos.db")!.ExtractToFile(extraida);
        Assert.Equal(6, new Database(extraida).CondicionesIva("HOMOLOGACION")[10]);   // el estado que había antes de restaurar
    }

    // Criterio 5: copias inválidas → error claro y no cambia nada.
    [Theory]
    [InlineData("sinBase")]
    [InlineData("baseAjena")]
    [InlineData("noEsZip")]
    public void Restaurar_UnaCopiaInvalida_FallaSinCambiarNada(string caso)
    {
        var zip = Path.Combine(_raiz, "mala.zip");
        switch (caso)
        {
            case "sinBase":
                using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                    z.CreateEntry("settings.json");
                break;
            case "baseAjena":
                var otra = Path.Combine(_raiz, "otra.db");
                using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = otra }.ToString()))
                {
                    c.Open();
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "CREATE TABLE Otra (Id INTEGER);";
                    cmd.ExecuteNonQuery();
                }
                SqliteConnection.ClearAllPools();
                using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                    z.CreateEntryFromFile(otra, "datos.db");
                break;
            case "noEsZip":
                File.WriteAllText(zip, "esto no es un zip");
                break;
        }
        var settingsAntes = File.ReadAllText(_rutas.Settings);

        var ex = Assert.Throws<InvalidOperationException>(() => CopiaSeguridad.Restaurar(zip, _rutas, Destino, Ahora));

        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        Assert.Equal(1, new Database(_rutas.Db).CondicionesIva("HOMOLOGACION")[10]);
        Assert.Equal(settingsAntes, File.ReadAllText(_rutas.Settings));
    }

    // Criterio 6: rutas que salen de las carpetas de la app no se escriben.
    [Theory]
    [InlineData("Facturas/../../afuera.txt")]
    [InlineData("../afuera.txt")]
    [InlineData("Facturas/../../../afuera.txt")]
    public void Restaurar_RutasQueSalenDeLaCarpeta_NoSeEscribenAfuera(string entradaMaliciosa)
    {
        var zip = CopiaSeguridad.Crear(_rutas, Destino, Ahora);
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            using var w = new StreamWriter(z.CreateEntry(entradaMaliciosa).Open());
            w.Write("malicioso");
        }

        try { CopiaSeguridad.Restaurar(zip, _rutas, Destino, Ahora.AddHours(1)); }
        catch (InvalidOperationException) { /* rechazar la copia entera también es válido */ }

        var escritos = Directory.GetFiles(_raiz, "afuera.txt", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.GetDirectoryName(_raiz)!, "afuera.txt", SearchOption.TopDirectoryOnly));
        Assert.Empty(escritos);
    }
}
