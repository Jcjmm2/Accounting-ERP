using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class CamposClinicosPedidosEspera : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CostoUnitarioMonedaBase",
                table: "PedidosDetalle",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MedicoId",
                table: "PedidosDetalle",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MedicoNombre",
                table: "PedidosDetalle",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MedicoRif",
                table: "PedidosDetalle",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeComisionClinica",
                table: "PedidosDetalle",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeMargenAplicado",
                table: "PedidosDetalle",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "CasheaSinInicial",
                table: "Pedidos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "CedulaHistoria",
                table: "Pedidos",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CondicionPago",
                table: "Pedidos",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FinanciadorTipo",
                table: "Pedidos",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MedicoTratanteId",
                table: "Pedidos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumeroCartaAval",
                table: "Pedidos",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumeroOrdenCashea",
                table: "Pedidos",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Paciente",
                table: "Pedidos",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PacienteId",
                table: "Pedidos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PlanCasheaId",
                table: "Pedidos",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CostoUnitarioMonedaBase",
                table: "PedidosDetalle");

            migrationBuilder.DropColumn(
                name: "MedicoId",
                table: "PedidosDetalle");

            migrationBuilder.DropColumn(
                name: "MedicoNombre",
                table: "PedidosDetalle");

            migrationBuilder.DropColumn(
                name: "MedicoRif",
                table: "PedidosDetalle");

            migrationBuilder.DropColumn(
                name: "PorcentajeComisionClinica",
                table: "PedidosDetalle");

            migrationBuilder.DropColumn(
                name: "PorcentajeMargenAplicado",
                table: "PedidosDetalle");

            migrationBuilder.DropColumn(
                name: "CasheaSinInicial",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "CedulaHistoria",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "CondicionPago",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "FinanciadorTipo",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "MedicoTratanteId",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "NumeroCartaAval",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "NumeroOrdenCashea",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "Paciente",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "PacienteId",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "PlanCasheaId",
                table: "Pedidos");
        }
    }
}
