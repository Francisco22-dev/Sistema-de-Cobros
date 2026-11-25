using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Linq;
using System.Collections.Generic;
using CapaNegocio;
using Entidades;

namespace Sistema_de_Cobros_2._0
{
    public partial class MorosidadWindow : Window
    {
        private readonly MorosidadService _morosidadService = new MorosidadService();

        public MorosidadWindow()
        {
            InitializeComponent();
            _listaCompleta = _morosidadService.ObtenerMorosos();
            dgMorosos.ItemsSource = _listaCompleta;
        }

        private void BtnWhatsApp_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is MorosidadInfo moroso)
            {
                string telefonoWeb = _morosidadService.FormatearTelefonoWhatsapp(moroso.Telefono);
                string mensaje;

                if (moroso.ClasesEnDeuda >= 4)
                {
                    // Plantilla formal para 4 o más clases (Suspensión temporal)
                    mensaje = $"Hola, {moroso.NombreCompleto}. Te saludamos de administración de CEVENCA.\n" +
                              $"Por políticas de la academia, al alcanzar la cuarta clase con saldo pendiente, tus actividades académicas han sido suspendidas temporalmente.\n" +
                              $"Curso: {moroso.Curso}\n" +
                              $"Pendiente: {moroso.ClasesEnDeuda} clases ({moroso.DeudaBCV:N2} Bs.)\n" +
                              $"Para reactivar tu ingreso y continuar viendo clases con normalidad, debes ponerte al día con el pago total y enviar el comprobante a pagos@cevenca.com indicando tu nombre completo y cédula.";
                }
                else
                {
                    // Plantilla cordial para 2 a 3 clases
                    mensaje = $"Hola, {moroso.NombreCompleto}. Le saludamos cordialmente de CEVENCA.\n" +
                              $"Le escribimos para recordarle que, a la fecha, presenta un saldo pendiente de {moroso.DeudaBCV:N2} Bs. correspondiente a {moroso.ClasesEnDeuda} clases del curso de {moroso.Curso}.\n" +
                              $"Agradecemos ponerse al corriente con la totalidad del pago a la brevedad posible para mantener su solvencia administrativa y garantizar la continuidad de sus actividades.\n" +
                              $"Una vez realizado, por favor envíe el comprobante al correo pagos@cevenca.com indicando su nombre completo y número de cédula.";
                }

                string url = $"https://web.whatsapp.com/send?phone={telefonoWeb}&text={Uri.EscapeDataString(mensaje)}";
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
        }
        private List<MorosidadInfo> _listaCompleta; // NUEVA VARIABLE GLOBAL

        private void TxtBuscar_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_listaCompleta == null) return;

            string filtro = txtBuscar.Text.Trim().ToLower();

            if (string.IsNullOrWhiteSpace(filtro))
            {
                dgMorosos.ItemsSource = _listaCompleta;
                return;
            }

            // Busca simultáneamente en Cédula, Nombre, Curso completo, Código de Curso y Código de Grupo
            var filtrada = _listaCompleta.Where(m =>
                m.NombreCompleto.ToLower().Contains(filtro) ||
                m.Cedula.ToLower().Contains(filtro) ||
                m.Curso.ToLower().Contains(filtro) ||
                m.CursoCodigo.ToLower().Contains(filtro) ||
                m.GrupoCodigo.ToLower().Contains(filtro)
            ).ToList();

            dgMorosos.ItemsSource = filtrada;
        }
    }
}