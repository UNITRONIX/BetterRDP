using BetterRDP.Core;
using BetterRDP.Core.Engine;

namespace BetterRDP.WindowsHost.Engine;

/// <summary>
/// Copies engine payload files into Program Files. Skips identical content; on sharing
/// violations stops TermService (caller-provided unlock) and retries.
/// </summary>
internal static class EngineFileReplace
{
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;
    private const int MaxAttempts = 6;

    /// <summary>
    /// Copies <paramref name="sourcePath"/> over <paramref name="destinationPath"/> unless SHA-256 already matches.
    /// When the destination is locked, invokes <paramref name="unlockForWrite"/> once, then retries.
    /// </summary>
    public static void CopyIfChanged(string sourcePath, string destinationPath, Action unlockForWrite)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(unlockForWrite);

        if (!File.Exists(sourcePath))
        {
            throw new HostOperationException($"Brak pliku źródłowego: {sourcePath}");
        }

        if (FilesHaveSameSha256(sourcePath, destinationPath))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

        var unlocked = false;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                File.Copy(sourcePath, destinationPath, overwrite: true);
                return;
            }
            catch (Exception exception) when (IsSharingOrLockViolation(exception))
            {
                if (!unlocked)
                {
                    unlockForWrite();
                    unlocked = true;
                }

                if (attempt == MaxAttempts)
                {
                    throw new HostOperationException(
                        $"Nie można nadpisać „{Path.GetFileName(destinationPath)}” — plik jest nadal używany "
                        + "(często TermService albo skaner antywirusowy). Zatrzymaj TermService albo uruchom ponownie komputer, potem spróbuj ponownie.",
                        exception);
                }

                Thread.Sleep(TimeSpan.FromMilliseconds(150 * attempt));
            }
        }
    }

    internal static bool FilesHaveSameSha256(string sourcePath, string destinationPath)
    {
        if (!File.Exists(destinationPath))
        {
            return false;
        }

        try
        {
            var sourceHash = EngineIntegrityManifest.ComputeFileSha256Hex(sourcePath);
            var destHash = EngineIntegrityManifest.ComputeFileSha256Hex(destinationPath);
            return string.Equals(sourceHash, destHash, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool IsSharingOrLockViolation(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is IOException io)
            {
                var code = io.HResult & 0xFFFF;
                if (code is ErrorSharingViolation or ErrorLockViolation)
                {
                    return true;
                }

                // Some runtimes wrap Win32 sharing errors without a stable HResult layout.
                if (io.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase)
                    || io.Message.Contains("used by another process", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

        }

        return false;
    }
}
