# Crear, importar y renovar el certificado de ARCA desde la app, con aviso de vencimiento

Hito: **verificado** (criterios 1 a 15; el 10 por el camino real en homologación, 2026-12-08). *Integrado* lo marca la persona al mergear el PR #16.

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

## Ampliación "en pocos clics" (criterios 11 a 15)

Pedido de la persona (2026-12-04): que el cliente sienta que lo hace con simples clics. Los pasos en la web de ARCA siguen siendo manuales, porque piden la clave fiscal. **No se automatiza la web de ARCA**: habría que guardar la clave fiscal, se rompe cuando ARCA cambia su página y puede ir contra sus condiciones de uso. Lo que sí hace la app es guiar y ahorrar todo lo demás.

**Cómo se ve:** en Configuración, los tres botones sueltos se reemplazan por uno solo, **"Configurar certificado de ARCA…"**, que abre un asistente de 3 pasos con "Siguiente" y "Atrás":

1. **Crear el pedido.** Muestra el CUIT y la razón social. Con un clic genera la clave y el pedido, guarda el `.csr` en Documentos y **copia el texto del pedido al portapapeles**.
2. **Ir a ARCA.** El botón **"Abrir ARCA"** abre en el navegador WSASS en homologación y el ingreso con clave fiscal en producción. Debajo, los pasos cortos: si ARCA pide la clave fiscal y deja en el inicio, volver a apretar "Abrir ARCA" o buscar el servicio desde el inicio; pegar el pedido (Ctrl+V) y descargar el certificado.
3. **Importar.** Al entrar a este paso, la app **busca sola en Descargas** un certificado que corresponda al pedido. Si lo encuentra, muestra "Encontré el certificado descargado el dd/mm. ¿Lo uso?". Si no lo encuentra, se elige el archivo a mano. Después de importar, **prueba la conexión sola** y muestra "Listo, ya podés facturar" o el error en palabras simples.

Si se cierra el asistente a mitad de camino, el pedido queda pendiente. Al volver a abrirlo, arranca en el paso 3.

Criterios (pruebas automáticas, sin red y sin tocar la carpeta Descargas real):

11. **Buscar en Descargas**: entre varios archivos de una carpeta, encuentra el certificado que corresponde al pedido pendiente (PEM o DER) y devuelve el más nuevo si hay más de uno. Ignora los certificados de otra clave o de otro CUIT, los archivos dañados, los de más de 64 KB y las extensiones que no son `.crt`, `.cer` o `.pem`. Si no hay pedido pendiente, no devuelve nada.
12. **Buscar no importa**: la búsqueda sólo devuelve la ruta. No modifica el certificado en uso ni el pedido pendiente.
13. **Página de ARCA**: la dirección que abre "Abrir ARCA" es https y de un dominio oficial (`afip.gob.ar` o `arca.gob.ar`). En homologación es WSASS (`https://wsass-homo.afip.gob.ar/wsass/portal/main.aspx`, confirmada por la persona el 2026-12-08); en producción, el ingreso con clave fiscal. Si no hay sesión iniciada, ARCA pide la clave fiscal y deja en el inicio: los pasos del asistente dicen que se vuelva a apretar "Abrir ARCA".
14. **Paso en el que arranca el asistente**: sin pedido pendiente arranca en el paso 1, y con pedido pendiente en el paso 3. Es una función pura y tiene su prueba.
15. Las pruebas de los criterios 1 a 9 siguen en verde.

Decisiones de la ampliación:

- **Sin librerías nuevas**: es WinForms, `Clipboard` y `Process.Start` con `UseShellExecute`, que el repo ya usa para abrir carpetas y PDF.
- **La carpeta Descargas** es `%USERPROFILE%\Downloads`. Si no existe, se elige el archivo a mano.
- **Nunca se importa sin preguntar**, aunque el certificado coincida.
- **Las direcciones de la web de ARCA** son constantes en el código, una por ambiente, y **se confirman en el criterio 10**. No pasan por `ArcaEndpoints.Resolver`, porque no son servicios a los que llama la app sino páginas para el navegador.
- **"Probar conexión" queda también como botón suelto** en Configuración, para revisar más adelante sin entrar al asistente.
- *(Agregado al implementar)* **"Pegar certificado copiado"** en el paso 3: en WSASS de homologación, ARCA puede mostrar el certificado como texto en lugar de bajarlo como archivo. Pegarlo usa el mismo `Importar` (PEM, criterio 3) y el mismo límite de tamaño. *A confirmar en el criterio 10.*
- *(Agregado al implementar)* Al apretar "Crear pedido", el asistente guarda el `.csr` sin preguntar dónde (`Documentos\FacturacionLote\pedido-certificado-<ambiente>.csr`) y pasa solo al paso 2: un clic menos.

