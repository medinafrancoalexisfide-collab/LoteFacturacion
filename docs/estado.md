# Estado del proyecto

Es lo primero que se lee al retomar. Una sola fuente: este archivo. Cada ola o sesión cierra con una nota al final.

## Hoy (2026-12-04)

- **Versión**: 0.3.0 (prototipo). Repo público con licencia MIT. Último commit al escribir esto: `03eabcb`.
- **CI**: en verde (compilación, pruebas xUnit, auditoría de paquetes, escaneo de secretos, CodeQL).
- **Seguridad del repo**: secret scanning, push protection, reporte privado de vulnerabilidades y CodeQL activados; Dependabot activo.
- **Probado contra ARCA (homologación)**: Factura C, de punta a punta, en versiones anteriores.
- **No probado**: Factura A y B contra ARCA; la interfaz de la v0.3 en ejecución (solo compila y pasa pruebas en CI); el envío real de e-mails a clientes; cualquier emisión en producción.

## Próximo paso

1. Clonar el repo en la PC de trabajo, compilar, correr `dotnet test` y abrir la app en **homologación** para confirmar que la v0.3 funciona (configuración, preparar lote, emitir una Factura C de prueba).
2. Abrir la primera ficha FDD en `docs/features/` con la feature que se elija de [PENDIENTES.md](../PENDIENTES.md).

## Decisiones que esperan a la persona

- Cuándo y cómo habilitar Factura A/B (depende del certificado de homologación de un Responsable Inscripto).
- Si se carga o no la factura emitida de vuelta en Don Gestión, y con qué autorización.
- Cuándo pasar a producción (solo con el ok explícito).

## Notas de cierre

- **2026-12-04**: se agregan `AGENTS.md`, `CLAUDE.md`, este estado, el mapa del dominio y los pendientes para trabajar con FDD. Sin cambios de código.
