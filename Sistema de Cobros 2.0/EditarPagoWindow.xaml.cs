using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CapaNegocio;
using Entidades;

namespace Sistema_de_Cobros_2._0
{
    public class DetalleEdicionUI
    {
        public int MetodoPagoId { get; set; }
        public string MetodoNombre { get; set; } = string.Empty;
        public decimal Monto { get; set; }
        public string MonedaUI { get; set; } = "BS"; // "BS" o "$"
        public string MonedaBD => MonedaUI == "$" ? "BCV" : "BS";
        public decimal TasaCambio { get; set; } = 1m;
        public decimal MontoEnVes => MonedaBD == "BS" ? Math.Round(Monto, 2) : Math.Round(Monto * TasaCambio, 2);
        public string Referencia { get; set; } = string.Empty;
        public string MontoStr => $"{Monto:N2} {MonedaUI}";
    }

    public partial class EditarPagoWindow : Window
    {
        private readonly int _pagoId;
        private readonly PagoService _pagoService = new PagoService();
        private readonly CultureInfo _cultura = new CultureInfo("es-VE");

        private Pago? _pagoOriginal;
        private List<MetodoPago> _metodosDisponibles = new List<MetodoPago>();
        private ObservableCollection<DetalleEdicionUI> _detalles = new ObservableCollection<DetalleEdicionUI>();
        private DetalleEdicionUI? _detalleEnEdicion;
        private decimal _tasaFechaActual = 1m;

        public bool GuardadoExitosamente { get; private set; } = false;

        public EditarPagoWindow(int pagoId)
        {
            InitializeComponent();
            _pagoId = pagoId;
            dgDetalles.ItemsSource = _detalles;
            Loaded += EditarPagoWindow_Loaded;
        }

        private void EditarPagoWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (!SesionService.Instancia.EsSuperAdmin())
            {
                AlertaWindow.MostrarError("Acceso denegado: Solo el usuario superadmin puede editar pagos.");
                Close();
                return;
            }

            try
            {
                _metodosDisponibles = _pagoService.ObtenerMetodosPago();
                cmbMetodo.ItemsSource = _metodosDisponibles;
                if (_metodosDisponibles.Count > 0) cmbMetodo.SelectedIndex = 0;

                _pagoOriginal = _pagoService.ObtenerPagoPorId(_pagoId);
                if (_pagoOriginal == null)
                {
                    AlertaWindow.MostrarError("No se encontró el recibo seleccionado.");
                    Close();
                    return;
                }

                if (_pagoOriginal.Estado != "Vigente")
                {
                    AlertaWindow.MostrarAdvertencia($"No se puede editar este recibo porque su estado es '{_pagoOriginal.Estado}'.");
                    Close();
                    return;
                }

                txtCabeceraRecibo.Text = $"Recibo: {_pagoOriginal.NumeroRecibo} • C.I.: {_pagoOriginal.EstudianteCedula} • Estado: {_pagoOriginal.Estado}";
                txtSubCabecera.Text = $"Alumno: {_pagoOriginal.NombreEstudiante} • Registrado por: {_pagoOriginal.UsuarioRegistra}";

                foreach (ComboBoxItem item in cmbConcepto.Items)
                {
                    if (int.TryParse(item.Tag?.ToString(), out int tagId) && tagId == _pagoOriginal.ConceptoId)
                    {
                        cmbConcepto.SelectedItem = item;
                        break;
                    }
                }

                dpFechaPago.SelectedDate = _pagoOriginal.FechaPago.Date;
                txtHoraPago.Text = _pagoOriginal.FechaPago.ToString("HH:mm");
                txtObservaciones.Text = _pagoOriginal.Observaciones ?? string.Empty;

                _tasaFechaActual = _pagoService.ObtenerTasaBcvParaFecha(_pagoOriginal.FechaPago.Date);

                var detallesDb = _pagoService.ObtenerDetalles(_pagoId);
                foreach (var d in detallesDb)
                {
                    string nombreMetodo = !string.IsNullOrWhiteSpace(d.MetodoNombre)
                        ? d.MetodoNombre!
                        : _metodosDisponibles.FirstOrDefault(m => m.Id == d.MetodoPagoId)?.Nombre ?? $"Método #{d.MetodoPagoId}";

                    string monedaUi = (d.MonedaCodigo == "BCV" || d.MonedaCodigo == "USD" || d.MonedaCodigo == "$") ? "$" : "BS";

                    _detalles.Add(new DetalleEdicionUI
                    {
                        MetodoPagoId = d.MetodoPagoId,
                        MetodoNombre = nombreMetodo,
                        Monto = d.Monto,
                        MonedaUI = monedaUi,
                        TasaCambio = monedaUi == "BS" ? 1m : (d.TasaCambio > 0 ? d.TasaCambio : _tasaFechaActual),
                        Referencia = d.Referencia ?? string.Empty
                    });
                }

                ActualizarTasaPorMoneda();
                RecalcularTotales();
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError($"Error cargando pago: {ex.Message}");
                Close();
            }
        }

