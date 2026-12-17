/* Copyright (c) FufuLauncher Dev Team. Licensed under the MIT License. */
using System.IO;
using System.Security.Cryptography;

namespace Updater;

internal static class InstallerIntegrity
{
    internal static bool VerifyFileSha256(string filePath, string? expectedSha256)
    {
        if (string.IsNullOrEmpty(expectedSha256))
            return false;

        try
        {
            using var stream = File.OpenRead(filePath);
            return Convert.ToHexString(SHA256.HashData(stream)).Equals(expectedSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
