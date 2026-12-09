using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

sealed class PianoSample
{
    public short[] Data;
    public int Root, Fine, Rate, LoopStart, LoopEnd;

    struct Chunk
    {
        public string Name;
        public int Start, End;
    }

    static IEnumerable<Chunk> Chunks(byte[] bytes, int start, int end)
    {
        while (start + 8 <= end)
        {
            string name = Encoding.ASCII.GetString(bytes, start, 4);
            int length = BitConverter.ToInt32(bytes, start + 4);
            int content = start + 8;
            if (length < 0 || length > end - content)
                throw new InvalidDataException("ピアノ音源の形式を読み取れません。");
            int next = content + length;
            if (name == "RIFF" || name == "LIST")
            {
                name = Encoding.ASCII.GetString(bytes, content, 4);
                content += 4;
            }
            yield return new Chunk { Name = name, Start = content, End = next };
            start = next + (length & 1);
        }
    }

    static Chunk Find(byte[] bytes, Chunk parent, string name)
    {
        foreach (Chunk child in Chunks(bytes, parent.Start, parent.End))
            if (child.Name == name)
                return child;
        throw new InvalidDataException("ピアノ音源に " + name + " が見つかりません。");
    }

    public static PianoSample[] Load()
    {
        string path = Path.Combine(Environment.SystemDirectory, "drivers", "gm.dls");
        byte[] bytes = File.ReadAllBytes(path);
        Chunk root = Find(bytes, new Chunk { End = bytes.Length }, "DLS ");
        Chunk instruments = Find(bytes, root, "lins");
        Chunk pool = Find(bytes, root, "wvpl");
        Chunk table = Find(bytes, root, "ptbl");
        int firstCue = table.Start + BitConverter.ToInt32(bytes, table.Start);

        foreach (Chunk instrument in Chunks(bytes, instruments.Start, instruments.End))
        {
            if (instrument.Name != "ins ")
                continue;
            int header = Find(bytes, instrument, "insh").Start;
            if (BitConverter.ToUInt32(bytes, header + 4) != 0 ||
                BitConverter.ToUInt32(bytes, header + 8) != 0)
                continue;

            PianoSample[] keys = new PianoSample[128];
            Chunk regions = Find(bytes, instrument, "lrgn");
            foreach (Chunk region in Chunks(bytes, regions.Start, regions.End))
            {
                if (region.Name != "rgn " && region.Name != "rgn2")
                    continue;
                int range = Find(bytes, region, "rgnh").Start;
                int low = BitConverter.ToUInt16(bytes, range);
                int high = BitConverter.ToUInt16(bytes, range + 2);
                int link = Find(bytes, region, "wlnk").Start;
                int cue = BitConverter.ToInt32(bytes, link + 8);
                int waveOffset = pool.Start + BitConverter.ToInt32(bytes, firstCue + cue * 4);
                Chunk wave = Find(bytes, new Chunk { Start = waveOffset, End = pool.End }, "wave");
                int format = Find(bytes, wave, "fmt ").Start;
                if (BitConverter.ToUInt16(bytes, format) != 1 ||
                    BitConverter.ToUInt16(bytes, format + 2) != 1 ||
                    BitConverter.ToUInt16(bytes, format + 14) != 16)
                    throw new InvalidDataException("ピアノ音源のPCM形式に対応していません。");

                Chunk data = Find(bytes, wave, "data");
                int tuning = Find(bytes, region, "wsmp").Start;
                PianoSample sample = new PianoSample
                {
                    Data = new short[(data.End - data.Start) / 2],
                    Rate = BitConverter.ToInt32(bytes, format + 4),
                    Root = BitConverter.ToUInt16(bytes, tuning + 4),
                    Fine = BitConverter.ToInt16(bytes, tuning + 6)
                };
                Buffer.BlockCopy(bytes, data.Start, sample.Data, 0, sample.Data.Length * 2);
                if (BitConverter.ToUInt32(bytes, tuning + 16) > 0)
                {
                    int loop = tuning + BitConverter.ToInt32(bytes, tuning);
                    int start = BitConverter.ToInt32(bytes, loop + 8);
                    int length = BitConverter.ToInt32(bytes, loop + 12);
                    if (start >= 0 && length > 1 && length <= sample.Data.Length - start)
                    {
                        sample.LoopStart = start;
                        sample.LoopEnd = start + length;
                    }
                }
                for (int note = low; note <= Math.Min(high, 127); note++)
                    keys[note] = sample;
            }
            if (Array.Exists(keys, sample => sample == null))
                throw new InvalidDataException("ピアノ音源に一部の音域がありません。");
            return keys;
        }
        throw new InvalidDataException("Windowsのピアノ音源が見つかりません。");
    }
}

