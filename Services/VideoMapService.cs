using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using MediaPlayerWpf = System.Windows.Media.MediaPlayer;
using MediaPlayerVlc = LibVLCSharp.Shared.MediaPlayer;

namespace DiceChaosDisplay.Services;

/// <summary>
/// Lock-minimal 3-slot Pinned Object Heap (POH) frame mailbox for LibVLC -> WPF UI blitting.
/// Guarantees zero tearing (producer and consumer never touch the same buffer) and makes
/// unmanaged use-after-free structurally impossible during mid-stream resolution changes or disposal.
/// </summary>
public sealed class VlcFrameMailbox
{
    private readonly object _sync = new();
    private readonly byte[][] _slots;
    private int _writeSlot = 0;
    private int _readySlot = 1;
    private int _readSlot = 2;
    private bool _hasReadyFrame;

    public int DecodeWidth { get; }
    public int DecodeHeight { get; }
    public int LogicalWidth { get; }
    public int LogicalHeight { get; }
    public int Stride { get; }
    public int ByteLength { get; }

    public VlcFrameMailbox(int decodeWidth, int decodeHeight, int logicalWidth = 0, int logicalHeight = 0)
    {
        DecodeWidth = Math.Max(16, decodeWidth);
        DecodeHeight = Math.Max(16, decodeHeight);
        LogicalWidth = logicalWidth > 0 ? logicalWidth : DecodeWidth;
        LogicalHeight = logicalHeight > 0 ? logicalHeight : DecodeHeight;
        Stride = DecodeWidth * 4;
        ByteLength = Stride * DecodeHeight;

        // Allocate directly on the Pinned Object Heap (.NET 5+): pinned for LibVLC native writes
        // and GC-lifetime managed so concurrent UI readers can never hit a freed native pointer.
        _slots =
        [
            GC.AllocateArray<byte>(ByteLength, pinned: true),
            GC.AllocateArray<byte>(ByteLength, pinned: true),
            GC.AllocateArray<byte>(ByteLength, pinned: true)
        ];
    }

    /// <summary>
    /// Returns the exclusive write buffer owned by the decoder thread between Lock and Unlock callbacks.
    /// </summary>
    public byte[] AcquireWriteBuffer() => _slots[_writeSlot];

    /// <summary>
    /// Returns the pinned native address of the exclusive write buffer for LibVLC's lock callback.
    /// </summary>
    public IntPtr AcquireWritePointer() => Marshal.UnsafeAddrOfPinnedArrayElement(_slots[_writeSlot], 0);

    /// <summary>
    /// Atomically publishes the completed write frame into the ready slot (called on decoder unlock).
    /// </summary>
    public void CommitWrittenFrame()
    {
        lock (_sync)
        {
            (_writeSlot, _readySlot) = (_readySlot, _writeSlot);
            _hasReadyFrame = true;
        }
    }

    /// <summary>
    /// Atomically swaps the latest ready frame into the UI thread's exclusive read slot.
    /// </summary>
    public bool TryAcquireReadFrame(out byte[] frameBytes)
    {
        lock (_sync)
        {
            if (!_hasReadyFrame)
            {
                frameBytes = Array.Empty<byte>();
                return false;
            }

            (_readSlot, _readySlot) = (_readySlot, _readSlot);
            _hasReadyFrame = false;
            frameBytes = _slots[_readSlot];
            return true;
        }
    }
}

/// <summary>
/// Airspace-free looping video battlemap controller supporting MP4 and WEBM across multiple windows.
/// Uses zero-copy GPU MediaPlayer/VideoDrawing when supported by Windows Media Foundation,
/// and automatically falls back to LibVLC offscreen Bgr32 frame streaming via a tear-free 3-slot mailbox
/// for VP8/VP9/AV1 WebM files.
/// </summary>
public sealed class VideoMapInstance : IDisposable
{
    private static readonly Lazy<LibVLC> SharedLibVlc = new(() =>
    {
        Core.Initialize();
        return new LibVLC("--no-osd", "--no-video-title-show", "--quiet", "--avcodec-hw=any");
    });

    private readonly Dispatcher _dispatcher;
    private readonly string _filePath;
    private readonly object _vlcLifecycleLock = new();

    // Native WPF MediaPlayer path
    private MediaPlayerWpf? _wpfPlayer;
    private DrawingBrush? _wpfVideoBrush;

