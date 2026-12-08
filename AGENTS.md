# AGENTS.md: reglas del proyecto

Extensión de escritorio (Windows, WinForms, .NET 10, SQLite) que lee las ventas del mes anterior desde la API de Don Gestión y emite las facturas electrónicas por lote en ARCA (WSAA + WSFEv1, SOAP escrito a mano).
Estado actual: prototipo v0.3. Ver [docs/estado.md](docs/estado.md) antes de empezar.

## Cómo se trabaja acá

- Metodología: **FDD** (skill `fdd`). Una ficha corta por feature en `docs/features/`, mapa del dominio en [docs/dominio.md](docs/dominio.md), estado en [docs/estado.md](docs/estado.md), pendientes en [PENDIENTES.md](PENDIENTES.md).
- Un cambio puntual y claro no necesita ficha, pero tampoco se sale de estas reglas.
- Hitos: diseñado → implementado → verificado → **integrado**. El último lo marca la persona, nunca el agente.
- Lo afirmado sin evidencia cuenta como no hecho. Evidencia = prueba que corrió, con su condición, o la salida observada contra homologación.
- Si el trabajo toca el mismo componente que otra feature, se mira primero qué más lo usa (quién lo llama, qué prueba lo cubre).

## Comandos

```
dotnet build
dotnet test                              # solo en Windows (usa DPAPI)
dotnet run --project src/FacturacionLote
```

`global.json` fija el SDK 10.0.x. La integración continua (GitHub Actions, windows-latest) compila, corre las pruebas, audita paquetes y escanea secretos; tiene que quedar en verde.

## Constitución (no se rompe, por chico que sea el cambio)

1. **Nada irreversible sin el ok explícito de la persona responsable**: emitir en producción, enviar e-mails reales a clientes, crear o modificar ventas en Don Gestión, cambiar credenciales productivas, publicar. El agente propone y espera.
2. **Siempre arranca en homologación.** Producción es deliberada: se activa con "Cambiar a producción…" en la pantalla principal escribiendo `PRODUCCION` (o editando `settings.json`), y cada lote vuelve a exigir escribir `PRODUCCION` (`ConfirmacionReforzada`). Volver a homologación no pide nada. *(Cambiada con el OK de la persona el 2026-12-08; antes sólo se podía editando `settings.json`.)*
3. **E-mails**: por defecto todo va a la casilla de prueba. El envío real exige `UsarProduccion` y `EmailEnviarAClientes` en `true` y escribir `ENVIAR`.
4. **Este repositorio es público.** No hay credenciales, certificados, CUIT reales, datos de clientes, nombres de clientes ni capturas con datos reales; ni en el código, ni en las pruebas, ni en los mensajes de commit, ni en issues o pull requests. Los ejemplos usan datos inventados.
5. **Secretos**: contraseñas, client secret y ticket de ARCA se guardan cifrados con DPAPI (`Secretos`). Nunca en texto plano ni en el registro.
6. **Entradas de afuera**: XML solo por `XmlSeguro.Parsear` (sin DTD); direcciones de ARCA solo por `ArcaEndpoints.Resolver`; SQL siempre con parámetros; todo texto que va al archivo de registro pasa por `Redactor`.
7. **Dinero en enteros** (centavos) o `decimal`, nunca `float`/`double`.
8. **Lo mínimo necesario**: antes de agregar una librería o un mecanismo, mirar si el repo o la biblioteca estándar ya lo resuelven. La lógica riesgosa (dinero, seguridad, parsers, fechas fiscales) lleva su prueba.
9. **Si no se sabe si un efecto externo ocurrió** (por ejemplo, un CAE tras un corte de red), se consulta a ARCA (`ConsultarComprobanteAsync`) antes de repetirlo.
10. **Verificar en vivo antes de afirmar**: lo que depende de ARCA se prueba contra homologación; "compila y pasan las pruebas" no prueba que ARCA lo acepte.

## Decisiones cerradas (no se reabren sin la persona)

| Tema | Decisión | Por qué |
|---|---|---|
| Plataforma | WinForms, .NET 10, Windows x64, un solo usuario | La usa una persona en una PC; el instalador es autocontenido |
| Datos locales | SQLite en `%LocalAppData%\FacturacionLote\datos.db`, sin cifrar por ahora | Simple y portable; cifrarla (SQLCipher) está en pendientes |
| ARCA | SOAP escrito a mano, sin librería externa de ARCA | Control total del XML y de las respuestas |
| Don Gestión | Solo lectura (API REST, OAuth2) | No se escribe en el sistema del cliente sin autorización |
| Duplicados | Reserva `Enviando` en SQLite **antes** de llamar a ARCA + índice único parcial `ux_factura_activa` (Ambiente, ClienteId, PeriodoDesde) | Un corte de red no puede duplicar una factura |
| Emisión | Estrictamente secuencial | La numeración de ARCA es correlativa |
| Período | Del 1.° al último día del mes anterior; vencimiento el último día del mes de emisión | Regla de negocio acordada |
| Tipo de factura | Monotributista: C (11). Responsable Inscripto: A (1) o B (6) según la condición de IVA del cliente | Regla fiscal |
| Condición de IVA del cliente | Si no hay dato, la fila queda pendiente: el programa no adivina | Un error fiscal es peor que una fila pendiente |
| IVA | Una alícuota por venta; si el total no se separa exacto en neto + IVA, el IVA absorbe la diferencia de centavos (`CalculoIva.Descomponer`) | Tolerancia de ARCA **sin verificar** (ver pendientes) |
| Confirmación en producción | Escribir `PRODUCCION` (una vez por lote) y `ENVIAR` para e-mails reales; `ConfirmacionReforzada` = `false` vuelve al Sí/No | Evita el "Sí" apretado por costumbre |
| Pruebas | xUnit, solo lógica local; no llaman a ARCA ni a Don Gestión | Deterministas y sin credenciales |
| Licencia | MIT; los PDF usan QuestPDF Community | Revisar sus términos antes de uso comercial |

**Invariantes con una sola puerta**

- `ArcaClient.SolicitarCaeAsync` solo se llama desde `BillingService.EmitirLoteAsync`; ninguna otra ruta pide un CAE.
- Los secretos solo entran y salen del disco por `Secretos` (`Proteger`/`Desproteger`, `ProtegerBytes`/`DesprotegerBytes`).
- Los valores de `AppSettings` que no se editan en pantalla (`ArcaUrlWsaa`, `ArcaUrlWsfe`, `ConfirmacionReforzada`) deben conservarse en `SettingsForm.OnGuardar`, porque el formulario reconstruye `AppSettings` desde cero.

## Estilo

- Idioma del código y de los textos de la interfaz: español (nombres de dominio fiscal como en ARCA).
- Archivos `.cs`, `.iss` y `.ps1`: UTF-8 con BOM y CRLF. `.csproj`, `.props` y `.slnx`: CRLF sin BOM. `.gitattributes` normaliza el resto.
- Comentarios XML en `Directory.Build.props` y `.csproj` **sin** doble guion (`--`): rompe la compilación.
