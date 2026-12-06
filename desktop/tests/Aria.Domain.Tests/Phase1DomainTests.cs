using Aria.Domain.Primitives;
using Aria.Licensing;
using FluentAssertions;
using Xunit;

namespace Aria.Domain.Tests;

public sealed class DomainPrimitivesTests
{
    [Fact]
    public void PersianNumberNormalizer_ConvertsDigitsAndFormatsMoney()
    {
        PersianNumberNormalizer.ToLatinDigits("۱۲۳٬۴۵۶").Should().Be("123456");
        PersianNumberNormalizer.ToLatinDigits("٠٩١٢٣٤٥٦٧٨٩").Should().Be("09123456789");
        PersianNumberNormalizer.NormalizeIranianPhone("+98 912 345 6789").Should().Be("09123456789");
        PersianNumberNormalizer.FormatMoney(1_500_000, displayAsToman: true).Should().Be("۱۵۰,۰۰۰ تومان");
        PersianNumberNormalizer.FormatMoney(1_500_000, displayAsToman: false).Should().Be("۱,۵۰۰,۰۰۰ ریال");
    }

    [Fact]
    public void JalaliDateConverter_HandlesLeapYearAndRoundTrip()
    {
        // 1403/12/30 is a Jalali leap day = 2025-03-20
        var leapGregorian = JalaliDateConverter.ParseJalaliDate("۱۴۰۳/۱۲/۳۰");
        leapGregorian.Should().Be(new DateOnly(2025, 3, 20));
        JalaliDateConverter.FormatJalaliDate(leapGregorian).Should().Be("۱۴۰۳/۱۲/۳۰");
    }

    [Fact]
    public void BusinessClock_RollsOverAtCutoffHourTehran()
    {
        var clock = new SystemBusinessClock();
        // Tehran is UTC+03:30. 01:29 UTC = 04:59 Tehran -> previous business day
        var beforeCutoff = new DateTimeOffset(2026, 6, 15, 1, 29, 0, TimeSpan.Zero);
        // 01:30 UTC = 05:00 Tehran -> current business day
        var atCutoff = new DateTimeOffset(2026, 6, 15, 1, 30, 0, TimeSpan.Zero);

        clock.GetBusinessDate(beforeCutoff, cutoffHour: 5).Should().Be(new DateOnly(2026, 6, 14));
        clock.GetBusinessDate(atCutoff, cutoffHour: 5).Should().Be(new DateOnly(2026, 6, 15));
    }
}

public sealed class LicensingTests
{
    private static readonly HardwareComponents MachineHw = new(
        HardwareFingerprintProvider.HashComponent("MB", "MB-123"),
        HardwareFingerprintProvider.HashComponent("BIOS", "BIOS-999"),
        HardwareFingerprintProvider.HashComponent("CPU", "CPU-456"),
        HardwareFingerprintProvider.HashComponent("DSK", "DISK-789"),
        HardwareFingerprintProvider.HashComponent("GUID", "WIN-GUID-ABC"));

    [Fact]
    public void Ed25519License_Strict5FactorHardwareBinding_RejectsEvenSingleComponentChange()
    {
        var (priv, pub) = LicenseVerifier.GenerateKeyPair();
        var verifier = new LicenseVerifier(pub);
        var now = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

        var payload = new LicensePayload(
            Guid.NewGuid().ToString(),
            "رستوران آریا",
            "COMMERCIAL",
            MachineHw.AsList(),
            [LicenseFeature.Core, LicenseFeature.Inventory],
            now,
            null,
            5);

        var blob = LicenseVerifier.SignPayload(payload, priv);
        var validRes = verifier.Verify(blob, MachineHw, now);
        validRes.State.Should().Be(LicenseValidationState.Valid);
        validRes.AllowsWriteOperations.Should().BeTrue();

        // Even copying disk or cloning VM (single component changed) -> strictly rejected!
        var clonedPc = MachineHw with { MachineGuidHash = HardwareFingerprintProvider.HashComponent("GUID", "CLONED-PC") };
        verifier.Verify(blob, clonedPc, now).State.Should().Be(LicenseValidationState.HardwareMismatch);

        var swappedDisk = MachineHw with { DiskHash = HardwareFingerprintProvider.HashComponent("DSK", "OTHER-DISK") };
        verifier.Verify(blob, swappedDisk, now).State.Should().Be(LicenseValidationState.HardwareMismatch);
    }

    [Fact]
    public void Ed25519License_TamperedPayload_Rejected()
    {
        var (priv, pub) = LicenseVerifier.GenerateKeyPair();
        var verifier = new LicenseVerifier(pub);
        var now = DateTimeOffset.UtcNow;

        var payload = new LicensePayload(
            Guid.NewGuid().ToString(), "تست", "COMMERCIAL",
            MachineHw.AsList(), [LicenseFeature.Core], now, null, 2);

        var blob = LicenseVerifier.SignPayload(payload, priv);
        var tampered = blob[..^3] + "AAA";
        verifier.Verify(tampered, MachineHw, now).State.Should().Be(LicenseValidationState.InvalidSignature);
    }

    [Fact]
    public void Ed25519License_ExpiryAndGracePeriod_BehaveCorrectly()
    {
        var (priv, pub) = LicenseVerifier.GenerateKeyPair();
        var verifier = new LicenseVerifier(pub);
        var issued = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var expires = issued.AddDays(30);

        var payload = new LicensePayload(
            Guid.NewGuid().ToString(), "تست اشتراکی", "SUBSCRIPTION",
            MachineHw.AsList(), [LicenseFeature.Core], issued, expires, 2);
        var blob = LicenseVerifier.SignPayload(payload, priv);

        // 5 days left -> ExpiringSoon
        var soon = verifier.Verify(blob, MachineHw, expires.AddDays(-5));
        soon.State.Should().Be(LicenseValidationState.ExpiringSoon);
        soon.AllowsWriteOperations.Should().BeTrue();

        // 3 days past expiry -> GracePeriodReadOnly
        var grace = verifier.Verify(blob, MachineHw, expires.AddDays(3));
        grace.State.Should().Be(LicenseValidationState.GracePeriodReadOnly);
        grace.AllowsWriteOperations.Should().BeFalse();
        grace.AllowsReadOperations.Should().BeTrue();

        // 10 days past expiry -> Expired
        var expired = verifier.Verify(blob, MachineHw, expires.AddDays(10));
        expired.State.Should().Be(LicenseValidationState.Expired);
        expired.AllowsReadOperations.Should().BeFalse();
    }
}
