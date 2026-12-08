namespace FacturacionLote.Domain;

/// <summary>Resultado del control del punto de venta: si bloquea el lote y qué mostrar.</summary>
public sealed record ResultadoPuntoVenta(bool Bloquea, string? Mensaje);

/// <summary>
/// El punto de venta de la app tiene que ser distinto del que usa el facturador de Don Gestión:
/// si los dos emitieran con el mismo, la numeración de ARCA se cruzaría.
/// Ficha: docs/features/preparar-factura-a-y-b.md
/// </summary>
public static class ControlPuntoVenta
{
    /// <summary>En producción bloquea si coincide o si no se pudo saber (no se adivina). En homologación sólo avisa.</summary>
    public static ResultadoPuntoVenta Evaluar(bool produccion, int puntoVentaApp, int? puntoVentaDonGestion)
    {
        if (puntoVentaDonGestion is null)
            return produccion
                ? new ResultadoPuntoVenta(true,
                    "No se pudo confirmar el punto de venta que usa Don Gestión, así que no se emite en producción " +
                    "(si fuera el mismo, la numeración se cruzaría). Revisá la conexión con Don Gestión y volvé a cargar.")
                : new ResultadoPuntoVenta(false, null);

        if (puntoVentaDonGestion == puntoVentaApp)
            return produccion
                ? new ResultadoPuntoVenta(true,
                    $"El punto de venta {puntoVentaApp} es el mismo que usa Don Gestión. Para no cruzar la numeración, " +
                    "la app necesita uno propio: crealo en ARCA (tipo web services) y cargalo en Configuración.")
                : new ResultadoPuntoVenta(false,
                    $"Aviso: el punto de venta {puntoVentaApp} es el mismo que usa Don Gestión. En homologación se permite; en producción se bloquea.");

        return new ResultadoPuntoVenta(false, null);
    }

    /// <summary>Control de la emisión: en producción exige que al preparar el lote se haya confirmado un punto de venta distinto.</summary>
    public static bool PuedeEmitir(bool produccion, ResultadoPuntoVenta? control) =>
        !produccion || control is { Bloquea: false };
}
