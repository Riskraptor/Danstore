#if WINDOWS
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using DanStore.Core;

namespace DanStore.App.Platform;

/// <summary>
/// Who signed a program, as Windows sees it: the name on a code signature
/// Windows accepts (the file unchanged since it was signed, by a certificate
/// it trusts), or null.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class Authenticode
{
    public static string? SignerOf(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            if (!IsTrusted(path)) return null;
#pragma warning disable SYSLIB0057 // Reads the signer from the file's signature, which WinVerifyTrust just checked.
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false) is { Length: > 0 } name ? name : null;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't read the signature of {Path.GetFileName(path)}: {ex.Message}");
            return null;
        }
    }

    private static unsafe bool IsTrusted(string path)
    {
        fixed (char* file = path)
        {
            var fileInfo = new FileInfo { Size = (uint)sizeof(FileInfo), FilePath = file };
            var data = new TrustData
            {
                Size = (uint)sizeof(TrustData),
                UIChoice = NoUI,
                // Offline and quick: the certificate and its timestamp are
                // checked, not whether it was revoked since.
                RevocationChecks = RevokeNone,
                UnionChoice = ChoiceFile,
                File = &fileInfo,
                StateAction = StateVerify,
                ProviderFlags = CacheOnlyUrlRetrieval | RevocationCheckNone,
            };
            var action = GenericVerifyV2;
            var result = WinVerifyTrust(-1, &action, &data);
            data.StateAction = StateClose;
            _ = WinVerifyTrust(-1, &action, &data);
            return result == 0;
        }
    }

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
    private const uint NoUI = 2, RevokeNone = 0, ChoiceFile = 1, StateVerify = 1, StateClose = 2;
    private const uint CacheOnlyUrlRetrieval = 0x1000, RevocationCheckNone = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FileInfo
    {
        public uint Size;
        public char* FilePath;
        public nint FileHandle;
        public Guid* KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TrustData
    {
        public uint Size;
        public nint PolicyCallbackData;
        public nint SipClientData;
        public uint UIChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public FileInfo* File;
        public uint StateAction;
        public nint StateData;
        public char* UrlReference;
        public uint ProviderFlags;
        public uint UIContext;
        public nint SignatureSettings;
    }

    [LibraryImport("wintrust.dll")]
    private static unsafe partial int WinVerifyTrust(nint window, Guid* action, TrustData* data);
}
#endif
