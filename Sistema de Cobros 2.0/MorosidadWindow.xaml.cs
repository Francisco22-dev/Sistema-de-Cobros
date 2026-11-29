using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CapaNegocio;
using Entidades;

namespace Sistema_de_Cobros_2._0
{
    public partial class MorosidadWindow : Window
    {
        private readonly MorosidadService _morosidadService = new MorosidadService();
        private List<MorosidadInfo> _listaCompleta = new List<MorosidadInfo>();
        private bool _cargando = false;

        public MorosidadWindow(string filtroInicial = "")
        {
            InitializeComponent();
            if (!string.IsNullOrWhiteSpace(filtroInicial))
            {
                txtBuscar.Text = filtroInicial;
            }
            Loaded += async (s, e) => await RefrescarDatosAsync();
        }

        public async Task RefrescarDatosAsync()
        {
            if (_cargando) return;
            _cargando = true;
            if (btnActualizar != null) btnActualizar.IsEnabled = false;

            try
            {
                var datos = await Task.Run(() => _morosidadService.ObtenerMorosos());
                _listaCompleta = datos;
                AplicarFiltro();
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError($"Error al actualizar morosidad: {ex.Message}");
            }
            finally
            {
                _cargando = false;
                if (btnActualizar != null) btnActualizar.IsEnabled = true;
            }
        }

        private async void BtnActualizar_Click(object sender, RoutedEventArgs e)
        {
            await RefrescarDatosAsync();
        }

        private void AplicarFiltro()
        {
            if (_listaCompleta == null) return;

            string filtro = txtBuscar?.Text.Trim().ToLower() ?? "";
            if (string.IsNullOrWhiteSpace(filtro))
            {
                dgMorosos.ItemsSource = _listaCompleta;
                return;
            }

            dgMorosos.ItemsSource = _listaCompleta.Where(m =>
                m.NombreCompleto.ToLower().Contains(filtro) ||
                m.Cedula.ToLower().Contains(filtro) ||
                m.Curso.ToLower().Contains(filtro) ||
                m.CursoCodigo.ToLower().Contains(filtro) ||
                m.GrupoCodigo.ToLower().Contains(filtro)
            ).ToList();
        }

        private void TxtBuscar_TextChanged(object sender, TextChangedEventArgs e) => AplicarFiltro();

        private string ConstruirMensajeCobro(MorosidadInfo moroso)
        {
            string nombreCurso = ObtenerNombreCursoSinCodigo(moroso);

            if (moroso.ClasesEnDeuda >= 4)
            {
                return $"Hola, {moroso.NombreCompleto}. Te saludamos de administración de CEVENCA.\n" +
                       $"Por políticas de la academia, al alcanzar la cuarta clase con saldo pendiente, tus actividades académicas han sido suspendidas temporalmente.\n" +
                       $"Curso: {nombreCurso}\n" +
                       $"Pendiente: {moroso.ClasesEnDeuda} clases ({moroso.DeudaBCV:N2} Bs.)\n" +
                       $"Para reactivar tu ingreso y continuar viendo clases con normalidad, debes ponerte al día con el pago total y enviar el comprobante a pagos@cevenca.com indicando tu nombre completo y cédula.";
            }

            return $"Hola, {moroso.NombreCompleto}. Le saludamos cordialmente de CEVENCA.\n" +
                   $"Le escribimos para recordarle que, a la fecha, presenta un saldo pendiente de {moroso.DeudaBCV:N2} Bs. correspondiente a {moroso.ClasesEnDeuda} clases del curso de {nombreCurso}.\n" +
                   $"Agradecemos ponerse al corriente con la totalidad del pago a la brevedad posible para mantener su solvencia administrativa y garantizar la continuidad de sus actividades.\n" +
                   $"Una vez realizado, por favor envíe el comprobante al correo pagos@cevenca.com indicando su nombre completo y número de cédula.";
        }

        private void BtnWhatsApp_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is MorosidadInfo moroso)
            {
                string telefonoWeb = _morosidadService.FormatearTelefonoWhatsapp(moroso.Telefono);
                string mensaje = ConstruirMensajeCobro(moroso);
                string url = $"https://web.whatsapp.com/send?phone={telefonoWeb}&text={Uri.EscapeDataString(mensaje)}";

                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
        }

        private void BtnCorreo_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is MorosidadInfo moroso)
            {
                string correo = moroso.Email?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(correo) || !correo.Contains("@") ||
                    correo.Contains("noposee", StringComparison.OrdinalIgnoreCase) ||
                    correo.Contains("noposse", StringComparison.OrdinalIgnoreCase) ||
                    correo.Contains("nopoisee", StringComparison.OrdinalIgnoreCase))
                {
                    AlertaWindow.MostrarAdvertencia($"El estudiante '{moroso.NombreCompleto}' no posee un correo electrónico válido registrado.");
                    return;
                }

                string nombreCurso = ObtenerNombreCursoSinCodigo(moroso);
                string asunto = moroso.ClasesEnDeuda >= 4
                    ? $"Aviso de Suspensión Temporal por Mora - CEVENCA ({nombreCurso})"
                    : $"Recordatorio de Saldo Pendiente - CEVENCA ({nombreCurso})";

                string cuerpo = ConstruirMensajeCobro(moroso);

                try
                {
                    string modoCorreo = (System.Configuration.ConfigurationManager.AppSettings["CorreoModo"] ?? "Gmail").Trim();

                    string destino = modoCorreo.Equals("Outlook", StringComparison.OrdinalIgnoreCase)
                        ? $"mailto:{correo}?subject={Uri.EscapeDataString(asunto)}&body={Uri.EscapeDataString(cuerpo)}"
                        : $"https://mail.google.com/mail/?view=cm&fs=1&to={Uri.EscapeDataString(correo)}&su={Uri.EscapeDataString(asunto)}&body={Uri.EscapeDataString(cuerpo)}";

                    Process.Start(new ProcessStartInfo { FileName = destino, UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    AlertaWindow.MostrarError($"No se pudo abrir el correo: {ex.Message}");
                }
            }
        }
        private static string ObtenerNombreCursoSinCodigo(MorosidadInfo moroso)
        {
            if (string.IsNullOrWhiteSpace(moroso.GrupoCodigo))
                return moroso.Curso;

            string sufijo = $" ({moroso.GrupoCodigo})";
            return moroso.Curso.EndsWith(sufijo, StringComparison.OrdinalIgnoreCase)
                ? moroso.Curso.Substring(0, moroso.Curso.Length - sufijo.Length).Trim()
                : moroso.Curso;
        }
    }
}