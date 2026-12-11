using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace CloudModz.Update;

/// <summary>
/// Comprueba la firma Authenticode de un ejecutable con WinVerifyTrust, la misma API que usa
/// Windows al abrir un archivo. Acepta firmas incrustadas y firmas de catálogo, y no consulta
/// la red (solo caché local) para que funcione sin conexión.
/// </summary>
public static class SignatureVerifier
{
    private const int WtdUiNone = 2;
    private const int WtdChoiceFile = 1;
    private const int WtdRevokeNone = 0;
    private const int WtdStateActionVerify = 1;
    private const int WtdStateActionClose = 2;
    private const int WtdProvFlags = 0x10 | 0x1000; // sin comprobar revocación + solo caché local

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

    public static (SignatureStatus Status, string? Subject, string Detail) Verify(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return (SignatureStatus.Error, null, "El archivo no existe.");
        }

        var fileInfo = new WinTrustFileInfo
        {
            cbStruct = Marshal.SizeOf<WinTrustFileInfo>(),
            pcwszFilePath = path,
            hFile = IntPtr.Zero,
            pgKnownSubject = IntPtr.Zero
        };

        var fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        var dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());

        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            var data = new WinTrustData
            {
                cbStruct = Marshal.SizeOf<WinTrustData>(),
                pPolicyCallbackData = IntPtr.Zero,
                pSIPClientData = IntPtr.Zero,
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeNone,
                dwUnionChoice = WtdChoiceFile,
                pFile = fileInfoPtr,
                dwStateAction = WtdStateActionVerify,
                hWVTStateData = IntPtr.Zero,
                pwszURLReference = IntPtr.Zero,
                dwProvFlags = WtdProvFlags,
                dwUIContext = 0,
                pSignatureSettings = IntPtr.Zero
            };

            Marshal.StructureToPtr(data, dataPtr, false);

            var result = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, dataPtr);

            data = Marshal.PtrToStructure<WinTrustData>(dataPtr);
            data.dwStateAction = WtdStateActionClose;
            Marshal.StructureToPtr(data, dataPtr, false);
            WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, dataPtr);

            var subject = TryGetSubject(path);

            return result switch
            {
                0 => (SignatureStatus.Trusted, subject,
                    "Firma verificada y cadena de confianza correcta" + (subject is null ? "." : $": {subject}.")),
                0x800B0100 => (SignatureStatus.NotSigned, null, $"El archivo no tiene firma de confianza de Windows (0x{result:X8})."),
                0x800B0111 => (SignatureStatus.Untrusted, subject, "La firma fue revocada o está explícitamente rechazada."),
                0x800B0109 => (SignatureStatus.Untrusted, subject, "La cadena de certificados no llega a una entidad de confianza."),
                _ => (SignatureStatus.Untrusted, subject, $"Windows no confía en la firma (0x{result:X8}).")
            };
        }
        catch (Exception ex)
        {
            return (SignatureStatus.Error, null, "No se pudo comprobar la firma: " + ex.Message);
        }
        finally
        {
            Marshal.FreeHGlobal(dataPtr);
            Marshal.FreeHGlobal(fileInfoPtr);
        }
    }

    private static string? TryGetSubject(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // única ruta administrada para leer el certificado incrustado de un PE
            using var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            using var loaded = X509CertificateLoader.LoadCertificate(certificate.Export(X509ContentType.Cert));
            return loaded.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch
        {
            return null;
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public int cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public int cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public int dwUIChoice;
        public int fdwRevocationChecks;
        public int dwUnionChoice;
        public IntPtr pFile;
        public int dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public int dwProvFlags;
        public int dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
