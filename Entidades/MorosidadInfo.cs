using System;

namespace Entidades
{
    public class MorosidadInfo
    {
        public string Cedula { get; set; } = string.Empty;
        public string NombreCompleto { get; set; } = string.Empty;
        public string Telefono { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string CursoCodigo { get; set; } = string.Empty;
        public string GrupoCodigo { get; set; } = string.Empty;
        public string Curso { get; set; } = string.Empty;
        public int ClasesImpartidas { get; set; }
        public int ClasesPorSemana { get; set; } = 1;
        public decimal TotalPagado { get; set; }

        public decimal DeudaUSD { get; set; }
        public decimal DeudaBCV { get; set; }
        public decimal DeudaEUR { get; set; }
        public decimal DeudaUSDT { get; set; }

        // Precio semanal configurado en el curso o grupo
        public decimal PrecioClase { get; set; }

        // Precio unitario por sesión (si ve 2 clases/semana, cada sesión vale la mitad)
        public decimal PrecioPorSesion => ClasesPorSemana > 1 ? (PrecioClase / ClasesPorSemana) : PrecioClase;

        // Cantidad de clases individuales adeudadas
        public int ClasesEnDeuda => PrecioPorSesion > 0
            ? (int)Math.Floor((DeudaUSD + 0.01m) / PrecioPorSesion)
            : 0;

        // Visualización de Clases por Pagar
        public string ClasesPorPagarTexto
        {
            get
            {
                if (DeudaUSD <= 0)
                    return "Al día (0 clases por pagar)";

                if (ClasesEnDeuda <= 0)
                    return $"Saldo parcial pendiente\n({DeudaUSD:N2} $ / BCV: {DeudaBCV:N2} Bs)";

                return $"{ClasesEnDeuda} clase(s) por pagar\n({DeudaUSD:N2} $ / BCV: {DeudaBCV:N2} Bs)";
            }
        }

        public string ColorFila => ClasesEnDeuda >= 4 ? "#FFCDD2" : (DeudaUSD > 0 ? "#FFF9C4" : "White");

        // Activación de WhatsApp a partir de la 2da clase
        public bool MostrarWhatsApp => ClasesEnDeuda >= 2;
    }

    public class ResumenClasesEstudiante
    {
        public int InscripcionId { get; set; }
        public string NombreEstudiante { get; set; } = string.Empty;
        public string CursoGrupo { get; set; } = string.Empty;
        public int ClasesPagadas { get; set; }
        public int TotalClasesCurso { get; set; }
        public int ClasesImpartidas { get; set; }
        public int ClasesEnDeuda { get; set; }
        public int ClasesAdelantadas { get; set; }
        public decimal TotalPagadoUSD { get; set; }
        public decimal AbonoParcialUSD { get; set; }
        public decimal DeudaUSD { get; set; }
        public bool PagoMatricula { get; set; }
    }
}