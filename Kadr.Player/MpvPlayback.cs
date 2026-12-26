using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kadr;

internal sealed unsafe class MpvPlayback : IDisposable
{
    private readonly MpvNative.RenderUpdate onRenderUpdate, onWakeup;
    private nint player, renderer;
    private int renderPending;
    private int renderWidth, renderHeight;
    private int ambientRotation;
    private WriteableBitmap? bitmap, ambientFrame;
    private const int AmbientWidth = 64, AmbientHeight = 36;
    private readonly int[] ambientPixels = new int[AmbientWidth * AmbientHeight];
    private readonly int[] ambientBlur = new int[AmbientWidth * AmbientHeight];
    private bool ambientWasVisible;
    public WriteableBitmap? AmbientFrame => ambientFrame;

    public MpvPlayback(Action requestUpdate)
    {
        onWakeup = _ => requestUpdate();
        onRenderUpdate = _ =>
        {
            Interlocked.Exchange(ref renderPending, 1);
            requestUpdate();
        };
        player = MpvNative.mpv_create();
        if (player == 0) throw new InvalidOperationException(UiText.Get("Не удалось создать проигрыватель libmpv.", "Could not create the libmpv player."));

        try
        {
            SetOption("config", "no");
            SetOption("vo", "libmpv");
            // WPF needs CPU-accessible frames. Use GPU decoding with copy-back when supported.
            SetOption("hwdec", "auto-copy");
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
            MpvNative.mpv_set_wakeup_callback(player, onWakeup, 0);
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
    public int VideoRotation => (int)Number("video-out-params/rotate");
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
    public void SetEnd(TimeSpan? end) => SetProperty("end", end is { } time ? Invariant(time.TotalSeconds) : "none");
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

    public void SetViewport(int sourceWidth, int sourceHeight, double pixelWidth, double pixelHeight)
    {
        // Round up to avoid reallocating the frame buffer on every pixel of a window resize.
        const int sizeStep = 128;
        var scale = Math.Min(1, Math.Max(pixelWidth / sourceWidth, pixelHeight / sourceHeight));
        renderWidth = Math.Min(sourceWidth, Math.Max(1, (int)Math.Ceiling(sourceWidth * scale / sizeStep) * sizeStep));
        renderHeight = Math.Max(1, (int)Math.Round((double)sourceHeight * renderWidth / sourceWidth));
    }

    public WriteableBitmap? Render(bool showAmbient, int rotation)
    {
        var width = renderWidth;
        var height = renderHeight;
        if (width <= 0 || height <= 0) return null;

        var resized = bitmap?.PixelWidth != width || bitmap.PixelHeight != height;
        var hasFrame = Interlocked.Exchange(ref renderPending, 0) != 0 &&
            (MpvNative.mpv_render_context_update(renderer) & 1) != 0;
        var refreshAmbient = showAmbient && (!ambientWasVisible || ambientRotation != rotation);
        ambientWasVisible = showAmbient;
        if (!resized && !hasFrame && !refreshAmbient) return null;

        var target = resized
            ? new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null)
            : bitmap!;

        // Bgr32 has the same byte layout as mpv's bgr0. Render directly into WPF's locked buffer.
        target.Lock();
        try
        {
            int* size = stackalloc int[] { width, height };
            byte* format = stackalloc byte[] { (byte)'b', (byte)'g', (byte)'r', (byte)'0', 0 };
            nuint rowBytes = (nuint)target.BackBufferStride;
            int blockForTargetTime = 0;
            MpvNative.RenderParam* parameters = stackalloc MpvNative.RenderParam[]
            {
                new(12, &blockForTargetTime), // MPV_RENDER_PARAM_BLOCK_FOR_TARGET_TIME
                new(17, size),              // MPV_RENDER_PARAM_SW_SIZE
                new(18, format),            // MPV_RENDER_PARAM_SW_FORMAT
                new(19, &rowBytes),         // MPV_RENDER_PARAM_SW_STRIDE
                new(20, (void*)target.BackBuffer), // MPV_RENDER_PARAM_SW_POINTER
                default
            };
            if (MpvNative.mpv_render_context_render(renderer, parameters) < 0) return null;
            if (showAmbient)
            {
                UpdateAmbientFrame(target, rotation);
                ambientRotation = rotation;
            }
            target.AddDirtyRect(new Int32Rect(0, 0, width, height));
        }
        finally
        {
            target.Unlock();
        }

        bitmap = target;
        return target;
    }

    private void UpdateAmbientFrame(WriteableBitmap source, int rotation)
    {
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var buffer = (byte*)source.BackBuffer;
        var stride = source.BackBufferStride;
        for (var y = 0; y < AmbientHeight; y++)
        {
            var vertical = y * height / AmbientHeight;
            if (rotation == 0)
            {
                var row = (int*)(buffer + vertical * stride);
                for (var x = 0; x < AmbientWidth; x++)
                    ambientPixels[y * AmbientWidth + x] = row[x * width / AmbientWidth];
                continue;
            }
            for (var x = 0; x < AmbientWidth; x++)
            {
                var (sx, sy) = rotation switch
                {
                    90 => (y * width / AmbientHeight, height - 1 - x * height / AmbientWidth),
                    180 => (width - 1 - x * width / AmbientWidth, height - 1 - vertical),
                    _ => (width - 1 - y * width / AmbientHeight, x * height / AmbientWidth)
                };
                var row = (int*)(buffer + sy * stride);
                ambientPixels[y * AmbientWidth + x] = row[sx];
            }
        }

        // Blur the small colour image before WPF stretches it into the margins.
        for (var y = 0; y < AmbientHeight; y++)
        for (var x = 0; x < AmbientWidth; x++)
        {
            var index = y * AmbientWidth + x;
            ambientBlur[index] = BlendAmbient(ambientPixels[index - Math.Min(x, 3)], ambientPixels[index],
                ambientPixels[index + Math.Min(AmbientWidth - 1 - x, 3)]);
        }

        for (var y = 0; y < AmbientHeight; y++)
        for (var x = 0; x < AmbientWidth; x++)
        {
            var index = y * AmbientWidth + x;
            ambientPixels[index] = BlendAmbient(ambientBlur[index - Math.Min(y, 2) * AmbientWidth], ambientBlur[index],
                ambientBlur[index + Math.Min(AmbientHeight - 1 - y, 2) * AmbientWidth]);
        }

        ambientFrame ??= new WriteableBitmap(AmbientWidth, AmbientHeight, 96, 96, PixelFormats.Bgr32, null);
        ambientFrame.WritePixels(new Int32Rect(0, 0, AmbientWidth, AmbientHeight), ambientPixels, AmbientWidth * sizeof(int), 0);
    }

    private static int BlendAmbient(int first, int center, int last)
    {
        const int redBlue = 0x00ff00ff, green = 0x0000ff00;
        var rb = (((first & redBlue) + 2 * (center & redBlue) + (last & redBlue)) >> 2) & redBlue;
        var g = (((first & green) + 2 * (center & green) + (last & green)) >> 2) & green;
        return rb | g;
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
    }
}
