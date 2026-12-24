#nullable enable
using System;
using System.Collections.Generic;

namespace Tyted.API.Models.DTOs
{
    public class AnularVentaFisicaDto
    {
        public int? EmpresaId { get; set; }
        public string? Motivo { get; set; }
        public bool ConfirmacionDocumentoNoEntregado { get; set; }
        public string? ClaveSupervisor { get; set; }
        public string? UsernameSupervisor { get; set; }
    }

    public class SaldoAjusteDetalleDto
    {
        public int IdDetalle { get; set; }
        public string? CodigoProd { get; set; }
        public int? IdProductoUnidad { get; set; }
        public string Descripcion { get; set; } = string.Empty;
        public string? NombreUnidad { get; set; }
        public decimal CantidadFacturada { get; set; }
        public decimal CantidadAcreditadaNC { get; set; }
        public decimal CantidadRevertidaND { get; set; }
        public decimal CantidadDisponible { get; set; }
        public decimal PrecioUnitarioUSD { get; set; }
        public decimal PrecioUnitarioBs { get; set; }
        public decimal TasaIVA { get; set; }
        public decimal SubtotalFacturadoUSD { get; set; }
        public decimal SubtotalAcreditadoNCUSD { get; set; }
        public decimal SubtotalRevertidoNDUSD { get; set; }
        public decimal SubtotalDisponibleUSD { get; set; }
        public decimal TotalFacturadoUSD { get; set; }
        public decimal TotalDisponibleUSD { get; set; }
        public decimal SubtotalFacturadoBs { get; set; }
        public decimal SubtotalDisponibleBs { get; set; }
        public decimal TotalDisponibleBs { get; set; }
        public bool EsCuentaDeTerceros { get; set; }
        public int? MedicoId { get; set; }
        public string? MedicoNombre { get; set; }
        public string? MedicoRif { get; set; }
        public string NaturalezaItem { get; set; } = "PRODUCTO";
        public string? CategoriaFiscalClinica { get; set; }
        public bool EsInsumoDescartable { get; set; }
        public bool ControlaInventario { get; set; }
        public bool EstaLiquidadoMedico { get; set; }
    }

    public class NotaAjusteResumenDto
    {
        public int VentaId { get; set; }
        public string TipoDocumento { get; set; } = "NC";
        public string? TipoAjuste { get; set; }
        public string NumeroFactura { get; set; } = string.Empty;
        public string? NumeroControl { get; set; }
        public string? SerialMaquinaFiscal { get; set; }
        public string? NumeroReporteZ { get; set; }
        public DateTime FechaVenta { get; set; }
        public decimal TotalMonedaBase { get; set; }
        public decimal TotalMonedaExt { get; set; }
        public string? MotivoAjuste { get; set; }
        public string? DestinoExcedenteNC { get; set; }
        public bool FueRevertida { get; set; }
    }

    public class MetodoPagoOriginalDto
    {
        public string MetodoPago { get; set; } = string.Empty;
        public string Moneda { get; set; } = "USD";
        public decimal MontoUSD { get; set; }
        public decimal MontoVES { get; set; }
        public int? CuentaBancariaId { get; set; }
        public string? Referencia { get; set; }
    }

    public class CuentaSistemaExcedenteDto
    {
        public string ClaveSistema { get; set; } = string.Empty;
        public int? CuentaContableId { get; set; }
        public string? CodigoCuenta { get; set; }
        public string? NombreCuenta { get; set; }
        public bool Valida { get; set; }
    }

