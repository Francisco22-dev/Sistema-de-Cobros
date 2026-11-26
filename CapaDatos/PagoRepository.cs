using System;
using System.Collections.Generic;
using MySqlConnector;
using Entidades;

namespace CapaDatos
{
    public class PagoRepository
    {
        public List<Pago> ObtenerRecientes(int limite = 100, string filtro = "")
        {
            var lista = new List<Pago>();
            using var conn = DatabaseConnection.AbrirConexionConReintento();

            string query = @"
    SELECT p.*, 
           e.NombreCompleto AS NombreEstudiante, 
           CONCAT(c.Nombre, ' (', g.Codigo, ')') AS CursoHorario,
           COALESCE((
               SELECT GROUP_CONCAT(DISTINCT pd.Referencia SEPARATOR ' / ') 
               FROM PagoDetalles pd 
               WHERE pd.PagoId = p.Id AND pd.Referencia IS NOT NULL AND pd.Referencia != ''
           ), 'S/R') AS Referencia
    FROM Pagos p
    JOIN Estudiantes e ON p.EstudianteCedula = e.Cedula
    JOIN Inscripciones i ON p.InscripcionId = i.Id
    JOIN Grupos g ON i.GrupoId = g.Id
    JOIN Cursos c ON g.CursoCodigo = c.Codigo
    WHERE p.Estado = 'Vigente' "; // <-- FILTRO: SOLO PAGOS VIGENTES (EXCLUYE DEVUELTOS)

            if (!string.IsNullOrWhiteSpace(filtro))
            {
                query += @" AND (
        p.NumeroRecibo LIKE @filtro OR 
        e.Cedula LIKE @filtro OR 
        e.NombreCompleto LIKE @filtro OR
        EXISTS (SELECT 1 FROM PagoDetalles pd2 WHERE pd2.PagoId = p.Id AND pd2.Referencia LIKE @filtro)
    ) ";
            }

            query += " ORDER BY p.FechaPago DESC, p.Id DESC LIMIT @limite;";

