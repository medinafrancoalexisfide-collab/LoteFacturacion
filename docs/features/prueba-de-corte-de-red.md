# Prueba automática: un corte de red no duplica facturas

Hito: **verificado** para las pruebas automáticas (2026-12-08). Falta la prueba manual en homologación, cortando el Wi-Fi.

Pedido de la persona (2026-12-08): probar la protección contra duplicados ante un corte de red antes de facturar en producción. Hasta ahora el mecanismo existía, pero no tenía pruebas: la reserva `Enviando`, la consulta a ARCA (`VerificarEnArcaAsync`), `ReconciliarEnviandoAsync` y el freno del lote ante un incierto.

## Qué se prueba

Un **ARCA falso** (`ArcaFalsa`, en las pruebas) responde como el WSFE: guarda lo que autoriza, exige numeración correlativa y simula cortes en dos momentos:

- **Antes de llegar**: el pedido de CAE no llega a ARCA.
- **Después de autorizar**: ARCA autoriza, pero la respuesta se pierde. Es el caso peligroso.

| Caso | Qué se exige |
|---|---|
| Sin cortes | 5 autorizadas, números 1 a 5 |
| Corte antes de llegar | Se consulta, ARCA no la tiene, queda como no emitida; al volver a emitir sale una sola vez |
| Corte después de autorizar | Se consulta, se encuentra el CAE y se registra; **no se vuelve a pedir** (5 pedidos de CAE en total) |
| Corte después de autorizar y sin red para consultar | El lote se frena (incierta); mientras no se pueda verificar, **no deja emitir**; al volver la red, verifica y sigue |
| Corte antes de llegar y sin red para consultar | Incierta; al volver la red ARCA dice que no existe y se emite una sola vez |
| Cortes alternados en 4 vueltas y una final | Nunca hay duplicados y al final se completa |

En todos los casos se exige: **una factura autorizada por cliente**, **numeración 1..n sin huecos ni repetidos** en ARCA, la **base igual a ARCA** (mismo CAE por número) y **ninguna factura en `Enviando`** al terminar.

## Toca

- `ArcaClient`: un constructor extra que recibe la conexión y la carpeta del ticket, como `DonGestionClient` en la ola 1. El constructor de siempre usa los mismos valores que antes.
- `FacturaPdfService`: un constructor extra con la carpeta de los PDF (en las pruebas, una temporal).
- **No cambia la lógica de emisión, de reconciliación ni de numeración.**

## Evidencia

- `CorteDeRedTests`: 6 pruebas, todas en verde con el código actual.
- **Las pruebas detectan errores reales** (sabotaje temporal del código, revertido después):
  1. Si ante un corte no se consulta a ARCA, fallan 4 de las 6.
  2. Si se deja emitir con comprobantes inciertos, falla 1.
  3. Si el lote sigue después de un incierto, fallan 2.
- `dotnet build` sin advertencias; `dotnet test` **177/177** (las 171 de `main` y las 6 nuevas). Las pruebas no escriben fuera de su carpeta temporal.

## Próximo paso

La prueba manual en homologación: emitir 4 o 5 facturas y cortar el Wi-Fi después de la primera "Autorizada". Al volver la red, ningún cliente tiene que tener dos facturas y la numeración tiene que ser correlativa.
