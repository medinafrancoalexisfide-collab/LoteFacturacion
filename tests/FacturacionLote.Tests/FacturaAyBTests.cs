using System.Globalization;
using System.Net;
using System.Xml.Linq;
using FacturacionLote.Config;
using FacturacionLote.Domain;
using FacturacionLote.Infrastructure;
using FacturacionLote.UI;
using Microsoft.Data.Sqlite;

namespace FacturacionLote.Tests;

// Ficha: docs/features/preparar-factura-a-y-b.md (ola 3). Sin red: base SQLite temporal y API falsa.
public sealed class FacturaAyBTests : IDisposable
{
    private const string Homo = "HOMOLOGACION";
    private const string Prod = "PRODUCCION";
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "FacturacionLoteTests", Guid.NewGuid().ToString("N"));
    private string RutaDb => Path.Combine(_carpeta, "datos.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();   // suelta el archivo para poder borrarlo
        if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, recursive: true);
    }

    // ---------- Criterio 1: condición de IVA separada por ambiente ----------

    [Fact]
    public void CondIva_GuardadaEnUnAmbiente_NoApareceEnElOtro()
    {
        var db = new Database(RutaDb);
        db.GuardarCondIva(Homo, 10, 1);
        db.GuardarCondIva(Prod, 20, 5);

        Assert.Equal(new Dictionary<int, int> { [10] = 1 }, db.CondicionesIva(Homo));
        Assert.Equal(new Dictionary<int, int> { [20] = 5 }, db.CondicionesIva(Prod));
    }

    [Fact]
    public void CondIva_ElMismoClienteConDistintaCondicionPorAmbiente()
    {
        var db = new Database(RutaDb);
        db.GuardarCondIva(Homo, 10, 1);
        db.GuardarCondIva(Prod, 10, 5);
        db.GuardarCondIva(Homo, 10, 6);   // cambiarla en homologación no toca producción

        Assert.Equal(6, db.CondicionesIva(Homo)[10]);
        Assert.Equal(5, db.CondicionesIva(Prod)[10]);
    }

    // ---------- Criterio 2: migración de una base anterior ----------

    [Fact]
    public void Migracion_LasCondicionesViejasQuedanEnHomologacion_YLaSeleccionSeConserva()
    {
        CrearBaseVieja(("10", "1", "1"), ("20", "5", "0"), ("30", "NULL", "1"));

        var db = new Database(RutaDb);

        Assert.Equal(new Dictionary<int, int> { [10] = 1, [20] = 5 }, db.CondicionesIva(Homo));
        Assert.Empty(db.CondicionesIva(Prod));
        Assert.Equal(new Dictionary<int, bool> { [10] = true, [20] = false, [30] = true }, db.Selecciones());
    }

    [Fact]
    public void Migracion_AbrirLaBaseDeNuevo_NoPisaLoGuardadoDespues()
    {
        CrearBaseVieja(("10", "1", "1"));
        new Database(RutaDb).GuardarCondIva(Homo, 10, 6);

        var db = new Database(RutaDb);   // segundo arranque: la migración ya se hizo

        Assert.Equal(6, db.CondicionesIva(Homo)[10]);
        Assert.Empty(db.CondicionesIva(Prod));
    }

    /// <summary>Base con el esquema de antes de la ola 3: ClienteConfig (ClienteId, CondIva, Facturar).</summary>
    private void CrearBaseVieja(params (string Id, string CondIva, string Facturar)[] filas)
    {
        Directory.CreateDirectory(_carpeta);
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = RutaDb }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "CREATE TABLE ClienteConfig (ClienteId INTEGER PRIMARY KEY, CondIva INTEGER NULL, Facturar INTEGER NOT NULL DEFAULT 1);" +
            string.Concat(filas.Select(f => $"INSERT INTO ClienteConfig VALUES ({f.Id}, {f.CondIva}, {f.Facturar});"));
        cmd.ExecuteNonQuery();
    }

    // ---------- Criterio 3: control del punto de venta ----------

    [Theory]
    [InlineData(true, 3, 1, false)]      // producción, distintos → sigue
    [InlineData(true, 1, 1, true)]       // producción, el mismo → bloquea
    [InlineData(true, 3, null, true)]    // producción, no se sabe → bloquea (no se adivina)
    [InlineData(false, 1, 1, false)]     // homologación, el mismo → sólo avisa
    [InlineData(false, 3, null, false)]  // homologación, no se sabe → no bloquea
    public void PuntoVenta_Evaluar(bool produccion, int app, int? donGestion, bool bloquea)
    {
        var r = ControlPuntoVenta.Evaluar(produccion, app, donGestion);

        Assert.Equal(bloquea, r.Bloquea);
        if (bloquea || app == donGestion) Assert.False(string.IsNullOrWhiteSpace(r.Mensaje));
    }

    // ---------- Criterio 4: el mismo control en la emisión ----------

    [Fact]
    public void PuntoVenta_PuedeEmitir()
    {
        Assert.True(ControlPuntoVenta.PuedeEmitir(true, new ResultadoPuntoVenta(false, null)));
        Assert.False(ControlPuntoVenta.PuedeEmitir(true, new ResultadoPuntoVenta(true, "igual")));
        Assert.False(ControlPuntoVenta.PuedeEmitir(true, null));             // no se preparó / no se controló
        Assert.True(ControlPuntoVenta.PuedeEmitir(false, null));             // homologación no exige
        Assert.True(ControlPuntoVenta.PuedeEmitir(false, new ResultadoPuntoVenta(false, "aviso")));
    }

    // ---------- Criterio 3: leer el punto de venta de Don Gestión ----------

    [Theory]
    [InlineData("{\"data\":{\"cuit\":\"20123456786\",\"punto_venta\":4}}", 4)]
    [InlineData("{\"data\":{\"punto_venta\":\"7\"}}", 7)]
    [InlineData("{\"punto_venta\":2}", 2)]
    [InlineData("{\"data\":{\"cuit\":\"20123456786\"}}", null)]
    [InlineData("{\"data\":{\"punto_venta\":\"\"}}", null)]
    [InlineData("{\"data\":{\"punto_venta\":null}}", null)]
    public async Task PuntoVentaDeDonGestion_SeLeeDeBusinessDetails(string json, int? esperado)
    {
        var api = new ApiFalsa(_ => ApiFalsa.Json(HttpStatusCode.OK, json));

        var pv = await CrearDg(api).PuntoVentaAsync();

        Assert.Equal(esperado, pv);
        Assert.Contains("/connector/api/business-details", api.Gets.Single().Uri.AbsolutePath);
    }

    [Fact]
    public async Task PuntoVentaDeDonGestion_SiLaApiFalla_DevuelveNull()
    {
        var api = new ApiFalsa(_ => ApiFalsa.Json(HttpStatusCode.InternalServerError, "{}"));

        Assert.Null(await CrearDg(api).PuntoVentaAsync());
    }

    private static DonGestionClient CrearDg(ApiFalsa api) => new(
        new AppSettings { DgBaseUrl = "https://demo.dongestion.com", DgUsuario = "u", DgPassword = "p", DgClientSecret = "s" },
        new HttpClient(api));

    // ---------- Criterio 5: XML de FECAESolicitar para A, B y C ----------

    private static readonly XNamespace Ar = "http://ar.gov.afip.dif.FEV1/";

    private static XElement Armar(int condIva, bool emisorInscripto, decimal total)
    {
        var letra = emisorInscripto ? TiposComprobante.LetraPorCondicion(condIva) : "C";
        var (neto, iva) = emisorInscripto ? CalculoIva.Descomponer(total, 21m) : (total, 0m);
        var alicuotaId = emisorInscripto ? Catalogos.IdAlicuota(21m) : 0;
        var fecha = new DateOnly(2026, 12, 1);
        var solicitud = new SolicitudFactura(3, TiposComprobante.CodigoArca(letra), Catalogos.ConceptoServicios, Catalogos.DocTipoCuit,
            20123456786, condIva, 15, fecha, total, neto, iva, alicuotaId, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 31));

        var xml = ArcaClient.ArmarFecaeSolicitar(solicitud, "<ar:Auth><ar:Token>t</ar:Token></ar:Auth>");
        return XElement.Parse($"<raiz xmlns:ar=\"{Ar}\">{xml}</raiz>");
    }

    private static string V(XElement raiz, string nombre) => raiz.Descendants(Ar + nombre).Single().Value;

    [Fact]
    public void Fecae_FacturaA_ConIvaDiscriminado()
    {
        var x = Armar(condIva: 1, emisorInscripto: true, total: 1210.00m);

        Assert.Equal("1", V(x, "CbteTipo"));
        Assert.Equal("1", V(x, "CondicionIVAReceptorId"));
        Assert.Equal("1210.00", V(x, "ImpTotal"));
        Assert.Equal("1000.00", V(x, "ImpNeto"));
        Assert.Equal("210.00", V(x, "ImpIVA"));
        Assert.Equal("5", V(x, "Id"));            // 5 = 21 %
        Assert.Equal("1000.00", V(x, "BaseImp"));
        Assert.Equal("210.00", V(x, "Importe"));
        Assert.Equal("3", V(x, "PtoVta"));
        Assert.Equal("15", V(x, "CbteDesde"));
        Assert.Equal("15", V(x, "CbteHasta"));
    }

    [Fact]
    public void Fecae_FacturaB_ConIvaDiscriminado()
    {
        var x = Armar(condIva: 5, emisorInscripto: true, total: 999.99m);

        Assert.Equal("6", V(x, "CbteTipo"));
        Assert.Equal("5", V(x, "CondicionIVAReceptorId"));
        Assert.Equal("5", V(x, "Id"));
        var neto = decimal.Parse(V(x, "ImpNeto"), CultureInfo.InvariantCulture);
        var iva = decimal.Parse(V(x, "ImpIVA"), CultureInfo.InvariantCulture);
        Assert.Equal(999.99m, neto + iva);   // neto + IVA = total, sin perder centavos
        Assert.Equal(V(x, "ImpNeto"), V(x, "BaseImp"));
        Assert.Equal(V(x, "ImpIVA"), V(x, "Importe"));
    }

    [Fact]
    public void Fecae_FacturaC_SinIva()
    {
        var x = Armar(condIva: 5, emisorInscripto: false, total: 500.00m);

        Assert.Equal("11", V(x, "CbteTipo"));
        Assert.Equal("500.00", V(x, "ImpNeto"));
        Assert.Equal("0.00", V(x, "ImpIVA"));
        Assert.Empty(x.Descendants(Ar + "Iva"));
    }

    [Fact]
    public void Fecae_ImportesConPuntoDecimal_AunqueWindowsEsteEnEspanol()
    {
        var anterior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("es-AR");
            var x = Armar(condIva: 1, emisorInscripto: true, total: 1210.50m);

            Assert.Equal("1210.50", V(x, "ImpTotal"));
            Assert.DoesNotContain(",", V(x, "ImpNeto"));
        }
        finally
        {
            CultureInfo.CurrentCulture = anterior;
        }
    }

    // ---------- Criterio 6: cambio de ambiente ----------

    [Theory]
    [InlineData("PRODUCCION", true)]
    [InlineData(" PRODUCCION ", true)]
    [InlineData("produccion", false)]
    [InlineData("PRODUCCIÓN", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void CambioAmbiente_APasarAProduccionHayQueEscribirPRODUCCION(string? escrito, bool cambia)
    {
        var s = new AppSettings { UsarProduccion = false };

        Assert.Equal(cambia, CambioAmbiente.Aplicar(s, aProduccion: true, escrito));
        Assert.Equal(cambia, s.UsarProduccion);
    }

    [Fact]
    public void CambioAmbiente_VolverAHomologacion_NoPideNada()
    {
        var s = new AppSettings { UsarProduccion = true };

        Assert.True(CambioAmbiente.Aplicar(s, aProduccion: false, escrito: null));
        Assert.False(s.UsarProduccion);
    }

    [Fact]
    public void CambioAmbiente_AlMismoAmbiente_NoCambiaNada()
    {
        var s = new AppSettings { UsarProduccion = false };

        Assert.False(CambioAmbiente.Aplicar(s, aProduccion: false, escrito: null));
        Assert.False(s.UsarProduccion);
    }
}
