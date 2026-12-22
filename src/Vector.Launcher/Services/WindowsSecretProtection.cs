using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Vector.Launcher.Services;

/// <summary>
/// Protects publication owner keys with Windows DPAPI for the current Windows user.
/// </summary>
internal static class WindowsSecretProtection
{
    private const uint CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob input,
        string? description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob output);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr memory);

    public static string Protect(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var clearBytes = Encoding.UTF8.GetBytes(value);
        try
        {
            return Convert.ToBase64String(Transform(clearBytes, protect: true));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clearBytes);
        }
    }

    public static string Unprotect(string protectedValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(protectedValue);
        byte[] encrypted;
        try
        {
            encrypted = Convert.FromBase64String(protectedValue);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Ключ публикации повреждён.", ex);
        }

        var clearBytes = Transform(encrypted, protect: false);
        try
        {
            return Encoding.UTF8.GetString(clearBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clearBytes);
            CryptographicOperations.ZeroMemory(encrypted);
        }
    }

    private static byte[] Transform(byte[] inputBytes, bool protect)
    {
        if (inputBytes.Length == 0)
            throw new ArgumentException("Нельзя защитить пустое значение.", nameof(inputBytes));

        var inputPointer = Marshal.AllocHGlobal(inputBytes.Length);
        Marshal.Copy(inputBytes, 0, inputPointer, inputBytes.Length);
        var input = new DataBlob { Length = inputBytes.Length, Data = inputPointer };
        DataBlob output = default;

        try
        {
            var success = protect
                ? CryptProtectData(ref input, "Vector Launcher publication key",
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output);

            if (!success)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, output.Length);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inputPointer);
            if (output.Data != IntPtr.Zero)
                LocalFree(output.Data);
        }
    }
}
