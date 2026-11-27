using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StudentEscrow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderAddenda : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ParentDraftId",
                table: "OrderDraft",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OrderAddendum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RootDraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposerRole = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AmountWei = table.Column<string>(type: "nvarchar(38)", maxLength: 38, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    AcceptanceCriteria = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    DeliveryDays = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ChainBlock = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderAddendum", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderAddendum_OrderDraft_DraftId",
                        column: x => x.DraftId,
                        principalTable: "OrderDraft",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrderAddendum_OrderDraft_RootDraftId",
                        column: x => x.RootDraftId,
                        principalTable: "OrderDraft",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrderAddendum_Users_ProposerUserId",
                        column: x => x.ProposerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderDraft_ParentDraftId",
                table: "OrderDraft",
                column: "ParentDraftId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderAddendum_DraftId",
                table: "OrderAddendum",
                column: "DraftId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderAddendum_ProposerUserId",
                table: "OrderAddendum",
                column: "ProposerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderAddendum_RootDraftId_CreatedAt",
                table: "OrderAddendum",
                columns: new[] { "RootDraftId", "CreatedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_OrderDraft_OrderDraft_ParentDraftId",
                table: "OrderDraft",
                column: "ParentDraftId",
                principalTable: "OrderDraft",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrderDraft_OrderDraft_ParentDraftId",
                table: "OrderDraft");

            migrationBuilder.DropTable(
                name: "OrderAddendum");

            migrationBuilder.DropIndex(
                name: "IX_OrderDraft_ParentDraftId",
                table: "OrderDraft");

            migrationBuilder.DropColumn(
                name: "ParentDraftId",
                table: "OrderDraft");
        }
    }
}
