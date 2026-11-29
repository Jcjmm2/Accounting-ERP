using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class Pedido
    {
        public int Id { get; set; }
        public DateTime Fecha { get; set; }
    
        public int ClienteId { get; set; } // Coincide con tu DB actual
    
        [ForeignKey("ClienteId")] 
        public Cliente? Cliente { get; set; }
        
        public decimal MontoTotalUSD { get; set; }
        public string Estado { get; set; } = "Pendiente";
        public List<PedidoDetalle>? Detalles { get; set; } = new();
        
        public int EmpresaId { get; set; } = 1;

        [StringLength(30)]
        public string TipoFolio { get; set; } = "CONSULTA";

        [StringLength(100)]
        public string? HabitacionCama { get; set; }

        public int? BeneficiarioId { get; set; }

        [ForeignKey("BeneficiarioId")]
        public Cliente? Beneficiario { get; set; }

        public DateTime? FechaIngreso { get; set; }
    }

    public class PedidoDetalle
    {
        public int? Id { get; set; }
        public int? PedidoId { get; set; }
        public string? CodigoProd { get; set; } = string.Empty;

        [ForeignKey("IdProductoUnidad")] 
        public virtual ProductosUnidad? ProductoUnidadNavigation { get; set; }
        
        [ForeignKey("CodigoProd")]
        public virtual Producto? Producto { get; set; }

        public decimal? Cantidad { get; set; }
        public decimal? PrecioUnitarioUSD { get; set; }
        public decimal? SubtotalUSD { get; set; }
        
        [Required]
        public int IdProductoUnidad { get; set; } // FK a la unidad específica comprada
    }
}