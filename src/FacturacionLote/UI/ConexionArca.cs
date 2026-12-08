using FacturacionLote.Config;
using FacturacionLote.Domain;
using FacturacionLote.Infrastructure;

namespace FacturacionLote.UI;

/// <summary>"Probar conexión con ARCA": login (WSAA) y consulta del último comprobante autorizado. Sólo consulta: no emite nada.</summary>
internal static class ConexionArca
{
    /// <summary>En producción pide un Sí/No antes de consultar. En homologación no pregunta.</summary>
    public static bool Confirmar(IWin32Window dueno, AppSettings ajustes) =>
        !ajustes.UsarProduccion || MessageBox.Show(dueno,
            "Esto consulta ARCA en PRODUCCIÓN (no emite ningún comprobante). ¿Continuar?",
            "Probar conexión", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    /// <summary>Devuelve el texto del resultado. Lanza una excepción si no se pudo conectar.</summary>
    public static async Task<string> ProbarAsync(AppSettings ajustes)
    {
        var tipo = ajustes.EmisorResponsableInscripto ? TiposComprobante.FacturaA : TiposComprobante.FacturaC;
        var ultimo = await new ArcaClient(ajustes).UltimoAutorizadoAsync(ajustes.PuntoVenta, tipo);
        return $"Último comprobante autorizado de Factura {TiposComprobante.LetraDeCodigo(tipo)} " +
               $"en el punto de venta {ajustes.PuntoVenta}: {ultimo}.";
    }
}
