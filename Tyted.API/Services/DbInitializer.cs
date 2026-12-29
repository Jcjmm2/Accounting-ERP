using Microsoft.EntityFrameworkCore;
using Tyted.API.Models;
using Tyted.API.Data;
using BCrypt.Net;

namespace Tyted.API.Services
{
    public static class DbInitializer
    {
        // -----------------------------------------------------------------------
        // APLICACIÓN DE MIGRACIONES (EF Core / PostgreSQL)
        //
        // Migrate() aplica en orden las migraciones pendientes y registra cada
        // una en __EFMigrationsHistory. En una BD nueva crea el esquema completo;
        // en una BD al día no hace nada. El bootstrap manual del historial legacy
        // (BDs creadas con EnsureCreated en SQL Server) se eliminó junto con el
        // cambio de proveedor: contra PostgreSQL se arranca siempre desde el
        // esquema generado por las migraciones.
        // -----------------------------------------------------------------------

        public static void Initialize(TytedContext context, bool seedDevelopmentDefaults = false)
        {
            AplicarMigraciones(context);
            SembrarDatosIniciales(context, seedDevelopmentDefaults);
        }

        /// <summary>
        /// SEMILLA IDEMPOTENTE DE LA BASE DE DATOS (ejecutada tras aplicar las
        /// migraciones). Crea el catálogo base, la EMPRESA MODELO «Inversiones
        /// Tyted, C.A.» con su plan de cuentas, su ejercicio fiscal abierto del
        /// año actual, los ajustes globales y (opcional) el admin inicial.
        /// Todos los pasos son idempotentes: reiniciar el servicio no duplica
        /// datos. Es lo que hace que una BD NUEVA en el servidor arranque lista
        /// para operar (v1 en Hetzner/Coolify). Expuesto como método público
        /// para poder probarlo sin ejecutar migraciones (tests con InMemory).
        /// </summary>
        public static void SembrarDatosIniciales(TytedContext context, bool seedDevelopmentDefaults = false)
        {

            // 1. Tasas de IVA (Configuración Venezuela)
            if (!context.TasasIVA.Any())
            {
                context.TasasIVA.AddRange(
                    new TasaIVA { Nombre = "Exento", Porcentaje = 0m },
                    new TasaIVA { Nombre = "General (16%)", Porcentaje = 16m },
                    new TasaIVA { Nombre = "Reducida (8%)", Porcentaje = 8m }
                );
            }

            // 2. Unidades de Medida (incluye código UNECE Rec 20 por defecto)
            if (!context.UnidadesMedida.Any())
            {
                context.UnidadesMedida.AddRange(
                    new UnidadMedida { NombreUnidad = "UNIDAD", CodigoUnece = "NIU" },
                    new UnidadMedida { NombreUnidad = "BULTO", CodigoUnece = "PK" },
                    new UnidadMedida { NombreUnidad = "KILO", CodigoUnece = "KGM" }
                );
            }
            else
            {
                var sinUnece = context.UnidadesMedida.Where(u => string.IsNullOrEmpty(u.CodigoUnece)).ToList();
                if (sinUnece.Count > 0)
                {
                    foreach (var u in sinUnece)
                        u.CodigoUnece = Helpers.CatalogoTfhkaHelper.ResolverCodigoUnece(null, u.NombreUnidad, false);
                    context.SaveChanges();
                }
            }

            // 3. Empresa (Datos por defecto para el encabezado de reportes)
            if (!context.Empresa.Any())
            {
                context.Empresa.Add(new Empresa
                {
                    RazonSocial = "Inversiones Tyted, C.A.",
                    RIF = "J-12345678-9",
                    Direccion = "Ciudad Bolívar, Estado Bolívar",
                    TipoContribuyente = "Contribuyente Especial",
                    TipoPerfil = "CONTABLE"
                });
            }

            // 4. Plan base de cuentas contables (estructura VEN-NIF)
            if (!context.CuentasContables.Any())
            {
                var empresa = context.Empresa.FirstOrDefault();
                var empresaId = empresa?.Id ?? 1;

                var cuentas = new List<CuentaContable>
                {
                    new() { EmpresaId = empresaId, CodigoCuenta = "1", NombreCuenta = "ACTIVO", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = false, Nivel = 1, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "1.1", NombreCuenta = "CORRIENTE", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = false, Nivel = 2, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "1.1.1", NombreCuenta = "CAJA", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = false, Nivel = 3, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "1.1.1.1", NombreCuenta = "Cajas de operación", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja General", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, AceptaTerceros = true, AceptaCentroCosto = true, Activa = true },

                    new() { EmpresaId = empresaId, CodigoCuenta = "2", NombreCuenta = "PASIVO", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = false, Nivel = 1, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "2.1", NombreCuenta = "CORRIENTE", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = false, Nivel = 2, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "2.1.1", NombreCuenta = "CUENTAS POR PAGAR", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = false, Nivel = 3, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "2.1.1.1", NombreCuenta = "Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, AceptaTerceros = true, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "2.1.1.1.01", NombreCuenta = "Proveedores nacionales", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, AceptaTerceros = true, AceptaCentroCosto = false, Activa = true },

                    new() { EmpresaId = empresaId, CodigoCuenta = "3", NombreCuenta = "PATRIMONIO", TipoCuenta = "Patrimonio", Naturaleza = "C", EsMovimiento = false, Nivel = 1, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "3.1", NombreCuenta = "CAPITAL", TipoCuenta = "Patrimonio", Naturaleza = "C", EsMovimiento = false, Nivel = 2, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "3.1.1", NombreCuenta = "Capital social", TipoCuenta = "Patrimonio", Naturaleza = "C", EsMovimiento = true, Nivel = 3, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },

                    new() { EmpresaId = empresaId, CodigoCuenta = "4", NombreCuenta = "INGRESOS", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = false, Nivel = 1, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "4.1", NombreCuenta = "INGRESOS OPERACIONALES", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = false, Nivel = 2, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "4.1.1", NombreCuenta = "Servicios", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, AceptaTerceros = true, AceptaCentroCosto = true, Activa = true },

                    new() { EmpresaId = empresaId, CodigoCuenta = "5", NombreCuenta = "COSTOS Y GASTOS", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = false, Nivel = 1, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "5.1", NombreCuenta = "GASTOS", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = false, Nivel = 2, AceptaTerceros = false, AceptaCentroCosto = false, Activa = true },
                    new() { EmpresaId = empresaId, CodigoCuenta = "5.1.1", NombreCuenta = "Gastos operativos", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 3, AceptaTerceros = true, AceptaCentroCosto = true, Activa = true }
                };

                context.CuentasContables.AddRange(cuentas);
                context.SaveChanges();

                var mapa = context.CuentasContables
                    .Where(c => c.EmpresaId == empresaId)
                    .ToDictionary(c => c.CodigoCuenta, c => c);

                foreach (var cuenta in context.CuentasContables.Where(c => c.EmpresaId == empresaId).ToList())
                {
                    var codigoPadre = cuenta.CodigoCuenta.Contains('.')
                        ? cuenta.CodigoCuenta[..cuenta.CodigoCuenta.LastIndexOf('.')]
                        : null;

                    if (!string.IsNullOrWhiteSpace(codigoPadre) && mapa.ContainsKey(codigoPadre))
                    {
                        cuenta.PadreCuentaId = mapa[codigoPadre].Id;
                    }
                }

                context.SaveChanges();
            }

            // 4b. AJUSTES GLOBALES (idempotente). La clave EmpresaModeloId marca la
            //     empresa plantilla del sistema («Inversiones Tyted, C.A.», RIF de
            //     fábrica): se usa para asignarla por defecto a los usuarios nuevos
            //     (registro por API o UI) y viaja al servidor con la BD nueva.
            //     ModoImpresionFactura es el ajuste base de impresión de facturas
            //     (la UI de ajustes sólo permite ACTUALIZAR filas existentes, hay
            //     que sembrarlas).
            var empresaModelo = context.Empresa.FirstOrDefault(e => e.RIF == "J-12345678-9")
                ?? context.Empresa.OrderBy(e => e.Id).FirstOrDefault();
            if (empresaModelo != null && !context.EmpresaConfigs.Any(c => c.EmpresaId == null && c.Clave == "EmpresaModeloId"))
            {
                context.EmpresaConfigs.Add(new EmpresaConfig
                {
                    Clave = "EmpresaModeloId",
                    Valor = empresaModelo.Id.ToString(),
                    Descripcion = "Empresa modelo/plantilla: se asigna por defecto a los usuarios nuevos."
                });
            }
            if (!context.EmpresaConfigs.Any(c => c.EmpresaId == null && c.Clave == "ModoImpresionFactura"))
            {
                context.EmpresaConfigs.Add(new EmpresaConfig
                {
                    Clave = "ModoImpresionFactura",
                    Valor = "AMBAS",
                    Descripcion = "Modo de impresión de factura: AMBAS, SOLO_BASE (USD) o SOLO_EXT (Bs.)."
                });
            }
            context.SaveChanges();

            // 5. PERIODO FISCAL DE LA EMPRESA MODELO: ejercicio ABIERTO del año
            //    actual (la v1 arranca en 2026; el usuario creará los históricos
            //    que necesite desde la UI). Si la empresa modelo ya tiene periodos
            //    (p. ej. BD de desarrollo) no se toca nada.
            if (empresaModelo != null && !context.PeriodosContables.Any(p => p.EmpresaId == empresaModelo.Id))
            {
                var anioModelo = DateTime.Now.Year;
                context.PeriodosContables.Add(new PeriodoContable
                {
                    EmpresaId = empresaModelo.Id,
                    Anio = anioModelo,
                    TipoPeriodo = "Anual",
                    Nombre = $"Ejercicio Fiscal {anioModelo}",
                    FechaInicio = new DateTime(anioModelo, 1, 1),
                    FechaFin = new DateTime(anioModelo, 12, 31, 23, 59, 59),
                    Estado = "Abierto",
                    Cerrado = false
                });
                context.SaveChanges();
            }

            // 6. Usuario Admin inicial. En DESARROLLO: exige además el flag de
            // To avoid committing secrets, the admin seed password must be provided
            // via the environment variable `ADMIN_SEED_PASSWORD` when `seedDevelopmentDefaults` is true.
            var adminSeedPermitido = seedDevelopmentDefaults
                || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ADMIN_SEED_PASSWORD"));
            if (adminSeedPermitido && !context.Usuarios.Any())
            {
                var adminPassword = Environment.GetEnvironmentVariable("ADMIN_SEED_PASSWORD");
                if (!string.IsNullOrWhiteSpace(adminPassword))
                {
                    context.Usuarios.Add(new Usuario
                    {
                        Username = "admin",
                        PasswordHash = BCrypt.Net.BCrypt.HashPassword(adminPassword),
                        NombreCompleto = "Administrador del Sistema",
                        Rol = "AdministradorSistema",
                        Activo = true
                    });
                }
                // If no ADMIN_SEED_PASSWORD is provided, do not create a default admin user.
            }

            AsegurarCuentasRetenciones(context);
            AsegurarCuentaInventario(context);
            AsegurarCuentaHonorariosMedicos(context);
            AsegurarCuentasTesoreria(context);
            AsegurarCuentaDevolucionesVentas(context);
            // 6. CONCEPTOS DE OPERACIÓN por empresa (puente UI ↔ plan de cuentas):
            //    gastos, ingresos y compras fiscales se contabilizan contra la
            //    cuenta asociada al concepto seleccionado (semilla idempotente).
            SembrarConceptosOperacionales(context);

            context.SaveChanges();
        }

        // -------------------------------------------------------------------------
        // APLICACIÓN DE MIGRACIONES
        // -------------------------------------------------------------------------
        private static void AplicarMigraciones(TytedContext context)
        {
            // Aplica las migraciones pendientes (crea la BD si no existe) y las
            // registra en __EFMigrationsHistory. Idempotente: en una BD al día
            // no ejecuta nada.
            try
            {
                context.Database.Migrate();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[DbInitializer] Advertencia en context.Database.Migrate(): {ex.Message} | Inner: {ex.InnerException?.Message}");
            }

            if (context.Database.IsNpgsql())
            {
                AsegurarEsquemaCriticoPostgres(context);
            }
        }

        private static void AsegurarEsquemaCriticoPostgres(TytedContext context)
        {
            const string ddl = """
                ALTER TABLE "PlanesCashea" ADD COLUMN IF NOT EXISTS "ComisionSobreVentaTotal" boolean NOT NULL DEFAULT TRUE;
                ALTER TABLE "CasheaConfigsEmpresa" ADD COLUMN IF NOT EXISTS "RegistrarDiferencialTerceros" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "LotesLiquidacionCashea" ADD COLUMN IF NOT EXISTS "MontoFinanciadoADesembolsarUSD" numeric(18,4) NOT NULL DEFAULT 0;
                ALTER TABLE "LotesLiquidacionCashea" ADD COLUMN IF NOT EXISTS "TieneIncidenciaExcedente" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "LotesLiquidacionCashea" ADD COLUMN IF NOT EXISTS "MontoExcedenteClienteUSD" numeric(18,2) NOT NULL DEFAULT 0;
                ALTER TABLE "LotesLiquidacionCashea" ADD COLUMN IF NOT EXISTS "MontoExcedenteClienteBs" numeric(18,2) NOT NULL DEFAULT 0;
                ALTER TABLE "LotesLiquidacionCashea" ADD COLUMN IF NOT EXISTS "DestinoExcedenteCliente" character varying(30) NULL;
                ALTER TABLE "LotesLiquidacionCashea" ADD COLUMN IF NOT EXISTS "MotivoExcedenteCliente" character varying(500) NULL;
                ALTER TABLE "LotesLiquidacionCashea" ADD COLUMN IF NOT EXISTS "SupervisorAutorizadorExcedente" character varying(100) NULL;
                ALTER TABLE "LotesLiquidacionCashea" ADD COLUMN IF NOT EXISTS "AnticipoPacienteGeneradoId" integer NULL;
                ALTER TABLE "AnticiposPacientes" ADD COLUMN IF NOT EXISTS "LoteCasheaOrigenId" integer NULL;
                CREATE INDEX IF NOT EXISTS "IX_AnticiposPacientes_LoteCasheaOrigenId" ON "AnticiposPacientes" ("LoteCasheaOrigenId");
                ALTER TABLE "Ventas" ADD COLUMN IF NOT EXISTS "NotaCreditoReemplazoId" integer NULL;
                ALTER TABLE "Ventas" ADD COLUMN IF NOT EXISTS "UsaTasaHistoricaOrigen" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "Ventas" ADD COLUMN IF NOT EXISTS "SupervisorAutorizadorTasa" character varying(100) NULL;
                CREATE INDEX IF NOT EXISTS "IX_Ventas_NotaCreditoReemplazoId" ON "Ventas" ("NotaCreditoReemplazoId");
                DO $$ BEGIN
                    ALTER TABLE "Ventas" ALTER COLUMN "DestinoExcedenteNC" TYPE character varying(40);
                EXCEPTION WHEN others THEN NULL;
                END $$;
                DO $$ BEGIN
                    ALTER TABLE "AjustesHonorariosMedicos" ALTER COLUMN "Estado" TYPE character varying(30);
                EXCEPTION WHEN others THEN NULL;
                END $$;
                ALTER TABLE "AbonosCXC" ADD COLUMN IF NOT EXISTS "EmpresaId" integer NULL;
                ALTER TABLE "AbonosCXC" ADD COLUMN IF NOT EXISTS "TasaDeCambio" numeric(18,4) NULL;
                ALTER TABLE "AbonosCXC" ADD COLUMN IF NOT EXISTS "MontoAbonadoBs" numeric(18,4) NULL;
                ALTER TABLE "AbonosCXC" ADD COLUMN IF NOT EXISTS "CuentaContableId" integer NULL;
                ALTER TABLE "AbonosCXC" ADD COLUMN IF NOT EXISTS "Usuario" character varying(100) NULL;
                ALTER TABLE "AbonosCXC" ADD COLUMN IF NOT EXISTS "AsientoContableId" integer NULL;
                ALTER TABLE "RetencionesIvaRecibidas" ADD COLUMN IF NOT EXISTS "SincronizadoImprentaDigital" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "RetencionesIvaRecibidas" ADD COLUMN IF NOT EXISTS "EstadoImprentaDigital" character varying(30) NULL;
                ALTER TABLE "RetencionesIvaRecibidas" ADD COLUMN IF NOT EXISTS "MensajeImprentaDigital" character varying(500) NULL;
                ALTER TABLE "RetencionesIvaRecibidas" ADD COLUMN IF NOT EXISTS "FechaSincronizacionDigitalUtc" timestamp without time zone NULL;
                ALTER TABLE "RetencionesIvaEmitidas" ADD COLUMN IF NOT EXISTS "GastoId" integer NULL;
                ALTER TABLE "RetencionesIvaEmitidas" ADD COLUMN IF NOT EXISTS "AsientoReversoId" integer NULL;
                ALTER TABLE "RetencionesIvaEmitidas" ADD COLUMN IF NOT EXISTS "FechaAnulacion" timestamp without time zone NULL;
                ALTER TABLE "RetencionesIvaEmitidas" ADD COLUMN IF NOT EXISTS "MotivoAnulacion" character varying(300) NULL;
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_RetencionesIvaEmitidas_GastoId" ON "RetencionesIvaEmitidas" ("GastoId") WHERE "GastoId" IS NOT NULL AND "Estado" = 'Emitida';
                DO $$ BEGIN
                    ALTER TABLE "CuentasPorPagar" ALTER COLUMN "CompraId" DROP NOT NULL;
                EXCEPTION WHEN others THEN NULL;
                END $$;
                ALTER TABLE "CuentasPorPagar" ADD COLUMN IF NOT EXISTS "GastoId" integer NULL;
                ALTER TABLE "CuentasPorPagar" ADD COLUMN IF NOT EXISTS "MontoBrutoFacturaUSD" numeric(18,4) NOT NULL DEFAULT 0;
                ALTER TABLE "CuentasPorPagar" ADD COLUMN IF NOT EXISTS "MontoRetencionIvaUSD" numeric(18,4) NOT NULL DEFAULT 0;
                ALTER TABLE "CuentasPorPagar" ADD COLUMN IF NOT EXISTS "MontoRetencionIslrUSD" numeric(18,4) NOT NULL DEFAULT 0;
                CREATE INDEX IF NOT EXISTS "IX_CuentasPorPagar_GastoId" ON "CuentasPorPagar" ("GastoId");
                ALTER TABLE "Gastos" ADD COLUMN IF NOT EXISTS "PorcentajeRetencionIva" numeric(18,4) NOT NULL DEFAULT 0;
                ALTER TABLE "Gastos" ADD COLUMN IF NOT EXISTS "EsCredito" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "Gastos" ADD COLUMN IF NOT EXISTS "FechaVencimiento" timestamp without time zone NULL;
                ALTER TABLE "Gastos" ADD COLUMN IF NOT EXISTS "CuentaCajaBancoId" integer NULL;
                ALTER TABLE "Gastos" ADD COLUMN IF NOT EXISTS "CuentaBancariaId" integer NULL;
                ALTER TABLE "Gastos" ADD COLUMN IF NOT EXISTS "ReferenciaPago" character varying(100) NULL;
                ALTER TABLE "Gastos" ADD COLUMN IF NOT EXISTS "AsientoPagoId" integer NULL;
                ALTER TABLE "Gastos" ADD COLUMN IF NOT EXISTS "FechaPago" timestamp without time zone NULL;
                ALTER TABLE "Proveedores" ADD COLUMN IF NOT EXISTS "CondicionIva" character varying(20) NOT NULL DEFAULT 'Ordinario';
                ALTER TABLE "Proveedores" ADD COLUMN IF NOT EXISTS "PorcentajeRetencionIvaHabitual" integer NULL;
                ALTER TABLE "Proveedores" ADD COLUMN IF NOT EXISTS "ConceptoIslrSugeridoId" integer NULL;
                ALTER TABLE "Proveedores" ADD COLUMN IF NOT EXISTS "CuentaContableCxpId" integer NULL;
                ALTER TABLE "Proveedores" ADD COLUMN IF NOT EXISTS "DiasCredito" integer NOT NULL DEFAULT 15;
                ALTER TABLE "Proveedores" ADD COLUMN IF NOT EXISTS "Activo" boolean NOT NULL DEFAULT TRUE;
                ALTER TABLE "Proveedores" ADD COLUMN IF NOT EXISTS "EsExentoIslr" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "Proveedores" ADD COLUMN IF NOT EXISTS "EsRadioemisora" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "MomentoRetencionIslrDefecto" character varying(25) NOT NULL DEFAULT 'ABONO_EN_CUENTA';
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "IncluirFechaOperacionXml" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "Medicos" ADD COLUMN IF NOT EXISTS "TipoPersonaISLR" character varying(10) NOT NULL DEFAULT 'PNR';
                ALTER TABLE "Medicos" ADD COLUMN IF NOT EXISTS "EsExentoIslr" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "Medicos" ADD COLUMN IF NOT EXISTS "ConceptoIslrSugeridoId" integer NULL;
                ALTER TABLE "Productos" ADD COLUMN IF NOT EXISTS "SujetoRetencionIslr" boolean NULL;
                ALTER TABLE "LiquidacionesMedicos" ADD COLUMN IF NOT EXISTS "NumeroFacturaMedico" character varying(50) NULL;
                ALTER TABLE "LiquidacionesMedicos" ADD COLUMN IF NOT EXISTS "NumeroControlMedico" character varying(50) NULL;
                ALTER TABLE "ConceptosOperacionales" ADD COLUMN IF NOT EXISTS "CodigoInterno" character varying(20) NULL;
                ALTER TABLE "ConceptosOperacionales" ADD COLUMN IF NOT EXISTS "PorcentajeBaseImponible" numeric(6,2) NOT NULL DEFAULT 100;
                ALTER TABLE "ConceptosOperacionales" ADD COLUMN IF NOT EXISTS "EsTarifa2" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "ConceptosOperacionales" ADD COLUMN IF NOT EXISTS "FactorSustraendoUt" numeric(10,6) NOT NULL DEFAULT 0;
                ALTER TABLE "ConceptosOperacionales" ADD COLUMN IF NOT EXISTS "PermiteControlNA" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "ConceptosOperacionales" ADD COLUMN IF NOT EXISTS "Activo" boolean NOT NULL DEFAULT TRUE;
                ALTER TABLE "RetencionesIslrEmitidas" ADD COLUMN IF NOT EXISTS "LiquidacionMedicoId" integer NULL;
                ALTER TABLE "RetencionesIslrEmitidas" ADD COLUMN IF NOT EXISTS "PorcentajeBaseImponible" numeric(6,2) NOT NULL DEFAULT 100;
                ALTER TABLE "RetencionesIslrEmitidas" ADD COLUMN IF NOT EXISTS "EsTarifa2" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "RetencionesIslrEmitidas" ADD COLUMN IF NOT EXISTS "UtAplicada" numeric(18,4) NOT NULL DEFAULT 0;
                ALTER TABLE "RetencionesIslrEmitidas" ADD COLUMN IF NOT EXISTS "EstadoDeclaracion" character varying(20) NOT NULL DEFAULT 'PENDIENTE';
                ALTER TABLE "RetencionesIslrEmitidas" ADD COLUMN IF NOT EXISTS "FechaDeclaracion" timestamp without time zone NULL;
                ALTER TABLE "RetencionesIslrEmitidas" ADD COLUMN IF NOT EXISTS "PeriodoEnterado" character varying(6) NULL;
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_RetencionesIslrEmitidas_LiquidacionMedicoId" ON "RetencionesIslrEmitidas" ("LiquidacionMedicoId") WHERE "LiquidacionMedicoId" IS NOT NULL AND "Estado" = 'Emitida';
                CREATE TABLE IF NOT EXISTS "ValoresUnidadTributaria" (
                    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "Valor" numeric(18,4) NOT NULL,
                    "FechaVigenciaDesde" timestamp without time zone NOT NULL,
                    "GacetaOficial" character varying(255) NULL,
                    "Activo" boolean NOT NULL DEFAULT TRUE,
                    "FechaRegistro" timestamp without time zone NOT NULL DEFAULT NOW()
                );
                CREATE INDEX IF NOT EXISTS "IX_ValoresUnidadTributaria_Activo_FechaVigenciaDesde" ON "ValoresUnidadTributaria" ("Activo", "FechaVigenciaDesde");
                CREATE TABLE IF NOT EXISTS "AcumuladosTarifa2Islr" (
                    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "EmpresaId" integer NOT NULL,
                    "AnioFiscal" integer NOT NULL,
                    "RifSujeto" character varying(20) NOT NULL,
                    "BaseAcumuladaUt" numeric(18,6) NOT NULL DEFAULT 0,
                    "ImpuestoAcumuladoUt" numeric(18,6) NOT NULL DEFAULT 0,
                    "BaseAcumuladaBs" numeric(18,2) NOT NULL DEFAULT 0,
                    "RetenidoAcumuladoBs" numeric(18,2) NOT NULL DEFAULT 0,
                    "FechaUltimaActualizacion" timestamp without time zone NOT NULL DEFAULT NOW()
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_AcumuladosTarifa2Islr_EmpresaId_AnioFiscal_RifSujeto" ON "AcumuladosTarifa2Islr" ("EmpresaId", "AnioFiscal", "RifSujeto");
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "UrlAgenteFiscal" character varying(200) NOT NULL DEFAULT 'http://localhost:5180';
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "ApiKeyAgenteFiscal" character varying(200) NULL;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "SerialMaquinaFiscal" character varying(20) NULL;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "PuertoComFiscal" character varying(20) NULL DEFAULT 'COM3';
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "MapaMediosPagoFiscalJson" text NULL;
                ALTER TABLE "Ventas" ADD COLUMN IF NOT EXISTS "SerialMaquinaFiscal" character varying(20) NULL;
                ALTER TABLE "Ventas" ADD COLUMN IF NOT EXISTS "NumeroReporteZ" character varying(10) NULL;
                CREATE TABLE IF NOT EXISTS "ReportesZFiscales" (
                    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "EmpresaId" integer NOT NULL,
                    "SerialMaquinaFiscal" character varying(20) NOT NULL,
                    "NumeroZ" character varying(10) NOT NULL,
                    "FechaReporte" timestamp without time zone NOT NULL,
                    "FacturaDesde" character varying(20) NULL,
                    "FacturaHasta" character varying(20) NULL,
                    "CantidadFacturas" integer NOT NULL DEFAULT 0,
                    "NotaCreditoDesde" character varying(20) NULL,
                    "NotaCreditoHasta" character varying(20) NULL,
                    "TotalExentoBs" numeric(18,2) NOT NULL DEFAULT 0,
                    "Base16Bs" numeric(18,2) NOT NULL DEFAULT 0,
                    "Iva16Bs" numeric(18,2) NOT NULL DEFAULT 0,
                    "Base8Bs" numeric(18,2) NOT NULL DEFAULT 0,
                    "Iva8Bs" numeric(18,2) NOT NULL DEFAULT 0,
                    "Base31Bs" numeric(18,2) NOT NULL DEFAULT 0,
                    "Iva31Bs" numeric(18,2) NOT NULL DEFAULT 0,
                    "TotalIgtfBs" numeric(18,2) NOT NULL DEFAULT 0,
                    "TotalVentasDiariasBs" numeric(18,2) NOT NULL DEFAULT 0,
                    "TotalErpBs" numeric(18,2) NOT NULL DEFAULT 0,
                    "DiferenciaBs" numeric(18,2) NOT NULL DEFAULT 0,
                    "UsuarioId" integer NOT NULL DEFAULT 1,
                    "FechaRegistroUtc" timestamp without time zone NOT NULL DEFAULT NOW()
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_ReportesZFiscales_EmpresaId_SerialMaquinaFiscal_NumeroZ" ON "ReportesZFiscales" ("EmpresaId", "SerialMaquinaFiscal", "NumeroZ");
                CREATE TABLE IF NOT EXISTS "EstacionesCaja" (
                    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "EmpresaId" integer NOT NULL,
                    "CodigoEstacion" character varying(40) NOT NULL,
                    "Nombre" character varying(120) NOT NULL,
                    "TipoEstacion" character varying(20) NOT NULL DEFAULT 'CAJA_FISCAL',
                    "UrlAgenteFiscal" character varying(200) NOT NULL DEFAULT 'http://localhost:5180',
                    "ApiKeyAgente" character varying(200) NOT NULL DEFAULT '',
                    "PuertoComDetectado" character varying(20) NULL,
                    "SerialMaquinaFiscal" character varying(30) NULL,
                    "Activa" boolean NOT NULL DEFAULT TRUE,
                    "UltimaVerificacionUtc" timestamp without time zone NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_EstacionesCaja_EmpresaId_CodigoEstacion" ON "EstacionesCaja" ("EmpresaId", "CodigoEstacion");
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "HabilitarModuloLicores" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "NumeroLicenciaLicores" character varying(50) NULL;
                ALTER TABLE "Productos" ADD COLUMN IF NOT EXISTS "DescripcionCorta" character varying(36) NULL;
                ALTER TABLE "Productos" ADD COLUMN IF NOT EXISTS "CapacidadLitros" numeric(10,4) NULL;
                ALTER TABLE "Productos" ADD COLUMN IF NOT EXISTS "UnidadCapacidad" character varying(10) NULL;
                ALTER TABLE "Productos" ADD COLUMN IF NOT EXISTS "GradosAlcohol" numeric(5,2) NULL;
                ALTER TABLE "Productos" ADD COLUMN IF NOT EXISTS "OrigenEspecie" character varying(15) NULL;
                ALTER TABLE "Ventas" ADD COLUMN IF NOT EXISTS "EsDocumentoFiscal" boolean NOT NULL DEFAULT TRUE;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "PermitirFacturarSinStock" boolean NOT NULL DEFAULT FALSE;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "MargenPrecio1Defecto" numeric(6,2) NULL;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "MargenPrecio2Defecto" numeric(6,2) NULL;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "MargenPrecio3Defecto" numeric(6,2) NULL;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "MetodoCalculoMargen" character varying(20) NOT NULL DEFAULT 'SOBRE_COSTO';
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "MetodosPagoConfigJson" text NULL;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "MetodoPagoDefecto" character varying(40) NULL;
                ALTER TABLE "Empresa" ADD COLUMN IF NOT EXISTS "FormatoPapelNoFiscal" character varying(15) NOT NULL DEFAULT '80MM';
                ALTER TABLE "VentasDetalle" ADD COLUMN IF NOT EXISTS "NivelPrecio" character varying(10) NULL;
                ALTER TABLE "VentasDetalle" ADD COLUMN IF NOT EXISTS "AutorizadoPorPrecio" character varying(100) NULL;
                """;
            context.Database.ExecuteSqlRaw(ddl);
        }

        // -------------------------------------------------------------------------
        // CUENTAS BASE DE RETENCIONES (idempotente por empresa)
        // -------------------------------------------------------------------------
        /// <summary>
        /// Completa el plan de cada empresa que ya tenga cuentas, si faltan, con
        /// las cuentas que usan los
        /// asientos de RETENCIONES y PAGOS: «Proveedores» (2.1.1.01, apuntada por
        /// el mapping PROVEEDORES), «ISLR retenido por pagar» (2.1.1.02),
        /// «Impuestos por pagar» (2.1.5) e «IVA Retenido por Entregar»
        /// (2.1.5.01, clave SISTEMA IVA_RETENCION). Sin ellas el motor responde
        /// «plan de cuentas incompleto» y las retenciones no se contabilizarían.
        /// </summary>
        private static void AsegurarCuentasRetenciones(TytedContext context)
        {
            var cuentasBase = new (string Codigo, string Nombre, int Nivel)[]
            {
                ("2.1.1.01", "Proveedores", 5),
                ("2.1.1.02", "ISLR retenido por pagar", 5),
                ("2.1.5", "Impuestos por pagar", 3),
                ("2.1.5.01", "IVA Retenido por Entregar (SENIAT)", 5)
            };

            foreach (var empresaId in context.Empresa.Select(e => e.Id).ToList())
            {
                // Una empresa sin plan debe poder importar el plan completo
                // sin recibir cuentas parciales automáticas al reiniciar la API.
                if (!context.CuentasContables.Any(c => c.EmpresaId == empresaId))
                    continue;

                var creadas = new List<CuentaContable>();
                foreach (var (codigo, nombre, nivel) in cuentasBase)
                {
                    var existe = context.CuentasContables.Any(c =>
                        c.EmpresaId == empresaId && c.CodigoCuenta == codigo);
                    if (existe) continue;

                    creadas.Add(new CuentaContable
                    {
                        EmpresaId = empresaId,
                        CodigoCuenta = codigo,
                        NombreCuenta = nombre,
                        TipoCuenta = "Pasivo",
                        Naturaleza = "C",
                        EsMovimiento = nivel >= 5,
                        Nivel = nivel,
                        Activa = true
                    });
                }

                if (creadas.Count == 0) continue;
                context.CuentasContables.AddRange(creadas);
                context.SaveChanges();

                // Vincula el padre directo (2.1.1 / 2.1.5) cuando exista en el
                // plan de la empresa (incluida la recién creada en este lote).
                var plan = context.CuentasContables
                    .Where(c => c.EmpresaId == empresaId)
                    .ToDictionary(c => c.CodigoCuenta, c => c);
                foreach (var cuenta in creadas)
                {
                    var codigoPadre = cuenta.CodigoCuenta[..cuenta.CodigoCuenta.LastIndexOf('.')];
                    if (plan.TryGetValue(codigoPadre, out var padre) && padre.Id != cuenta.Id)
                        cuenta.PadreCuentaId = padre.Id;
                }
                context.SaveChanges();
            }
        }

        // -------------------------------------------------------------------------
        // CONCEPTOS DE OPERACIÓN (semilla por empresa, idempotente)
        // -------------------------------------------------------------------------
        /// <summary>
        /// Catálogo base de conceptos por empresa (GASTO/VENTA/COMPRA) atado al
        /// plan VEN-NIF. Solo si la empresa aún no tiene conceptos. Si una cuenta
        /// no existe en el plan de la empresa, el motor contable responde con una
        /// advertencia (no bloquea el registro).
        /// </summary>
        // -------------------------------------------------------------------------
        // CUENTA DE INVENTARIO (idempotente por empresa)
        // -------------------------------------------------------------------------
        /// <summary>
        /// Completa el plan de cada empresa que ya tenga cuentas con la cuenta de INVENTARIO
        /// (1.1.2.01, Activo) que usa el asiento de COMPRA DE INSUMO (Debe
        /// Inventario + IVA Credito | Haber Proveedores/Caja).
        /// </summary>
        private static void AsegurarCuentaInventario(TytedContext context)
        {
            foreach (var empresaId in context.Empresa.Select(e => e.Id).ToList())
            {
                if (!context.CuentasContables.Any(c => c.EmpresaId == empresaId))
                    continue;

                if (context.CuentasContables.Any(c => c.EmpresaId == empresaId && c.CodigoCuenta == "1.1.2.01"))
                    continue;

                if (!context.CuentasContables.Any(c => c.EmpresaId == empresaId && c.CodigoCuenta == "1.1.2"))
                {
                    context.CuentasContables.Add(new CuentaContable
                    {
                        EmpresaId = empresaId,
                        CodigoCuenta = "1.1.2",
                        NombreCuenta = "INVENTARIO",
                        TipoCuenta = "Activo",
                        Naturaleza = "D",
                        EsMovimiento = false,
                        Nivel = 4,
                        Activa = true
                    });
                }

                context.CuentasContables.Add(new CuentaContable
                {
                    EmpresaId = empresaId,
                    CodigoCuenta = "1.1.2.01",
                    NombreCuenta = "Inventario de mercancias",
                    TipoCuenta = "Activo",
                    Naturaleza = "D",
                    EsMovimiento = true,
                    Nivel = 5,
                    Activa = true
                });
            }
            context.SaveChanges();

            foreach (var cuenta in context.CuentasContables.Where(c => c.CodigoCuenta == "1.1.2.01").ToList())
            {
                if (cuenta.PadreCuentaId != null) continue;
                var padre = context.CuentasContables
                    .FirstOrDefault(c => c.EmpresaId == cuenta.EmpresaId && c.CodigoCuenta == "1.1.2");
                if (padre != null && padre.Id != cuenta.Id)
                    cuenta.PadreCuentaId = padre.Id;
            }
            context.SaveChanges();
        }

        /// <summary>
        /// Completa el plan de cada empresa que ya tenga cuentas con la cuenta genérica de PASIVO
        /// «Honorarios médicos por pagar» (2.1.1.1.08) para facturación por cuenta de terceros.
        /// </summary>
        public static void AsegurarCuentaHonorariosMedicos(TytedContext context)
        {
            var empresas = context.Empresa
                .Select(e => new { e.Id, e.TipoPerfil })
                .ToList();

            foreach (var emp in empresas)
            {
                var esClinica = string.Equals(emp.TipoPerfil?.Trim(), "ERP_CLINICA", StringComparison.OrdinalIgnoreCase);
                if (!esClinica && !context.CuentasContables.Any(c => c.EmpresaId == emp.Id))
                    continue;

                var cuentaExistente = context.CuentasContables
                    .FirstOrDefault(c => c.EmpresaId == emp.Id && c.CodigoCuenta == "2.1.1.1.08");
                if (cuentaExistente != null)
                {
                    if (esClinica)
                    {
                        cuentaExistente.Activa = true;
                        cuentaExistente.EsMovimiento = true;
                        cuentaExistente.AceptaTerceros = true;
                    }
                    continue;
                }

                if (!context.CuentasContables.Any(c => c.EmpresaId == emp.Id && c.CodigoCuenta == "2.1.1.1"))
                {
                    context.CuentasContables.Add(new CuentaContable
                    {
                        EmpresaId = emp.Id,
                        CodigoCuenta = "2.1.1.1",
                        NombreCuenta = "Cuentas por pagar comerciales y terceros",
                        TipoCuenta = "Pasivo",
                        Naturaleza = "C",
                        EsMovimiento = false,
                        Nivel = 4,
                        Activa = true
                    });
                }

                context.CuentasContables.Add(new CuentaContable
                {
                    EmpresaId = emp.Id,
                    CodigoCuenta = "2.1.1.1.08",
                    NombreCuenta = "Honorarios Médicos por Pagar",
                    TipoCuenta = "Pasivo",
                    Naturaleza = "C",
                    EsMovimiento = true,
                    Nivel = 5,
                    AceptaTerceros = true,
                    Activa = true
                });
            }
            context.SaveChanges();

            foreach (var cuenta in context.CuentasContables.Where(c => c.CodigoCuenta == "2.1.1.1.08").ToList())
            {
                if (cuenta.PadreCuentaId != null) continue;
                var padre = context.CuentasContables
                    .FirstOrDefault(c => c.EmpresaId == cuenta.EmpresaId && c.CodigoCuenta == "2.1.1.1");
                if (padre != null && padre.Id != cuenta.Id)
                    cuenta.PadreCuentaId = padre.Id;
            }
            context.SaveChanges();

            var empresasClinicaSinFlag = context.Empresa
                .Where(e => e.TipoPerfil == "ERP_CLINICA" && !e.HabilitarCashea)
                .ToList();
            if (empresasClinicaSinFlag.Count > 0)
            {
                foreach (var ec in empresasClinicaSinFlag) ec.HabilitarCashea = true;
                context.SaveChanges();
            }

            foreach (var emp in empresas.Where(e => string.Equals(e.TipoPerfil?.Trim(), "ERP_CLINICA", StringComparison.OrdinalIgnoreCase)))
            {
                var ctaHon = context.CuentasContables
                    .FirstOrDefault(c => c.EmpresaId == emp.Id && c.CodigoCuenta == "2.1.1.1.08");

                var yaTieneConceptoVenta = context.ConceptosOperacionales.Any(c =>
                    c.EmpresaId == emp.Id
                    && c.TipoOperacion == "VENTA"
                    && c.CuentaContable == "2.1.1.1.08");
                if (yaTieneConceptoVenta) continue;

                var nombreBase = !string.IsNullOrWhiteSpace(ctaHon?.NombreCuenta)
                    ? ctaHon.NombreCuenta.Trim()
                    : "Honorarios Médicos por Pagar";
                if (context.ConceptosOperacionales.Any(c => c.EmpresaId == emp.Id && c.NombreConcepto == nombreBase))
                    nombreBase = $"{nombreBase} (Art. 10 LIVA)";

                context.ConceptosOperacionales.Add(new ConceptoOperacional
                {
                    EmpresaId = emp.Id,
                    NombreConcepto = nombreBase,
                    TipoOperacion = "VENTA",
                    CuentaContable = "2.1.1.1.08",
                    CuentaContableId = ctaHon?.Id,
                    UsarNombreCuentaContable = true
                });
            }
            context.SaveChanges();
        }

        private static void AsegurarCuentasTesoreria(TytedContext context)
        {
            var cuentasBase = new (string Codigo, string Nombre, string Tipo, string Naturaleza)[]
            {
                ("2.1.4.01", "Anticipos de Pacientes / Clientes", "Pasivo", "C"),
                ("2.1.4.02", "Reembolsos a Pacientes por Pagar", "Pasivo", "C"),
                ("2.1.5.02", "IGTF Percibido por Enterar (3%)", "Pasivo", "C"),
                ("1.1.4.02", "Anticipo ISLR Retenido POS por Compensar", "Activo", "D"),
                ("1.1.5.03", "IVA Retenido por Clientes / Anticipo IVA Retenido", "Activo", "D"),
                ("4.2.1.01", "Ganancia en Diferencial Cambiario", "Ingreso", "C"),
                ("5.2.1.01", "Pérdida en Diferencial Cambiario", "Gasto", "D")
            };

            foreach (var empresaId in context.Empresa.Select(e => e.Id).ToList())
            {
                if (!context.CuentasContables.Any(c => c.EmpresaId == empresaId))
                    continue;

                var creadas = new List<CuentaContable>();
                foreach (var (codigo, nombre, tipo, naturaleza) in cuentasBase)
                {
                    if (context.CuentasContables.Any(c => c.EmpresaId == empresaId && c.CodigoCuenta == codigo))
                        continue;

                    creadas.Add(new CuentaContable
                    {
                        EmpresaId = empresaId,
                        CodigoCuenta = codigo,
                        NombreCuenta = nombre,
                        TipoCuenta = tipo,
                        Naturaleza = naturaleza,
                        EsMovimiento = true,
                        Nivel = 5,
                        Activa = true
                    });
                }

                if (creadas.Count > 0)
                {
                    context.CuentasContables.AddRange(creadas);
                    context.SaveChanges();
                }
            }
        }

        private static void AsegurarCuentaDevolucionesVentas(TytedContext context)
        {
            var empresas = context.Empresa
                .Select(e => new { e.Id, e.TipoPerfil })
                .ToList();

            foreach (var emp in empresas)
            {
                if (!context.CuentasContables.Any(c => c.EmpresaId == emp.Id))
                    continue;

                var existente = context.CuentasContables
                    .FirstOrDefault(c => c.EmpresaId == emp.Id && c.CodigoCuenta == "4.1.9.01");
                if (existente != null)
                {
                    existente.Activa = true;
                    existente.EsMovimiento = true;
                    continue;
                }

                var padre = context.CuentasContables
                    .FirstOrDefault(c => c.EmpresaId == emp.Id && c.CodigoCuenta == "4.1");
                var nombreCuenta = string.Equals(emp.TipoPerfil?.Trim(), "ERP_CLINICA", StringComparison.OrdinalIgnoreCase)
                    ? "Devoluciones y Descuentos en Servicios Clínicos"
                    : "Devoluciones y Descuentos en Ventas";

                context.CuentasContables.Add(new CuentaContable
                {
                    EmpresaId = emp.Id,
                    CodigoCuenta = "4.1.9.01",
                    NombreCuenta = nombreCuenta,
                    TipoCuenta = "Ingreso",
                    Naturaleza = "D",
                    EsMovimiento = true,
                    Nivel = 4,
                    PadreCuentaId = padre?.Id,
                    AceptaTerceros = false,
                    AceptaCentroCosto = true,
                    Activa = true
                });
                context.SaveChanges();
            }
        }

        private static void SembrarConceptosOperacionales(TytedContext context)
        {
            var clavesSistema = new (string Nombre, string Cuenta)[]
            {
                ("CAJA_PRINCIPAL", "1.1.1.1.01"),
                ("CXC_CLIENTES", "1.1.3.01"),
                ("IVA_DEBITO", "1.1.5.01"),
                ("IVA_CREDITO", "1.1.5.02"),
                ("INGRESOS_VENTAS", "4.1.1"),
                ("DEVOLUCIONES_DESCUENTOS_VENTAS", "4.1.9.01"),
                ("DEVOLUCION_CONTADO_CAJA", "1.1.1.1.01"),
                ("REEMBOLSOS_POR_PAGAR", "2.1.4.02"),
                ("DIFERENCIAL_CAMBIARIO_GANANCIA", "4.2.1.01"),
                ("DIFERENCIAL_CAMBIARIO_PERDIDA", "5.2.1.01"),
                ("COMPRAS", "5.1.1"),
                ("INVENTARIO", "1.1.2.01"),
                ("GASTOS", "5.1.2"),
                ("PROVEEDORES", "2.1.1.01"),
                ("IVA_RETENCION", "2.1.5.01"),
                ("ISLR_RETENCION", "2.1.1.02"),
                ("IGTF_POR_PAGAR", "2.1.5.02"),
                ("IVA_RETENIDO_CLIENTES", "1.1.5.03"),
                ("HONORARIOS_MEDICOS_POR_PAGAR", "2.1.1.1.08"),
                ("ANTICIPOS_PACIENTES", "2.1.4.01"),
                ("RETENCION_ISLR_POS", "1.1.4.02"),
                ("COMISIONES_BANCARIAS", "5.1.2")
            };

            var empresas = context.Empresa.Select(e => e.Id).ToList();
            foreach (var empresaId in empresas)
            {
                var cuentasEmpresa = context.CuentasContables
                    .Where(c => c.EmpresaId == empresaId)
                    .ToList();
                var cuentasPorCodigo = cuentasEmpresa
                    .GroupBy(c => c.CodigoCuenta.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                var existentesEmpresa = context.ConceptosOperacionales
                    .Where(c => c.EmpresaId == empresaId)
                    .ToList();
                var nombresEnUso = new HashSet<string>(
                    existentesEmpresa.Select(c => c.NombreConcepto.Trim()),
                    StringComparer.OrdinalIgnoreCase);

                // Asegura claves SISTEMA faltantes y enlaza CuentaContableId si existe la cuenta
                foreach (var (nombre, cuenta) in clavesSistema)
                {
                    cuentasPorCodigo.TryGetValue(cuenta, out var ctaSis);
                    var existeSis = existentesEmpresa.FirstOrDefault(c =>
                        c.TipoOperacion == "SISTEMA" && c.NombreConcepto == nombre);
                    if (existeSis != null)
                    {
                        if (!existeSis.CuentaContableId.HasValue && ctaSis != null)
                            existeSis.CuentaContableId = ctaSis.Id;
                        continue;
                    }

                    var nuevoSis = new ConceptoOperacional
                    {
                        EmpresaId = empresaId,
                        NombreConcepto = nombre,
                        TipoOperacion = "SISTEMA",
                        CuentaContable = cuenta,
                        CuentaContableId = ctaSis?.Id,
                        UsarNombreCuentaContable = true
                    };
                    context.ConceptosOperacionales.Add(nuevoSis);
                    nombresEnUso.Add(nombre);
                }

                // Si la empresa aún no tiene conceptos operativos (VENTA/GASTO/COMPRA),
                // los genera directamente desde sus cuentas reales activas y de movimiento.
                var tieneOperativos = existentesEmpresa.Any(c =>
                    c.TipoOperacion == "VENTA" || c.TipoOperacion == "GASTO" || c.TipoOperacion == "COMPRA");
                if (!tieneOperativos)
                {
                    foreach (var cta in cuentasEmpresa
                        .Where(c => c.Activa && c.EsMovimiento)
                        .OrderBy(c => c.CodigoCuenta))
                    {
                        var cod = (cta.CodigoCuenta ?? string.Empty).Trim();
                        string? tipoOp = null;
                        if (cod.StartsWith("4.1", StringComparison.OrdinalIgnoreCase))
                            tipoOp = "VENTA";
                        else if (cod.StartsWith("5.", StringComparison.OrdinalIgnoreCase)
                            || cod.StartsWith("6.", StringComparison.OrdinalIgnoreCase))
                            tipoOp = "GASTO";

                        if (tipoOp == null) continue;

                        var baseNombre = string.IsNullOrWhiteSpace(cta.NombreCuenta) ? cod : cta.NombreCuenta.Trim();
                        var nombreFinal = nombresEnUso.Contains(baseNombre) ? $"{baseNombre} ({cod})" : baseNombre;
                        nombresEnUso.Add(nombreFinal);

                        context.ConceptosOperacionales.Add(new ConceptoOperacional
                        {
                            EmpresaId = empresaId,
                            NombreConcepto = nombreFinal,
                            TipoOperacion = tipoOp,
                            CuentaContable = cod,
                            CuentaContableId = cta.Id,
                            UsarNombreCuentaContable = true
                        });
                    }
                }
            }

            if (!context.ValoresUnidadTributaria.Any())
            {
                var utCfg = context.EmpresaConfigs
                    .AsNoTracking()
                    .FirstOrDefault(c => c.EmpresaId == null && c.Clave == ConfigService.ClaveUnidadTributaria);
                var utVal = utCfg != null && decimal.TryParse(utCfg.Valor, out var parsedUt) && parsedUt > 0m
                    ? parsedUt
                    : CatalogoIslr.UnidadTributariaDefault;

                context.ValoresUnidadTributaria.Add(new ValorUnidadTributaria
                {
                    Valor = utVal,
                    FechaVigenciaDesde = new DateTime(2024, 1, 1),
                    GacetaOficial = utCfg?.Descripcion ?? "Unidad Tributaria inicial del sistema",
                    Activo = true,
                    FechaRegistro = DateTime.UtcNow
                });
            }

            context.SaveChanges();
        }
    }
}