using System.Globalization;
using FacturacionLote.Config;
using FacturacionLote.Domain;
using FacturacionLote.Infrastructure;

namespace FacturacionLote.UI;

public sealed class SettingsForm : Form
{
    private readonly AppSettings _actual;

    // Un control por cada dato a cargar
    private readonly TextBox _dgUrl = new();
    private readonly TextBox _dgClientId = new();
    private readonly TextBox _dgSecret = new() { UseSystemPasswordChar = true };
    private readonly TextBox _dgUsuario = new();
    private readonly TextBox _dgPassword = new() { UseSystemPasswordChar = true };

    private readonly TextBox _cuit = new();
    private readonly TextBox _ptoVta = new();
    private readonly TextBox _cert = new();
    private readonly TextBox _certPass = new() { UseSystemPasswordChar = true };
    private readonly ComboBox _condIva = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label _lblCertApp = new();
    private readonly Button _btnProbar = new();
    private readonly TextBox _carpetaCopias = new();

    private readonly TextBox _razon = new();
    private readonly TextBox _domicilio = new();
    private readonly ComboBox _emisor = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _alicuota = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _iibb = new();
    private readonly TextBox _inicio = new();
    private readonly TextBox _descripcion = new();

    private readonly TextBox _smtpHost = new();
    private readonly TextBox _smtpPuerto = new();
    private readonly TextBox _smtpUsuario = new();
    private readonly TextBox _smtpPass = new() { UseSystemPasswordChar = true };
    private readonly TextBox _emailPrueba = new();

    private int _fila; // número de fila actual de la tabla al ir agregando controles

    /// <summary>La configuración nueva, disponible cuando el usuario aprieta Guardar.</summary>
    public AppSettings Resultado { get; private set; }

