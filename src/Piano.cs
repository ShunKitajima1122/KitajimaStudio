using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

sealed class InstrumentPreset
{
    public readonly int Program;
    public readonly string Name, PadLabel;

    public InstrumentPreset(int program, string name, string padLabel)
    {
        Program = program;
        Name = name;
        PadLabel = padLabel;
    }
}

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

    public static PianoSample[][] Load(InstrumentPreset[] presets, out PianoSample[] drums)
    {
        string path = Path.Combine(Environment.SystemDirectory, "drivers", "gm.dls");
        byte[] bytes = File.ReadAllBytes(path);
        Chunk root = Find(bytes, new Chunk { End = bytes.Length }, "DLS ");
        Chunk instruments = Find(bytes, root, "lins");
        Chunk pool = Find(bytes, root, "wvpl");
        Chunk table = Find(bytes, root, "ptbl");
        int firstCue = table.Start + BitConverter.ToInt32(bytes, table.Start);

        PianoSample[][] samples = new PianoSample[presets.Length][];
        drums = null;
        foreach (Chunk instrument in Chunks(bytes, instruments.Start, instruments.End))
        {
            if (instrument.Name != "ins ")
                continue;
            int header = Find(bytes, instrument, "insh").Start;
            uint bank = BitConverter.ToUInt32(bytes, header + 4);
            uint program = BitConverter.ToUInt32(bytes, header + 8);
            bool standardDrums = bank == 0x80000000 && program == 0;
            int index = bank == 0 ? Array.FindIndex(presets, preset => preset.Program == program) : -1;
            if (index < 0 && !standardDrums)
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
            if (standardDrums)
                drums = keys;
            else
            {
                if (Array.Exists(keys, sample => sample == null))
                    throw new InvalidDataException(presets[index].Name + "の音源に一部の音域がありません。");
                samples[index] = keys;
            }
        }
        if (drums == null || Array.Exists(samples, instrument => instrument == null))
            throw new InvalidDataException("WindowsのGM音源に必要な楽器が見つかりません。");
        return samples;
    }
}

sealed class Piano : IDisposable
{
    const int Rate = 44100;
    const int CountInKickNote = 128;
    public const int PitchCenter = 8192;
    public const int DefaultVolume = 100;
    public const int DefaultTempo = 120;
    public const int MinimumTempo = 40;
    public const int MaximumTempo = 294;
    public const int ReferencePitch = 440;
    public const int MinimumTuning = -64;
    public const int MaximumTuning = 63;
    static readonly double[] MetronomeAccent = CreateMetronomeClick(1600);
    static readonly double[] MetronomeTick = CreateMetronomeClick(1050);
    static readonly PianoSample CountInKick = CreateCountInKick();
    const int Frames = 441; // 10 ms per buffer at 44.1 kHz.
    const int BufferCount = 7;
    const int Done = 1;
    public static readonly InstrumentPreset[] Instruments =
    {
        new InstrumentPreset(0, "グランドピアノ", "Piano"),
        new InstrumentPreset(4, "エレクトリックピアノ", "E.Piano"),
        new InstrumentPreset(5, "FMエレクトリックピアノ", "FM EP"),
        new InstrumentPreset(6, "ハープシコード", "Harpsi."),
        new InstrumentPreset(11, "ヴィブラフォン", "Vibes"),
        new InstrumentPreset(12, "マリンバ", "Marimba"),
        new InstrumentPreset(16, "ドローバーオルガン", "Organ"),
        new InstrumentPreset(19, "パイプオルガン", "Pipe Org."),
        new InstrumentPreset(24, "ナイロンギター", "Nylon"),
        new InstrumentPreset(25, "スチールギター", "Steel"),
        new InstrumentPreset(32, "アコースティックベース", "A.Bass"),
        new InstrumentPreset(33, "エレクトリックベース", "E.Bass"),
        new InstrumentPreset(40, "ヴァイオリン", "Violin"),
        new InstrumentPreset(48, "ストリングス", "Strings"),
        new InstrumentPreset(56, "トランペット", "Trumpet"),
        new InstrumentPreset(73, "フルート", "Flute"),
        new InstrumentPreset(7, "クラビネット", "Clavi"),
        new InstrumentPreset(8, "チェレスタ", "Celesta"),
        new InstrumentPreset(10, "オルゴール", "M.Box"),
        new InstrumentPreset(14, "チューブラーベル", "Bells"),
        new InstrumentPreset(21, "アコーディオン", "Accordn"),
        new InstrumentPreset(22, "ハーモニカ", "Harm."),
        new InstrumentPreset(26, "ジャズギター", "Jazz Gtr"),
        new InstrumentPreset(30, "ディストーションギター", "Dist Gtr"),
        new InstrumentPreset(35, "フレットレスベース", "Fretless"),
        new InstrumentPreset(38, "シンセベース", "Syn Bass"),
        new InstrumentPreset(42, "チェロ", "Cello"),
        new InstrumentPreset(46, "ハープ", "Harp"),
        new InstrumentPreset(52, "合唱", "Choir"),
        new InstrumentPreset(57, "トロンボーン", "Trombone"),
        new InstrumentPreset(65, "アルトサックス", "Alto Sax"),
        new InstrumentPreset(71, "クラリネット", "Clarinet")
    };

