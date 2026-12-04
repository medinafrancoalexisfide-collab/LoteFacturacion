# Mapa del dominio

Índice para leer antes de abrir una ficha. Una línea por entidad o flujo y dónde vive. Si una feature mueve algo de acá, se corrige en el mismo cambio.

Última revisión: 2026-12-04 · commit `03eabcb` (v0.3.0). Rutas relativas a `src/FacturacionLote/`.

## Flujo principal: facturar el mes anterior

1. **Preparar el lote**: `Services/BillingService.cs` → `PrepararLoteAsync`. Trae clientes y ventas del período desde Don Gestión, calcula el período con `CalcularPeriodo` y arma una `FilaLote` por cliente. La condición de IVA sale de `ClienteConfig` y, si no hay, se sugiere desde el tipo de factura cargado en Don Gestión; si no hay dato, la fila queda pendiente.
2. **Revisar**: `UI/MainForm.cs`. La persona destilda clientes (queda guardado en `ClienteConfig.Facturar`), filtra y elige condición de IVA.
3. **Confirmar**: en producción, `UI/ConfirmacionEscrita.cs` (escribir `PRODUCCION`); en homologación, un Sí/No.
4. **Emitir**: `Services/BillingService.Emision.cs` → `EmitirLoteAsync`, secuencial. Por cada factura: reserva `Enviando` en SQLite → `ArcaClient.UltimoAutorizadoAsync` + 1 → `ArcaClient.SolicitarCaeAsync` → estado `Autorizada` o `Error`. Un corte de red deja la factura en estado incierto.
5. **Reconciliar**: `ReconciliarEnviandoAsync` consulta a ARCA (`ConsultarComprobanteAsync`) las facturas que quedaron `Enviando` antes de reintentar.
6. **PDF**: `Services/FacturaPdfService.cs` (QuestPDF + QR de ARCA). `GenerarPdfsFaltantes` completa las autorizadas sin PDF.
7. **E-mail**: `UI/EnvioEmailForm.cs` + `Services/EmailService.cs` (MailKit). Modo prueba por defecto.
8. **Historial**: `UI/HistorialForm.cs`, con filtro por estado.

## Entidades y datos

| Qué | Dónde | Notas |
|---|---|---|
| Lote | tabla `Lote` (`Infrastructure/Database.cs`) | Ambiente, fecha de emisión, período, vencimiento, cantidad |
| Factura | tabla `Factura`; DTO `Domain/FacturaRow.cs` | Estados: `Enviando`, `Autorizada`, `Error`. Importes en **centavos** (total, neto, IVA) y alícuota en puntos básicos (`AlicuotaBp`). Índice único parcial `ux_factura_activa` (Ambiente, ClienteId, PeriodoDesde) para `Enviando`/`Autorizada` |
| Preferencias por cliente | tabla `ClienteConfig` | Condición de IVA y si se factura por defecto |
| Envío de e-mail | tabla `EnvioEmail`; `Domain/EnvioEmailRow.cs`, `Domain/FilaEmail.cs` | Un registro por intento: destino real, modo, estado, error |
| Fila de la grilla | `Domain/FilaLote.cs`, `Domain/GrupoFila` | Estado de cada cliente en pantalla |
| Datos de Don Gestión | `Domain/DonGestionDtos.cs` (`ClienteDg`, `VentaDg`, `LineaVentaDg`) | Solo lectura |

## Reglas de negocio y de dominio

- **Período y vencimiento**: `BillingService.CalcularPeriodo` (1.° al último día del mes anterior; vencimiento el último día del mes de emisión). Prueba: `PeriodoTests`.
- **IVA**: `Domain/CalculoIva.cs`; alícuotas y condiciones en `Domain/Catalogos.cs`. Ids de alícuota de ARCA: 21 → 5, 10,5 → 4, 27 → 6, 5 → 8, 2,5 → 9, 0 → 3. Hay un caso conocido sin descomposición exacta (ver `PENDIENTES.md`).
- **Tipo de comprobante**: `Domain/TiposComprobante.cs` (A = 1, B = 6, C = 11; DocTipo 80; Concepto 2).
- **CUIT**: `Domain/Cuit.cs` (validación y formato).
- **E-mail**: `EmailService.AnalizarEmail` (válido/normalizado) y `DestinoReal` (decide entre la casilla de prueba y el cliente según los ajustes).

