using System;
using System.Runtime.InteropServices;

namespace Dgr.Ue5Probe.Actuator
{
    public sealed record ScreenCaptureResult(
        bool Ok,
        byte[]? JpegBytes,
        int Width,
        int Height,
        string Method,
        string? ErrorCode = null,
        string? ErrorZh = null
    );

    public interface IGameWindowCapturer
    {
        ScreenCaptureResult CaptureGameClient(int gamePid, bool showGrid = true, int maxEdgePx = 1280, int jpegQuality = 80);
    }

    /// <summary>
    /// Privacy-scoped game-client-only screen capturer (zero NuGet dependencies, zero disk writes).
    /// 1) Captures strictly the target game PID's client area via Win32 PrintWindow(PW_CLIENTONLY | PW_RENDERFULLCONTENT).
    /// 2) Falls back to client-rect BitBlt ONLY if the game window is strictly the foreground window (never captures desktop/other apps).
    /// 3) Rejects solid-black / DX12 blank frames via 16x16 luminance mean+variance sampling.
    /// 4) Resizes (&lt;= 1280px), optionally overlays a normalized 0.1..0.9 Set-of-Mark grid, and encodes JPEG Q80 in-memory via gdiplus.dll + IStream.
    /// </summary>
    public sealed class GameWindowCapturer : IGameWindowCapturer
    {
        private const uint PW_CLIENTONLY = 0x00000001;
        private const uint PW_RENDERFULLCONTENT = 0x00000002;
        private const uint SRCCOPY = 0x00CC0020;
        private const uint DIB_RGB_COLORS = 0;
        private const int PixelFormat32bppARGB = 0x0026200A;
        private const int InterpolationModeHighQualityBicubic = 7;
        private const int UnitPixel = 2;
        private const uint EncoderParameterValueTypeLong = 4;

        private static readonly Guid JpegEncoderClsid = new("557CF401-1A04-11D3-9A73-0000F81EF32E");
        private static readonly Guid EncoderQualityGuid = new("1D5BE4B5-FA4A-452D-9CDD-5DB35105E7EB");

        private static readonly object GdiPlusInitLock = new();
        private static bool _gdiPlusInitialized;
        private static IntPtr _gdiPlusToken;

        private readonly IInputDriver _windowLocator;

        public GameWindowCapturer(IInputDriver windowLocator)
        {
            _windowLocator = windowLocator;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GdiplusStartupInput
        {
            public uint GdiplusVersion;
            public IntPtr DebugEventCallback;
            public int SuppressBackgroundThread;
            public int SuppressExternalCodecs;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EncoderParameter
        {
            public Guid Guid;
            public uint NumberOfValues;
            public uint Type;
            public IntPtr Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EncoderParameters
        {
            public uint Count;
            public EncoderParameter Parameter;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RectF
        {
            public float X;
            public float Y;
            public float Width;
            public float Height;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);

        [DllImport("gdi32.dll")]
        private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, [Out] byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);

        [DllImport("gdiplus.dll")]
        private static extern int GdiplusStartup(out IntPtr token, ref GdiplusStartupInput input, IntPtr output);

        [DllImport("gdiplus.dll")]
        private static extern int GdipCreateBitmapFromScan0(int width, int height, int stride, int format, IntPtr scan0, out IntPtr bitmap);

        [DllImport("gdiplus.dll")]
        private static extern int GdipGetImageGraphicsContext(IntPtr image, out IntPtr graphics);

        [DllImport("gdiplus.dll")]
        private static extern int GdipSetInterpolationMode(IntPtr graphics, int interpolationMode);

        [DllImport("gdiplus.dll")]
        private static extern int GdipDrawImageRectI(IntPtr graphics, IntPtr image, int x, int y, int width, int height);

        [DllImport("gdiplus.dll")]
        private static extern int GdipCreatePen1(uint color, float width, int unit, out IntPtr pen);

        [DllImport("gdiplus.dll")]
        private static extern int GdipDrawLine(IntPtr graphics, IntPtr pen, float x1, float y1, float x2, float y2);

        [DllImport("gdiplus.dll")]
        private static extern int GdipDeletePen(IntPtr pen);

        [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)]
        private static extern int GdipCreateFontFamilyFromName(string name, IntPtr fontCollection, out IntPtr fontFamily);

        [DllImport("gdiplus.dll")]
        private static extern int GdipCreateFont(IntPtr fontFamily, float emSize, int style, int unit, out IntPtr font);

        [DllImport("gdiplus.dll")]
        private static extern int GdipCreateSolidFill(uint color, out IntPtr brush);

        [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)]
        private static extern int GdipDrawString(IntPtr graphics, string text, int length, IntPtr font, ref RectF layoutRect, IntPtr stringFormat, IntPtr brush);

        [DllImport("gdiplus.dll")]
        private static extern int GdipDeleteFont(IntPtr font);

        [DllImport("gdiplus.dll")]
        private static extern int GdipDeleteFontFamily(IntPtr fontFamily);

        [DllImport("gdiplus.dll")]
        private static extern int GdipDeleteBrush(IntPtr brush);

        [DllImport("gdiplus.dll")]
        private static extern int GdipDeleteGraphics(IntPtr graphics);

        [DllImport("gdiplus.dll")]
        private static extern int GdipDisposeImage(IntPtr image);

        [DllImport("gdiplus.dll")]
        private static extern int GdipSaveImageToStream(IntPtr image, IntPtr stream, ref Guid clsidEncoder, ref EncoderParameters encoderParams);

        [DllImport("ole32.dll")]
        private static extern int CreateStreamOnHGlobal(IntPtr hGlobal, bool fDeleteOnRelease, out IntPtr ppstm);

        [DllImport("ole32.dll")]
        private static extern int GetHGlobalFromStream(IntPtr pstm, out IntPtr phglobal);

        [DllImport("kernel32.dll")]
        private static extern UIntPtr GlobalSize(IntPtr hMem);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr hMem);

