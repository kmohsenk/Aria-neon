using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Aria.Licensing;

public sealed class LicenseVerifier
{
    private const string Prefix = "ARIA1.";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    private readonly Ed25519PublicKeyParameters _publicKey;

    public LicenseVerifier(byte[] ed25519PublicKeyBytes)
    {
        if (ed25519PublicKeyBytes.Length != 32)
            throw new ArgumentException("Ed25519 public key must be 32 bytes.", nameof(ed25519PublicKeyBytes));

        _publicKey = new Ed25519PublicKeyParameters(ed25519PublicKeyBytes, 0);
    }

    public LicenseVerificationResult Verify(
        string? signedBlob,
        HardwareComponents currentHardware,
        DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(signedBlob))
        {
            return new LicenseVerificationResult(
                LicenseValidationState.Unlicensed,
                null,
                "نرم‌افزار هنوز فعال‌سازی نشده است.");
        }

        var trimmed = signedBlob.Trim();
        if (!trimmed.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return new LicenseVerificationResult(
                LicenseValidationState.InvalidFormat,
                null,
                "فرمت کد لایسنس نامعتبر است.");
        }

        var parts = trimmed[Prefix.Length..].Split('.');
        if (parts.Length != 2)
        {
            return new LicenseVerificationResult(
                LicenseValidationState.InvalidFormat,
                null,
                "ساختار فایل لایسنس نامعتبر است.");
        }

        byte[] payloadBytes;
        byte[] sigBytes;
        try
        {
            payloadBytes = HardwareFingerprintProvider.Base64UrlDecode(parts[0]);
            sigBytes = HardwareFingerprintProvider.Base64UrlDecode(parts[1]);
        }
        catch
        {
            return new LicenseVerificationResult(
                LicenseValidationState.InvalidFormat,
                null,
                "کدگذاری لایسنس قابل خواندن نیست.");
        }

        var signer = new Ed25519Signer();
        signer.Init(false, _publicKey);
        signer.BlockUpdate(payloadBytes, 0, payloadBytes.Length);
        if (!signer.VerifySignature(sigBytes))
        {
            return new LicenseVerificationResult(
                LicenseValidationState.InvalidSignature,
                null,
                "امضای دیجیتال لایسنس نامعتبر است.");
        }

        LicensePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<LicensePayload>(Encoding.UTF8.GetString(payloadBytes), JsonOptions);
        }
        catch
        {
            return new LicenseVerificationResult(
                LicenseValidationState.InvalidFormat,
                null,
                "اطلاعات داخل لایسنس نامعتبر است.");
        }

        if (payload is null)
        {
            return new LicenseVerificationResult(
                LicenseValidationState.InvalidFormat,
                null,
                "اطلاعات داخل لایسنس خالی است.");
        }

        if (!HardwareFingerprintProvider.MatchesHardwareStrict(payload.HwHashes, currentHardware))
        {
            return new LicenseVerificationResult(
                LicenseValidationState.HardwareMismatch,
                payload,
                "این لایسنس متعلق به این سیستم نیست (کپی غیرمجاز روی سیستم دیگر مسدود شد).");
        }

        if (payload.ExpiresAt.HasValue)
        {
            var remaining = payload.ExpiresAt.Value - utcNow;
            var days = (int)Math.Ceiling(remaining.TotalDays);
            if (remaining < TimeSpan.FromDays(-7))
            {
                return new LicenseVerificationResult(
                    LicenseValidationState.Expired,
                    payload,
                    "اعتبار لایسنس به پایان رسیده است.",
                    0);
            }

            if (remaining < TimeSpan.Zero)
            {
                return new LicenseVerificationResult(
                    LicenseValidationState.GracePeriodReadOnly,
                    payload,
                    "اعتبار لایسنس منقضی شده است؛ نرم‌افزار در حالت فقط‌خواندنی (دوره ارفاق ۷ روزه) قرار دارد.",
                    0);
            }

            if (days <= 14)
            {
                return new LicenseVerificationResult(
                    LicenseValidationState.ExpiringSoon,
                    payload,
                    $"تنها {days} روز تا پایان اعتبار لایسنس باقی مانده است.",
                    days);
            }

            return new LicenseVerificationResult(
                LicenseValidationState.Valid,
                payload,
                "لایسنس معتبر است.",
                days);
        }

        return new LicenseVerificationResult(
            LicenseValidationState.Valid,
            payload,
            "لایسنس دائمی و معتبر است.");
    }

    public static string SignPayload(LicensePayload payload, byte[] ed25519PrivateKeyBytes)
    {
        var privateKey = new Ed25519PrivateKeyParameters(ed25519PrivateKeyBytes, 0);
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOptions));
        var signer = new Ed25519Signer();
        signer.Init(true, privateKey);
        signer.BlockUpdate(payloadBytes, 0, payloadBytes.Length);
        var signature = signer.GenerateSignature();
        return $"{Prefix}{HardwareFingerprintProvider.Base64UrlEncode(payloadBytes)}.{HardwareFingerprintProvider.Base64UrlEncode(signature)}";
    }

    public static (byte[] PrivateKey, byte[] PublicKey) GenerateKeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = gen.GenerateKeyPair();
        var priv = ((Ed25519PrivateKeyParameters)pair.Private).GetEncoded();
        var pub = ((Ed25519PublicKeyParameters)pair.Public).GetEncoded();
        return (priv, pub);
    }
}
