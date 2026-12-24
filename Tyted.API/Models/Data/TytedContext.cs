using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Models;

namespace Tyted.API.Data
{
    public class TytedContext : DbContext, IDataProtectionKeyContext
    {
        public TytedContext(DbContextOptions<TytedContext> options) : base(options) { }

        // --- ENTIDADES ---
        public DbSet<Proveedor> Proveedores { get; set; } = default!;
        public DbSet<Producto> Productos { get; set; } = default!;
        public DbSet<UnidadMedida> UnidadesMedida { get; set; } = default!;
        public DbSet<ProductosUnidad> ProductosUnidad { get; set; } = default!;
        public DbSet<TasaDeCambio> TasaDeCambio { get; set; } = default!; // IMPORTANTE
        public DbSet<TasaBcvConsultaCache> TasasBcvConsultasCache { get; set; } = default!;
        public DbSet<ConfirmacionTasaDiaria> ConfirmacionesTasasDiarias { get; set; } = default!;
        public DbSet<Compra> Compras { get; set; } = null!;
        public DbSet<CompraDetalle> ComprasDetalle { get; set; } = null!;
        public DbSet<Categoria> Categorias { get; set; } = default!;
        public DbSet<TasaIVA> TasasIVA { get; set; } = default!;
        public DbSet<Moneda> Monedas { get; set; } = default!;
        public DbSet<Venta> Ventas { get; set; } = default!;
        public DbSet<VentaDetalle> VentasDetalle { get; set; } = default!;
        public DbSet<InventarioMovimiento> InventarioMovimientos { get; set; } = default!;
        public DbSet<EmpresaConfig> EmpresaConfigs { get; set; } = default!;
        public DbSet<Empresa> Empresa { get; set; } = default!;
        public DbSet<Usuario> Usuarios { get; set; } = default!;
        /// <summary>Acceso Multi-Empresa: qué empresas puede ver cada usuario.</summary>
        public DbSet<UsuarioEmpresa> UsuariosEmpresas { get; set; } = default!;
        public DbSet<Cliente> Clientes { get; set; } = default!;
        public DbSet<CajaSesion> CajaSesiones { get; set; }
        public DbSet<VentaPago> VentasPagos { get; set; }
        /// <summary>Movimientos de caja chica (ingresos/egresos) dentro de un turno.</summary>
        public DbSet<MovimientoCaja> MovimientosCaja { get; set; }
        
        // --- CRÉDITOS ---
        public DbSet<CuentaPorCobrar> CuentasPorCobrar { get; set; } = default!;
        public DbSet<AbonoCXC> AbonosCXC { get; set; } = default!;
        public DbSet<CuentaPorPagar> CuentasPorPagar { get; set; } = default!;
        public DbSet<AbonoCXP> AbonosCXP { get; set; } = default!;

        // --- FARMACIA / LOTES ---
        public DbSet<ProductoLote> ProductoLotes { get; set; } = default!;

        // --- HONORARIOS MÉDICOS (TERCEROS) ---
        public DbSet<LiquidacionMedico> LiquidacionesMedicos { get; set; } = default!;
        public DbSet<LiquidacionMedicoDetalle> LiquidacionesMedicosDetalles { get; set; } = default!;
        public DbSet<AjusteHonorarioMedico> AjustesHonorariosMedicos { get; set; } = default!;

        // --- BANCOS Y CONCILIACIÓN ---
        public DbSet<CuentaBancaria> CuentasBancarias { get; set; } = default!;
        public DbSet<MovimientoBancario> MovimientosBancarios { get; set; } = default!;
        public DbSet<ExtractoBancarioLinea> ExtractosBancariosLineas { get; set; } = default!;
        public DbSet<ConciliacionBancaria> ConciliacionesBancarias { get; set; } = default!;
        public DbSet<ConciliacionDetalle> ConciliacionesDetalles { get; set; } = default!;

        // --- CESIÓN DE CARTERA / CASHEA FACTORING ---
        public DbSet<CasheaConfigEmpresa> CasheaConfigsEmpresa { get; set; } = default!;
        public DbSet<PlanCashea> PlanesCashea { get; set; } = default!;
        public DbSet<OrdenCashea> OrdenesCashea { get; set; } = default!;
        public DbSet<LoteLiquidacionCashea> LotesLiquidacionCashea { get; set; } = default!;
        public DbSet<LoteCasheaDetalle> LotesCasheaDetalles { get; set; } = default!;
        public DbSet<CasheaLoteDiferencia> CasheaLotesDiferencias { get; set; } = default!;

