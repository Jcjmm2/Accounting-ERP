using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Tyted.API.Models.DTOs
{
    public class PedidoResumenDto
    {
        public int Id { get; set; }
        public DateTime Fecha { get; set; }
        public string Estado { get; set; } = string.Empty;
        public decimal MontoTotalUSD { get; set; }
        public string TipoFolio { get; set; } = "CONSULTA";
        public string? HabitacionCama { get; set; }
        public int CantidadLineas { get; set; }
        public decimal TotalUnidades { get; set; }
        public int ClienteId { get; set; }
        public string ClienteNombre { get; set; } = string.Empty;
        public string ClienteRif { get; set; } = string.Empty;
        public string? Paciente { get; set; }
    }

    public class PedidoClienteDto
    {
        public int Id { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string? Rif { get; set; }
        public string? Direccion { get; set; }
        public string? Telefono { get; set; }
        public bool EsPaciente { get; set; }
        public string? NumeroHistoriaClinica { get; set; }
    }

    public class PedidoDetalleDto
    {
        public int Id { get; set; }
        public string CodigoProd { get; set; } = string.Empty;
        public int IdProductoUnidad { get; set; }
        public string Descripcion { get; set; } = string.Empty;
        public string Unidad { get; set; } = "UND";
        public bool EsServicio { get; set; }
        public decimal PorcentajeIva { get; set; }
        public int? ConceptoOperacionalId { get; set; }
        public string NaturalezaItem { get; set; } = "SERVICIO";
        public decimal StockActual { get; set; }
        public decimal Cantidad { get; set; }
        public decimal PrecioUnitarioUSD { get; set; }
        public decimal SubtotalUSD { get; set; }
        public int? MedicoId { get; set; }
        public string? MedicoNombre { get; set; }
        public string? MedicoRif { get; set; }
        public decimal PorcentajeComisionClinica { get; set; }
        public decimal CostoUnitarioMonedaBase { get; set; }
        public decimal PorcentajeMargenAplicado { get; set; }
    }

    public class PedidoCompletoDto
    {
        public int Id { get; set; }
        public int EmpresaId { get; set; }
        public DateTime Fecha { get; set; }
        public string Estado { get; set; } = string.Empty;
        public decimal MontoTotalUSD { get; set; }
        public int ClienteId { get; set; }
        public int? BeneficiarioId { get; set; }
        public int? PacienteId { get; set; }
        public string? Paciente { get; set; }
        public string? CedulaHistoria { get; set; }
        public int? MedicoTratanteId { get; set; }
        public string? NumeroCartaAval { get; set; }
        public string TipoFolio { get; set; } = "CONSULTA";
        public string? HabitacionCama { get; set; }
        public DateTime? FechaIngreso { get; set; }
        public string? CondicionPago { get; set; }
        public string? FinanciadorTipo { get; set; }
        public int? PlanCasheaId { get; set; }
        public string? NumeroOrdenCashea { get; set; }
        public bool CasheaSinInicial { get; set; }
        public PedidoClienteDto? Cliente { get; set; }
        public List<PedidoDetalleDto> Detalles { get; set; } = new();
    }

    public class GuardarPedidoDetalleDto
    {
        public string? CodigoProd { get; set; }
        public int IdProductoUnidad { get; set; }
        public decimal Cantidad { get; set; }
        public decimal PrecioUnitarioUSD { get; set; }
        public decimal? SubtotalUSD { get; set; }
        public int? MedicoId { get; set; }
        public string? MedicoNombre { get; set; }
        public string? MedicoRif { get; set; }
        public decimal PorcentajeComisionClinica { get; set; }
        public decimal CostoUnitarioMonedaBase { get; set; }
        public decimal PorcentajeMargenAplicado { get; set; }
    }

    public class GuardarPedidoDto
    {
        [Required]
        public int EmpresaId { get; set; }
        public int ClienteId { get; set; }
        public decimal MontoTotalUSD { get; set; }
        [StringLength(30)]
        public string? TipoFolio { get; set; }
        [StringLength(100)]
        public string? HabitacionCama { get; set; }
        public int? BeneficiarioId { get; set; }
        public DateTime? FechaIngreso { get; set; }
        public int? PacienteId { get; set; }
        [StringLength(200)]
        public string? Paciente { get; set; }
        [StringLength(60)]
        public string? CedulaHistoria { get; set; }
        public int? MedicoTratanteId { get; set; }
        [StringLength(80)]
        public string? NumeroCartaAval { get; set; }
        [StringLength(30)]
        public string? CondicionPago { get; set; }
        [StringLength(30)]
        public string? FinanciadorTipo { get; set; }
        public int? PlanCasheaId { get; set; }
        [StringLength(60)]
        public string? NumeroOrdenCashea { get; set; }
        public bool CasheaSinInicial { get; set; }
        public List<GuardarPedidoDetalleDto> Detalles { get; set; } = new();
    }
}
