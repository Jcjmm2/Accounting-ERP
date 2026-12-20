using System;
using System.Collections.Generic;

namespace Tyted.API.Models.DTOs
{
    public class LineaSnapshotFiscalDto
    {
        public string Seccion { get; set; } = string.Empty;
        public string CategoriaFiscalClinica { get; set; } = string.Empty;
        public string? CodigoProd { get; set; }
        public string Descripcion { get; set; } = string.Empty;
        public decimal Cantidad { get; set; }
        public decimal PrecioUnitarioUSD { get; set; }
        public decimal SubtotalUSD { get; set; }
        public decimal PrecioUnitarioBs { get; set; }
        public decimal MontoBs { get; set; }
        public decimal IvaBs { get; set; }
        public decimal TasaIVA { get; set; }
        public bool EsExento { get; set; }
        public bool EsCuentaDeTerceros { get; set; }
        public int? CategoriaId { get; set; }
        public string? CategoriaNombre { get; set; }
        public string? ModoImpresionFiscal { get; set; }
        public string? EtiquetaFiscalResumen { get; set; }
        public int? CategoriaPadreFiscalId { get; set; }
        public string? CategoriaPadreNombre { get; set; }
        public string? CategoriaPadreEtiqueta { get; set; }
        public int? MedicoId { get; set; }
        public string? MedicoNombre { get; set; }
        public string? MedicoRif { get; set; }
        public string? MedicoEspecialidad { get; set; }
    }

    public class SnapshotFiscalClinicoDto
    {
        public string NumeroFactura { get; set; } = string.Empty;
        public decimal TasaDeCambio { get; set; }
        public decimal SubtotalExentoBs { get; set; }
        public decimal BaseGravadaBs { get; set; }
        public decimal SubtotalBs { get; set; }
        public decimal IvaBs { get; set; }
        public decimal TotalBs { get; set; }
        public decimal SubtotalUSD { get; set; }
        public decimal IvaUSD { get; set; }
        public decimal TotalUSD { get; set; }
        public List<LineaSnapshotFiscalDto> Lineas { get; set; } = new();
    }

    public class DocumentoClinicoPagoDto
    {
        public string MetodoPago { get; set; } = string.Empty;
        public decimal MontoMonedaBase { get; set; }
        public decimal MontoMonedaExt { get; set; }
        public decimal TasaDeCambio { get; set; }
        public int? CuentaBancariaId { get; set; }
        public string? BancoNombre { get; set; }
        public string? Referencia { get; set; }
    }

    public class DocumentoClinicoAnticipoDto
    {
        public int AnticipoPacienteId { get; set; }
        public decimal MontoUSD { get; set; }
        public decimal MontoVES { get; set; }
    }

    public class DocumentoClinicoDetalleDto
    {
        public int IdDetalle { get; set; }
        public string? CodigoProd { get; set; }
        public int? IdProductoUnidad { get; set; }
        public string Descripcion { get; set; } = string.Empty;
        public string DescripcionSnapshot { get; set; } = string.Empty;
        public string? NombreUnidad { get; set; }
        public decimal Cantidad { get; set; }
        public decimal TasaIVA { get; set; }
        public decimal PrecioUnitarioMonedaBase { get; set; }
        public decimal SubtotalLineaMonedaBase { get; set; }
        public decimal TotalLineaMonedaBase { get; set; }
        public decimal PrecioUnitarioMonedaExt { get; set; }
        public decimal SubtotalLineaMonedaExt { get; set; }
        public decimal IvaLineaMonedaExt { get; set; }
        public decimal TotalLineaMonedaExt { get; set; }
        public string NaturalezaItem { get; set; } = "PRODUCTO";
        public string CategoriaFiscalClinica { get; set; } = "ATENCION_CLINICA";
        public int? CategoriaId { get; set; }
        public string? CategoriaNombre { get; set; }
        public string? ModoImpresionFiscal { get; set; }
        public string? EtiquetaFiscalResumen { get; set; }
        public int? CategoriaPadreFiscalId { get; set; }
        public string? CategoriaPadreNombre { get; set; }
        public string? CategoriaPadreEtiqueta { get; set; }
        public bool EsInsumoDescartable { get; set; }
        public bool EsCuentaDeTerceros { get; set; }
        public int? MedicoId { get; set; }
        public string? MedicoNombre { get; set; }
        public string? MedicoRif { get; set; }
        public string? MedicoEspecialidad { get; set; }
        public int? DetalleOrigenId { get; set; }
    }

