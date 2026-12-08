# Copias de seguridad automáticas y restauración

Hito: **implementado** (criterios 1 a 7 con evidencia; aprobado por la persona el 2026-12-08). Falta el camino real para *verificado*.

## Objetivo y alcance

Hoy el historial de la app vive sólo en la PC del emisor: las facturas, los CAE, la numeración y las condiciones de IVA están en `datos.db`, y los PDF en Documentos. Si la PC se rompe, las facturas siguen en ARCA, pero se pierde el historial y la protección contra duplicados del período.

Con esta feature:

- Después de **cada lote** se hace una copia automática.
- En Configuración hay un botón **"Hacer copia ahora"**.
- La carpeta de las copias se elige en Configuración. Se recomienda una carpeta de **Google Drive u OneDrive** sincronizada, para que la copia quede fuera de la PC. Por defecto es `Documentos\FacturacionLote\Copias`.
- **"Restaurar copia…"** recupera todo, con confirmación escrita (`RESTAURAR`).

**Queda afuera:** copiar las contraseñas y el certificado a otra PC. Van cifrados con DPAPI, atados al usuario de Windows y a la PC, y eso es a propósito. En una PC nueva se vuelven a escribir las contraseñas y se crea un certificado nuevo con el asistente.

## Criterios (pruebas automáticas, con carpetas temporales)

1. **La copia** es un `.zip` llamado `copia-AAAAMMDD-HHMMSS.zip` con:
   - `datos.db`, que se puede abrir y tiene los mismos datos;
   - `settings.json`;
   - los PDF, con sus subcarpetas.
2. **Con la base abierta**: la copia sale bien aunque la base esté en uso. Se usa la copia en caliente de SQLite (`BackupDatabase`), no se copia el archivo a mano.
3. **Sólo las últimas 30**: las más viejas se borran. Los archivos que no son copias, aunque estén en la misma carpeta, no se tocan.
4. **Restaurar** devuelve la base, la configuración y los PDF al estado de la copia. Antes de reemplazar, hace una copia del estado actual (`antes-de-restaurar-…zip`), para poder deshacer.
5. **Rechazar copias inválidas**: un zip sin `datos.db`, o con una base que no es de esta app, da un error claro y no cambia nada.
6. **Seguridad**: si el zip trae rutas que salen de las carpetas de la app (`../`, rutas absolutas), no se escribe nada fuera de ellas.
7. Las 171 pruebas anteriores siguen en verde.

Por el camino real (la persona, en homologación): emitir un lote y ver la copia en la carpeta elegida; restaurar una copia y ver el historial como estaba.

## Toca

- **Nuevo:** `Infrastructure/CopiaSeguridad.cs`: crear, podar y restaurar. Usa `Microsoft.Data.Sqlite`, que ya está en el proyecto, y `System.IO.Compression` de .NET. **Sin librerías nuevas.**
- `Config/AppSettings.cs`: ajuste `CarpetaCopias`, editable en pantalla. Como se edita en Configuración, `OnGuardar` lo toma del campo.
- `UI/SettingsForm.cs`: carpeta de copias y botones "Hacer copia ahora" y "Restaurar copia…". Al restaurar, la app se reinicia **sin guardar** el formulario, para no pisar la configuración restaurada.
- `UI/MainForm.cs`: la copia automática al terminar cada lote. Si falla, avisa pero no afecta al lote.
- **No toca:** la emisión, ARCA, Don Gestión ni la lógica fiscal.

## Decisiones

- **La copia lleva el `settings.json` tal cual**: los secretos ya van cifrados con DPAPI, así que la copia no expone contraseñas. En otra PC esos campos quedan vacíos y se vuelven a cargar.
- **La copia tiene datos de clientes** (nombres, CUIT, importes): la carpeta tiene que ser del emisor, por ejemplo su propio Google Drive. Nunca va al repo.
- **30 copias**: con un lote por mes son más de 2 años, y las copias manuales también cuentan.

## Evidencia

- Línea de base (2026-12-08, `43606e8`): `dotnet test` 171/171.
- **Pruebas primero** (`CopiaSeguridadTests`: 12 casos para los criterios 1 a 6). Contra esqueletos `NotImplementedException` fallaron los 12 y las 171 anteriores siguieron en verde.
- **Después del cambio**: `dotnet build` sin advertencias y `dotnet test` **183/183** (criterio 7). No quedaron temporales (`FacturacionLote-*`) en `%TEMP%`.
- Sin pruebas automáticas (se ven en el camino real): la sección de Configuración, la copia automática al terminar el lote y el reinicio después de restaurar.

## Próximo paso

La persona, en homologación: elegir la carpeta de copias, emitir un lote y ver la copia en la carpeta (y la línea "Copia de seguridad guardada" en el registro); después, "Restaurar copia…" con una copia y ver el historial como estaba.
