using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace HighlightActions.App;

/// <summary>A folder other accounts cannot open. The permissions of TEMP and AppData are looser on some PCs, so nothing is inherited.</summary>
internal static class PrivateFolder
{
    private const int ErrorAlreadyExists = 183;
    private const int ErrorAccessDenied = 5;
    private const uint ReadControl = 0x00020000;
    private const uint WriteDac = 0x00040000;
    private const uint WriteOwner = 0x00080000;
    private const uint FileShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeReparsePoint = 0x400;
    private const uint SeFileObject = 1;
    private const uint OwnerSecurityInformation = 0x00000001;
    private const uint DaclSecurityInformation = 0x00000004;
    private const uint ProtectedDaclSecurityInformation = 0x80000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int Length;
        public nint SecurityDescriptor;
        public bool InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public uint Low, High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes;
        public FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh, FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateDirectoryW(string path, ref SECURITY_ATTRIBUTES security);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out BY_HANDLE_FILE_INFORMATION info);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetSecurityDescriptorDacl(nint sd, out bool present, out nint dacl, out bool defaulted);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetSecurityDescriptorOwner(nint sd, out nint owner, out bool defaulted);

    [DllImport("advapi32.dll")]
    private static extern uint SetSecurityInfo(SafeFileHandle handle, uint objectType, uint securityInfo, nint owner, nint group, nint dacl, nint sacl);

    /// <summary>Creates the folder, or takes over and locks down one that is already there.</summary>
    public static void Prepare(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(user);
        foreach (var who in new[] { user, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
            security.AddAccessRule(new(who, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));

        var fullPath = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
            if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"{parent} is a link to another folder. Delete it and try again.");
        }

        var sdBytes = security.GetSecurityDescriptorBinaryForm();
        var pinned = GCHandle.Alloc(sdBytes, GCHandleType.Pinned);
        try
        {
            var sdPtr = pinned.AddrOfPinnedObject();
            var attrs = new SECURITY_ATTRIBUTES { Length = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), SecurityDescriptor = sdPtr };
            if (CreateDirectoryW(fullPath, ref attrs)) return;
            var createError = Marshal.GetLastWin32Error();
            if (createError != ErrorAlreadyExists) throw new Win32Exception(createError);

            var hasWriteOwner = true;
            var handle = CreateFileW(fullPath, ReadControl | WriteDac | WriteOwner, FileShareAll, 0, OpenExisting,
                FileFlagOpenReparsePoint | FileFlagBackupSemantics, 0);
            if (handle.IsInvalid)
            {
                var openError = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (openError != ErrorAccessDenied) throw new Win32Exception(openError);
                // Existing folders without WRITE_OWNER can still have their DACL updated when permitted.
                hasWriteOwner = false;
                handle = CreateFileW(fullPath, ReadControl | WriteDac, FileShareAll, 0, OpenExisting,
                    FileFlagOpenReparsePoint | FileFlagBackupSemantics, 0);
                if (handle.IsInvalid)
                {
                    var retryError = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    throw new Win32Exception(retryError);
                }
            }

            using (handle)
            {
                if (!GetFileInformationByHandle(handle, out var info)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if ((info.FileAttributes & FileAttributeReparsePoint) != 0)
                    throw new IOException($"{fullPath} is a link to another folder. Delete it and try again.");
                if ((info.FileAttributes & FileAttributeDirectory) == 0)
                    throw new IOException($"{fullPath} is not a folder.");

                if (!GetSecurityDescriptorDacl(sdPtr, out var daclPresent, out var dacl, out _) || !daclPresent)
                    throw new InvalidOperationException("Failed to build folder permissions.");
                var securityInfo = DaclSecurityInformation | ProtectedDaclSecurityInformation;
                nint owner = 0;
                if (hasWriteOwner && GetSecurityDescriptorOwner(sdPtr, out owner, out _) && owner != 0)
                    securityInfo |= OwnerSecurityInformation;
                var status = SetSecurityInfo(handle, SeFileObject, securityInfo, owner, 0, dacl, 0);
                if (status != 0) throw new Win32Exception(unchecked((int)status));
            }
        }
        finally { pinned.Free(); }
    }
}
