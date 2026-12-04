# Traer de Don Gestión todos los clientes y ventas del mes, sin faltantes

Hito: **verificado** (los 8 criterios con evidencia; *integrado* lo marca la persona)

Pendiente: [PENDIENTES.md](../../PENDIENTES.md) → "Traer de Don Gestión todos los clientes y ventas del mes, sin faltantes".

## Objetivo y alcance

Hoy `DonGestionClient` pide `per_page=-1` y lee una sola respuesta. Según la documentación de la API, eso devuelve como
máximo 500 registros y hay que seguir `links.next`. Si un negocio tiene más de 500 clientes (o ventas en el mes), los que
quedan afuera **no aparecen en el lote y nadie se entera**: una factura que no se emite, o una venta que no se suma.

Esta feature hace que la lista se arme siempre con **todas** las páginas, o que la carga falle con un mensaje claro.
Nunca una lista incompleta. Además agrega el `User-Agent` propio que pide Cloudflare.

**Queda afuera:**
- qué ventas entran en el total: el filtro por `status`, `type` e `is_suspend` no cambia;
- reintentos automáticos ante un 429;
- el refresh token;
- cualquier escritura en Don Gestión.

## Criterios

Pruebas automáticas, con respuestas de Don Gestión armadas a mano (datos inventados) y sin red:

1. Clientes en 2 páginas (500 + 3) unidas por `links.next` → la lista tiene 503 clientes, sin repetidos.
2. Lo mismo con las ventas de un período → se suman todas las ventas de las dos páginas.
3. Una sola página con `links.next = null` → mismo resultado que hoy (las pruebas existentes siguen en verde).
4. La segunda página responde con error → la carga falla con un mensaje que dice que la lista quedó incompleta. No se devuelve una lista parcial.
5. `links.next` apunta a **otro dominio** que la URL configurada → se corta sin enviar el token. Así el token no viaja a un servidor ajeno.
6. Más de un tope de páginas (por ejemplo, 200) → se corta con un error en lugar de quedar en un bucle.
7. Todo pedido lleva `User-Agent: FacturacionLote/<versión>`, sin datos del cliente.

Por el camino real (lo hace la persona, en su PC, sólo lectura contra la API; no tiene acceso a la web de Don Gestión).
Criterio ajustado con la persona el 2026-12-04:

8a. "Cargar clientes y ventas" con la rama nueva funciona contra la API real: sin errores ni 403.
8b. Las cantidades del resumen ("Clientes en Don Gestión" y "Ventas finales") son iguales con `main` y con la rama nueva.
8c. Si con `main` los clientes daban exactamente 500, la rama nueva tiene que mostrar más (el bug ya afectaba). Si dan menos, hoy no afecta.

## Toca

- `Infrastructure/DonGestionClient.cs`: recorrer las páginas, el `User-Agent` y un constructor que acepte un `HttpMessageHandler` para las pruebas. El de hoy queda igual para la app.
- `Domain/DonGestionDtos.cs`: `RespuestaLista<T>` suma `links.next` (y `meta`, si hace falta).
- `tests/FacturacionLote.Tests/`: pruebas nuevas con un handler falso, sin red.
- No toca: `BillingService`, la base, ARCA ni la UI.
- Invariantes que respeta: Don Gestión sólo lectura; nada se escribe en `%LocalAppData%` desde las pruebas.

## Decisiones

- **Se sigue `links.next`, como indica la documentación.** No se calcula el número de página: el servidor dice cuál es la siguiente.
- **`per_page=500` explícito en lugar de `-1`.** Es el máximo documentado y deja claro qué se espera.
- **Falla completa antes que lista parcial.** Una lista incompleta se ve normal y es el peor error en facturación.
- **Mismo dominio o nada.** El token Bearer sólo viaja al dominio configurado. Es el mismo criterio que `ArcaEndpoints`.
- *(a confirmar en vivo, criterio 8)* La forma exacta de `links`/`meta` en `/sell` y `/contactapi`: la documentación la muestra resumida.
- Sin librerías nuevas: `HttpClient` y `System.Text.Json` alcanzan.

## Evidencia

- Línea de base (2026-12-04, `a6d0981`): compila sin advertencias; `dotnet test` 103/103.
- El problema está en el código: `DonGestionClient.cs:109` y `:117` usan `per_page=-1` y deserializan una sola respuesta; no se manda `User-Agent`.
- Diseño aprobado por la persona el 2026-12-04.
- **Pruebas primero** (`DonGestionPaginacionTests`, 7 pruebas, una por criterio). Contra el código anterior: 6 fallan y la del criterio 3 pasa (es el comportamiento de hoy). El criterio 1 da `Expected: 503, Actual: 500`: el bug queda demostrado.
- **Después del cambio**: `dotnet build` sin advertencias; `dotnet test` **110/110** (103 anteriores + 7 nuevas).
- Criterio 8a (2026-12-04, rama nueva, API real, período noviembre 2026): la carga terminó sin errores ni 403; todas las ventas finales quedaron asociadas a un cliente. **Cumplido.**
- Criterio 8c: clientes y ventas por debajo de 500, una sola página. Hoy el bug no afectaba. **Cumplido.**
- Criterio 8b (2026-12-04): la misma carga con `main` dio las mismas cantidades de clientes y de ventas finales que la rama nueva, con el mismo resumen de facturas propuestas y control de IVA. **Cumplido.**
- CI del PR #11: build-test y gitleaks en verde.

## Próximo paso

La persona revisa y mergea el PR #11; con eso marca *integrado*.
