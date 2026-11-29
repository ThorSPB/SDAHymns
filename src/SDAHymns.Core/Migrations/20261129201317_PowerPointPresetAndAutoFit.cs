using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SDAHymns.Core.Migrations
{
    /// <inheritdoc />
    public partial class PowerPointPresetAndAutoFit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AutoFitText",
                table: "DisplayProfiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<double>(
                name: "CaptionScale",
                table: "DisplayProfiles",
                type: "REAL",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<bool>(
                name: "FollowDeckSlides",
                table: "DisplayProfiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MaxFontSize",
                table: "DisplayProfiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MinFontSize",
                table: "DisplayProfiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "RefrainLabelItalic",
                table: "DisplayProfiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "TitleNumberSeparateLine",
                table: "DisplayProfiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "UniformSizePerHymn",
                table: "DisplayProfiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.UpdateData(
                table: "AppSettingsKeyValue",
                keyColumn: "Id",
                keyValue: 2,
                column: "Value",
                value: "7");

            migrationBuilder.UpdateData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "AutoFitText", "CaptionScale", "Description", "FollowDeckSlides", "IsDefault", "MaxFontSize", "MinFontSize", "RefrainLabelItalic", "TitleNumberSeparateLine", "UniformSizePerHymn" },
                values: new object[] { true, 0.5, "Black background with white text, left-aligned", true, false, 150, 40, false, false, true });

            migrationBuilder.UpdateData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 2,
                columns: new[] { "AutoFitText", "CaptionScale", "FollowDeckSlides", "MaxFontSize", "MinFontSize", "RefrainLabelItalic", "TitleNumberSeparateLine", "UniformSizePerHymn" },
                values: new object[] { true, 0.5, true, 150, 40, false, false, true });

            migrationBuilder.UpdateData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 3,
                columns: new[] { "AutoFitText", "CaptionScale", "FollowDeckSlides", "MaxFontSize", "MinFontSize", "RefrainLabelItalic", "TitleNumberSeparateLine", "UniformSizePerHymn" },
                values: new object[] { true, 0.5, true, 150, 40, false, false, true });

            migrationBuilder.UpdateData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 4,
                columns: new[] { "AutoFitText", "CaptionScale", "FollowDeckSlides", "MaxFontSize", "MinFontSize", "RefrainLabelItalic", "TitleNumberSeparateLine", "UniformSizePerHymn" },
                values: new object[] { true, 0.5, true, 150, 40, false, false, true });

            migrationBuilder.UpdateData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 5,
                columns: new[] { "AutoFitText", "CaptionScale", "FollowDeckSlides", "MaxFontSize", "MinFontSize", "RefrainLabelItalic", "TitleNumberSeparateLine", "UniformSizePerHymn" },
                values: new object[] { true, 0.5, true, 150, 40, false, false, true });

            migrationBuilder.UpdateData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 6,
                columns: new[] { "AutoFitText", "CaptionScale", "FollowDeckSlides", "MaxFontSize", "MinFontSize", "RefrainLabelItalic", "TitleNumberSeparateLine", "UniformSizePerHymn" },
                values: new object[] { true, 0.5, true, 150, 40, false, false, true });

            migrationBuilder.InsertData(
                table: "DisplayProfiles",
                columns: new[] { "Id", "AccentColor", "AutoFitText", "BackgroundColor", "BackgroundImageMode", "BackgroundImageOpacity", "BackgroundImagePath", "BackgroundOpacity", "CaptionScale", "ChorusBackgroundColor", "ChorusIndentAmount", "ChorusItalic", "ChorusStyle", "ChorusTextColor", "CreatedAt", "Description", "EnableBlackEndingSlide", "EnableTextOutline", "EnableTextShadow", "EndingSlideAutoCloseDuration", "FollowDeckSlides", "FontFamily", "FontWeight", "IsDefault", "IsSystemProfile", "LabelColor", "LabelFontSize", "LetterSpacing", "LineHeight", "MarginBottom", "MarginLeft", "MarginRight", "MarginTop", "MaxFontSize", "MetadataColor", "MetadataFontSize", "MetadataOpacity", "MetadataPosition", "MinFontSize", "Name", "OutlineColor", "OutlineThickness", "ParagraphSpacing", "RefrainLabelItalic", "ShadowBlurRadius", "ShadowColor", "ShadowOffsetX", "ShadowOffsetY", "ShowCategory", "ShowChorusLabel", "ShowHymnNumber", "ShowHymnTitle", "ShowVerseIndicator", "ShowVerseNumbers", "TextAlignment", "TextColor", "TitleColor", "TitleFontSize", "TitleNumberSeparateLine", "TransitionDuration", "TransparentBackground", "UniformSizePerHymn", "UpdatedAt", "VerseFontSize", "VerseNumberColor", "VerseNumberSeparateLine", "VerseNumberSize", "VerseNumberStyle", "VerseSpacing", "VerseTransition", "VerticalAlignment" },
                values: new object[,]
                {
                    { 7, "#FFDD4B", true, "#000000", "Fill", 0.29999999999999999, null, 1.0, 1.0, "#1A1A1A", 80, false, "SameAsVerse", "#E0E0E0", new DateTime(2025, 12, 3, 0, 0, 0, 0, DateTimeKind.Utc), "Like the PowerPoint decks: Georgia, left-aligned, gold title and numbers", true, false, false, 0, true, "Georgia", "Normal", true, true, "#B8B8B8", 28, 0.0, 1.2, 80, 120, 120, 80, 130, "#888888", 20, 0.69999999999999996, "None", 40, "PowerPoint", "#000000", 2, 40, true, 10, "#000000", 2, 2, false, true, false, true, false, true, "Left", "#FFFFFF", "#FFDD4B", 36, false, 300, false, true, new DateTime(2025, 12, 3, 0, 0, 0, 0, DateTimeKind.Utc), 48, "#FFDD4B", false, 32, "InlinePlain", 60, "None", "Center" },
                    { 8, "#E8B84A", true, "#000000", "Fill", 0.29999999999999999, null, 1.0, 0.41999999999999998, "#1A1A1A", 80, false, "SameAsVerse", "#E0E0E0", new DateTime(2025, 12, 3, 0, 0, 0, 0, DateTimeKind.Utc), "Centred lines, the stanza number above in gold, Atkinson Hyperlegible", true, false, false, 0, true, "Atkinson Hyperlegible Next", "Normal", false, true, "#9A9AA6", 28, 0.0, 1.22, 100, 134, 134, 76, 112, "#888888", 20, 0.69999999999999996, "None", 48, "Modern", "#000000", 2, 40, false, 10, "#000000", 2, 2, false, true, false, true, false, true, "Center", "#FFFFFF", "#FFFFFF", 36, true, 300, false, true, new DateTime(2025, 12, 3, 0, 0, 0, 0, DateTimeKind.Utc), 48, "#E8B84A", true, 32, "InlinePlain", 60, "None", "Center" }
                });

            // After the insert: AppSettings.ActiveDisplayProfileId is a foreign key to the
            // PowerPoint profile this migration creates (EF scaffolded the update first, and
            // applying it failed on FOREIGN KEY).

            migrationBuilder.UpdateData(
                table: "AppSettings",
                keyColumn: "Id",
                keyValue: 1,
                column: "ActiveDisplayProfileId",
                value: 7);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 7);

            migrationBuilder.DeleteData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 8);

            migrationBuilder.DropColumn(
                name: "AutoFitText",
                table: "DisplayProfiles");

            migrationBuilder.DropColumn(
                name: "CaptionScale",
                table: "DisplayProfiles");

            migrationBuilder.DropColumn(
                name: "FollowDeckSlides",
                table: "DisplayProfiles");

            migrationBuilder.DropColumn(
                name: "MaxFontSize",
                table: "DisplayProfiles");

            migrationBuilder.DropColumn(
                name: "MinFontSize",
                table: "DisplayProfiles");

            migrationBuilder.DropColumn(
                name: "RefrainLabelItalic",
                table: "DisplayProfiles");

            migrationBuilder.DropColumn(
                name: "TitleNumberSeparateLine",
                table: "DisplayProfiles");

            migrationBuilder.DropColumn(
                name: "UniformSizePerHymn",
                table: "DisplayProfiles");

            migrationBuilder.UpdateData(
                table: "AppSettings",
                keyColumn: "Id",
                keyValue: 1,
                column: "ActiveDisplayProfileId",
                value: 1);

            migrationBuilder.UpdateData(
                table: "AppSettingsKeyValue",
                keyColumn: "Id",
                keyValue: 2,
                column: "Value",
                value: "1");

            migrationBuilder.UpdateData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "Description", "IsDefault" },
                values: new object[] { "Default black background with white text, left-aligned", true });
        }
    }
}
