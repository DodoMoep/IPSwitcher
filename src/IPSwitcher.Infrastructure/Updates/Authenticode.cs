using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace IPSwitcher.Infrastructure.Updates;

/// <summary>Checks the digital signature of a program as Windows does.</summary>
internal static partial class Authenticode
{
    private const uint NoUserInterface = 2;
    private const uint NoRevocationCheck = 0;
    private const uint ChoiceFile = 1;
    private const uint StateIgnore = 0;

    /// <summary>WINTRUST_ACTION_GENERIC_VERIFY_V2.</summary>
    private static readonly Guid _verifyAction = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

    /// <returns>Subject of the certificate, or null if the file has no embedded signature that Windows trusts.</returns>
    public static string? GetTrustedPublisher(string path)
    {
        if (!IsTrusted(path))
        {
            return null;
        }

        try
        {
            // The recommended replacement reads certificate files only, not the signature of a program.
#pragma warning disable SYSLIB0057
            using var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return certificate.Subject;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static unsafe bool IsTrusted(string path)
    {
        fixed (char* pathPointer = path)
        {
            var file = new FileInfoData { Size = (uint)sizeof(FileInfoData), Path = pathPointer };
            var data = new TrustData
            {
                Size = (uint)sizeof(TrustData),
                UserInterface = NoUserInterface,
                RevocationChecks = NoRevocationCheck,
                UnionChoice = ChoiceFile,
                File = &file,
                StateAction = StateIgnore,
            };
            return WinVerifyTrust(-1, in _verifyAction, ref data) == 0;
        }
    }

    [LibraryImport("wintrust.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int WinVerifyTrust(nint window, in Guid action, ref TrustData data);

    /// <summary>WINTRUST_FILE_INFO from wintrust.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FileInfoData
    {
        public uint Size;
        public char* Path;
        public nint File;
        public Guid* KnownSubject;
    }

    /// <summary>WINTRUST_DATA from wintrust.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TrustData
    {
        public uint Size;
        public nint PolicyCallbackData;
        public nint SipClientData;
        public uint UserInterface;
        public uint RevocationChecks;
        public uint UnionChoice;
        public FileInfoData* File;
        public uint StateAction;
        public nint StateHandle;
        public char* UrlReference;
        public uint ProviderFlags;
        public uint UserInterfaceContext;
        public nint SignatureSettings;
    }
}
