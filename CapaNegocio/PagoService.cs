using System;
using System.Collections.Generic;
using System.Linq;
using CapaDatos;
using Entidades;

namespace CapaNegocio
{
    public class PagoService
    {
        private readonly PagoRepository _repository = new PagoRepository();
        private readonly AuditorService _auditoria = new AuditorService();

        public List<PagoDetalle> ObtenerDetalles(int pagoId) => _repository.ObtenerDetalles(pagoId);
        public List<Pago> ObtenerPagos(int limite = 100, string filtro = "") => _repository.ObtenerRecientes(limite, filtro);
        public decimal ObtenerTotalHoy(DateTime fechaAperturaCaja) => _repository.ObtenerTotalHoy(fechaAperturaCaja);
        public string? ObtenerUltimoReciboDelDia(string prefijo) => _repository.ObtenerUltimoReciboDelDia(prefijo);
        public decimal ObtenerIngresosTotalesUSD() => _repository.ObtenerIngresosTotalesUSD();
        public string? ObtenerUltimoReciboCorrelativoGlobal() => _repository.ObtenerUltimoReciboCorrelativoGlobal();

        public Pago? ObtenerPagoPorId(int pagoId) => _repository.ObtenerPorId(pagoId);
        public List<MetodoPago> ObtenerMetodosPago() => _repository.ObtenerMetodosPago();
        public decimal ObtenerTasaBcvParaFecha(DateTime fecha) => _repository.ObtenerTasaBcvParaFecha(fecha);

        public void RegistrarPago(string numeroRecibo, string estudianteCedula, int inscripcionId, int conceptoId, decimal total, decimal totalEnUsd, string monedaCodigo, DateTime fechaVencimiento, List<PagoDetalle> detalles, string? observaciones = null)
        {
            try
            {
                decimal sumaBs = 0;
                foreach (var d in detalles) sumaBs += d.MontoEnVes;

                var pago = new Pago(numeroRecibo, estudianteCedula, inscripcionId, conceptoId, total, monedaCodigo, SesionService.Instancia.UsuarioActual?.Username ?? "desconocido", fechaVencimiento)
                {
                    TotalEnVes = sumaBs,
                    Observaciones = observaciones
                };

                _repository.Agregar(pago, detalles);
                _auditoria.Registrar("INSERT", "Pagos", numeroRecibo, null, $"Recibo:{numeroRecibo}, Cédula:{estudianteCedula}, Total:{total}, Moneda:{monedaCodigo}", true);
            }
            catch (Exception)
            {
                _auditoria.Registrar("INSERT", "Pagos", numeroRecibo, null, $"Recibo:{numeroRecibo}, Cédula:{estudianteCedula}, Total:{total}", false);
                throw;
            }
        }

        public void EditarPagoSuperAdmin(
            int pagoId,
            int nuevoConceptoId,
            DateTime nuevaFechaPago,
            string? nuevaObservacion,
            List<PagoDetalle> nuevosDetalles)
        {
            if (!SesionService.Instancia.EsSuperAdmin())
                throw new UnauthorizedAccessException("Solo el usuario superadmin puede editar pagos.");

            if (nuevosDetalles == null || nuevosDetalles.Count == 0)
                throw new InvalidOperationException("El pago debe tener al menos un método de pago.");

            var pagoAnterior = _repository.ObtenerPorId(pagoId)
                ?? throw new InvalidOperationException("El recibo seleccionado no existe.");

            if (pagoAnterior.Estado != "Vigente")
                throw new InvalidOperationException($"No se puede editar un recibo en estado '{pagoAnterior.Estado}'.");

            var detallesAnteriores = _repository.ObtenerDetalles(pagoId);
            string recibo = pagoAnterior.NumeroRecibo;

            try
            {
                decimal tasaFecha = _repository.ObtenerTasaBcvParaFecha(nuevaFechaPago.Date);
                if (tasaFecha <= 0) tasaFecha = 1m;

                decimal totalEnVes = 0m;
                foreach (var d in nuevosDetalles)
                {
                    if (d.Monto <= 0)
                        throw new InvalidOperationException("Todos los montos de los métodos de pago deben ser mayores a cero.");

                    if (d.MonedaCodigo == "BS")
                    {
                        d.TasaCambio = 1m;
                        d.MontoEnVes = Math.Round(d.Monto, 2);
                    }
                    else
                    {
                        d.MonedaCodigo = "BCV";
                        d.TasaCambio = d.TasaCambio > 0 ? d.TasaCambio : tasaFecha;
                        d.MontoEnVes = Math.Round(d.Monto * d.TasaCambio, 2);
                    }
                    totalEnVes += d.MontoEnVes;
                }

                string nuevaMonedaBase = nuevosDetalles.TrueForAll(d => d.MonedaCodigo == "BCV") ? "BCV" : "BS";
                decimal nuevoTotal = nuevaMonedaBase == "BS"
                    ? Math.Round(totalEnVes, 2)
                    : Math.Round(nuevosDetalles.Sum(d => d.Monto), 2);

                string antes = FormatearResumenPagoParaAuditoria(pagoAnterior, detallesAnteriores);

                var pagoNuevo = new Pago
                {
                    Id = pagoAnterior.Id,
                    NumeroRecibo = pagoAnterior.NumeroRecibo,
                    EstudianteCedula = pagoAnterior.EstudianteCedula,
                    InscripcionId = pagoAnterior.InscripcionId,
                    ConceptoId = nuevoConceptoId,
                    FechaPago = nuevaFechaPago,
                    FechaVencimiento = pagoAnterior.FechaVencimiento,
                    Total = nuevoTotal,
                    TotalEnVes = Math.Round(totalEnVes, 2),
                    MonedaCodigo = nuevaMonedaBase,
                    UsuarioRegistra = pagoAnterior.UsuarioRegistra,
                    Estado = pagoAnterior.Estado,
                    Observaciones = nuevaObservacion
                };

                _repository.ActualizarPagoConDetalles(pagoNuevo, nuevosDetalles);

                string despues = FormatearResumenPagoParaAuditoria(pagoNuevo, nuevosDetalles);
                _auditoria.Registrar("EDITAR_PAGO", "Pagos", recibo, antes, despues, true);
            }
            catch (Exception ex)
            {
                _auditoria.Registrar("EDITAR_PAGO", "Pagos", recibo, null, $"Error: {ex.Message}", false);
                throw;
            }
        }

        private static string FormatearResumenPagoParaAuditoria(Pago p, List<PagoDetalle> detalles)
        {
            var listaMet = new List<string>();
            foreach (var d in detalles)
            {
                string nom = string.IsNullOrWhiteSpace(d.MetodoNombre) ? $"MetId:{d.MetodoPagoId}" : d.MetodoNombre!;
                string refTxt = string.IsNullOrWhiteSpace(d.Referencia) ? "SinRef" : d.Referencia!;
                listaMet.Add($"{nom}: {d.Monto:N2} {d.MonedaCodigo} (Tasa:{d.TasaCambio:N2}, Ref:{refTxt})");
            }

            return $"ConceptoId:{p.ConceptoId} | Fecha:{p.FechaPago:dd/MM/yyyy HH:mm} | Total:{p.Total:N2} {p.MonedaCodigo} ({p.TotalEnVes:N2} Bs) | Nota:{p.Observaciones ?? ""} | Detalles:[{string.Join("; ", listaMet)}]";
        }
    }
}