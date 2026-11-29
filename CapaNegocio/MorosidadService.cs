using System;
using System.Collections.Generic;
using System.Linq;
using CapaDatos;
using Entidades;

namespace CapaNegocio
{
    public class MorosidadService
    {
        private readonly MorosidadRepository _repository = new MorosidadRepository();

        public List<MorosidadInfo> ObtenerMorosos()
        {
            return _repository.ObtenerMorosos(DateTime.Now.Date);
        }

        public ResumenClasesEstudiante? ObtenerResumenClasesPagadas(int inscripcionId)
        {
            return _repository.ObtenerResumenClasesPagadas(inscripcionId, DateTime.Now.Date);
        }

        public string FormatearTelefonoWhatsapp(string telefono)
        {
            string num = new string(telefono.Where(char.IsDigit).ToArray());
            if (num.StartsWith("0"))
                num = "58" + num.Substring(1);
            return num;
        }
        public List<MorosidadInfo> ObtenerMorososPorGrupo(string grupoCodigo)
        {
            return ObtenerMorosos()
                .Where(m => m.GrupoCodigo.Equals(grupoCodigo, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }
}