            using var cmd = new MySqlCommand(query, conn);
            cmd.Parameters.AddWithValue("@limite", limite);
            if (!string.IsNullOrWhiteSpace(filtro))
                cmd.Parameters.AddWithValue("@filtro", $"%{filtro.Trim()}%");

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                lista.Add(new Pago(
                    reader.GetString("NumeroRecibo"),
                    reader.GetString("EstudianteCedula"),
                    reader.GetInt32("InscripcionId"),
                    reader.GetInt32("ConceptoId"),
                    reader.GetDecimal("Total"),
                    reader.GetString("MonedaCodigo"),
                    reader.GetString("UsuarioRegistra"),
                    reader.GetDateTime("FechaVencimiento"))
                {
                    Id = reader.GetInt32("Id"),
                    TotalEnVes = reader.GetDecimal("TotalEnVes"),
                    FechaPago = reader.GetDateTime("FechaPago"),
                    Estado = reader.GetString("Estado"),
                    Observaciones = reader.IsDBNull(reader.GetOrdinal("Observaciones")) ? "" : reader.GetString("Observaciones"),
                    NombreEstudiante = reader.IsDBNull(reader.GetOrdinal("NombreEstudiante")) ? "" : reader.GetString("NombreEstudiante"),
                    CursoHorario = reader.IsDBNull(reader.GetOrdinal("CursoHorario")) ? "" : reader.GetString("CursoHorario"),
                    Referencia = reader.IsDBNull(reader.GetOrdinal("Referencia")) ? "S/R" : reader.GetString("Referencia")
                });
            }
            return lista;
        }

        public bool TieneDeuda(string cedula, DateTime hoy)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand("SELECT COUNT(*) FROM Pagos WHERE EstudianteCedula = @cedula AND (Estado = 'Vencido' OR (Estado = 'Vigente' AND FechaVencimiento < @hoy))", conn);
            cmd.Parameters.AddWithValue("@cedula", cedula);
            cmd.Parameters.AddWithValue("@hoy", hoy);
            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

        public int Agregar(Pago pago, List<PagoDetalle> detalles)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var transaction = conn.BeginTransaction();
            try
            {
                // Limpio sin el TotalEnUSD
                using var cmdPago = new MySqlCommand(
                    "INSERT INTO Pagos (NumeroRecibo, EstudianteCedula, InscripcionId, ConceptoId, FechaPago, FechaVencimiento, Total, TotalEnVes, MonedaCodigo, UsuarioRegistra, Estado, Observaciones) " +
                    "VALUES (@recibo, @cedula, @inscripcion, @concepto, @fechaPago, @vencimiento, @total, @totalVes, @moneda, @usuario, @estado, @obs)", conn, transaction);
                cmdPago.Parameters.AddWithValue("@recibo", pago.NumeroRecibo);
                cmdPago.Parameters.AddWithValue("@cedula", pago.EstudianteCedula);
                cmdPago.Parameters.AddWithValue("@inscripcion", pago.InscripcionId);
                cmdPago.Parameters.AddWithValue("@concepto", pago.ConceptoId);
                cmdPago.Parameters.AddWithValue("@fechaPago", pago.FechaPago);
                cmdPago.Parameters.AddWithValue("@vencimiento", pago.FechaVencimiento);
                cmdPago.Parameters.AddWithValue("@total", pago.Total);
                cmdPago.Parameters.AddWithValue("@totalVes", pago.TotalEnVes);
                cmdPago.Parameters.AddWithValue("@moneda", pago.MonedaCodigo);
                cmdPago.Parameters.AddWithValue("@usuario", pago.UsuarioRegistra);
                cmdPago.Parameters.AddWithValue("@estado", pago.Estado);
                cmdPago.Parameters.AddWithValue("@obs", pago.Observaciones ?? (object)DBNull.Value);
                cmdPago.ExecuteNonQuery();

                int pagoId = (int)cmdPago.LastInsertedId;

                foreach (var detalle in detalles)
                {
                    using var cmdDetalle = new MySqlCommand(
                        "INSERT INTO PagoDetalles (PagoId, MetodoPagoId, Monto, MonedaCodigo, TasaCambio, MontoEnVes, Referencia) " +
                        "VALUES (@pagoId, @metodo, @monto, @moneda, @tasa, @montoVes, @referencia)", conn, transaction);
                    cmdDetalle.Parameters.AddWithValue("@pagoId", pagoId);
                    cmdDetalle.Parameters.AddWithValue("@metodo", detalle.MetodoPagoId);
                    cmdDetalle.Parameters.AddWithValue("@monto", detalle.Monto);
                    cmdDetalle.Parameters.AddWithValue("@moneda", detalle.MonedaCodigo);
                    cmdDetalle.Parameters.AddWithValue("@tasa", detalle.TasaCambio);
                    cmdDetalle.Parameters.AddWithValue("@montoVes", detalle.MontoEnVes);
                    cmdDetalle.Parameters.AddWithValue("@referencia", detalle.Referencia ?? (object)DBNull.Value);
                    cmdDetalle.ExecuteNonQuery();
                }
                transaction.Commit();
                return pagoId;
            }
            catch { transaction.Rollback(); throw; }
        }

        public decimal ObtenerTotalHoy(DateTime fechaApertura)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand(
    "SELECT COALESCE(SUM(TotalEnVes), 0) FROM Pagos " +
    "WHERE FechaPago >= @fechaApertura AND FechaPago <= NOW() " +
    "  AND Estado = 'Vigente' " +
    "  AND (Observaciones IS NULL OR Observaciones NOT LIKE '%Excel%')", conn);
            cmd.Parameters.AddWithValue("@fechaApertura", fechaApertura);
            var result = cmd.ExecuteScalar();
            return result == DBNull.Value ? 0 : Convert.ToDecimal(result);
        }

        public Pago? ObtenerPorId(int pagoId)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand(
                "SELECT p.*, e.NombreCompleto AS NombreEstudiante " +
                "FROM Pagos p " +
                "JOIN Estudiantes e ON p.EstudianteCedula = e.Cedula " +
                "WHERE p.Id = @id LIMIT 1", conn);
            cmd.Parameters.AddWithValue("@id", pagoId);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            return new Pago
            {
                Id = reader.GetInt32("Id"),
                NumeroRecibo = reader.GetString("NumeroRecibo"),
                EstudianteCedula = reader.GetString("EstudianteCedula"),
                InscripcionId = reader.GetInt32("InscripcionId"),
                ConceptoId = reader.GetInt32("ConceptoId"),
                FechaPago = reader.GetDateTime("FechaPago"),
                FechaVencimiento = reader.GetDateTime("FechaVencimiento"),
                Total = reader.GetDecimal("Total"),
                TotalEnVes = reader.GetDecimal("TotalEnVes"),
                MonedaCodigo = reader.GetString("MonedaCodigo"),
                UsuarioRegistra = reader.GetString("UsuarioRegistra"),
                Estado = reader.GetString("Estado"),
                Observaciones = reader.IsDBNull(reader.GetOrdinal("Observaciones")) ? null : reader.GetString("Observaciones"),
                NombreEstudiante = reader.GetString("NombreEstudiante")
            };
        }

        public List<MetodoPago> ObtenerMetodosPago()
        {
            var lista = new List<MetodoPago>();
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand("SELECT Id, Codigo, Nombre, Activo FROM MetodosPago WHERE Activo = TRUE ORDER BY Id", conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                lista.Add(new MetodoPago(reader.GetString("Codigo"), reader.GetString("Nombre"))
                {
                    Id = reader.GetInt32("Id"),
                    Activo = reader.GetBoolean("Activo")
                });
            }
            return lista;
        }

        public decimal ObtenerTasaBcvParaFecha(DateTime fecha)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand(
                "SELECT Tasa FROM TasasCambio " +
                "WHERE MonedaOrigen = 'BCV' AND MonedaDestino = 'BS' AND Fecha <= @fecha " +
                "ORDER BY Fecha DESC, Id DESC LIMIT 1", conn);
            cmd.Parameters.AddWithValue("@fecha", fecha.Date);
            var obj = cmd.ExecuteScalar();
            return obj != null && obj != DBNull.Value ? Convert.ToDecimal(obj) : 1m;
        }

        public void ActualizarPagoConDetalles(Pago pagoActualizado, List<PagoDetalle> nuevosDetalles)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var tx = conn.BeginTransaction();

            try
            {
                using (var cmdDel = new MySqlCommand("DELETE FROM PagoDetalles WHERE PagoId = @pagoId", conn, tx))
                {
                    cmdDel.Parameters.AddWithValue("@pagoId", pagoActualizado.Id);
                    cmdDel.ExecuteNonQuery();
                }

                using (var cmdUpd = new MySqlCommand(
                    "UPDATE Pagos SET ConceptoId = @conceptoId, FechaPago = @fechaPago, " +
                    "Total = @total, TotalEnVes = @totalEnVes, MonedaCodigo = @moneda, Observaciones = @obs " +
                    "WHERE Id = @id", conn, tx))
                {
                    cmdUpd.Parameters.AddWithValue("@conceptoId", pagoActualizado.ConceptoId);
                    cmdUpd.Parameters.AddWithValue("@fechaPago", pagoActualizado.FechaPago);
                    cmdUpd.Parameters.AddWithValue("@total", pagoActualizado.Total);
                    cmdUpd.Parameters.AddWithValue("@totalEnVes", pagoActualizado.TotalEnVes);
                    cmdUpd.Parameters.AddWithValue("@moneda", pagoActualizado.MonedaCodigo);
                    cmdUpd.Parameters.AddWithValue("@obs", string.IsNullOrWhiteSpace(pagoActualizado.Observaciones)
                        ? (object)DBNull.Value
                        : pagoActualizado.Observaciones!.Trim());
                    cmdUpd.Parameters.AddWithValue("@id", pagoActualizado.Id);
                    cmdUpd.ExecuteNonQuery();
                }

                foreach (var d in nuevosDetalles)
                {
                    using var cmdIns = new MySqlCommand(
                        "INSERT INTO PagoDetalles (PagoId, MetodoPagoId, Monto, MonedaCodigo, TasaCambio, MontoEnVes, Referencia) " +
                        "VALUES (@pagoId, @metodoId, @monto, @moneda, @tasa, @montoVes, @ref)", conn, tx);
                    cmdIns.Parameters.AddWithValue("@pagoId", pagoActualizado.Id);
                    cmdIns.Parameters.AddWithValue("@metodoId", d.MetodoPagoId);
                    cmdIns.Parameters.AddWithValue("@monto", d.Monto);
                    cmdIns.Parameters.AddWithValue("@moneda", d.MonedaCodigo);
                    cmdIns.Parameters.AddWithValue("@tasa", d.TasaCambio);
                    cmdIns.Parameters.AddWithValue("@montoVes", d.MontoEnVes);
                    cmdIns.Parameters.AddWithValue("@ref", string.IsNullOrWhiteSpace(d.Referencia)
                        ? (object)DBNull.Value
                        : d.Referencia!.Trim());
                    cmdIns.ExecuteNonQuery();
                }

                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }
        public List<PagoDetalle> ObtenerDetalles(int pagoId)
        {
            var lista = new List<PagoDetalle>();
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand("SELECT pd.*, mp.Nombre AS MetodoNombre FROM PagoDetalles pd JOIN MetodosPago mp ON pd.MetodoPagoId = mp.Id WHERE pd.PagoId = @pagoId", conn);
            cmd.Parameters.AddWithValue("@pagoId", pagoId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                lista.Add(new PagoDetalle(reader.GetInt32("PagoId"), reader.GetInt32("MetodoPagoId"), reader.GetDecimal("Monto"), reader.GetString("MonedaCodigo"), reader.GetDecimal("TasaCambio"), reader.GetDecimal("MontoEnVes"), reader.IsDBNull(reader.GetOrdinal("Referencia")) ? null : reader.GetString("Referencia")) { Id = reader.GetInt32("Id"), MetodoNombre = reader.GetString("MetodoNombre") });
            }
            return lista;
        }
        private Pago MapearPago(MySqlDataReader reader)
        {
            return new Pago(reader.GetString("NumeroRecibo"), reader.GetString("EstudianteCedula"), reader.GetInt32("InscripcionId"), reader.GetInt32("ConceptoId"), reader.GetDecimal("Total"), reader.GetString("MonedaCodigo"), reader.GetString("UsuarioRegistra"), reader.GetDateTime("FechaVencimiento"))
            { Id = reader.GetInt32("Id"), FechaPago = reader.GetDateTime("FechaPago"), TotalEnVes = reader.GetDecimal("TotalEnVes"), Estado = reader.GetString("Estado"), Observaciones = reader.IsDBNull(reader.GetOrdinal("Observaciones")) ? null : reader.GetString("Observaciones") };
        }
        
        // Extrae la suma de TODOS los ingresos históricos protegidos en Dólares mediante cálculo matemático
        public decimal ObtenerIngresosTotalesUSD()
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();

            // Hacemos el cálculo al vuelo: Bolívares / Tasa de ese día
            string query = @"
                SELECT COALESCE(SUM(p.TotalEnVes / COALESCE((SELECT tc.Tasa FROM TasasCambio tc WHERE tc.Fecha = DATE(p.FechaPago) AND tc.MonedaOrigen = 'BCV' LIMIT 1), 1)), 0) 
                FROM Pagos p 
                WHERE p.Estado = 'Vigente'";

            using var cmd = new MySqlCommand(query, conn);
            var result = cmd.ExecuteScalar();
            return result == DBNull.Value ? 0 : Convert.ToDecimal(result);
        }
        public string? ObtenerUltimoReciboDelDia(string prefijo)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand("SELECT NumeroRecibo FROM Pagos WHERE NumeroRecibo LIKE @prefijo ORDER BY Id DESC LIMIT 1", conn);
            cmd.Parameters.AddWithValue("@prefijo", prefijo + "%");
            var result = cmd.ExecuteScalar();
            return result?.ToString();
        }
        public List<ArqueoItem> ObtenerDesglosePagosGlobal()
        {
            var lista = new List<ArqueoItem>();
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            using var cmd = new MySqlCommand("SELECT mp.Nombre AS Metodo, pd.MonedaCodigo AS Moneda, SUM(pd.Monto) AS Total FROM PagoDetalles pd JOIN Pagos p ON pd.PagoId = p.Id JOIN MetodosPago mp ON pd.MetodoPagoId = mp.Id WHERE p.Estado = 'Vigente' GROUP BY mp.Nombre, pd.MonedaCodigo", conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                lista.Add(new ArqueoItem { Metodo = reader.GetString("Metodo"), Moneda = reader.GetString("Moneda"), Total = reader.GetDecimal("Total") });
            }
            return lista;
        }
        public string? ObtenerUltimoReciboCorrelativoGlobal()
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            // Busca el último recibo oficial con estructura REC-AAAAMMDD-XXXXX
            using var cmd = new MySqlCommand(
                "SELECT NumeroRecibo FROM Pagos " +
                "WHERE NumeroRecibo REGEXP '^REC-[0-9]{8}-[0-9]+$' " +
                "ORDER BY Id DESC LIMIT 1", conn);

            var result = cmd.ExecuteScalar();
            return result?.ToString();
        }
        
    }
}