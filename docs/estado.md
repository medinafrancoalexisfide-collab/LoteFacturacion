# Estado del proyecto

Es lo primero que se lee al retomar. Una sola fuente: este archivo. Cada ola o sesión cierra con una nota al final.

## Hoy (2026-12-04)

- **Versión**: 0.3.0 (prototipo). Repo público con licencia MIT. Último commit al escribir esto: `03eabcb`.
- **CI**: en verde (compilación, pruebas xUnit, auditoría de paquetes, escaneo de secretos, CodeQL).
- **Seguridad del repo**: secret scanning, push protection, reporte privado de vulnerabilidades y CodeQL activados; Dependabot activo.
- **Probado contra ARCA (homologación)**: Factura C, de punta a punta, en versiones anteriores.
- **No probado**: Factura A y B contra ARCA; la interfaz de la v0.3 en ejecución (solo compila y pasa pruebas en CI); el envío real de e-mails a clientes; cualquier emisión en producción.

## Próximo paso

1. ~~Confirmar que la v0.3 funciona en homologación~~ (hecho, ver notas de cierre).
2. ~~Traer todos los clientes y ventas~~ (verificada; espera el merge del PR #11). Siguiente: que la persona apruebe el orden de las próximas olas.
3. En paralelo, sin código: conseguir el certificado de homologación y el punto de venta propio del Responsable Inscripto para la Factura A/B.

## Decisiones que esperan a la persona

- Cuándo y cómo habilitar Factura A/B (depende del certificado de homologación de un Responsable Inscripto).
- Si se carga o no la factura emitida de vuelta en Don Gestión, y con qué autorización.
- Cuándo pasar a producción (solo con el ok explícito).

## Notas de cierre

- **2026-12-04**: se agregan `AGENTS.md`, `CLAUDE.md`, este estado, el mapa del dominio y los pendientes para trabajar con FDD. Sin cambios de código.
- **2026-12-04**: revisión del repo y de la API de Don Gestión. Sobre `a6d0981`: compila sin advertencias y `dotnet test` da 103/103. La persona confirma que la v0.3 emite Factura C y envía e-mails a su casilla de prueba en homologación. Se suman a `PENDIENTES.md` la paginación de Don Gestión, el punto de venta propio, las ventas ya facturadas en Don Gestión y las ventas suspendidas; "cargar facturas en Don Gestión" queda como no posible por API. Primera ficha abierta (hito *diseñado*, espera aprobación): [traer todos los clientes y ventas](features/traer-todos-los-clientes-y-ventas.md).
- **2026-12-04, ola 1 cerrada (verificada)**: [traer todos los clientes y ventas](features/traer-todos-los-clientes-y-ventas.md). Pruebas primero (6 de 7 fallaban: 500 de 503), después 110/110. Contra la API real, la carga funciona sin errores y da las mismas cantidades que `main`. Espera el merge del PR #11.
- **Pull requests abiertos (recomendación, decide la persona)**: #9 (Dependabot mensual y agrupado), #8 (Test.Sdk 18, solo pruebas) y #7 (QuestPDF, parche) → mergear. #6 (QRCoder 1.9) → mergear después de escanear el QR de un PDF de homologación. #5 (Sqlite 11, arrastra SQLitePCLRaw 3.x) → cerrar: .NET 10 es LTS. #4 (MailKit 5) → cerrar por ahora: CI falla porque cambió la API de `SendAsync`; migrarlo en una feature propia.
