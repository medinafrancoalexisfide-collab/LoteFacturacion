using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using FacturacionLote.Config;
using FacturacionLote.Infrastructure;

namespace FacturacionLote.UI;

/// <summary>
/// Asistente de 3 pasos para crear, presentar e importar el certificado de ARCA de UN ambiente.
/// La web de ARCA sigue siendo manual (pide la clave fiscal): el asistente abre la página justa,
/// deja el pedido en el portapapeles, busca solo el certificado descargado y prueba la conexión al final.
/// Ficha: docs/features/crear-y-renovar-el-certificado-desde-la-app.md
/// </summary>
public sealed class AsistenteCertificadoForm : Form
{
    private const string Alias = "facturacionlote";
    private const int AnchoTexto = 540;

    private readonly AppSettings _ajustes;
    private readonly string _razonSocial;
    private readonly CertificadoArca _certificado;

    private readonly Label _titulo = new() { AutoSize = true, Margin = new Padding(8, 10, 8, 6) };
    private readonly FlowLayoutPanel _contenido = new()
    {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8, 0, 8, 0)
    };
    private readonly Button _btnAtras = new() { Text = "< Atrás", AutoSize = true };
    private readonly Button _btnSiguiente = new() { Text = "Siguiente >", AutoSize = true };
    private readonly Button _btnCerrar = new() { Text = "Cerrar", AutoSize = true, DialogResult = DialogResult.Cancel };
    private Label _estado = new();
    private int _paso;

    public AsistenteCertificadoForm(AppSettings ajustes, string razonSocial)
    {
        _ajustes = ajustes;
        _razonSocial = razonSocial;
        _certificado = new CertificadoArca(AppPaths.CertificadosDir(ajustes.Ambiente));

        Text = $"Configurar certificado de ARCA ({ajustes.Ambiente.ToLowerInvariant()})";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(600, 430);
        CancelButton = _btnCerrar;
        _titulo.Font = new Font(Font.FontFamily, Font.Size + 3, FontStyle.Bold);

        var botones = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
        botones.Controls.AddRange(new Control[] { _btnCerrar, _btnSiguiente, _btnAtras });

        var raiz = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        raiz.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        raiz.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        raiz.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        raiz.Controls.Add(_titulo, 0, 0);
        raiz.Controls.Add(_contenido, 0, 1);
        raiz.Controls.Add(botones, 0, 2);
        Controls.Add(raiz);

        _btnAtras.Click += (_, _) => MostrarPaso(_paso - 1);
        _btnSiguiente.Click += (_, _) => MostrarPaso(_paso + 1);

        // Si ya hay un pedido esperando (se cerró el asistente a mitad de camino), arranca en "importar"
        MostrarPaso(CertificadoArca.PasoInicialAsistente(_certificado.HayPedidoPendiente));
    }

    private string RutaPedido => AppPaths.PedidoCertificadoPath(_ajustes.Ambiente);

    private void MostrarPaso(int paso)
    {
        _paso = paso;
        LimpiarContenido();
        switch (paso)
        {
            case 1: Paso1CrearPedido(); break;
            case 2: Paso2IrAArca(); break;
            default: Paso3Importar(); break;
        }
        _btnAtras.Visible = paso > 1;
        _btnSiguiente.Visible = paso < 3;
        _btnSiguiente.Enabled = paso != 1 || _certificado.HayPedidoPendiente;
    }

    // ------------------------------------------------------------------
    //  Paso 1: crear el pedido
    // ------------------------------------------------------------------

    private void Paso1CrearPedido()
    {
        _titulo.Text = "Paso 1 de 3: crear el pedido de certificado";
        Agregar(Texto("La app crea una clave nueva para firmar las facturas y un pedido de certificado para presentar en ARCA. " +
                      "La clave queda guardada cifrada en esta PC; el pedido no es secreto."));
        Agregar(Texto($"CUIT: {_ajustes.CuitEmisor}      Razón social: {_razonSocial}"));
        Agregar(Boton("Crear pedido", (_, _) => OnCrearPedido()));
        _estado = Agregar(Texto(_certificado.HayPedidoPendiente
            ? "Ya hay un pedido creado que espera el certificado. Podés seguir con \"Siguiente\" o crear uno nuevo."
            : ""));
    }

    private void OnCrearPedido()
    {
        if (_certificado.HayPedidoPendiente && MessageBox.Show(this,
                "Ya hay un pedido creado que espera el certificado de ARCA. Si creás otro, el anterior deja de servir.\n\n¿Crear uno nuevo?",
                "Crear pedido", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        try
        {
            var csr = _certificado.CrearPedido(_ajustes.CuitEmisor, _razonSocial, Alias);
            Directory.CreateDirectory(Path.GetDirectoryName(RutaPedido)!);
            File.WriteAllText(RutaPedido, csr);
            MostrarPaso(2);
        }
        catch (Exception ex)
        {
            Registro.Error("crear pedido de certificado", ex);
            MostrarError($"No se pudo crear el pedido: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------
    //  Paso 2: presentar el pedido en ARCA (manual, con clave fiscal)
    // ------------------------------------------------------------------

    private void Paso2IrAArca()
    {
        _titulo.Text = "Paso 2 de 3: presentar el pedido en ARCA";
        var copiado = CopiarPedido();
        Agregar(Texto(copiado
            ? "El pedido ya está copiado: en ARCA sólo tenés que pegarlo con Ctrl+V."
            : "No se pudo copiar el pedido. Usá \"Copiar el pedido otra vez\"."));
        Agregar(Texto(PasosEnArca()));

        var fila = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        fila.Controls.Add(Boton("Abrir ARCA", (_, _) => AbrirArca()));
        fila.Controls.Add(Boton("Copiar el pedido otra vez", (_, _) =>
            _estado.Text = CopiarPedido() ? "Pedido copiado." : "No se pudo copiar el pedido."));
        Agregar(fila);
        Agregar(Texto($"El pedido también quedó guardado en:\n{RutaPedido}"));
        _estado = Agregar(Texto(""));
        Agregar(Texto("Cuando tengas el certificado (descargado o copiado), apretá \"Siguiente\"."));
    }

    private string PasosEnArca() => _ajustes.UsarProduccion
        ? "En ARCA (con la clave fiscal del emisor):\n" +
          "1. Apretá \"Abrir ARCA\" e ingresá con la clave fiscal.\n" +
          "2. En el buscador de servicios del inicio escribí \"certificados\" y entrá a \"Administración de Certificados Digitales\".\n" +
          "3. Agregá el alias " + Alias + ", subí el archivo del pedido (abajo dice dónde quedó guardado) y descargá el certificado.\n" +
          "4. Volvé al inicio, buscá \"relaciones\" y en \"Administrador de Relaciones de Clave Fiscal\" creá una relación " +
          "con el servicio de facturación electrónica (wsfe) para ese certificado."
        : "En ARCA (homologación, con tu clave fiscal):\n" +
          "1. Apretá \"Abrir ARCA\": se abre WSASS (certificados de homologación). Si te pide la clave fiscal y después te deja " +
          "en el inicio de ARCA, apretá \"Abrir ARCA\" otra vez: con la sesión iniciada entra directo.\n" +
          "2. Si WSASS no abre, en el buscador de servicios del inicio escribí \"WSASS\". Si no aparece, agregalo una vez " +
          "desde \"Administrador de Relaciones de Clave Fiscal\".\n" +
          "3. \"Nuevo certificado\": poné el nombre " + Alias + " y pegá el pedido (Ctrl+V).\n" +
          "4. \"Crear autorización a servicio\": elegí ese certificado y el servicio wsfe.\n" +
          "5. Descargá el certificado, o copiá el texto que muestra ARCA (empieza con -----BEGIN CERTIFICATE-----).";

    private bool CopiarPedido()
    {
        try
        {
            if (!File.Exists(RutaPedido)) return false;
            Clipboard.SetText(File.ReadAllText(RutaPedido));
            return true;
        }
        catch (Exception ex) when (ex is ExternalException or IOException or UnauthorizedAccessException)
        {
            return false;   // el portapapeles puede estar ocupado por otro programa
        }
    }

    private void AbrirArca()
    {
        try
        {
            Process.Start(new ProcessStartInfo(CertificadoArca.PaginaArca(_ajustes.UsarProduccion)) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Registro.Error("abrir la página de ARCA", ex);
            _estado.Text = $"No se pudo abrir el navegador. Entrá a mano a: {CertificadoArca.PaginaArca(_ajustes.UsarProduccion)}";
        }
    }

    // ------------------------------------------------------------------
    //  Paso 3: traer el certificado a la app y probar
    // ------------------------------------------------------------------

    private void Paso3Importar()
    {
        _titulo.Text = "Paso 3 de 3: traer el certificado a la app";
        if (!_certificado.HayPedidoPendiente)
        {
            Agregar(Texto("No hay un pedido esperando el certificado. Volvé al paso 1 para crearlo."));
            return;
        }

        var encontrado = _certificado.BuscarEnCarpeta(AppPaths.DescargasDir, _ajustes.CuitEmisor);
        if (encontrado != null)
        {
            var fecha = File.GetLastWriteTime(encontrado).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            Agregar(Texto($"Encontré en Descargas el certificado de este pedido:\n{Path.GetFileName(encontrado)} (descargado el {fecha}).\n¿Lo uso?"));
            Agregar(Boton("Usar este certificado", async (_, _) => await ImportarAsync(() => File.ReadAllBytes(encontrado))));
        }
        else
        {
            Agregar(Texto("No encontré en Descargas un certificado que corresponda a este pedido."));
        }

        Agregar(Texto("Si ARCA te mostró el certificado como texto, copialo entero y apretá \"Pegar certificado copiado\". " +
                      "Si lo guardaste en otra carpeta, elegilo a mano."));
        var fila = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        fila.Controls.Add(Boton("Pegar certificado copiado", async (_, _) => await OnPegarAsync()));
        fila.Controls.Add(Boton("Elegir archivo…", async (_, _) => await OnElegirArchivoAsync()));
        fila.Controls.Add(Boton("Buscar de nuevo", (_, _) => MostrarPaso(3)));
        Agregar(fila);
        _estado = Agregar(Texto(""));
    }

    private async Task OnPegarAsync()
    {
        string texto;
        try
        {
            texto = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        }
        catch (ExternalException)
        {
            texto = "";
        }

        if (!texto.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal) || texto.Length > CertificadoArca.TamanoMaximoCertificado)
        {
            MostrarError("Lo copiado no es un certificado. Copiá todo el texto, desde -----BEGIN CERTIFICATE----- hasta -----END CERTIFICATE-----.");
            return;
        }
        await ImportarAsync(() => Encoding.ASCII.GetBytes(texto));
    }

    private async Task OnElegirArchivoAsync()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Elegí el certificado de ARCA",
            Filter = "Certificado de ARCA (*.crt;*.cer;*.pem)|*.crt;*.cer;*.pem|Todos|*.*",
            InitialDirectory = Directory.Exists(AppPaths.DescargasDir) ? AppPaths.DescargasDir : ""
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (new FileInfo(dlg.FileName).Length > CertificadoArca.TamanoMaximoCertificado)
        {
            MostrarError("Ese archivo es demasiado grande para ser un certificado de ARCA.");
            return;
        }
        await ImportarAsync(() => File.ReadAllBytes(dlg.FileName));
    }

    /// <summary>Importa y, si salió bien, prueba la conexión sin que haya que apretar otro botón.</summary>
    private async Task ImportarAsync(Func<byte[]> leer)
    {
        try
        {
            _certificado.Importar(leer(), _ajustes.CuitEmisor);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            MostrarError(ex.Message);
            return;
        }
        // Deja terminar el clic antes de borrar la pantalla (el botón apretado se elimina en MostrarResultadoAsync)
        await Task.Yield();
        await MostrarResultadoAsync();
    }

    private async Task MostrarResultadoAsync()
    {
        _titulo.Text = "Certificado importado";
        LimpiarContenido();
        _btnAtras.Visible = false;
        _btnSiguiente.Visible = false;

        var estado = CertificadoArca.Estado(ArcaClient.VencimientoCertificado(_ajustes), DateOnly.FromDateTime(DateTime.Today));
        Agregar(Texto($"{estado.Texto}. Desde ahora la app usa este certificado en {_ajustes.Ambiente.ToLowerInvariant()}."));

        if (_ajustes.PuntoVenta <= 0)
        {
            Agregar(Texto("Para probar la conexión falta el punto de venta: cargalo en Configuración y usá \"Probar conexión con ARCA\"."));
            _btnCerrar.Text = "Terminar";
            return;
        }
        if (!ConexionArca.Confirmar(this, _ajustes))
        {
            Agregar(Texto("No se probó la conexión. Podés hacerlo después con \"Probar conexión con ARCA\" en Configuración."));
            _btnCerrar.Text = "Terminar";
            return;
        }

        var resultado = Agregar(Texto("Probando la conexión con ARCA…"));
        _btnCerrar.Enabled = false;
        UseWaitCursor = true;
        try
        {
            var detalle = await ConexionArca.ProbarAsync(_ajustes);
            resultado.Text = $"Listo, ya podés facturar.\n\n{detalle}";
            resultado.ForeColor = Color.DarkGreen;
            resultado.Font = new Font(Font, FontStyle.Bold);
        }
        catch (Exception ex)
        {
            Registro.Error("probar conexión con ARCA", ex);
            resultado.Text = $"El certificado quedó importado, pero no se pudo conectar con ARCA: {ex.Message}\n\n" +
                             "Si recién lo autorizaste en ARCA, esperá unos minutos y probá de nuevo con \"Probar conexión con ARCA\" en Configuración.";
            resultado.ForeColor = Color.Firebrick;
        }
        finally
        {
            UseWaitCursor = false;
            _btnCerrar.Enabled = true;
            _btnCerrar.Text = "Terminar";
        }
    }

    // ------------------------------------------------------------------
    //  Ayudas de diseño
    // ------------------------------------------------------------------

    private void LimpiarContenido()
    {
        foreach (var control in _contenido.Controls.Cast<Control>().ToList()) control.Dispose();
        _contenido.Controls.Clear();
        _estado = new Label();
    }

    private T Agregar<T>(T control) where T : Control
    {
        _contenido.Controls.Add(control);
        return control;
    }

    private static Label Texto(string texto) => new()
    {
        Text = texto, AutoSize = true, MaximumSize = new Size(AnchoTexto, 0), Margin = new Padding(0, 0, 0, 10)
    };

    private static Button Boton(string texto, EventHandler alApretar)
    {
        var boton = new Button { Text = texto, AutoSize = true, Margin = new Padding(0, 0, 8, 10) };
        boton.Click += alApretar;
        return boton;
    }

    private void MostrarError(string mensaje)
    {
        _estado.Text = mensaje;
        _estado.ForeColor = Color.Firebrick;
    }
}
