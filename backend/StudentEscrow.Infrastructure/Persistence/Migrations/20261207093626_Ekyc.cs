using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StudentEscrow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Ekyc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_KycSubmissions_UserId",
                table: "KycSubmissions");

            migrationBuilder.DropIndex(
                name: "IX_KycSubmissions_WalletLinkId",
                table: "KycSubmissions");

            migrationBuilder.AlterColumn<Guid>(
                name: "WalletLinkId",
                table: "KycSubmissions",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<string>(
                name: "StudentNumber",
                table: "KycSubmissions",
                type: "nvarchar(29)",
                maxLength: 29,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(29)",
                oldMaxLength: 29);

            migrationBuilder.AlterColumn<string>(
                name: "SelfieReference",
                table: "KycSubmissions",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32);

            migrationBuilder.AlterColumn<string>(
                name: "DocumentReference",
                table: "KycSubmissions",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32);

            migrationBuilder.AddColumn<byte[]>(
                name: "CccdHmac",
                table: "KycSubmissions",
                type: "varbinary(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CccdLast4",
                table: "KycSubmissions",
                type: "nchar(4)",
                fixedLength: true,
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DateOfBirth",
                table: "KycSubmissions",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FaceSubmittedAt",
                table: "KycSubmissions",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Flags",
                table: "KycSubmissions",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ImagesDeletedAt",
                table: "KycSubmissions",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LivenessPassed",
                table: "KycSubmissions",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "MatchScore",
                table: "KycSubmissions",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "MatchThreshold",
                table: "KycSubmissions",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Method",
                table: "KycSubmissions",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModelVersion",
                table: "KycSubmissions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "QrRead",
                table: "KycSubmissions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "KycSubmissions",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReviewedByUserId",
                table: "KycSubmissions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "SpoofScore",
                table: "KycSubmissions",
                type: "float",
                nullable: true);

            // Rows from before eKYC came from the Development mock.
            migrationBuilder.Sql("UPDATE KycSubmissions SET Method = 'Mock' WHERE Method IS NULL");

            migrationBuilder.CreateTable(
                name: "KycReviewLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SubmissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdminUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Decision = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ReasonCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KycReviewLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KycReviewLogs_KycSubmissions_SubmissionId",
                        column: x => x.SubmissionId,
                        principalTable: "KycSubmissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_KycReviewLogs_Users_AdminUserId",
                        column: x => x.AdminUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KycSubmissions_CccdHmac",
                table: "KycSubmissions",
                column: "CccdHmac",
                unique: true,
                filter: "[CccdHmac] IS NOT NULL AND [Status] IN ('PENDING','VERIFIED')");

            migrationBuilder.CreateIndex(
                name: "IX_KycSubmissions_ReviewedByUserId",
                table: "KycSubmissions",
                column: "ReviewedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_KycSubmissions_Status_SubmittedAt",
                table: "KycSubmissions",
                columns: new[] { "Status", "SubmittedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_KycSubmissions_UserId",
                table: "KycSubmissions",
                column: "UserId",
                unique: true,
                filter: "[Status] IN ('DRAFT','PENDING','VERIFIED')");

            migrationBuilder.CreateIndex(
                name: "IX_KycSubmissions_WalletLinkId",
                table: "KycSubmissions",
                column: "WalletLinkId");

            migrationBuilder.CreateIndex(
                name: "IX_KycReviewLogs_AdminUserId",
                table: "KycReviewLogs",
                column: "AdminUserId");

            migrationBuilder.CreateIndex(
                name: "IX_KycReviewLogs_SubmissionId",
                table: "KycReviewLogs",
                column: "SubmissionId");

            migrationBuilder.AddForeignKey(
                name: "FK_KycSubmissions_Users_ReviewedByUserId",
                table: "KycSubmissions",
                column: "ReviewedByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_KycSubmissions_Users_ReviewedByUserId",
                table: "KycSubmissions");

            migrationBuilder.DropTable(
                name: "KycReviewLogs");

            migrationBuilder.DropIndex(
                name: "IX_KycSubmissions_CccdHmac",
                table: "KycSubmissions");

            migrationBuilder.DropIndex(
                name: "IX_KycSubmissions_ReviewedByUserId",
                table: "KycSubmissions");

            migrationBuilder.DropIndex(
                name: "IX_KycSubmissions_Status_SubmittedAt",
                table: "KycSubmissions");

            migrationBuilder.DropIndex(
                name: "IX_KycSubmissions_UserId",
                table: "KycSubmissions");

            migrationBuilder.DropIndex(
                name: "IX_KycSubmissions_WalletLinkId",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "CccdHmac",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "CccdLast4",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "DateOfBirth",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "FaceSubmittedAt",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "Flags",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "ImagesDeletedAt",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "LivenessPassed",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "MatchScore",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "MatchThreshold",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "Method",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "ModelVersion",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "QrRead",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "KycSubmissions");

            migrationBuilder.DropColumn(
                name: "SpoofScore",
                table: "KycSubmissions");

            migrationBuilder.AlterColumn<Guid>(
                name: "WalletLinkId",
                table: "KycSubmissions",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "StudentNumber",
                table: "KycSubmissions",
                type: "nvarchar(29)",
                maxLength: 29,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(29)",
                oldMaxLength: 29,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SelfieReference",
                table: "KycSubmissions",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "DocumentReference",
                table: "KycSubmissions",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_KycSubmissions_UserId",
                table: "KycSubmissions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_KycSubmissions_WalletLinkId",
                table: "KycSubmissions",
                column: "WalletLinkId",
                unique: true);
        }
    }
}
