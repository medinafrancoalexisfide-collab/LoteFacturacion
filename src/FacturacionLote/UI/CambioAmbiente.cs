using FacturacionLote.Config;

namespace FacturacionLote.UI;

/// <summary>
/// Cambio de ambiente desde la pantalla principal. Pasar a producción exige escribir PRODUCCION;
/// volver a homologación no pide nada (es lo seguro). Ficha: docs/features/preparar-factura-a-y-b.md
/// </summary>
public static class CambioAmbiente
{
    public const string PalabraProduccion = "PRODUCCION";

    /// <summary>Aplica el cambio si corresponde. Devuelve true si el ambiente cambió.</summary>
    public static bool Aplicar(AppSettings ajustes, bool aProduccion, string? escrito)
    {
        if (ajustes.UsarProduccion == aProduccion) return false;
        if (aProduccion && !ConfirmacionEscrita.EsCorrecto(escrito, PalabraProduccion)) return false;
        ajustes.UsarProduccion = aProduccion;
        return true;
    }
}
