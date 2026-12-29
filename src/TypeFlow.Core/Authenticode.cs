using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace TypeFlow.Core;

public enum AuthenticodeStatus
{
    Valid,
    NotSigned,
    Untrusted,
    Invalid,
    Unknown
}

public sealed record AuthenticodeResult(AuthenticodeStatus Status, string? Subject, string? Thumbprint, int HResult)
{
    public string DisplayName => Status switch
    {
        AuthenticodeStatus.Valid => "Valid",
        AuthenticodeStatus.NotSigned => "NotSigned",
        AuthenticodeStatus.Untrusted => "Untrusted",
        AuthenticodeStatus.Invalid => "Invalid",
        _ => "Unknown"
    };
}

/// <summary>Offline WinVerifyTrust wrapper used only as an advisory check for downloaded installers.</summary>
public static class AuthenticodeVerifier
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

    private const int TrustENoSig = unchecked((int)0x800B0100);
    private const int TrustESubjectFormUnknown = unchecked((int)0x800B0003);
    private const int TrustEProviderUnknown = unchecked((int)0x800B0001);
    private const int CertEUntrustedRoot = unchecked((int)0x800B0109);
    private const int CertEChaining = unchecked((int)0x800B010A);
    private const int CertEExpired = unchecked((int)0x800B0101);
    private const int CertEWrongUsage = unchecked((int)0x800B0110);
    private const int TrustEExplicitDistrust = unchecked((int)0x800B0111);
    private const int TrustEBadDigest = unchecked((int)0x80096010);
    private const int TrustENoSignature = unchecked((int)0x80096011);

    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint StructSize;
        [MarshalAs(UnmanagedType.LPWStr)] public string FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint StructSize;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProvFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, ref WinTrustData data);

    public static AuthenticodeResult Verify(string path)
    {
        if (!OperatingSystem.IsWindows()) return new AuthenticodeResult(AuthenticodeStatus.Unknown, null, null, 0);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new AuthenticodeResult(AuthenticodeStatus.Unknown, null, null, 0);

        string? subject = null;
        string? thumbprint = null;
        try
        {
            // The loader has no PE-signature equivalent; this API remains the only way to read the signer cert.
#pragma warning disable SYSLIB0057
            using X509Certificate certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            subject = certificate.Subject;
            thumbprint = certificate.GetCertHashString();
        }
        catch
        {
            // Unsigned or unreadable signature: WinVerifyTrust below decides the status.
        }

        int hr;
        IntPtr fileInfoPtr = IntPtr.Zero;
        try
        {
            var fileInfo = new WinTrustFileInfo
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                FilePath = path,
                FileHandle = IntPtr.Zero,
                KnownSubject = IntPtr.Zero
            };
            fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            var data = new WinTrustData
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustData>(),
                UiChoice = WtdUiNone,
                RevocationChecks = WtdRevokeNone,
                UnionChoice = WtdChoiceFile,
                File = fileInfoPtr,
                StateAction = 0,
                ProvFlags = WtdCacheOnlyUrlRetrieval
            };
            Guid action = GenericVerifyV2;
            hr = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
        }
        catch
        {
            return new AuthenticodeResult(AuthenticodeStatus.Unknown, subject, thumbprint, 0);
        }
        finally
        {
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeHGlobal(fileInfoPtr);
        }

        return new AuthenticodeResult(Classify(hr), subject, thumbprint, hr);
    }

    public static AuthenticodeStatus Classify(int hresult)
    {
        if (hresult == 0) return AuthenticodeStatus.Valid;
        return hresult switch
        {
            TrustENoSig or TrustENoSignature or TrustESubjectFormUnknown or TrustEProviderUnknown => AuthenticodeStatus.NotSigned,
            TrustEBadDigest => AuthenticodeStatus.Invalid,
            CertEUntrustedRoot or CertEChaining or CertEExpired or CertEWrongUsage or TrustEExplicitDistrust => AuthenticodeStatus.Untrusted,
            _ => AuthenticodeStatus.Unknown
        };
    }
}
