using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class EstandarizacionIdentificacionFiscalMod11 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TipoIdentificacion",
                table: "Clientes",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "RIF");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TipoIdentificacion",
                table: "Clientes");
        }
    }
}
