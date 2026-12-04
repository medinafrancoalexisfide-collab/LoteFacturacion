# Crear, importar y renovar el certificado de ARCA desde la app, con aviso de vencimiento

Hito: **implementado** (criterios 1 a 9 con evidencia; falta el criterio 10, por el camino real, para *verificado*)

Ola 2 del [plan](../estado.md). Pendiente: [PENDIENTES.md](../../PENDIENTES.md) → "Guiar la creación del certificado y la clave dentro de la app".

## Objetivo y alcance

Hoy, para tener el `.pfx` que pide Configuración, hay que hacer tres cosas a mano:
1. Crear la clave y el pedido (CSR) con OpenSSL por línea de comandos.
2. Subir el CSR a ARCA y bajar el `.crt`.
3. Volver a OpenSSL para juntar todo en un `.pfx` con contraseña.

Es el paso más difícil de configurar y se repite cada vez que el certificado vence. Si vence sin aviso, ARCA rechaza el
login y ese día no se puede facturar.

Con esta feature, la persona:
1. Aprieta **"Crear pedido de certificado"** en Configuración. La app genera la clave y el CSR, guarda la clave cifrada y deja el CSR en un archivo.
2. Sube el CSR en ARCA y asocia el certificado al servicio de facturación (wsfe). **Esto sigue siendo manual**, porque ARCA exige la clave fiscal.
3. Aprieta **"Importar certificado de ARCA"** y elige el `.crt` descargado. La app lo junta con la clave y queda lista para facturar.
4. Ve arriba, junto al cartel de ambiente, **cuándo vence el certificado**, con un aviso cuando falta poco.

Renovar es repetir los pasos 1 a 3. El certificado anterior sigue funcionando hasta que se importa el nuevo.

**Queda afuera:**
- automatizar los pasos dentro de la web de ARCA;
- firmar o cambiar el instalador;
- borrar el `.pfx` que ya se use hoy, que sigue funcionando igual.

## Criterios

Pruebas automáticas, sin red y sin certificados reales. La "ARCA" de las pruebas es una autoridad certificante de prueba creada en memoria.

1. "Crear pedido" con CUIT `20123456786`, razón social y alias genera un CSR válido (firma correcta) con el formato que pide ARCA: `C=AR`, `O=<razón social>`, `CN=<alias>`, `serialNumber=CUIT 20123456786`, RSA de 2048 bits y SHA-256.
2. La clave privada queda guardada **cifrada con DPAPI**. El archivo no contiene la clave en texto (ni `PRIVATE KEY` ni la clave en DER).
3. Importar el `.crt` que firmó la autoridad de prueba a partir de ese CSR, en formato PEM o DER, deja un certificado con clave privada. Con él, la firma del pedido de login de ARCA (`FirmarTra`) funciona y se puede verificar.
4. Importar un `.crt` que **no corresponde** a la clave pendiente, o con otro CUIT, da un error claro. El certificado que estaba en uso no se toca.
5. Renovación: con un certificado en uso y un pedido nuevo pendiente, el de uso sigue firmando hasta que se importa el nuevo. Después firma el nuevo.
6. Certificados separados por ambiente: crear o importar en homologación no cambia el de producción, y al revés.
7. Aviso de vencimiento: con más de 30 días, texto normal (`Certificado: vence el dd/mm/aaaa`). Con 30 días o menos, naranja con los días que faltan. Vencido, rojo con `VENCIDO`. Sin certificado, `Sin certificado`.
8. Compatibilidad: si hay un `.pfx` configurado como hoy (ruta y contraseña), se sigue usando igual. Las pruebas existentes siguen en verde.
9. Las pruebas no escriben en `%LocalAppData%`: la carpeta del certificado se inyecta.

Por el camino real (lo hace la persona, **sólo homologación**):

10. Crear el pedido en la app, subirlo en el servicio de certificados de homologación de ARCA (WSASS), importar el `.crt` y apretar **"Probar conexión con ARCA"**. La app hace el login (WSAA) y consulta el último comprobante autorizado del punto de venta. Es una consulta: no emite nada. Muestra el número sin error.

## Toca

