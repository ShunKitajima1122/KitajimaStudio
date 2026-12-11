using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

sealed class FlkeyPads : IDisposable
{
    public const int Count = 16;
    public const int PadLayout = 2; // FLkey Channel Rack
    static readonly byte[] ChannelRackNotes = { 96, 97, 98, 99, 100, 101, 102, 103, 112, 113, 114, 115, 116, 117, 118, 119 };
    static readonly byte[] LedHeader = { 0xF0, 0x00, 0x20, 0x29, 0x02, 0x11, 0x01 };
    readonly int[] _colors = new int[Count];
    const uint StillPlaying = 65;
    static readonly uint HeaderSize = (uint)Marshal.SizeOf(typeof(MidiHeader));
    IntPtr _input;
    IntPtr _output;
    string _keyboard;
    bool _inDawMode;
    bool _drivesPadLeds;

    public bool OwnsInput(IntPtr handle)
    {
        return _input != IntPtr.Zero && handle == _input;
    }

    public static int PressedPad(int packed)
    {
        if ((packed & 0xF0) != 0x90 || ((packed >> 16) & 0x7F) == 0)
            return -1;
        return ChannelRackPadIndex((packed >> 8) & 0x7F);
    }

    public static int ChannelRackPadIndex(int note)
    {
        return Array.IndexOf(ChannelRackNotes, (byte)note);
    }

