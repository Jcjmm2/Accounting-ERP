using System;
using System.Collections.Generic;

namespace Tyted.API.Models.DTOs
{
    public class CrearRetencionIvaRecibidaDto
    {
        public int EmpresaId { get; set; }
        public int ClienteId { get; set; }
        public string NumeroComprobante { get; set; } = string.Empty;
        public string? TipoTransaccion { get; set; }
        public DateTime FechaComprobante { get; set; }
        public DateTime FechaRecepcion { get; set; }
        public int PorcentajeRetencion { get; set; } = 75;
        public string? CuentaContrapartidaClave { get; set; }
        public string? Observacion { get; set; }
        public bool ContabilizarAuto { get; set; } = false;
        public List<CrearRetencionIvaRecibidaDetalleDto> Detalles { get; set; } = new();
    }

    public class CrearRetencionIvaRecibidaDetalleDto
    {
        public int? VentaId { get; set; }
        public string NumeroFacturaAfectada { get; set; } = string.Empty;
        public DateTime FechaFacturaAfectada { get; set; }
        public decimal BaseImponibleBs { get; set; }
        public decimal IvaFacturaBs { get; set; }
        public decimal IvaRetenidoBs { get; set; }
    }

    public class ContabilizarRetencionIvaRecibidaDto
    {
        public string? CuentaContrapartidaClave { get; set; }
    }

    public class AnularRetencionIvaRecibidaDto
    {
        public string? Motivo { get; set; }
    }

    /// <summary>
    /// Fila unificada del Libro de Ventas SENIAT (Facturas, Resúmenes Z y
    /// Retenciones de IVA recibidas en filas independientes).
    /// </summary>
    public class LibroVentasRowDto
    {
        public string OrigenTipo { get; set; } = "VENTA"; // VENTA | RESUMEN | RETENCION
        public int? VentaId { get; set; }
        public int? ResumenId { get; set; }
        public int? RetencionId { get; set; }
        public int? RetencionDetalleId { get; set; }

        public DateTime Fecha { get; set; }
        public string Rif { get; set; } = string.Empty;
        public string RazonSocial { get; set; } = string.Empty;
        public bool EsContribuyente { get; set; }
        public bool IsAnulada { get; set; }

        public string NumeroFactura { get; set; } = string.Empty;
        public string NumeroControl { get; set; } = string.Empty;
        public string SerialMaquinaFiscal { get; set; } = string.Empty;
        public string NumeroZ { get; set; } = string.Empty;
        public string FacturaDesde { get; set; } = string.Empty;
        public string FacturaHasta { get; set; } = string.Empty;
        public string NumeroNotaDebito { get; set; } = string.Empty;
        public string NumeroNotaCredito { get; set; } = string.Empty;

        public string TipoDocumento { get; set; } = "01";
        public string NumeroFacturaAfectada { get; set; } = string.Empty;
        public string NumeroComprobanteRetencion { get; set; } = string.Empty;
        public DateTime? FechaComprobanteRetencion { get; set; }

        public decimal TotalVentasConIva { get; set; }
        public decimal VentasExentas { get; set; }
        public decimal BaseImponibleContribuyente { get; set; }
        public decimal DebitoFiscalContribuyente { get; set; }
        public decimal BaseImponibleNoContribuyente { get; set; }
        public decimal DebitoFiscalNoContribuyente { get; set; }
        public decimal BaseImponible16 { get; set; }
        public decimal DebitoFiscal16 { get; set; }
        public decimal BaseImponible8 { get; set; }
        public decimal DebitoFiscal8 { get; set; }
        public decimal BaseImponible31 { get; set; }
        public decimal DebitoFiscal31 { get; set; }
        public string EtiquetaTasa { get; set; } = string.Empty;
        public decimal VentasCuentaTerceros { get; set; }
        public decimal IvaRetenido { get; set; }
        public decimal BaseIgtf { get; set; }
        public decimal MontoIgtf { get; set; }

        public bool EsPeriodoAnterior { get; set; }
        public int? AsientoContableId { get; set; }
    }

    public class LibroVentasResumenDto
    {
        public decimal TotalVentasConIva { get; set; }
        public decimal TotalVentasExentas { get; set; }
        public decimal TotalBaseImponibleContribuyente { get; set; }
        public decimal TotalDebitoFiscalContribuyente { get; set; }
        public decimal TotalBaseImponibleNoContribuyente { get; set; }
        public decimal TotalDebitoFiscalNoContribuyente { get; set; }

        public decimal BaseImponible16 { get; set; }
        public decimal DebitoFiscal16 { get; set; }
        public decimal BaseImponible8 { get; set; }
        public decimal DebitoFiscal8 { get; set; }
        public decimal BaseImponible31 { get; set; }
        public decimal DebitoFiscal31 { get; set; }

        public decimal TotalBaseDeterminacion { get; set; }
        public decimal TotalDebitoFiscalPeriodo { get; set; }
        public decimal VentasCuentaTerceros { get; set; }

        public decimal IvaRetenidoPeriodoActual { get; set; }
        public decimal IvaRetenidoPeriodosAnteriores { get; set; }
        public decimal TotalRetencionesIvaPeriodo { get; set; }
        public decimal BaseIgtf { get; set; }
        public decimal MontoIgtf { get; set; }
        public int CantidadAnuladas { get; set; }
    }

    public class LibroVentasResponseDto
    {
        public int EmpresaId { get; set; }
        public DateTime FechaInicio { get; set; }
        public DateTime FechaFin { get; set; }
        public List<LibroVentasRowDto> Filas { get; set; } = new();
        public LibroVentasResumenDto Resumen { get; set; } = new();
    }
}
