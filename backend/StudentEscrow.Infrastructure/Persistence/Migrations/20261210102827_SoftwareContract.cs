using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StudentEscrow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SoftwareContract : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Deliverables",
                table: "OrderDraft",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "OrderDraft",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "License",
                table: "OrderDraft",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RevisionRounds",
                table: "OrderDraft",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Sequence",
                table: "OrderDraft",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SupportDays",
                table: "OrderDraft",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ContractAmendment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoomDraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposerRole = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Content = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Number = table.Column<int>(type: "int", nullable: true),
                    PreviousHash = table.Column<string>(type: "nvarchar(66)", maxLength: 66, nullable: true),
                    Hash = table.Column<string>(type: "nvarchar(66)", maxLength: 66, nullable: true),
                    ChainBlock = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractAmendment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContractAmendment_OrderDraft_DraftId",
                        column: x => x.DraftId,
                        principalTable: "OrderDraft",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContractAmendment_OrderDraft_RoomDraftId",
                        column: x => x.RoomDraftId,
                        principalTable: "OrderDraft",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContractAmendment_Users_ProposerUserId",
                        column: x => x.ProposerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PreviewRound",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoomDraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Round = table.Column<int>(type: "int", nullable: false),
                    FileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    BuyerNote = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ChainBlock = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PreviewRound", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PreviewRound_OrderDraft_DraftId",
                        column: x => x.DraftId,
                        principalTable: "OrderDraft",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PreviewRound_OrderDraft_RoomDraftId",
                        column: x => x.RoomDraftId,
                        principalTable: "OrderDraft",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PreviewRound_OrderFile_FileId",
                        column: x => x.FileId,
                        principalTable: "OrderFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractAmendment_DraftId_Number",
                table: "ContractAmendment",
                columns: new[] { "DraftId", "Number" },
                unique: true,
                filter: "[Number] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ContractAmendment_ProposerUserId",
                table: "ContractAmendment",
                column: "ProposerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractAmendment_RoomDraftId_CreatedAt",
                table: "ContractAmendment",
                columns: new[] { "RoomDraftId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PreviewRound_DraftId_Round",
                table: "PreviewRound",
                columns: new[] { "DraftId", "Round" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PreviewRound_FileId",
                table: "PreviewRound",
                column: "FileId");

            migrationBuilder.CreateIndex(
                name: "IX_PreviewRound_RoomDraftId_CreatedAt",
                table: "PreviewRound",
                columns: new[] { "RoomDraftId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContractAmendment");

            migrationBuilder.DropTable(
                name: "PreviewRound");

            migrationBuilder.DropColumn(
                name: "Deliverables",
                table: "OrderDraft");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "OrderDraft");

            migrationBuilder.DropColumn(
                name: "License",
                table: "OrderDraft");

            migrationBuilder.DropColumn(
                name: "RevisionRounds",
                table: "OrderDraft");

            migrationBuilder.DropColumn(
                name: "Sequence",
                table: "OrderDraft");

            migrationBuilder.DropColumn(
                name: "SupportDays",
                table: "OrderDraft");
        }
    }
}
