using System.Security.Cryptography;

namespace HktReview.IO;

public static class HintsFingerprint
{
    public static string Sha256Hex(string path)
    {
        var hash = SHA256.HashData(File.ReadAllBytes(path));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