sealed class Piano : IDisposable
{
    public enum Drum { Kick, Snare, HiHat }

    const int Rate = 44100;
    const int FirstDrumNote = 128;
    static readonly PianoSample[] DrumSamples = CreateDrumSamples();
    const int Frames = 441; // 10 ms per buffer at 44.1 kHz.
    const int BufferCount = 7;
    const int Done = 1;
    readonly PianoSample[] _keys = PianoSample.Load();
    readonly object _gate = new object();
    readonly List<Voice> _voices = new List<Voice>(64);
    public const int PadGameChannel = 17; // MIDI uses 0–15 and the on-screen keys use 16.
    readonly bool[] _pedal = new bool[PadGameChannel + 1];
    readonly ManualResetEvent _ready = new ManualResetEvent(false);
    readonly IntPtr[] _headers = new IntPtr[BufferCount];
    readonly IntPtr[] _data = new IntPtr[BufferCount];
    readonly bool[] _prepared = new bool[BufferCount];
    readonly uint _headerSize = (uint)Marshal.SizeOf(typeof(WaveHeader));
    readonly short[] _pcm = new short[Frames * 2];
    readonly double[] _mix = new double[Frames];
    IntPtr _output;
    Thread _worker;
    volatile bool _stop;
    public volatile string Error;
    public volatile int Peak;
    double _volume = 0.65;

    sealed class Voice
    {
        public PianoSample Sample;
        public int Channel, Note;
        public bool Held = true;
        public double Position, Step, Level;
        public int Age, HeldFrames;
        public double Release = 1;
    }

