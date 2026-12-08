# Estado del proyecto

Es lo primero que se lee al retomar. Una sola fuente: este archivo. Cada ola o sesión cierra con una nota al final.

## Hoy (2026-12-04)

- **Versión**: 0.3.0 (prototipo). Repo público con licencia MIT. Último commit al escribir esto: `c2c4f0a`.
- **CI**: en verde (compilación, pruebas xUnit, auditoría de paquetes, escaneo de secretos, CodeQL). `dotnet test`: 110/110.
- **Seguridad del repo**: secret scanning, push protection, reporte privado de vulnerabilidades y CodeQL activados; Dependabot mensual y agrupado.
- **Probado contra ARCA (homologación)**: Factura C de punta a punta y envío de e-mail a la casilla de prueba (confirmado por la persona, 2026-12-04).
- **Probado contra la API real de Don Gestión** (sólo lectura): carga de clientes y ventas con paginación (ola 1).
- **No probado**: Factura A y B contra ARCA; el envío real de e-mails a clientes; cualquier emisión en producción.

## Plan de olas (aprobado por la persona el 2026-12-04)

Una ola por vez; aceptar una habilita la siguiente. Sólo la próxima se detalla en su ficha.

| Ola | Resultado | Estado |
|---|---|---|
| 1 | [Traer de Don Gestión todos los clientes y ventas, sin faltantes](features/traer-todos-los-clientes-y-ventas.md) | **integrada** (PR #11) |
| 2 | [Crear, importar y renovar el certificado de ARCA desde la app, con aviso de vencimiento](features/crear-y-renovar-el-certificado-desde-la-app.md) | verificada (PR #16, espera merge) |
| 3 | [Preparar la Factura A/B](features/preparar-factura-a-y-b.md): condición de IVA separada por ambiente, bloqueo si el punto de venta es el de Don Gestión, pruebas del flujo de emisión | implementada; falta probar en homologación (ola 4) |
| 4 | Emitir Factura A y B en homologación de punta a punta, con el ajuste de centavos | pendiente (necesita olas 2 y 3) |
| — | Piloto en producción | sólo con el ok explícito del responsable del cliente |
| 5+ | Notas de crédito; e-mail real a clientes; aviso por WhatsApp semimanual | después del piloto |

## Próximo paso

1. Aprobar la ficha de la ola 2.
2. En paralelo, sin código: que el responsable del cliente cree en ARCA un punto de venta "Web Services" propio para esta extensión.

## Decisiones que esperan a la persona

- Cuándo pasar a producción (solo con el ok explícito).
- Si las ventas suspendidas (`is_suspend`) entran en el total (ver `PENDIENTES.md`).

## Notas de cierre

- **2026-12-04**: se agregan `AGENTS.md`, `CLAUDE.md`, este estado, el mapa del dominio y los pendientes para trabajar con FDD. Sin cambios de código.
- **2026-12-04**: revisión del repo y de la API de Don Gestión. Sobre `a6d0981`: compila sin advertencias y `dotnet test` da 103/103. La persona confirma que la v0.3 emite Factura C y envía e-mails a su casilla de prueba en homologación. Se suman a `PENDIENTES.md` la paginación de Don Gestión, el punto de venta propio, las ventas ya facturadas en Don Gestión y las ventas suspendidas; "cargar facturas en Don Gestión" queda como no posible por API. Primera ficha abierta (hito *diseñado*, espera aprobación): [traer todos los clientes y ventas](features/traer-todos-los-clientes-y-ventas.md).
- **2026-12-04, ola 1 cerrada (verificada)**: [traer todos los clientes y ventas](features/traer-todos-los-clientes-y-ventas.md). Pruebas primero (6 de 7 fallaban: 500 de 503), después 110/110. Contra la API real, la carga funciona sin errores y da las mismas cantidades que `main`. Espera el merge del PR #11.
- **Pull requests abiertos (recomendación, decide la persona)**: #9 (Dependabot mensual y agrupado), #8 (Test.Sdk 18, solo pruebas) y #7 (QuestPDF, parche) → mergear. #6 (QRCoder 1.9) → mergear después de escanear el QR de un PDF de homologación. #5 (Sqlite 11, arrastra SQLitePCLRaw 3.x) → cerrar: .NET 10 es LTS. #4 (MailKit 5) → cerrar por ahora: CI falla porque cambió la API de `SendAsync`; migrarlo en una feature propia.
- **2026-12-04, ola 1 integrada**: la persona mergeó el PR #11. Plan de olas aprobado. Pull requests: #7, #8 y #9 mergeados con su ok (CI de `main` en verde, 103/103 antes del #11); #4 (MailKit 5) y #5 (Sqlite 11) cerrados con su motivo; ramas mergeadas borradas. Abiertos: #12 (acciones de GitHub en versión mayor) y #13 (paquetes menores, incluye QRCoder 1.9 y reemplaza al #6).
