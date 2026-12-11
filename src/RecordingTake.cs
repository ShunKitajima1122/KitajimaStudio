using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

enum RecordedInput : byte
{
    Note,
    Sustain,
    PitchBend,
    ReleaseAll,
    Silence,
    Reverb = 5, // KST1 stores the Modulation value with this event number.
    Effect = 6,
    Drum = 7
}

struct RecordedEvent
{
    public readonly long Time;
    public readonly RecordedInput Kind;
    public readonly int Lane, Note, Value, Instrument;

    public RecordedEvent(long time, RecordedInput kind, int lane, int note, int value, int instrument = 0)
    {
        Time = time;
        Kind = kind;
        Lane = lane;
        Note = note;
        Value = value;
        Instrument = instrument;
    }
}

sealed class RecordingTake
{
    const uint Signature = 0x3154534B; // KST1
    const int EventSize = 25;
    const int MaxEvents = 2000000;
    const int MaxLane = 1000000000;
    const int PulsesPerBeat = 480;
    const int LoopBeats = 16;
    public readonly List<RecordedEvent> Events = new List<RecordedEvent>();
    public readonly bool Loop;
    public int Tempo { get; private set; }
    public long Duration;
    public bool HasNotes;
    public bool Dirty;

    public RecordingTake(bool loop, int tempo)
    {
        Loop = loop;
        Tempo = tempo;
        Duration = loop ? LoopDuration(tempo) : 0;
    }

    public static long LoopDuration(int tempo)
    {
        return (long)Math.Round(LoopBeats * 60.0 * TimeSpan.TicksPerSecond / tempo);
    }

    public void Retempo(int tempo)
    {
        if (!Loop || tempo == Tempo)
            return;
        long duration = LoopDuration(tempo);
        for (int index = 0; index < Events.Count; index++)
        {
            RecordedEvent input = Events[index];
            Events[index] = new RecordedEvent(Math.Min(duration, (long)Math.Round(input.Time * (Tempo / (double)tempo))),
                input.Kind, input.Lane, input.Note, input.Value, input.Instrument);
        }
        Tempo = tempo;
        Duration = duration;
        if (HasNotes)
            Dirty = true;
    }

    public void Save(string path)
    {
        if (Duration > TimeSpan.TicksPerDay || Events.Count > MaxEvents)
            throw new InvalidDataException("録音ファイルで扱える長さを超えています。");

        WriteAtomic(path, writer =>
        {
            writer.Write(Signature);
            writer.Write(Loop);
            writer.Write(Tempo);
            writer.Write(Duration);
            writer.Write(Events.Count);
            foreach (RecordedEvent input in Events)
            {
                writer.Write(input.Time);
                writer.Write((byte)input.Kind);
                writer.Write(input.Lane);
                writer.Write(input.Note);
                writer.Write(input.Value);
                writer.Write(input.Instrument);
            }
        });
        Dirty = false;
    }

