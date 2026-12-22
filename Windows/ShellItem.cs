using System.Runtime.InteropServices;

namespace StreamyDeckyDuck.Windows;

/// <summary>What Windows knows about a path, shortcut or shell: link.</summary>
/// <param name="AppId">The AppUserModelID, which Windows uses to group taskbar buttons.</param>
/// <param name="Path">The file or folder it stands for, following a shortcut.</param>
internal sealed record ShellItem(string? AppId, string? Path)
{
    private static readonly PropertyKey AppIdKey = new(new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
    private static readonly PropertyKey LinkTargetKey = new(new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), 2);

    public static ShellItem Read(string target)
    {
        var interfaceId = typeof(IShellItem2).GUID;
        SHCreateItemFromParsingName(target, 0, in interfaceId, out var item);
        try
        {
            const int filePath = unchecked((int)0x80058000);
            var path = item.GetString(in LinkTargetKey, out var linkTarget) == 0 ? linkTarget
                : item.GetDisplayName(filePath, out var ownPath) == 0 ? ownPath
                : null;
            return new ShellItem(item.GetString(in AppIdKey, out var id) == 0 ? id : null, path);
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    /// <summary>The app identity a window was given, or null if it uses its program's.</summary>
    public static string? AppIdOfWindow(nint window)
    {
        var interfaceId = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, in interfaceId, out var store) != 0 || store is null)
        {
            return null;
        }

        try
        {
            if (store.GetValue(in AppIdKey, out var value) != 0)
            {
                return null;
            }

            const ushort unicodeText = 31;
            var id = value.Type == unicodeText ? Marshal.PtrToStringUni(value.Pointer) : null;
            _ = PropVariantClear(ref value);
            return string.IsNullOrEmpty(id) ? null : id;
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly record struct PropertyKey(Guid Format, int Id);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public nint Pointer, Extra;
    }

    // In both interfaces, methods must stay in this order; the ones without parameters are not used.
    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        void BindToHandler();
        void GetParent();
        [PreserveSig] int GetDisplayName(int form, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
        void GetAttributes();
        void Compare();
        void GetPropertyStore();
        void GetPropertyStoreWithCreateObject();
        void GetPropertyStoreForKeys();
        void GetPropertyDescriptionList();
        void Update();
        void GetProperty();
        void GetCLSID();
        void GetFileTime();
        void GetInt32();
        [PreserveSig] int GetString(in PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string? value);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount();
        void GetAt();
        [PreserveSig] int GetValue(in PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, in Guid interfaceId, out IShellItem2 item);

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint window, in Guid interfaceId, out IPropertyStore? store);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);
}
