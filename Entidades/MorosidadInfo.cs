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
        public int ClasesPagadas { get; set; }
        public int ClasesPorSemana { get; set; } = 1;
        public decimal TotalPagado { get; set; }
        public decimal AbonoParcialUSD { get; set; }

        public decimal DeudaUSD { get; set; }
        public decimal DeudaBCV { get; set; }
        public decimal DeudaEUR { get; set; }
        public decimal DeudaUSDT { get; set; }

        // Precio semanal configurado en el curso o grupo
        public decimal PrecioClase { get; set; }

        public decimal PrecioPorSesion => ClasesPorSemana > 1 ? (PrecioClase / ClasesPorSemana) : PrecioClase;

        // Clases reales que debe = Impartidas - Pagadas
        public int ClasesEnDeuda => Math.Max(0, ClasesImpartidas - ClasesPagadas);

        public string ClasesPorPagarTexto
        {
            get
            {
                if (ClasesEnDeuda <= 0 || DeudaUSD <= 0)
                    return "Al día (0 clases por pagar)";

                string abonoTxt = AbonoParcialUSD > 0 ? $" (Abono: {AbonoParcialUSD:N2} $)" : "";
                return $"{ClasesEnDeuda} clase(s) por pagar\n({DeudaUSD:N2} $ / BCV: {DeudaBCV:N2} Bs){abonoTxt}";
            }
        }

        public string ColorFila => ClasesEnDeuda >= 4 ? "#FFCDD2" : (ClasesEnDeuda > 0 && DeudaUSD > 0 ? "#FFF9C4" : "White");

        public bool MostrarWhatsApp => ClasesEnDeuda >= 1 && DeudaUSD > 0;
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