using System;
using System.Collections.Generic;
using MySqlConnector;
using Entidades;

namespace CapaDatos
{
    public class MorosidadRepository
    {
        private const decimal TOLERANCIA_REDONDEO_USD = 0.10m;

        public List<MorosidadInfo> ObtenerMorosos(DateTime hoy)
        {
            var lista = new List<MorosidadInfo>();
            using var conn = DatabaseConnection.AbrirConexionConReintento();

            // 1. Tasas vigentes (hoy o última registrada)
            decimal tasaBCV = 1m, tasaEUR = 1m, tasaUSDT = 1m;
            using (var cmdTasas = new MySqlCommand(
                "SELECT t1.MonedaOrigen, t1.Tasa " +
                "FROM TasasCambio t1 " +
                "INNER JOIN (SELECT MonedaOrigen, MAX(Fecha) AS MaxFecha FROM TasasCambio WHERE MonedaDestino = 'BS' AND Fecha <= @hoy GROUP BY MonedaOrigen) t2 " +
                "ON t1.MonedaOrigen = t2.MonedaOrigen AND t1.Fecha = t2.MaxFecha AND t1.MonedaDestino = 'BS'", conn))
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

            // 2. Consulta optimizada: toma PagoDetalles.Monto directo si pagó en $/BCV (inmune a cambios de tasa),
            // y solo convierte a tasa del día los montos pagados en BS (con respaldo a Pagos si no tiene detalles).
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
                    COALESCE(cal.ClasesImpartidas, 0) AS ClasesImpartidas,
                    COALESCE(cal.TotalClasesActivas, 0) AS TotalClasesActivas,
                    COALESCE(pag.TotalPagadoUSD, 0) AS TotalPagadoUSD
                FROM Inscripciones i
                JOIN Estudiantes e ON i.EstudianteCedula = e.Cedula
                JOIN Grupos g ON i.GrupoId = g.Id
                JOIN Cursos c ON g.CursoCodigo = c.Codigo
                LEFT JOIN (
                    SELECT 
                        GrupoId,
                        SUM(CASE WHEN FechaClase < @hoy AND Estado NOT IN ('Nula', 'Festivo') THEN 1 ELSE 0 END) AS ClasesImpartidas,
                        SUM(CASE WHEN Estado NOT IN ('Nula', 'Festivo') THEN 1 ELSE 0 END) AS TotalClasesActivas
                    FROM CalendarioClases
                    GROUP BY GrupoId
                ) cal ON cal.GrupoId = i.GrupoId
                LEFT JOIN (
                    SELECT 
                        p.InscripcionId,
                        SUM(
                            CASE 
                                WHEN EXISTS (SELECT 1 FROM PagoDetalles pd0 WHERE pd0.PagoId = p.Id) THEN
                                    (SELECT COALESCE(SUM(
                                        CASE 
                                            WHEN pd.MonedaCodigo IN ('BCV', 'USD', '$') THEN pd.Monto
                                            ELSE pd.MontoEnVes / COALESCE(
                                                tc.Tasa,
                                                (SELECT tc2.Tasa FROM TasasCambio tc2 
                                                 WHERE tc2.MonedaOrigen = 'BCV' AND tc2.MonedaDestino = 'BS' AND tc2.Fecha <= DATE(p.FechaPago) 
                                                 ORDER BY tc2.Fecha DESC, tc2.Id DESC LIMIT 1),
                                                1
                                            )
                                        END
                                    ), 0) FROM PagoDetalles pd WHERE pd.PagoId = p.Id)
                                ELSE
                                    CASE 
                                        WHEN p.MonedaCodigo IN ('BCV', 'USD', '$') THEN p.Total
                                        ELSE p.TotalEnVes / COALESCE(
                                            tc.Tasa,
                                            (SELECT tc2.Tasa FROM TasasCambio tc2 
                                             WHERE tc2.MonedaOrigen = 'BCV' AND tc2.MonedaDestino = 'BS' AND tc2.Fecha <= DATE(p.FechaPago) 
                                             ORDER BY tc2.Fecha DESC, tc2.Id DESC LIMIT 1),
                                            1
                                        )
                                    END
                            END
                        ) AS TotalPagadoUSD
                    FROM Pagos p
                    LEFT JOIN TasasCambio tc 
                        ON tc.Fecha = DATE(p.FechaPago) 
                       AND tc.MonedaOrigen = 'BCV' 
                       AND tc.MonedaDestino = 'BS'
                    WHERE p.Estado = 'Vigente' AND p.ConceptoId IN (2, 3)
                    GROUP BY p.InscripcionId
                ) pag ON pag.InscripcionId = i.Id
                WHERE i.Estado = 'Activa'";

            using var cmd = new MySqlCommand(query, conn);
            cmd.Parameters.AddWithValue("@hoy", hoy.Date);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                int clasesImpartidas = Convert.ToInt32(reader.GetDecimal("ClasesImpartidas"));
                int duracionSemanas = reader.GetInt32("DuracionSemanas");
                int totalClasesActivas = Convert.ToInt32(reader.GetDecimal("TotalClasesActivas"));
                string grupoNombre = reader.GetString("GrupoNombre");

                decimal precioSemanal = reader.GetDecimal("PrecioClase");
                decimal pagadoUSD = Math.Round(reader.GetDecimal("TotalPagadoUSD"), 2);

                bool esDosClasesPorSemana = (duracionSemanas > 0 && totalClasesActivas > duracionSemanas) ||
                                            EsHorarioDoble(grupoNombre);

                int clasesPorSemana = esDosClasesPorSemana ? 2 : 1;
                decimal precioPorSesion = esDosClasesPorSemana ? (precioSemanal / 2m) : precioSemanal;

                // Cuántas clases completas ha pagado (con tolerancia mínima por redondeo cambiario)
                int clasesPagadas = precioPorSesion > 0
                    ? (int)Math.Floor((pagadoUSD + TOLERANCIA_REDONDEO_USD) / precioPorSesion)
                    : 0;

                // Abono parcial sobrante a favor del estudiante
                decimal abonoParcialUSD = precioPorSesion > 0
                    ? Math.Max(0m, Math.Round(pagadoUSD - (clasesPagadas * precioPorSesion), 2))
                    : 0m;

                // Cuántas clases debe realmente = Impartidas - Pagadas
                int clasesQueDebe = Math.Max(0, clasesImpartidas - clasesPagadas);

                if (clasesQueDebe > 0)
                {
                    decimal deudaBrutaUSD = Math.Round(clasesQueDebe * precioPorSesion, 2);
                    decimal deudaUSD = Math.Max(0m, Math.Round(deudaBrutaUSD - abonoParcialUSD, 2));

                    if (deudaUSD > TOLERANCIA_REDONDEO_USD)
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
                            ClasesImpartidas = clasesImpartidas,
                            ClasesPagadas = clasesPagadas,
                            ClasesPorSemana = clasesPorSemana,
                            TotalPagado = pagadoUSD,
                            AbonoParcialUSD = abonoParcialUSD,
                            DeudaUSD = deudaUSD,
                            DeudaBCV = deudaBCV,
                            DeudaEUR = deudaEUR,
                            DeudaUSDT = deudaUSDT,
                            PrecioClase = precioSemanal
                        });
                    }
                }
            }
            return lista;
        }

        public ResumenClasesEstudiante? ObtenerResumenClasesPagadas(int inscripcionId, DateTime hoy)
        {
            using var conn = DatabaseConnection.AbrirConexionConReintento();
            string query = @"
                SELECT 
                    i.Id AS InscripcionId,
                    e.NombreCompleto,
                    CONCAT(c.Nombre, ' (', g.Codigo, ')') AS CursoGrupo,
                    c.DuracionSemanas,
                    COALESCE(g.Nombre, '') AS GrupoNombre,
                    COALESCE(g.PrecioMensualidad, c.PrecioMensualidad) AS PrecioClase,
                    (SELECT COUNT(*) FROM CalendarioClases cc WHERE cc.GrupoId = i.GrupoId AND cc.FechaClase < @hoy AND cc.Estado NOT IN ('Nula', 'Festivo')) AS ClasesImpartidas,
                    (SELECT COUNT(*) FROM CalendarioClases cc WHERE cc.GrupoId = i.GrupoId AND cc.Estado NOT IN ('Nula', 'Festivo')) AS TotalClasesActivas,
                    COALESCE((
                        SELECT SUM(
                            CASE 
                                WHEN EXISTS (SELECT 1 FROM PagoDetalles pd0 WHERE pd0.PagoId = p.Id) THEN
                                    (SELECT COALESCE(SUM(
                                        CASE 
                                            WHEN pd.MonedaCodigo IN ('BCV', 'USD', '$') THEN pd.Monto
                                            ELSE pd.MontoEnVes / COALESCE(
                                                tc.Tasa,
                                                (SELECT tc2.Tasa FROM TasasCambio tc2 
                                                 WHERE tc2.MonedaOrigen = 'BCV' AND tc2.MonedaDestino = 'BS' AND tc2.Fecha <= DATE(p.FechaPago) 
                                                 ORDER BY tc2.Fecha DESC, tc2.Id DESC LIMIT 1),
                                                1
                                            )
                                        END
                                    ), 0) FROM PagoDetalles pd WHERE pd.PagoId = p.Id)
                                ELSE
                                    CASE 
                                        WHEN p.MonedaCodigo IN ('BCV', 'USD', '$') THEN p.Total
                                        ELSE p.TotalEnVes / COALESCE(
                                            tc.Tasa,
                                            (SELECT tc2.Tasa FROM TasasCambio tc2 
                                             WHERE tc2.MonedaOrigen = 'BCV' AND tc2.MonedaDestino = 'BS' AND tc2.Fecha <= DATE(p.FechaPago) 
                                             ORDER BY tc2.Fecha DESC, tc2.Id DESC LIMIT 1),
                                            1
                                        )
                                    END
                            END
                        )
                        FROM Pagos p
                        LEFT JOIN TasasCambio tc 
                            ON tc.Fecha = DATE(p.FechaPago) 
                           AND tc.MonedaOrigen = 'BCV' 
                           AND tc.MonedaDestino = 'BS'
                        WHERE p.InscripcionId = i.Id AND p.Estado = 'Vigente' AND p.ConceptoId IN (2, 3)
                    ), 0) AS TotalPagadoUSD,
                    (SELECT COUNT(*) FROM Pagos p WHERE p.InscripcionId = i.Id AND p.Estado = 'Vigente' AND p.ConceptoId = 1) AS PagosMatricula
                FROM Inscripciones i
                JOIN Estudiantes e ON i.EstudianteCedula = e.Cedula
                JOIN Grupos g ON i.GrupoId = g.Id
                JOIN Cursos c ON g.CursoCodigo = c.Codigo
                WHERE i.Id = @insId
                LIMIT 1";

            using var cmd = new MySqlCommand(query, conn);
            cmd.Parameters.AddWithValue("@insId", inscripcionId);
            cmd.Parameters.AddWithValue("@hoy", hoy.Date);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            int duracionSemanas = reader.GetInt32("DuracionSemanas");
            int clasesImpartidas = reader.GetInt32("ClasesImpartidas");
            int totalClasesActivas = reader.GetInt32("TotalClasesActivas");
            string grupoNombre = reader.GetString("GrupoNombre");
            decimal precioSemanal = reader.GetDecimal("PrecioClase");
            decimal totalPagadoUSD = Math.Round(reader.GetDecimal("TotalPagadoUSD"), 2);
            bool pagoMatricula = reader.GetInt32("PagosMatricula") > 0;

            bool esDoble = (duracionSemanas > 0 && totalClasesActivas > duracionSemanas) || EsHorarioDoble(grupoNombre);
            decimal precioPorSesion = esDoble ? (precioSemanal / 2m) : precioSemanal;

            int totalClasesCurso = totalClasesActivas > 0 ? totalClasesActivas : (esDoble ? duracionSemanas * 2 : duracionSemanas);
            int clasesPagadas = precioPorSesion > 0 ? (int)Math.Floor((totalPagadoUSD + TOLERANCIA_REDONDEO_USD) / precioPorSesion) : 0;
            decimal abonoParcial = precioPorSesion > 0 ? Math.Max(0m, Math.Round(totalPagadoUSD - (clasesPagadas * precioPorSesion), 2)) : 0m;

            int clasesEnDeuda = Math.Max(0, clasesImpartidas - clasesPagadas);
            decimal deudaUSD = clasesEnDeuda > 0
                ? Math.Max(0m, Math.Round((clasesEnDeuda * precioPorSesion) - abonoParcial, 2))
                : 0m;
            if (deudaUSD <= TOLERANCIA_REDONDEO_USD) deudaUSD = 0m;

            int clasesAdelantadas = Math.Max(0, clasesPagadas - clasesImpartidas);

            return new ResumenClasesEstudiante
            {
                InscripcionId = inscripcionId,
                NombreEstudiante = reader.GetString("NombreCompleto"),
                CursoGrupo = reader.GetString("CursoGrupo"),
                ClasesPagadas = clasesPagadas,
                TotalClasesCurso = totalClasesCurso,
                ClasesImpartidas = clasesImpartidas,
                ClasesEnDeuda = deudaUSD > 0 ? clasesEnDeuda : 0,
                ClasesAdelantadas = clasesAdelantadas,
                TotalPagadoUSD = totalPagadoUSD,
                AbonoParcialUSD = abonoParcial,
                DeudaUSD = deudaUSD,
                PagoMatricula = pagoMatricula
            };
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