using System;
using System.Collections.Generic;

#nullable enable

namespace Tyted.API.Models.DTOs
{
    public class AuditoriaBusquedaResultadoDto
    {
        public string Modo { get; set; } = "HISTORIA"; // HISTORIA | PAGADOR
        public int? HistoriaClinicaId { get; set; }
        public string? NumeroHistoria { get; set; }
        public int? ClienteId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string? RifCedula { get; set; }
        public string? TipoIdentificacion { get; set; }
        public bool EsPaciente { get; set; }
        public bool Activa { get; set; } = true;
        public DateTime? FechaCreacion { get; set; }
        public int CantidadFacturas { get; set; }
        public decimal SaldoPendienteUSD { get; set; }
    }

    public class AuditoriaExpedienteResponseDto
    {
        public string Modo { get; set; } = "HISTORIA"; // HISTORIA | PAGADOR
        public string TipoPerfilEmpresa { get; set; } = "ERP_CLINICA";
        public string EmpresaNombre { get; set; } = string.Empty;
        public string EmpresaRif { get; set; } = string.Empty;
        public AuditoriaExpedienteCabeceraDto Cabecera { get; set; } = new();
        public AuditoriaResumenFinancieroDto Resumen { get; set; } = new();
        public List<AuditoriaIdentidadEventoDto> HistorialIdentidad { get; set; } = new();
        public List<AuditoriaContraparteResumenDto> ResumenContrapartes { get; set; } = new();
        public List<AuditoriaAnticipoDto> Anticipos { get; set; } = new();
        public List<AuditoriaFacturaDto> Facturas { get; set; } = new();
        public List<AuditoriaTimelineEventoDto> LineaTiempo { get; set; } = new();
    }

    public class AuditoriaExpedienteCabeceraDto
    {
        public int? HistoriaClinicaId { get; set; }
        public string? NumeroHistoria { get; set; }
        public DateTime? FechaNacimientoHistoria { get; set; }
        public bool HistoriaActiva { get; set; } = true;
        public int? ClienteId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string? RifCedula { get; set; }
        public string? TipoIdentificacion { get; set; }
        public string? Telefono { get; set; }
        public string? Email { get; set; }
        public string? Direccion { get; set; }
        public bool EsPaciente { get; set; }
    }

    public class AuditoriaResumenFinancieroDto
    {
        public decimal TotalAnticiposRecibidosUSD { get; set; }
        public decimal TotalAnticiposAplicadosUSD { get; set; }
        public decimal SaldoAnticiposDisponiblesUSD { get; set; }
        public decimal TotalFacturadoUSD { get; set; }
        public decimal TotalFacturadoBs { get; set; }
        public decimal TotalNotasDebitoUSD { get; set; }
        public decimal TotalNotasCreditoUSD { get; set; }
        public decimal NetoFacturadoUSD { get; set; }
        public decimal TotalPagadoCajaAlEmitirUSD { get; set; }
        public decimal TotalAbonadoCxcCashUSD { get; set; }
        public decimal TotalRetencionesIvaUSD { get; set; }
        public decimal TotalRetencionesIvaBs { get; set; }
        public decimal TotalLiquidadoCasheaUSD { get; set; }
        public decimal SaldoPendienteCxcUSD { get; set; }
        public decimal SaldoPendienteCxcBsEstimado { get; set; }
        public decimal TasaActualReferencia { get; set; }
        public int CantidadFacturas { get; set; }
        public int CantidadNotasCredito { get; set; }
        public int CantidadNotasDebito { get; set; }
        public int CantidadAnuladasFisicas { get; set; }
        public int CantidadAbonos { get; set; }
    }

    public class AuditoriaIdentidadEventoDto
    {
        public int Id { get; set; }
        public DateTime Fecha { get; set; }
        public string TipoEvento { get; set; } = string.Empty;
        public string? HistoriaAnterior { get; set; }
        public string? HistoriaNueva { get; set; }
        public string? CedulaAnterior { get; set; }
        public string? CedulaNueva { get; set; }
        public string? NombreAnterior { get; set; }
        public string? NombreNuevo { get; set; }
        public string? RegistrosReasignados { get; set; }
        public string? Motivo { get; set; }
        public string UsuarioSolicitante { get; set; } = string.Empty;
        public string? SupervisorAutorizador { get; set; }
    }

