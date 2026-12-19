using System;
using System.IO;
using System.Security.Cryptography;

namespace Hush;

internal static class ModelIntegrity
{
    public static string Hash(string path)
    {
        // Buffer sequential reads to avoid small disk requests on large model files.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1024 * 1024, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
