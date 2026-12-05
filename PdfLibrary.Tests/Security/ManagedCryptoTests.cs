using System.Security.Cryptography;
using System.Text;
using PdfLibrary.Security;
using Xunit;

namespace PdfLibrary.Tests.Security;

public class ManagedCryptoTests
{
    [Theory]
    [InlineData("", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("a", "0cc175b9c0f1b6a831c399e269772661")]
    [InlineData("abc", "900150983cd24fb0d6963f7d28e17f72")]
    [InlineData("message digest", "f96b697d7cb7938d525a2f31aaf161d0")]
    [InlineData("abcdefghijklmnopqrstuvwxyz", "c3fcd3d76192e4007dfb496cca67e13b")]
    public void ManagedMd5_MatchesRfc1321TestVectors(string input, string expectedHex)
    {
        byte[] digest = ManagedMd5.ComputeManaged(Encoding.ASCII.GetBytes(input));
        Assert.Equal(expectedHex, Convert.ToHexString(digest).ToLowerInvariant());
    }

    [Fact]
    public void ManagedMd5_MatchesSystemMd5AcrossArbitraryLengths()
    {
        var rng = new Random(42);
        foreach (int len in new[] { 0, 1, 55, 56, 63, 64, 65, 128, 517 })
        {
            byte[] data = new byte[len];
            rng.NextBytes(data);
            Assert.Equal(MD5.HashData(data), ManagedMd5.ComputeManaged(data));
        }
    }

    [Theory]
    [InlineData(16, 0)]
    [InlineData(16, 1)]
    [InlineData(16, 16)]
    [InlineData(16, 47)]
    [InlineData(32, 0)]
    [InlineData(32, 15)]
    [InlineData(32, 64)]
    public void ManagedAes_CbcPkcs7AndDecrypt_MatchesSystemAes(int keySize, int plaintextLen)
    {
        var rng = new Random(1337 + keySize + plaintextLen);
        byte[] key = new byte[keySize];
        byte[] iv = new byte[16];
        byte[] plaintext = new byte[plaintextLen];
        rng.NextBytes(key);
        rng.NextBytes(iv);
        rng.NextBytes(plaintext);

        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using ICryptoTransform enc = aes.CreateEncryptor();
        byte[] expectedCipher = enc.TransformFinalBlock(plaintext, 0, plaintext.Length);

        byte[] actualCipher = ManagedAes.EncryptCbcPkcs7(key, iv, plaintext);
        Assert.Equal(expectedCipher, actualCipher);

        byte[] decryptedPadded = ManagedAes.DecryptCbcNoPadding(key, iv, actualCipher);
        int pad = decryptedPadded[^1];
        Assert.Equal(plaintext, decryptedPadded.AsSpan(0, decryptedPadded.Length - pad).ToArray());
    }

    [Fact]
    public void ManagedAes_EcbAndNoPadCbc_MatchesSystemAes()
    {
        var rng = new Random(99);
        byte[] key = new byte[32];
        byte[] iv = new byte[16];
        byte[] block = new byte[32];
        rng.NextBytes(key);
        rng.NextBytes(iv);
        rng.NextBytes(block);

        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        using ICryptoTransform cbcEnc = aes.CreateEncryptor();
        Assert.Equal(cbcEnc.TransformFinalBlock(block, 0, block.Length), ManagedAes.EncryptCbcNoPadding(key, iv, block));

        aes.Mode = CipherMode.ECB;
        using ICryptoTransform ecbEnc = aes.CreateEncryptor();
        Assert.Equal(ecbEnc.TransformFinalBlock(block, 0, block.Length), ManagedAes.EncryptEcbNoPadding(key, block));
    }
}