    // LibVLC fallback path
    private MediaPlayerVlc? _vlcPlayer;
    private Media? _vlcMedia;
    private WriteableBitmap? _vlcBitmap;
    private VlcFrameMailbox? _activeMailbox;
    private VlcFrameMailbox? _inFlightWriteMailbox;
    private int _frameUpdateQueued;
    private int _maxVideoFps = 24;
    private int _maxDecodeDimension = 1920;
    private long _lastVlcFrameCopyTicks;
    private volatile bool _isSuspended;

    // Keep delegates rooted so GC never collects unmanaged callbacks while LibVLC is active/stopping
    private MediaPlayerVlc.LibVLCVideoFormatCb? _formatCb;
    private MediaPlayerVlc.LibVLCVideoCleanupCb? _cleanupCb;
    private MediaPlayerVlc.LibVLCVideoLockCb? _lockCb;
    private MediaPlayerVlc.LibVLCVideoUnlockCb? _unlockCb;
    private MediaPlayerVlc.LibVLCVideoDisplayCb? _displayCb;

    private bool _isMuted = true;
    private double _volume = 0.5;
    private bool _isPlaying = true;
    private int _disposed;
    private int _pixelWidth = 1920;
    private int _pixelHeight = 1080;

    public int PixelWidth => Volatile.Read(ref _pixelWidth);
    public int PixelHeight => Volatile.Read(ref _pixelHeight);

    /// <summary>
    /// If using native WPF GPU video path, this Brush paints both windows zero-copy.
    /// </summary>
    public Brush? VideoBrush => _wpfVideoBrush;

    /// <summary>
    /// If using LibVLC offscreen path, this WriteableBitmap updates live for both windows.
    /// </summary>
    public BitmapSource? VideoBitmap => _vlcBitmap;

    public BitmapSource? Thumbnail { get; private set; }

    public event EventHandler? MediaReady;

    public VideoMapInstance(string filePath, Dispatcher? dispatcher = null)
    {
        _filePath = filePath;
        _dispatcher = dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    public Task StartAsync(bool muted = true, double volume = 0.5)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return Task.CompletedTask;

        _isMuted = muted;
        _volume = Math.Clamp(volume, 0.0, 1.0);

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string ext = Path.GetExtension(_filePath).ToLowerInvariant();

        // For .webm/.mkv, go straight to LibVLC so VP8/VP9/AV1 always works reliably with seamless looping
        if (ext == ".webm" || ext == ".mkv")
        {
            StartLibVlc(tcs);
        }
        else
        {
            StartWpfMediaPlayerWithFallback(tcs);
        }

        return tcs.Task;
    }

