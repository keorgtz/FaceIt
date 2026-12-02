using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FaceIt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSavedWebcam : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CameraDeviceId",
                table: "Settings",
                type: "TEXT",
                maxLength: 4096,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CameraDeviceName",
                table: "Settings",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CameraDeviceId",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "CameraDeviceName",
                table: "Settings");
        }
    }
}