    public void Open(string keyboard, IntPtr window, bool monitorControls = false)
    {
        if (keyboard == null)
            throw new InvalidOperationException("FLkey 37 を USB で接続してから開始してください。");

        int input = FindDawPort(keyboard, true);
        int output = FindDawPort(keyboard, false);
        if (input < 0 || output < 0)
            throw new InvalidOperationException("FLkey の DAW 用 MIDI ポートが見つかりません。USB 接続を確認してください。");

        _drivesPadLeds = !monitorControls;
        try
        {
            Check(MidiInput.Open((uint)input, window, out _input));
            IntPtr opened;
            Check(midiOutOpen(out opened, (uint)output, IntPtr.Zero, IntPtr.Zero, 0));
            _output = opened;
            _keyboard = keyboard;
            SendShort(0x9F, 0x0C, 0x7F); // Enter DAW mode.
            _inDawMode = true;
            SendShort(0xBF, 0x03, PadLayout);
            if (monitorControls)
            {
                SendShort(0xBF, 0x09, 0x04); // Channel Volume pot mode.
                SendShort(0xBF, 0x2E, 0x00); // Request the current Scale mode state.
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public bool IsPresent()
    {
        return _keyboard != null && FindDawPort(_keyboard, true) >= 0 && FindDawPort(_keyboard, false) >= 0;
    }

    static int FindDawPort(string keyboard, bool input)
    {
        uint count = input ? MidiInput.Count : midiOutGetNumDevs();
        for (uint i = 0; i < count; i++)
        {
            string name = input ? MidiInput.GetName(i) : GetOutputName(i);
            if (MatchesDawPort(keyboard, name, input))
                return (int)i;
        }
        return -1;
    }

    static bool MatchesDawPort(string keyboard, string port, bool input)
    {
        if (port == null)
            return false;

        // The Windows USB MIDI driver can expose the second endpoint as MIDIIN2/MIDIOUT2.
        string prefix = input ? "MIDIIN2" : "MIDIOUT2";
        if (port.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            string wrappedName = port.Substring(prefix.Length).Trim();
            string expected = "(" + keyboard + ")";
            if (string.Equals(wrappedName, expected, StringComparison.OrdinalIgnoreCase) ||
                (port.Length == 31 && expected.StartsWith(wrappedName, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        const string midiSuffix = " MIDI";
        string baseName = keyboard.EndsWith(midiSuffix, StringComparison.OrdinalIgnoreCase)
            ? keyboard.Substring(0, keyboard.Length - midiSuffix.Length)
            : keyboard;
        return string.Equals(port, baseName + " DAW", StringComparison.OrdinalIgnoreCase);
    }

    static string GetOutputName(uint index)
    {
        MidiOutCaps caps;
        return midiOutGetDevCaps(new UIntPtr(index), out caps, (uint)Marshal.SizeOf(typeof(MidiOutCaps))) == 0
            ? caps.Name.Trim()
            : null;
    }

    void SendShort(int status, int data1, int data2)
    {
        Check(midiOutShortMsg(_output, (uint)(status | (data1 << 8) | (data2 << 16))));
    }

    public void SetColor(int pad, Color rgb)
    {
        byte[] message = LedMessage(5);
        WriteColor(message, LedHeader.Length, pad, rgb);
        SendSysEx(message);
        _colors[pad] = rgb.ToArgb() & 0xFFFFFF;
    }

    public void SetFrame(Color[] frame)
    {
        int changed = 0;
        for (int pad = 0; pad < Count; pad++)
            if (_colors[pad] != (frame[pad].ToArgb() & 0xFFFFFF))
                changed++;
        if (changed == 0)
            return;

        byte[] message = LedMessage(changed * 5);
        int offset = LedHeader.Length;
        for (int pad = 0; pad < Count; pad++)
        {
            if (_colors[pad] == (frame[pad].ToArgb() & 0xFFFFFF))
                continue;
            WriteColor(message, offset, pad, frame[pad]);
            offset += 5;
        }

        SendSysEx(message);
        for (int pad = 0; pad < Count; pad++)
            _colors[pad] = frame[pad].ToArgb() & 0xFFFFFF;
    }

    static void WriteColor(byte[] message, int offset, int pad, Color rgb)
    {
        // The FLkey LED protocol uses 7-bit RGB values and the note of the active pad layout.
        message[offset] = 0x43;
        message[offset + 1] = ChannelRackNotes[pad];
        message[offset + 2] = (byte)(rgb.R >> 1);
        message[offset + 3] = (byte)(rgb.G >> 1);
        message[offset + 4] = (byte)(rgb.B >> 1);
    }

    static byte[] LedMessage(int payloadLength)
    {
        byte[] message = new byte[LedHeader.Length + payloadLength + 1];
        LedHeader.CopyTo(message, 0);
        message[message.Length - 1] = 0xF7;
        return message;
    }

    public void Clear()
    {
        byte[] message = LedMessage(Count * 3);
        for (int pad = 0; pad < Count; pad++)
        {
            int offset = LedHeader.Length + pad * 3;
            message[offset] = 0x40;
            message[offset + 1] = ChannelRackNotes[pad];
        }
        SendSysEx(message);
        Array.Clear(_colors, 0, _colors.Length);
    }

    void SendSysEx(byte[] bytes)
    {
        IntPtr data = Marshal.AllocHGlobal(bytes.Length);
        IntPtr header = IntPtr.Zero;
        bool prepared = false;
        try
        {
            header = Marshal.AllocHGlobal((int)HeaderSize);
            Marshal.Copy(bytes, 0, data, bytes.Length);
            Marshal.StructureToPtr(new MidiHeader
            {
                Data = data,
                BufferLength = (uint)bytes.Length,
                Reserved = new UIntPtr[8]
            }, header, false);
            Check(midiOutPrepareHeader(_output, header, HeaderSize));
            prepared = true;
            Check(midiOutLongMsg(_output, header, HeaderSize));

            Stopwatch elapsed = Stopwatch.StartNew();
            uint result = midiOutUnprepareHeader(_output, header, HeaderSize);
            while (result == StillPlaying && elapsed.ElapsedMilliseconds < 150)
            {
                Thread.Sleep(1);
                result = midiOutUnprepareHeader(_output, header, HeaderSize);
            }
            if (result == StillPlaying)
                throw new InvalidOperationException("FLkey の LED への送信がタイムアウトしました。");
            Check(result);
            prepared = false;
        }
        finally
        {
            if (prepared)
            {
                // A queued MIDIHDR must stay alive until the driver returns it.
                midiOutReset(_output);
                prepared = midiOutUnprepareHeader(_output, header, HeaderSize) == StillPlaying;
            }
            if (!prepared)
            {
                if (header != IntPtr.Zero)
                    Marshal.FreeHGlobal(header);
                Marshal.FreeHGlobal(data);
            }
        }
    }

    static void Check(uint result)
    {
        if (result == 4)
            throw new InvalidOperationException("FLkey の DAW ポートを使用中です。FL Studio などを閉じて再挑戦してください。");
        if (result != 0)
            throw new InvalidOperationException("FLkey の DAW ポートで MIDI エラーが発生しました (" + result + ")。");
    }

    public void Dispose()
    {
        IntPtr input = _input;
        _input = IntPtr.Zero;
        MidiInput.Close(input);
        if (_output != IntPtr.Zero)
        {
            if (_inDawMode)
            {
                if (_drivesPadLeds)
                {
                    try
                    {
                        Clear();
                    }
                    catch (InvalidOperationException)
                    {
                        // A detached device cannot accept an LED update.
                    }
                }
                midiOutShortMsg(_output, 0x0C9F); // Exit DAW mode.
            }
            midiOutReset(_output);
            midiOutClose(_output);
            _output = IntPtr.Zero;
        }
        _inDawMode = false;
        _keyboard = null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MidiOutCaps
    {
        public ushort Manufacturer, Product;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
        public ushort Technology, Voices, Notes, ChannelMask;
        public uint Support;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct MidiHeader
    {
        public IntPtr Data;
        public uint BufferLength, BytesRecorded;
        public UIntPtr User;
        public uint Flags;
        public IntPtr Next;
        public UIntPtr DriverReserved;
        public uint Offset;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public UIntPtr[] Reserved;
    }

    [DllImport("winmm.dll")] static extern uint midiOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint midiOutGetDevCaps(UIntPtr device, out MidiOutCaps caps, uint size);
    [DllImport("winmm.dll")] static extern uint midiOutOpen(out IntPtr handle, uint device, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern uint midiOutShortMsg(IntPtr handle, uint message);
    [DllImport("winmm.dll")] static extern uint midiOutPrepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint midiOutLongMsg(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint midiOutUnprepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint midiOutReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint midiOutClose(IntPtr handle);
}