    public SettingsForm(AppSettings actual)
    {
        _actual = actual;
        Resultado = actual;

        Text = "Configuración";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(660, 660);

        // Estructura: arriba un panel con scroll (los campos), abajo los botones
        var raiz = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        raiz.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        raiz.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(raiz);

        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12) };
        raiz.Controls.Add(panel, 0, 0);

        var tabla = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.Controls.Add(tabla);

        Titulo(tabla, "Don Gestión");
        Agregar(tabla, "URL (https://…)", _dgUrl);
        Agregar(tabla, "Client ID", _dgClientId);
        Agregar(tabla, "Client secret", _dgSecret);
        Agregar(tabla, "Usuario API", _dgUsuario);
        Agregar(tabla, "Contraseña API", _dgPassword);

        Titulo(tabla, "ARCA (web services)");
        Agregar(tabla, "CUIT del emisor", _cuit);
        Agregar(tabla, "Punto de venta", _ptoVta);

        // El certificado lleva una caja de texto y un botón "Examinar…"
        var filaCert = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
        filaCert.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filaCert.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _cert.Dock = DockStyle.Fill;
        var btnExaminar = new Button { Text = "Examinar…", AutoSize = true };
        btnExaminar.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Filter = "Certificado (*.pfx;*.p12)|*.pfx;*.p12|Todos|*.*" };
            if (dlg.ShowDialog(this) == DialogResult.OK) _cert.Text = dlg.FileName;
        };
        filaCert.Controls.Add(_cert, 0, 0);
        filaCert.Controls.Add(btnExaminar, 1, 0);
        Agregar(tabla, "Certificado .pfx (respaldo)", filaCert);

        Agregar(tabla, "Contraseña del .pfx", _certPass);

        // Certificado creado desde la app (sin OpenSSL): reemplaza al .pfx de arriba cuando existe
        var filaCertApp = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        _lblCertApp.AutoSize = true;
        _lblCertApp.Margin = new Padding(0, 6, 8, 0);
        var btnAsistente = new Button { Text = "Configurar certificado de ARCA…", AutoSize = true };
        _btnProbar.Text = "Probar conexión con ARCA";
        _btnProbar.AutoSize = true;
        btnAsistente.Click += OnAsistenteCertificado;
        _btnProbar.Click += OnProbarConexion;
        filaCertApp.Controls.AddRange(new Control[] { _lblCertApp, btnAsistente, _btnProbar });
        Agregar(tabla, $"Certificado desde la app ({_actual.Ambiente.ToLowerInvariant()})", filaCertApp);

        _condIva.DataSource = Catalogos.CondicionesIva;
        _condIva.DisplayMember = nameof(CondIvaItem.Texto);
        _condIva.ValueMember = nameof(CondIvaItem.Id);
        Agregar(tabla, "Cond. IVA cliente por defecto", _condIva);

        Titulo(tabla, "Datos del emisor (para el PDF)");
        Agregar(tabla, "Razón social", _razon);
        Agregar(tabla, "Domicilio comercial", _domicilio);

        _emisor.DataSource = Catalogos.OpcionesEmisor;
        _emisor.DisplayMember = nameof(OpcionEmisor.Texto);
        _emisor.ValueMember = nameof(OpcionEmisor.EsResponsableInscripto);
        Agregar(tabla, "Condición del emisor", _emisor);

        _alicuota.DataSource = Catalogos.Alicuotas;
        _alicuota.DisplayMember = nameof(AlicuotaItem.Texto);
        _alicuota.ValueMember = nameof(AlicuotaItem.Porcentaje);
        Agregar(tabla, "Alícuota de IVA", _alicuota);

        Agregar(tabla, "Ingresos Brutos", _iibb);
        Agregar(tabla, "Inicio de actividades", _inicio);
        Agregar(tabla, "Descripción del servicio", _descripcion);

        Titulo(tabla, "Envío de facturas por e-mail (SMTP)");
        Agregar(tabla, "Servidor SMTP", _smtpHost);
        Agregar(tabla, "Puerto", _smtpPuerto);
        Agregar(tabla, "Usuario (tu e-mail)", _smtpUsuario);
        Agregar(tabla, "Contraseña de aplicación", _smtpPass);
        Agregar(tabla, "E-mail de prueba", _emailPrueba);

        Titulo(tabla, "Copias de seguridad (se hacen solas después de cada lote)");
        var filaCopias = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = Padding.Empty };
        filaCopias.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filaCopias.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _carpetaCopias.Dock = DockStyle.Fill;
        _carpetaCopias.PlaceholderText = AppPaths.CopiasDirPorDefecto;
        var btnCarpeta = new Button { Text = "Elegir…", AutoSize = true };
        btnCarpeta.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Elegí la carpeta de las copias (mejor una de Google Drive u OneDrive)" };
            if (dlg.ShowDialog(this) == DialogResult.OK) _carpetaCopias.Text = dlg.SelectedPath;
        };
        filaCopias.Controls.Add(_carpetaCopias, 0, 0);
        filaCopias.Controls.Add(btnCarpeta, 1, 0);
        Agregar(tabla, "Carpeta de copias", filaCopias);

        var filaBotonesCopia = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        var btnCopiar = new Button { Text = "Hacer copia ahora", AutoSize = true };
        var btnRestaurar = new Button { Text = "Restaurar copia…", AutoSize = true };
        btnCopiar.Click += OnHacerCopia;
        btnRestaurar.Click += OnRestaurarCopia;
        filaBotonesCopia.Controls.AddRange(new Control[] { btnCopiar, btnRestaurar });
        Agregar(tabla, "", filaBotonesCopia);

        var botones = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(8)
        };
        var btnGuardar = new Button { Text = "Guardar", AutoSize = true };
        var btnCancelar = new Button { Text = "Cancelar", AutoSize = true, DialogResult = DialogResult.Cancel };
        btnGuardar.Click += OnGuardar;
        botones.Controls.Add(btnGuardar);
        botones.Controls.Add(btnCancelar);
        raiz.Controls.Add(botones, 0, 1);

        AcceptButton = btnGuardar;   // Enter = Guardar
        CancelButton = btnCancelar;  // Esc = Cancelar

        Cargar();
    }

    // Agrega un título de sección que ocupa las dos columnas
    private void Titulo(TableLayoutPanel t, string texto)
    {
        var lbl = new Label
        {
            Text = texto,
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 14, 0, 4)
        };
        t.Controls.Add(lbl, 0, _fila);
        t.SetColumnSpan(lbl, 2);
        _fila++;
    }

    // Agrega una fila: etiqueta a la izquierda, control a la derecha
    private void Agregar(TableLayoutPanel t, string etiqueta, Control control)
    {
        var lbl = new Label
        {
            Text = etiqueta,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 8, 8, 0)
        };
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(0, 4, 0, 4);
        t.Controls.Add(lbl, 0, _fila);
        t.Controls.Add(control, 1, _fila);
        _fila++;
    }

    // Pasa los valores guardados a las cajas de texto
    private void Cargar()
    {
        _dgUrl.Text = _actual.DgBaseUrl;
        _dgClientId.Text = _actual.DgClientId;
        _dgSecret.Text = _actual.DgClientSecret;
        _dgUsuario.Text = _actual.DgUsuario;
        _dgPassword.Text = _actual.DgPassword;

        _cuit.Text = _actual.CuitEmisor > 0 ? _actual.CuitEmisor.ToString(CultureInfo.InvariantCulture) : "";
        _ptoVta.Text = _actual.PuntoVenta.ToString(CultureInfo.InvariantCulture);
        _cert.Text = _actual.RutaCertificado;
        _certPass.Text = _actual.CertPassword;
        _condIva.SelectedValue = _actual.CondIvaReceptorPorDefecto;

        _razon.Text = _actual.RazonSocial;
        _domicilio.Text = _actual.Domicilio;
        _emisor.SelectedValue = _actual.EmisorResponsableInscripto;
        _alicuota.SelectedValue = _actual.AlicuotaIva;
        _iibb.Text = _actual.IngresosBrutos;
        _inicio.Text = _actual.InicioActividades;
        _descripcion.Text = _actual.DescripcionServicio;

        _smtpHost.Text = _actual.SmtpHost;
        _smtpPuerto.Text = _actual.SmtpPort.ToString(CultureInfo.InvariantCulture);
        _smtpUsuario.Text = _actual.SmtpUsuario;
        _smtpPass.Text = _actual.SmtpPassword;
        _emailPrueba.Text = _actual.EmailPruebaDestino;
        _carpetaCopias.Text = _actual.CarpetaCopias;

        ActualizarEstadoCertificado();
    }

    // ------------------------------------------------------------------
    //  Certificado de ARCA creado desde la app
    // ------------------------------------------------------------------

    private CertificadoArca CertificadoDelAmbiente => new(AppPaths.CertificadosDir(_actual.Ambiente));

    /// <summary>Ajustes con lo que está escrito ahora en la ventana (aunque todavía no se haya guardado).</summary>
    private AppSettings AjustesEnPantalla() => new()
    {
        CuitEmisor = long.TryParse(Cuit.Validar(_cuit.Text), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) ? c : 0,
        PuntoVenta = int.TryParse(_ptoVta.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : 0,
        RutaCertificado = _cert.Text.Trim(),
        CertPassword = _certPass.Text,
        EmisorResponsableInscripto = _emisor.SelectedValue is bool esInscripto && esInscripto,
        UsarProduccion = _actual.UsarProduccion,
        ArcaUrlWsaa = _actual.ArcaUrlWsaa,
        ArcaUrlWsfe = _actual.ArcaUrlWsfe
    };

    private void ActualizarEstadoCertificado()
    {
        var estado = CertificadoArca.Estado(ArcaClient.VencimientoCertificado(AjustesEnPantalla()), DateOnly.FromDateTime(DateTime.Today));
        // Cuál se usa: el de la app tiene prioridad; el .pfx sólo si no hay uno creado desde la app (ArcaClient.CargarCertificado)
        var cual = CertificadoArca.Existe(AppPaths.CertificadosDir(_actual.Ambiente)) ? "En uso: el creado desde la app (el .pfx queda de respaldo)"
            : !string.IsNullOrWhiteSpace(_cert.Text) ? "En uso: el .pfx de arriba"
            : "";
        _lblCertApp.Text = (cual.Length > 0 ? cual + " · " : "") + estado.Texto + (CertificadoDelAmbiente.HayPedidoPendiente ? " · hay un pedido esperando el certificado de ARCA" : "");
        _lblCertApp.ForeColor = estado.Nivel == NivelAviso.Normal ? SystemColors.ControlText
            : estado.Nivel == NivelAviso.PorVencer ? Color.DarkOrange : Color.Firebrick;
    }

    /// <summary>Abre el asistente de 3 pasos (crear pedido, presentarlo en ARCA, importar y probar).</summary>
    private void OnAsistenteCertificado(object? sender, EventArgs e)
    {
        var ajustes = AjustesEnPantalla();
        if (ajustes.CuitEmisor <= 0) { Aviso("Primero cargá un CUIT del emisor válido."); return; }
        if (string.IsNullOrWhiteSpace(_razon.Text)) { Aviso("Primero cargá la razón social del emisor."); return; }

        using (var asistente = new AsistenteCertificadoForm(ajustes, _razon.Text.Trim()))
            asistente.ShowDialog(this);
        ActualizarEstadoCertificado();
    }

    /// <summary>Hace el login en ARCA y consulta el último comprobante autorizado. Solo consulta: no emite nada.</summary>
    private async void OnProbarConexion(object? sender, EventArgs e)
    {
        var ajustes = AjustesEnPantalla();
        if (ajustes.CuitEmisor <= 0 || ajustes.PuntoVenta <= 0)
        { Aviso("Primero cargá un CUIT del emisor válido y el punto de venta."); return; }

        if (!ConexionArca.Confirmar(this, ajustes)) return;

        _btnProbar.Enabled = false;
        UseWaitCursor = true;
        try
        {
            var detalle = await ConexionArca.ProbarAsync(ajustes);
            MessageBox.Show(this, $"Conexión correcta con ARCA ({_actual.Ambiente}).\n\n{detalle}",
                "Probar conexión", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Registro.Error("probar conexión con ARCA", ex);
            Aviso($"No se pudo conectar con ARCA: {ex.Message}");
        }
        finally
        {
            _btnProbar.Enabled = true;
            UseWaitCursor = false;
        }
    }

    // Valida lo cargado y arma la configuración nueva
    private void OnGuardar(object? sender, EventArgs e)
    {
        var cuit = Cuit.Validar(_cuit.Text);
        if (cuit == null) { Aviso("El CUIT del emisor no es válido (11 dígitos con dígito verificador correcto)."); return; }

        if (!int.TryParse(_ptoVta.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pto) || pto <= 0)
        { Aviso("El punto de venta debe ser un número mayor que cero."); return; }

        if (string.IsNullOrWhiteSpace(_dgUrl.Text)) { Aviso("Falta la URL de Don Gestión."); return; }
        if (_dgUrl.Text.Trim().StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        { Aviso("La URL de Don Gestión debe usar https://."); return; }

        if (!int.TryParse(_smtpPuerto.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var puertoSmtp)
            || puertoSmtp < 1 || puertoSmtp > 65535)
        { Aviso("El puerto SMTP debe ser un número entre 1 y 65535 (Gmail: 587)."); return; }

        if (!string.IsNullOrWhiteSpace(_emailPrueba.Text)
            && !System.Net.Mail.MailAddress.TryCreate(_emailPrueba.Text.Trim(), out _))
        { Aviso("El e-mail de prueba no es una dirección válida."); return; }

        Resultado = new AppSettings
        {
            DgBaseUrl = _dgUrl.Text.Trim(),
            DgClientId = string.IsNullOrWhiteSpace(_dgClientId.Text) ? "1" : _dgClientId.Text.Trim(),
            DgClientSecret = _dgSecret.Text,
            DgUsuario = _dgUsuario.Text.Trim(),
            DgPassword = _dgPassword.Text,

            CuitEmisor = long.Parse(cuit, CultureInfo.InvariantCulture),
            PuntoVenta = pto,
            RutaCertificado = _cert.Text.Trim(),
            CertPassword = _certPass.Text,
            CondIvaReceptorPorDefecto = _condIva.SelectedValue is int v ? v : 5,
            UsarProduccion = _actual.UsarProduccion, // se cambia con "Cambiar a producción…" de la pantalla principal o en settings.json
            ArcaUrlWsaa = _actual.ArcaUrlWsaa,       // idem: ajustes avanzados que no se editan en esta ventana
            ConfirmacionReforzada = _actual.ConfirmacionReforzada,
            ArcaUrlWsfe = _actual.ArcaUrlWsfe,

            RazonSocial = _razon.Text.Trim(),
            Domicilio = _domicilio.Text.Trim(),
            EmisorResponsableInscripto = _emisor.SelectedValue is bool esInscripto && esInscripto,
            AlicuotaIva = _alicuota.SelectedValue is decimal porcentaje ? porcentaje : 21m,
            IngresosBrutos = _iibb.Text.Trim(),
            InicioActividades = _inicio.Text.Trim(),
            DescripcionServicio = string.IsNullOrWhiteSpace(_descripcion.Text) ? "Servicio" : _descripcion.Text.Trim(),

            SmtpHost = string.IsNullOrWhiteSpace(_smtpHost.Text) ? "smtp.gmail.com" : _smtpHost.Text.Trim(),
            SmtpPort = puertoSmtp,
            SmtpUsuario = _smtpUsuario.Text.Trim(),
            SmtpPassword = _smtpPass.Text,
            EmailPruebaDestino = _emailPrueba.Text.Trim(),
            EmailEnviarAClientes = _actual.EmailEnviarAClientes,   // solo se cambia a mano en settings.json
            CarpetaCopias = _carpetaCopias.Text.Trim()
        };

        DialogResult = DialogResult.OK;
        Close();
    }

    // ------------------------------------------------------------------
    //  Copias de seguridad
    // ------------------------------------------------------------------

    /// <summary>La carpeta escrita en pantalla (aunque todavía no se haya guardado); vacía = la de por defecto.</summary>
    private string CarpetaCopiasEnPantalla =>
        string.IsNullOrWhiteSpace(_carpetaCopias.Text) ? AppPaths.CopiasDirPorDefecto : _carpetaCopias.Text.Trim();

    private void OnHacerCopia(object? sender, EventArgs e)
    {
        try
        {
            var zip = CopiaSeguridad.Crear(AppPaths.RutasDeLaApp, CarpetaCopiasEnPantalla, DateTime.Now);
            MessageBox.Show(this, $"Copia guardada en:\n{zip}", "Copia de seguridad", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Registro.Error("hacer copia de seguridad", ex);
            Aviso($"No se pudo hacer la copia: {ex.Message}");
        }
    }

    /// <summary>
    /// Reemplaza los datos por los de una copia. Antes guarda el estado actual. Después reinicia la app SIN guardar
    /// este formulario: si se guardara, pisaría la configuración recién restaurada.
    /// </summary>
    private void OnRestaurarCopia(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Elegí la copia de seguridad",
            Filter = "Copia de seguridad (*.zip)|*.zip",
            InitialDirectory = Directory.Exists(CarpetaCopiasEnPantalla) ? CarpetaCopiasEnPantalla : ""
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (!ConfirmacionEscrita.Pedir(this, "Restaurar copia de seguridad",
                $"Se van a reemplazar el historial de facturas, la configuración y los PDF por los de:\n{Path.GetFileName(dlg.FileName)}\n\n" +
                "Antes se guarda una copia del estado actual (\"antes-de-restaurar-…\"), por si hay que volver atrás. " +
                "Después la aplicación se reinicia.",
                "RESTAURAR"))
            return;

        try
        {
            CopiaSeguridad.Restaurar(dlg.FileName, AppPaths.RutasDeLaApp, CarpetaCopiasEnPantalla, DateTime.Now);
        }
        catch (Exception ex)
        {
            Registro.Error("restaurar copia de seguridad", ex);
            Aviso(ex.Message);
            return;
        }

        MessageBox.Show(this,
            "Copia restaurada. La aplicación se va a reiniciar.\n\n" +
            "Si la copia viene de otra PC, volvé a escribir las contraseñas en Configuración y creá el certificado con el asistente " +
            "(por seguridad, no viajan entre PCs).",
            "Restaurar copia", MessageBoxButtons.OK, MessageBoxIcon.Information);
        Application.Restart();
        Environment.Exit(0);
    }

    private void Aviso(string mensaje) =>
        MessageBox.Show(this, mensaje, "Configuración", MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
