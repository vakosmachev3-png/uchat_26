using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UChat.Data.Migrations
{
    public partial class Uchat20_Wave3 : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Attachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UploaderId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MessageId = table.Column<Guid>(type: "TEXT", nullable: true),
                    FileName = table.Column<string>(type: "TEXT", nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", nullable: false),
                    SizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Attachments", x => x.Id);
                    table.CheckConstraint("CK_Attachments_Size", "SizeBytes > 0");
                    table.ForeignKey(
                        name: "FK_Attachments_Messages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "Messages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Attachments_Users_UploaderId",
                        column: x => x.UploaderId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql(
                """
                INSERT INTO Attachments (Id, UploaderId, MessageId, FileName, ContentType, SizeBytes, CreatedAt)
                SELECT upper(substr(AttachmentUrl, 10, 8) || '-' || substr(AttachmentUrl, 18, 4) || '-' ||
                             substr(AttachmentUrl, 22, 4) || '-' || substr(AttachmentUrl, 26, 4) || '-' ||
                             substr(AttachmentUrl, 30, 12)),
                       SenderId, Id, AttachmentName, AttachmentContentType, AttachmentSizeBytes, SentAt
                FROM Messages
                WHERE AttachmentUrl LIKE '/uploads/%' AND length(AttachmentUrl) = 41;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Messages_AttachmentUrl",
                table: "Messages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Messages_Message_Attachment",
                table: "Messages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Messages_Message_Content",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "AvatarData",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AttachmentContentType",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "AttachmentName",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "AttachmentSizeBytes",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "AttachmentUrl",
                table: "Messages");

            migrationBuilder.AddColumn<Guid>(
                name: "RoomId",
                table: "Messages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AvatarUrl",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "RecipientId",
                table: "Messages",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "TEXT");

            migrationBuilder.CreateTable(
                name: "Contacts",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ContactUserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contacts", x => new { x.OwnerId, x.ContactUserId });
                    table.CheckConstraint("CK_Contacts_NotSelf", "OwnerId <> ContactUserId");
                    table.ForeignKey(
                        name: "FK_Contacts_Users_ContactUserId",
                        column: x => x.ContactUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Contacts_Users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PinnedUsers",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PinnedUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PinnedUsers", x => new { x.OwnerId, x.PinnedUserId });
                    table.ForeignKey(
                        name: "FK_PinnedUsers_Users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PinnedUsers_Users_PinnedUserId",
                        column: x => x.PinnedUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Rooms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IsPublic = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Rooms", x => x.Id);
                    table.CheckConstraint("CK_Rooms_Name", "length(trim(Name)) > 0 AND length(Name) <= 64");
                    table.ForeignKey(
                        name: "FK_Rooms_Users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RoomMembers",
                columns: table => new
                {
                    RoomId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomMembers", x => new { x.RoomId, x.UserId });
                    table.ForeignKey(
                        name: "FK_RoomMembers_Rooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Rooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RoomMembers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_RoomId",
                table: "Messages",
                column: "RoomId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Messages_Message_Content",
                table: "Messages",
                sql: "Content IS NULL OR length(trim(Content)) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Messages_Message_Target",
                table: "Messages",
                sql: "(RecipientId IS NULL) != (RoomId IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_Attachments_MessageId",
                table: "Attachments",
                column: "MessageId");

            migrationBuilder.CreateIndex(
                name: "IX_Attachments_UploaderId",
                table: "Attachments",
                column: "UploaderId");

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_ContactUserId",
                table: "Contacts",
                column: "ContactUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PinnedUsers_PinnedUserId",
                table: "PinnedUsers",
                column: "PinnedUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RoomMembers_UserId",
                table: "RoomMembers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Rooms_OwnerId",
                table: "Rooms",
                column: "OwnerId");

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_Rooms_RoomId",
                table: "Messages",
                column: "RoomId",
                principalTable: "Rooms",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM MessageReactions WHERE MessageId IN (SELECT Id FROM Messages WHERE RoomId IS NOT NULL);
                DELETE FROM Attachments WHERE MessageId IN (SELECT Id FROM Messages WHERE RoomId IS NOT NULL);
                DELETE FROM Messages WHERE RoomId IS NOT NULL;
                """);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentUrl",
                table: "Messages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentContentType",
                table: "Messages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentName",
                table: "Messages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "AttachmentSizeBytes",
                table: "Messages",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE Messages
                SET (AttachmentUrl, AttachmentName, AttachmentContentType, AttachmentSizeBytes) =
                    (SELECT '/uploads/' || lower(replace(a.Id, '-', '')), a.FileName, a.ContentType, a.SizeBytes
                     FROM Attachments a
                     WHERE a.MessageId = Messages.Id
                     ORDER BY a.CreatedAt, a.Id
                     LIMIT 1);
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Messages_Rooms_RoomId",
                table: "Messages");

            migrationBuilder.DropTable(
                name: "Attachments");

            migrationBuilder.DropTable(
                name: "Contacts");

            migrationBuilder.DropTable(
                name: "PinnedUsers");

            migrationBuilder.DropTable(
                name: "RoomMembers");

            migrationBuilder.DropTable(
                name: "Rooms");

            migrationBuilder.DropIndex(
                name: "IX_Messages_RoomId",
                table: "Messages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Messages_Message_Content",
                table: "Messages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Messages_Message_Target",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "AvatarUrl",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RoomId",
                table: "Messages");

            migrationBuilder.AddColumn<byte[]>(
                name: "AvatarData",
                table: "Users",
                type: "BLOB",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "RecipientId",
                table: "Messages",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Messages_AttachmentUrl",
                table: "Messages",
                column: "AttachmentUrl",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Messages_Message_Attachment",
                table: "Messages",
                sql: "(AttachmentUrl IS NULL AND AttachmentName IS NULL AND AttachmentContentType IS NULL AND AttachmentSizeBytes IS NULL) OR (AttachmentUrl IS NOT NULL AND AttachmentName IS NOT NULL AND AttachmentContentType IS NOT NULL AND AttachmentSizeBytes > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Messages_Message_Content",
                table: "Messages",
                sql: "(Content IS NOT NULL AND length(trim(Content)) > 0) OR AttachmentUrl IS NOT NULL");
        }
    }
}