## Integraciones

| Sistema | Cliente | Notas |
|---|---|---|
| Don Gestión (API REST, OAuth2) | `Infrastructure/DonGestionClient.cs` | `ListarClientesAsync`, `ListarVentasAsync`, `ObtenerCrudoAsync`. Solo lectura. Ver "Lo que dice la API de Don Gestión" abajo |
| ARCA WSAA | `Infrastructure/ArcaClient.cs` → `ObtenerTicketAsync` | TRA firmado con el `.pfx`; el ticket (~12 h) se guarda cifrado con DPAPI: `ta_{Ambiente}_{Cuit}_wsfe.dat` |
| ARCA WSFEv1 | `ArcaClient`: `UltimoAutorizadoAsync`, `SolicitarCaeAsync`, `ConsultarComprobanteAsync` | Direcciones validadas en `Infrastructure/ArcaEndpoints.cs` |
| SMTP | `Services/EmailService.cs` | Gmail requiere contraseña de aplicación |

## Lo que dice la API de Don Gestión

Fuente: https://dongestion.com/docs/llms-full.txt, leída el 2026-12-04. Lo marcado *(a confirmar)* no está documentado con detalle y hay que verlo en una respuesta real.

- **Paginación**: `page` y `per_page`; máximo 500. `per_page=-1` **no** trae todo: devuelve páginas de 500 y hay que seguir `links.next` hasta `null` (o recorrer `meta.last_page`).
- **Encabezados**: Cloudflare exige un `User-Agent` propio (si no, 403 con HTML); sin `Accept: application/json`, un token inválido devuelve 302 en lugar de 401.
- **Límites**: 60 pedidos por minuto por usuario y 5 simultáneos por negocio (429 con `Retry-After`).
- **Token**: `expires_in` de aproximadamente un año; hay `refresh_token`.
- **Ventas** (`GET connector/api/sell`): campos `status` (`final`, `draft`), `type`, `is_quotation`, `is_suspend`, `payment_status`, `invoice_no` (número interno), `final_total`, `sell_lines`, `id_factura` *(sin documentar)*. **Ningún campo indica si la venta ya tiene CAE.**
- **Contactos** (`connector/api/contactapi`): `default_cuit`, `default_invoice_type`, `email`, `mobile`. No hay campo de condición de IVA.
- **Escritura**: se pueden crear ventas y contactos, pero **no hay endpoint para cargar el CAE o el número fiscal en una venta**. `sell-return` no emite nota de crédito en ARCA.
- **Negocio** (`GET connector/api/business-details`): `cuit`, `tipo_afip`, `punto_venta` *(a confirmar qué punto de venta representa)*.

## Seguridad y soporte

| Qué | Dónde |
|---|---|
| Ajustes y rutas; secretos cifrados con DPAPI | `Config/AppSettings.cs` (`AppSettings`, `Secretos`, `SettingsStore`, `AppPaths`) |
| Lectura segura de XML | `Infrastructure/XmlSeguro.cs` |
| Direcciones de ARCA permitidas | `Infrastructure/ArcaEndpoints.cs` |
| Registro en archivo (30 días) y ocultamiento de datos | `Infrastructure/Registro.cs`, `Infrastructure/Redactor.cs` (en `%LocalAppData%\FacturacionLote\logs`) |
| Pantalla de ajustes | `UI/SettingsForm.cs` |
| Arranque | `Program.cs` |

## Fuera del código

- **Pruebas**: `tests/FacturacionLote.Tests/` (xUnit, net10.0-windows).
- **Instalador**: `installer/instalador.ps1` + `installer/FacturacionLote.iss` (Inno Setup, autocontenido, sin firma digital).
- **CI**: `.github/workflows/ci.yml` (compila, prueba, audita paquetes), `.github/workflows/secret-scan.yml`, `.github/dependabot.yml`. CodeQL con configuración predeterminada de GitHub.
- **Documentos**: `README.md`, `SECURITY.md`, `AGENTS.md`.

## Qué no existe todavía

Notas de crédito/débito, más de una alícuota por venta, cargar las facturas emitidas de vuelta en Don Gestión, cifrado de la base, asistente de certificados.