        public ScreenCaptureResult CaptureGameClient(int gamePid, bool showGrid = true, int maxEdgePx = 1280, int jpegQuality = 80)
        {
            if (gamePid <= 0 || !_windowLocator.TryFindGameWindow(gamePid, out IntPtr hwnd) || hwnd == IntPtr.Zero)
            {
                return new ScreenCaptureResult(false, null, 0, 0, "none", "window_unavailable", "未找到可截取的游戏可见窗口（请确认游戏未最小化）");
            }
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || !GetClientRect(hwnd, out RECT rc))
            {
                return new ScreenCaptureResult(false, null, 0, 0, "none", "window_minimized", "游戏窗口已最小化或不可见，无法安全截屏");
            }

            int width = rc.Right - rc.Left;
            int height = rc.Bottom - rc.Top;
            if (width < 160 || height < 120 || width > 8192 || height > 8192)
            {
                return new ScreenCaptureResult(false, null, width, height, "none", "invalid_client_size", $"游戏客户区尺寸异常({width}x{height})");
            }

            byte[]? bgra = TryCaptureClientPixels(hwnd, width, height, useBitBltFallback: false);
            string method = "print_window";

            if (bgra == null || IsBlackOrEmptyFrame(bgra, width, height))
            {
                // Strictly privacy-scoped fallback: ONLY BitBlt when the game window itself is the foreground window!
                if (GetForegroundWindow() == hwnd)
                {
                    byte[]? blt = TryCaptureClientPixels(hwnd, width, height, useBitBltFallback: true);
                    if (blt != null && !IsBlackOrEmptyFrame(blt, width, height))
                    {
                        bgra = blt;
                        method = "foreground_bitblt";
                    }
                    else
                    {
                        return new ScreenCaptureResult(false, null, width, height, "foreground_bitblt", "black_frame", "截取结果疑似全黑帧(DX12保护或加载黑屏)，已拒绝发送");
                    }
                }
                else
                {
                    return new ScreenCaptureResult(false, null, width, height, "print_window", "black_frame_background", "后台 PrintWindow 为全黑帧且游戏不在前台（为保护隐私禁止桌面截图）");
                }
            }

            return EncodeRawBgraToJpeg(bgra, width, height, showGrid, maxEdgePx, jpegQuality, method);
        }