        // --- TESORERÍA CLÍNICA: ANTICIPOS DE PACIENTES ---
        public DbSet<AnticipoPaciente> AnticiposPacientes { get; set; } = default!;
        public DbSet<VentaAnticipoAplicado> VentasAnticiposAplicados { get; set; } = default!;

        // --- SECTOR SALUD: HISTORIAS CLÍNICAS Y AUDITORÍA ---
        public DbSet<HistoriaClinica> HistoriasClinicas { get; set; } = default!;
        public DbSet<HistoriaClinicaAuditoria> HistoriasClinicasAuditoria { get; set; } = default!;

        // --- VENTAS: PEDIDOS ---
        public DbSet<Pedido> Pedidos { get; set; } = default!;
        public DbSet<PedidoDetalle> PedidosDetalle { get; set; } = default!;

        // --- COMPRAS: NOTAS DE ENTREGA ---    
        public DbSet<NotaEntregaCompra> NotasEntregaCompra { get; set; } = default!;
        public DbSet<NotaEntregaCompraDetalle> NotasEntregaCompraDetalle { get; set; } = default!;

        // --- FISCAL (IVA SENIAT) ---
        public DbSet<RetencionIvaEmitida> RetencionesIvaEmitidas { get; set; } = default!;
        /// <summary>Comprobantes de Retención de IVA recibidos de clientes (Libro de Ventas).</summary>
        public DbSet<RetencionIvaRecibida> RetencionesIvaRecibidas { get; set; } = default!;
        public DbSet<RetencionIvaRecibidaDetalle> RetencionesIvaRecibidasDetalles { get; set; } = default!;
        public DbSet<Gasto> Gastos { get; set; } = default!;
        public DbSet<GastoDetalle> GastosDetalles { get; set; } = default!;
        /// <summary>Retenciones de ISLR emitidas (valor legal en Bolívares, inmutables).</summary>
        public DbSet<RetencionIslrEmitida> RetencionesIslrEmitidas { get; set; } = default!;
        public DbSet<ValorUnidadTributaria> ValoresUnidadTributaria { get; set; } = default!;
        public DbSet<AcumuladoTarifa2Islr> AcumuladosTarifa2Islr { get; set; } = default!;
        /// <summary>Resúmenes de la máquina fiscal (cierre Z) del Libro de Ventas SENIAT.</summary>
        public DbSet<ResumenVentaFiscal> ResumenesVentasFiscales { get; set; } = default!;
public DbSet<ResumenVentaFiscalDetalle> ResumenesVentasFiscalesDetalles { get; set; } = default!;
        /// <summary>Cierres diarios Z recibidos desde Tyted.FiscalAgent (HKA80).</summary>
        public DbSet<ReporteZFiscal> ReportesZFiscales { get; set; } = default!;
        /// <summary>Estaciones de Caja POS vinculadas a cada empresa (modo CAJA_FISCAL u OFICINA).</summary>
        public DbSet<EstacionCaja> EstacionesCaja { get; set; } = default!;
        /// <summary>Maestro de Máquinas Fiscales por empresa (autocompletado de cierre Z).</summary>
        public DbSet<MaquinaFiscal> MaquinasFiscales { get; set; } = default!;
        /// <summary>Conceptos de operación (GASTO/VENTA/COMPRA) por empresa: puente al plan de cuentas.</summary>
        public DbSet<ConceptoOperacional> ConceptosOperacionales { get; set; } = default!;
        /// <summary>Maestro de Médicos por empresa (Facturación por Cuenta de Terceros, Esquema A).</summary>
        public DbSet<Medico> Medicos { get; set; } = default!;

        // --- CONTABILIDAD ---
        public DbSet<CuentaContable> CuentasContables { get; set; } = default!;
        public DbSet<PeriodoContable> PeriodosContables { get; set; } = default!;
        public DbSet<AsientoContable> AsientosContables { get; set; } = default!;
        public DbSet<AsientoDetalle> AsientosDetalles { get; set; } = default!;
        public DbSet<AuditoriaContable> AuditoriasContables { get; set; } = default!;

