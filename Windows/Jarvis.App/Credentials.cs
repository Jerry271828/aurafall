using System.Runtime.InteropServices;
using System.Text;
using Jarvis.Core;

namespace Jarvis.App;

/// Secrets in Windows' own Credential Manager, encrypted for this user. They can be seen and removed there too, under "Jarvis: …".
internal sealed class Credentials(string prefix = "Jarvis: ") : IKeyStore
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags, Type;
        public nint Target, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME Written;
        public uint Size;
        public nint Secret;
        public uint Persist, AttributeCount;
        public nint Attributes, Alias, User;
    }
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredRead(string target, uint type, uint flags, out nint credential);
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredWrite(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32.dll")] private static extern void CredFree(nint credential);
    private const uint Generic = 1, ThisPc = 2;

    public string? Read(string account)
    {
        if (!CredRead(prefix + account, Generic, 0, out var found)) return null;
        try
        {
            var c = Marshal.PtrToStructure<Credential>(found);
            if (c.Size == 0) return null;
            var bytes = new byte[c.Size];
            Marshal.Copy(c.Secret, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally { CredFree(found); }
    }

    public void Save(string account, string? key)
    {
        if (string.IsNullOrEmpty(key)) { CredDelete(prefix + account, Generic, 0); return; }
        var bytes = Encoding.UTF8.GetBytes(key);
        nint secret = Marshal.AllocHGlobal(bytes.Length), target = Marshal.StringToHGlobalUni(prefix + account), user = Marshal.StringToHGlobalUni("Jarvis");
        try
        {
            Marshal.Copy(bytes, 0, secret, bytes.Length);
            var c = new Credential { Type = Generic, Target = target, User = user, Secret = secret, Size = (uint)bytes.Length, Persist = ThisPc };
            if (!CredWrite(ref c, 0)) throw new ToolException($"Windows couldn't keep the key (error {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            for (int i = 0; i < bytes.Length; i++) Marshal.WriteByte(secret, i, 0);
            Marshal.FreeHGlobal(secret);
            Marshal.FreeHGlobal(target);
            Marshal.FreeHGlobal(user);
        }
    }
}
