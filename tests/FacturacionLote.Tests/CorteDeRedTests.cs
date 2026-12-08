using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using FacturacionLote.Config;
using FacturacionLote.Domain;
using FacturacionLote.Infrastructure;
using FacturacionLote.Services;
using Microsoft.Data.Sqlite;

namespace FacturacionLote.Tests;

// Ficha: docs/features/prueba-de-corte-de-red.md
// Sin red: "ArcaFalsa" responde como el WSFE de homologación y simula cortes en el peor momento.
// Lo que se exige siempre: cada cliente con UNA sola factura autorizada y numeración correlativa, sin saltos ni repetidos.
public sealed class CorteDeRedTests : IDisposable
{
    private const long CuitEmisor = 20123456786;
    private static readonly DateOnly Emision = new(2026, 12, 1);
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), "FacturacionLoteTests", Guid.NewGuid().ToString("N"));
    private readonly AppSettings _s = new()
    {
        CuitEmisor = CuitEmisor, PuntoVenta = 3, EmisorResponsableInscripto = true, AlicuotaIva = 21m,
        UsarProduccion = false, DgBaseUrl = "https://demo.dongestion.com"
    };
    private readonly ArcaFalsa _arca = new();
    private readonly Database _db;

    public CorteDeRedTests()
    {
        _db = new Database(Path.Combine(_raiz, "datos.db"));
        // Ticket de acceso vigente (como si el login a ARCA ya se hubiera hecho): la prueba no necesita certificado
        var ticket = $"<loginTicketResponse><header><expirationTime>{DateTimeOffset.UtcNow.AddHours(12):o}</expirationTime></header>" +
                     "<credentials><token>token-prueba</token><sign>sign-prueba</sign></credentials></loginTicketResponse>";
        Directory.CreateDirectory(Path.Combine(_raiz, "ticket"));
        File.WriteAllBytes(Path.Combine(_raiz, "ticket", $"ta_HOMOLOGACION_{CuitEmisor}_wsfe.dat"),
            Secretos.ProtegerBytes(Encoding.UTF8.GetBytes(ticket)));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_raiz)) Directory.Delete(_raiz, recursive: true);
    }

    private BillingService Servicio() => new(_s,
        new DonGestionClient(_s, new HttpClient(new ApiFalsa(_ => throw new InvalidOperationException("la emisión no usa Don Gestión")))),
        new ArcaClient(_s, new HttpClient(_arca), Path.Combine(_raiz, "ticket")),
        _db,
        new FacturaPdfService(_s, Path.Combine(_raiz, "facturas")));

    private static List<FilaLote> Lote(int cantidad) => Enumerable.Range(1, cantidad).Select(i => new FilaLote
    {
        ClienteId = i, Cliente = $"Cliente {i}", Cuit = $"3070000000{i}", Ventas = 1,
        Importe = 1210m, Neto = 1000m, Iva = 210m, EmisorInscripto = true, CondIvaInicial = 1, MarcadoPorDefecto = true
    }).Select(f => { f.Facturar = true; return f; }).ToList();

    private Task<ResumenLote> Emitir(int cantidad) =>
        Servicio().EmitirLoteAsync(Lote(cantidad), Emision, new Registro_(), CancellationToken.None);

    /// <summary>Lo que no se puede romper nunca: una factura autorizada por cliente y numeración 1..n sin huecos, en ARCA y en la base.</summary>
    private void ExigirSinDuplicadosNiHuecos(int clientes)
    {
        Assert.Equal(Enumerable.Range(1, clientes).Select(n => (long)n), _arca.Autorizados.Keys.Order());
        Assert.Equal(clientes, _arca.Autorizados.Values.Select(a => a.DocNro).Distinct().Count());   // un comprobante por cliente

        var autorizadas = _db.Historial("HOMOLOGACION").Where(f => f.Estado == "Autorizada").ToList();
        Assert.Equal(clientes, autorizadas.Count);
        Assert.All(autorizadas.GroupBy(f => f.ClienteId), g => Assert.Single(g));
        foreach (var f in autorizadas)
            Assert.Equal(_arca.Autorizados[f.Numero].Cae, f.Cae);   // la base dice lo mismo que ARCA
        Assert.Empty(_db.ListarEnviando("HOMOLOGACION"));
    }

    // Sin cortes: el caso base.
    [Fact]
    public async Task SinCortes_EmiteTodasEnOrden()
    {
        var r = await Emitir(5);

        Assert.Equal(5, r.Emitidas);
        ExigirSinDuplicadosNiHuecos(5);
    }

    // Corte ANTES de que el pedido llegue a ARCA: la app consulta, ARCA no lo tiene, no se marca como emitida.
    // Al volver a emitir, ese cliente sale con el número siguiente libre.
    [Fact]
    public async Task CorteAntesDeLlegar_NoSeDuplicaYSeReintentaDespues()
    {
        _arca.CortePorIntento = n => n == 3 ? ArcaFalsa.Corte.AntesDeLlegar : ArcaFalsa.Corte.Ninguno;

        var r1 = await Emitir(5);
        Assert.Equal(4, r1.Emitidas);
        Assert.Equal(1, r1.Errores);

        _arca.CortePorIntento = _ => ArcaFalsa.Corte.Ninguno;
        var r2 = await Emitir(5);   // el usuario vuelve a apretar Emitir con la misma selección
        Assert.Equal(1, r2.Emitidas);

        ExigirSinDuplicadosNiHuecos(5);
    }

    // Corte DESPUÉS de que ARCA autorizó (se pierde la respuesta): el caso peligroso.
    // La app consulta, encuentra el CAE y la registra: NO vuelve a emitir.
    [Fact]
    public async Task CorteDespuesDeAutorizar_SeRecuperaElCaeSinReemitir()
    {
        _arca.CortePorIntento = n => n == 3 ? ArcaFalsa.Corte.DespuesDeAutorizar : ArcaFalsa.Corte.Ninguno;

        var r1 = await Emitir(5);
        Assert.Equal(5, r1.Emitidas);

        var r2 = await Emitir(5);   // volver a emitir no manda nada nuevo a autorizar
        Assert.Equal(0, r2.Emitidas);

        Assert.Equal(5, _arca.IntentosCae);   // 5 pedidos de CAE en total, ni uno más
        ExigirSinDuplicadosNiHuecos(5);
    }

    // Corte después de autorizar Y sin red para consultar: el lote se frena (incierta) y la factura queda "Enviando".
    // Mientras no se pueda verificar, no se emite nada. Con red: se verifica, se registra y se sigue.
    [Fact]
    public async Task CorteTotal_FrenaElLote_YAlVolverLaRedSeVerificaAntesDeSeguir()
    {
        _arca.CortePorIntento = n => n == 3 ? ArcaFalsa.Corte.DespuesDeAutorizar : ArcaFalsa.Corte.Ninguno;
        _arca.ConsultasSinRed = true;

        var r1 = await Emitir(5);
        Assert.Equal(2, r1.Emitidas);
        Assert.Equal(1, r1.Inciertas);
        Assert.Single(_db.ListarEnviando("HOMOLOGACION"));
        Assert.Equal(3, _arca.IntentosCae);   // se frenó: no siguió con la 4 y la 5

        // Sigue sin red para consultar: no deja emitir
        await Assert.ThrowsAsync<InvalidOperationException>(() => Emitir(5));
        Assert.Equal(3, _arca.IntentosCae);

        // Vuelve la red
        _arca.ConsultasSinRed = false;
        _arca.CortePorIntento = _ => ArcaFalsa.Corte.Ninguno;
        var r3 = await Emitir(5);
        Assert.Equal(2, r3.Emitidas);   // la 4 y la 5; la 3 se recuperó verificando

        Assert.Equal(5, _arca.IntentosCae);
        ExigirSinDuplicadosNiHuecos(5);
    }

    // Corte antes de llegar Y sin red para consultar: queda incierta; al volver la red, ARCA dice que no existe,
    // se marca como no emitida y se emite una sola vez.
    [Fact]
    public async Task CorteAntesDeLlegarSinRedParaConsultar_AlVolverSeEmiteUnaSolaVez()
    {
        _arca.CortePorIntento = n => n == 3 ? ArcaFalsa.Corte.AntesDeLlegar : ArcaFalsa.Corte.Ninguno;
        _arca.ConsultasSinRed = true;

        var r1 = await Emitir(5);
        Assert.Equal(1, r1.Inciertas);

        _arca.ConsultasSinRed = false;
        _arca.CortePorIntento = _ => ArcaFalsa.Corte.Ninguno;
        var r2 = await Emitir(5);
        Assert.Equal(3, r2.Emitidas);   // la 3 (que nunca había llegado), la 4 y la 5

        ExigirSinDuplicadosNiHuecos(5);
    }

    // Un corte en cada intento de un lote (el peor día): nunca hay duplicados, y al final, con red, se completa.
    [Fact]
    public async Task CortesAlternados_EnVariasVueltas_NuncaDuplica()
    {
        var cortes = new[] { ArcaFalsa.Corte.DespuesDeAutorizar, ArcaFalsa.Corte.AntesDeLlegar };
        _arca.CortePorIntento = n => n % 2 == 0 ? cortes[(n / 2) % 2] : ArcaFalsa.Corte.Ninguno;

        for (var vuelta = 0; vuelta < 4; vuelta++)
            await Emitir(6);

        _arca.CortePorIntento = _ => ArcaFalsa.Corte.Ninguno;
        await Emitir(6);

        ExigirSinDuplicadosNiHuecos(6);
    }

    private sealed class Registro_ : IProgress<string>
    {
        public List<string> Lineas { get; } = new();
        public void Report(string value) => Lineas.Add(value);
    }
}