## Toca

- **Nuevo:** `Infrastructure/CertificadoArca.cs`. Crear el CSR, guardar y leer la clave y el certificado cifrados, importar el `.crt` y calcular el estado de vencimiento. Sólo usa `System.Security.Cryptography` de .NET: **sin OpenSSL ni librerías nuevas**.
- `Infrastructure/ArcaClient.cs` → `FirmarTra`: usa el certificado guardado del ambiente; si no hay, el `.pfx` de hoy.
- `Config/AppSettings.cs` (`AppPaths`): carpeta de certificados por ambiente. `EstaCompleta` acepta el certificado guardado o el `.pfx`.
- `UI/SettingsForm.cs`: botones "Crear pedido de certificado", "Importar certificado de ARCA" y "Probar conexión con ARCA". **Invariante de `AGENTS.md`:** el formulario reconstruye `AppSettings` desde cero, así que todo ajuste nuevo hay que conservarlo en `OnGuardar`.
- `UI/MainForm.cs`: el aviso de vencimiento junto al cartel de ambiente.
- *(Ampliación)* **Nuevo:** `UI/AsistenteCertificadoForm.cs`, el asistente de 3 pasos. En `CertificadoArca.cs`: buscar el certificado que corresponde en una carpeta, la dirección de la web de ARCA por ambiente y el paso inicial del asistente. `SettingsForm.cs`: un botón que abre el asistente, en lugar de "Crear pedido…" e "Importar…".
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
- **Ampliación** (aprobada por la persona el 2026-12-08). Pruebas primero en `CertificadoAsistenteTests`: 9 métodos y 15 casos para los criterios 11 a 14. Contra esqueletos `NotImplementedException` fallaron los 15 y las 127 anteriores siguieron en verde.
- Después del cambio: `dotnet build` sin advertencias y `dotnet test` **142/142** (criterio 15). Las pruebas no tocaron la carpeta Descargas real, no crearon `%LocalAppData%\FacturacionLote\certificados` y no dejaron temporales.
- La pantalla del asistente no tiene pruebas automáticas: se ve en el criterio 10.
- **Criterio 10, cumplido** (2026-12-08, la persona, en homologación): pedido creado en el asistente, certificado nuevo creado y autorizado a wsfe en WSASS (el anterior se dejó activo), importado en la app. Configuración muestra "En uso: el creado desde la app" y "Probar conexión con ARCA" responde "Conexión correcta" con el número del último comprobante. Queda confirmado que ARCA acepta el formato del pedido.
- Criterio 10, primer intento (2026-12-08, la persona): "Abrir ARCA" llevaba a ARCA pero, después de iniciar sesión, volvía al inicio. Se corrigió primero la prueba del criterio 13 (falló), después el código y los pasos del asistente (buscar el servicio desde el inicio): 142/142. La persona confirmó después la dirección de WSASS: homologación volvió a abrir WSASS, y los pasos explican que, si ARCA deja en el inicio después del login, se apriete "Abrir ARCA" otra vez. Prueba primero (falló) y después 142/142.

## Próximo paso

1. ~~Revisión de seguridad~~: hecha el 2026-12-04 sobre `608a68d`, sin hallazgos. Se revisó que la clave privada nunca se guarde sin cifrar, que no se pueda importar una clave ajena y que se respeten las reglas de una sola puerta. Se repite sobre la ampliación.
2. ~~Ampliación~~: implementada. Revisión de seguridad (2026-12-08, sin hallazgos): "Abrir ARCA" usa una dirección fija; la búsqueda en Descargas sólo lee `.crt`, `.cer` o `.pem` de hasta 64 KB y sólo como X.509, y descarta los que no corresponden a la clave; pegar usa el mismo `Importar`; la clave privada del pedido se borra de la memoria. Falta el PR.
3. La persona corre el criterio 10 en homologación usando el asistente: crear el pedido, subirlo en WSASS con su clave fiscal, importar y ver la conexión correcta. Ahí se confirman también el formato del sujeto del CSR y las direcciones de la web de ARCA.
