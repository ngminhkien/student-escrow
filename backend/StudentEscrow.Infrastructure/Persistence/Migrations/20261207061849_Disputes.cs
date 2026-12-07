using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StudentEscrow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Disputes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DueAt",
                table: "ChatMessage",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "ChatMessage",
                type: "nvarchar(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestedFrom",
                table: "ChatMessage",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DisputeCase",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OpenedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OpenedByRole = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RuledByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RulingSellerShareBps = table.Column<int>(type: "int", nullable: true),
                    RulingText = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    RuledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DisputeCase", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DisputeCase_OrderDraft_DraftId",
                        column: x => x.DraftId,
                        principalTable: "OrderDraft",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DisputeCase_Users_OpenedByUserId",
                        column: x => x.OpenedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DisputeCase_Users_RuledByUserId",
                        column: x => x.RuledByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FileDownloadLog",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    DownloadedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FileDownloadLog", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FileDownloadLog_OrderDraft_DraftId",
                        column: x => x.DraftId,
                        principalTable: "OrderDraft",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FileDownloadLog_OrderFile_FileId",
                        column: x => x.FileId,
                        principalTable: "OrderFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FileDownloadLog_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DisputeCase_DraftId",
                table: "DisputeCase",
                column: "DraftId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DisputeCase_OpenedByUserId",
                table: "DisputeCase",
                column: "OpenedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DisputeCase_RuledByUserId",
                table: "DisputeCase",
                column: "RuledByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_FileDownloadLog_DraftId_DownloadedAt",
                table: "FileDownloadLog",
                columns: new[] { "DraftId", "DownloadedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FileDownloadLog_FileId",
                table: "FileDownloadLog",
                column: "FileId");

            migrationBuilder.CreateIndex(
                name: "IX_FileDownloadLog_UserId",
                table: "FileDownloadLog",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DisputeCase");

            migrationBuilder.DropTable(
                name: "FileDownloadLog");

            migrationBuilder.DropColumn(
                name: "DueAt",
                table: "ChatMessage");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "ChatMessage");

            migrationBuilder.DropColumn(
                name: "RequestedFrom",
                table: "ChatMessage");
        }
    }
}
