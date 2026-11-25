namespace Entidades
{
    public class MorosidadInfo
    {
        public string Cedula { get; set; } = string.Empty;
        public string NombreCompleto { get; set; } = string.Empty;
        public string Telefono { get; set; } = string.Empty;
        public string CursoCodigo { get; set; } = string.Empty;
        public string GrupoCodigo { get; set; } = string.Empty;
        public string Curso { get; set; } = string.Empty;
        public int ClasesImpartidas { get; set; }
        public decimal TotalPagado { get; set; }

        public decimal DeudaUSD { get; set; }
        public decimal DeudaBCV { get; set; }
        public decimal DeudaEUR { get; set; }
        public decimal DeudaUSDT { get; set; }
        public decimal PrecioClase { get; set; }
        public int ClasesEnDeuda => PrecioClase > 0 ? (int)(DeudaUSD / PrecioClase) : 0;

        // Visualización de Clases por Pagar
        public string ClasesPorPagarTexto => ClasesEnDeuda <= 0
            ? "Al día (0 clases por pagar)"
            : $"{ClasesEnDeuda} clase(s) por pagar\n({DeudaUSD:N2} $ / BCV: {DeudaBCV:N2} Bs)";

        public string ColorFila => ClasesEnDeuda >= 4 ? "#FFCDD2" : (ClasesEnDeuda >= 1 ? "#FFF9C4" : "White");

        // Activación de WhatsApp a partir de la 2da clase
        public bool MostrarWhatsApp => ClasesEnDeuda >= 2;
    }
}