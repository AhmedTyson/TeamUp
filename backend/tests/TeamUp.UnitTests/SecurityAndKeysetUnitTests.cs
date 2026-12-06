// Date: 2026-12-06
// Purpose: Unit regression tests for KeysetCursorCodec, PageRequest overflow safety, startup security/entropy validation, JPEG EXIF stripping, CSV formula neutralization, and HKDF attendance codes.

using System.Text;
using Microsoft.Extensions.Options;
using TeamUp.Application.Common;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Security;
using TeamUp.Application.Common.Validation;

namespace TeamUp.UnitTests;

public sealed class SecurityAndKeysetUnitTests
{
    [Fact]
    public void KeysetCursorCodec_RoundTripsAllCursorFormats()
    {
        var ts = new DateTime(2026, 12, 6, 10, 30, 45, DateTimeKind.Utc);

        var (dTs, dId) = KeysetCursorCodec.DecodeDateId(KeysetCursorCodec.EncodeDateId(ts, 42));
        Assert.Equal(ts, dTs);
        Assert.Equal(DateTimeKind.Utc, dTs.Kind);
        Assert.Equal(42, dId);

        var (lVal, lId) = KeysetCursorCodec.DecodeLongId(KeysetCursorCodec.EncodeLongId(9876543210L, 7));
        Assert.Equal(9876543210L, lVal);
        Assert.Equal(7, lId);

        var (tVal, tId) = KeysetCursorCodec.DecodeTextId(KeysetCursorCodec.EncodeTextId("Cairo|University", 3));
        Assert.Equal("Cairo|University", tVal);
        Assert.Equal(3, tId);

        var (fn, ln, nId) = KeysetCursorCodec.DecodeNameId(KeysetCursorCodec.EncodeNameId("Nour", "Hassan", 9));
        Assert.Equal(("Nour", "Hassan", 9), (fn, ln, nId));

        Assert.Equal(19, KeysetCursorCodec.DecodeIntId(KeysetCursorCodec.EncodeIntId(19)));

        var (flag, name, fId) = KeysetCursorCodec.DecodeFlagTextId(KeysetCursorCodec.EncodeFlagTextId(true, "IEEE|CUSB", 5));
        Assert.Equal((true, "IEEE|CUSB", 5), (flag, name, fId));

        var (rank, rTs, rId) = KeysetCursorCodec.DecodeRankDateId(KeysetCursorCodec.EncodeRankDateId(0, ts, 11));
        Assert.Equal((0, ts, 11), (rank, rTs, rId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-valid-base64!!!")]
    [InlineData("djF8ZHxub3RhbnVtYmVyfDE")] // v1|d|notanumber|1
    [InlineData("djJ8ZHwxfDE")] // wrong version v2
    public void KeysetCursorCodec_RejectsTamperedOrMalformedCursors(string badCursor)
    {
        Assert.Throws<BadRequestException>(() => KeysetCursorCodec.DecodeDateId(badCursor));
    }

    [Fact]
    public void KeysetCursorCodec_RejectsOversizedAndWrongKindCursors()
    {
        var oversized = new string('A', 600);
        Assert.Throws<BadRequestException>(() => KeysetCursorCodec.DecodeTextId(oversized));

        var intCursor = KeysetCursorCodec.EncodeIntId(5);
        Assert.Throws<BadRequestException>(() => KeysetCursorCodec.DecodeDateId(intCursor));
        Assert.Throws<BadRequestException>(() => KeysetCursorCodec.DecodeFlagTextId(intCursor));
    }

    [Fact]
    public void PageRequest_Skip_IsOverflowSafe()
    {
        var req = new PageRequest(Page: int.MaxValue, PageSize: 100);
        Assert.Equal(int.MaxValue, req.Skip);
        Assert.True(req.Skip > 0);
    }

    [Theory]
    [InlineData("REPLACE_WITH_PRODUCTION_SIGNING_SECRET_98765")]
    [InlineData("CHANGE_THIS_BEFORE_LAUNCHING_TO_PROD_123456")]
    [InlineData("TODO_GENERATE_A_REAL_SECRET_KEY_HERE_123456")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void SecurityStartupValidator_RejectsWeakOrPlaceholderJwtKeysOutsideDev(string weakKey)
    {
        var settings = new SecurityStartupSettings(
            IsDevelopment: false,
            IsProduction: true,
            JwtKey: weakKey,
            JwtIssuer: "TeamUp",
            JwtAudience: "TeamUp.Clients",
            EmailProvider: "Smtp",
            DatabaseProvider: "SqlServer",
            ConnectionString: "Server=db.example;Database=app;Encrypt=True;TrustServerCertificate=False;",
            EmailSmtpHost: "smtp.example.com",
            EmailUseSsl: true);

        Assert.Throws<InvalidOperationException>(() => SecurityStartupValidator.Validate(settings));
    }

    [Fact]
    public void SecurityStartupValidator_RejectsSmtpWithoutTlsInProduction()
    {
        var settings = new SecurityStartupSettings(
            IsDevelopment: false,
            IsProduction: true,
            JwtKey: "K9!mP2$vX8#qL4@wN6^zR1&bT5*cY3(fH7)jD0",
            JwtIssuer: "TeamUp",
            JwtAudience: "TeamUp.Clients",
            EmailProvider: "Smtp",
            DatabaseProvider: "SqlServer",
            ConnectionString: "Server=db.example;Database=app;Encrypt=True;TrustServerCertificate=False;",
            EmailSmtpHost: "smtp.example.com",
            EmailUseSsl: false);

        Assert.Throws<InvalidOperationException>(() => SecurityStartupValidator.Validate(settings));
    }

    [Fact]
    public void ImageFileValidator_StripJpegMetadata_RemovesExifApp1AndCommentsPreservingImage()
    {
        var exifPayload = Encoding.ASCII.GetBytes("Exif\0\0GPS_SECRET_COORDS");
        var commentPayload = Encoding.ASCII.GetBytes("Private camera note");
        var jfifPayload = new byte[] { 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01 };

        using var ms = new MemoryStream();
        ms.Write([0xFF, 0xD8]); // SOI
        // APP0 (keep)
        ms.Write([0xFF, 0xE0, 0x00, (byte)(jfifPayload.Length + 2)]);
        ms.Write(jfifPayload);
        // APP1 EXIF (strip)
        ms.Write([0xFF, 0xE1, 0x00, (byte)(exifPayload.Length + 2)]);
        ms.Write(exifPayload);
        // COM (strip)
        ms.Write([0xFF, 0xFE, 0x00, (byte)(commentPayload.Length + 2)]);
        ms.Write(commentPayload);
        // SOS + dummy pixel data + EOI
        ms.Write([0xFF, 0xDA, 0x00, 0x02, 0x11, 0x22, 0x33, 0xFF, 0xD9]);

        var original = ms.ToArray();
        var stripped = ImageFileValidator.StripJpegMetadata(original);

        var strippedAscii = Encoding.ASCII.GetString(stripped);
        Assert.DoesNotContain("GPS_SECRET_COORDS", strippedAscii);
        Assert.DoesNotContain("Private camera note", strippedAscii);
        Assert.Contains("JFIF", strippedAscii);
        Assert.True(stripped.Length < original.Length);
        Assert.True(ImageFileValidator.TryDetectImageExtension(stripped, out var ext, out _));
        Assert.Equal(".jpg", ext);
    }

    [Theory]
    [InlineData("=CMD()")]
    [InlineData("  =SUM(A1:A2)")]
    [InlineData("\n=CMD()")]
    [InlineData("\t+1234")]
    [InlineData("-danger")]
    [InlineData("@HYPERLINK()")]
    public void CsvExportHelper_NeutralizesFormulaInjectionWithLeadingWhitespace(string dangerous)
    {
        var csv = CsvExportHelper.BuildCsv(["Col"], [[dangerous]]);
        var dataLine = csv.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)[1];
        Assert.StartsWith("'", dataLine.TrimStart('"'));
    }

    [Fact]
    public void AttendanceCodeService_HkdfDerivedCodesValidateOnlyForActiveSessionAndWindow()
    {
        var options = Options.Create(new JwtOptions { Key = "K9!mP2$vX8#qL4@wN6^zR1&bT5*cY3(fH7)jD0" });
        var svc = new AttendanceCodeService(options);
        var now = new DateTime(2026, 12, 6, 12, 0, 10, DateTimeKind.Utc);

        var (code, _) = svc.GenerateCode(sessionId: 77, utcNow: now);
        Assert.True(svc.ValidateCode(77, code, now.AddSeconds(20)));
        Assert.False(svc.ValidateCode(78, code, now.AddSeconds(20)));
        Assert.False(svc.ValidateCode(77, code, now.AddSeconds(70)));
    }
}
