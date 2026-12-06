using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Aria.Application.Abstractions;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace Aria.Infrastructure.Security;

public sealed class Argon2PasswordHasher : IPasswordHasher
{
    private const int SaltLength = 16;
    private const int HashLength = 32;
    private const int Iterations = 3;
    private const int MemoryKb = 32768; // 32 MB
    private const int Parallelism = 1;

    public string Hash(string plainText)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var hash = Compute(plainText, salt);
        return $"argon2id$v1${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public bool Verify(string plainText, string hash)
    {
        var parts = hash.Split('$');
        if (parts.Length != 4 || parts[0] != "argon2id")
            return false;

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Compute(plainText, salt);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch
        {
            return false;
        }
    }

    private static byte[] Compute(string plainText, byte[] salt)
    {
        var builder = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
            .WithVersion(Argon2Parameters.Version13)
            .WithIterations(Iterations)
            .WithMemoryAsKB(MemoryKb)
            .WithParallelism(Parallelism)
            .WithSalt(salt);

        var generator = new Argon2BytesGenerator();
        generator.Init(builder.Build());
        var result = new byte[HashLength];
        generator.GenerateBytes(Encoding.UTF8.GetBytes(plainText), result);
        return result;
    }
}

public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AriaRestaurant.SecretProtector.V1");
    private static readonly byte[] FallbackKey = SHA256.HashData(
        Encoding.UTF8.GetBytes($"AriaDevFallback:{Environment.MachineName}:{Environment.UserName}"));

    public string Protect(string plainText)
    {
        var raw = Encoding.UTF8.GetBytes(plainText);
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
#pragma warning disable CA1416
            var encrypted = ProtectedData.Protect(raw, Entropy, DataProtectionScope.LocalMachine);
            return $"dpapi:{Convert.ToBase64String(encrypted)}";
#pragma warning restore CA1416
        }

        // Cross-platform AES-GCM fallback for macOS/Linux development & CI
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[raw.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(FallbackKey, 16);
        aes.Encrypt(nonce, raw, cipher, tag);
        var combined = new byte[nonce.Length + tag.Length + cipher.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, combined, nonce.Length, tag.Length);
        Buffer.BlockCopy(cipher, 0, combined, nonce.Length + tag.Length, cipher.Length);
        return $"aesgcm:{Convert.ToBase64String(combined)}";
    }

    public string Unprotect(string protectedText)
    {
        if (protectedText.StartsWith("dpapi:", StringComparison.Ordinal) && RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
#pragma warning disable CA1416
            var bytes = Convert.FromBase64String(protectedText[6..]);
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.LocalMachine));
#pragma warning restore CA1416
        }

        if (protectedText.StartsWith("aesgcm:", StringComparison.Ordinal))
        {
            var combined = Convert.FromBase64String(protectedText[7..]);
            var nonce = combined.AsSpan(0, 12);
            var tag = combined.AsSpan(12, 16);
            var cipher = combined.AsSpan(28);
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(FallbackKey, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }

        throw new InvalidOperationException("Unsupported secret format.");
    }
}