    public class AuditoriaContraparteResumenDto
    {
        public string Rol { get; set; } = string.Empty; // PAGADOR | PACIENTE
        public int? ClienteId { get; set; }
        public int? HistoriaClinicaId { get; set; }
        public string? NumeroHistoria { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string? RifCedula { get; set; }
        public int CantidadFacturas { get; set; }
        public decimal TotalFacturadoUSD { get; set; }
        public decimal TotalCobradoUSD { get; set; }
        public decimal SaldoPendienteUSD { get; set; }
    }

    public class AuditoriaAnticipoDto
    {
        public int Id { get; set; }
        public DateTime Fecha { get; set; }
        public string? Departamento { get; set; }
        public string MetodoPago { get; set; } = string.Empty;
        public string? BancoNombre { get; set; }
        public string? Referencia { get; set; }
        public decimal MontoUSD { get; set; }
        public decimal MontoVES { get; set; }
        public decimal TasaDeCambio { get; set; }
        public decimal SaldoDisponibleUSD { get; set; }
        public string Estado { get; set; } = string.Empty;
        public string? Usuario { get; set; }
        public string? Observacion { get; set; }
        public int? LoteCasheaOrigenId { get; set; }
        public List<AuditoriaAnticipoAplicacionDto> Aplicaciones { get; set; } = new();
    }

    public class AuditoriaAnticipoAplicacionDto
    {
        public int VentaId { get; set; }
        public string NumeroFactura { get; set; } = string.Empty;
        public DateTime FechaAplicacion { get; set; }
        public decimal MontoAplicadoUSD { get; set; }
        public decimal MontoAplicadoVES { get; set; }
    }

    public class AuditoriaFacturaDto
    {
        public int VentaId { get; set; }
        public string TipoDocumento { get; set; } = "FAC";
        public string NumeroFactura { get; set; } = string.Empty;
        public string? NumeroControl { get; set; }
        public DateTime FechaVenta { get; set; }
        public string EstadoFiscal { get; set; } = "EMITIDA";
        public bool IsAnulada { get; set; }
        public string Origen { get; set; } = "POS";
        public string FormatoEmision { get; set; } = "FORMA_LIBRE";
        public string? EstadoTimbradoDigital { get; set; }
        public decimal TasaDeCambio { get; set; }
        public decimal SubtotalUSD { get; set; }
        public decimal IvaUSD { get; set; }
        public decimal IgtfUSD { get; set; }
        public decimal TotalUSD { get; set; }
        public decimal TotalBs { get; set; }
        public string? Usuario { get; set; }
        public int? AsientoContableId { get; set; }
        public string CondicionResumen { get; set; } = "Contado";

        // Paciente vs Pagador
        public int? PacienteId { get; set; }
        public string? PacienteNombre { get; set; }
        public string? PacienteCedula { get; set; }
        public string? NumeroHistoriaClinica { get; set; }
        public int PagadorId { get; set; }
        public string PagadorNombre { get; set; } = string.Empty;
        public string? PagadorRif { get; set; }
        public bool EsMismoPagador { get; set; }
        public string? NumeroCartaAval { get; set; }

        public decimal TotalAnticipoAplicadoUSD { get; set; }
        public decimal TotalPagadoCajaUSD { get; set; }
        public decimal TotalAbonadoCxcUSD { get; set; }
        public decimal TotalLiquidadoCasheaUSD { get; set; }
        public decimal SaldoPendienteCxCUSD { get; set; }

        public List<AuditoriaPagoCajaDto> PagosCaja { get; set; } = new();
        public List<AuditoriaAnticipoAplicacionFacturaDto> AnticiposAplicados { get; set; } = new();
        public List<AuditoriaCxcDto> CuentasPorCobrar { get; set; } = new();
        public AuditoriaCasheaOrdenDto? Cashea { get; set; }
        public List<AuditoriaNotaAjusteDto> NotasAjuste { get; set; } = new();
    }

    public class AuditoriaPagoCajaDto
    {
        public int Id { get; set; }
        public string MetodoPago { get; set; } = string.Empty;
        public decimal MontoUSD { get; set; }
        public decimal MontoBs { get; set; }
        public decimal TasaDeCambio { get; set; }
        public string? BancoNombre { get; set; }
        public string? Referencia { get; set; }
    }

