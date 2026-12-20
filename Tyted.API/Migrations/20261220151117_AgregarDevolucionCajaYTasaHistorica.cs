using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class AgregarDevolucionCajaYTasaHistorica : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "NotaCreditoReemplazoId",
                table: "Ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupervisorAutorizadorTasa",
                table: "Ventas",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "UsaTasaHistoricaOrigen",
                table: "Ventas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Ventas_NotaCreditoReemplazoId",
                table: "Ventas",
                column: "NotaCreditoReemplazoId");

            migrationBuilder.AddForeignKey(
                name: "FK_Ventas_Ventas_NotaCreditoReemplazoId",
                table: "Ventas",
                column: "NotaCreditoReemplazoId",
                principalTable: "Ventas",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Ventas_Ventas_NotaCreditoReemplazoId",
                table: "Ventas");

            migrationBuilder.DropIndex(
                name: "IX_Ventas_NotaCreditoReemplazoId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "NotaCreditoReemplazoId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "SupervisorAutorizadorTasa",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "UsaTasaHistoricaOrigen",
                table: "Ventas");
        }
    }
}
