# Preparar la Factura A y B para producción, y cambiar de ambiente desde la app

Hito: **verificado** (criterios 1 a 7 y la ola 4 en homologación, 2026-12-08). *Integrado* lo marca la persona al mergear el PR #17.

Ola 3 del [plan](../estado.md). Pendientes: [PENDIENTES.md](../../PENDIENTES.md) → "Separar por ambiente la condición de IVA", "Usar un punto de venta propio".

## Objetivo y alcance

El emisor real es Responsable Inscripto: emite Factura A (a Responsables Inscriptos) y B (al resto), siempre al 21 %. Hasta ahora sólo se probó la Factura C en homologación. Antes de usarla en producción faltan cuatro cosas:

1. **Condición de IVA por ambiente.** Hoy `ClienteConfig` guarda una sola condición por cliente. La que queda confirmada al emitir en homologación aparece como confirmada en producción, sin el aviso de "revisar".
2. **Punto de venta propio.** El facturador de Don Gestión ya emite con su punto de venta. Si la app usara el mismo, se cruzaría la numeración. `GET connector/api/business-details` expone `punto_venta`.
3. **Prueba del pedido a ARCA para A, B y C.** Hoy el XML de `FECAESolicitar` no tiene prueba.
4. **Cambiar de ambiente desde la app**, sin editar `settings.json` (pedido de la persona, 2026-12-08).

**Queda afuera:** notas de crédito, Factura B a consumidores finales sin CUIT (hoy esas filas quedan bloqueadas como "Sin CUIT válido"), otras alícuotas y la emisión real.

## Criterios (pruebas automáticas, sin red)

1. **Condición de IVA separada por ambiente.** Lo guardado en homologación no aparece en producción, y al revés.
2. **Migración.** Una base con condiciones guardadas en `ClienteConfig` las conserva como de **homologación**, porque producción nunca se usó. En producción esos clientes arrancan con la condición que sugiere Don Gestión, marcada "revisar". La selección "facturar sí/no" sigue siendo una sola (no es dato fiscal).
3. **Punto de venta, en producción.** Si el punto de venta de Configuración es igual al de Don Gestión, el lote queda bloqueado entero con un mensaje claro. Si Don Gestión no informa su punto de venta, o no se lo puede leer, también se bloquea: **no se adivina**. En homologación sólo se avisa y no se bloquea, porque ahí se usan puntos de venta de prueba.
4. **El mismo control en la emisión.** `EmitirLoteAsync` no emite en producción si al preparar el lote no se pudo confirmar que el punto de venta es distinto. Es la única puerta al CAE, así que el control va también ahí.
5. **El XML de `FECAESolicitar`** (se separa en un método puro, sin cambiar lo que envía):
   - **A**: `CbteTipo` 1, `CondicionIVAReceptorId` 1, `ImpNeto` + `ImpIVA` = `ImpTotal`, y el nodo `Iva` con `Id` 5 (21 %), `BaseImp` = neto e `Importe` = IVA.
   - **B**: `CbteTipo` 6, `CondicionIVAReceptorId` 5, con el mismo detalle de IVA.
   - **C**: `CbteTipo` 11, sin nodo `Iva`, `ImpIVA` 0 e `ImpNeto` = `ImpTotal`.
   - Los importes siempre con punto decimal y 2 decimales, cualquiera sea la configuración regional de Windows.
6. **Cambio de ambiente** (función pura, con su prueba): pasar a producción exige escribir `PRODUCCION` exactamente; con cualquier otro texto no cambia. Volver a homologación no pide nada.
7. Las 142 pruebas anteriores siguen en verde.

Por el camino real (la persona, **ola 4**, sólo homologación): emitir una Factura A y una B con ventas reales de Don Gestión y revisar el PDF y el QR. Homologación acepta A con el CUIT monotributista de la persona (ver Evidencia).

## Toca

