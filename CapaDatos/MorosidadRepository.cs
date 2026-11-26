using System;
using System.Collections.Generic;
using MySqlConnector;
using Entidades;

namespace CapaDatos
{
    public class MorosidadRepository
    {
        public List<MorosidadInfo> ObtenerMorosos(DateTime hoy)
        {
            var lista = new List<MorosidadInfo>();
            using var conn = DatabaseConnection.AbrirConexionConReintento();

            // 1. Tasas del día
            decimal tasaBCV = 1m, tasaEUR = 1m, tasaUSDT = 1m;
            using (var cmdTasas = new MySqlCommand("SELECT MonedaOrigen, Tasa FROM TasasCambio WHERE Fecha = @hoy", conn))
            {
                cmdTasas.Parameters.AddWithValue("@hoy", hoy.Date);
                using var readerTasas = cmdTasas.ExecuteReader();
                while (readerTasas.Read())
                {
                    string moneda = readerTasas.GetString("MonedaOrigen");
                    decimal tasa = readerTasas.GetDecimal("Tasa");
                    if (moneda == "BCV") tasaBCV = tasa;
                    else if (moneda == "EUR") tasaEUR = tasa;
                    else if (moneda == "USDT") tasaUSDT = tasa;
                }
            }

            // 2. Consulta con Email y detección de grupos de 2 clases por semana
            string query = @"
                SELECT 
                    e.Cedula, e.NombreCompleto, e.Telefono, COALESCE(e.Email, '') AS Email,
                    c.Codigo AS CursoCodigo,
                    c.Nombre AS CursoNombre,
                    c.DuracionSemanas,
                    g.Codigo AS GrupoCodigo,
                    COALESCE(g.Nombre, '') AS GrupoNombre,
                    CONCAT(c.Nombre, ' (', g.Codigo, ')') AS CursoConGrupo,
                    COALESCE(g.PrecioMensualidad, c.PrecioMensualidad) AS PrecioClase,

                    (SELECT COUNT(*) FROM CalendarioClases cc 
                     WHERE cc.GrupoId = i.GrupoId AND cc.FechaClase < @hoy AND cc.Estado NOT IN ('Nula', 'Festivo')) AS ClasesImpartidas,

                    (SELECT COUNT(*) FROM CalendarioClases cc 
                     WHERE cc.GrupoId = i.GrupoId AND cc.Estado NOT IN ('Nula', 'Festivo')) AS TotalClasesActivas,

                    COALESCE((
                        SELECT SUM(p.TotalEnVes / COALESCE((SELECT tc.Tasa FROM TasasCambio tc WHERE tc.Fecha = DATE(p.FechaPago) AND tc.MonedaOrigen = 'BCV' LIMIT 1), 1)) 
                        FROM Pagos p WHERE p.InscripcionId = i.Id AND p.Estado = 'Vigente' AND p.ConceptoId IN (2, 3)
                    ), 0) AS TotalPagadoHistoricoUSD

                FROM Inscripciones i
                JOIN Estudiantes e ON i.EstudianteCedula = e.Cedula
                JOIN Grupos g ON i.GrupoId = g.Id
                JOIN Cursos c ON g.CursoCodigo = c.Codigo
                WHERE i.Estado = 'Activa'";

            using var cmd = new MySqlCommand(query, conn);
            cmd.Parameters.AddWithValue("@hoy", hoy.Date);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                int clases = reader.GetInt32("ClasesImpartidas");
                int duracionSemanas = reader.GetInt32("DuracionSemanas");
                int totalClasesActivas = reader.GetInt32("TotalClasesActivas");
                string grupoNombre = reader.GetString("GrupoNombre");

                decimal precioSemanal = reader.GetDecimal("PrecioClase");
                decimal pagadoUSD = reader.GetDecimal("TotalPagadoHistoricoUSD");

                bool esDosClasesPorSemana = (duracionSemanas > 0 && totalClasesActivas > duracionSemanas) ||
                                            EsHorarioDoble(grupoNombre);

                int clasesPorSemana = esDosClasesPorSemana ? 2 : 1;
                decimal precioPorSesion = esDosClasesPorSemana ? (precioSemanal / 2m) : precioSemanal;

                decimal costoTotalUSD = Math.Round(clases * precioPorSesion, 2);
                decimal deudaUSD = Math.Round(costoTotalUSD - pagadoUSD, 2);

                if (deudaUSD > 0)
                {
                    decimal deudaBCV = Math.Round(deudaUSD * tasaBCV, 2);
                    decimal deudaEUR = Math.Round(deudaUSD * tasaEUR, 2);
                    decimal deudaUSDT = Math.Round(deudaUSD * tasaUSDT, 2);

                    string cursoConGrupo = reader.IsDBNull(reader.GetOrdinal("CursoConGrupo"))
                        ? reader.GetString("CursoNombre")
                        : reader.GetString("CursoConGrupo");
                    string grupoCodigo = reader.IsDBNull(reader.GetOrdinal("GrupoCodigo"))
                        ? ""
                        : reader.GetString("GrupoCodigo");
                    string cursoCodigo = reader.IsDBNull(reader.GetOrdinal("CursoCodigo"))
                        ? ""
                        : reader.GetString("CursoCodigo");

                    lista.Add(new MorosidadInfo
                    {
                        Cedula = reader.GetString("Cedula"),
                        NombreCompleto = reader.GetString("NombreCompleto"),
                        Telefono = reader.IsDBNull(reader.GetOrdinal("Telefono")) ? "" : reader.GetString("Telefono"),
                        Email = reader.IsDBNull(reader.GetOrdinal("Email")) ? "" : reader.GetString("Email"),
                        Curso = cursoConGrupo,
                        CursoCodigo = cursoCodigo,
                        GrupoCodigo = grupoCodigo,
                        ClasesImpartidas = clases,
                        ClasesPorSemana = clasesPorSemana,
                        TotalPagado = pagadoUSD,
                        DeudaUSD = deudaUSD,
                        DeudaBCV = deudaBCV,
                        DeudaEUR = deudaEUR,
                        DeudaUSDT = deudaUSDT,
                        PrecioClase = precioSemanal
                    });
                }
            }
            return lista;
        }

        private static bool EsHorarioDoble(string? nombreHorario)
        {
            if (string.IsNullOrWhiteSpace(nombreHorario)) return false;

            string lower = nombreHorario.ToLowerInvariant();
            int diasEncontrados = 0;

            if (lower.Contains("lunes")) diasEncontrados++;
            if (lower.Contains("martes")) diasEncontrados++;
            if (lower.Contains("miércoles") || lower.Contains("miercoles")) diasEncontrados++;
            if (lower.Contains("jueves")) diasEncontrados++;
            if (lower.Contains("viernes")) diasEncontrados++;
            if (lower.Contains("sábado") || lower.Contains("sabado")) diasEncontrados++;
            if (lower.Contains("domingo")) diasEncontrados++;

            return diasEncontrados >= 2;
        }
    }
}