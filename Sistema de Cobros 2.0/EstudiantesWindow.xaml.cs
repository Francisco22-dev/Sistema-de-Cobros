using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CapaNegocio;
using Entidades;

namespace Sistema_de_Cobros_2._0
{
    public class GrupoComboItem
    {
        public int Id { get; set; }
        public string Codigo { get; set; } = string.Empty;
        public string Nombre { get; set; } = string.Empty;
        public DateTime FechaInicio { get; set; }
        public decimal PrecioInscripcion { get; set; }
        public decimal PrecioMensualidad { get; set; }
        public string Estado { get; set; } = string.Empty;
        public string Display => $"[{Codigo}] {Nombre} (Inicia: {FechaInicio:dd/MM/yyyy})";
    }

    public partial class EstudiantesWindow : Window
    {
        private readonly EstudianteService _estudianteService = new EstudianteService();
        private readonly InscripcionService _inscripcionService = new InscripcionService();
        private readonly GrupoService _grupoService = new GrupoService();
        private readonly CursoService _cursoService = new CursoService();
        private readonly UsuarioService _usuarioService = new UsuarioService();

        private InscripcionInfo? _seleccionada;
        private List<Curso> _cursosActivos = new List<Curso>();

        // Variables de balance para cambio de curso
        private int _clasesPagadasOrigen = 0;
        private decimal _deudaActualOrigen = 0m;
        private decimal _precioClaseOrigen = 14m;
        private Curso? _cursoOrigenActual;
        private Curso? _cursoDestinoSeleccionado;

        public EstudiantesWindow()
        {
            InitializeComponent();
            CargarCursosEnCascada();
            CargarInscripciones();
        }

        // ========================================================
        // INTERCEPTORES DE TECLADO Y LIMPIEZA AL PEGAR DEL PORTAPAPELES
        // ========================================================

        private void ValidarSoloNumeros_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !Regex.IsMatch(e.Text, "^[0-9]+$");
        }

