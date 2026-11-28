using System;

namespace Entidades
{
    public class ClaseProgramada
    {
        public int Id { get; set; }
        public int GrupoId { get; set; }
        public DateTime FechaClase { get; set; }
        public string Estado { get; set; } = "Programada"; // Programada, Realizada, Nula, Festivo
        public string NumeroClaseTexto { get; set; } = string.Empty;
        public string? Observaciones { get; set; }

        public string EstadoVisual
        {
            get
            {
                if (Estado == "Nula") return "Faltó Profesor (NULA)";
                if (Estado == "Festivo") return "Feriado / Asueto";
                if (FechaClase.Date < DateTime.Now.Date) return "Impartida (Vista)";
                if (FechaClase.Date == DateTime.Now.Date) return "HOY (En Curso)";
                return "Programada (Futura)";
            }
        }

        public string ColorEstadoVisual
        {
            get
            {
                if (Estado == "Nula") return "#D32F2F";
                if (Estado == "Festivo") return "#757575";
                if (FechaClase.Date < DateTime.Now.Date) return "#2E7D32";
                if (FechaClase.Date == DateTime.Now.Date) return "#1565C0";
                return "#555555";
            }
        }
    }
}