        private static byte[]? TryCaptureClientPixels(IntPtr hwnd, int width, int height, bool useBitBltFallback)
        {
            IntPtr hdcSrc = IntPtr.Zero;
            IntPtr hdcMem = IntPtr.Zero;
            IntPtr hBmp = IntPtr.Zero;
            IntPtr hOld = IntPtr.Zero;

            try
            {
                hdcSrc = useBitBltFallback ? GetDC(IntPtr.Zero) : GetDC(hwnd);
                if (hdcSrc == IntPtr.Zero) return null;

                hdcMem = CreateCompatibleDC(hdcSrc);
                if (hdcMem == IntPtr.Zero) return null;

                hBmp = CreateCompatibleBitmap(hdcSrc, width, height);
                if (hBmp == IntPtr.Zero) return null;

                hOld = SelectObject(hdcMem, hBmp);
                bool captured;
                if (useBitBltFallback)
                {
                    var origin = new POINT { X = 0, Y = 0 };
                    if (!ClientToScreen(hwnd, ref origin)) return null;
                    captured = BitBlt(hdcMem, 0, 0, width, height, hdcSrc, origin.X, origin.Y, SRCCOPY);
                }
                else
                {
                    captured = PrintWindow(hwnd, hdcMem, PW_CLIENTONLY | PW_RENDERFULLCONTENT);
                }

                if (!captured) return null;

                var bmi = new BITMAPINFO
                {
                    bmiHeader = new BITMAPINFOHEADER
                    {
                        biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                        biWidth = width,
                        biHeight = -height, // top-down DIB
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = 0 // BI_RGB
                    }
                };

                var pixels = new byte[width * height * 4];
                int scanLines = GetDIBits(hdcMem, hBmp, 0, (uint)height, pixels, ref bmi, DIB_RGB_COLORS);
                if (scanLines <= 0) return null;

                // Force opaque alpha (GDI BitBlt/PrintWindow often leaves alpha byte = 0)
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    pixels[i] = 255;
                }
                return pixels;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (hOld != IntPtr.Zero && hdcMem != IntPtr.Zero) SelectObject(hdcMem, hOld);
                if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
                if (hdcMem != IntPtr.Zero) DeleteDC(hdcMem);
                if (hdcSrc != IntPtr.Zero) ReleaseDC(useBitBltFallback ? IntPtr.Zero : hwnd, hdcSrc);
            }
        }

        /// <summary>
        /// Samples a 16x16 grid across the frame and rejects completely black or uniform blank frames.
        /// </summary>
        public static bool IsBlackOrEmptyFrame(byte[] bgraPixels, int width, int height)
        {
            if (bgraPixels == null || width <= 0 || height <= 0 || bgraPixels.Length < width * height * 4)
            {
                return true;
            }

            const int samplesPerAxis = 16;
            double sum = 0.0;
            double sumSq = 0.0;
            int count = 0;

            for (int sy = 0; sy < samplesPerAxis; sy++)
            {
                int y = Math.Clamp((int)((sy + 0.5) * height / samplesPerAxis), 0, height - 1);
                for (int sx = 0; sx < samplesPerAxis; sx++)
                {
                    int x = Math.Clamp((int)((sx + 0.5) * width / samplesPerAxis), 0, width - 1);
                    int idx = (y * width + x) * 4;
                    double lum = 0.114 * bgraPixels[idx] + 0.587 * bgraPixels[idx + 1] + 0.299 * bgraPixels[idx + 2];
                    sum += lum;
                    sumSq += lum * lum;
                    count++;
                }
            }

            if (count == 0) return true;
            double mean = sum / count;
            double variance = Math.Max(0.0, (sumSq / count) - (mean * mean));
            return mean < 6.0 && variance < 4.0;
        }

        /// <summary>
        /// Resizes top-down 32bpp BGRA pixels to &lt;= maxEdgePx, optionally draws a 0.1..0.9 normalized grid overlay,
        /// and encodes in-memory JPEG (zero temp files on disk) via gdiplus.dll.
        /// </summary>
        public static ScreenCaptureResult EncodeRawBgraToJpeg(
            byte[] bgraPixels,
            int srcWidth,
            int srcHeight,
            bool showGrid = true,
            int maxEdgePx = 1280,
            int jpegQuality = 80,
            string method = "gdiplus")
        {
            if (!EnsureGdiPlus())
            {
                return new ScreenCaptureResult(false, null, srcWidth, srcHeight, method, "gdiplus_init_failed", "GDI+ 初始化失败");
            }
            if (bgraPixels == null || srcWidth <= 0 || srcHeight <= 0 || bgraPixels.Length < srcWidth * srcHeight * 4)
            {
                return new ScreenCaptureResult(false, null, srcWidth, srcHeight, method, "invalid_buffer", "像素缓冲区无效");
            }

            int clampedMax = Math.Clamp(maxEdgePx, 320, 1920);
            int clampedQuality = Math.Clamp(jpegQuality, 40, 95);
            double scale = Math.Min(1.0, (double)clampedMax / Math.Max(srcWidth, srcHeight));
            int dstW = Math.Max(1, (int)Math.Round(srcWidth * scale));
            int dstH = Math.Max(1, (int)Math.Round(srcHeight * scale));

            GCHandle pinned = GCHandle.Alloc(bgraPixels, GCHandleType.Pinned);
            IntPtr srcBmp = IntPtr.Zero;
            IntPtr dstBmp = IntPtr.Zero;
            IntPtr gfx = IntPtr.Zero;
            IntPtr pStream = IntPtr.Zero;
            IntPtr qualityPtr = IntPtr.Zero;

            try
            {
                int st = GdipCreateBitmapFromScan0(srcWidth, srcHeight, srcWidth * 4, PixelFormat32bppARGB, pinned.AddrOfPinnedObject(), out srcBmp);
                if (st != 0 || srcBmp == IntPtr.Zero)
                {
                    return new ScreenCaptureResult(false, null, dstW, dstH, method, "src_bitmap_failed", $"创建源位图失败(status={st})");
                }

                st = GdipCreateBitmapFromScan0(dstW, dstH, 0, PixelFormat32bppARGB, IntPtr.Zero, out dstBmp);
                if (st != 0 || dstBmp == IntPtr.Zero)
                {
                    return new ScreenCaptureResult(false, null, dstW, dstH, method, "dst_bitmap_failed", $"创建缩放位图失败(status={st})");
                }

                st = GdipGetImageGraphicsContext(dstBmp, out gfx);
                if (st != 0 || gfx == IntPtr.Zero)
                {
                    return new ScreenCaptureResult(false, null, dstW, dstH, method, "graphics_failed", $"创建绘图上下文失败(status={st})");
                }

                GdipSetInterpolationMode(gfx, InterpolationModeHighQualityBicubic);
                GdipDrawImageRectI(gfx, srcBmp, 0, 0, dstW, dstH);

                if (showGrid)
                {
                    DrawNormalizedGridOverlay(gfx, dstW, dstH);
                }

                int hr = CreateStreamOnHGlobal(IntPtr.Zero, fDeleteOnRelease: true, out pStream);
                if (hr != 0 || pStream == IntPtr.Zero)
                {
                    return new ScreenCaptureResult(false, null, dstW, dstH, method, "stream_failed", $"创建内存流失败(hr=0x{hr:X})");
                }

                qualityPtr = Marshal.AllocHGlobal(4);
                Marshal.WriteInt32(qualityPtr, clampedQuality);

                Guid clsid = JpegEncoderClsid;
                var encParams = new EncoderParameters
                {
                    Count = 1,
                    Parameter = new EncoderParameter
                    {
                        Guid = EncoderQualityGuid,
                        NumberOfValues = 1,
                        Type = EncoderParameterValueTypeLong,
                        Value = qualityPtr
                    }
                };

                st = GdipSaveImageToStream(dstBmp, pStream, ref clsid, ref encParams);
                if (st != 0)
                {
                    return new ScreenCaptureResult(false, null, dstW, dstH, method, "jpeg_encode_failed", $"JPEG 内存编码失败(status={st})");
                }

                hr = GetHGlobalFromStream(pStream, out IntPtr hGlobal);
                if (hr != 0 || hGlobal == IntPtr.Zero)
                {
                    return new ScreenCaptureResult(false, null, dstW, dstH, method, "hglobal_failed", "读取 JPEG 内存流失败");
                }

                ulong size = GlobalSize(hGlobal).ToUInt64();
                if (size == 0 || size > 16 * 1024 * 1024)
                {
                    return new ScreenCaptureResult(false, null, dstW, dstH, method, "jpeg_size_invalid", $"JPEG 体积异常({size}B)");
                }

                IntPtr locked = GlobalLock(hGlobal);
                if (locked == IntPtr.Zero)
                {
                    return new ScreenCaptureResult(false, null, dstW, dstH, method, "global_lock_failed", "锁定 JPEG 内存失败");
                }
                try
                {
                    var jpeg = new byte[(int)size];
                    Marshal.Copy(locked, jpeg, 0, jpeg.Length);
                    return new ScreenCaptureResult(true, jpeg, dstW, dstH, method);
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }
            }
            catch (Exception ex)
            {
                return new ScreenCaptureResult(false, null, dstW, dstH, method, "capture_exception", $"截屏编码异常: {ex.Message}");
            }
            finally
            {
                if (qualityPtr != IntPtr.Zero) Marshal.FreeHGlobal(qualityPtr);
                if (pStream != IntPtr.Zero) Marshal.Release(pStream);
                if (gfx != IntPtr.Zero) GdipDeleteGraphics(gfx);
                if (dstBmp != IntPtr.Zero) GdipDisposeImage(dstBmp);
                if (srcBmp != IntPtr.Zero) GdipDisposeImage(srcBmp);
                if (pinned.IsAllocated) pinned.Free();
            }
        }

        private static void DrawNormalizedGridOverlay(IntPtr gfx, int width, int height)
        {
            IntPtr pen = IntPtr.Zero;
            IntPtr fontFamily = IntPtr.Zero;
            IntPtr font = IntPtr.Zero;
            IntPtr brush = IntPtr.Zero;

            try
            {
                if (GdipCreatePen1(0x8800E5FFu, 1.0f, UnitPixel, out pen) != 0 || pen == IntPtr.Zero)
                {
                    return;
                }

                bool hasText =
                    GdipCreateFontFamilyFromName("Segoe UI", IntPtr.Zero, out fontFamily) == 0 &&
                    fontFamily != IntPtr.Zero &&
                    GdipCreateFont(fontFamily, 11.0f, 1, UnitPixel, out font) == 0 &&
                    font != IntPtr.Zero &&
                    GdipCreateSolidFill(0xDD00F5FFu, out brush) == 0 &&
                    brush != IntPtr.Zero;

                for (int i = 1; i <= 9; i++)
                {
                    float frac = i / 10.0f;
                    float x = frac * width;
                    float y = frac * height;
                    GdipDrawLine(gfx, pen, x, 0, x, height);
                    GdipDrawLine(gfx, pen, 0, y, width, y);

                    if (hasText)
                    {
                        string lbl = $"0.{i}";
                        var topRect = new RectF { X = x + 2, Y = 2, Width = 36, Height = 18 };
                        var leftRect = new RectF { X = 2, Y = y + 2, Width = 36, Height = 18 };
                        GdipDrawString(gfx, lbl, lbl.Length, font, ref topRect, IntPtr.Zero, brush);
                        GdipDrawString(gfx, lbl, lbl.Length, font, ref leftRect, IntPtr.Zero, brush);
                    }
                }
            }
            catch
            {
                // Grid overlay is strictly best-effort; never fail capture because of font/overlay errors.
            }
            finally
            {
                if (brush != IntPtr.Zero) GdipDeleteBrush(brush);
                if (font != IntPtr.Zero) GdipDeleteFont(font);
                if (fontFamily != IntPtr.Zero) GdipDeleteFontFamily(fontFamily);
                if (pen != IntPtr.Zero) GdipDeletePen(pen);
            }
        }

        private static bool EnsureGdiPlus()
        {
            if (_gdiPlusInitialized) return true;
            lock (GdiPlusInitLock)
            {
                if (_gdiPlusInitialized) return true;
                var input = new GdiplusStartupInput { GdiplusVersion = 1 };
                int status = GdiplusStartup(out _gdiPlusToken, ref input, IntPtr.Zero);
                _gdiPlusInitialized = status == 0;
                return _gdiPlusInitialized;
            }
        }
    }
}
