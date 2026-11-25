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

            bool esHorarioDoble = nombreHorario.IndexOf("Miércoles", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  nombreHorario.IndexOf("Miercoles", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  nombreHorario.IndexOf("Jueves", StringComparison.OrdinalIgnoreCase) >= 0;

            DateTime fechaActual = fechaInicio;

            if (esHorarioDoble)
            {
                // Genera 2 clases por semana (ej. Martes y Miércoles)
                int totalClases = semanas * 2;
                int generadas = 0;

                while (generadas < totalClases)
                {
                    // Si cae en día de clase habitual (Martes o Miércoles, o Lunes o Jueves)
                    _repository.Agregar(new ClaseProgramada
                    {
                        GrupoId = grupoId,
                        FechaClase = fechaActual,
                        Estado = "Programada"
                    });
                    generadas++;

                    // Alternar días
                    if (fechaActual.DayOfWeek == DayOfWeek.Tuesday || fechaActual.DayOfWeek == DayOfWeek.Monday)
                    {
                        fechaActual = fechaActual.AddDays(1); // Pasa al día siguiente (Miércoles o Martes)
                    }
                    else
                    {
                        fechaActual = fechaActual.AddDays(6); // Pasa a la siguiente semana
                    }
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

            _auditoria.Registrar("REGENERAR_CALENDARIO", "CalendarioClases", null, null,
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
            _auditoria.Registrar("REPROGRAMAR_CLASE", "CalendarioClases", claseId.ToString(), null, $"Clase marcada [Suspendida] y extendida al final del curso", true);
        }
    }
}