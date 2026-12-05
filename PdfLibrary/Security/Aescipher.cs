using System.Security.Cryptography;

namespace PdfLibrary.Security;

/// <summary>
/// AES cipher implementation for PDF decryption (V=4 and V=5).
/// Uses .NET's built-in AES implementation in CBC mode.
/// </summary>
internal static class AesCipher
{
    /// <summary>
    /// Decrypts data using AES-CBC.
    /// For PDF encryption, the IV is the first 16 bytes of the encrypted data.
    /// </summary>
    /// <param name="key">AES key (16 bytes for AES-128, 32 bytes for AES-256)</param>
    /// <param name="data">Encrypted data (IV + ciphertext)</param>
    /// <param name="removePadding">Strip PKCS#7 padding from the plaintext. True for object strings/streams
    /// (padded per ISO 32000). MUST be false when decrypting the raw 32-byte V=5 file key from /UE or /OE
    /// (Algorithm 2.A: "AES-256, CBC, no padding") — otherwise a random key byte that coincidentally looks
    /// like valid padding gets stripped, truncating the key to an invalid size.</param>
    /// <returns>Decrypted data</returns>
    public static byte[] Decrypt(byte[] key, byte[] data, bool removePadding = true)
    {
        if (data.Length < 16)
            return data; // Too short to contain IV, return as-is

        // Extract IV (first 16 bytes) and ciphertext
        var iv = new byte[16];
        Array.Copy(data, 0, iv, 0, 16);

        int ciphertextLength = data.Length - 16;
        if (ciphertextLength == 0)
            return []; // No actual data after IV

        var ciphertext = new byte[ciphertextLength];
        Array.Copy(data, 16, ciphertext, 0, ciphertextLength);

        byte[] decrypted;
        if (OperatingSystem.IsBrowser())
        {
            decrypted = ManagedAes.DecryptCbcNoPadding(key, iv, ciphertext);
        }
        else
        {
            using var aes = Aes.Create();
            aes.Key = key;
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.None; // PDF handles padding manually

            using ICryptoTransform decryptor = aes.CreateDecryptor();

            // AES requires input to be multiple of block size
            // If not, we need to pad it (this shouldn't happen with valid PDF data)
            int paddedLength = (ciphertext.Length + 15) / 16 * 16;
            if (paddedLength != ciphertext.Length)
            {
                var padded = new byte[paddedLength];
                Array.Copy(ciphertext, padded, ciphertext.Length);
                ciphertext = padded;
            }

            decrypted = decryptor.TransformFinalBlock(ciphertext, 0, ciphertext.Length);
        }

        // Remove PKCS#7 padding if present (object data); never for the raw file key (see removePadding).
        return removePadding ? RemovePkcs7Padding(decrypted) : decrypted;
    }

    /// <summary>
    /// Removes PKCS#7 padding from decrypted data.
    /// </summary>
    private static byte[] RemovePkcs7Padding(byte[] data)
    {
        if (data.Length == 0)
            return data;

        int paddingLength = data[data.Length - 1];

        // Validate padding
        if (paddingLength < 1 || paddingLength > 16 || paddingLength > data.Length)
            return data; // Invalid padding, return as-is

        // Verify all padding bytes are correct
        for (int i = data.Length - paddingLength; i < data.Length; i++)
        {
            if (data[i] != paddingLength)
                return data; // Invalid padding
        }

        var result = new byte[data.Length - paddingLength];
        Array.Copy(data, result, result.Length);
        return result;
    }

    /// <summary>
    /// Encrypts data using AES-CBC with PKCS#7 padding.
    /// Returns IV + ciphertext (IV is first 16 bytes).
    /// </summary>
    /// <param name="key">AES key (16 bytes for AES-128, 32 bytes for AES-256)</param>
    /// <param name="data">Plaintext data to encrypt</param>
    /// <param name="iv">Optional IV (16 bytes). If null, a random IV is generated.</param>
    /// <returns>IV + ciphertext</returns>
    public static byte[] Encrypt(byte[] key, byte[] data, byte[]? iv = null)
    {
        if (iv is not null && iv.Length != 16)
            throw new ArgumentException("IV must be 16 bytes", nameof(iv));

        byte[] actualIv;
        byte[] ciphertext;
        if (OperatingSystem.IsBrowser())
        {
            actualIv = new byte[16];
            if (iv is not null)
                Array.Copy(iv, actualIv, 16);
            else
                RandomNumberGenerator.Fill(actualIv);

            ciphertext = ManagedAes.EncryptCbcPkcs7(key, actualIv, data);
        }
        else
        {
            using var aes = Aes.Create();
            aes.Key = key;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            if (iv is not null)
                aes.IV = iv;
            else
                aes.GenerateIV();

            actualIv = aes.IV;
            using ICryptoTransform encryptor = aes.CreateEncryptor();
            ciphertext = encryptor.TransformFinalBlock(data, 0, data.Length);
        }

        // Prepend IV to ciphertext
        var result = new byte[16 + ciphertext.Length];
        Array.Copy(actualIv, 0, result, 0, 16);
        Array.Copy(ciphertext, 0, result, 16, ciphertext.Length);

        return result;
    }

    /// <summary>
    /// Encrypts data using AES-CBC without prepending IV.
    /// Used for encrypting file encryption keys where IV is all zeros.
    /// </summary>
    public static byte[] EncryptNoPrependIV(byte[] key, byte[] data, byte[] iv)
    {
        if (OperatingSystem.IsBrowser())
            return ManagedAes.EncryptCbcNoPadding(key, iv, data);

        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;

        // Pad data to block size if needed
        int paddedLength = (data.Length + 15) / 16 * 16;
        byte[] paddedData = data;
        if (paddedLength != data.Length)
        {
            paddedData = new byte[paddedLength];
            Array.Copy(data, paddedData, data.Length);
        }

        using ICryptoTransform encryptor = aes.CreateEncryptor();
        return encryptor.TransformFinalBlock(paddedData, 0, paddedData.Length);
    }

    /// <summary>
    /// Computes SHA-256 hash (used in V=5 encryption).
    /// </summary>
    public static byte[] Sha256(byte[] data)
    {
        return SHA256.HashData(data);
    }

    /// <summary>
    /// Computes SHA-384 hash (used in V=5 encryption).
    /// </summary>
    public static byte[] Sha384(byte[] data)
    {
        return SHA384.HashData(data);
    }

    /// <summary>
    /// Computes SHA-512 hash (used in V=5 encryption).
    /// </summary>
    public static byte[] Sha512(byte[] data)
    {
        return SHA512.HashData(data);
    }
}
