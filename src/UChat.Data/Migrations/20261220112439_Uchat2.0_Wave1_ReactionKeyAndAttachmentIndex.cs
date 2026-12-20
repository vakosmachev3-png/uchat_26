using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UChat.Data.Migrations
{
    public partial class Uchat20_Wave1_ReactionKeyAndAttachmentIndex : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MessageReactions_Users_SenderId",
                table: "MessageReactions");

            migrationBuilder.DropPrimaryKey(
                name: "PK_MessageReactions",
                table: "MessageReactions");

            migrationBuilder.DropIndex(
                name: "IX_MessageReactions_MessageId",
                table: "MessageReactions");

            migrationBuilder.DropColumn(
                name: "Id",
                table: "MessageReactions");

            migrationBuilder.RenameColumn(
                name: "SenderId",
                table: "MessageReactions",
                newName: "UserId");

            migrationBuilder.RenameIndex(
                name: "IX_MessageReactions_SenderId",
                table: "MessageReactions",
                newName: "IX_MessageReactions_UserId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_MessageReactions",
                table: "MessageReactions",
                columns: new[] { "MessageId", "UserId", "Emoji" });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_AttachmentUrl",
                table: "Messages",
                column: "AttachmentUrl",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_MessageReactions_Users_UserId",
                table: "MessageReactions",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MessageReactions_Previous",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    MessageId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SenderId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Emoji = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MessageReactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MessageReactions_Messages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "Messages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MessageReactions_Users_SenderId",
                        column: x => x.SenderId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql(
                """
                INSERT INTO MessageReactions_Previous (Id, MessageId, SenderId, Emoji)
                SELECT hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' ||
                       hex(randomblob(2)) || '-' || hex(randomblob(6)), MessageId, UserId, Emoji
                FROM MessageReactions;
                """);

            migrationBuilder.DropTable(
                name: "MessageReactions");

            migrationBuilder.RenameTable(
                name: "MessageReactions_Previous",
                newName: "MessageReactions");

            migrationBuilder.CreateIndex(
                name: "IX_MessageReactions_MessageId",
                table: "MessageReactions",
                column: "MessageId");

            migrationBuilder.CreateIndex(
                name: "IX_MessageReactions_SenderId",
                table: "MessageReactions",
                column: "SenderId");

            migrationBuilder.DropIndex(
                name: "IX_Messages_AttachmentUrl",
                table: "Messages");
        }
    }
}
