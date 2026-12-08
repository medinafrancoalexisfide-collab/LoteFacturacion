using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using FacturacionLote.Config;
using FacturacionLote.Domain;

namespace FacturacionLote.Infrastructure;

public sealed class DonGestionClient
{
    // static: un único HttpClient para todo el programa (crear uno por llamada agota conexiones)
    private static readonly HttpClient HttpCompartido = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    // Cloudflare (delante de Don Gestión) rechaza con 403 los pedidos sin un User-Agent propio.
    // Solo lleva el nombre y la versión del programa: ningún dato del cliente.
    private static readonly string UserAgent =
        $"FacturacionLote/{typeof(DonGestionClient).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"}";

    // La API devuelve como máximo 500 registros por página (per_page=-1 NO trae todo).
    private const int PorPagina = 500;
    // Tope de seguridad: 200 páginas = 100.000 registros, muy por encima de lo esperable.
    private const int MaxPaginas = 200;

    private readonly AppSettings _s;
    private readonly HttpClient _http;
    private string? _token;           // el token se guarda para no pedir uno nuevo en cada llamada
    private DateTime _tokenVenceUtc;

    public DonGestionClient(AppSettings settings) : this(settings, HttpCompartido) { }

    /// <summary>Permite usar otro HttpClient. Lo usan las pruebas, con respuestas falsas y sin red.</summary>
    public DonGestionClient(AppSettings settings, HttpClient http)
    {
        _s = settings;
        _http = http;
    }

    // URL base normalizada; rechaza http:// para que las credenciales no viajen sin cifrar
    private string Base
    {
        get
        {
            var url = _s.DgBaseUrl.Trim().TrimEnd('/');
            if (!url.Contains("://", StringComparison.Ordinal)) url = "https://" + url;
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La URL de Don Gestión debe usar https:// (las credenciales no deben viajar sin cifrar).");
            return url;
        }
    }

    /// <summary>Pide un token de acceso (OAuth2 "password grant") y lo reutiliza hasta que venza.</summary>
    private async Task<string> ObtenerTokenAsync(CancellationToken ct)
    {
        if (_token != null && DateTime.UtcNow < _tokenVenceUtc) return _token;

        using var form = new MultipartFormDataContent
        {
            { new StringContent("password"), "grant_type" },
            { new StringContent(_s.DgClientId), "client_id" },
            { new StringContent(_s.DgClientSecret), "client_secret" },
            { new StringContent(_s.DgUsuario), "username" },
            { new StringContent(_s.DgPassword), "password" },
            { new StringContent(""), "scope" }
        };

        var urlToken = $"{Base}/oauth/token";
        using var pedido = new HttpRequestMessage(HttpMethod.Post, urlToken) { Content = form };
        pedido.Headers.UserAgent.ParseAdd(UserAgent);
        using var resp = await _http.SendAsync(pedido, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            // Si la respuesta es una página web (empieza con "<"), no mostramos su HTML
            var detalle = body.TrimStart().StartsWith('<')
                ? "(la respuesta es una página web, no un mensaje de la API)"
                : Recortar(body);

            var pista = resp.StatusCode == HttpStatusCode.NotFound
                ? "Esa dirección no existe: revisá que la URL sea la de tu instancia (solo https://nombre.dongestion.com, sin rutas)."
                : "Revisá usuario, contraseña y client secret.";

            throw new InvalidOperationException(
                $"No se pudo autenticar en Don Gestión (HTTP {(int)resp.StatusCode}) llamando a {urlToken}. {pista} {detalle}");
        }

        using var doc = JsonDocument.Parse(body);
        var token = doc.RootElement.GetProperty("access_token").GetString();
        if (string.IsNullOrEmpty(token)) throw new InvalidOperationException("Don Gestión devolvió un token vacío.");

        // "expires_in" son los segundos de vida del token; restamos un minuto de margen
        var segundos = 3000;
        if (doc.RootElement.TryGetProperty("expires_in", out var exp) && exp.TryGetInt32(out var s) && s > 120)
            segundos = s - 60;

        _token = token;
        _tokenVenceUtc = DateTime.UtcNow.AddSeconds(segundos);
        return token;
    }

    /// <summary>GET autenticado. Si el token venció (401), pide otro y reintenta una vez.</summary>
    private Task<string> GetAsync(string rutaYQuery, CancellationToken ct) => GetAsync(new Uri(Base + rutaYQuery), ct);

    private async Task<string> GetAsync(Uri url, CancellationToken ct)
    {
        for (var intento = 0; intento < 2; intento++)
        {
            var token = await ObtenerTokenAsync(ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Headers.UserAgent.ParseAdd(UserAgent);

            using var resp = await _http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.Unauthorized && intento == 0)
            {
                _token = null;
                continue;
            }

            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Don Gestión respondió HTTP {(int)resp.StatusCode}. {Recortar(body)}");
            return body;
        }
        throw new InvalidOperationException("Don Gestión rechazó la autenticación.");
    }

    public Task<List<ClienteDg>> ListarClientesAsync(CancellationToken ct = default)
        => ListarTodasLasPaginasAsync<ClienteDg>($"/connector/api/contactapi?type=customer&per_page={PorPagina}", ct);

    public Task<List<VentaDg>> ListarVentasAsync(DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        var d = desde.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var h = hasta.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return ListarTodasLasPaginasAsync<VentaDg>($"/connector/api/sell?start_date={d}&end_date={h}&per_page={PorPagina}", ct);
    }

    /// <summary>
    /// Recorre todas las páginas de una lista siguiendo "links.next" y devuelve todos los registros.
    /// Si algo falla a mitad de camino, lanza una excepción: nunca devuelve una lista incompleta,
    /// porque una lista a la que le faltan clientes o ventas se ve normal y termina en facturas mal hechas.
    /// </summary>
    private async Task<List<T>> ListarTodasLasPaginasAsync<T>(string rutaYQuery, CancellationToken ct)
    {
        var baseUri = new Uri(Base);
        var url = new Uri(Base + rutaYQuery);
        var todos = new List<T>();

        for (var pagina = 1; ; pagina++)
        {
            if (pagina > MaxPaginas)
                throw new InvalidOperationException(
                    $"Don Gestión siguió indicando más páginas después de {MaxPaginas}; se cortó la carga para no quedar en un bucle. La lista no se usó.");

            string json;
            try
            {
                json = await GetAsync(url, ct);
            }
            catch (Exception ex) when (pagina > 1 && ex is not OperationCanceledException)
            {
                throw new InvalidOperationException(
                    $"La lista de Don Gestión quedó incompleta: falló la página {pagina}, así que no se usó. Volvé a intentar. ({ex.Message})", ex);
            }

            var respuesta = JsonSerializer.Deserialize<RespuestaLista<T>>(json, Json);
            if (respuesta?.Data != null) todos.AddRange(respuesta.Data);

            var siguiente = respuesta?.Links?.Next;
            if (string.IsNullOrWhiteSpace(siguiente)) return todos;

            // El token solo viaja al dominio configurado (mismo criterio que ArcaEndpoints con ARCA)
            url = new Uri(baseUri, siguiente);
            if (url.Scheme != Uri.UriSchemeHttps || !string.Equals(url.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"Don Gestión indicó la página siguiente en otra dirección ({url.Host}); no se pidió para no enviarle el token. La lista quedó incompleta y no se usó.");
        }
    }

    /// <summary>Punto de venta que usa el facturador de Don Gestión (business-details → punto_venta), o null si no lo informa.</summary>
    /// <remarks>Si la API falla o no trae el dato, devuelve null: quien llama decide (en producción, bloquear).</remarks>
    public async Task<int?> PuntoVentaAsync(CancellationToken ct = default)
    {
        string json;
        try
        {
            json = await GetAsync("/connector/api/business-details", ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var raiz = doc.RootElement;
            if (raiz.ValueKind == JsonValueKind.Object && raiz.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                raiz = data;
            if (raiz.ValueKind != JsonValueKind.Object || !raiz.TryGetProperty("punto_venta", out var pv)) return null;

            int valor;
            if (pv.ValueKind == JsonValueKind.Number && pv.TryGetInt32(out valor)) { }
            else if (pv.ValueKind == JsonValueKind.String && int.TryParse(pv.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out valor)) { }
            else return null;
            return valor > 0 ? valor : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Devuelve el JSON sin procesar de un endpoint (sirve para diagnosticar).</summary>
    public Task<string> ObtenerCrudoAsync(string rutaYQuery, CancellationToken ct = default)
        => GetAsync(rutaYQuery, ct);

    private static string Recortar(string s) => s.Length <= 300 ? s : s[..300] + "…";
}