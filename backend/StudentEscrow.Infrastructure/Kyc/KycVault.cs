using System.Security.Cryptography;
using System.Text;
using StudentEscrow.Application.Kyc;

namespace StudentEscrow.Infrastructure.Kyc;

// Keeps CCCD and face images only until the attempt is decided (plan 12.5): AES-256-GCM files under StorageDirectory,
// bound to the attempt and image name so a swapped file fails to decrypt. The CCCD number is kept only as an HMAC.
public sealed class KycVault
{
    private const byte Version = 1;
    private const int NonceSize = 12, TagSize = 16;
    private readonly byte[] imageKey, hmacKey;
    private readonly string root;

    public KycVault(byte[] imageKey, byte[] hmacKey, string root)
    {
        if (imageKey.Length != 32 || hmacKey.Length != 32) throw new InvalidOperationException("KYC keys must be exactly 32 bytes.");
        this.imageKey = imageKey;
        this.hmacKey = hmacKey;
        this.root = Path.GetFullPath(root);
    }

    public static KycVault Load(KycSettings settings, bool development) => new(
        Key(settings.ImageKey, settings.ImageKeyFile, "Kyc:ImageKey", development),
        Key(settings.HmacKey, settings.HmacKeyFile, "Kyc:HmacKey", development), settings.StorageDirectory);

    public byte[] Hmac(string cccdNumber) => HMACSHA256.HashData(hmacKey, Encoding.ASCII.GetBytes(cccdNumber));

    // Signs webcam challenge tickets. Derived from the HMAC key so no third key file is needed, and kept apart from CCCD hashes.
    public byte[] LivenessKey => HMACSHA256.HashData(hmacKey, "kyc-liveness-ticket-v1"u8);

    public static bool IsImageName(string name) => name is "front" or "back" or "selfie"
        || (name.StartsWith("frame-", StringComparison.Ordinal) && int.TryParse(name[6..], out var n) && n is >= 1 and <= 8);

    public async Task SaveAsync(Guid submissionId, string name, byte[] image, CancellationToken ct)
    {
        if (!IsImageName(name)) throw new ArgumentException("Unknown KYC image name.", nameof(name));
        var output = new byte[1 + NonceSize + TagSize + image.Length];
        output[0] = Version;
        RandomNumberGenerator.Fill(output.AsSpan(1, NonceSize));
        using (var aes = new AesGcm(imageKey, TagSize))
            aes.Encrypt(output.AsSpan(1, NonceSize), image, output.AsSpan(1 + NonceSize + TagSize), output.AsSpan(1 + NonceSize, TagSize), Context(submissionId, name));
        var directory = Directory(submissionId);
        System.IO.Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(Path.Combine(directory, name + ".bin"), output, ct);
    }

    public async Task<byte[]?> ReadAsync(Guid submissionId, string name, CancellationToken ct)
    {
        if (!IsImageName(name)) return null;
        var path = Path.Combine(Directory(submissionId), name + ".bin");
        if (!File.Exists(path)) return null;
        var stored = await File.ReadAllBytesAsync(path, ct);
        if (stored.Length <= 1 + NonceSize + TagSize || stored[0] != Version) throw new CryptographicException("Unsupported KYC image format.");
        var plain = new byte[stored.Length - 1 - NonceSize - TagSize];
        using var aes = new AesGcm(imageKey, TagSize);
        aes.Decrypt(stored.AsSpan(1, NonceSize), stored.AsSpan(1 + NonceSize + TagSize), stored.AsSpan(1 + NonceSize, TagSize), plain, Context(submissionId, name));
        return plain;
    }

    public IReadOnlyList<string> List(Guid submissionId)
    {
        var directory = Directory(submissionId);
        if (!System.IO.Directory.Exists(directory)) return [];
        return System.IO.Directory.GetFiles(directory, "*.bin").Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Where(IsImageName).Order(StringComparer.Ordinal).ToList();
    }

    // Overwrites before deleting so the plaintext-equivalent ciphertext does not linger in free space longer than needed.
    public void Delete(Guid submissionId)
    {
        var directory = Directory(submissionId);
        if (!System.IO.Directory.Exists(directory)) return;
        foreach (var file in System.IO.Directory.GetFiles(directory))
        {
            try { File.WriteAllBytes(file, new byte[new FileInfo(file).Length]); } catch (IOException) { }
            File.Delete(file);
        }
        System.IO.Directory.Delete(directory, true);
    }

    private string Directory(Guid submissionId) => Path.Combine(root, submissionId.ToString("N"));

    private static byte[] Context(Guid submissionId, string name) => Encoding.UTF8.GetBytes($"kyc|{submissionId:D}|{name}");

    private static byte[] Key(string configured, string file, string setting, bool development)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            try { return Convert.FromBase64String(configured); }
            catch (FormatException exception) { throw new InvalidOperationException($"{setting} must be base64.", exception); }
        }
        if (!development) throw new InvalidOperationException($"Configure {setting} outside Development.");
        if (File.Exists(file)) return Convert.FromBase64String(File.ReadAllText(file).Trim());
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var key = RandomNumberGenerator.GetBytes(32);
        // CreateNew: never overwrite a key that stored images or HMACs depend on.
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, Encoding.ASCII))
            writer.Write(Convert.ToBase64String(key));
        return key;
    }
}