    public class DocumentoClinicoClienteDto
    {
        public int Id { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string? Rif { get; set; }
        public string? Direccion { get; set; }
        public string? Telefono { get; set; }
    }

    public class FacturaAfectadaResumenDto
    {
        public int VentaId { get; set; }
        public string NumeroFactura { get; set; } = string.Empty;
        public string? NumeroControl { get; set; }
        public string FormatoEmision { get; set; } = "FORMA_LIBRE";
        public string? EstadoTimbradoDigital { get; set; }
        public string? MensajeTimbradoDigital { get; set; }
        public string? EstadoCorreoDigital { get; set; }
        public DateTime FechaVenta { get; set; }
        public decimal TotalMonedaBase { get; set; }
        public decimal TotalMonedaExt { get; set; }
        public decimal TasaDeCambio { get; set; }
    }

    public class DocumentoClinicoDto
    {
        public int VentaId { get; set; }
        public int EmpresaId { get; set; }
        public string TipoDocumento { get; set; } = "FAC";
        public string EstadoFiscal { get; set; } = "EMITIDA";
        public int? FacturaOrigenId { get; set; }
        public int? NotaRevertidaId { get; set; }
        public string? NotaRevertidaNumero { get; set; }
        public string? TipoAjuste { get; set; }
        public string? MotivoAjuste { get; set; }
        public bool EsDiferencialCambiario { get; set; }
        public FacturaAfectadaResumenDto? FacturaAfectada { get; set; }
        public string NumeroFactura { get; set; } = string.Empty;
        public string? NumeroControl { get; set; }
        public string FormatoEmision { get; set; } = "FORMA_LIBRE";
        public string? EstadoTimbradoDigital { get; set; }
        public string? MensajeTimbradoDigital { get; set; }
        public string? EstadoCorreoDigital { get; set; }
        public DateTime FechaVenta { get; set; }
        public decimal TasaDeCambio { get; set; }
        public bool IsAnulada { get; set; }
        public string? ObservacionAnulacion { get; set; }
        public bool EmisionResumidaClinica { get; set; }
        public string? SnapshotFiscalJson { get; set; }
        public decimal SubtotalMonedaBase { get; set; }
        public decimal IvaMonedaBase { get; set; }
        public decimal TotalMonedaBase { get; set; }
        public decimal SubtotalMonedaExt { get; set; }
        public decimal IvaMonedaExt { get; set; }
        public decimal TotalMonedaExt { get; set; }
        public bool AplicaIgtf { get; set; }
        public decimal BaseIgtfMonedaBase { get; set; }
        public decimal BaseIgtfMonedaExt { get; set; }
        public decimal PorcentajeIgtf { get; set; }
        public decimal MontoIgtfMonedaBase { get; set; }
        public decimal MontoIgtfMonedaExt { get; set; }
        public decimal TotalAPagarMonedaBase { get; set; }
        public decimal TotalAPagarMonedaExt { get; set; }
        public bool EsCredito { get; set; }
        public bool EsVentaMixta { get; set; }
        public bool EsVentaCashea { get; set; }
        public string? FinanciadorTipo { get; set; }
        public string? NumeroOrdenCashea { get; set; }
        public decimal MontoFinanciadoCasheaUSD { get; set; }
        public DocumentoClinicoClienteDto? Cliente { get; set; }
        public int? PacienteId { get; set; }
        public string? Paciente { get; set; }
        public string? CedulaHistoria { get; set; }
        public int? MedicoTratanteId { get; set; }
        public string? MedicoTratanteNombre { get; set; }
        public string? NumeroCartaAval { get; set; }
        public List<DocumentoClinicoPagoDto> Pagos { get; set; } = new();
        public List<DocumentoClinicoAnticipoDto> AplicacionesAnticipo { get; set; } = new();
        public List<DocumentoClinicoDetalleDto> Detalles { get; set; } = new();
    }
}
