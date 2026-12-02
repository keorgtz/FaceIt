using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FaceIt.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class BusinessLicense : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "LicensedThrough",
                table: "Businesses",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LicensedThrough",
                table: "Businesses");
        }
    }
}
