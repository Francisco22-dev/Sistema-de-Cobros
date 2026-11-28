using CapaNegocio;
using Entidades;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sistema_de_Cobros_2._0
{
    // Clase temporal para manejar la UI de la lista de pagos mixtos en el DataGrid
    public class DetallePagoUI
    {
        public int MetodoId { get; set; }
        public string MetodoNombre { get; set; } = string.Empty;
        public decimal Monto { get; set; }
        public string Referencia { get; set; } = string.Empty;
        public string MonedaUI { get; set; } = string.Empty; // Muestra "$" o "BS"

        // Traduce "$" a "BCV" para la Base de Datos internamente
        public string MonedaBD => MonedaUI == "$" ? "BCV" : "BS";
        public string MontoStr => $"{Monto:N2} {MonedaUI}";
    }

    public partial class MainWindow : Window
    {
        private readonly PagoService _pagoService;
        private readonly CajaService _cajaService;
        private readonly DevolucionService _devolucionService;
        private readonly TasaCambioService _tasaService;
        private readonly InscripcionService _inscripcionService;
        private readonly MovimientoCajaService _movimientoService;
        private readonly MorosidadService _morosidadService;

        private Dictionary<string, decimal> _tasas = new Dictionary<string, decimal>();
        private ObservableCollection<DetallePagoUI> _listaDetalles = new ObservableCollection<DetallePagoUI>();
        private Pago? _pagoSeleccionadoHistorial;

        private EstudiantesWindow? _estudiantesWin;
        private MorosidadWindow? _morosidadWin;
        private CalendarioWindow? _calendarioWin;
        private CursosWindow? _cursosWin;
        private FlujoCajaWindow? _flujoCajaWin;
        private AuditoriaWindow? _auditoriaWin;
        private GestionUsuariosWindow? _usuariosWin;
        private MantenimientoWindow? _mantenimientoWin;

        public MainWindow()
        {
            InitializeComponent();
            _pagoService = new PagoService();
            _cajaService = new CajaService();
            _devolucionService = new DevolucionService();
            _tasaService = new TasaCambioService();
            _inscripcionService = new InscripcionService();
            _movimientoService = new MovimientoCajaService();
            _morosidadService = new MorosidadService();

            dgDetalles.ItemsSource = _listaDetalles;

            // CONTROL ESTRICTO DE ROLES
            string rolActual = SesionService.Instancia.UsuarioActual?.Rol ?? "Cajero";

            if (rolActual == "Admin" || rolActual == "Programador" || rolActual == "SuperAdmin")
            {
                if (FindName("btnConfigurarTasa") is Button btnTasa) btnTasa.Visibility = Visibility.Visible;
                if (FindName("btnGestionUsuarios") is Button btnUsr) btnUsr.Visibility = Visibility.Visible;
                if (FindName("btnAuditoria") is Button btnAud) btnAud.Visibility = Visibility.Visible;
                if (FindName("btnMantenimiento") is Button btnMto) btnMto.Visibility = Visibility.Visible;
            }

            // Solo Programador ve Licencia (SuperAdmin NO entra aquí)
            if (rolActual == "Programador")
            {
                if (FindName("btnLicencia") is Button btnLic) btnLic.Visibility = Visibility.Visible;
            }

            // Solo SuperAdmin ve/usa Editar Pago
            if (FindName("btnEditarPagoBarra") is Button btnEdit)
            {
                btnEdit.Visibility = rolActual == "SuperAdmin" ? Visibility.Visible : Visibility.Collapsed;
            }

            // CARGA ASÍNCRONA: No bloquea la interfaz de Windows
            Loaded += MainWindow_Loaded;

            // BLOQUEO DE CIERRE ACCIDENTAL DE VENTANA CON CAJA ABIERTA
            Closing += MainWindow_Closing;
            Closed += MainWindow_Closed;
        }
        private bool _cerrandoSesion = false;
        private void CerrarVentanasSecundarias()
        {
            foreach (Window win in Application.Current.Windows.Cast<Window>().ToList())
            {
                if (win != this && win is not LoginWindow)
                {
                    try { win.Close(); } catch { }
                }
            }
        }
        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                // 1. Tasa y Caja
                await Task.Run(() => _tasas = _tasaService.ObtenerTasasDelDia());
                RefrescarUIVistaTasa();
                ValidarEstadoCaja();

                // 2. Cargar lista de estudiantes en segundo plano (Limpieza preventiva para evitar el error)
                var estudiantes = await Task.Run(() => _inscripcionService.ObtenerInscripcionesActivas());
                cmbEstudiante.ItemsSource = null;
                cmbEstudiante.Items.Clear();
                cmbEstudiante.ItemsSource = estudiantes;

                // 3. Cargar historial de pagos en segundo plano
                var pagos = await Task.Run(() => _pagoService.ObtenerPagos(100, ""));
                dgHistorial.ItemsSource = null;
                dgHistorial.Items.Clear();
                dgHistorial.ItemsSource = pagos;
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError($"Error cargando datos principales: {ex.Message}");
            }
        }

        // Método auxiliar limpio para mostrar la tasa en pantalla
        private void RefrescarUIVistaTasa()
        {
            if (_tasas.ContainsKey("BCV") && _tasas["BCV"] > 0)
            {
                txtTasaDia.Text = $"Tasa $: {_tasas["BCV"]:N2} Bs";
                txtTasaDia.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1976D2"));
            }
            else
            {
                txtTasaDia.Text = "TASAS NO CONFIGURADAS";
                txtTasaDia.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F44336"));
            }
        }

        // --- GESTIÓN DE TASAS DE CAMBIO ---

        private void ActualizarVistaTasa()
        {
            bool esTasaDeHoy = _tasaService.EsTasaDeHoyConfigurada();
            _tasas = _tasaService.ObtenerTasasDelDia();

            if (_tasas["BCV"] <= 0)
            {
                txtTasaDia.Text = "TASAS NO CONFIGURADAS";
                txtTasaDia.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F44336"));
            }
            else if (!esTasaDeHoy)
            {
                // Indica que está trabajando con la tasa anterior y requiere actualización
                txtTasaDia.Text = $"Tasa $: {_tasas["BCV"]:N2} Bs (Tasa Anterior)";
                txtTasaDia.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF9800"));
            }
            else
            {
                txtTasaDia.Text = $"Tasa $: {_tasas["BCV"]:N2} Bs";
                txtTasaDia.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1976D2"));
            }
        }

        private void BtnConfigurarTasa_Click(object sender, RoutedEventArgs e)
        {
            bool yaConfiguradaHoy = _tasaService.EsTasaDeHoyConfigurada();

            if (yaConfiguradaHoy)
            {
                if (!AlertaWindow.SolicitarConfirmacion(
                    $"La tasa de hoy ya fue configurada en {_tasas["BCV"]:N2} Bs.\n¿Desea modificar la tasa oficial de hoy?",
                    "Actualizar Tasa"))
                {
                    return;
                }
            }

            new ConfigurarTasaWindow { Owner = this }.ShowDialog();
            ActualizarVistaTasa();
            RefrescarMorosidadSiEstaAbierta();
        }

        // --- GESTIÓN DE LA CAJA DIARIA ---

        private void ValidarEstadoCaja()
        {
            var caja = _cajaService.ObtenerCajaAbierta();
            if (caja == null)
            {
                txtRecaudadoHoy.Text = "CAJA CERRADA";
                bdrEstadoCaja.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F44336"));

                btnRegistrar.IsEnabled = false;
                btnAgregarDetalle.IsEnabled = false;

                btnAbrirCaja.Visibility = Visibility.Visible;
                btnCerrarCaja.Visibility = Visibility.Collapsed;
            }
            else
            {
                ActualizarTotalHoy();
                bdrEstadoCaja.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4CAF50"));

                btnRegistrar.IsEnabled = true;
                btnAgregarDetalle.IsEnabled = true;

                btnAbrirCaja.Visibility = Visibility.Collapsed;
                btnCerrarCaja.Visibility = Visibility.Visible;
            }
        }

        private void ActualizarTotalHoy()
        {
            var caja = _cajaService.ObtenerCajaAbierta();
            if (caja != null)
                txtRecaudadoHoy.Text = $"Bs. {_pagoService.ObtenerTotalHoy(caja.FechaApertura):N2}";
            else
                txtRecaudadoHoy.Text = "Bs. 0.00";
        }

        private void ActualizarHistorial()
        {
            string busqueda = "";
            if (FindName("txtBuscarPago") is TextBox txtBuscador) busqueda = txtBuscador.Text.Trim();
            dgHistorial.ItemsSource = _pagoService.ObtenerPagos(100, busqueda);
        }

        private void BtnBuscarPago_Click(object sender, RoutedEventArgs e)
        {
            ActualizarHistorial();
        }

        private void TxtBuscarPago_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ActualizarHistorial();
            }
        }

        private void BtnLimpiarBuscarPago_Click(object sender, RoutedEventArgs e)
        {
            txtBuscarPago.Text = string.Empty;
            ActualizarHistorial();
        }

        private void BtnAbrirCaja_Click(object sender, RoutedEventArgs e)
        {
            var ventana = new AperturaCajaWindow { Owner = this };
            ventana.ShowDialog();
            if (ventana.CajaAbiertaExitosamente) ValidarEstadoCaja();
        }

        private void BtnCerrarCaja_Click(object sender, RoutedEventArgs e)
        {
            var ventanaCierre = new CierreCajaWindow { Owner = this };
            ventanaCierre.ShowDialog();
            if (ventanaCierre.CajaCerradaExitosamente) ValidarEstadoCaja();
        }

        private void BtnFlujoCaja_Click(object sender, RoutedEventArgs e)
        {
            if (_cajaService.ObtenerCajaAbierta() == null)
            {
                AlertaWindow.MostrarAdvertencia("Debe Abrir la Caja primero para poder gestionar el flujo de dinero.");
                return;
            }
            if (_flujoCajaWin != null && _flujoCajaWin.IsLoaded)
            {
                if (_flujoCajaWin.WindowState == WindowState.Minimized) _flujoCajaWin.WindowState = WindowState.Normal;
                _flujoCajaWin.Activate();
                return;
            }
            _flujoCajaWin = new FlujoCajaWindow();
            _flujoCajaWin.Closed += async (s, args) =>
            {
                ValidarEstadoCaja();
                ActualizarHistorial();
                RefrescarMorosidadSiEstaAbierta();
                await ActualizarAvisoClasesEstudianteAsync();
            };
            _flujoCajaWin.Show();
        }

        // --- MOTOR DE CONVERSIÓN Y PAGOS MIXTOS ---

        private decimal ConvertirMoneda(decimal monto, string monedaOrigen, string monedaDestino)
        {
            if (monedaOrigen == monedaDestino) return monto;
            if (_tasas["BCV"] <= 0) return 0;

            decimal montoEnBs = monto * _tasas[monedaOrigen];
            return montoEnBs / _tasas[monedaDestino];
        }

        private void CalcularTotalRecibo()
        {
            decimal sumaConvertida = 0m;
            foreach (var detalle in _listaDetalles)
            {
                sumaConvertida += ConvertirMoneda(detalle.Monto, detalle.MonedaBD, "BS");
            }
            txtSumaTotal.Text = $"{sumaConvertida:N2} BS";
        }

        private void CmbMetodoPago_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbMonedaDetalle == null || cmbMetodoPago.SelectedItem == null) return;

            var seleccionado = ((ComboBoxItem)cmbMetodoPago.SelectedItem).Content.ToString();

            if (seleccionado == "Divisas (Físico)" || seleccionado == "Zelle")
                cmbMonedaDetalle.SelectedIndex = 1; // 1 = "$"
            else
                cmbMonedaDetalle.SelectedIndex = 0; // 0 = "BS"
        }

        private void BtnAgregarDetalle_Click(object sender, RoutedEventArgs e)
        {
            if (_tasas["BCV"] <= 0)
            {
                AlertaWindow.MostrarError("Debe configurar la tasa de cambio del dólar antes de empezar a cobrar.");
                return;
            }

            var formatoEstricto = new NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };

            if (!decimal.TryParse(txtMontoDetalle.Text.Trim(), NumberStyles.AllowDecimalPoint, formatoEstricto, out decimal monto) || monto <= 0)
            {
                AlertaWindow.MostrarAdvertencia("Ingrese un monto numérico válido mayor a cero (Ej. 1250,50).");
                return;
            }

            var comboMetodo = (ComboBoxItem)cmbMetodoPago.SelectedItem;
            string monedaUI = ((ComboBoxItem)cmbMonedaDetalle.SelectedItem).Content.ToString()!;

            _listaDetalles.Add(new DetallePagoUI
            {
                MetodoId = int.Parse(comboMetodo.Tag.ToString()!),
                MetodoNombre = comboMetodo.Content.ToString()!,
                Monto = monto,
                MonedaUI = monedaUI,
                Referencia = txtReferenciaDetalle.Text.Trim()
            });

            txtMontoDetalle.Clear();
            txtReferenciaDetalle.Clear();
            CalcularTotalRecibo();
        }

        private void BtnEliminarDetalle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is DetallePagoUI detalle)
            {
                _listaDetalles.Remove(detalle);
                CalcularTotalRecibo();
            }
        }

        // --- REGISTRO PRINCIPAL DEL PAGO (FACTURA) Y AVISO DINÁMICO ---

        private void CargarEstudiantes() => cmbEstudiante.ItemsSource = _inscripcionService.ObtenerInscripcionesActivas();

        private async void CmbEstudiante_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            await ActualizarAvisoClasesEstudianteAsync();
        }

        private async Task ActualizarAvisoClasesEstudianteAsync()
        {
            if (bdrAvisoClasesEstudiante == null || cmbEstudiante == null) return;

            if (cmbEstudiante.SelectedItem is not InscripcionInfo est)
            {
                bdrAvisoClasesEstudiante.Visibility = Visibility.Collapsed;
                return;
            }

            int inscripcionIdActual = est.InscripcionId;
            bdrAvisoClasesEstudiante.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EFF6FF"));
            bdrAvisoClasesEstudiante.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#93C5FD"));
            txtAvisoClasesTitulo.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E40AF"));
            txtAvisoClasesDetalle.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3B82F6"));
            txtAvisoClasesTitulo.Text = $"Consultando clases pagadas de {est.NombreCompleto}...";
            txtAvisoClasesDetalle.Text = est.CursoHorarioSolo;
            bdrAvisoClasesEstudiante.Visibility = Visibility.Visible;

            try
            {
                var resumen = await Task.Run(() => _morosidadService.ObtenerResumenClasesPagadas(inscripcionIdActual));

                // Evita mostrar datos de otro estudiante si el cajero cambió rápido la selección
                if (cmbEstudiante.SelectedItem is not InscripcionInfo actual || actual.InscripcionId != inscripcionIdActual)
                    return;

                if (resumen == null)
                {
                    bdrAvisoClasesEstudiante.Visibility = Visibility.Collapsed;
                    return;
                }

                string totalTexto = resumen.TotalClasesCurso > 0 ? $" de {resumen.TotalClasesCurso}" : "";
                string abonoTexto = resumen.AbonoParcialUSD > 0 ? $" (+ {resumen.AbonoParcialUSD:N2} $ abonados)" : "";
                txtAvisoClasesTitulo.Text = $"📚 {resumen.NombreEstudiante} • Ha pagado {resumen.ClasesPagadas}{totalTexto} clase(s){abonoTexto}";

                string matriculaTxt = resumen.PagoMatricula ? "Matrícula: Pagada" : "Matrícula: Pendiente";

                if (resumen.DeudaUSD > 0)
                {
                    string fondo = resumen.ClasesEnDeuda >= 4 ? "#FEF2F2" : "#FEF3C7";
                    string borde = resumen.ClasesEnDeuda >= 4 ? "#EF4444" : "#F59E0B";
                    string textoColor = resumen.ClasesEnDeuda >= 4 ? "#B91C1C" : "#92400E";

                    bdrAvisoClasesEstudiante.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fondo));
                    bdrAvisoClasesEstudiante.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borde));
                    txtAvisoClasesTitulo.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(textoColor));
                    txtAvisoClasesDetalle.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(textoColor));

                    string deudaDetalle = resumen.ClasesEnDeuda > 0
                        ? $"Pendiente: {resumen.ClasesEnDeuda} clase(s) ({resumen.DeudaUSD:N2} $)"
                        : $"Saldo parcial pendiente: {resumen.DeudaUSD:N2} $";

                    txtAvisoClasesDetalle.Text = $"{resumen.CursoGrupo} • {deudaDetalle} • Vistas: {resumen.ClasesImpartidas} • {matriculaTxt}";
                }
                else
                {
                    bdrAvisoClasesEstudiante.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8F5E9"));
                    bdrAvisoClasesEstudiante.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4CAF50"));
                    txtAvisoClasesTitulo.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1B5E20"));
                    txtAvisoClasesDetalle.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2E7D32"));

                    string estadoAdelanto = resumen.ClasesAdelantadas > 0
                        ? $"Al día ({resumen.ClasesAdelantadas} adelantada(s))"
                        : "Al día";

                    txtAvisoClasesDetalle.Text = $"{resumen.CursoGrupo} • {estadoAdelanto} • Total en clases: {resumen.TotalPagadoUSD:N2} $ • {matriculaTxt}";
                }
            }
            catch
            {
                bdrAvisoClasesEstudiante.Visibility = Visibility.Collapsed;
            }
        }

        private void RefrescarMorosidadSiEstaAbierta()
        {
            if (_morosidadWin != null && _morosidadWin.IsLoaded)
            {
                _ = _morosidadWin.RefrescarDatosAsync();
            }
        }

        private void BtnRegistrar_Click(object sender, RoutedEventArgs e)
        {
            if (!(cmbEstudiante.SelectedItem is InscripcionInfo estudianteSeleccionado))
            {
                AlertaWindow.MostrarAdvertencia("Debe buscar y seleccionar un estudiante de la lista.");
                return;
            }

            if (_listaDetalles.Count == 0)
            {
                AlertaWindow.MostrarAdvertencia("Debe añadir al menos un método de pago a la factura.");
                return;
            }

            if (_tasas["BCV"] <= 0)
            {
                AlertaWindow.MostrarError("Falta la tasa del día.");
                return;
            }

            string cedula = estudianteSeleccionado.Cedula;
            string nombre = estudianteSeleccionado.NombreCompleto;
            int inscripcionId = estudianteSeleccionado.InscripcionId;
            int conceptoId = int.Parse(((ComboBoxItem)cmbConcepto.SelectedItem).Tag.ToString()!);

            string nota = "";
            if (FindName("txtNotaPago") is TextBox txtNota) nota = txtNota.Text.Trim();

            // INTELIGENCIA DE MONEDA BASE: Si TODO lo que pagó fue en Dólares, el recibo sale en Dólares. Si hay Bolívares mezclados, sale en BS.
            string monedaFacturaBD = _listaDetalles.All(d => d.MonedaBD == "BCV") ? "BCV" : "BS";
            string monedaFacturaUI = monedaFacturaBD == "BCV" ? "$" : "BS";

            string fechaHoy = DateTime.Now.ToString("yyyyMMdd");
            string? ultimoRecibo = _pagoService.ObtenerUltimoReciboCorrelativoGlobal();
            int secuencial = 1;

            if (!string.IsNullOrEmpty(ultimoRecibo))
            {
                string[] partes = ultimoRecibo.Split('-');
                if (partes.Length >= 3 && int.TryParse(partes[partes.Length - 1], out int ultimoNumero))
                {
                    secuencial = ultimoNumero + 1;
                }
            }

            string numeroRecibo = $"REC-{fechaHoy}-{secuencial:D5}";

            decimal totalFacturaConvertida = 0m;
            decimal totalFacturaEnUSD = 0m;

            var listaBd = new List<PagoDetalle>();
            foreach (var d in _listaDetalles)
            {
                totalFacturaConvertida += ConvertirMoneda(d.Monto, d.MonedaBD, monedaFacturaBD);
                totalFacturaEnUSD += ConvertirMoneda(d.Monto, d.MonedaBD, "BCV");

                decimal montoEnBs = d.Monto * _tasas[d.MonedaBD];
                listaBd.Add(new PagoDetalle(0, d.MetodoId, d.Monto, d.MonedaBD, _tasas[d.MonedaBD], montoEnBs, d.Referencia) { MetodoNombre = d.MetodoNombre });
            }

            btnRegistrar.IsEnabled = false;

            try
            {
                _pagoService.RegistrarPago(numeroRecibo, cedula, inscripcionId, conceptoId, totalFacturaConvertida, totalFacturaEnUSD, monedaFacturaBD, DateTime.Now.AddDays(30), listaBd, nota);

                ValidarEstadoCaja();
                ActualizarHistorial();
                RefrescarMorosidadSiEstaAbierta();

                foreach (var d in listaBd) d.MetodoNombre = _listaDetalles.First(x => x.MetodoId == d.MetodoPagoId).MetodoNombre;
                foreach (var d in listaBd) if (d.MonedaCodigo == "BCV") d.MonedaCodigo = "$";

                var pagoTemp = new Pago(numeroRecibo, cedula, inscripcionId, conceptoId, totalFacturaConvertida, monedaFacturaUI, SesionService.Instancia.UsuarioActual?.Username ?? "Cajero", DateTime.Now)
                { FechaPago = DateTime.Now, Observaciones = nota };

                bool imprimirFisico = AlertaWindow.SolicitarConfirmacion(
                    "¿Desea imprimir el recibo físico en la impresora térmica POS-80?",
                    "Impresión de Recibo");

                ImpresorRecibo.Imprimir(pagoTemp, nombre, ((ComboBoxItem)cmbConcepto.SelectedItem).Content.ToString()!, listaBd, imprimirFisico);

                AlertaWindow.MostrarExito("Factura procesada con éxito.");

                cmbEstudiante.SelectedIndex = -1;
                bdrAvisoClasesEstudiante.Visibility = Visibility.Collapsed;
                if (FindName("txtNotaPago") is TextBox t) t.Clear();
                _listaDetalles.Clear();
                CalcularTotalRecibo();
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError($"Error al registrar el pago: {ex.Message}");
            }
            finally
            {
                btnRegistrar.IsEnabled = _cajaService.ObtenerCajaAbierta() != null;
            }
        }

        private void BtnNuevoEstudiante_Click(object sender, RoutedEventArgs e)
        {
            if (_estudiantesWin != null && _estudiantesWin.IsLoaded)
            {
                if (_estudiantesWin.WindowState == WindowState.Minimized) _estudiantesWin.WindowState = WindowState.Normal;
                _estudiantesWin.Activate();
                return;
            }
            _estudiantesWin = new EstudiantesWindow();
            _estudiantesWin.Closed += async (s, args) =>
            {
                CargarEstudiantes();
                RefrescarMorosidadSiEstaAbierta();
                await ActualizarAvisoClasesEstudianteAsync();
            };
            _estudiantesWin.Show();
        }

        private void CmbEstudiante_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (cmbEstudiante.SelectedItem is InscripcionInfo sel && cmbEstudiante.Text == sel.Display)
                return;

            string filtro = cmbEstudiante.Text.Trim();
            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(cmbEstudiante.ItemsSource);
            if (view == null) return;

            if (string.IsNullOrWhiteSpace(filtro))
            {
                view.Filter = null;
            }
            else
            {
                view.Filter = item =>
                {
                    if (item is InscripcionInfo info)
                    {
                        return info.Cedula.Contains(filtro, StringComparison.OrdinalIgnoreCase) ||
                               info.NombreCompleto.Contains(filtro, StringComparison.OrdinalIgnoreCase) ||
                               info.CursoNombre.Contains(filtro, StringComparison.OrdinalIgnoreCase) ||
                               info.GrupoCodigo.Contains(filtro, StringComparison.OrdinalIgnoreCase);
                    }
                    return false;
                };
            }

            cmbEstudiante.IsDropDownOpen = true;
        }

        // --- ACCIONES EN EL HISTORIAL (DATA GRID) ---

        private async void BtnDevolver_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.DataContext is Pago pagoSeleccionado)
            {
                if (pagoSeleccionado.Estado == "Devuelto")
                {
                    AlertaWindow.MostrarInfo("Este recibo ya ha sido devuelto anteriormente.");
                    return;
                }

                var ventanaMotivo = new MotivoDevolucionWindow { Owner = this };
                ventanaMotivo.ShowDialog();

                if (ventanaMotivo.Confirmado)
                {
                    try
                    {
                        _devolucionService.RealizarDevolucion(pagoSeleccionado, ventanaMotivo.Motivo);
                        AlertaWindow.MostrarExito("Devolución procesada correctamente. La caja ha sido actualizada.");
                        ActualizarHistorial();
                        ValidarEstadoCaja();
                        RefrescarMorosidadSiEstaAbierta();
                        await ActualizarAvisoClasesEstudianteAsync();
                    }
                    catch (Exception ex) { AlertaWindow.MostrarError(ex.Message); }
                }
            }
        }

        private void DgHistorial_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (dgHistorial.SelectedItem is Pago p)
            {
                _pagoSeleccionadoHistorial = p;
                btnReimprimirFisicoBarra.IsEnabled = true;
                btnReimprimirDigitalBarra.IsEnabled = true;
                btnCopiarReciboBarra.IsEnabled = true;
                btnCopiarCedulaBarra.IsEnabled = true;
                btnEditarPagoBarra.IsEnabled = true;
                txtReciboSeleccionadoInfo.Text = $"{p.NumeroRecibo} • C.I: {p.EstudianteCedula} • {p.Total:N2} {p.MonedaUI}";
            }
            else
            {
                _pagoSeleccionadoHistorial = null;
                btnReimprimirFisicoBarra.IsEnabled = false;
                btnReimprimirDigitalBarra.IsEnabled = false;
                btnCopiarReciboBarra.IsEnabled = false;
                btnCopiarCedulaBarra.IsEnabled = false;
                btnEditarPagoBarra.IsEnabled = false;
                txtReciboSeleccionadoInfo.Text = "Seleccione un recibo de la tabla.";
            }
        }

        private async void BtnEditarPagoBarra_Click(object sender, RoutedEventArgs e)
        {
            if (!SesionService.Instancia.EsSuperAdmin() || _pagoSeleccionadoHistorial == null) return;

            var ventana = new EditarPagoWindow(_pagoSeleccionadoHistorial.Id) { Owner = this };
            ventana.ShowDialog();
            if (ventana.GuardadoExitosamente)
            {
                ActualizarHistorial();
                ValidarEstadoCaja();
                RefrescarMorosidadSiEstaAbierta();
                await ActualizarAvisoClasesEstudianteAsync();
            }
        }

        private void CopiarAlPortapapeles(string texto, string tipoDato)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(texto)) return;
                Clipboard.SetDataObject(texto, true);
                AlertaWindow.MostrarExito($"¡{tipoDato} copiado al portapapeles!\n({texto})\nYa puede pegarlo con Ctrl+V.");
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError($"No se pudo copiar al portapapeles: {ex.Message}");
            }
        }

        private void BtnCopiarReciboBarra_Click(object sender, RoutedEventArgs e)
        {
            if (_pagoSeleccionadoHistorial != null)
                CopiarAlPortapapeles(_pagoSeleccionadoHistorial.NumeroRecibo, "Número de Recibo");
        }

        private void BtnCopiarCedulaBarra_Click(object sender, RoutedEventArgs e)
        {
            if (_pagoSeleccionadoHistorial != null)
                CopiarAlPortapapeles(_pagoSeleccionadoHistorial.EstudianteCedula, "Cédula");
        }

        private void MenuCopiarRecibo_Click(object sender, RoutedEventArgs e)
        {
            if (dgHistorial.SelectedItem is Pago p)
                CopiarAlPortapapeles(p.NumeroRecibo, "Número de Recibo");
        }

        private void MenuCopiarCedula_Click(object sender, RoutedEventArgs e)
        {
            if (dgHistorial.SelectedItem is Pago p)
                CopiarAlPortapapeles(p.EstudianteCedula, "Cédula");
        }

        private void MenuCopiarReferencia_Click(object sender, RoutedEventArgs e)
        {
            if (dgHistorial.SelectedItem is Pago p)
                CopiarAlPortapapeles(p.Referencia, "Referencia");
        }

        private void MenuImprimirFisico_Click(object sender, RoutedEventArgs e)
        {
            if (dgHistorial.SelectedItem is Pago p) EjecutarReimpresionFisica(p);
        }

        private void MenuAbrirDigital_Click(object sender, RoutedEventArgs e)
        {
            if (dgHistorial.SelectedItem is Pago p) EjecutarReimpresionDigital(p);
        }

        private void EjecutarReimpresionFisica(Pago pago)
        {
            var detalles = _pagoService.ObtenerDetalles(pago.Id);
            string concepto = pago.ConceptoId == 1 ? "Inscripción" : (pago.ConceptoId == 2 ? "Mensualidad" : "Semanal (Clase)");
            ImpresorRecibo.Imprimir(pago, pago.NombreEstudiante, concepto, detalles, true);
            AlertaWindow.MostrarExito($"Recibo {pago.NumeroRecibo} enviado a la impresora POS-80.");
        }

        private void EjecutarReimpresionDigital(Pago pago)
        {
            var detalles = _pagoService.ObtenerDetalles(pago.Id);
            string concepto = pago.ConceptoId == 1 ? "Inscripción" : (pago.ConceptoId == 2 ? "Mensualidad" : "Semanal (Clase)");
            ImpresorRecibo.GuardarReciboDigital(pago, pago.NombreEstudiante, concepto, detalles);

            string carpeta = ImpresorRecibo.UltimaCarpetaGuardada;
            if (ImpresorRecibo.UltimoGuardadoUsoPlanB)
                AlertaWindow.MostrarAdvertencia($"No hubo acceso a la carpeta en red. Se guardó localmente en:\n{carpeta}");
            else
                AlertaWindow.MostrarExito($"Recibo digital listo en:\n{carpeta}");

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = carpeta, UseShellExecute = true });
        }

        private void BtnReimprimirFisico_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is Pago pago) EjecutarReimpresionFisica(pago);
        }

        private void BtnReimprimirDigital_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is Pago pago) EjecutarReimpresionDigital(pago);
        }

        private void BtnReimprimirFisicoBarra_Click(object sender, RoutedEventArgs e)
        {
            if (_pagoSeleccionadoHistorial != null) EjecutarReimpresionFisica(_pagoSeleccionadoHistorial);
        }

        private void BtnReimprimirDigitalBarra_Click(object sender, RoutedEventArgs e)
        {
            if (_pagoSeleccionadoHistorial != null) EjecutarReimpresionDigital(_pagoSeleccionadoHistorial);
        }

        // --- VALIDACIONES DE ENTRADA ---

        private static bool EsDecimalSoloComaValido(string texto)
        {
            if (string.IsNullOrEmpty(texto)) return true;

            int cantidadComas = 0;
            foreach (char c in texto)
            {
                if (c == ',')
                {
                    cantidadComas++;
                    if (cantidadComas > 1) return false;
                }
                else if (!char.IsDigit(c))
                {
                    return false;
                }
            }
            return true;
        }

        private static string ConstruirTextoResultante(TextBox tb, string textoNuevo)
        {
            string actual = tb.Text ?? string.Empty;
            if (tb.SelectionLength > 0)
                actual = actual.Remove(tb.SelectionStart, tb.SelectionLength);

            return actual.Insert(tb.SelectionStart, textoNuevo);
        }

        private void ValidarNumeroDecimal_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            var tb = sender as TextBox;
            string textoActual = tb?.Text ?? "";

            if (e.Text == ",")
            {
                e.Handled = textoActual.Contains(",");
            }
            else
            {
                e.Handled = !Regex.IsMatch(e.Text, "^[0-9]+$");
            }
        }

        private void ValidarNumeroDecimal_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(typeof(string)))
            {
                e.CancelCommand();
                return;
            }

            var tb = sender as TextBox;
            string textoPegado = (string)e.DataObject.GetData(typeof(string));
            string textoActual = tb?.Text ?? "";

            int selStart = tb?.SelectionStart ?? 0;
            int selLength = tb?.SelectionLength ?? 0;
            string textoResultante = textoActual.Remove(selStart, selLength).Insert(selStart, textoPegado);

            if (!Regex.IsMatch(textoResultante, @"^[0-9]*,?[0-9]*$"))
            {
                e.CancelCommand();
            }
        }

        private void ValidarNumeroDecimal_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space)
                e.Handled = true;
        }

        private void PegarSoloDecimal_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (sender is not TextBox tb || !e.DataObject.GetDataPresent(typeof(string)))
            {
                e.CancelCommand();
                return;
            }

            string pegado = ((string)e.DataObject.GetData(typeof(string))).Trim();
            string textoResultante = ConstruirTextoResultante(tb, pegado);

            if (!EsDecimalSoloComaValido(textoResultante))
                e.CancelCommand();
        }

        private void ValidarAlfanumerico_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !Regex.IsMatch(e.Text, "^[a-zA-Z0-9-]+$");
        }

        private void PegarAlfanumerico_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetDataPresent(DataFormats.Text))
            {
                string texto = (string)e.DataObject.GetData(DataFormats.Text);
                string limpio = Regex.Replace(texto, "[^a-zA-Z0-9-]", "");
                e.CancelCommand();
                if (sender is TextBox tb && !string.IsNullOrEmpty(limpio))
                {
                    int pos = tb.SelectionStart;
                    tb.Text = tb.Text.Remove(pos, tb.SelectionLength).Insert(pos, limpio);
                    tb.CaretIndex = Math.Min(pos + limpio.Length, tb.Text.Length);
                }
            }
            else e.CancelCommand();
        }

        // --- NAVEGACIÓN Y SESIÓN (OTROS MÓDULOS) ---

        private void BtnMorosos_Click(object sender, RoutedEventArgs e)
        {
            if (_morosidadWin != null && _morosidadWin.IsLoaded)
            {
                if (_morosidadWin.WindowState == WindowState.Minimized) _morosidadWin.WindowState = WindowState.Normal;
                _morosidadWin.Activate();
                _ = _morosidadWin.RefrescarDatosAsync();
                return;
            }
            _morosidadWin = new MorosidadWindow();
            _morosidadWin.Show();
        }

        private void BtnCalendario_Click(object sender, RoutedEventArgs e)
        {
            if (_calendarioWin != null && _calendarioWin.IsLoaded)
            {
                if (_calendarioWin.WindowState == WindowState.Minimized) _calendarioWin.WindowState = WindowState.Normal;
                _calendarioWin.Activate();
                return;
            }
            _calendarioWin = new CalendarioWindow();
            _calendarioWin.Closed += async (s, args) =>
            {
                RefrescarMorosidadSiEstaAbierta();
                await ActualizarAvisoClasesEstudianteAsync();
            };
            _calendarioWin.Show();
        }

        private void BtnCursos_Click(object sender, RoutedEventArgs e)
        {
            if (_cursosWin != null && _cursosWin.IsLoaded)
            {
                if (_cursosWin.WindowState == WindowState.Minimized) _cursosWin.WindowState = WindowState.Normal;
                _cursosWin.Activate();
                return;
            }
            _cursosWin = new CursosWindow();
            _cursosWin.Closed += async (s, args) =>
            {
                RefrescarMorosidadSiEstaAbierta();
                await ActualizarAvisoClasesEstudianteAsync();
            };
            _cursosWin.Show();
        }

        private void BtnGestionUsuarios_Click(object sender, RoutedEventArgs e)
        {
            if (_usuariosWin != null && _usuariosWin.IsLoaded) { _usuariosWin.Activate(); return; }
            _usuariosWin = new GestionUsuariosWindow();
            _usuariosWin.Show();
        }

        private void BtnAuditoria_Click(object sender, RoutedEventArgs e)
        {
            if (_auditoriaWin != null && _auditoriaWin.IsLoaded) { _auditoriaWin.Activate(); return; }
            _auditoriaWin = new AuditoriaWindow();
            _auditoriaWin.Show();
        }

        private void BtnMantenimiento_Click(object sender, RoutedEventArgs e)
        {
            if (_mantenimientoWin != null && _mantenimientoWin.IsLoaded) { _mantenimientoWin.Activate(); return; }
            _mantenimientoWin = new MantenimientoWindow();
            _mantenimientoWin.Show();
        }

        private void BtnLicencia_Click(object sender, RoutedEventArgs e) => new LicenciaWindow { Owner = this }.ShowDialog();

        private void BtnCerrarSesion_Click(object sender, RoutedEventArgs e)
        {
            var cajaAbierta = _cajaService.ObtenerCajaAbierta();
            if (cajaAbierta != null)
            {
                AlertaWindow.MostrarError(
                    "NO PUEDE CERRAR SESIÓN CON LA CAJA ABIERTA.\n\n" +
                    "Debe realizar el Arqueo y Cierre Definitivo de Caja antes de salir del sistema.");
                return;
            }

            if (AlertaWindow.SolicitarConfirmacion("¿Está seguro de que desea cerrar la sesión actual?", "Cerrar Sesión"))
            {
                _cerrandoSesion = true;
                CerrarVentanasSecundarias();
                SesionService.Instancia.CerrarSesion();
                new LoginWindow().Show();
                this.Close();
            }
        }
        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            var cajaAbierta = _cajaService.ObtenerCajaAbierta();
            if (cajaAbierta != null)
            {
                e.Cancel = true;
                AlertaWindow.MostrarError(
                    "LA APLICACIÓN NO PUEDE CERRARSE CON LA CAJA ABIERTA.\n\n" +
                    "Debe realizar el Arqueo y Cierre Definitivo de Caja antes de salir del sistema.");
                return;
            }

            CerrarVentanasSecundarias();
        }
        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            if (!_cerrandoSesion)
            {
                Application.Current.Shutdown();
            }
        }
        
    }
}