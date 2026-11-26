using System;
using System.Collections.Generic;
using CapaDatos;
using Entidades;

namespace CapaNegocio
{
    public class CalendarioService
    {
        private readonly CalendarioRepository _repository = new CalendarioRepository();
        private readonly AuditorService _auditoria = new AuditorService();

        public List<ClaseProgramada> ObtenerPorGrupo(int grupoId) => _repository.ObtenerPorGrupo(grupoId);

        public void CambiarEstado(int claseId, string nuevoEstado)
        {
            try
            {
                _repository.ActualizarEstado(claseId, nuevoEstado);
                _auditoria.Registrar("UPDATE", "CalendarioClases", claseId.ToString(), null, $"Estado de clase: {nuevoEstado}", true);
            }
            catch (Exception ex)
            {
                _auditoria.Registrar("UPDATE", "CalendarioClases", claseId.ToString(), null, ex.Message, false);
                throw;
            }
        }

        public static List<DayOfWeek> ObtenerDiasDeHorario(string? nombreHorario)
        {
            var dias = new List<DayOfWeek>();
            if (string.IsNullOrWhiteSpace(nombreHorario)) return dias;

            string lower = nombreHorario.ToLowerInvariant();
            if (lower.Contains("lunes")) dias.Add(DayOfWeek.Monday);
            if (lower.Contains("martes")) dias.Add(DayOfWeek.Tuesday);
            if (lower.Contains("miércoles") || lower.Contains("miercoles")) dias.Add(DayOfWeek.Wednesday);
            if (lower.Contains("jueves")) dias.Add(DayOfWeek.Thursday);
            if (lower.Contains("viernes")) dias.Add(DayOfWeek.Friday);
            if (lower.Contains("sábado") || lower.Contains("sabado")) dias.Add(DayOfWeek.Saturday);
            if (lower.Contains("domingo")) dias.Add(DayOfWeek.Sunday);

            return dias;
        }

        public static bool EsHorarioDoble(string? nombreHorario)
        {
            return ObtenerDiasDeHorario(nombreHorario).Count >= 2;
        }

        public void GenerarClasesAutomaticas(int grupoId)
        {
            // Regla 10: Solo Administrador o Programador puede generar o regenerar
            if (!SesionService.Instancia.EsAdministrador())
            {
                throw new InvalidOperationException("Acceso Denegado: Solo los administradores pueden generar o regenerar el cronograma de clases.");
            }

            var (semanas, fechaInicio, nombreHorario) = _repository.ObtenerDatosParaGeneracion(grupoId);
            if (semanas <= 0) throw new InvalidOperationException("La duración en semanas del curso no es válida.");

            // Regla 1: Limpieza previa total de las clases viejas de este grupo específico
            _repository.LimpiarClasesDeGrupo(grupoId);

            var diasHorario = ObtenerDiasDeHorario(nombreHorario);
            bool esHorarioDoble = diasHorario.Count >= 2;
            DateTime fechaActual = fechaInicio;

            if (esHorarioDoble)
            {
                // Si la fecha inicial no cae en ninguno de los dos días del horario, avanza al primer día válido
                int ajusteInicial = 0;
                while (!diasHorario.Contains(fechaActual.DayOfWeek) && ajusteInicial < 7)
                {
                    fechaActual = fechaActual.AddDays(1);
                    ajusteInicial++;
                }

                // Genera 2 clases por semana (ej. Martes y Miércoles, Lunes y Miércoles, Martes y Jueves)
                int totalClases = semanas * 2;
                int generadas = 0;

                while (generadas < totalClases)
                {
                    _repository.Agregar(new ClaseProgramada
                    {
                        GrupoId = grupoId,
                        FechaClase = fechaActual,
                        Estado = "Programada"
                    });
                    generadas++;

                    // Avanza al siguiente día que pertenezca al horario (ej. Martes -> Miércoles -> Martes)
                    int guard = 0;
                    do
                    {
                        fechaActual = fechaActual.AddDays(1);
                        guard++;
                    }
                    while (!diasHorario.Contains(fechaActual.DayOfWeek) && guard < 7);
                }
            }
            else
            {
                // Horario regular: 1 clase cada 7 días
                for (int i = 0; i < semanas; i++)
                {
                    if (fechaActual.DayOfWeek == DayOfWeek.Sunday)
                        fechaActual = fechaActual.AddDays(1);

                    _repository.Agregar(new ClaseProgramada
                    {
                        GrupoId = grupoId,
                        FechaClase = fechaActual,
                        Estado = "Programada"
                    });
                    fechaActual = fechaActual.AddDays(7);
                }
            }

            _auditoria.Registrar("REGENERAR_CALENDARIO", "CalendarioClases", grupoId.ToString(), null,
                $"Cronograma regenerado para Grupo ID {grupoId}. Semanas: {semanas}, Inicio: {fechaInicio:d}, Horario: {nombreHorario}", true);
        }

        public (int Impartidas, int Total, int Nulas, DateTime? ProximaFecha) ObtenerResumenAutomatico(int grupoId)
        {
            return _repository.ObtenerProgresoGrupoAutomatico(grupoId);
        }

        public void AnularYReprogramarClase(int claseId, int grupoId, string motivo)
        {
            _repository.ActualizarEstado(claseId, "Nula");
            _repository.AgregarClaseAlFinal(grupoId, motivo);
            _auditoria.Registrar("REPROGRAMAR_CLASE", "CalendarioClases", claseId.ToString(), null, "Clase marcada [Suspendida] y extendida al final del curso", true);
        }

        public void RevertirClaseNula(int claseId, int grupoId)
        {
            _repository.RevertirClaseNula(claseId, grupoId);
            _auditoria.Registrar("REVERTIR_CLASE_NULA", "CalendarioClases", claseId.ToString(), null,
                $"Clase ID {claseId} restaurada a válida y reposición final eliminada en Grupo {grupoId}", true);
        }
    }
}