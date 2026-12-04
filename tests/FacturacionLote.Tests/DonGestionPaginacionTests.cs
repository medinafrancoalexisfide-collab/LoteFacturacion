using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using FacturacionLote.Config;
using FacturacionLote.Infrastructure;

namespace FacturacionLote.Tests;

// Ficha: docs/features/traer-todos-los-clientes-y-ventas.md
// Sin red: un HttpMessageHandler falso responde como la API de Don Gestión, con datos inventados.
// La API devuelve como máximo 500 registros por página y la siguiente se indica en links.next.
public class DonGestionPaginacionTests
{
    private const string Base = "https://demo.dongestion.com";

    // Criterio 1: clientes en dos páginas (500 + 3) → los 503, sin repetidos.
    [Fact]
    public async Task Clientes_EnDosPaginas_TraeTodos()
    {
        var api = new ApiFalsa(Paginado(Clientes(1, 500), Clientes(501, 3)));

        var lista = await Crear(api).ListarClientesAsync();

        Assert.Equal(503, lista.Count);
        Assert.Equal(503, lista.Select(c => c.Id).Distinct().Count());
        Assert.Contains("per_page=500", api.Gets[0].Uri.Query);   // máximo documentado, no -1
    }

    // Criterio 2: ventas del período en dos páginas → se suman todas.
    [Fact]
    public async Task Ventas_EnDosPaginas_TraeTodasYConservaElPeriodo()
    {
        var api = new ApiFalsa(Paginado(Ventas(1, 500), Ventas(501, 3)));

        var lista = await Crear(api).ListarVentasAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        Assert.Equal(503, lista.Count);
        Assert.Equal(5030.00m, lista.Sum(v => v.FinalTotal));
        Assert.All(api.Gets, g => Assert.Contains("start_date=2026-11-01", g.Uri.Query));
        Assert.All(api.Gets, g => Assert.Contains("end_date=2026-11-30", g.Uri.Query));
    }

    // Criterio 3: una sola página (sin links, como responde hoy) → mismo resultado que antes, un solo pedido.
    [Fact]
    public async Task UnaSolaPagina_SinLinks_FuncionaComoAntes()
    {
        var api = new ApiFalsa(_ => ApiFalsa.Json(HttpStatusCode.OK, $"{{\"data\":{Clientes(1, 3)}}}"));

        var lista = await Crear(api).ListarClientesAsync();

        Assert.Equal(3, lista.Count);
        Assert.Single(api.Gets);
    }

    // Criterio 4: la segunda página falla → error que avisa que la lista quedó incompleta; nunca una lista parcial.
    [Fact]
    public async Task SiFallaUnaPagina_NoDevuelveUnaListaParcial()
    {
        var paginado = Paginado(Clientes(1, 500), Clientes(501, 3));
        var api = new ApiFalsa(req => Pagina(req) == 2
            ? ApiFalsa.Json(HttpStatusCode.InternalServerError, "{\"message\":\"Server Error\"}")
            : paginado(req));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Crear(api).ListarClientesAsync());

        Assert.Contains("incompleta", ex.Message);
    }

    // Criterio 5: links.next apunta a otro dominio → se corta sin mandarle nada (el token no sale del dominio configurado).
    [Fact]
    public async Task SiLaSiguientePaginaEsDeOtroDominio_NoLaPide()
    {
        var api = new ApiFalsa(_ => ApiFalsa.Json(HttpStatusCode.OK,
            $"{{\"data\":{Clientes(1, 500)},\"links\":{{\"next\":\"https://otro.example.com/connector/api/contactapi?page=2\"}}}}"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Crear(api).ListarClientesAsync());

        Assert.DoesNotContain(api.Todos, p => p.Uri.Host == "otro.example.com");
    }

    // Criterio 6: si la API nunca deja de mandar "siguiente", se corta con un error en vez de quedar en un bucle.
    [Fact]
    public async Task SiLasPaginasNoTerminan_SeCortaConUnError()
    {
        var api = new ApiFalsa(req => ApiFalsa.Json(HttpStatusCode.OK,
            $"{{\"data\":{Clientes(1, 1)},\"links\":{{\"next\":\"{Base}/connector/api/contactapi?type=customer&per_page=500&page={Pagina(req) + 1}\"}}}}"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Crear(api).ListarClientesAsync());

        Assert.Contains("páginas", ex.Message);
        Assert.True(api.Gets.Count <= 200, $"pidió {api.Gets.Count} páginas");
    }

    // Criterio 7: todos los pedidos (token incluido) llevan un User-Agent propio, sin datos del cliente.
    [Fact]
    public async Task TodosLosPedidos_LlevanUserAgentPropio()
    {
        var api = new ApiFalsa(Paginado(Clientes(1, 500), Clientes(501, 3)));

        await Crear(api).ListarClientesAsync();

        Assert.Equal(3, api.Todos.Count);   // token + 2 páginas
        Assert.All(api.Todos, p => Assert.StartsWith("FacturacionLote/", p.UserAgent));
    }

    // ------------------------------------------------------------------
    //  Ayudas
    // ------------------------------------------------------------------

    private static DonGestionClient Crear(ApiFalsa api) => new(
        new AppSettings { DgBaseUrl = Base, DgUsuario = "usuario-prueba", DgPassword = "clave-prueba", DgClientSecret = "secreto-prueba" },
        new HttpClient(api));

    private static string Clientes(int desde, int cantidad) => JsonSerializer.Serialize(
        Enumerable.Range(desde, cantidad).Select(i => new { id = i, name = $"Cliente {i}" }));

    private static string Ventas(int desde, int cantidad) => JsonSerializer.Serialize(
        Enumerable.Range(desde, cantidad).Select(i => new
            { id = i, contact_id = "1", final_total = "10.00", status = "final", type = "sell" }));

    private static int Pagina(HttpRequestMessage req) =>
        int.TryParse(HttpUtility.ParseQueryString(req.RequestUri!.Query)["page"], out var n) ? n : 1;

    /// <summary>Responde cada página con sus datos y un links.next como el de la API (null en la última).</summary>
    private static Func<HttpRequestMessage, HttpResponseMessage> Paginado(params string[] datosPorPagina) => req =>
    {
        var n = Pagina(req);
        var query = HttpUtility.ParseQueryString(req.RequestUri!.Query);
        query["page"] = (n + 1).ToString();
        var siguiente = n < datosPorPagina.Length
            ? JsonSerializer.Serialize($"{Base}{req.RequestUri.AbsolutePath}?{query}")
            : "null";
        return ApiFalsa.Json(HttpStatusCode.OK, $"{{\"data\":{datosPorPagina[n - 1]},\"links\":{{\"next\":{siguiente}}}}}");
    };
}

/// <summary>Imita la API de Don Gestión: responde el token y delega el resto. Registra cada pedido.</summary>
internal sealed class ApiFalsa : HttpMessageHandler
{
    public sealed record Pedido(Uri Uri, string UserAgent);

    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
    public List<Pedido> Todos { get; } = new();
    public List<Pedido> Gets => Todos.Where(p => p.Uri.AbsolutePath != "/oauth/token").ToList();

    public ApiFalsa(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Todos.Add(new Pedido(req.RequestUri!, req.Headers.UserAgent.ToString()));
        if (req.RequestUri!.AbsolutePath == "/oauth/token")
            return Task.FromResult(Json(HttpStatusCode.OK, "{\"access_token\":\"token-prueba\",\"expires_in\":31535999}"));
        return Task.FromResult(_responder(req));
    }

    public static HttpResponseMessage Json(HttpStatusCode codigo, string cuerpo) =>
        new(codigo) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
}