/// <summary>
/// WSFE falso: guarda lo que autoriza, exige numeración correlativa (como ARCA) y puede simular cortes:
/// AntesDeLlegar = el pedido no llega; DespuesDeAutorizar = ARCA autoriza pero la respuesta se pierde.
/// </summary>
internal sealed class ArcaFalsa : HttpMessageHandler
{
    public enum Corte { Ninguno, AntesDeLlegar, DespuesDeAutorizar }

    public sealed record Autorizado(long DocNro, decimal Total, string Cae);

    public Dictionary<long, Autorizado> Autorizados { get; } = new();   // un solo tipo (Factura A) en estas pruebas
    public Func<int, Corte> CortePorIntento { get; set; } = _ => Corte.Ninguno;
    public bool ConsultasSinRed { get; set; }
    public int IntentosCae { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var doc = XDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
        var operacion = doc.Descendants().First(e => e.Parent?.Name.LocalName == "Body").Name.LocalName;
        string V(string nombre) => doc.Descendants().First(e => e.Name.LocalName == nombre).Value;
        var ultimo = Autorizados.Count == 0 ? 0 : Autorizados.Keys.Max();

        switch (operacion)
        {
            case "FECompUltimoAutorizado":
                return Soap($"<FECompUltimoAutorizadoResponse><FECompUltimoAutorizadoResult><CbteNro>{ultimo}</CbteNro></FECompUltimoAutorizadoResult></FECompUltimoAutorizadoResponse>");

            case "FECAESolicitar":
            {
                IntentosCae++;
                var corte = CortePorIntento(IntentosCae);
                if (corte == Corte.AntesDeLlegar) throw new HttpRequestException("Corte de red simulado: el pedido no llegó.");

                var numero = long.Parse(V("CbteDesde"), CultureInfo.InvariantCulture);
                if (numero != ultimo + 1)
                    return Soap("<FECAESolicitarResponse><FECAESolicitarResult><FeDetResp><FECAEDetResponse><Resultado>R</Resultado>" +
                                $"<Observaciones><Obs><Code>10016</Code><Msg>El numero debe ser {ultimo + 1}</Msg></Obs></Observaciones>" +
                                "</FECAEDetResponse></FeDetResp></FECAESolicitarResult></FECAESolicitarResponse>");

                var cae = $"7{numero:D13}";
                Autorizados[numero] = new Autorizado(long.Parse(V("DocNro"), CultureInfo.InvariantCulture),
                    decimal.Parse(V("ImpTotal"), CultureInfo.InvariantCulture), cae);

                if (corte == Corte.DespuesDeAutorizar) throw new HttpRequestException("Corte de red simulado: ARCA autorizó pero la respuesta se perdió.");
                return Soap("<FECAESolicitarResponse><FECAESolicitarResult><FeDetResp><FECAEDetResponse><Resultado>A</Resultado>" +
                            $"<CAE>{cae}</CAE><CAEFchVto>20261231</CAEFchVto></FECAEDetResponse></FeDetResp></FECAESolicitarResult></FECAESolicitarResponse>");
            }

            case "FECompConsultar":
            {
                if (ConsultasSinRed) throw new HttpRequestException("Corte de red simulado al consultar.");
                var numero = long.Parse(V("CbteNro"), CultureInfo.InvariantCulture);
                return Autorizados.TryGetValue(numero, out var a)
                    ? Soap("<FECompConsultarResponse><FECompConsultarResult><ResultGet>" +
                           $"<DocNro>{a.DocNro}</DocNro><ImpTotal>{a.Total.ToString("0.00", CultureInfo.InvariantCulture)}</ImpTotal>" +
                           $"<CodAutorizacion>{a.Cae}</CodAutorizacion><FchVto>20261231</FchVto></ResultGet></FECompConsultarResult></FECompConsultarResponse>")
                    : Soap("<FECompConsultarResponse><FECompConsultarResult><Errors><Err><Code>602</Code><Msg>No existen datos en nuestros registros</Msg></Err></Errors></FECompConsultarResult></FECompConsultarResponse>");
            }

            default:
                throw new InvalidOperationException($"Operación no esperada: {operacion}");
        }
    }

    private static HttpResponseMessage Soap(string cuerpo) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            $"<soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body>{cuerpo}</soap:Body></soap:Envelope>",
            Encoding.UTF8, "text/xml")
    };
}
