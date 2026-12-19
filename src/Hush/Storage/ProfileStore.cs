using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Hush.Dictation;

namespace Hush.Storage;

internal sealed record Profile(Preferences Preferences, Transcript[] History)
{
    public static Profile Empty => new(new Preferences(), []);

    public bool IsValid() => Preferences?.IsValid() == true
        && History is { Length: <= Transcript.Capacity }
        && (Preferences.RememberHistory || History.Length == 0)
        && History.All(entry => entry?.IsValid() == true);
}

// One encrypted, atomic snapshot. A single running instance owns this profile.
internal sealed class ProfileStore(string directory)
{
    private readonly string _path = Path.Combine(directory, "profile-v1.dat");
    private const int MaxBytes = 8 * 1024 * 1024;

    public Profile Load()
    {
        try
        {
            using var file = File.OpenRead(_path);
            if (file.Length > MaxBytes)
                throw new InvalidDataException("Profile exceeds size limit.");
            byte[] encrypted = new byte[(int)file.Length];
            file.ReadExactly(encrypted);
            var bytes = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            var profile = JsonSerializer.Deserialize<Profile>(bytes);
            return profile?.IsValid() == true ? profile : throw new InvalidDataException("Invalid profile.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Profile.Empty;
        }
    }

    public void Save(Preferences preferences, Transcript[] history)
    {
        var profile = new Profile(preferences, preferences.RememberHistory ? history : []);
        if (!profile.IsValid())
            throw new InvalidDataException("Invalid settings or history.");

        var bytes = JsonSerializer.SerializeToUtf8Bytes(profile);
        var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        if (encrypted.Length > MaxBytes)
            throw new InvalidDataException("Profile exceeds size limit.");

        Directory.CreateDirectory(directory);
        var temporary = _path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(encrypted);
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, _path, overwrite: true);
    }
}
