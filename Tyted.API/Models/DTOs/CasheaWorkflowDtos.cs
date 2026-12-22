using System;
using System.Collections.Generic;

namespace Tyted.API.Models.DTOs
{
    public class AnalisisExcelCasheaResponseDto
    {
        public string NombreArchivo { get; set; } = string.Empty;
        public DateTime? FechaInicioPeriodo { get; set; }
        public DateTime? FechaFinPeriodo { get; set; }
        public string TextoPeriodo { get; set; } = string.Empty;

        // Resumen semanal (Reporte Semanal)
        public decimal VentasTotalesUSD { get; set; }
        public decimal MontoPagadoCajaUSD { get; set; }
        public decimal MontoFinanciadoUSD { get; set; }
        public decimal PorcentajeFinanciado { get; set; }
        public decimal ServiciosPrestadosUSD { get; set; }
        public decimal Iva16USD { get; set; }
        public decimal IvaRetenidoAliadoUSD { get; set; }
        public decimal IvaAPagarCasheaInformativoUSD { get; set; }
        public decimal IslrRetenidoAliadoUSD { get; set; }
        public decimal TotalServiciosTecnologicosUSD { get; set; }
        public decimal CompraOrdenesPeriodoUSD { get; set; }
        public decimal MontoFinanciadoADesembolsarUSD { get; set; }
        public decimal MontoFinanciadoDiferidoUSD { get; set; }
        public decimal DescuentoFactoringUSD { get; set; }
        public decimal TotalADesembolsarOrdenesUSD { get; set; }
        public decimal AjustesPeriodosAnterioresUSD { get; set; }
        public decimal CuponesUSD { get; set; }
        public decimal ErroresBancariosUSD { get; set; }
        public decimal TotalAPagarCasheaNetoUSD { get; set; }

        public bool CuadreServiciosTecnologicosOk { get; set; }
        public decimal DiferenciaCuadreServiciosUSD { get; set; }
        public bool RetencionesYaDescontadasPorCashea { get; set; }

        // Hoja Servicios Prestados
        public decimal TasaComisionEfectivaPct { get; set; }
        public decimal TasaFactoringEfectivaPct { get; set; }
        public List<string> IncidenciasServiciosPrestados { get; set; } = new();

        // Validación Plan Efectivo vs Maestro
        public bool PlanCoincide { get; set; }
        public int? PlanSugeridoId { get; set; }
        public string? PlanSugeridoNombre { get; set; }
        public List<string> AlertasPlan { get; set; } = new();

        // Órdenes únicas agrupadas desde Órdenes_FCB (anti-triple conteo)
        public List<OrdenAgrupadaExcelDto> OrdenesAgrupadas { get; set; } = new();

        // Hojas Ajustes y Canceladas
        public List<AjusteCancelacionExcelDto> Ajustes { get; set; } = new();
        public List<AjusteCancelacionExcelDto> OrdenesCanceladas { get; set; } = new();
        public List<string> AlertasOperativas { get; set; } = new();

        // Listado guía del ERP para conciliación manual del usuario
        public List<VentaSugerenciaErpDto> CandidatosErp { get; set; } = new();
    }

    public class OrdenAgrupadaExcelDto
    {
        public string NumeroOrdenCashea { get; set; } = string.Empty;
        public DateTime? FechaCompra { get; set; }
        public string CedulaUsuario { get; set; } = string.Empty;
        public int CantidadCuotas { get; set; }
        public decimal MontoTotalOrdenUSD { get; set; }
        public decimal MontoInicialUSD { get; set; }
        public decimal MontoFinanciadoUSD { get; set; }
        public decimal MontoDesembolsableEstimadoUSD { get; set; }
        public bool EsDesembolsoParcial { get; set; }
        public decimal PorcentajeInicial { get; set; }
        public decimal PorcentajeFinanciado { get; set; }
    }

    public class AjusteCancelacionExcelDto
    {
        public string Tipo { get; set; } = string.Empty; // AJUSTE | CANCELACION
        public string NumeroOrdenCashea { get; set; } = string.Empty;
        public DateTime? Fecha { get; set; }
        public decimal MontoUSD { get; set; }
        public string Descripcion { get; set; } = string.Empty;
        public string AccionSugerida { get; set; } = string.Empty;
    }

