using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FaceIt.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeparateBusinessAccessAndAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAtUtc",
                table: "Punches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CreatedByUserId",
                table: "Punches",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedAtUtc",
                table: "Punches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ModifiedByUserId",
                table: "Punches",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAtUtc",
                table: "Businesses",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CreatedByUserId",
                table: "Businesses",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnrollmentName",
                table: "Businesses",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnrollmentNameKey",
                table: "Businesses",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnrollmentPasswordHash",
                table: "Businesses",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EnrollmentVersion",
                table: "Businesses",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedAtUtc",
                table: "Businesses",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ModifiedByUserId",
                table: "Businesses",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAtUtc",
                table: "Accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CreatedByUserId",
                table: "Accounts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedAtUtc",
                table: "Accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ModifiedByUserId",
                table: "Accounts",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "Punches"
                SET "CreatedAtUtc" = "OccurredUtc", "CreatedByUserId" = "AccountId"
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Businesses_EnrollmentNameKey",
                table: "Businesses",
                column: "EnrollmentNameKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Businesses_EnrollmentNameKey",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "Punches");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "Punches");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "Punches");

            migrationBuilder.DropColumn(
                name: "ModifiedByUserId",
                table: "Punches");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "EnrollmentName",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "EnrollmentNameKey",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "EnrollmentPasswordHash",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "EnrollmentVersion",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "ModifiedByUserId",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "ModifiedByUserId",
                table: "Accounts");
        }
    }
}
