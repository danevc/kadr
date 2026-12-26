using System.Runtime.InteropServices;

namespace Kadr;

internal static class AsfChapterMarkers
{
    internal static void Write(string path, IReadOnlyList<Chapter> chapters, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(MediaText.Get("Запись глав в ASF и WMV доступна в Windows.", "Writing ASF and WMV chapters requires Windows."));
        WMCreateEditor(out var editor);
        try
        {
            editor.Open(path);
            try
            {
                var header = (IWMHeaderInfo)editor;
                header.GetMarkerCount(out var count);
                for (var index = count - 1; index >= 0; index--)
                {
                    token.ThrowIfCancellationRequested();
                    header.RemoveMarker((ushort)index);
                }

                for (var index = chapters.Count - 1; index >= 0; index--)
                {
                    token.ThrowIfCancellationRequested();
                    var chapter = chapters[index];
                    header.AddMarker(chapter.Name, (ulong)chapter.Start.Ticks);
                }
                editor.Flush();
            }
            finally { editor.Close(); }
        }
        finally { Marshal.ReleaseComObject(editor); }
    }

    [DllImport("wmvcore.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void WMCreateEditor([MarshalAs(UnmanagedType.Interface)] out IWMMetadataEditor editor);

    [ComImport, Guid("96406BD9-2B2B-11D3-B36B-00C04F6108FF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWMMetadataEditor
    {
        void Open([MarshalAs(UnmanagedType.LPWStr)] string path);
        void Close();
        void Flush();
    }

    [ComImport, Guid("96406BDA-2B2B-11D3-B36B-00C04F6108FF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWMHeaderInfo
    {
        // Unused attribute methods precede the marker methods in the native vtable.
        void GetAttributeCount(ushort stream, out ushort count);
        void GetAttributeByIndex(ushort index, ref ushort stream, nint name, ref ushort nameLength,
            out int type, nint value, ref ushort valueLength);
        void GetAttributeByName(ref ushort stream, nint name, out int type, nint value, ref ushort valueLength);
        void SetAttribute(ushort stream, nint name, int type, nint value, ushort valueLength);
        void GetMarkerCount(out ushort count);
        void GetMarker(ushort index, nint name, ref ushort nameLength, out ulong time);
        void AddMarker([MarshalAs(UnmanagedType.LPWStr)] string name, ulong time);
        void RemoveMarker(ushort index);
    }
}