        private void ValidarSoloLetras_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !Regex.IsMatch(e.Text, @"^[a-zA-ZáéíóúÁÉÍÓÚñÑ\s]+$");
        }

        private void PegarSoloNumeros_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetDataPresent(DataFormats.Text))
            {
                string texto = (string)e.DataObject.GetData(DataFormats.Text);
                string limpio = Regex.Replace(texto, "[^0-9]", ""); // Borra símbolos, puntos, comas y espacios
                e.CancelCommand();
                InsertarTextoLimpio(sender as TextBox, limpio);
            }
            else
            {
                e.CancelCommand();
            }
        }

        private void PegarSoloLetras_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetDataPresent(DataFormats.Text))
            {
                string texto = (string)e.DataObject.GetData(DataFormats.Text);
                string limpio = Regex.Replace(texto, @"[^a-zA-ZáéíóúÁÉÍÓÚñÑ\s]", ""); // Borra números, puntos y símbolos
                e.CancelCommand();
                InsertarTextoLimpio(sender as TextBox, limpio);
            }
            else
            {
                e.CancelCommand();
            }
        }

        private static void InsertarTextoLimpio(TextBox? tb, string textoLimpio)
        {
            if (tb == null || string.IsNullOrEmpty(textoLimpio)) return;
            int pos = tb.SelectionStart;
            string nuevo = tb.Text.Remove(pos, tb.SelectionLength).Insert(pos, textoLimpio);
            if (tb.MaxLength > 0 && nuevo.Length > tb.MaxLength)
                nuevo = nuevo.Substring(0, tb.MaxLength);
            tb.Text = nuevo;
            tb.CaretIndex = Math.Min(pos + textoLimpio.Length, tb.Text.Length);
        }

        // ========================================================
        // VALIDACIÓN ESTRICTA DE CORREOS Y DATOS
        // ========================================================

        private bool ValidarCorreoElectronico(string emailInput, out string emailFinal)
        {
            emailFinal = emailInput.Trim();
            if (string.IsNullOrWhiteSpace(emailFinal))
            {
                emailFinal = "noposee@gmail.com";
                return true;
            }

            if (!Regex.IsMatch(emailFinal, @"^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}$"))
            {
                AlertaWindow.MostrarAdvertencia("El correo electrónico no es válido. Debe tener formato correcto (Ej: nombre@gmail.com).");
                return false;
            }

            // Detección inteligente de errores de tipeo en dominios comunes
            string dominio = emailFinal.Split('@')[1].ToLower();
            string[] erroresComunes = { "gmial.com", "gamil.com", "gmal.com", "gmai.com", "gmail.con", "gmail.co", "hotmal.com", "hotmai.com", "hotmil.com", "hotmail.con", "outlok.com", "yaho.com", "yahoo.con" };

            if (erroresComunes.Contains(dominio))
            {
                AlertaWindow.MostrarAdvertencia($"El dominio '@{dominio}' parece estar mal escrito.\nVerifique si quiso escribir @gmail.com, @hotmail.com, etc.");
                return false;
            }

            return true;
        }

        private bool ValidarCamposAlumno(string cedula, string nombre, string telefono, string emailInput, out string emailValidado, bool validarCedula = true)
        {
            emailValidado = "";

            if (validarCedula && (string.IsNullOrWhiteSpace(cedula) || !Regex.IsMatch(cedula, "^[0-9]{6,10}$")))
            {
                AlertaWindow.MostrarAdvertencia("La cédula debe contener solo números y tener entre 6 y 10 dígitos.");
                return false;
            }

            if (string.IsNullOrWhiteSpace(nombre) || nombre.Length < 3 || !Regex.IsMatch(nombre, @"^[a-zA-ZáéíóúÁÉÍÓÚñÑ\s]+$"))
            {
                AlertaWindow.MostrarAdvertencia("Ingrese un nombre completo válido (mínimo 3 letras, sin números ni símbolos).");
                return false;
            }

            // Validación estricta: empieza con 0 y tiene 11 dígitos exactos
            if (string.IsNullOrWhiteSpace(telefono) || !Regex.IsMatch(telefono, "^0[0-9]{10}$"))
            {
                AlertaWindow.MostrarAdvertencia("El número de teléfono debe comenzar por '0' y contener 11 dígitos exactos (Ej: 04121234567).");
                return false;
            }

            if (!ValidarCorreoElectronico(emailInput, out emailValidado))
                return false;

            return true;
        }

        // ========================================================
        // EDICIÓN DE INFORMACIÓN DE ESTUDIANTES
        // ========================================================

        private void BtnAbrirModalEditarAlumno_Click(object sender, RoutedEventArgs e)
        {
            if (_seleccionada == null) return;

            var est = _estudianteService.ObtenerPorCedula(_seleccionada.Cedula);
            if (est == null)
            {
                AlertaWindow.MostrarError("No se encontró el expediente del estudiante.");
                return;
            }

            txtEditCedula.Text = est.Cedula;
            txtEditNombre.Text = est.NombreCompleto;
            txtEditTelefono.Text = string.IsNullOrWhiteSpace(est.Telefono) ? "0" : est.Telefono;
            txtEditEmail.Text = est.Email ?? "";

            modalEditarEstudiante.Visibility = Visibility.Visible;
        }

        private void BtnCerrarModalEditar_Click(object sender, RoutedEventArgs e)
        {
            modalEditarEstudiante.Visibility = Visibility.Collapsed;
        }

        private void BtnGuardarEdicionAlumno_Click(object sender, RoutedEventArgs e)
        {
            string cedula = txtEditCedula.Text.Trim();
            string nombre = txtEditNombre.Text.Trim();
            string telefono = txtEditTelefono.Text.Trim();

            if (!ValidarCamposAlumno(cedula, nombre, telefono, txtEditEmail.Text, out string emailValidado, validarCedula: false))
                return;

            try
            {
                var est = _estudianteService.ObtenerPorCedula(cedula);
                if (est != null)
                {
                    est.NombreCompleto = nombre;
                    est.Telefono = telefono;
                    est.Email = emailValidado;

                    _estudianteService.ActualizarEstudiante(est);
                    AlertaWindow.MostrarExito("Información del estudiante actualizada correctamente.");
                    modalEditarEstudiante.Visibility = Visibility.Collapsed;
                    CargarInscripciones();
                }
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError($"Error al actualizar alumno: {ex.Message}");
            }
        }

        // ========================================================
        // REGISTRO DE NUEVO ALUMNO (CON FICHA DEL GRUPO ESPECÍFICO)
        // ========================================================

        private void BtnGuardar_Click(object sender, RoutedEventArgs e)
        {
            string cedula = txtCedula.Text.Trim();
            string nombre = txtNombre.Text.Trim();
            string telefono = txtTelefono.Text.Trim();

            if (!ValidarCamposAlumno(cedula, nombre, telefono, txtEmail.Text, out string emailValidado))
                return;

            if (cmbNuevoCurso.SelectedValue == null || cmbNuevoGrupo.SelectedValue == null)
            {
                AlertaWindow.MostrarAdvertencia("Debe seleccionar una Carrera y un Horario/Cohorte.");
                return;
            }

            int grupoId = (int)cmbNuevoGrupo.SelectedValue;
            string cursoCodigo = (cmbNuevoCurso.SelectedValue as string) ?? "";

            var historial = _inscripcionService.ValidarHistorialInscripcion(cedula, cursoCodigo);
            if (historial.Existe)
            {
                if (historial.EstaActiva)
                {
                    AlertaWindow.MostrarError(
                        $"El estudiante {nombre} (C.I. {cedula}) ya tiene una inscripción ACTIVA en el curso '{historial.CursoNombre}' ([{historial.GrupoCodigo}]).\n\nNo se permite duplicar la inscripción en la misma carrera.");
                    return;
                }
                else
                {
                    bool continuar = AlertaWindow.SolicitarConfirmacion(
                        $"AVISO PREVIO:\nEl estudiante ya cursó anteriormente '{historial.CursoNombre}' (Estado previo: {historial.EstadoPrevio} en el grupo [{historial.GrupoCodigo}]).\n\n¿Desea registrar una nueva inscripción para que vuelva a cursar la carrera?",
                        "Inscripción Previa Detectada");

                    if (!continuar) return;
                }
            }

            try
            {
                _estudianteService.CrearEstudiante(cedula, nombre, telefono, emailValidado, null);
                _inscripcionService.RegistrarInscripcion(cedula, grupoId, "Inscripción en sistema");

                AlertaWindow.MostrarExito($"Estudiante '{nombre}' inscrito exitosamente.");

                txtCedula.Clear();
                txtNombre.Clear();
                txtTelefono.Text = "0"; // Reinicia con el 0 por defecto
                txtEmail.Clear();
                cmbNuevoCurso.SelectedIndex = -1;
                CargarInscripciones();
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError($"Error al inscribir: {ex.Message}");
            }
        }

        private void CargarCursosEnCascada()
        {
            try
            {
                _cursosActivos = _cursoService.ObtenerCursos().Where(c => c.Activo).ToList();
                cmbNuevoCurso.ItemsSource = _cursosActivos;
            }
            catch (Exception ex) { AlertaWindow.MostrarError(ex.Message); }
        }

        private void CmbNuevoCurso_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbNuevoCurso.SelectedItem is Curso cursoSeleccionado)
            {
                var grupos = _grupoService.ObtenerPorCurso(cursoSeleccionado.Codigo)
                    .Where(g => g.Activo && g.Estado != "Cancelado")
                    .Select(g => new GrupoComboItem
                    {
                        Id = g.Id,
                        Codigo = g.Codigo,
                        Nombre = string.IsNullOrWhiteSpace(g.Nombre) ? "Sin Horario" : g.Nombre,
                        FechaInicio = g.FechaInicio,
                        PrecioInscripcion = g.PrecioInscripcion ?? cursoSeleccionado.PrecioInscripcion,
                        PrecioMensualidad = g.PrecioMensualidad ?? cursoSeleccionado.PrecioMensualidad,
                        Estado = g.Estado
                    }).ToList();

                cmbNuevoGrupo.ItemsSource = grupos;
                cmbNuevoGrupo.IsEnabled = grupos.Count > 0;

                if (grupos.Count > 0)
                {
                    cmbNuevoGrupo.SelectedIndex = 0; // Esto dispara automáticamente CmbNuevoGrupo_SelectionChanged
                }
                else
                {
                    pnlInfoCurso.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                cmbNuevoGrupo.ItemsSource = null;
                cmbNuevoGrupo.IsEnabled = false;
                pnlInfoCurso.Visibility = Visibility.Collapsed;
            }
        }

        private void CmbNuevoGrupo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbNuevoGrupo.SelectedItem is GrupoComboItem grupo && cmbNuevoCurso.SelectedItem is Curso curso)
            {
                pnlInfoCurso.Visibility = Visibility.Visible;
                txtInfoCurso.Text = $"Grupo: [{grupo.Codigo}] ({grupo.Estado}) • Horario: {grupo.Nombre}\n" +
                                    $"Duración: {curso.DuracionSemanas / 4} meses ({curso.DuracionSemanas} clases) • " +
                                    $"Precio Clase Grupo: {grupo.PrecioMensualidad:N2} $ • Matrícula Grupo: {grupo.PrecioInscripcion:N2} $ • " +
                                    $"Inicia: {grupo.FechaInicio:dd/MM/yyyy}";
            }
            else
            {
                pnlInfoCurso.Visibility = Visibility.Collapsed;
            }
        }

        // ========================================================
        // TABLA DE INSCRIPCIONES Y NUMERACIÓN AL FILTRAR
        // ========================================================

        private void CargarInscripciones()
        {
            if (dgInscripciones == null) return;
            try
            {
                string filtro = txtBuscar?.Text.Trim() ?? "";
                string estado = (cmbFiltroEstado?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Todos";
                var lista = _inscripcionService.ObtenerTodasLasInscripciones(filtro, estado);

                // Regla: Numeración correlativa visible solamente al filtrar por código/búsqueda
                if (!string.IsNullOrWhiteSpace(filtro))
                {
                    colNumeroFila.Visibility = Visibility.Visible;
                    int n = 1;
                    foreach (var item in lista) item.NumeroFila = n++;
                }
                else
                {
                    colNumeroFila.Visibility = Visibility.Collapsed;
                    foreach (var item in lista) item.NumeroFila = 0;
                }

                dgInscripciones.ItemsSource = lista;
            }
            catch (Exception ex) { AlertaWindow.MostrarError(ex.Message); }
        }

        private void TxtBuscar_TextChanged(object sender, TextChangedEventArgs e) => CargarInscripciones();
        private void CmbFiltroEstado_SelectionChanged(object sender, SelectionChangedEventArgs e) => CargarInscripciones();

        private void DgInscripciones_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (dgInscripciones.SelectedItem is InscripcionInfo info)
            {
                _seleccionada = info;
                panelAcciones.IsEnabled = true;
                txtAlumnoSeleccionado.Text = $"Alumno: {info.NombreCompleto} (C.I. {info.Cedula}) - Cohorte: [{info.GrupoCodigo}] - Estado: {info.Estado}";
                txtMotivo.Text = info.Observaciones ?? "";
            }
            else
            {
                _seleccionada = null;
                panelAcciones.IsEnabled = false;
                txtAlumnoSeleccionado.Text = "Seleccione un estudiante de la tabla superior para editar sus datos, gestionar su estado o cambiarlo de curso.";
                txtMotivo.Clear();
            }
        }

        private void BtnCopiarCedulaAlumno_Click(object sender, RoutedEventArgs e)
        {
            if (_seleccionada != null)
            {
                try
                {
                    Clipboard.SetDataObject(_seleccionada.Cedula, true);
                    AlertaWindow.MostrarExito($"Cédula {_seleccionada.Cedula} copiada al portapapeles.");
                }
                catch (Exception ex)
                {
                    AlertaWindow.MostrarError($"Error al copiar: {ex.Message}");
                }
            }
        }

        // ========================================================
        // MODAL 1: CAMBIO DE HORARIO (MISMO CURSO)
        // ========================================================

        private void BtnAbrirModalCambio_Click(object sender, RoutedEventArgs e)
        {
            if (_seleccionada == null) return;

            txtModalAlumno.Text = $"Estudiante: {_seleccionada.NombreCompleto} (C.I. {_seleccionada.Cedula})";
            txtModalCurso.Text = $"Curso: {_seleccionada.CursoNombre} (Código: {_seleccionada.CursoCodigo})";
            txtModalGrupoActual.Text = $"Horario Actual: [{_seleccionada.GrupoCodigo}] {_seleccionada.GrupoNombre}";
            txtModalMotivo.Clear();

            var otrosGrupos = _grupoService.ObtenerPorCurso(_seleccionada.CursoCodigo)
                .Where(g => g.Id != _seleccionada.GrupoId && g.Activo && g.Estado != "Cancelado")
                .Select(g => new GrupoComboItem
                {
                    Id = g.Id,
                    Codigo = g.Codigo,
                    Nombre = string.IsNullOrWhiteSpace(g.Nombre) ? "Sin Horario" : g.Nombre,
                    FechaInicio = g.FechaInicio
                }).ToList();

            if (otrosGrupos.Count == 0)
            {
                AlertaWindow.MostrarAdvertencia($"No existen otros horarios activos para '{_seleccionada.CursoNombre}'.");
                return;
            }

            cmbModalNuevosGrupos.ItemsSource = otrosGrupos;
            cmbModalNuevosGrupos.SelectedIndex = 0;
            modalCambioGrupo.Visibility = Visibility.Visible;
        }

        private void BtnCerrarModalCambio_Click(object sender, RoutedEventArgs e) => modalCambioGrupo.Visibility = Visibility.Collapsed;

        private void BtnConfirmarCambioGrupo_Click(object sender, RoutedEventArgs e)
        {
            if (_seleccionada == null || cmbModalNuevosGrupos.SelectedItem is not GrupoComboItem nuevoGrupo) return;

            bool tieneDeuda = _inscripcionService.TieneDeudaPendiente(_seleccionada.Cedula);
            if (tieneDeuda)
            {
                bool continuar = AlertaWindow.SolicitarConfirmacion(
                    $"El estudiante presenta semanas pendientes de pago.\n¿Desea cambiarlo de grupo de todas formas trasladando su saldo?",
                    "Estudiante con Deuda");
                if (!continuar) return;
            }

            try
            {
                _inscripcionService.TrasladarEstudianteDeGrupo(
                    _seleccionada.InscripcionId, nuevoGrupo.Id, _seleccionada.GrupoCodigo, nuevoGrupo.Codigo, _seleccionada.Observaciones ?? "", txtModalMotivo.Text);

                AlertaWindow.MostrarExito($"Estudiante trasladado al grupo [{nuevoGrupo.Codigo}]. Pagos conservados.");
                modalCambioGrupo.Visibility = Visibility.Collapsed;
                CargarInscripciones();
            }
            catch (Exception ex) { AlertaWindow.MostrarError(ex.Message); }
        }

        // ========================================================
        // MODAL 2: CAMBIO DE CURSO / CARRERA (POR CLASES 1 A 1)
        // ========================================================

        private void BtnAbrirModalCambioCurso_Click(object sender, RoutedEventArgs e)
        {
            if (_seleccionada == null) return;

            _cursoOrigenActual = _cursosActivos.FirstOrDefault(c => c.Codigo == _seleccionada.CursoCodigo);
            var grupoActual = _grupoService.ObtenerPorCurso(_seleccionada.CursoCodigo).FirstOrDefault(g => g.Id == _seleccionada.GrupoId);
            _precioClaseOrigen = grupoActual?.PrecioMensualidad ?? _cursoOrigenActual?.PrecioMensualidad ?? 14m;

            var balance = _inscripcionService.ObtenerBalanceEstudianteEnCurso(_seleccionada.InscripcionId, _seleccionada.GrupoId, _precioClaseOrigen);
            _deudaActualOrigen = balance.DeudaUSD;
            _clasesPagadasOrigen = _precioClaseOrigen > 0 ? (int)(balance.TotalPagadoClasesUSD / _precioClaseOrigen) : 0;

            txtCursoModalAlumno.Text = $"Estudiante: {_seleccionada.NombreCompleto} (C.I. {_seleccionada.Cedula})";
            txtCursoModalOrigen.Text = $"Curso que abandona: {_seleccionada.CursoNombre} (Grupo: [{_seleccionada.GrupoCodigo}])";
            txtCursoModalClases.Text = $"Clases pagadas en este curso: {_clasesPagadasOrigen} clases ({balance.TotalPagadoClasesUSD:N2} $)";

            if (_deudaActualOrigen > 0)
            {
                bdrAlertaDeuda.Visibility = Visibility.Visible;
                txtAlertaDeudaDetalle.Text = $"Presenta una deuda pendiente de {_deudaActualOrigen:N2} $ ({balance.ClasesVistas} clases impartidas vistas sin pagar).";
            }
            else
            {
                bdrAlertaDeuda.Visibility = Visibility.Collapsed;
            }

            bool esAdmin = SesionService.Instancia.EsAdministrador();
            bdrAutorizacionAdmin.Visibility = esAdmin ? Visibility.Collapsed : Visibility.Visible;
            txtAdminUser.Clear();
            txtAdminPass.Clear();
            txtCursoModalMotivo.Clear();

            var otrosCursos = _cursosActivos.Where(c => c.Codigo != _seleccionada.CursoCodigo).ToList();
            cmbCursoModalNuevoCurso.ItemsSource = otrosCursos;
            cmbCursoModalNuevoGrupo.ItemsSource = null;
            cmbCursoModalNuevoGrupo.IsEnabled = false;

            ActualizarCondicionesClases();
            modalCambioCurso.Visibility = Visibility.Visible;
        }

        private void BtnConfirmarCambioCurso_Click(object sender, RoutedEventArgs e)
        {
            if (_seleccionada == null) return;

            if (_deudaActualOrigen > 0)
            {
                AlertaWindow.MostrarError(
                    $"TRASLADO BLOQUEADO:\n\nEl estudiante adeuda {_deudaActualOrigen:N2} $ por clases ya vistas en '{_seleccionada.CursoNombre}'.\n\nEs obligatorio que el estudiante pague las clases vistas en caja antes de realizar el cambio de carrera.");
                return;
            }

            if (cmbCursoModalNuevoCurso.SelectedItem is not Curso cursoNuevo ||
                cmbCursoModalNuevoGrupo.SelectedItem is not GrupoComboItem grupoNuevo)
            {
                AlertaWindow.MostrarAdvertencia("Debe seleccionar la nueva carrera y el horario correspondiente.");
                return;
            }

            string motivo = txtCursoModalMotivo.Text.Trim();
            if (string.IsNullOrWhiteSpace(motivo) || motivo.Length < 4)
            {
                AlertaWindow.MostrarAdvertencia("Debe indicar el motivo del cambio de carrera (mínimo 4 caracteres).");
                return;
            }

            string adminAutoriza = SesionService.Instancia.UsuarioActual?.Username ?? "Admin";
            if (!SesionService.Instancia.EsAdministrador())
            {
                string userAdmin = txtAdminUser.Text.Trim();
                string passAdmin = txtAdminPass.Password;

                if (!_usuarioService.ValidarCredenciales(userAdmin, passAdmin, out var usuarioAdmin) ||
     (usuarioAdmin!.Rol != "Admin" && usuarioAdmin.Rol != "Programador" && usuarioAdmin.Rol != "SuperAdmin"))
                {
                    AlertaWindow.MostrarError("Autorización rechazada: Credenciales de Administrador incorrectas.");
                    return;
                }
                adminAutoriza = usuarioAdmin.Username;
            }

            try
            {
                bool cobrarDiferencia = chkCobrarDiferencia.IsChecked == true;

                _inscripcionService.ProcesarCambioCursoPorClases(
                    _seleccionada,
                    grupoNuevo.Id,
                    grupoNuevo.Codigo,
                    cursoNuevo,
                    _clasesPagadasOrigen,
                    cobrarDiferencia,
                    _precioClaseOrigen,
                    motivo,
                    adminAutoriza);

                AlertaWindow.MostrarExito($"Cambio de carrera procesado hacia '{cursoNuevo.Nombre}'. Se reconocieron {_clasesPagadasOrigen} clases.");
                modalCambioCurso.Visibility = Visibility.Collapsed;
                CargarInscripciones();
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError($"Error al cambiar de curso: {ex.Message}");
            }
        }

        private void CmbCursoModalNuevoCurso_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbCursoModalNuevoCurso.SelectedItem is Curso cursoNuevo)
            {
                _cursoDestinoSeleccionado = cursoNuevo;
                var grupos = _grupoService.ObtenerPorCurso(cursoNuevo.Codigo)
                    .Where(g => g.Activo && g.Estado != "Cancelado")
                    .Select(g => new GrupoComboItem
                    {
                        Id = g.Id,
                        Codigo = g.Codigo,
                        Nombre = string.IsNullOrWhiteSpace(g.Nombre) ? "Sin Horario" : g.Nombre,
                        FechaInicio = g.FechaInicio,
                        PrecioMensualidad = g.PrecioMensualidad ?? cursoNuevo.PrecioMensualidad
                    }).ToList();

                cmbCursoModalNuevoGrupo.ItemsSource = grupos;
                cmbCursoModalNuevoGrupo.IsEnabled = grupos.Count > 0;
                if (grupos.Count > 0) cmbCursoModalNuevoGrupo.SelectedIndex = 0;
            }
            else
            {
                _cursoDestinoSeleccionado = null;
                cmbCursoModalNuevoGrupo.ItemsSource = null;
                cmbCursoModalNuevoGrupo.IsEnabled = false;
            }
            ActualizarCondicionesClases();
        }

        private void CmbCursoModalNuevoGrupo_SelectionChanged(object sender, SelectionChangedEventArgs e) { }
        private void ChkCobrarDiferencia_Changed(object sender, RoutedEventArgs e) => ActualizarCondicionesClases();

        private void ActualizarCondicionesClases()
        {
            if (txtInfoClasesReconocidas == null) return;

            txtInfoClasesReconocidas.Text = $"• Se acreditarán {_clasesPagadasOrigen} clase(s) en la nueva carrera.";

            if (_cursoDestinoSeleccionado != null && _cursoDestinoSeleccionado.PrecioMensualidad > _precioClaseOrigen)
            {
                pnlDiferenciaPrecio.Visibility = Visibility.Visible;
                decimal difPorClase = _cursoDestinoSeleccionado.PrecioMensualidad - _precioClaseOrigen;
                decimal totalDif = difPorClase * _clasesPagadasOrigen;
                txtInfoDiferencia.Text = $"Diferencia por clase ({difPorClase:N2} $ c/u) • Total a pagar: {totalDif:N2} $";
            }
            else
            {
                pnlDiferenciaPrecio.Visibility = Visibility.Collapsed;
                chkCobrarDiferencia.IsChecked = false;
            }
        }

        private void BtnCerrarModalCambioCurso_Click(object sender, RoutedEventArgs e) => modalCambioCurso.Visibility = Visibility.Collapsed;

        // ========================================================
        // GESTIÓN DE ESTADOS
        // ========================================================

        private void AplicarCambioEstado(string nuevoEstado, string accionNombre)
        {
            if (_seleccionada == null) return;

            if (!AlertaWindow.SolicitarConfirmacion($"¿Está seguro de marcar la inscripción de '{_seleccionada.NombreCompleto}' como {nuevoEstado.ToUpper()}?", $"Confirmar {accionNombre}"))
                return;

            try
            {
                _inscripcionService.CambiarEstadoInscripcion(_seleccionada.InscripcionId, nuevoEstado, txtMotivo.Text);
                AlertaWindow.MostrarExito($"Inscripción cambiada a '{nuevoEstado}' exitosamente.");
                CargarInscripciones();
            }
            catch (Exception ex)
            {
                AlertaWindow.MostrarError(ex.Message);
            }
        }

        private void BtnSuspender_Click(object sender, RoutedEventArgs e) => AplicarCambioEstado("Suspendida", "Suspensión");
        private void BtnCancelar_Click(object sender, RoutedEventArgs e) => AplicarCambioEstado("Cancelada", "Cancelación por Deserción");
        private void BtnReactivar_Click(object sender, RoutedEventArgs e) => AplicarCambioEstado("Activa", "Reactivación");
    }
}