        // --- FACTURACIÓN DIGITAL (IMPRENTA DIGITAL + LLAVES DATAPROTECTION EN PG) ---
        public DbSet<ConfiguracionImprentaDigital> ConfiguracionesImprentaDigital { get; set; } = default!;
        public DbSet<DocumentoDigitalLog> DocumentosDigitalesLogs { get; set; } = default!;
        public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = default!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // 0. MULTI-EMPRESA (MULTI-TENANT): tabla intermedia Usuario<->Empresa
            // Clave compuesta (UsuarioId, EmpresaId) + índices y borrado en cascada.
            modelBuilder.Entity<UsuarioEmpresa>(entity =>
            {
                entity.HasKey(ue => new { ue.UsuarioId, ue.EmpresaId });

                entity.HasOne(ue => ue.Usuario)
                      .WithMany(u => u.EmpresasAsignadas)
                      .HasForeignKey(ue => ue.UsuarioId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(ue => ue.Empresa)
                      .WithMany()
                      .HasForeignKey(ue => ue.EmpresaId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(ue => ue.EmpresaId);

                // RBAC por empresa (Nivel 2): asignaciones existentes se conservan
                // ACTIVAS por defecto y con RolEnEmpresa vacío (hereda el rol global).
                entity.Property(ue => ue.RolEnEmpresa).HasDefaultValue(string.Empty);
                entity.Property(ue => ue.Activo).HasDefaultValue(true);
            });

            // PERFIL DE ENTORNO (Nivel 1): las empresas existentes heredan CONTABLE
            // para que los contadores externos sigan viendo la interfaz limpia actual.
            modelBuilder.Entity<Empresa>(entity =>
            {
                entity.Property(e => e.TipoPerfil).HasDefaultValue("CONTABLE");
                entity.Property(e => e.FormatoEmision).HasDefaultValue("FORMA_LIBRE");
            });

            // 1. CONFIGURACIÓN GLOBAL DE TIPOS (decimales y fechas)
            // PostgreSQL no tiene "datetime": el tipo nativo es TIMESTAMP. Con el
            // switch Npgsql.EnableLegacyTimestampBehavior activado (ver Program.cs),
            // esta convención reproduce el comportamiento histórico de SQL Server:
            // fechas naive guardadas tal cual, sin conversión a UTC.
            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
                    {
                        property.SetColumnType("decimal(18, 4)");
                    }
                    else if (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
                    {
                        property.SetColumnType("timestamp without time zone");
                    }
                }
            }

            // 2. EXCEPCIONES DE PRECISIÓN (Tasa de cambio requiere 6 decimales)
            //    e índice único anti-duplicados (NombreTasa + FechaVigencia + EmpresaId).
            modelBuilder.Entity<TasaDeCambio>(entity => {
                entity.Property(e => e.Tasa).HasColumnType("decimal(18, 6)");
                entity.Property(e => e.FactorSugerido).HasColumnType("decimal(18, 6)");

                // Índice único compuesto para tasas con alcance por empresa.
                entity.HasIndex(t => new { t.NombreTasa, t.FechaVigencia, t.EmpresaId }).IsUnique();

                // PostgreSQL: NULL != NULL, por lo que el índice de arriba NO impide
                // duplicar tasas GLOBALES (EmpresaId = null). Un índice único parcial
                // resuelve ese caso (la tasa BCV es única a nivel nacional).
                entity.HasIndex(t => new { t.NombreTasa, t.FechaVigencia })
                      .IsUnique()
                      .HasFilter("\"EmpresaId\" IS NULL");
            });

            modelBuilder.Entity<Categoria>()
                .Property(e => e.PorcentajeMargen).HasColumnType("decimal(5, 2)");

            modelBuilder.Entity<Categoria>()
                .HasOne(c => c.CategoriaPadreFiscal)
                .WithMany()
                .HasForeignKey(c => c.CategoriaPadreFiscalId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<EmpresaConfig>()
                .HasIndex(c => new { c.EmpresaId, c.Clave });

            modelBuilder.Entity<TasaIVA>()
                .Property(e => e.Porcentaje).HasColumnType("decimal(5, 2)");

            modelBuilder.Entity<ProductosUnidad>(entity =>
            {
                entity.Property(e => e.Margen1).HasColumnType("decimal(5, 2)");
                entity.Property(e => e.Margen2).HasColumnType("decimal(5, 2)");
                entity.Property(e => e.Margen3).HasColumnType("decimal(5, 2)");

                entity.HasOne(u => u.Producto)
                      .WithMany(p => p.UnidadesDeVenta)
                      .HasForeignKey(u => u.CodigoProd)
                      .OnDelete(DeleteBehavior.Restrict); 
            });
            // Aislamiento multiempresa: el RIF es único DENTRO de cada empresa.
            // (EmpresaId, Rif) permite el mismo RIF en empresas distintas y, como
            // Rif es nullable, varios pacientes sin RIF (solo HC) pueden coexistir.
            modelBuilder.Entity<Cliente>()
                .HasIndex(c => new { c.EmpresaId, c.Rif })
                .IsUnique();
            modelBuilder.Entity<Cliente>()
                .HasIndex(c => new { c.EmpresaId, c.NumeroHistoriaClinica });

            modelBuilder.Entity<HistoriaClinica>(entity =>
            {
                entity.HasIndex(h => new { h.EmpresaId, h.NumeroHistoria }).IsUnique();
                entity.HasIndex(h => new { h.EmpresaId, h.CedulaPrincipal });
            });

            modelBuilder.Entity<HistoriaClinicaAuditoria>(entity =>
            {
                entity.HasIndex(a => new { a.EmpresaId, a.HistoriaClinicaId, a.Fecha });
            });

            modelBuilder.Entity<CuentaContable>()
                .HasIndex(c => new { c.EmpresaId, c.CodigoCuenta })
                .IsUnique();

            modelBuilder.Entity<CuentaContable>()
                .HasOne(c => c.Padre)
                .WithMany(c => c.Hijos)
                .HasForeignKey(c => c.PadreCuentaId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<PeriodoContable>()
                .HasIndex(p => new { p.EmpresaId, p.Anio, p.Mes })
                .IsUnique();

            modelBuilder.Entity<AsientoDetalle>()
                .HasOne(d => d.CuentaContable)
                .WithMany()
                .HasForeignKey(d => d.CuentaContableId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<AsientoDetalle>()
                .HasOne(d => d.AsientoContable)
                .WithMany(a => a.Detalles)
                .HasForeignKey(d => d.AsientoContableId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<AsientoContable>()
                .HasOne(a => a.PeriodoContable)
                .WithMany(p => p.Asientos)
                .HasForeignKey(a => a.PeriodoContableId)
                .OnDelete(DeleteBehavior.Restrict);

            // Trazabilidad del traslado automático: el periodo de origen es una
            // relación real, no un nombre que deba inferirse desde el concepto.
            modelBuilder.Entity<AsientoContable>()
                .HasOne(a => a.PeriodoOrigen)
                .WithMany()
                .HasForeignKey(a => a.PeriodoOrigenId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<AsientoContable>()
                .HasIndex(a => a.PeriodoOrigenId);

            modelBuilder.Entity<AsientoContable>()
                .Property(a => a.OrigenGeneracion)
                .HasDefaultValue(OrigenGeneracionAsiento.Manual);

            // --- FISCAL: CONCEPTOS DE OPERACIÓN (puente UI ↔ plan de cuentas) ---
            modelBuilder.Entity<ConceptoOperacional>()
                .HasIndex(c => new { c.EmpresaId, c.NombreConcepto })
                .IsUnique();

            modelBuilder.Entity<ConceptoOperacional>()
                .HasOne(c => c.Empresa)
                .WithMany()
                .HasForeignKey(c => c.EmpresaId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<ConceptoOperacional>()
                .Property(c => c.UsarNombreCuentaContable)
                .HasDefaultValue(true);

            modelBuilder.Entity<ConceptoOperacional>()
                .Property(c => c.PorcentajeBaseImponible)
                .HasDefaultValue(100m);

            modelBuilder.Entity<ConceptoOperacional>()
                .Property(c => c.Activo)
                .HasDefaultValue(true);

            modelBuilder.Entity<ConceptoOperacional>()
                .Property(c => c.FactorSustraendoUt)
                .HasColumnType("decimal(10, 6)");

            modelBuilder.Entity<ConceptoOperacional>()
                .HasIndex(c => new { c.EmpresaId, c.CodigoInterno });

            modelBuilder.Entity<ConceptoOperacional>()
                .HasOne(c => c.CuentaContableNav)
                .WithMany()
                .HasForeignKey(c => c.CuentaContableId)
                .OnDelete(DeleteBehavior.SetNull);

            // Gasto → concepto (borrado en cascada del enlace, no del gasto)
            modelBuilder.Entity<Gasto>()
                .HasOne(g => g.ConceptoOperacional)
                .WithMany()
                .HasForeignKey(g => g.ConceptoOperacionalId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<GastoDetalle>()
                .HasOne(d => d.Gasto)
                .WithMany(g => g.Detalles)
                .HasForeignKey(d => d.GastoId)
                .OnDelete(DeleteBehavior.Cascade);

            // Línea de venta fiscal → concepto de ingreso
            modelBuilder.Entity<VentaDetalle>()
                .HasOne(d => d.ConceptoOperacional)
                .WithMany()
                .HasForeignKey(d => d.ConceptoOperacionalId)
                .OnDelete(DeleteBehavior.SetNull);

            // Resumen de ventas de la máquina fiscal (índice de consulta del libro)
            // Producto (maestro) -> concepto de ingreso (Fase 2)
            modelBuilder.Entity<Producto>()
                .HasOne(p => p.ConceptoOperacional)
                .WithMany()
                .HasForeignKey(p => p.ConceptoOperacionalId)
                .OnDelete(DeleteBehavior.SetNull);

            // Linea de compra -> concepto de gasto (Fase 2)
            modelBuilder.Entity<CompraDetalle>()
                .HasOne(d => d.ConceptoOperacional)
                .WithMany()
                .HasForeignKey(d => d.ConceptoOperacionalId)
                .OnDelete(DeleteBehavior.SetNull);

            // Indices multi-empresa (Fase 2)
            modelBuilder.Entity<Producto>().HasIndex(p => p.EmpresaId);
            modelBuilder.Entity<Cliente>().HasIndex(c => c.EmpresaId);
            modelBuilder.Entity<Medico>().HasIndex(m => m.EmpresaId);
            modelBuilder.Entity<Medico>().Property(m => m.TipoPersonaISLR).HasDefaultValue("PNR");
            modelBuilder.Entity<Medico>()
                .HasOne(m => m.ConceptoIslrSugerido)
                .WithMany()
                .HasForeignKey(m => m.ConceptoIslrSugeridoId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<Empresa>().Property(e => e.MomentoRetencionIslrDefecto).HasDefaultValue("ABONO_EN_CUENTA");

            modelBuilder.Entity<ValorUnidadTributaria>()
                .HasIndex(v => new { v.Activo, v.FechaVigenciaDesde });

            modelBuilder.Entity<AcumuladoTarifa2Islr>(entity =>
            {
                entity.HasIndex(a => new { a.EmpresaId, a.AnioFiscal, a.RifSujeto }).IsUnique();
                entity.Property(a => a.BaseAcumuladaUt).HasColumnType("decimal(18, 6)");
                entity.Property(a => a.ImpuestoAcumuladoUt).HasColumnType("decimal(18, 6)");
            });
            modelBuilder.Entity<Proveedor>().HasIndex(p => p.EmpresaId);
            modelBuilder.Entity<Proveedor>().HasIndex(p => new { p.EmpresaId, p.Activo });
            modelBuilder.Entity<Proveedor>().Property(p => p.Activo).HasDefaultValue(true);
            modelBuilder.Entity<Proveedor>().Property(p => p.DiasCredito).HasDefaultValue(15);
            modelBuilder.Entity<Proveedor>().Property(p => p.CondicionIva).HasDefaultValue("Ordinario");
            modelBuilder.Entity<Proveedor>()
                .HasOne(p => p.ConceptoIslrSugerido)
                .WithMany()
                .HasForeignKey(p => p.ConceptoIslrSugeridoId)
                .OnDelete(DeleteBehavior.SetNull);
            modelBuilder.Entity<Categoria>().HasIndex(c => c.EmpresaId);
            modelBuilder.Entity<CuentaPorCobrar>().HasIndex(c => c.EmpresaId);
            modelBuilder.Entity<CuentaPorPagar>().HasIndex(c => c.EmpresaId);
            modelBuilder.Entity<CuentaPorPagar>().HasIndex(c => c.GastoId);
            modelBuilder.Entity<CuentaPorPagar>()
                .HasOne(c => c.Compra)
                .WithMany()
                .HasForeignKey(c => c.CompraId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<CuentaPorPagar>()
                .HasOne(c => c.Gasto)
                .WithMany()
                .HasForeignKey(c => c.GastoId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<InventarioMovimiento>().HasIndex(m => m.EmpresaId);
            // Desacople emisión / imputación: consultas del Libro de Compras y
            // Forma 30 filtran por el periodo fiscal de imputación (Art. 75 PA 0071).
            modelBuilder.Entity<Compra>().HasIndex(c => c.PeriodoFiscalId);
            modelBuilder.Entity<Gasto>().HasIndex(g => g.PeriodoFiscalId);

            modelBuilder.Entity<ResumenVentaFiscal>()
                .HasIndex(r => new { r.EmpresaId, r.Fecha });

            // Enlace opcional del resumen al Maestro de Máquinas Fiscales.
            // SetNull: si se desincorpora una máquina (borrado del catálogo),
            // los libros históricos conservan su NumeroControlMaquina congelado.
            modelBuilder.Entity<ResumenVentaFiscal>()
                .HasOne(r => r.MaquinaFiscal)
                .WithMany()
                .HasForeignKey(r => r.MaquinaFiscalId)
                .OnDelete(DeleteBehavior.SetNull);

            // Maestro de Máquinas Fiscales: índice único por empresa y serial
            // para impedir duplicados en el catálogo.
            modelBuilder.Entity<MaquinaFiscal>()
                .HasIndex(m => new { m.EmpresaId, m.NumeroControl })
                .IsUnique();

            // Orden determinista del maestro: predeterminada primero, luego alias.
            modelBuilder.Entity<MaquinaFiscal>()
                .HasIndex(m => new { m.EmpresaId, m.EsPredeterminada, m.Alias });

            // Retención de ISLR: UNA sola retención VIGENTE (Estado='Emitida')
            // por documento origen. El índice único filtrado convive con las
            // retenciones anuladas (Estado='Anulada' no compite en el índice),
            // de modo que tras anular mal se pueda re-emitir sin duplicados.
            modelBuilder.Entity<RetencionIslrEmitida>()
                .HasIndex(r => r.CompraId)
                .IsUnique()
                .HasFilter("\"CompraId\" IS NOT NULL AND \"Estado\" = 'Emitida'");

            modelBuilder.Entity<RetencionIslrEmitida>()
                .HasIndex(r => r.GastoId)
                .IsUnique()
                .HasFilter("\"GastoId\" IS NOT NULL AND \"Estado\" = 'Emitida'");

            modelBuilder.Entity<RetencionIslrEmitida>()
                .HasIndex(r => r.LiquidacionMedicoId)
                .IsUnique()
                .HasFilter("\"LiquidacionMedicoId\" IS NOT NULL AND \"Estado\" = 'Emitida'");

            modelBuilder.Entity<RetencionIslrEmitida>()
                .HasOne(r => r.LiquidacionMedico)
                .WithMany()
                .HasForeignKey(r => r.LiquidacionMedicoId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<RetencionIslrEmitida>()
                .Property(r => r.PorcentajeBaseImponible)
                .HasDefaultValue(100m);

            modelBuilder.Entity<RetencionIslrEmitida>()
                .Property(r => r.EstadoDeclaracion)
                .HasDefaultValue("PENDIENTE");

            modelBuilder.Entity<RetencionIvaEmitida>()
                .HasIndex(r => r.GastoId)
                .IsUnique()
                .HasFilter("\"GastoId\" IS NOT NULL AND \"Estado\" = 'Emitida'");

            // N° de Control del documento fiscal: único por empresa para impedir que un
            // cajero reutilice por error un control preimpreso ya asentado (Art. 76 RLIVA /
            // Art. 102 COT). Índice parcial: los documentos sin control (null) no compiten.
            modelBuilder.Entity<Venta>()
                .HasIndex(v => new { v.EmpresaId, v.NumeroControl })
                .IsUnique()
                .HasFilter("\"NumeroControl\" IS NOT NULL");

            modelBuilder.Entity<Venta>()
                .HasIndex(v => new { v.EmpresaId, v.TipoDocumento, v.NumeroFactura })
                .IsUnique()
                .HasFilter("\"Origen\" = 'POS' AND \"NumeroFactura\" IS NOT NULL AND TRIM(\"NumeroFactura\") <> '' AND UPPER(TRIM(\"NumeroFactura\")) <> 'S/N'");

            modelBuilder.Entity<Venta>()
                .HasIndex(v => v.FacturaOrigenId);

            modelBuilder.Entity<Venta>()
                .HasOne(v => v.FacturaOrigen)
                .WithMany()
                .HasForeignKey(v => v.FacturaOrigenId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Venta>()
                .HasOne(v => v.NotaRevertida)
                .WithMany()
                .HasForeignKey(v => v.NotaRevertidaId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Venta>()
                .HasIndex(v => v.NotaCreditoReemplazoId);

            modelBuilder.Entity<Venta>()
                .HasOne(v => v.NotaCreditoReemplazo)
                .WithMany()
                .HasForeignKey(v => v.NotaCreditoReemplazoId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<AjusteHonorarioMedico>(entity =>
            {
                entity.HasIndex(a => new { a.EmpresaId, a.MedicoId, a.Estado });
                entity.HasIndex(a => new { a.EmpresaId, a.NotaAjusteId });
                entity.HasOne(a => a.Medico)
                    .WithMany()
                    .HasForeignKey(a => a.MedicoId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<CajaSesion>()
                .HasIndex(c => new { c.EmpresaId, c.Usuario, c.IsAbierta })
                .IsUnique()
                .HasFilter("\"IsAbierta\" = TRUE");

            modelBuilder.Entity<Venta>()
                .HasIndex(v => v.CajaSesionId);

            modelBuilder.Entity<Venta>()
                .HasOne(v => v.CajaSesion)
                .WithMany()
                .HasForeignKey(v => v.CajaSesionId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<MovimientoCaja>(entity =>
            {
                entity.HasIndex(m => new { m.EmpresaId, m.EstadoLiquidacion, m.MetodoPago });
                entity.HasIndex(m => new { m.OrigenModulo, m.OrigenId });
                entity.HasOne(m => m.CajaSesion)
                    .WithMany()
                    .HasForeignKey(m => m.CajaSesionId)
                    .OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(m => m.CuentaBancariaSugerida)
                    .WithMany()
                    .HasForeignKey(m => m.CuentaBancariaSugeridaId)
                    .OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(m => m.MovimientoBancario)
                    .WithMany()
                    .HasForeignKey(m => m.MovimientoBancarioId)
                    .OnDelete(DeleteBehavior.SetNull);
            });

            // --- FARMACIA: LOTES ---
            modelBuilder.Entity<ProductoLote>(entity =>
            {
                entity.HasIndex(l => new { l.EmpresaId, l.CodigoProd, l.NumeroLote });
                entity.HasOne(l => l.Producto)
                    .WithMany()
                    .HasForeignKey(l => l.CodigoProd)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // --- CXP ABONOS ---
            modelBuilder.Entity<AbonoCXP>(entity =>
            {
                entity.HasIndex(a => new { a.EmpresaId, a.CuentaPorPagarId });
                entity.HasOne(a => a.CuentaPorPagar)
                    .WithMany()
                    .HasForeignKey(a => a.CuentaPorPagarId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // --- LIQUIDACIONES MÉDICOS ---
            modelBuilder.Entity<LiquidacionMedico>(entity =>
            {
                entity.HasIndex(l => new { l.EmpresaId, l.NumeroLiquidacion }).IsUnique();
                entity.HasOne(l => l.Medico)
                    .WithMany()
                    .HasForeignKey(l => l.MedicoId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<LiquidacionMedicoDetalle>(entity =>
            {
                entity.HasOne(d => d.LiquidacionMedico)
                    .WithMany(l => l.Detalles)
                    .HasForeignKey(d => d.LiquidacionMedicoId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(d => d.VentaDetalle)
                    .WithMany()
                    .HasForeignKey(d => d.VentaDetalleId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // --- BANCOS Y CONCILIACIÓN ---
            modelBuilder.Entity<CuentaBancaria>(entity =>
            {
                entity.HasIndex(c => new { c.EmpresaId, c.CuentaContableId }).IsUnique();
                entity.HasOne(c => c.CuentaContable)
                    .WithMany()
                    .HasForeignKey(c => c.CuentaContableId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<MovimientoBancario>(entity =>
            {
                entity.HasIndex(m => new { m.EmpresaId, m.CuentaBancariaId, m.Fecha });
                entity.Property(m => m.TasaDeCambio).HasColumnType("decimal(18, 6)");
                entity.HasOne(m => m.CuentaBancaria)
                    .WithMany()
                    .HasForeignKey(m => m.CuentaBancariaId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ExtractoBancarioLinea>(entity =>
            {
                entity.HasIndex(e => new { e.EmpresaId, e.CuentaBancariaId, e.Fecha });
                entity.HasOne(e => e.CuentaBancaria)
                    .WithMany()
                    .HasForeignKey(e => e.CuentaBancariaId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ConciliacionBancaria>(entity =>
            {
                entity.HasIndex(c => new { c.EmpresaId, c.CuentaBancariaId, c.FechaCorte });
                entity.HasOne(c => c.CuentaBancaria)
                    .WithMany()
                    .HasForeignKey(c => c.CuentaBancariaId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ConciliacionDetalle>(entity =>
            {
                entity.HasOne(d => d.ConciliacionBancaria)
                    .WithMany(c => c.Detalles)
                    .HasForeignKey(d => d.ConciliacionBancariaId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(d => d.MovimientoBancario)
                    .WithMany()
                    .HasForeignKey(d => d.MovimientoBancarioId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(d => d.ExtractoBancarioLinea)
                    .WithMany()
                    .HasForeignKey(d => d.ExtractoBancarioLineaId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // --- CESIÓN DE CARTERA / CASHEA FACTORING ---
            modelBuilder.Entity<CasheaConfigEmpresa>(entity =>
            {
                entity.HasIndex(c => c.EmpresaId).IsUnique();
            });

            modelBuilder.Entity<PlanCashea>(entity =>
            {
                entity.HasIndex(p => new { p.EmpresaId, p.Activo });
            });

            modelBuilder.Entity<OrdenCashea>(entity =>
            {
                entity.HasIndex(o => new { o.EmpresaId, o.Estado, o.FechaEmision });
                entity.HasIndex(o => new { o.EmpresaId, o.NumeroOrdenCashea });
                entity.HasOne(o => o.Venta)
                    .WithMany()
                    .HasForeignKey(o => o.VentaId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<LoteLiquidacionCashea>(entity =>
            {
                entity.HasIndex(l => new { l.EmpresaId, l.NumeroLote }).IsUnique();
            });

            modelBuilder.Entity<LoteCasheaDetalle>(entity =>
            {
                entity.HasOne(d => d.Lote)
                    .WithMany(l => l.Detalles)
                    .HasForeignKey(d => d.LoteLiquidacionCasheaId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<CasheaLoteDiferencia>(entity =>
            {
                entity.HasIndex(d => d.CasheaLoteId);
                entity.HasOne(d => d.Lote)
                    .WithMany(l => l.Diferencias)
                    .HasForeignKey(d => d.CasheaLoteId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // --- TESORERÍA CLÍNICA: ANTICIPOS DE PACIENTES ---
            modelBuilder.Entity<AnticipoPaciente>(entity =>
            {
                entity.HasIndex(a => new { a.EmpresaId, a.PacienteId, a.Estado });
                entity.HasIndex(a => new { a.EmpresaId, a.Fecha });
                entity.HasOne(a => a.Paciente)
                    .WithMany()
                    .HasForeignKey(a => a.PacienteId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(a => a.CuentaBancaria)
                    .WithMany()
                    .HasForeignKey(a => a.CuentaBancariaId)
                    .OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(a => a.CajaSesion)
                    .WithMany()
                    .HasForeignKey(a => a.CajaSesionId)
                    .OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(a => a.LoteCasheaOrigen)
                    .WithMany()
                    .HasForeignKey(a => a.LoteCasheaOrigenId)
                    .OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<VentaAnticipoAplicado>(entity =>
            {
                entity.HasIndex(va => new { va.EmpresaId, va.VentaId });
                entity.HasIndex(va => new { va.EmpresaId, va.AnticipoPacienteId });
                entity.HasOne(va => va.Venta)
                    .WithMany()
                    .HasForeignKey(va => va.VentaId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(va => va.AnticipoPaciente)
                    .WithMany()
                    .HasForeignKey(va => va.AnticipoPacienteId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // --- FISCAL (LIBRO DE VENTAS): RETENCIONES DE IVA RECIBIDAS DE CLIENTES ---
            modelBuilder.Entity<RetencionIvaRecibida>(entity =>
            {
                entity.HasIndex(r => new { r.EmpresaId, r.FechaRecepcion, r.Estado });
                entity.HasIndex(r => new { r.EmpresaId, r.NumeroComprobante })
                    .IsUnique()
                    .HasFilter("\"Estado\" = 'Vigente'");
                entity.HasOne(r => r.Cliente)
                    .WithMany()
                    .HasForeignKey(r => r.ClienteId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<RetencionIvaRecibidaDetalle>(entity =>
            {
                entity.HasIndex(d => d.VentaId);
                entity.HasOne(d => d.Retencion)
                    .WithMany(r => r.Detalles)
                    .HasForeignKey(d => d.RetencionIvaRecibidaId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(d => d.Venta)
                    .WithMany()
                    .HasForeignKey(d => d.VentaId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<TasaBcvConsultaCache>(entity =>
            {
                entity.HasIndex(c => new { c.FechaTrabajoVen, c.FechaConsultaUtc });
            });

            modelBuilder.Entity<ConfirmacionTasaDiaria>(entity =>
            {
                entity.HasIndex(c => new { c.EmpresaId, c.FechaTrabajo }).IsUnique();
                entity.HasOne(c => c.Empresa)
                    .WithMany()
                    .HasForeignKey(c => c.EmpresaId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Cliente>(entity =>
            {
                entity.Property(c => c.Pais).HasDefaultValue("VE");
            });

            modelBuilder.Entity<ConfiguracionImprentaDigital>(entity =>
            {
                entity.HasIndex(c => c.EmpresaId).IsUnique();
                entity.HasOne(c => c.Empresa)
                    .WithOne()
                    .HasForeignKey<ConfiguracionImprentaDigital>(c => c.EmpresaId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<DocumentoDigitalLog>(entity =>
            {
                entity.HasIndex(d => new { d.EmpresaId, d.VentaId });
                entity.HasIndex(d => new { d.EmpresaId, d.TransaccionId });
                entity.HasIndex(d => new { d.EstadoTimbrado, d.ProximoReintentoUtc });
                entity.HasOne(d => d.Venta)
                    .WithMany()
                    .HasForeignKey(d => d.VentaId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ReporteZFiscal>(entity =>
            {
                entity.HasIndex(r => new { r.EmpresaId, r.SerialMaquinaFiscal, r.NumeroZ }).IsUnique();
            });

            modelBuilder.Entity<EstacionCaja>(entity =>
            {
                entity.HasIndex(e => new { e.EmpresaId, e.CodigoEstacion }).IsUnique();
            });

            // 3. CONFIGURACIÓN DE RELACIONES Y SEEDING (Omitido para brevedad, mantener igual)
            // ... (Tus relaciones y DataSeed de Usuario, Empresa, etc.)
        }
    }
}