        private void DpFechaPago_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || dpFechaPago.SelectedDate == null) return;
            _tasaFechaActual = _pagoService.ObtenerTasaBcvParaFecha(dpFechaPago.SelectedDate.Value);
            ActualizarTasaPorMoneda();
        }

        private void CmbMetodo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || cmbMetodo.SelectedItem is not MetodoPago metodo || cmbMoneda == null) return;

            if (_detalleEnEdicion == null)
            {
                bool esDivisa = metodo.Nombre.Contains("Divisa", StringComparison.OrdinalIgnoreCase) ||
                                metodo.Nombre.Contains("Zelle", StringComparison.OrdinalIgnoreCase) ||
                                metodo.Nombre.Contains("Binance", StringComparison.OrdinalIgnoreCase);
                cmbMoneda.SelectedIndex = esDivisa ? 1 : 0;
            }
        }

        private void CmbMoneda_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            ActualizarTasaPorMoneda();
        }

        private void ActualizarTasaPorMoneda()
        {
            if (cmbMoneda?.SelectedItem is not ComboBoxItem item || txtTasa == null) return;
            string mon = item.Content?.ToString() ?? "BS";

            if (mon == "BS")
            {
                txtTasa.Text = "1";
                txtTasa.IsEnabled = false;
            }
            else
            {
                txtTasa.IsEnabled = true;
                if (_detalleEnEdicion == null || txtTasa.Text == "1")
                    txtTasa.Text = _tasaFechaActual.ToString("N2", _cultura);
            }
        }

        private void DgDetalles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (dgDetalles.SelectedItem is not DetalleEdicionUI sel) return;

            _detalleEnEdicion = sel;
            cmbMetodo.SelectedValue = sel.MetodoPagoId;
            cmbMoneda.SelectedIndex = sel.MonedaUI == "$" ? 1 : 0;
            txtMonto.Text = sel.Monto.ToString("N2", _cultura).Replace(".", "");
            txtTasa.Text = sel.TasaCambio.ToString("N2", _cultura).Replace(".", "");
            txtReferencia.Text = sel.Referencia;

            txtTituloDetalle.Text = $"Editando método: {sel.MetodoNombre}";
            btnGuardarDetalle.Content = "Actualizar Método";
            btnCancelarDetalle.Visibility = Visibility.Visible;
        }

        private void BtnCancelarEdicionDetalle_Click(object sender, RoutedEventArgs e)
        {
            LimpiarFormularioDetalle();
        }

        private void LimpiarFormularioDetalle()
        {
            _detalleEnEdicion = null;
            dgDetalles.SelectedItem = null;
            txtMonto.Clear();
            txtReferencia.Clear();
            txtTituloDetalle.Text = "Métodos de Pago y Referencias (Añadir o seleccionar fila para editar)";
            btnGuardarDetalle.Content = "+ Añadir Método";
            btnCancelarDetalle.Visibility = Visibility.Collapsed;
            ActualizarTasaPorMoneda();
        }

        private void BtnGuardarDetalle_Click(object sender, RoutedEventArgs e)
        {
            if (cmbMetodo.SelectedItem is not MetodoPago metodo)
            {
                AlertaWindow.MostrarAdvertencia("Seleccione un método de pago.");
                return;
            }

            if (!decimal.TryParse(txtMonto.Text.Trim(), NumberStyles.Number, _cultura, out decimal monto) || monto <= 0)
            {
                AlertaWindow.MostrarAdvertencia("Ingrese un monto válido mayor a cero (use coma para decimales).");
                txtMonto.Focus();
                return;
            }

            string monedaUi = ((ComboBoxItem)cmbMoneda.SelectedItem).Content.ToString()!;
            decimal tasa = 1m;
            if (monedaUi == "$")
            {
                if (!decimal.TryParse(txtTasa.Text.Trim(), NumberStyles.Number, _cultura, out tasa) || tasa <= 0)
                {
                    AlertaWindow.MostrarAdvertencia("Ingrese una tasa BCV válida mayor a cero.");
                    txtTasa.Focus();
                    return;
                }
            }

            string referencia = txtReferencia.Text.Trim();

            if (_detalleEnEdicion != null)
            {
                _detalleEnEdicion.MetodoPagoId = metodo.Id;
                _detalleEnEdicion.MetodoNombre = metodo.Nombre;
                _detalleEnEdicion.Monto = monto;
                _detalleEnEdicion.MonedaUI = monedaUi;
                _detalleEnEdicion.TasaCambio = tasa;
                _detalleEnEdicion.Referencia = referencia;
                dgDetalles.Items.Refresh();
            }
            else
            {
                _detalles.Add(new DetalleEdicionUI
                {
                    MetodoPagoId = metodo.Id,
                    MetodoNombre = metodo.Nombre,
                    Monto = monto,
                    MonedaUI = monedaUi,
                    TasaCambio = tasa,
                    Referencia = referencia
                });
            }

            LimpiarFormularioDetalle();
            RecalcularTotales();
        }

        private void BtnEliminarDetalle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is DetalleEdicionUI item)
            {
                if (_detalles.Count <= 1)
                {
                    AlertaWindow.MostrarAdvertencia("El recibo debe conservar al menos un método de pago.");
                    return;
                }

                if (_detalleEnEdicion == item) LimpiarFormularioDetalle();
                _detalles.Remove(item);
                RecalcularTotales();
            }
        }

        private void RecalcularTotales()
        {
            if (_detalles.Count == 0)
            {
                txtTotalRecalculado.Text = "Nuevo Total: 0,00 BS";
                txtTotalVesRecalculado.Text = "Total en Bolívares (Contable): 0,00 Bs";
                return;
            }

            decimal totalVes = _detalles.Sum(d => d.MontoEnVes);
            bool todoEnUsd = _detalles.All(d => d.MonedaBD == "BCV");

            if (todoEnUsd)
            {
                decimal totalUsd = _detalles.Sum(d => d.Monto);
                txtTotalRecalculado.Text = $"Nuevo Total: {totalUsd:N2} $";
            }
            else
            {
                txtTotalRecalculado.Text = $"Nuevo Total: {totalVes:N2} BS";
            }

            txtTotalVesRecalculado.Text = $"Total en Bolívares (Contable): {totalVes:N2} Bs";
        }

        private void BtnGuardarCambios_Click(object sender, RoutedEventArgs e)
        {
            if (_pagoOriginal == null) return;

            if (cmbConcepto.SelectedItem is not ComboBoxItem conceptoItem ||
                !int.TryParse(conceptoItem.Tag?.ToString(), out int conceptoId))
            {
                AlertaWindow.MostrarAdvertencia("Seleccione un concepto de pago válido.");
                return;
            }

            if (dpFechaPago.SelectedDate == null)
            {
                AlertaWindow.MostrarAdvertencia("Seleccione la fecha del pago.");
                return;
            }

            if (!TimeSpan.TryParseExact(txtHoraPago.Text.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out TimeSpan hora))
            {
                AlertaWindow.MostrarAdvertencia("Ingrese una hora válida en formato 24h (HH:mm, ej. 14:30).");
                txtHoraPago.Focus();
                return;
            }

            if (_detalles.Count == 0)
            {
                AlertaWindow.MostrarAdvertencia("Debe existir al menos un método de pago.");
                return;
            }

            DateTime nuevaFecha = dpFechaPago.SelectedDate.Value.Date.Add(hora);
            string resumenConfirmacion =
                $"¿Confirmar edición del recibo {_pagoOriginal.NumeroRecibo}?\n\n" +
                $"• Total Anterior: {_pagoOriginal.Total:N2} {_pagoOriginal.MonedaUI} ({_pagoOriginal.TotalEnVes:N2} Bs)\n" +
                $"• {txtTotalRecalculado.Text} ({_detalles.Sum(d => d.MontoEnVes):N2} Bs)\n\n" +
                "Este cambio quedará registrado en la Auditoría del sistema.";

            if (!AlertaWindow.SolicitarConfirmacion(resumenConfirmacion, "Confirmar Edición de Pago"))
                return;

            try
            {
                var listaParaGuardar = _detalles.Select(d => new PagoDetalle
                {
                    PagoId = _pagoOriginal.Id,
                    MetodoPagoId = d.MetodoPagoId,
                    MetodoNombre = d.MetodoNombre,
                    Monto = d.Monto,
                    MonedaCodigo = d.MonedaBD,
                    TasaCambio = d.TasaCambio,
                    MontoEnVes = d.MontoEnVes,
                    Referencia = string.IsNullOrWhiteSpace(d.Referencia) ? null : d.Referencia.Trim()
                }).ToList();

                _pagoService.EditarPagoSuperAdmin(
                    _pagoOriginal.Id,
                    conceptoId,
                    nuevaFecha,
                    txtObservaciones.Text.Trim(),
                    listaParaGuardar);

                GuardadoExitosamente = true;
                AlertaWindow.MostrarExito($"Recibo {_pagoOriginal.NumeroRecibo} actualizado y auditado correctamente.");
                Close();
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError($"Error al editar el pago: {ex.Message}");
            }
        }

        private void BtnCancelar_Click(object sender, RoutedEventArgs e) => Close();

        // Validación estricta: solo dígitos y una sola coma (,)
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
    }
}