    readonly PianoSample[][] _keys;
    readonly PianoSample[] _drums;
    readonly object _gate = new object();
    readonly List<Voice> _voices = new List<Voice>(64);
    public const int ScreenChannel = 16; // MIDI uses channels 0–15.
    public const int LiveChannelCount = ScreenChannel + 1;
    public const int PadGameChannel = LiveChannelCount;
    public const int PlaybackChannelStart = PadGameChannel + 1;
    readonly Dictionary<int, ChannelSettings> _channels = new Dictionary<int, ChannelSettings>();
    readonly PerformanceEffects _liveEffects = new PerformanceEffects(Rate, Frames);
    readonly PerformanceEffects _playbackEffects = new PerformanceEffects(Rate, Frames);
    readonly ManualResetEvent _ready = new ManualResetEvent(false);
    readonly IntPtr[] _headers = new IntPtr[BufferCount];
    readonly IntPtr[] _data = new IntPtr[BufferCount];
    readonly bool[] _prepared = new bool[BufferCount];
    readonly uint _headerSize = (uint)Marshal.SizeOf(typeof(WaveHeader));
    readonly short[] _pcm = new short[Frames * 2];
    readonly double[] _mix = new double[Frames];
    readonly double[] _rightMix = new double[Frames];
    IntPtr _output;
    Thread _worker;
    volatile bool _stop;
    public volatile string Error;
    public volatile int Peak;
    double _volume = DefaultVolume / 100.0;
    double _tuning = 1;
    bool _metronome;
    int _tempo = DefaultTempo;
    int _beat;
    double _framesUntilBeat;
    double[] _metronomeClick = MetronomeAccent;
    int _clickFrame;

    sealed class ChannelSettings
    {
        public bool Sustain;
        public double PitchBend;
        public double EffectLevel;
        public EffectKind Effect;
    }

    sealed class Voice
    {
        public PianoSample Sample;
        public ChannelSettings Settings;
        public int Channel, Note;
        public bool Held = true;
        public bool Drum;
        public double Position, Step, Level;
        public int Age, HeldFrames;
        public double Release = 1;
    }

