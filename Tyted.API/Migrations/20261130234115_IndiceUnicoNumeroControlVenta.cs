using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class IndiceUnicoNumeroControlVenta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Ventas_EmpresaId_NumeroControl",
                table: "Ventas",
                columns: new[] { "EmpresaId", "NumeroControl" },
                unique: true,
                filter: "\"NumeroControl\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Ventas_EmpresaId_NumeroControl",
                table: "Ventas");
        }
    }
}
