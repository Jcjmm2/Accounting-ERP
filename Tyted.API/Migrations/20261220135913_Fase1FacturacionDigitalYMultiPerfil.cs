using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class Fase1FacturacionDigitalYMultiPerfil : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EstadoTimbradoDigital",
                table: "Ventas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FechaAsignacionControl",
                table: "Ventas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HoraAsignacionControl",
                table: "Ventas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Serie",
                table: "Ventas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TransaccionIdDigital",
                table: "Ventas",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoUnece",
                table: "UnidadesMedida",
                type: "character varying(5)",
                maxLength: 5,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HabilitarCashea",
                table: "Empresa",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("UPDATE \"Empresa\" SET \"HabilitarCashea\" = TRUE WHERE UPPER(TRIM(\"TipoPerfil\")) = 'ERP_CLINICA';");

            migrationBuilder.Sql("UPDATE \"Clientes\" SET \"Direccion\" = LEFT(\"Direccion\", 255) WHERE \"Direccion\" IS NOT NULL AND LENGTH(\"Direccion\") > 255;");

            migrationBuilder.AlterColumn<string>(
                name: "Direccion",
                table: "Clientes",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Pais",
                table: "Clientes",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true,
                defaultValue: "VE");

            migrationBuilder.Sql("UPDATE \"Clientes\" SET \"Pais\" = 'VE' WHERE \"Pais\" IS NULL;");

            migrationBuilder.CreateTable(
                name: "ConfiguracionesImprentaDigital",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    Proveedor = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Ambiente = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UsuarioApi = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    ClaveApiEncriptada = table.Column<string>(type: "text", nullable: true),
                    TokenJwtCache = table.Column<string>(type: "text", nullable: true),
                    TokenExpiraUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Serie = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Sucursal = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: true),
                    TipoDeVentaDefecto = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    CodigoMonedaFiscal = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    FormatoIdComprador = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ModoTercerosDigital = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: false),
                    NotificarCorreoAuto = table.Column<bool>(type: "boolean", nullable: false),
                    ModoAsignacionControl = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    RangoPreasignadoDesde = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    RangoPreasignadoHasta = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Activa = table.Column<bool>(type: "boolean", nullable: false),
                    UltimaPruebaUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    UltimoEstadoConexion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    UltimaRespuestaMensaje = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConfiguracionesImprentaDigital", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConfiguracionesImprentaDigital_Empresa_EmpresaId",
                        column: x => x.EmpresaId,
                        principalTable: "Empresa",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FriendlyName = table.Column<string>(type: "text", nullable: true),
                    Xml = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DocumentosDigitalesLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    VentaId = table.Column<int>(type: "integer", nullable: false),
                    TipoDocumento = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    TransaccionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EstadoTimbrado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CodigoRespuestaApi = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    MensajeRespuesta = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    NumeroControlAsignado = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    RangoAsignado = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    FechaAsignacionControl = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    HoraAsignacionControl = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    RequestJson = table.Column<string>(type: "text", nullable: true),
                    ResponseJson = table.Column<string>(type: "text", nullable: true),
                    Intentos = table.Column<int>(type: "integer", nullable: false),
                    UltimoIntentoUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ProximoReintentoUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    UrlPdfOficial = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EstadoCorreo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    FechaUltimoCorreoUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    FechaCreacionUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentosDigitalesLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentosDigitalesLogs_Ventas_VentaId",
                        column: x => x.VentaId,
                        principalTable: "Ventas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConfiguracionesImprentaDigital_EmpresaId",
                table: "ConfiguracionesImprentaDigital",
                column: "EmpresaId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentosDigitalesLogs_EmpresaId_TransaccionId",
                table: "DocumentosDigitalesLogs",
                columns: new[] { "EmpresaId", "TransaccionId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentosDigitalesLogs_EmpresaId_VentaId",
                table: "DocumentosDigitalesLogs",
                columns: new[] { "EmpresaId", "VentaId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentosDigitalesLogs_EstadoTimbrado_ProximoReintentoUtc",
                table: "DocumentosDigitalesLogs",
                columns: new[] { "EstadoTimbrado", "ProximoReintentoUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentosDigitalesLogs_VentaId",
                table: "DocumentosDigitalesLogs",
                column: "VentaId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConfiguracionesImprentaDigital");

            migrationBuilder.DropTable(
                name: "DataProtectionKeys");

            migrationBuilder.DropTable(
                name: "DocumentosDigitalesLogs");

            migrationBuilder.DropColumn(
                name: "EstadoTimbradoDigital",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "FechaAsignacionControl",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "HoraAsignacionControl",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "Serie",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "TransaccionIdDigital",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "CodigoUnece",
                table: "UnidadesMedida");

            migrationBuilder.DropColumn(
                name: "HabilitarCashea",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "Pais",
                table: "Clientes");

            migrationBuilder.AlterColumn<string>(
                name: "Direccion",
                table: "Clientes",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(255)",
                oldMaxLength: 255,
                oldNullable: true);
        }
    }
}