    public void SetAudio(bool isMuted, double volume)
    {
        _isMuted = isMuted;
        _volume = Math.Clamp(volume, 0.0, 1.0);
        if (Volatile.Read(ref _disposed) != 0) return;

        _dispatcher.InvokeAsync(() =>
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_wpfPlayer is not null)
            {
                _wpfPlayer.IsMuted = _isMuted;
                _wpfPlayer.Volume = _isMuted ? 0.0 : _volume;
            }
        });

        lock (_vlcLifecycleLock)
        {
            if (Volatile.Read(ref _disposed) == 0 && _vlcPlayer is not null)
            {
                _vlcPlayer.Mute = _isMuted;
                _vlcPlayer.Volume = _isMuted ? 0 : (int)Math.Round(_volume * 100.0);
            }
        }
    }

    public void TogglePlayPause()
    {
        _isPlaying = !_isPlaying;
        if (Volatile.Read(ref _disposed) != 0) return;

        bool shouldRun = _isPlaying && !_isSuspended;
        _dispatcher.InvokeAsync(() =>
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_wpfPlayer is not null)
            {
                if (shouldRun) _wpfPlayer.Play();
                else _wpfPlayer.Pause();
            }
        });

        lock (_vlcLifecycleLock)
        {
            if (Volatile.Read(ref _disposed) == 0 && _vlcPlayer is not null)
            {
                _vlcPlayer.SetPause(!shouldRun);
            }
        }
    }

    public bool IsPlaying => _isPlaying;

    public void ConfigurePerformance(int maxVideoFps, int maxDecodeDimension)
    {
        Volatile.Write(ref _maxVideoFps, Math.Clamp(maxVideoFps, 5, 60));
        Volatile.Write(ref _maxDecodeDimension, Math.Clamp(maxDecodeDimension, 640, 4096));
    }

    public void SetSuspended(bool suspended)
    {
        if (_isSuspended == suspended) return;
        _isSuspended = suspended;
        if (Volatile.Read(ref _disposed) != 0) return;

        bool shouldRun = _isPlaying && !_isSuspended;
        _dispatcher.InvokeAsync(() =>
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_wpfPlayer is not null)
            {
                if (shouldRun) _wpfPlayer.Play();
                else _wpfPlayer.Pause();
            }
        });

        lock (_vlcLifecycleLock)
        {
            if (Volatile.Read(ref _disposed) == 0 && _vlcPlayer is not null)
            {
                _vlcPlayer.SetPause(!shouldRun);
            }
        }
    }

    private void StartWpfMediaPlayerWithFallback(TaskCompletionSource tcs)
    {
        _dispatcher.InvokeAsync(() =>
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                tcs.TrySetResult();
                return;
            }

            try
            {
                _wpfPlayer = new MediaPlayerWpf
                {
                    ScrubbingEnabled = true,
                    IsMuted = _isMuted,
                    Volume = _isMuted ? 0.0 : _volume
                };

                _wpfPlayer.MediaOpened += (_, _) =>
                {
                    if (_wpfPlayer is null || Volatile.Read(ref _disposed) != 0) return;
                    int pw = Math.Max(64, _wpfPlayer.NaturalVideoWidth);
                    int ph = Math.Max(64, _wpfPlayer.NaturalVideoHeight);
                    Volatile.Write(ref _pixelWidth, pw);
                    Volatile.Write(ref _pixelHeight, ph);

                    var drawing = new VideoDrawing
                    {
                        Player = _wpfPlayer,
                        Rect = new Rect(0, 0, pw, ph)
                    };
                    _wpfVideoBrush = new DrawingBrush(drawing) { Stretch = Stretch.Fill };

                    // Capture a quick thumbnail after playback starts
                    CaptureWpfThumbnailDelayed();

                    MediaReady?.Invoke(this, EventArgs.Empty);
                    tcs.TrySetResult();
                };

                _wpfPlayer.MediaFailed += (_, _) =>
                {
                    CleanupWpfPlayer();
                    if (Volatile.Read(ref _disposed) == 0)
                        StartLibVlc(tcs);
                    else
                        tcs.TrySetResult();
                };

                _wpfPlayer.MediaEnded += (_, _) =>
                {
                    if (_wpfPlayer is null || Volatile.Read(ref _disposed) != 0) return;
                    _wpfPlayer.Position = TimeSpan.Zero;
                    if (_isPlaying && !_isSuspended) _wpfPlayer.Play();
                };

                _wpfPlayer.Open(new Uri(_filePath, UriKind.Absolute));
                if (_isPlaying && !_isSuspended) _wpfPlayer.Play();
            }
            catch
            {
                CleanupWpfPlayer();
                if (Volatile.Read(ref _disposed) == 0)
                    StartLibVlc(tcs);
                else
                    tcs.TrySetResult();
            }
        });
    }

    private async void CaptureWpfThumbnailDelayed()
    {
        try
        {
            await Task.Delay(250);
            if (Volatile.Read(ref _disposed) != 0 || _wpfVideoBrush is null) return;

            int pw = PixelWidth;
            int ph = PixelHeight;
            double scale = Math.Min(256.0 / pw, 256.0 / ph);
            int tw = Math.Max(1, (int)(pw * scale));
            int th = Math.Max(1, (int)(ph * scale));

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(_wpfVideoBrush, null, new Rect(0, 0, tw, th));
            }
            var rtb = new RenderTargetBitmap(tw, th, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            Thumbnail = rtb;
            MediaReady?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            // Non-critical thumbnail capture
        }
    }

    private unsafe void StartLibVlc(TaskCompletionSource tcs)
    {
        Task.Run(() =>
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                tcs.TrySetResult();
                return;
            }

            try
            {
                var libVlc = SharedLibVlc.Value;
                var player = new MediaPlayerVlc(libVlc);
                var media = new Media(libVlc, _filePath, FromType.FromPath, ":input-repeat=65535");

                bool readySignaled = false;

                _formatCb = (ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines) =>
                {
                    if (Volatile.Read(ref _disposed) != 0)
                        return 0u;

                    ReadOnlySpan<byte> rv32 = "RV32"u8;
                    for (int i = 0; i < 4; i++)
                        Marshal.WriteByte(chroma, i, rv32[i]);

                    uint natW = Math.Max(16u, width);
                    uint natH = Math.Max(16u, height);
                    uint decW = natW;
                    uint decH = natH;

                    int cap = Volatile.Read(ref _maxDecodeDimension);
                    if (cap > 0 && (natW > (uint)cap || natH > (uint)cap))
                    {
                        double scale = Math.Min((double)cap / natW, (double)cap / natH);
                        decW = Math.Max(16u, (uint)Math.Round(natW * scale) & ~1u);
                        decH = Math.Max(16u, (uint)Math.Round(natH * scale) & ~1u);
                    }

                    // Allocate POH-pinned 3-slot mailbox right on the decoder thread — ZERO synchronous
                    // _dispatcher.Invoke calls, eliminating AB-BA UI-thread shutdown deadlocks!
                    var mailbox = new VlcFrameMailbox((int)decW, (int)decH, (int)natW, (int)natH);
                    Volatile.Write(ref _pixelWidth, (int)natW);
                    Volatile.Write(ref _pixelHeight, (int)natH);
                    Volatile.Write(ref _activeMailbox, mailbox);

                    width = decW;
                    height = decH;
                    pitches = (uint)mailbox.Stride;
                    lines = decH;

                    if (!readySignaled)
                    {
                        readySignaled = true;
                        _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                        {
                            if (Volatile.Read(ref _disposed) == 0)
                                MediaReady?.Invoke(this, EventArgs.Empty);
                        });
                        tcs.TrySetResult();
                    }

                    return 1u;
                };

                _cleanupCb = (ref IntPtr opaque) =>
                {
                    _inFlightWriteMailbox = null;
                };

                _lockCb = (IntPtr opaque, IntPtr planes) =>
                {
                    var mailbox = Volatile.Read(ref _activeMailbox);
                    _inFlightWriteMailbox = mailbox;
                    if (mailbox is null)
                    {
                        Marshal.WriteIntPtr(planes, IntPtr.Zero);
                        return IntPtr.Zero;
                    }

                    Marshal.WriteIntPtr(planes, mailbox.AcquireWritePointer());
                    return IntPtr.Zero;
                };

                _unlockCb = (IntPtr opaque, IntPtr picture, IntPtr planes) =>
                {
                    var mailbox = _inFlightWriteMailbox;
                    _inFlightWriteMailbox = null;
                    mailbox?.CommitWrittenFrame();
                };

                _displayCb = (IntPtr opaque, IntPtr picture) =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || _isSuspended) return;
                    if (Volatile.Read(ref _activeMailbox) is null) return;

                    long nowTicks = Environment.TickCount64;
                    int fpsCap = Math.Max(5, Volatile.Read(ref _maxVideoFps));
                    long minMs = Math.Max(16, 1000 / fpsCap);
                    long last = Volatile.Read(ref _lastVlcFrameCopyTicks);
                    if (nowTicks - last < minMs) return;

                    if (Interlocked.Exchange(ref _frameUpdateQueued, 1) == 0)
                    {
                        Volatile.Write(ref _lastVlcFrameCopyTicks, nowTicks);
                        _dispatcher.BeginInvoke(DispatcherPriority.Render, CopyVlcFrameToBitmap);
                    }
                };

                player.SetVideoFormatCallbacks(_formatCb, _cleanupCb);
                player.SetVideoCallbacks(_lockCb, _unlockCb, _displayCb);
                player.Mute = _isMuted;
                player.Volume = _isMuted ? 0 : (int)Math.Round(_volume * 100.0);

                // Fallback loop handler in case input-repeat resets, serialized against Dispose()
                player.EndReached += (_, _) =>
                {
                    if (Volatile.Read(ref _disposed) != 0) return;
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        lock (_vlcLifecycleLock)
                        {
                            if (Volatile.Read(ref _disposed) != 0 || _vlcPlayer is null || _vlcMedia is null) return;
                            try
                            {
                                _vlcPlayer.Stop();
                                _vlcPlayer.Play(_vlcMedia);
                            }
                            catch { }
                        }
                    });
                };

                lock (_vlcLifecycleLock)
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        player.Dispose();
                        media.Dispose();
                        tcs.TrySetResult();
                        return;
                    }
                    _vlcPlayer = player;
                    _vlcMedia = media;
                    if (!_vlcPlayer.Play(_vlcMedia))
                    {
                        tcs.TrySetException(new InvalidOperationException($"Failed to play video map: {_filePath}"));
                    }
                }
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
    }

    private unsafe void CopyVlcFrameToBitmap()
    {
        Interlocked.Exchange(ref _frameUpdateQueued, 0);
        if (Volatile.Read(ref _disposed) != 0) return;

        var mailbox = Volatile.Read(ref _activeMailbox);
        if (mailbox is null || !mailbox.TryAcquireReadFrame(out byte[] frameBytes)) return;

        int w = mailbox.DecodeWidth;
        int h = mailbox.DecodeHeight;
        bool bitmapRecreated = false;

        if (_vlcBitmap is null || _vlcBitmap.PixelWidth != w || _vlcBitmap.PixelHeight != h)
        {
            _vlcBitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
            bitmapRecreated = true;
        }

        _vlcBitmap.Lock();
        try
        {
            fixed (byte* src = frameBytes)
            {
                byte* dst = (byte*)_vlcBitmap.BackBuffer.ToPointer();
                int dstStride = _vlcBitmap.BackBufferStride;
                int rowBytes = Math.Min(mailbox.Stride, dstStride);

                for (int y = 0; y < h; y++)
                {
                    Buffer.MemoryCopy(src + (long)y * mailbox.Stride, dst + (long)y * dstStride, dstStride, rowBytes);
                }
            }
            _vlcBitmap.AddDirtyRect(new Int32Rect(0, 0, w, h));
        }
        finally
        {
            _vlcBitmap.Unlock();
        }

        if (bitmapRecreated)
        {
            MediaReady?.Invoke(this, EventArgs.Empty);
        }

        if (Thumbnail is null)
        {
            try
            {
                double scale = Math.Min(256.0 / w, 256.0 / h);
                var transformed = new TransformedBitmap(_vlcBitmap, new ScaleTransform(scale, scale));
                var copy = new WriteableBitmap(transformed);
                copy.Freeze();
                Thumbnail = copy;
                MediaReady?.Invoke(this, EventArgs.Empty);
            }
            catch
            {
                // Ignore thumbnail error
            }
        }
    }

    private void CleanupWpfPlayer()
    {
        if (_wpfPlayer is not null)
        {
            try
            {
                _wpfPlayer.Stop();
                _wpfPlayer.Close();
            }
            catch { }
            _wpfPlayer = null;
            _wpfVideoBrush = null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        // Non-blocking WPF player cleanup regardless of calling thread
        if (_dispatcher.CheckAccess())
        {
            CleanupWpfPlayer();
        }
        else if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
        {
            _ = _dispatcher.BeginInvoke(CleanupWpfPlayer);
        }

        MediaPlayerVlc? playerToDispose;
        Media? mediaToDispose;
        lock (_vlcLifecycleLock)
        {
            playerToDispose = _vlcPlayer;
            _vlcPlayer = null;
            mediaToDispose = _vlcMedia;
            _vlcMedia = null;
        }

        // Capture callbacks & mailbox so unmanaged LibVLC code always has valid rooted pointers
        // until Stop() and Dispose() finish on the background worker thread (never blocks UI thread!)
        var keepFormat = _formatCb;
        var keepCleanup = _cleanupCb;
        var keepLock = _lockCb;
        var keepUnlock = _unlockCb;
        var keepDisplay = _displayCb;
        var keepMailbox = Volatile.Read(ref _activeMailbox);
        Volatile.Write(ref _activeMailbox, null);

        if (playerToDispose is not null || mediaToDispose is not null)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    if (playerToDispose is not null)
                    {
                        try { playerToDispose.Stop(); } catch { }
                        try { playerToDispose.Dispose(); } catch { }
                    }
                    try { mediaToDispose?.Dispose(); } catch { }
                }
                finally
                {
                    GC.KeepAlive(keepFormat);
                    GC.KeepAlive(keepCleanup);
                    GC.KeepAlive(keepLock);
                    GC.KeepAlive(keepUnlock);
                    GC.KeepAlive(keepDisplay);
                    GC.KeepAlive(keepMailbox);
                }
            });
        }
    }
}