    public class VentaSugerenciaErpDto
    {
        public string TipoRegistro { get; set; } = "ORDEN_CASHEA"; // ORDEN_CASHEA | VENTA_SIN_ORDEN
        public int? OrdenCasheaId { get; set; }
        public int VentaId { get; set; }
        public string NumeroFactura { get; set; } = string.Empty;
        public string? NumeroOrdenCashea { get; set; }
        public DateTime FechaEmision { get; set; }
        public int? ClienteId { get; set; }
        public int? PacienteId { get; set; }
        public string? PacienteNombre { get; set; }
        public string ClienteNombre { get; set; } = string.Empty;
        public string ClienteRif { get; set; } = string.Empty;
        public decimal TasaEmisionBCV { get; set; }
        public decimal MontoTotalUSD { get; set; }
        public decimal MontoInicialUSD { get; set; }
        public decimal MontoFinanciadoUSD { get; set; }
        public string? CedulaCliente { get; set; }
        public int NivelCoincidencia { get; set; } = 10; // 100=Orden, 80=Total+Financiado, 60=Total/Cedula, 10=Sin coincidencia
        public bool EsCoincidenciaSugerida { get; set; } = false;
        public int? CantidadCuotasExcelSugerida { get; set; }
        public string? OrdenExcelSugerida { get; set; }
        public string? MotivoSugerencia { get; set; }
    }

    public class VinculoVentaManualCasheaDto
    {
        public int VentaId { get; set; }
        public int? OrdenCasheaId { get; set; }
        public string? NumeroOrdenCashea { get; set; }
    }

    public class GuardarBorradorLoteCasheaDto
    {
        public int EmpresaId { get; set; }
        public int? LoteId { get; set; }
        public string? NumeroLote { get; set; }
        public DateTime? FechaInicioPeriodo { get; set; }
        public DateTime? FechaFinPeriodo { get; set; }
        public string Estado { get; set; } = "BORRADOR_EXCEL"; // BORRADOR_EXCEL | CONCILIADO_USUARIO
        public decimal MontoBrutoFinanciadoUSD { get; set; }
        public decimal MontoComisionTecUSD { get; set; }
        public decimal MontoIvaComisionUSD { get; set; }
        public decimal MontoDescuentoFactoringUSD { get; set; }
        public decimal MontoNetoBancarioUSD { get; set; }
        public decimal MontoAjustesCancelacionesUSD { get; set; }
        public decimal MontoCuponesUSD { get; set; }
        public decimal MontoErroresBancariosUSD { get; set; }
        public List<VinculoVentaManualCasheaDto>? VentasVinculadas { get; set; }
    }

    public class CerrarFacturaFiscalCasheaDto
    {
        public int EmpresaId { get; set; }
        public string NumeroFacturaCashea { get; set; } = string.Empty;
        public string NumeroControlCashea { get; set; } = string.Empty;
        public DateTime FechaFacturaCashea { get; set; }
        public decimal TasaFacturaCasheaBCV { get; set; }
        public decimal BaseImponibleFacturaBs { get; set; }
        public decimal IvaFacturaBs { get; set; }
        public decimal RetencionIvaSeniatBs { get; set; }
        public decimal RetencionIslrSeniatBs { get; set; }
        public bool ConfirmarDiferenciaSuperiorUmbral { get; set; } = false;
    }

    public class DiferenciaOperacionalEvaluadaDto
    {
        public string ConceptoCodigo { get; set; } = string.Empty;
        public string Naturaleza { get; set; } = "HABER";
        public decimal MontoBs { get; set; }
        public decimal EquivalenteUSD { get; set; }
    }

    public class CerrarFacturaFiscalConflictDto
    {
        public bool RequiereConfirmacionContador { get; set; } = true;
        public string Mensaje { get; set; } = string.Empty;
        public decimal TotalFacturaBs { get; set; }
        public decimal DiferenciaNetaBs { get; set; }
        public decimal DiferenciaPorcentaje { get; set; }
        public decimal DiferenciaUSD { get; set; }
        public decimal TopePorcentajeCfg { get; set; }
        public decimal TopePorcentajeBs { get; set; }
        public decimal TopeMontoUsdCfg { get; set; }
        public bool ExcedePorcentaje { get; set; }
        public bool ExcedeMontoUSD { get; set; }
        public List<DiferenciaOperacionalEvaluadaDto> Desglose { get; set; } = new();
    }

    public class CerrarFactoringCasheaDto
    {
        public int EmpresaId { get; set; }
        public string SoporteCasaBolsa { get; set; } = string.Empty;
        public DateTime FechaCertificadoBursatil { get; set; }
    }

    public class DistribucionExcedenteCasheaDto
    {
        public int VentaId { get; set; }
        public int? OrdenCasheaId { get; set; }
        public int? ClienteId { get; set; }
        public int? PacienteId { get; set; }
        public decimal MontoUSD { get; set; }
    }

    public class ExcedenteClienteCasheaDto
    {
        /// <summary>ANTICIPO_PACIENTE | REEMBOLSO_POR_PAGAR</summary>
        public string DestinoExcedente { get; set; } = "ANTICIPO_PACIENTE";
        public int? CuentaContableExcedenteId { get; set; }
        public string? Motivo { get; set; }
        public string? UsernameSupervisor { get; set; }
        public string? ClaveSupervisor { get; set; }
        public List<DistribucionExcedenteCasheaDto> Distribucion { get; set; } = new();
    }
}