    public static RecordingTake Load(string path)
    {
        using (BinaryReader reader = new BinaryReader(File.OpenRead(path)))
        {
            if (reader.ReadUInt32() != Signature)
                throw new InvalidDataException("KitajimaStudioの録音ファイルではありません。");

            bool loop = reader.ReadBoolean();
            int tempo = reader.ReadInt32();
            long duration = reader.ReadInt64();
            int count = reader.ReadInt32();
            if (tempo < Piano.MinimumTempo || tempo > Piano.MaximumTempo ||
                duration < 0 || duration > TimeSpan.TicksPerDay ||
                count < 0 || count > MaxEvents || reader.BaseStream.Length - reader.BaseStream.Position != (long)count * EventSize ||
                (loop && duration != LoopDuration(tempo)))
                throw new InvalidDataException("録音ファイルの長さまたはテンポが不正です。");

            RecordingTake take = new RecordingTake(loop, tempo) { Duration = duration };
            long last = 0;
            for (int i = 0; i < count; i++)
            {
                RecordedEvent input = new RecordedEvent(reader.ReadInt64(), (RecordedInput)reader.ReadByte(),
                    reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                if (input.Time < last || input.Time > duration || input.Lane < 0 || input.Lane > MaxLane ||
                    (!loop && input.Lane >= Piano.LiveChannelCount) ||
                    input.Note < 0 || input.Note > 127 || input.Instrument < 0 || input.Instrument >= Piano.Instruments.Length ||
                    !IsValidValue(input))
                    throw new InvalidDataException("録音ファイルに不正なMIDIイベントがあります。");
                take.Events.Add(input);
                take.HasNotes |= (input.Kind == RecordedInput.Note || input.Kind == RecordedInput.Drum) && input.Value > 0;
                last = input.Time;
            }
            return take;
        }
    }

    static bool IsValidValue(RecordedEvent input)
    {
        switch (input.Kind)
        {
            case RecordedInput.Note:
            case RecordedInput.Reverb:
                return input.Value >= 0 && input.Value <= 127;
            case RecordedInput.Sustain:
                return input.Value == 0 || input.Value == 1;
            case RecordedInput.Effect:
                return input.Value >= (int)EffectKind.Hall && input.Value <= (int)EffectKind.Off;
            case RecordedInput.Drum:
                return input.Note >= 35 && input.Note <= 81 && input.Value > 0 && input.Value <= 127;
            case RecordedInput.PitchBend:
                return input.Value >= -Piano.PitchCenter && input.Value < Piano.PitchCenter;
            case RecordedInput.ReleaseAll:
            case RecordedInput.Silence:
                return input.Value == 0;
            default:
                return false;
        }
    }

    public void ExportMidi(string path)
    {
        SortedDictionary<int, List<RecordedEvent>> lanes = new SortedDictionary<int, List<RecordedEvent>>();
        List<RecordedEvent> drums = new List<RecordedEvent>();
        foreach (RecordedEvent input in Events)
        {
            if (input.Kind == RecordedInput.Effect)
                continue;
            if (input.Kind == RecordedInput.Drum)
            {
                drums.Add(input);
                continue;
            }
            List<RecordedEvent> lane;
            if (!lanes.TryGetValue(input.Lane, out lane))
            {
                lane = new List<RecordedEvent>();
                lanes.Add(input.Lane, lane);
            }
            lane.Add(input);
        }

        List<List<RecordedEvent>> tracks = new List<List<RecordedEvent>>();
        foreach (List<RecordedEvent> lane in lanes.Values)
            if (lane.Exists(input => input.Kind == RecordedInput.Note && input.Value > 0))
                tracks.Add(lane);
        if (tracks.Count > 1920) // 128 MIDI ports with 15 melodic channels each.
            throw new InvalidDataException("MIDI書き出しで扱えるパート数を超えています。");

        WriteAtomic(path, writer =>
        {
            WriteTag(writer, "MThd");
            WriteBigEndian(writer, 6, 4);
            WriteBigEndian(writer, 1, 2);
            WriteBigEndian(writer, tracks.Count + (drums.Count > 0 ? 2 : 1), 2);
            WriteBigEndian(writer, PulsesPerBeat, 2);
            int microsPerBeat = (int)Math.Round(60000000.0 / Tempo);
            WriteTrack(writer, track =>
            {
                track.Write(new byte[] { 0, 0xFF, 0x51, 3 });
                WriteBigEndian(track, microsPerBeat, 3);
                track.Write(new byte[] { 0, 0xFF, 0x58, 4, 4, 2, 24, 8 });
                EndTrack(track, ToMidiTicks(Duration, microsPerBeat));
            });
            for (int i = 0; i < tracks.Count; i++)
            {
                int channel = i % 15;
                if (channel >= 9)
                    channel++;
                int port = i / 15;
                List<RecordedEvent> lane = tracks[i];
                WriteTrack(writer, track => WriteLane(track, lane, channel, port, microsPerBeat));
            }
            if (drums.Count > 0)
                WriteTrack(writer, track => WriteDrums(track, drums, microsPerBeat));
        });
    }

    sealed class DrumMessage
    {
        public long At;
        public int Note, Velocity, Order;

        public DrumMessage(long at, int note, int velocity, int order)
        {
            At = at;
            Note = note;
            Velocity = velocity;
            Order = order;
        }
    }

    void WriteDrums(BinaryWriter writer, List<RecordedEvent> drums, int microsPerBeat)
    {
        const int drumChannel = 9;
        long end = ToMidiTicks(Duration, microsPerBeat);
        List<DrumMessage> messages = new List<DrumMessage>(2 * drums.Count);
        DrumMessage[] releases = new DrumMessage[128];
        foreach (RecordedEvent hit in drums)
        {
            long at = ToMidiTicks(hit.Time, microsPerBeat);
            DrumMessage previous = releases[hit.Note];
            if (previous != null && previous.At > at)
                previous.At = at;
            messages.Add(new DrumMessage(at, hit.Note, hit.Value, messages.Count));
            DrumMessage release = new DrumMessage(Math.Min(end, at + PulsesPerBeat / 4), hit.Note, 0, messages.Count);
            releases[hit.Note] = release;
            messages.Add(release);
        }
        messages.Sort((a, b) => a.At == b.At ? a.Order.CompareTo(b.Order) : a.At.CompareTo(b.At));

        long position = 0;
        foreach (DrumMessage message in messages)
        {
            WriteVariable(writer, message.At - position);
            WriteMessage(writer, (message.Velocity > 0 ? 0x90 : 0x80) | drumChannel, message.Note, message.Velocity);
            position = message.At;
        }
        EndTrack(writer, end - position);
    }

    void WriteLane(BinaryWriter writer, List<RecordedEvent> lane, int channel, int port, int microsPerBeat)
    {
        if (port > 0)
            writer.Write(new byte[] { 0, 0xFF, 0x21, 1, (byte)port });
        int program = -1;
        long position = 0;
        bool[] held = new bool[128];
        bool sustain = false;
        foreach (RecordedEvent input in lane)
        {
            long at = ToMidiTicks(input.Time, microsPerBeat);
            WriteVariable(writer, at - position);
            position = at;
            switch (input.Kind)
            {
                case RecordedInput.Note:
                    int selected = Piano.Instruments[input.Instrument].Program;
                    if (input.Value > 0 && selected != program)
                    {
                        writer.Write((byte)(0xC0 | channel));
                        writer.Write((byte)selected);
                        writer.Write((byte)0);
                        program = selected;
                    }
                    WriteMessage(writer, (input.Value > 0 ? 0x90 : 0x80) | channel, input.Note, input.Value);
                    held[input.Note] = input.Value > 0;
                    break;
                case RecordedInput.PitchBend:
                    int bend = Piano.PitchCenter + input.Value;
                    WriteMessage(writer, 0xE0 | channel, bend & 127, bend >> 7);
                    break;
                case RecordedInput.Sustain:
                    sustain = input.Value > 0;
                    WriteMessage(writer, 0xB0 | channel, 64, sustain ? 127 : 0);
                    break;
                case RecordedInput.Reverb:
                    WriteMessage(writer, 0xB0 | channel, 1, input.Value);
                    break;
                default:
                    bool silence = input.Kind == RecordedInput.Silence;
                    WriteMessage(writer, 0xB0 | channel, silence ? 120 : 123, 0);
                    Array.Clear(held, 0, held.Length);
                    if (silence && sustain)
                    {
                        writer.Write((byte)0);
                        WriteMessage(writer, 0xB0 | channel, 64, 0);
                        sustain = false;
                    }
                    break;
            }
        }

        long end = ToMidiTicks(Duration, microsPerBeat);
        for (int note = 0; note < held.Length; note++)
        {
            if (!held[note])
                continue;
            WriteVariable(writer, end - position);
            position = end;
            WriteMessage(writer, 0x80 | channel, note, 0);
        }
        if (sustain)
        {
            WriteVariable(writer, end - position);
            position = end;
            WriteMessage(writer, 0xB0 | channel, 64, 0);
        }
        EndTrack(writer, end - position);
    }

    static long ToMidiTicks(long elapsed, int microsPerBeat)
    {
        return (long)Math.Round(elapsed * (PulsesPerBeat / (microsPerBeat * 10.0)));
    }

    static void EndTrack(BinaryWriter writer, long delta)
    {
        WriteVariable(writer, delta);
        writer.Write(new byte[] { 0xFF, 0x2F, 0 });
    }

    static void WriteMessage(BinaryWriter writer, int status, int first, int second)
    {
        writer.Write((byte)status);
        writer.Write((byte)first);
        writer.Write((byte)second);
    }

    static void WriteTag(BinaryWriter writer, string tag)
    {
        writer.Write(Encoding.ASCII.GetBytes(tag));
    }

    static void WriteTrack(BinaryWriter writer, Action<BinaryWriter> write)
    {
        using (MemoryStream bytes = new MemoryStream())
        using (BinaryWriter track = new BinaryWriter(bytes))
        {
            write(track);
            track.Flush();
            WriteTag(writer, "MTrk");
            WriteBigEndian(writer, (int)bytes.Length, 4);
            bytes.WriteTo(writer.BaseStream);
        }
    }

    static void WriteBigEndian(BinaryWriter writer, int number, int size)
    {
        for (int shift = (size - 1) * 8; shift >= 0; shift -= 8)
            writer.Write((byte)(number >> shift));
    }

    static void WriteVariable(BinaryWriter writer, long number)
    {
        if (number < 0 || number > 0x0FFFFFFF)
            throw new InvalidDataException("MIDIイベントの間隔を変換できません。");
        int shift = 21;
        while (shift > 0 && (number >> shift) == 0)
            shift -= 7;
        for (; shift > 0; shift -= 7)
            writer.Write((byte)(0x80 | ((number >> shift) & 127)));
        writer.Write((byte)(number & 127));
    }

    static void WriteAtomic(string path, Action<BinaryWriter> write)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetRandomFileName());
        bool created = false;
        try
        {
            using (FileStream stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                created = true;
                write(writer);
            }
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }
        finally
        {
            if (created)
                File.Delete(temporary);
        }
    }
}
