// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 千本木碧音

using System.Diagnostics;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Meltype.Diagnostics;

namespace Meltype.Composition;

internal sealed unsafe class SteamVrPopup : IDisposable
{
    private readonly CompositionWindow _window;
    private readonly Func<bool> _enabled;
    private readonly Action<bool>? _runningChanged;
    public bool Connected => _connected;
    private bool _reportedRunning, _runtimeRunning;
    private nint* _system;
    private float[]? _placement;
    private int _grabbed = -1;
    private Vector3 _grabOffset;
    private Vector3 _godanOffset;
    private float _popupHeight;
    private ulong _heldGrips;
    private bool _gripsReady;

    // ネイティブ関数が構造体へ直接書き込む。
#pragma warning disable CS0649
    private struct DevicePose
    {
        public fixed float Matrix[12];
        public fixed float Velocity[6];
        public int TrackingResult;
        public byte Valid, Connected;
    }

#pragma warning restore CS0649

    private struct ControllerState
    {
        public uint Packet;
        public ulong Pressed, Touched;
        public fixed float Axes[10];
    }

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 50 };
    private Task _work = Task.CompletedTask;
    private bool _dirty = true;
    private volatile bool _connected;
    private Process? _server;
    private nint _library;
    private bool _initialized;
    private nint* _overlay;
    private ulong _handle;
    private long _retryAfter;
    private bool _shown;
    private volatile bool _positioned;

    public SteamVrPopup(CompositionWindow window, Func<bool> enabled, Action<bool>? runningChanged)
    {
        _window = window;
        _enabled = enabled;
        _runningChanged = runningChanged;
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return;
        _window.Invalidated += OnInvalidated;
        _window.VisibleChanged += OnVisibilityChanged;
        _timer.Tick += (_, _) => Update();
        _timer.Start();
    }

    private void OnInvalidated(object? sender, InvalidateEventArgs e) => _dirty = true;

    private void OnVisibilityChanged(object? sender, EventArgs e)
    {
        _dirty = true;
        if (!_window.Visible) Update();
    }

    private void Update()
    {
        if (!_work.IsCompleted) return;
        if (_reportedRunning != _runtimeRunning)
        {
            _reportedRunning = _runtimeRunning;
            _runningChanged?.Invoke(_reportedRunning);
        }
        var enabled = _enabled();
        if (!_connected && Environment.TickCount64 < _retryAfter) return;
        var visible = enabled && _window.Visible;
        Bitmap? frame = null;
        if (!visible || !_connected) _dirty = true;
        else if (_dirty || !_positioned)
        {
            // WinForms の描画は UI スレッドで行い、SteamVR への転送は別スレッドに任せる。
            frame = _window.RenderVrFrame();
            _dirty = false;
        }
        var opacity = visible ? (float)_window.Opacity : 1f;
        _work = Task.Run(() => Present(visible, frame, opacity));
    }

    private void Present(bool visible, Bitmap? frame, float opacity)
    {
        using var image = frame;
        try
        {
            if (_server is { HasExited: true })
            {
                Disconnect();
                _server.Dispose();
                _server = null;
                _placement = null;
                _godanOffset = Vector3.Zero;
                _runtimeRunning = false;
            }
            if (!_connected)
            {
                if (Environment.TickCount64 < _retryAfter) return;
                _retryAfter = Environment.TickCount64 + 2000;
                Connect();
                return;
            }
            if (!visible)
            {
                if (_shown) Check(((delegate* unmanaged[Stdcall]<ulong, int>)_overlay[44])(_handle));
                _shown = false;
                _grabbed = -1;
                _gripsReady = false;
                return;
            }
            if (image is not null)
                _popupHeight = OverlayWidth(image) * image.Height / image.Width;
            if (PlaceAndMove() && image is not null) Upload(image, opacity);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or InvalidOperationException or
            DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Log.Warn($"SteamVR に変換ボックスを表示できませんでした ({ex.Message})。");
            Disconnect();
            _retryAfter = Environment.TickCount64 + 2000;
        }
    }

    private void Connect()
    {
        // 稼働中の SteamVR と同じ場所の DLL を使う。Background (3) は SteamVR を起動しない。
        if (_server is null)
        {
            using var current = Process.GetCurrentProcess();
            foreach (var process in Process.GetProcessesByName("vrserver"))
            {
                if (_server is null && process.SessionId == current.SessionId) _server = process;
                else process.Dispose();
            }
            if (_server is not null) _runtimeRunning = true;
        }
        if (_server is null) return;
        var directory = Path.GetDirectoryName(_server.MainModule?.FileName);
        if (directory is null)
        {
            Disconnect();
            return;
        }
        _library = NativeLibrary.Load(Path.Combine(directory, "openvr_api.dll"));
        var init = (delegate* unmanaged[Cdecl]<int*, int, byte*, uint>)Export("VR_InitInternal2");
        int error = 0;
        init(&error, 3, null);
        if (error != 0)
        {
            Disconnect();
            return;
        }
        _initialized = true;
        // 関数表の添字は Valve の openvr_capi.h の IVROverlay_028 に対応する。
        var getInterface = (delegate* unmanaged[Cdecl]<byte*, int*, nint>)Export("VR_GetGenericInterface");
        fixed (byte* version = "FnTable:IVROverlay_028\0"u8)
            _overlay = (nint*)getInterface(version, &error);
        if (error != 0 || _overlay == null) throw new InvalidOperationException($"IVROverlay_028: {error}");
        ulong handle = 0;
        fixed (byte* key = "meltype.keyboard.composition\0"u8)
        fixed (byte* name = "Meltype Keyboard\0"u8)
            Check(((delegate* unmanaged[Stdcall]<byte*, byte*, ulong*, int>)_overlay[1])(key, name, &handle));
        _handle = handle;
        fixed (byte* version = "FnTable:IVRSystem_026\0"u8)
            _system = (nint*)getInterface(version, &error);
        if (error != 0 || _system == null) throw new InvalidOperationException($"IVRSystem_026: {error}");
        _connected = true;
    }

    private const int Standing = 1;
    private const ulong Grip = 1ul << 2; // OpenVR の k_EButton_Grip

    private bool PlaceAndMove()
    {
        const int deviceCount = 64;
        DevicePose* poses = stackalloc DevicePose[deviceCount];
        ((delegate* unmanaged[Stdcall]<int, float, DevicePose*, uint, void>)_system[12])(Standing, 0, poses, deviceCount);
        if (!_positioned)
        {
            if (_placement is null)
            {
                if (poses[0].Valid == 0) return false;
                float* hmd = poses[0].Matrix;
                var forward = Vector3.Normalize(new Vector3(-hmd[2], 0, -hmd[10]));
                if (!float.IsFinite(forward.X)) forward = -Vector3.UnitZ;
                var right = Vector3.Cross(forward, Vector3.UnitY);
                var position = new Vector3(hmd[3], hmd[7] - 0.20f, hmd[11]) + forward * 0.85f;
                _placement = [right.X, 0, -forward.X, position.X, 0, 1, 0, position.Y, right.Z, 0, -forward.Z, position.Z];
            }
            _positioned = true;
        }

        // VRGODAN の位置は毎回取得するので、キーボードを動かしても上部に追従する。
        float* godan = stackalloc float[12];
        var attached = TryGetGodanPlacement(godan);
        var origin = attached ? Position(godan) + _godanOffset : Vector3.Zero;

        // 表示時にすでに握っているグリップは、一度離してから使う。
        ulong grips = 0;
        for (var i = 1; i < deviceCount; i++)
        {
            if (poses[i].Valid == 0 || poses[i].Connected == 0) continue;
            ControllerState state = default;
            if (((delegate* unmanaged[Stdcall]<uint, ControllerState*, uint, byte>)_system[37])(
                    (uint)i, &state, (uint)sizeof(ControllerState)) == 0) continue;
            var bit = 1ul << i;
            if (!GripPressed((uint)i, &state, (_heldGrips & bit) != 0)) continue;
            grips |= bit;
            var hand = Position(poses[i].Matrix);
            if (_grabbed == i)
            {
                var position = hand + _grabOffset;
                SetPosition(_placement!, position);
                if (attached)
                {
                    origin = position;
                    _godanOffset = position - Position(godan);
                }
            }
            else if (_shown && _gripsReady && _grabbed < 0 && (_heldGrips & bit) == 0)
            {
                _grabbed = i;
                _grabOffset = (attached ? origin : new Vector3(_placement![3], _placement[7], _placement[11])) - hand;
            }
        }

        if (_grabbed >= 0 && (grips & (1ul << _grabbed)) == 0) _grabbed = -1;
        _heldGrips = grips;
        if (grips == 0) _gripsReady = true;
        if (attached)
        {
            godan[3] = origin.X;
            godan[7] = origin.Y;
            godan[11] = origin.Z;
            ApplyPlacement(godan);
        }
        else
        {
            fixed (float* matrix = _placement) ApplyPlacement(matrix);
        }
        return true;
    }

    private bool GripPressed(uint device, ControllerState* state, bool held)
    {
        // Oculus Touch などは握り込み量を legacy axis 2 にも送る。
        // 軸がトリガー型なら握り込みを使い、デジタルグリップは押下ビットを使う。
        int error = 0;
        var axisType = ((delegate* unmanaged[Stdcall]<uint, int, int*, int>)_system[24])(device, 3004, &error);
        return error == 0 && axisType == 3
            ? state->Axes[4] >= (held ? 0.55f : 0.80f)
            : (state->Pressed & Grip) != 0;
    }

    private bool TryGetGodanPlacement(float* matrix)
    {
        ulong handle = 0;
        fixed (byte* name = "local.stickkeyboard.prototype\0"u8)
            if (((delegate* unmanaged[Stdcall]<byte*, ulong*, int>)_overlay[0])(name, &handle) != 0) return false;
        if (((delegate* unmanaged[Stdcall]<ulong, byte>)_overlay[45])(handle) == 0) return false;
        int space = 0;
        if (((delegate* unmanaged[Stdcall]<ulong, int*, float*, int>)_overlay[34])(handle, &space, matrix) != 0 || space != Standing)
            return false;
        float width = 0;
        if (((delegate* unmanaged[Stdcall]<ulong, float*, int>)_overlay[23])(handle, &width) != 0) return false;
        uint pixelsX = 0, pixelsY = 0;
        if (((delegate* unmanaged[Stdcall]<ulong, uint*, uint*, int>)_overlay[66])(handle, &pixelsX, &pixelsY) != 0 || pixelsX == 0 || pixelsY == 0)
        {
            // VRGODAN の描画サイズ。描画中にテクスチャ情報を取得できない場合に使う。
            pixelsX = 1184;
            pixelsY = 494;
        }
        var height = width * pixelsY / pixelsX;
        var up = new Vector3(matrix[1], matrix[5], matrix[9]);
        var position = Position(matrix) + up * ((height + _popupHeight) * 0.5f + 0.010f);
        matrix[3] = position.X;
        matrix[7] = position.Y;
        matrix[11] = position.Z;
        return true;
    }

    private static Vector3 Position(float* matrix) => new(matrix[3], matrix[7], matrix[11]);

    private static void SetPosition(float[] matrix, Vector3 position)
    {
        matrix[3] = position.X;
        matrix[7] = position.Y;
        matrix[11] = position.Z;
    }

    private void ApplyPlacement(float* matrix) =>
        Check(((delegate* unmanaged[Stdcall]<ulong, int, float*, int>)_overlay[33])(_handle, Standing, matrix));

    private static float OverlayWidth(Bitmap image) =>
        Math.Min(0.7f, Math.Min(image.Width * 0.00085f, 0.28f * image.Width / image.Height));

    private void Upload(Bitmap image, float opacity)
    {
        var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        try
        {
            // GDI の BGRX を OpenVR の RGBA に並べ替える。
            for (var y = 0; y < image.Height; y++)
            {
                var row = (byte*)data.Scan0 + y * data.Stride;
                for (var x = 0; x < image.Width * 4; x += 4)
                {
                    (row[x], row[x + 2]) = (row[x + 2], row[x]);
                    row[x + 3] = 255;
                }
            }
            Check(((delegate* unmanaged[Stdcall]<ulong, float, int>)_overlay[16])(_handle, opacity));
            // 候補の増減に合わせて幅を調整し、文字の見かけの大きさを保つ。
            var width = OverlayWidth(image);
            Check(((delegate* unmanaged[Stdcall]<ulong, float, int>)_overlay[22])(_handle, width));
            Check(((delegate* unmanaged[Stdcall]<ulong, nint, uint, uint, uint, int>)_overlay[62])(
                _handle, data.Scan0, (uint)image.Width, (uint)image.Height, 4));
            if (!_shown) Check(((delegate* unmanaged[Stdcall]<ulong, int>)_overlay[43])(_handle));
            _shown = true;
        }
        finally { image.UnlockBits(data); }
    }

    private nint Export(string name) => NativeLibrary.GetExport(_library, name);

    private static void Check(int error)
    {
        if (error != 0) throw new InvalidOperationException($"OpenVR overlay: {error}");
    }

    private void Disconnect()
    {
        _connected = false;
        _positioned = false;
        _grabbed = -1;
        _gripsReady = false;
        _system = null;
        _shown = false;
        _handle = 0;
        _overlay = null;
        if (_initialized) ((delegate* unmanaged[Cdecl]<void>)Export("VR_ShutdownInternal"))();
        _initialized = false;
        if (_library != 0) NativeLibrary.Free(_library);
        _library = 0;

    }

    public void Dispose()
    {
        _timer.Dispose();
        _window.Invalidated -= OnInvalidated;
        _window.VisibleChanged -= OnVisibilityChanged;
        _work.GetAwaiter().GetResult();
        Disconnect();
        _server?.Dispose();
    }
}