    public Piano()
    {
        _keys = PianoSample.Load(Instruments, out _drums);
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

    // Shifts the A4 reference by the given number of hertz; every pitched note moves by the same ratio.
    public void SetTuning(int offsetHz)
    {
        int clamped = Math.Max(MinimumTuning, Math.Min(MaximumTuning, offsetHz));
        lock (_gate)
            _tuning = (ReferencePitch + clamped) / (double)ReferencePitch;
    }

    public void PitchBend(int channel, int offset)
    {
        double semitones = 2.0 * offset / (offset > 0 ? PitchCenter - 1 : PitchCenter);
        lock (_gate)
            GetChannel(channel).PitchBend = Math.Pow(2, semitones / 12) - 1;
    }

    public static int EffectPercent(int value)
    {
        return value * 2;
    }

    public void SetEffectAmount(int channel, int value)
    {
        lock (_gate)
            GetChannel(channel).EffectLevel = .82 * EffectPercent(value) / 100;
    }

    public void SelectEffect(int channel, EffectKind effect)
    {
        lock (_gate)
            GetChannel(channel).Effect = effect;
    }

    ChannelSettings GetChannel(int channel)
    {
        ChannelSettings settings;
        if (!_channels.TryGetValue(channel, out settings))
        {
            settings = new ChannelSettings();
            _channels.Add(channel, settings);
        }
        return settings;
    }

    public void SetMetronome(bool enabled)
    {
        lock (_gate)
        {
            _metronome = enabled;
            _beat = 0;
            _framesUntilBeat = 0;
        }
    }

    public void SetTempo(int bpm)
    {
        lock (_gate)
        {
            _framesUntilBeat *= _tempo / (double)bpm;
            _tempo = bpm;
        }
    }

    public void Note(int channel, int note, int velocity, int holdMilliseconds = 0, int instrument = 0)
    {
        PlaySample(channel, note, velocity, holdMilliseconds, velocity == 0 ? null : _keys[instrument][note]);
    }

    public void Drum(int channel, int note, int velocity)
    {
        PianoSample sample = _drums[note];
        if (sample != null && velocity > 0)
            PlaySample(channel, note, velocity, 0, sample, drum: true);
    }

    public void PlayCountInKick(int velocity)
    {
        PlaySample(PadGameChannel, CountInKickNote, velocity, 0, CountInKick);
    }

    void PlaySample(int channel, int note, int velocity, int holdMilliseconds, PianoSample sample, bool drum = false)
    {
        lock (_gate)
        {
            foreach (Voice voice in _voices)
                if (!drum && !voice.Drum && voice.Channel == channel && voice.Note == note)
                    voice.Held = false;
            if (velocity == 0)
                return;
            if (_voices.Count == 64)
                _voices.RemoveAt(0);
            _voices.Add(new Voice
            {
                Sample = sample, Channel = channel, Note = note, Settings = GetChannel(channel), Drum = drum,
                HeldFrames = holdMilliseconds == 0 ? int.MaxValue : Rate * holdMilliseconds / 1000,
                Step = sample.Rate / (double)Rate * (drum ? 1 : Math.Pow(2, (note - sample.Root + sample.Fine / 100.0) / 12)),
                Level = .62 * Math.Pow(velocity / 127.0, 1.4)
            });
        }
    }

    static PianoSample CreateCountInKick()
    {
        short[] data = new short[Rate / 5];
        for (int frame = 0; frame < data.Length; frame++)
        {
            double time = frame / (double)Rate;
            double phase = 2 * Math.PI * (45 * time + 2.4 * (1 - Math.Exp(-40 * time)));
            double edgeFade = Math.Min(1, Math.Min(time / .001, (data.Length - 1 - frame) / (Rate * .004)));
            double wave = .9 * Math.Sin(phase) * Math.Exp(-22 * time);
            data[frame] = (short)(short.MaxValue * wave * edgeFade);
        }
        return new PianoSample { Data = data, Rate = Rate, Root = CountInKickNote };
    }

    static double[] CreateMetronomeClick(double frequency)
    {
        double[] click = new double[Rate * 35 / 1000];
        for (int i = 0; i < click.Length; i++)
        {
            double time = i / (double)Rate;
            double attack = Math.Min(1, time / .001);
            click[i] = 10000 * Math.Sin(2 * Math.PI * frequency * time) *
                attack * Math.Exp(-170 * time);
        }
        return click;
    }

    void RenderMetronome()
    {
        double beatFrames = Rate * 60.0 / _tempo;
        for (int frame = 0; frame < Frames; frame++)
        {
            if (_framesUntilBeat <= 0)
            {
                _metronomeClick = _beat == 0 ? MetronomeAccent : MetronomeTick;
                _beat = (_beat + 1) % 4;
                _clickFrame = 0;
                _framesUntilBeat += beatFrames;
            }
            if (_clickFrame < _metronomeClick.Length)
                _mix[frame] += _metronomeClick[_clickFrame++];
            _framesUntilBeat--;
        }
    }

    public void Sustain(int channel, bool down)
    {
        lock (_gate)
            GetChannel(channel).Sustain = down;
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
            {
                foreach (ChannelSettings settings in _channels.Values)
                    settings.Sustain = false;
                _channels.Clear();
                _liveEffects.Clear();
                _playbackEffects.Clear();
            }
            else if (immediate)
                GetChannel(channel).Sustain = false;
        }
    }

