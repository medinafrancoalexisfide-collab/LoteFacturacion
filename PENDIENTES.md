# Pendientes

La lista del proyecto. Las fichas de `docs/features/` enlazan acá, no crean otro backlog. Los nombres siguen la forma *acción + resultado + objeto*.

## Para verificar antes de usarlo en serio

- [ ] **Confirmar que la interfaz de la v0.3 funciona en una PC real** (hoy solo compila y pasa pruebas en CI).
- [ ] **Emitir Factura A y B de punta a punta en homologación.** Hace falta el certificado de homologación y un punto de venta de un Responsable Inscripto.
- [ ] **Verificar la tolerancia de ARCA al ajuste de 1 centavo del IVA.** Alrededor de 1 de cada 6 importes con IVA 21 % no se separa exacto en neto + IVA; `CalculoIva.Descomponer` deja que el IVA absorba la diferencia. Probarlo en homologación con importes de ese tipo antes de producción.
- [ ] **Revisar las direcciones de ARCA de producción** (`ArcaEndpoints`) contra la documentación oficial antes del primer lote real.
- [ ] **Probar el envío real de e-mails** solo hacia una casilla propia, nunca a clientes.

## Features candidatas

- [ ] Cargar en Don Gestión las facturas emitidas, para que queden registradas en el sistema. **Requiere autorización explícita**: escribe en el sistema del cliente.
- [ ] Emitir notas de crédito y de débito.
- [ ] Facturar ventas con más de una alícuota de IVA.
- [ ] Cifrar la base `datos.db` (SQLCipher) o documentar BitLocker como requisito.
- [ ] Guiar la creación del certificado y la clave dentro de la app (hoy se hace a mano en ARCA).
- [ ] Autocompletar la razón social y la condición de IVA a partir del CUIT.
- [ ] Cubrir la interfaz y las llamadas a ARCA con pruebas (hoy solo hay pruebas de lógica local).

## Mantenimiento

- [ ] Revisar de a uno los pull requests de Dependabot cuando vuelvan a aparecer (`gitleaks-action` v3, `setup-dotnet` v6, `checkout` v7): son saltos de versión mayor; el CI tiene que quedar en verde.
- [ ] Firmar digitalmente el instalador (hoy Windows muestra "protegió su equipo").
- [ ] Revisar los términos de la licencia Community de QuestPDF antes de un uso comercial.
