# Pendientes

La lista del proyecto. Las fichas de `docs/features/` enlazan acá, no crean otro backlog. Los nombres siguen la forma *acción + resultado + objeto*.

## Para verificar antes de usarlo en serio

- [x] **Confirmar que la interfaz de la v0.3 funciona en una PC real.** Lo confirmó la persona responsable (2026-12-04): en homologación emite Factura C y envía el e-mail a la casilla de prueba propia. Sobre `a6d0981` se volvió a verificar que compila sin advertencias y que `dotnet test` da 103/103.
- [x] **Traer de Don Gestión todos los clientes y ventas del mes, sin faltantes.** Integrado en el PR #11 (2026-12-04). La API devuelve como máximo 500 registros por página aunque se pida `per_page=-1` y hay que seguir `links.next`; hoy `DonGestionClient` lee solo la primera página y no avisa si faltan. Además, Cloudflare exige un `User-Agent` propio. Ficha: [docs/features/traer-todos-los-clientes-y-ventas.md](docs/features/traer-todos-los-clientes-y-ventas.md).
- [x] **Usar un punto de venta propio, distinto del que usa el facturador de Don Gestión.** Si los dos emiten con el mismo, la numeración se cruza y ARCA rechaza. `GET connector/api/business-details` expone `punto_venta`: sirve para bloquear la emisión si coinciden. **Hecho en la ola 3** ([ficha](docs/features/preparar-factura-a-y-b.md)): en producción se bloquea el lote si coincide o si no se puede leer.
- [ ] **Evitar facturar dos veces una venta que ya se facturó desde Don Gestión.** La API no indica si una venta tiene CAE (`id_factura` no está documentado: consultarlo con el soporte de Don Gestión). Mientras tanto hace falta un procedimiento de corte (desde qué mes factura esta extensión y qué ventas quedan en Don Gestión).
- [ ] **Decidir si las ventas suspendidas (`is_suspend`) entran en el total.** Hoy solo se filtra por `status` y `type`. Cambia qué ventas se facturan: es lógica fiscal.
- [x] **Separar por ambiente la condición de IVA confirmada de cada cliente.** La tabla `ClienteConfig` no distingue homologación de producción: una condición que queda confirmada por una factura de homologación (`BillingService.Emision.cs`, `GuardarCondIva`) o elegida en la grilla aparece como confirmada en producción, sin el aviso de "revisar". Resolverlo antes de probar Factura A/B en homologación (ola 3). Es lógica fiscal. **Hecho en la ola 3** ([ficha](docs/features/preparar-factura-a-y-b.md)).
- [ ] **Migrar MailKit a la versión 5** con una prueba de envío primero (el PR #4 se cerró: cambió la API de `SendAsync`).
- [ ] **Emitir Factura A y B de punta a punta en homologación.** Hace falta el certificado de homologación y un punto de venta de un Responsable Inscripto.
- [ ] **Verificar la tolerancia de ARCA al ajuste de 1 centavo del IVA.** Alrededor de 1 de cada 6 importes con IVA 21 % no se separa exacto en neto + IVA; `CalculoIva.Descomponer` deja que el IVA absorba la diferencia. Probarlo en homologación con importes de ese tipo antes de producción.
- [ ] **Revisar las direcciones de ARCA de producción** (`ArcaEndpoints`) contra la documentación oficial antes del primer lote real.
- [ ] **Probar el envío real de e-mails** solo hacia una casilla propia, nunca a clientes.

## Features candidatas

- [ ] ~~Cargar en Don Gestión las facturas emitidas~~. **No es posible por API** (revisado el 2026-12-04 en https://dongestion.com/docs/llms-full.txt): ningún endpoint permite escribir el CAE ni el número fiscal en una venta. Solo se retoma si Don Gestión agrega uno.
- [ ] Enviar las facturas por e-mail a los clientes reales. **Ya está implementado** (el e-mail se toma del cliente en Don Gestión), pero exige producción, `EmailEnviarAClientes` y escribir `ENVIAR`. Se habilita después del piloto en producción y con el ok explícito.
- [ ] Avisar por WhatsApp que la factura está disponible. Sin costo, la única vía permitida es semimanual: abrir el chat con un enlace `wa.me` y el texto armado, usando el celular (`mobile`) del cliente en Don Gestión; el PDF se adjunta a mano. La API oficial de WhatsApp Business cobra los mensajes que inicia la empresa (plantillas) y la automatización no oficial viola los términos de WhatsApp (riesgo de bloqueo del número).
- [ ] Emitir notas de crédito y de débito.
- [ ] Facturar ventas con más de una alícuota de IVA.
- [ ] Cifrar la base `datos.db` (SQLCipher) o documentar BitLocker como requisito.
- [ ] Guiar la creación del certificado y la clave dentro de la app (hoy se hace a mano en ARCA). Ola 2: [ficha](docs/features/crear-y-renovar-el-certificado-desde-la-app.md).
- [ ] Autocompletar la razón social y la condición de IVA a partir del CUIT.
- [ ] Cubrir la interfaz y las llamadas a ARCA con pruebas (hoy solo hay pruebas de lógica local).

## Mantenimiento

- [ ] Revisar de a uno los pull requests de Dependabot cuando vuelvan a aparecer (`gitleaks-action` v3, `setup-dotnet` v6, `checkout` v7): son saltos de versión mayor; el CI tiene que quedar en verde.
- [ ] Firmar digitalmente el instalador (hoy Windows muestra "protegió su equipo").
- [ ] Revisar los términos de la licencia Community de QuestPDF antes de un uso comercial.
