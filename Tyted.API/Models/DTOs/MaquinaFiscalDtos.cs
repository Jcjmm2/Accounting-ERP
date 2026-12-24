#nullable enable
using System;
using System.Collections.Generic;

namespace Tyted.API.Models.DTOs
{
    public class PrevalidacionFiscalItemDto
    {
        public string CodigoProd { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public decimal Cantidad { get; set; }
        public decimal PrecioUnitarioBs { get; set; }
        public decimal AlicuotaIva { get; set; }
        public bool PrecioIncluyeIva { get; set; } = false;
    }

    public class PrevalidacionFiscalPagoDto
    {
        public string MedioPago { get; set; } = "EFECTIVO_BS";
        public string CodigoFiscal { get; set; } = "01";
        public decimal MontoBs { get; set; }
        public decimal MontoUsd { get; set; }
        public string? Referencia { get; set; }
    }

    public class PrevalidacionPayloadAgenteDto
    {
        public string RifEmpresaEsperado { get; set; } = string.Empty;
        public string ClienteRif { get; set; } = string.Empty;
        public string ClienteNombre { get; set; } = string.Empty;
        public List<string> LineasInformativas { get; set; } = new();
        public List<PrevalidacionFiscalItemDto> Items { get; set; } = new();
        public List<PrevalidacionFiscalPagoDto> Pagos { get; set; } = new();
    }

    public class PrevalidacionFiscalResumenDto
    {
        public decimal SubtotalBaseBs { get; set; }
        public decimal IvaBs { get; set; }
        public decimal TotalConIvaBs { get; set; }
        public decimal BaseIgtfBs { get; set; }
        public decimal IgtfBs { get; set; }
        public decimal TotalAPagarBs { get; set; }
        public decimal TasaDeCambio { get; set; }
        public string SerialMaquinaEsperado { get; set; } = string.Empty;
        public string UrlAgenteFiscal { get; set; } = "http://localhost:5180";
    }

    public class PrevalidacionFiscalResultDto
    {
        public bool Ok { get; set; } = true;
        public PrevalidacionPayloadAgenteDto PayloadAgente { get; set; } = new();
        public PrevalidacionFiscalResumenDto Resumen { get; set; } = new();
    }

    public class RegistrarAnuladaMaquinaFiscalDto
    {
        public int EmpresaId { get; set; }
        public string NumeroFactura { get; set; } = string.Empty;
        public string? SerialMaquinaFiscal { get; set; }
        public string? NumeroReporteZ { get; set; }
        public DateTime? FechaVenta { get; set; }
        public string? Motivo { get; set; }
        public int? ClienteId { get; set; }
    }
}
