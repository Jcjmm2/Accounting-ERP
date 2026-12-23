#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Tyted.API.Models;

namespace Tyted.API.Services;

public class SolicitudCalculoIslr
{
    public int EmpresaId { get; set; }
    public DateTime? FechaOperacion { get; set; }
    public int? CompraId { get; set; }
    public int? GastoId { get; set; }
    public int? LiquidacionMedicoId { get; set; }
    public int? CodigoProv { get; set; }
    public int? MedicoId { get; set; }
    public string? RifSujeto { get; set; }
    public int? ConceptoOperacionalId { get; set; }

    /// <summary>Base en Bolívares ya determinada (opcional; si es null se deriva del documento o USD × Tasa BCV).</summary>
    public decimal? MontoOperacionBs { get; set; }

    /// <summary>Base en USD para convertir con la tasa BCV oficial de FechaOperacion.</summary>
    public decimal? MontoOperacionUsd { get; set; }

    /// <summary>Tasa BCV explícita (opcional; si es null se consulta la vigente para FechaOperacion).</summary>
    public decimal? TasaBcvOperacion { get; set; }

    /// <summary>Cuando el documento es una Compra con detalles mixtos, fuerza la extracción automática solo de servicios.</summary>
    public bool UsarBaseServiciosAutomatica { get; set; } = true;

    /// <summary>Respaldo opcional cuando no se selecciona ConceptoOperacionalId (pruebas o modo manual).</summary>
    public decimal? PorcentajeRetencionManual { get; set; }
    public decimal? PorcentajeBaseManual { get; set; }
    public bool AplicarSustraendoManual { get; set; }
    public string? TipoPersonaManual { get; set; }
}

public class CalculoIslrResultado
{
    public bool AplicaRetencion { get; set; }
    public bool SuperaMinimo { get; set; }
    public bool DebeEmitirComprobante { get; set; }
    public bool AjustadoPorRadioemisora { get; set; }
    public bool EsFacturaMixta { get; set; }
    public bool CodigoSeniatValido { get; set; }

    public int? ConceptoAplicadoId { get; set; }
    public string? CodigoInternoAplicado { get; set; }
    public string? CodigoSeniat { get; set; }
    public string TipoPersona { get; set; } = "PNR";

    public DateTime FechaOperacion { get; set; }
    public decimal TasaBcvAplicada { get; set; } = 1m;
    public decimal UtAplicada { get; set; }

    public decimal MontoTotalSinIvaBs { get; set; }
    public decimal MontoExcluidoBienesBs { get; set; }
    public decimal BaseRetenibleNetaBs { get; set; }
    public decimal PorcentajeBaseImponible { get; set; } = 100m;
    public decimal BaseGravableBs { get; set; }

    public decimal SustraendoBs { get; set; }
    public decimal PorcentajeAplicado { get; set; }
    public bool EsTarifa2 { get; set; }
    public string? TramoTarifa2 { get; set; }
    public decimal BaseOpUt { get; set; }
    public decimal BaseAcumuladaUtPrevia { get; set; }
    public decimal BaseAcumuladaUtResultante { get; set; }
    public decimal ImpuestoAcumuladoUtPrevio { get; set; }
    public decimal ImpuestoAcumuladoUtResultante { get; set; }
    public decimal ImpuestoOpUt { get; set; }
    public decimal MontoRetenidoBs { get; set; }
    public decimal MontoRetenidoUsd { get; set; }

    public string? Motivo { get; set; }
}

public interface IMotorCalculoIslrService
{
    Task<CalculoIslrResultado> SimularCalculoAsync(SolicitudCalculoIslr solicitud);

    Task<AcumuladoTarifa2Islr> ActualizarAcumuladoTarifa2Async(
        int empresaId,
        int anioFiscal,
        string rifSujeto,
        decimal baseOpUt,
        decimal impOpUt,
        decimal baseGravableBs,
        decimal retenidoBs);

    Task<AcumuladoTarifa2Islr?> RevertirAcumuladoTarifa2Async(
        int empresaId,
        int anioFiscal,
        string rifSujeto);
}