    public Piano()
    {
        try
        {
            WaveFormat format = new WaveFormat
            {
                Tag = 1, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 4,
                Align = 4, Bits = 16
            };
            Check(waveOutOpen(out _output, new UIntPtr(uint.MaxValue), ref format,
                _ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000));
            Check(waveOutPause(_output));
            _ready.Reset();
            for (int i = 0; i < _headers.Length; i++)
            {
                _data[i] = Marshal.AllocHGlobal(_pcm.Length * sizeof(short));
                _headers[i] = Marshal.AllocHGlobal((int)_headerSize);
                Marshal.StructureToPtr(new WaveHeader
                {
                    Data = _data[i],
                    Length = (uint)(_pcm.Length * sizeof(short))
                }, _headers[i], false);
                Check(waveOutPrepareHeader(_output, _headers[i], _headerSize));
                _prepared[i] = true;
                Queue(i);
            }
            Check(waveOutRestart(_output));
            _worker = new Thread(Play) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            _worker.Start();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Volume(int percent)
    {
        lock (_gate)
            _volume = percent / 100.0;
    }

    public void Note(int channel, int note, int velocity, int holdMilliseconds = 0)
    {
        PlaySample(channel, note, velocity, holdMilliseconds, velocity == 0 ? null : _keys[note]);
    }

    public void PlayCountInDrum(Drum drum, int velocity)
    {
        PlaySample(PadGameChannel, FirstDrumNote + (int)drum, velocity, 0, DrumSamples[(int)drum]);
    }

    void PlaySample(int channel, int note, int velocity, int holdMilliseconds, PianoSample sample)
    {
        lock (_gate)
        {
            foreach (Voice voice in _voices)
                if (voice.Channel == channel && voice.Note == note)
                    voice.Held = false;
            if (velocity == 0)
                return;
            if (_voices.Count == 64)
                _voices.RemoveAt(0);
            _voices.Add(new Voice
            {
                Sample = sample, Channel = channel, Note = note,
                HeldFrames = holdMilliseconds == 0 ? int.MaxValue : Rate * holdMilliseconds / 1000,
                Step = sample.Rate / (double)Rate * Math.Pow(2, (note - sample.Root + sample.Fine / 100.0) / 12),
                Level = .62 * Math.Pow(velocity / 127.0, 1.4)
            });
        }
    }

    static PianoSample[] CreateDrumSamples()
    {
        var noise = new Random(73);
        double previous = 0;
        var samples = new PianoSample[3];
        samples[(int)Drum.Kick] = MakeDrumSample(Drum.Kick, .20, time =>
        {
            double phase = 2 * Math.PI * (45 * time + 2.4 * (1 - Math.Exp(-40 * time)));
            return .9 * Math.Sin(phase) * Math.Exp(-22 * time);
        });
        samples[(int)Drum.Snare] = MakeDrumSample(Drum.Snare, .16, time =>
        {
            double body = Math.Sin(2 * Math.PI * 185 * time) * Math.Exp(-38 * time);
            double rattle = (noise.NextDouble() * 2 - 1) * Math.Exp(-22 * time);
            return .25 * body + .65 * rattle;
        });
        samples[(int)Drum.HiHat] = MakeDrumSample(Drum.HiHat, .075, time =>
        {
            double next = noise.NextDouble() * 2 - 1;
            double brightNoise = (next - previous) / 2;
            previous = next;
            return .65 * brightNoise * Math.Exp(-44 * time);
        });
        return samples;
    }

    static PianoSample MakeDrumSample(Drum drum, double seconds, Func<double, double> waveform)
    {
        short[] data = new short[(int)(Rate * seconds)];
        for (int frame = 0; frame < data.Length; frame++)
        {
            double time = frame / (double)Rate;
            double edgeFade = Math.Min(1, Math.Min(time / .001, (data.Length - 1 - frame) / (Rate * .004)));
            data[frame] = (short)(short.MaxValue * waveform(time) * edgeFade);
        }
        return new PianoSample { Data = data, Rate = Rate, Root = FirstDrumNote + (int)drum };
    }

    public void Sustain(int channel, bool down)
    {
        lock (_gate)
            _pedal[channel] = down;
    }

    public void Clear(int channel, bool immediate)
    {
        lock (_gate)
        {
            if (immediate)
                _voices.RemoveAll(voice => channel < 0 || voice.Channel == channel);
            else
                foreach (Voice voice in _voices)
                    if (channel < 0 || voice.Channel == channel)
                        voice.Held = false;
            if (channel < 0)
                Array.Clear(_pedal, 0, _pedal.Length);
            else if (immediate)
                _pedal[channel] = false;
        }
    }

    static readonly double ReleaseStep = Math.Exp(-1.0 / (Rate * .085));

    void Render()
    {
        Array.Clear(_mix, 0, Frames);
        double volume;
        lock (_gate)
        {
            volume = _volume;
            for (int v = _voices.Count - 1; v >= 0; v--)
            {
                Voice voice = _voices[v];
                PianoSample sample = voice.Sample;
                int releaseFrame = Frames;
                if (!_pedal[voice.Channel])
                    releaseFrame = voice.Held ? Math.Max(0, voice.HeldFrames - voice.Age) : 0;
                double naturalDecay = Math.Exp(-(0.4 + voice.Note * voice.Note * .00018) / Rate);
                for (int frame = 0; frame < Frames; frame++)
                {
                    int index = (int)voice.Position;
                    if (index >= sample.Data.Length - 1 || voice.Level * voice.Release < .000035)
                    {
                        _voices.RemoveAt(v);
                        break;
                    }
                    int next = index + 1 == sample.LoopEnd ? sample.LoopStart : index + 1;
                    double fraction = voice.Position - index;
                    double wave = sample.Data[index] + (sample.Data[next] - sample.Data[index]) * fraction;
                    double attack = Math.Min(1, voice.Age++ / 66.0);
                    _mix[frame] += wave * attack * voice.Level * voice.Release;
                    voice.Position += voice.Step;
                    if (sample.LoopEnd > 0 && voice.Position >= sample.LoopEnd)
                        voice.Position = sample.LoopStart +
                            (voice.Position - sample.LoopEnd) % (sample.LoopEnd - sample.LoopStart);
                    if (frame >= releaseFrame)
                        voice.Release *= ReleaseStep;
                    voice.Level *= naturalDecay;
                }
            }
        }
        int peak = 0;
        for (int frame = 0; frame < Frames; frame++)
        {
            double level = _mix[frame] * volume / 32768;
            short value = (short)(32767 * level / (1 + Math.Abs(level)));
            _pcm[frame * 2] = _pcm[frame * 2 + 1] = value;
            peak = Math.Max(peak, Math.Abs((int)value));
        }
        if (peak > Peak)
            Peak = peak;
    }

    void Queue(int i)
    {
        Marshal.Copy(_pcm, 0, _data[i], _pcm.Length);
        Check(waveOutWrite(_output, _headers[i], _headerSize));
    }

    void Play()
    {
        int index = 0;
        int offset = Marshal.OffsetOf(typeof(WaveHeader), "Flags").ToInt32();
        IntPtr audioTask = IntPtr.Zero;
        try
        {
            uint taskIndex = 0;
            audioTask = AvSetMmThreadCharacteristics("Audio", ref taskIndex);
            while (!_stop)
            {
                _ready.WaitOne();
                // Reset before inspecting headers so a completion during rendering still wakes us.
                _ready.Reset();
                while (!_stop && (Marshal.ReadInt32(_headers[index], offset) & Done) != 0)
                {
                    Render();
                    Queue(index);
                    index = (index + 1) % _headers.Length;
                }
            }
        }
        catch (Exception error)
        {
            Error = error.Message;
        }
        finally
        {
            if (audioTask != IntPtr.Zero)
                AvRevertMmThreadCharacteristics(audioTask);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _ready.Set();
        if (_worker != null)
            _worker.Join();
        if (_output != IntPtr.Zero)
            waveOutReset(_output);
        for (int i = 0; i < _headers.Length; i++)
        {
            if (_prepared[i])
                waveOutUnprepareHeader(_output, _headers[i], _headerSize);
            Marshal.FreeHGlobal(_headers[i]);
            Marshal.FreeHGlobal(_data[i]);
        }
        if (_output != IntPtr.Zero)
            waveOutClose(_output);
        _ready.Dispose();
    }

    static void Check(uint result)
    {
        if (result == 0)
            return;
        StringBuilder error = new StringBuilder(256);
        waveOutGetErrorText(result, error, (uint)error.Capacity);
        throw new InvalidOperationException("オーディオ出力エラー (" + result + ") " + error);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint Rate, BytesPerSecond;
        public ushort Align, Bits, Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHeader
    {
        public IntPtr Data;
        public uint Length, Recorded;
        public UIntPtr User;
        public uint Flags, Loops;
        public IntPtr Next;
        public UIntPtr Reserved;
    }

    [DllImport("winmm.dll")] static extern uint waveOutOpen(out IntPtr handle, UIntPtr device, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern uint waveOutPrepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint waveOutUnprepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint waveOutWrite(IntPtr handle, IntPtr header, uint size);
    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] static extern IntPtr AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);
    [DllImport("avrt.dll")] static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint waveOutPause(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint waveOutRestart(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint waveOutReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint waveOutClose(IntPtr handle);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint waveOutGetErrorText(uint result, StringBuilder text, uint count);
}