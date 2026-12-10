using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kadr;

internal sealed unsafe class MpvPlayback : IDisposable
{
    private readonly MpvNative.RenderUpdate onRenderUpdate;
    private nint player, renderer;
    private int renderPending;
    private void* pixels;
    private int stride;
    private WriteableBitmap? bitmap;

    public MpvPlayback()
    {
        onRenderUpdate = _ => Interlocked.Exchange(ref renderPending, 1);
        player = MpvNative.mpv_create();
        if (player == 0) throw new InvalidOperationException("Не удалось создать проигрыватель libmpv.");

        try
        {
            SetOption("config", "no");
            SetOption("vo", "libmpv");
            SetOption("keep-open", "yes");
            SetOption("pause", "yes");
            SetOption("audio-display", "no");
            SetOption("sub-auto", "no");
            SetOption("audio-file-auto", "no");
            Check(MpvNative.mpv_initialize(player));

            byte* api = stackalloc byte[] { (byte)'s', (byte)'w', 0 };
            MpvNative.RenderParam* parameters = stackalloc MpvNative.RenderParam[]
            {
                new(1, api), // MPV_RENDER_PARAM_API_TYPE
                default
            };
            nint context;
            Check(MpvNative.mpv_render_context_create(&context, player, parameters));
            renderer = context;
            MpvNative.mpv_render_context_set_update_callback(renderer, onRenderUpdate, 0);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public double Duration => Number("duration");
    public TimeSpan Position => TimeSpan.FromSeconds(Math.Max(0, Number("time-pos")));
    public int VideoWidth => (int)Number("dwidth");
    public int VideoHeight => (int)Number("dheight");
    public bool EndReached
    {
        get
        {
            int value;
            return MpvNative.mpv_get_property(player, "eof-reached", MpvNative.Flag, &value) >= 0 && value != 0;
        }
    }

    public void Open(string path) => Command(false, "loadfile", path);
    public void Pause(bool pause) => SetProperty("pause", pause ? "yes" : "no");
    public void SetVolume(double volume) => SetProperty("volume", Invariant(volume * 100));
    public void Mute(bool muted) => SetProperty("mute", muted ? "yes" : "no");
    public void SetSpeed(double speed) => SetProperty("speed", Invariant(speed));
    public void Seek(TimeSpan position) => Command(true, "seek", Invariant(position.TotalSeconds), "absolute+exact");
    public void Step(int direction) => Command(true, "frame-step", direction < 0 ? "-1" : "1", direction < 0 ? "seek" : "mute");

    public void ReadEvents(Action opened, Action videoChanged, Action playbackRestarted, Action<string> failed)
    {
        while (player != 0)
        {
            var next = MpvNative.mpv_wait_event(player, 0);
            switch (next->Id)
            {
                case 0: // MPV_EVENT_NONE
                    return;
                case 7: // MPV_EVENT_END_FILE
                    var end = (MpvNative.EndFile*)next->Data;
                    if (end->Reason == 4) failed(ErrorText(end->Error));
                    break;
                case 8: // MPV_EVENT_FILE_LOADED
                    opened();
                    break;
                case 17: // MPV_EVENT_VIDEO_RECONFIG
                    videoChanged();
                    break;
                case 21: // MPV_EVENT_PLAYBACK_RESTART
                    playbackRestarted();
                    break;
            }
        }
    }

    public WriteableBitmap? Render()
    {
        if (Interlocked.Exchange(ref renderPending, 0) == 0 ||
            (MpvNative.mpv_render_context_update(renderer) & 1) == 0) return null;

        var width = VideoWidth;
        var height = VideoHeight;
        if (width <= 0 || height <= 0) return null;

        // Keep the frame surface stable during window resizing.
        if (bitmap?.PixelWidth != width || bitmap.PixelHeight != height)
        {
            NativeMemory.AlignedFree(pixels);
            pixels = null;
            stride = (width * 4 + 63) & ~63;
            pixels = NativeMemory.AlignedAlloc((nuint)(stride * height), 64);
            bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
        }

        int* size = stackalloc int[] { width, height };
        byte* format = stackalloc byte[] { (byte)'b', (byte)'g', (byte)'r', (byte)'0', 0 };
        nuint rowBytes = (nuint)stride;
        int blockForTargetTime = 0;
        MpvNative.RenderParam* parameters = stackalloc MpvNative.RenderParam[]
        {
            new(12, &blockForTargetTime), // MPV_RENDER_PARAM_BLOCK_FOR_TARGET_TIME
            new(17, size),              // MPV_RENDER_PARAM_SW_SIZE
            new(18, format),            // MPV_RENDER_PARAM_SW_FORMAT
            new(19, &rowBytes),         // MPV_RENDER_PARAM_SW_STRIDE
            new(20, pixels),            // MPV_RENDER_PARAM_SW_POINTER
            default
        };
        if (MpvNative.mpv_render_context_render(renderer, parameters) < 0) return null;

        bitmap.WritePixels(new Int32Rect(0, 0, width, height), (nint)pixels, stride * height, stride);
        return bitmap;
    }

    private double Number(string name)
    {
        double value;
        return MpvNative.mpv_get_property(player, name, MpvNative.Double, &value) >= 0 &&
            double.IsFinite(value) ? value : 0;
    }

    private void SetOption(string name, string value) =>
        Check(MpvNative.mpv_set_option_string(player, name, value));

    private void SetProperty(string name, string value) =>
        Check(MpvNative.mpv_set_property_string(player, name, value));

    private void Command(bool queue, params string[] arguments)
    {
        nint* argv = stackalloc nint[arguments.Length + 1];
        new Span<nint>(argv, arguments.Length + 1).Clear();
        try
        {
            for (var index = 0; index < arguments.Length; index++)
                argv[index] = Marshal.StringToCoTaskMemUTF8(arguments[index]);
            Check(queue ? MpvNative.mpv_command_async(player, 0, argv) : MpvNative.mpv_command(player, argv));
        }
        finally
        {
            for (var index = 0; index < arguments.Length; index++)
                Marshal.FreeCoTaskMem(argv[index]);
        }
    }

    private static string Invariant(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static string ErrorText(int error) =>
        Marshal.PtrToStringUTF8(MpvNative.mpv_error_string(error)) ?? $"libmpv ({error})";

    private static void Check(int result)
    {
        if (result < 0) throw new InvalidOperationException(ErrorText(result));
    }

    public void Dispose()
    {
        if (renderer != 0)
        {
            MpvNative.mpv_render_context_free(renderer);
            renderer = 0;
        }
        if (player != 0)
        {
            MpvNative.mpv_terminate_destroy(player);
            player = 0;
        }
        NativeMemory.AlignedFree(pixels);
        pixels = null;
    }
}