    public class AuditoriaAnticipoAplicacionFacturaDto
    {
        public int AnticipoId { get; set; }
        public DateTime FechaAnticipo { get; set; }
        public string MetodoPago { get; set; } = string.Empty;
        public string? Referencia { get; set; }
        public decimal MontoAplicadoUSD { get; set; }
        public decimal MontoAplicadoBs { get; set; }
    }

    public class AuditoriaCxcDto
    {
        public int Id { get; set; }
        public string TipoCartera { get; set; } = "PACIENTE";
        public int? ClienteDeudorId { get; set; }
        public string DeudorNombre { get; set; } = string.Empty;
        public string? DeudorRif { get; set; }
        public decimal MontoTotalUSD { get; set; }
        public decimal SaldoPendienteUSD { get; set; }
        public string Estado { get; set; } = string.Empty;
        public decimal TasaOrigenBCV { get; set; }
        public DateTime FechaEmision { get; set; }
        public DateTime FechaVencimiento { get; set; }
        public List<AuditoriaAbonoCxcDto> Abonos { get; set; } = new();
    }

    public class AuditoriaAbonoCxcDto
    {
        public int Id { get; set; }
        public DateTime FechaAbono { get; set; }
        public decimal MontoTotalAplicadoUSD { get; set; }
        public decimal MontoEfectivoBancoUSD { get; set; }
        public decimal? TasaDeCambio { get; set; }
        public decimal? MontoAbonadoBs { get; set; }
        public string MetodoPago { get; set; } = string.Empty;
        public string? BancoNombre { get; set; }
        public string? Referencia { get; set; }
        public string? Usuario { get; set; }
        public int? AsientoContableId { get; set; }
        public string? Notas { get; set; }
        public bool TieneRetencionIva { get; set; }
        public string? NumeroComprobanteRetencion { get; set; }
        public DateTime? FechaComprobanteRetencion { get; set; }
        public decimal? MontoRetencionIvaBs { get; set; }
        public decimal? MontoRetencionIvaUSD { get; set; }
    }

    public class AuditoriaCasheaOrdenDto
    {
        public int OrdenCasheaId { get; set; }
        public string NumeroOrdenCashea { get; set; } = string.Empty;
        public decimal MontoFinanciadoUSD { get; set; }
        public decimal MontoPendienteUSD { get; set; }
        public string Estado { get; set; } = string.Empty;
        public DateTime? FechaLiquidacion { get; set; }
        public List<AuditoriaCasheaLoteDto> Liquidaciones { get; set; } = new();
    }

    public class AuditoriaCasheaLoteDto
    {
        public int LoteId { get; set; }
        public string NumeroLote { get; set; } = string.Empty;
        public DateTime FechaLiquidacion { get; set; }
        public decimal TasaLiquidacionBCV { get; set; }
        public string? ReferenciaBancaria { get; set; }
        public decimal MontoFinanciadoLiquidadoUSD { get; set; }
        public decimal MontoNetoUSD { get; set; }
        public string EstadoLote { get; set; } = string.Empty;
        public string? Notas { get; set; }
    }

    public class AuditoriaNotaAjusteDto
    {
        public int VentaId { get; set; }
        public string TipoDocumento { get; set; } = string.Empty; // NC | ND
        public string NumeroFactura { get; set; } = string.Empty;
        public string? NumeroControl { get; set; }
        public DateTime FechaVenta { get; set; }
        public string? TipoAjuste { get; set; }
        public string? MotivoAjuste { get; set; }
        public decimal TotalUSD { get; set; }
        public decimal TotalBs { get; set; }
        public decimal TasaDeCambio { get; set; }
        public decimal RebajaCxcUSD { get; set; }
        public string? DestinoExcedenteNC { get; set; }
        public string? Usuario { get; set; }
        public bool IsAnulada { get; set; }
    }

    public class AuditoriaTimelineEventoDto
    {
        public DateTime Fecha { get; set; }
        public string TipoEvento { get; set; } = string.Empty;
        public string Titulo { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public string? Referencia { get; set; }
        public string? PacienteNombre { get; set; }
        public string? PagadorNombre { get; set; }
        public decimal? MontoUSD { get; set; }
        public decimal? MontoBs { get; set; }
        public decimal? TasaDeCambio { get; set; }
        public string? Usuario { get; set; }
        public string? Supervisor { get; set; }
        public string? Estado { get; set; }
    }
}
