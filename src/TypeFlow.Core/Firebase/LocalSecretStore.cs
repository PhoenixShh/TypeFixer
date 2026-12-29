using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TypeFlow.Core;

/// <summary>
/// DPAPI-backed storage for small local secrets (Firebase refresh token, cached sync key,
/// BYOK Gemini key). Values are tied to the current Windows user; nothing is written to
/// settings.json or logs.
/// </summary>
public static class LocalSecretStore
{
    private const int MaxSecretBytes = 8 * 1024 * 1024;
    private static readonly Regex FileNamePattern = new(@"^[A-Za-z0-9._-]{1,64}$", RegexOptions.Compiled);

    public static bool Save(string fileName, string scope, byte[] data)
    {
        if (!IsValidName(fileName, scope) || data is null || data.Length > MaxSecretBytes) return false;
        try
        {
            AppPaths.EnsureDirectory();
            string path = Path.Combine(AppPaths.DataDirectory, fileName);
            AtomicFile.WriteAllBytes(path, Protect(data, scope));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static byte[]? Load(string fileName, string scope)
    {
        if (!IsValidName(fileName, scope)) return null;
        try
        {
            string path = Path.Combine(AppPaths.DataDirectory, fileName);
            if (!File.Exists(path)) return null;
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaxSecretBytes + 4096) return null;
            return Unprotect(File.ReadAllBytes(path), scope);
        }
        catch
        {
            return null;
        }
    }

    public static void Delete(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !FileNamePattern.IsMatch(fileName)) return;
        try
        {
            string path = Path.Combine(AppPaths.DataDirectory, fileName);
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best effort only.
        }
    }

    public static byte[] Protect(byte[] data, string scope)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Dpapi.Transform(data, Entropy(scope), protect: true);
    }

    public static byte[] Unprotect(byte[] data, string scope)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Dpapi.Transform(data, Entropy(scope), protect: false);
    }

    private static bool IsValidName(string fileName, string scope) =>
        !string.IsNullOrWhiteSpace(scope) && !string.IsNullOrWhiteSpace(fileName) && FileNamePattern.IsMatch(fileName);

    private static byte[] Entropy(string scope) => Encoding.UTF8.GetBytes("TypeFixer." + scope.Trim() + ".v1");

    private static class Dpapi
    {
        private const int CryptProtectUiForbidden = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int Size;
            public IntPtr Data;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy,
            IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy,
            IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        [DllImport("kernel32.dll", EntryPoint = "RtlZeroMemory")]
        private static extern void RtlZeroMemory(IntPtr destination, UIntPtr length);

        private static void ZeroBuffer(IntPtr ptr, int length)
        {
            if (ptr == IntPtr.Zero || length <= 0) return;
            try
            {
                RtlZeroMemory(ptr, (UIntPtr)(uint)length);
            }
            catch
            {
                for (int i = 0; i < length; i++) Marshal.WriteByte(ptr, i, 0);
            }
        }

        public static byte[] Transform(byte[] data, byte[] entropyBytes, bool protect)
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("DPAPI is only available on Windows.");
            IntPtr dataPtr = Marshal.AllocHGlobal(Math.Max(1, data.Length));
            IntPtr entropyPtr = Marshal.AllocHGlobal(Math.Max(1, entropyBytes.Length));
            DataBlob output = default;
            try
            {
                Marshal.Copy(data, 0, dataPtr, data.Length);
                Marshal.Copy(entropyBytes, 0, entropyPtr, entropyBytes.Length);
                var input = new DataBlob { Size = data.Length, Data = dataPtr };
                var entropy = new DataBlob { Size = entropyBytes.Length, Data = entropyPtr };
                bool ok = protect
                    ? CryptProtectData(ref input, "TypeFixer Secure Store", ref entropy, IntPtr.Zero, IntPtr.Zero,
                        CryptProtectUiForbidden, out output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero,
                        CryptProtectUiForbidden, out output);
                if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
                byte[] result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                if (output.Data != IntPtr.Zero)
                {
                    // The unprotect output is the plaintext secret; wipe it before returning it to the OS.
                    ZeroBuffer(output.Data, output.Size);
                    LocalFree(output.Data);
                }
                // Wipe the plaintext copy in unmanaged memory before freeing it.
                ZeroBuffer(dataPtr, data.Length);
                ZeroBuffer(entropyPtr, entropyBytes.Length);
                Marshal.FreeHGlobal(dataPtr);
                Marshal.FreeHGlobal(entropyPtr);
            }
        }
    }
}
