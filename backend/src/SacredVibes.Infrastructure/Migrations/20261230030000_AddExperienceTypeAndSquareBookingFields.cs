using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SacredVibes.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddExperienceTypeAndSquareBookingFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExperienceType",
                table: "service_offerings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ExternalSquareAppointmentId",
                table: "bookings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalSquareCustomerId",
                table: "bookings",
                type: "text",
                nullable: true);

            // Anything already linked to a Square catalog item is a one-on-one session
            // booked against real Square availability, never a recurring group class.
            migrationBuilder.Sql(
                "UPDATE service_offerings SET \"ExperienceType\" = 1 WHERE \"ExternalSquareItemId\" IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExperienceType",
                table: "service_offerings");

            migrationBuilder.DropColumn(
                name: "ExternalSquareAppointmentId",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "ExternalSquareCustomerId",
                table: "bookings");
        }
    }
}