    public class SaldoAjusteFacturaDto
    {
        public int VentaId { get; set; }
        public int EmpresaId { get; set; }
        public string TipoDocumento { get; set; } = "FAC";
        public string EstadoFiscal { get; set; } = "EMITIDA";
        public string NumeroFactura { get; set; } = string.Empty;
        public string? NumeroControl { get; set; }
        public string? SerialMaquinaFiscal { get; set; }
        public string? NumeroReporteZ { get; set; }
        public DateTime FechaVenta { get; set; }
        public decimal TasaDeCambio { get; set; }
        public bool EmisionResumidaClinica { get; set; }
        public bool ContieneTerceros { get; set; }
        public string FormatoEmision { get; set; } = "FORMA_LIBRE";
        public decimal SubtotalMonedaBase { get; set; }
        public decimal IvaMonedaBase { get; set; }
        public decimal TotalMonedaBase { get; set; }
        public decimal SubtotalMonedaExt { get; set; }
        public decimal IvaMonedaExt { get; set; }
        public decimal TotalMonedaExt { get; set; }
        public decimal SaldoDisponibleUSD { get; set; }
        public decimal SaldoDisponibleBs { get; set; }
        public int ClienteId { get; set; }
        public string ClienteNombre { get; set; } = string.Empty;
        public string? ClienteRif { get; set; }
        public string? ClienteTipoIdentificacion { get; set; }
        public string? ClienteDireccion { get; set; }
        public string? Paciente { get; set; }
        public string? CedulaHistoria { get; set; }
        public bool EsCredito { get; set; }
        public bool EsVentaMixta { get; set; }
        public bool EsVentaCashea { get; set; }
        public decimal SaldoPendienteCxCUSD { get; set; }
        public bool TieneHonorariosLiquidados { get; set; }
        public bool TieneLoteCasheaCerrado { get; set; }
        public bool CajaAbierta { get; set; }
        public List<MetodoPagoOriginalDto> MetodosPagoOriginales { get; set; } = new();
        public List<CuentaSistemaExcedenteDto> CuentasSistemaExcedente { get; set; } = new();
        public List<SaldoAjusteDetalleDto> Detalles { get; set; } = new();
        public List<NotaAjusteResumenDto> NotasPrevias { get; set; } = new();
    }

    public class CrearNotaAjusteLineaDto
    {
        public int? DetalleOrigenId { get; set; }
        public string? CodigoProd { get; set; }
        public int? IdProductoUnidad { get; set; }
        public string? Descripcion { get; set; }
        public decimal Cantidad { get; set; }
        public decimal? PrecioUnitarioUSD { get; set; }
        public decimal? MontoAjusteUSD { get; set; }
        public decimal? PorcentajeDescuento { get; set; }
        public int? MedicoId { get; set; }
        public int? ConceptoOperacionalId { get; set; }
        public bool? ReingresaInventario { get; set; }
    }

    public class CrearNotaAjusteVentaDto
    {
        public int EmpresaId { get; set; }
        public int FacturaOrigenId { get; set; }
        public int? NotaRevertidaId { get; set; }
        public string TipoDocumento { get; set; } = "NC"; // NC | ND
        public string TipoAjuste { get; set; } = "ANULACION_TOTAL"; // ANULACION_TOTAL | ANULACION_PARCIAL | DESCUENTO | CARGO_ADICIONAL | REVERSO_NC | DIFERENCIAL_CAMBIARIO
        public string MotivoAjuste { get; set; } = string.Empty;
        public string? NumeroControl { get; set; }
        public string? NumeroFacturaFiscal { get; set; }
        public string? SerialMaquinaFiscal { get; set; }
        public string? NumeroReporteZ { get; set; }
        public string? FormatoEmision { get; set; }
        public decimal? TasaDeCambio { get; set; }
        public bool EsDiferencialCambiario { get; set; }
        public decimal? UsdBaseDiferencial { get; set; }
        public decimal? TasaPagoDiferencial { get; set; }
        public decimal? MontoDiferencialBs { get; set; }
        public int? CajaSesionId { get; set; }
        public string? Usuario { get; set; }
        /// <summary>ANTICIPO (default) | REEMBOLSO | DEVOLUCION_CAJA_CONTADO</summary>
        public string? DestinoExcedenteNC { get; set; }
        public int? CuentaContableExcedenteId { get; set; }
        public bool? UsarTasaHistoricaOrigen { get; set; }
        public string? MetodoPagoDevolucion { get; set; }
        public string? ClaveSupervisor { get; set; }
        public string? UsernameSupervisor { get; set; }
        public List<CrearNotaAjusteLineaDto> Lineas { get; set; } = new();
    }
}
