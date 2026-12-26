using System.Runtime.InteropServices;

namespace Kadr;

internal static unsafe class MpvNative
{
    private const string Library = "libmpv-2.dll";
    public const int Flag = 3;
    public const int Double = 5;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void RenderUpdate(nint context);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct RenderParam(int type, void* data)
    {
        public readonly int Type = type;
        public readonly void* Data = data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Event
    {
        public int Id, Error;
        public ulong ReplyUserData;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EndFile
    {
        public int Reason, Error;
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint mpv_create();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int mpv_initialize(nint player);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void mpv_terminate_destroy(nint player);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint mpv_error_string(int error);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int mpv_set_option_string(nint player,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int mpv_set_property_string(nint player,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int mpv_get_property(nint player,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format, void* value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int mpv_command(nint player, nint* arguments);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int mpv_command_async(nint player, ulong reply, nint* arguments);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void mpv_set_wakeup_callback(nint player, RenderUpdate callback, nint context);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Event* mpv_wait_event(nint player, double timeout);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int mpv_render_context_create(nint* renderer, nint player, RenderParam* parameters);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void mpv_render_context_set_update_callback(nint renderer, RenderUpdate callback, nint context);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern ulong mpv_render_context_update(nint renderer);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int mpv_render_context_render(nint renderer, RenderParam* parameters);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void mpv_render_context_free(nint renderer);
}
