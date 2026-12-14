using System.Security.Cryptography;
using System.Text.Json;

namespace TurtleDesk;

public sealed record IgProfile(string Name, IgOptions Options);

public sealed class IgProfileVault(IWebHostEnvironment host)
{
    private readonly string path = Path.Combine(host.ContentRootPath, "Data", "ig-profiles.vault");
    private readonly SemaphoreSlim gate = new(1, 1);
    private const int SaltSize = 16, NonceSize = 12, TagSize = 16;
    public bool Exists => File.Exists(path);

    public async Task<string[]> ListAsync(string passphrase) =>
        (await ReadAsync(passphrase)).Select(p => p.Name).ToArray();

    public async Task<IgProfile?> FindAsync(string name, string passphrase) =>
        (await ReadAsync(passphrase)).FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public async Task SaveAsync(IgProfile profile, string passphrase)
    {
        await gate.WaitAsync();
        try
        {
            var entries = (await ReadCoreAsync(passphrase)).Where(p =>
                !string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            entries.Add(profile);
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(entries.OrderBy(p => p.Name));
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
            byte[] tag = new byte[TagSize];
            byte[] ciphertext = new byte[data.Length];
            byte[] key = Key(passphrase, salt);
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Encrypt(nonce, data, ciphertext, tag);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                string temp = path + ".tmp";
                try
                {
                    await File.WriteAllBytesAsync(temp, [..salt, ..nonce, ..tag, ..ciphertext]);
                    File.Move(temp, path, overwrite: true);
                }
                finally { File.Delete(temp); }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
                CryptographicOperations.ZeroMemory(data);
            }
        }
        finally { gate.Release(); }
    }

    private async Task<IgProfile[]> ReadAsync(string passphrase)
    {
        await gate.WaitAsync();
        try { return await ReadCoreAsync(passphrase); }
        finally { gate.Release(); }
    }

    private async Task<IgProfile[]> ReadCoreAsync(string passphrase)
    {
        if (passphrase.Length is < 12 or > 256)
            throw new InvalidDataException("Use a vault passphrase between 12 and 256 characters.");
        if (!File.Exists(path))
            return [];

        var buffer = await File.ReadAllBytesAsync(path);
        int header = SaltSize + NonceSize + TagSize;
        if (buffer.Length <= header)
            throw new InvalidDataException("The IG account vault is unreadable.");
        byte[] key = Key(passphrase, buffer.AsSpan(0, SaltSize));
        byte[] data = new byte[buffer.Length - header];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(buffer.AsSpan(SaltSize, NonceSize), buffer.AsSpan(header),
                buffer.AsSpan(SaltSize + NonceSize, TagSize), data);
            return JsonSerializer.Deserialize<IgProfile[]>(data) ?? [];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(data);
        }
    }

    private static byte[] Key(string passphrase, ReadOnlySpan<byte> salt) =>
        Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 600_000, HashAlgorithmName.SHA256, 32);
}
