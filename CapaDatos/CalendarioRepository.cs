using System;
using System.Collections.Generic;
using MySqlConnector;
using Entidades;

namespace CapaDatos
{
    public class CalendarioRepository
    {
        public List<ClaseProgramada> ObtenerPorGrupo(int grupoId)
        {
            var lista = new List<ClaseProgramada>();
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand("SELECT * FROM CalendarioClases WHERE GrupoId = @grupo ORDER BY FechaClase", conn);
            cmd.Parameters.AddWithValue("@grupo", grupoId);
            using var reader = cmd.ExecuteReader();

            int numeroClase = 1;
            while (reader.Read())
            {
                string estado = reader.GetString("Estado");
                string obs;

                if (estado == "Nula")
                {
                    obs = "[Suspendida]"; // No consume número de clase
                }
                else if (estado == "Festivo")
                {
                    obs = "[Feriado]";
                }
                else
                {
                    obs = $"Clase {numeroClase}";
                    numeroClase++; // Solo incrementa en clases efectivas
                }

                lista.Add(new ClaseProgramada
                {
                    Id = reader.GetInt32("Id"),
                    GrupoId = reader.GetInt32("GrupoId"),
                    FechaClase = reader.GetDateTime("FechaClase"),
                    Estado = estado,
                    Observaciones = obs
                });
            }
            return lista;
        }

        public void LimpiarClasesDeGrupo(int grupoId)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand("DELETE FROM CalendarioClases WHERE GrupoId = @grupo", conn);
            cmd.Parameters.AddWithValue("@grupo", grupoId);
            cmd.ExecuteNonQuery();
        }

        public void Agregar(ClaseProgramada clase)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand(
                "INSERT INTO CalendarioClases (GrupoId, FechaClase, Estado, Observaciones) " +
                "VALUES (@grupo, @fecha, @estado, @obs)", conn);
            cmd.Parameters.AddWithValue("@grupo", clase.GrupoId);
            cmd.Parameters.AddWithValue("@fecha", clase.FechaClase);
            cmd.Parameters.AddWithValue("@estado", clase.Estado);
            cmd.Parameters.AddWithValue("@obs", clase.Observaciones ?? (object)DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        public void ActualizarEstado(int id, string nuevoEstado)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand("UPDATE CalendarioClases SET Estado = @estado WHERE Id = @id", conn);
            cmd.Parameters.AddWithValue("@estado", nuevoEstado);
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }

        public (int duracionSemanas, DateTime fechaInicio, string nombreHorario) ObtenerDatosParaGeneracion(int grupoId)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand(
                "SELECT c.DuracionSemanas, g.FechaInicio, COALESCE(g.Nombre, '') AS NombreHorario FROM Grupos g " +
                "JOIN Cursos c ON g.CursoCodigo = c.Codigo WHERE g.Id = @id", conn);
            cmd.Parameters.AddWithValue("@id", grupoId);
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                return (reader.GetInt32("DuracionSemanas"), reader.GetDateTime("FechaInicio"), reader.GetString("NombreHorario"));
            }
            return (0, DateTime.Now, "");
        }

        public (int Impartidas, int Total, int Nulas, DateTime? ProximaFecha) ObtenerProgresoGrupoAutomatico(int grupoId)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();

            int total = 0;
            using (var cmd = new MySqlCommand("SELECT COUNT(*) FROM CalendarioClases WHERE GrupoId = @gId", conn))
            {
                cmd.Parameters.AddWithValue("@gId", grupoId);
                total = Convert.ToInt32(cmd.ExecuteScalar());
            }

            int impartidas = 0;
            using (var cmd = new MySqlCommand(
                "SELECT COUNT(*) FROM CalendarioClases WHERE GrupoId = @gId AND FechaClase < CURDATE() AND Estado NOT IN ('Nula', 'Festivo')", conn))
            {
                cmd.Parameters.AddWithValue("@gId", grupoId);
                impartidas = Convert.ToInt32(cmd.ExecuteScalar());
            }

            int nulas = 0;
            using (var cmd = new MySqlCommand("SELECT COUNT(*) FROM CalendarioClases WHERE GrupoId = @gId AND Estado = 'Nula'", conn))
            {
                cmd.Parameters.AddWithValue("@gId", grupoId);
                nulas = Convert.ToInt32(cmd.ExecuteScalar());
            }

            DateTime? proxima = null;
            using (var cmd = new MySqlCommand(
                "SELECT MIN(FechaClase) FROM CalendarioClases WHERE GrupoId = @gId AND FechaClase >= CURDATE() AND Estado NOT IN ('Nula', 'Festivo')", conn))
            {
                cmd.Parameters.AddWithValue("@gId", grupoId);
                var obj = cmd.ExecuteScalar();
                if (obj != null && obj != DBNull.Value) proxima = Convert.ToDateTime(obj);
            }

            return (impartidas, total, nulas, proxima);
        }

        public void AgregarClaseAlFinal(int grupoId, string motivo)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();

            DateTime ultimaFecha = DateTime.Now.Date;
            using (var cmdUltima = new MySqlCommand("SELECT MAX(FechaClase) FROM CalendarioClases WHERE GrupoId = @gId", conn))
            {
                cmdUltima.Parameters.AddWithValue("@gId", grupoId);
                var obj = cmdUltima.ExecuteScalar();
                if (obj != null && obj != DBNull.Value) ultimaFecha = Convert.ToDateTime(obj);
            }

            DateTime nuevaFecha = ultimaFecha.AddDays(7);

            using var cmd = new MySqlCommand(
                "INSERT INTO CalendarioClases (GrupoId, FechaClase, Estado, Observaciones) " +
                "VALUES (@gId, @fecha, 'Programada', @obs)", conn);
            cmd.Parameters.AddWithValue("@gId", grupoId);
            cmd.Parameters.AddWithValue("@fecha", nuevaFecha);
            cmd.Parameters.AddWithValue("@obs", motivo);
            cmd.ExecuteNonQuery();
        }

        public void ReajustarFechasCalendario(int grupoId, DateTime nuevaFechaInicio)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            var clases = ObtenerPorGrupo(grupoId);
            DateTime fechaActual = nuevaFechaInicio;

            foreach (var clase in clases)
            {
                using var cmd = new MySqlCommand("UPDATE CalendarioClases SET FechaClase = @fecha WHERE Id = @id", conn);
                cmd.Parameters.AddWithValue("@fecha", fechaActual);
                cmd.Parameters.AddWithValue("@id", clase.Id);
                cmd.ExecuteNonQuery();

                fechaActual = fechaActual.AddDays(7);
            }
        }
        public void RevertirClaseNula(int claseId, int grupoId)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var trans = conn.BeginTransaction();

            try
            {
                // 1. Revertir el estado de la clase a 'Programada'
                using var cmdRevertir = new MySqlCommand(
                    "UPDATE CalendarioClases SET Estado = 'Programada' WHERE Id = @claseId", conn, trans);
                cmdRevertir.Parameters.AddWithValue("@claseId", claseId);
                cmdRevertir.ExecuteNonQuery();

                // 2. Eliminar la última clase programada que se había añadido como reposición al final
                using var cmdQuitarUltima = new MySqlCommand(
                    "DELETE FROM CalendarioClases WHERE GrupoId = @grupoId AND Estado = 'Programada' ORDER BY FechaClase DESC LIMIT 1", conn, trans);
                cmdQuitarUltima.Parameters.AddWithValue("@grupoId", grupoId);
                cmdQuitarUltima.ExecuteNonQuery();

                trans.Commit();
            }
            catch
            {
                trans.Rollback();
                throw;
            }
        }
    }
}