- `Infrastructure/Database.cs`: tabla nueva `ClienteCondIva (Ambiente, ClienteId, CondIva)` con su migración. `CondicionesIva` y `GuardarCondIva` reciben el ambiente.
- `Services/BillingService.cs` y `BillingService.Emision.cs`, y `UI/MainForm.cs` (donde se guarda la condición elegida en la grilla): pasan el ambiente. Control del punto de venta al preparar y al emitir.
- `Infrastructure/DonGestionClient.cs` y `Domain/DonGestionDtos.cs`: leer `business-details`.
- `Infrastructure/ArcaClient.cs`: el XML se arma en un método aparte (`ArmarFecaeSolicitar`) **sin cambiar su contenido**.
- `UI/MainForm.cs`: botón "Cambiar a producción…" o "Volver a homologación" junto al cartel de ambiente.
- `AGENTS.md`: actualizar la regla 2 de la constitución.
- **No toca:** cómo se elige el tipo de factura, el cálculo del IVA, la numeración ni la protección contra duplicados.

## Decisiones

- **Las condiciones viejas pasan a homologación.** Producción nunca se usó, así que no se pierde nada, y en producción cada cliente se revisa una vez.
- **Punto de venta:** se bloquea en producción y se avisa en homologación. Si no se puede saber, se bloquea, como con la condición de IVA: un error fiscal es peor que una fila pendiente. *(Visto en la ola 4: `business-details` devuelve un número. Que sea el del facturador de Don Gestión se confirma mirando el número de una factura hecha en Don Gestión, que empieza con el punto de venta.)*
- **Cambio de ambiente (cambia la regla 2 de la constitución, con el OK de la persona).**
  - Hoy dice que producción se activa editando `settings.json`. Pasa a decir que se activa **desde la pantalla principal escribiendo `PRODUCCION`**, o editando `settings.json`.
  - Se mantiene el resto: arranca en homologación hasta que alguien lo cambie, el cartel rojo, la confirmación `PRODUCCION` en cada lote y el certificado por ambiente.
  - El envío real de e-mails a clientes **sigue sólo en `settings.json`**: es otra decisión y espera el piloto.
- **Alícuota:** el 21 % de Configuración. El emisor confirmó que es siempre 21 % (2026-12-08), y el control "IVA coincide" que ya existe avisa si Don Gestión dice otra cosa.

## Evidencia

- Línea de base (2026-12-08, `fb43378`): `dotnet test` 142/142.
- La persona emitió una **Factura A en homologación** con su CUIT monotributista y con el código actual de `main` (2026-12-08): ARCA homologación **no** controla que el emisor sea Responsable Inscripto. El riesgo de la ola 4 queda descartado: se puede probar con ese CUIT.

- Diseño aprobado por la persona el 2026-12-08, incluido el cambio de la regla 2 de la constitución.
- **Pruebas primero** (`FacturaAyBTests`: 29 casos para los criterios 1 a 6). Contra esqueletos `NotImplementedException` fallaron los 29 y las 142 anteriores siguieron en verde.
- **Después del cambio**: `dotnet build` sin advertencias y `dotnet test` **171/171** (criterio 7).
- El XML de `FECAESolicitar` se movió a `ArmarFecaeSolicitar` **sin cambios**: el texto, comparado línea por línea con `main`, es idéntico; sólo el bloque `Auth` llega armado desde afuera (`Auth(token, sign)`, igual que antes).
- Sin pruebas automáticas (se ven en la ola 4): el botón de ambiente de la pantalla principal, el cartel del punto de venta en producción y la columna Estado "Bloqueada: punto de venta".
- **Ola 4, primera parte** (2026-12-08, la persona, homologación): emitió Factura A y Factura B sin problemas; el botón "Cambiar a producción…" (escribiendo `PRODUCCION`) y "Volver a homologación" funcionaron. Don Gestión **sí informa** `punto_venta` en `business-details` (un número distinto del de la app), así que el control funciona con la API real. El QR lleva a la página de verificación de ARCA, que da error con comprobantes de homologación (consulta la base de producción): la validez se confirma con la primera factura real. Los PDF de A y B muestran el IVA 21 % y el total (confirmado por la persona).

## Próximo paso

1. Revisión de seguridad y PR.
2. **Ola 4** (la persona, homologación):
   - emitir una Factura A y una B con ventas reales de Don Gestión;
   - revisar el PDF y el QR;
   - mirar en el registro qué punto de venta informa Don Gestión;
   - probar el botón de ambiente (pasar a producción, volver a homologación, **sin emitir en producción**).