- **Nuevo:** `Infrastructure/CertificadoArca.cs`. Crear el CSR, guardar y leer la clave y el certificado cifrados, importar el `.crt` y calcular el estado de vencimiento. Sólo usa `System.Security.Cryptography` de .NET: **sin OpenSSL ni librerías nuevas**.
- `Infrastructure/ArcaClient.cs` → `FirmarTra`: usa el certificado guardado del ambiente; si no hay, el `.pfx` de hoy.
- `Config/AppSettings.cs` (`AppPaths`): carpeta de certificados por ambiente. `EstaCompleta` acepta el certificado guardado o el `.pfx`.
- `UI/SettingsForm.cs`: botones "Crear pedido de certificado", "Importar certificado de ARCA" y "Probar conexión con ARCA". **Invariante de `AGENTS.md`:** el formulario reconstruye `AppSettings` desde cero, así que todo ajuste nuevo hay que conservarlo en `OnGuardar`.
- `UI/MainForm.cs`: el aviso de vencimiento junto al cartel de ambiente.
- `tests/FacturacionLote.Tests/`: pruebas nuevas con una autoridad certificante de prueba en memoria.
- **No toca:** lógica fiscal, la base, la emisión ni Don Gestión.

## Decisiones

- **.NET genera la clave y el CSR** (`RSA.Create(2048)` + `CertificateRequest`). Es gratis, viene con el SDK y evita instalar OpenSSL.
- **La clave nunca sale de la PC ni se guarda en texto**: se guarda cifrada con DPAPI (`Secretos.ProtegerBytes`), igual que el ticket de ARCA. El `.pfx` ya no necesita contraseña, así que hay un secreto menos para recordar. **Límite:** DPAPI ata la clave al usuario de Windows y a la PC. Si cambian de PC, se crea un certificado nuevo. Es el mismo límite que ya tienen las contraseñas guardadas.
- **Un certificado por ambiente** (homologación y producción), para que probar en homologación nunca toque el de producción.
- **El `.pfx` de hoy sigue funcionando**, para no romper una configuración que ya anda.
- **Aviso a los 30 días.** *(Inferido: los certificados de ARCA duran unos 2 años; confirmarlo en la web de ARCA.)*
- **"Probar conexión" sólo consulta** (`FECompUltimoAutorizado`): no emite.
- **Revisión cruzada.** Es código de seguridad (clave privada): antes de mergear, una revisión de seguridad aparte del cambio (`/security-review`).
- *(A confirmar en el camino real)* El formato exacto del sujeto del CSR que acepta ARCA: se sigue el de su guía de certificados (`/C=AR/O=…/CN=…/serialNumber=CUIT …`).

## Evidencia

- Línea de base (2026-12-04, `c2c4f0a`): `dotnet test` 110/110.
- Hoy el certificado sólo se lee de un `.pfx` con contraseña (`ArcaClient.cs:133-137`, `SettingsForm.cs:88-93`).
- Diseño aprobado por la persona el 2026-12-04.
- **Pruebas primero** (`CertificadoArcaTests`: 13 métodos, 17 casos, para los criterios 1 a 9). Primero se dejaron sólo los esqueletos de las firmas (lanzaban `NotImplementedException`): los 17 casos fallaron y las 110 pruebas anteriores siguieron en verde.
- En la primera corrida con el código fallaron 8 casos por un error de la **ayuda** de las pruebas (la autoridad de prueba no indicaba el padding RSA al firmar). Se corrigió la ayuda; lo que exige cada prueba no cambió.
- **Después del cambio**: `dotnet build` sin advertencias; `dotnet test` **127/127**.
- Criterio 9, comprobado aparte: después de correr las pruebas no existe `%LocalAppData%\FacturacionLote\certificados` y no quedan carpetas temporales.
- Interfaz (sin pruebas automáticas, se ve en el criterio 10): en Configuración, la fila "Certificado desde la app" con el estado y los botones "Crear pedido…", "Importar certificado de ARCA…" y "Probar conexión con ARCA"; en la pantalla principal, el aviso de vencimiento junto al cartel de ambiente.
- Criterio 10 (camino real, homologación): **sin correr**.

## Próximo paso

1. Revisión de seguridad del cambio (`/security-review`).
2. La persona corre el criterio 10 en homologación: crear el pedido, subirlo en WSASS con su clave fiscal, importar el `.crt` y "Probar conexión con ARCA". Ahí se confirma también el formato del sujeto del CSR.