    public void ClearPlayback(bool immediate)
    {
        lock (_gate)
        {
            if (immediate)
            {
                _voices.RemoveAll(voice => voice.Channel >= PlaybackChannelStart);
                _playbackEffects.Clear();
            }
            else
                foreach (Voice voice in _voices)
                    if (voice.Channel >= PlaybackChannelStart)
                    {
                        voice.Held = false;
                        voice.Settings.Sustain = false;
                    }

            List<int> playbackChannels = new List<int>();
            foreach (int channel in _channels.Keys)
                if (channel >= PlaybackChannelStart)
                    playbackChannels.Add(channel);
            foreach (int channel in playbackChannels)
                _channels.Remove(channel);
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
            if (_metronome)
                RenderMetronome();
            for (int v = _voices.Count - 1; v >= 0; v--)
            {
                Voice voice = _voices[v];
                PianoSample sample = voice.Sample;
                int releaseFrame = Frames;
                if (!voice.Drum && !voice.Settings.Sustain)
                    releaseFrame = voice.Held ? Math.Max(0, voice.HeldFrames - voice.Age) : 0;
                bool pitched = !voice.Drum && sample != CountInKick;
                double step = voice.Step * (pitched ? (1 + voice.Settings.PitchBend) * _tuning : 1);
                double wet = voice.Settings.EffectLevel;
                EffectKind effect = voice.Settings.Effect;
                PerformanceEffects effects = voice.Channel >= PlaybackChannelStart ? _playbackEffects : _liveEffects;
                int loopEnd = voice.Drum ? 0 : sample.LoopEnd;
                double naturalDecay = Math.Exp(-(0.4 + voice.Note * voice.Note * .00018) / Rate);
                for (int frame = 0; frame < Frames; frame++)
                {
                    int index = (int)voice.Position;
                    if (index >= sample.Data.Length - 1 || voice.Level * voice.Release < .000035)
                    {
                        _voices.RemoveAt(v);
                        break;
                    }
                    int next = index + 1 == loopEnd ? sample.LoopStart : index + 1;
                    double fraction = voice.Position - index;
                    double wave = sample.Data[index] + (sample.Data[next] - sample.Data[index]) * fraction;
                    double attack = Math.Min(1, voice.Age++ / (voice.Drum ? 12.0 : 66.0));
                    double signal = wave * attack * voice.Level * voice.Release;
                    _mix[frame] += signal;
                    if (wet > 0)
                        effects.Send(effect, frame, signal * wet);
                    voice.Position += step;
                    if (loopEnd > 0 && voice.Position >= loopEnd)
                        voice.Position = sample.LoopStart +
                            (voice.Position - loopEnd) % (loopEnd - sample.LoopStart);
                    if (frame >= releaseFrame)
                        voice.Release *= ReleaseStep;
                    voice.Level *= naturalDecay;
                }
            }
            Array.Copy(_mix, _rightMix, Frames);
            _liveEffects.MixInto(_mix, _rightMix);
            _playbackEffects.MixInto(_mix, _rightMix);
        }
        int peak = 0;
        for (int frame = 0; frame < Frames; frame++)
        {
            short left = ToPcm(_mix[frame], volume);
            short right = ToPcm(_rightMix[frame], volume);
            _pcm[frame * 2] = left;
            _pcm[frame * 2 + 1] = right;
            peak = Math.Max(peak, Math.Max(Math.Abs((int)left), Math.Abs((int)right)));
        }
        if (peak > Peak)
            Peak = peak;
    }

    static short ToPcm(double sample, double volume)
    {
        double level = sample * volume / 32768;
        return (short)(32767 * level / (1 + Math.Abs(level)));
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