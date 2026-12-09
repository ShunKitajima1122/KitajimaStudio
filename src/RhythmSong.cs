using System.Collections.Generic;
using System.Linq;

sealed class RhythmSong
{
    public const int TicksPerBeat = 12;
    public const int BeatsPerBar = 4;
    const int BarTicks = BeatsPerBar * TicksPerBeat;

    public struct Chord
    {
        public readonly int Root;
        public readonly int Third;

        public Chord(int root, int third = 4)
        {
            Root = root;
            Third = third;
        }
    }

    public struct Note
    {
        public readonly int Tick;
        public readonly int Pitch;

        public Note(int tick, int pitch)
        {
            Tick = tick;
            Pitch = pitch;
        }
    }

    public struct PianoNote
    {
        public readonly int Tick, Pitch, Duration, Velocity;

        public PianoNote(int tick, int pitch, int duration, int velocity)
        {
            Tick = tick;
            Pitch = pitch;
            Duration = duration;
            Velocity = velocity;
        }
    }

    static readonly Chord[] NoChords = new Chord[0];
    static readonly PianoNote[] NoPianoScore = new PianoNote[0];

    public readonly string Title;
    public readonly int Tempo;
    public readonly int OffbeatTick = 6;
    public readonly int Resolution = TicksPerBeat;
    public readonly int EndTick;
    public readonly int LaneSplit = 72;
    public readonly int CountInRoot;
    public readonly Note[] Notes;
    public readonly Chord[] Chords = NoChords;
    public readonly PianoNote[] PianoScore = NoPianoScore;

    RhythmSong(string title, int tempo, Note[] notes)
    {
        Title = title;
        Tempo = tempo;
        Notes = notes;
    }

    RhythmSong(string title, int tempo, int offbeatTick, Chord[] chords, Note[] notes)
        : this(title, tempo, notes)
    {
        OffbeatTick = offbeatTick;
        Chords = chords;
        EndTick = chords.Length * BarTicks;
        CountInRoot = chords[0].Root;
    }

    public RhythmSong(string title, int tempo, int resolution, int endTick, int laneSplit, int countInRoot,
        Note[] notes, PianoNote[] score) : this(title, tempo, notes)
    {
        Resolution = resolution;
        EndTick = endTick;
        LaneSplit = laneSplit;
        CountInRoot = countInRoot;
        PianoScore = score;
    }

    public double BeatMs { get { return 60000.0 / Tempo; } }
    public double TickMs { get { return BeatMs / Resolution; } }
    public double DurationMs { get { return EndTick * TickMs; } }

    public override string ToString()
    {
        return Title + "　(" + Tempo + " BPM)";
    }

    static Note[] QuarterNotes(params int[] notes)
    {
        var chart = new List<Note>();
        for (int beat = 0; beat < notes.Length; beat++)
            if (notes[beat] != 0)
                chart.Add(new Note(beat * TicksPerBeat, notes[beat]));
        return chart.ToArray();
    }

    // Each bar is a list of (tick within the bar, MIDI pitch) pairs.
    static Note[] Chart(params int[][] bars)
    {
        var chart = new List<Note>();
        for (int bar = 0; bar < bars.Length; bar++)
        {
            int[] notes = bars[bar];
            for (int i = 0; i < notes.Length; i += 2)
                chart.Add(new Note(bar * BarTicks + notes[i], notes[i + 1]));
        }
        return chart.ToArray();
    }

    static readonly Chord C = new Chord(48);
    static readonly Chord Am = new Chord(45, 3);
    static readonly Chord F = new Chord(41);
    static readonly Chord G = new Chord(43);
    static readonly Chord Dm = new Chord(50, 3);
    static readonly Chord Em = new Chord(52, 3);
    static readonly Chord D = new Chord(50);
    static readonly Chord E = new Chord(52);

    public static readonly RhythmSong[] Library = new[]
    {
        new RhythmSong("青いステップ", 120, 6, new[] { C, Am, F, G, C, Am, F, G, C, Am, F, G }, QuarterNotes(
            67, 72, 76, 74,   69, 72, 76,  0,
            65, 69, 72, 77,   74, 71, 67,  0,
            72, 74, 76, 79,   76, 72, 69,  0,
            69, 72, 77, 76,   74, 71, 67, 71,
            72, 76, 79, 76,   74, 72, 69, 72,
            65, 69, 72, 74,   71, 74, 72,  0)),
        new RhythmSong("街角シンコペーション", 144, 6, new[] { C, Am, F, G, C, Dm, F, G, C, C }, Chart(
            new[] { 0, 64, 6, 76, 18, 79, 24, 67, 42, 72 },
            new[] { 6, 69, 12, 76, 30, 72, 36, 69, 42, 79 },
            new[] { 0, 65, 18, 77, 30, 72, 36, 69, 42, 76 },
            new[] { 6, 71, 18, 74, 24, 67, 36, 71, 42, 77 },
            new[] { 0, 76, 12, 67, 18, 79, 30, 72, 42, 67 },
            new[] { 0, 74, 18, 77, 24, 69, 30, 81, 42, 77 },
            new[] { 6, 69, 12, 77, 30, 72, 36, 65, 42, 76 },
            new[] { 0, 74, 6, 67, 18, 77, 30, 71, 42, 74 },
            new[] { 6, 67, 12, 79, 24, 76, 30, 64, 42, 72 },
            new[] { 0, 76, 18, 67, 24, 72 })),
        new RhythmSong("夜行スウィング", 156, 8, new[] { Am, Dm, Am, E, F, Dm, E, Am, E, Am }, Chart(
            new[] { 0, 69, 8, 76, 12, 67, 24, 72, 32, 69, 36, 79 },
            new[] { 0, 77, 8, 69, 12, 74, 20, 65, 24, 81, 44, 77 },
            new[] { 0, 76, 12, 69, 20, 72, 24, 67, 32, 76, 36, 69 },
            new[] { 0, 68, 8, 76, 12, 71, 20, 74, 32, 71, 36, 76 },
            new[] { 0, 65, 8, 77, 12, 69, 24, 72, 32, 69, 36, 76 },
            new[] { 0, 74, 8, 69, 12, 77, 20, 65, 24, 69, 44, 81 },
            new[] { 0, 80, 8, 71, 12, 76, 24, 68, 32, 74, 36, 71 },
            new[] { 0, 72, 8, 69, 12, 76, 20, 67, 24, 79, 36, 76 },
            new[] { 0, 71, 8, 74, 12, 68, 20, 76, 24, 71, 36, 80 },
            new[] { 0, 81, 8, 69, 12, 76, 20, 67, 24, 72, 36, 69 })),
        new RhythmSong("疾走ライン", 180, 6, new[] { G, D, Em, C, G, D, Em, C, G, D, C, G }, Chart(
            new[] { 0, 67, 6, 74, 12, 71, 18, 79, 24, 67, 36, 83, 42, 71 },
            new[] { 0, 81, 6, 69, 12, 78, 24, 66, 30, 74, 36, 69, 42, 81 },
            new[] { 0, 67, 6, 76, 12, 71, 18, 79, 30, 67, 36, 83 },
            new[] { 0, 76, 6, 67, 12, 72, 18, 64, 24, 79, 30, 67, 42, 76 },
            new[] { 0, 67, 6, 79, 12, 71, 24, 83, 30, 67, 36, 86, 42, 71 },
            new[] { 0, 81, 6, 66, 12, 78, 18, 69, 24, 74, 36, 69, 42, 81 },
            new[] { 0, 67, 6, 79, 12, 71, 18, 83, 24, 67, 30, 76, 42, 71 },
            new[] { 0, 84, 6, 67, 12, 79, 18, 64, 24, 72, 36, 67, 42, 76 },
            new[] { 0, 67, 6, 74, 12, 71, 18, 79, 24, 67, 30, 83, 36, 71, 42, 86 },
            new[] { 0, 81, 6, 69, 12, 78, 18, 66, 24, 74, 30, 69, 36, 81 },
            new[] { 0, 67, 6, 76, 12, 64, 18, 79, 24, 67, 30, 84, 42, 76 },
            new[] { 0, 71, 6, 79, 12, 67, 18, 83, 24, 71, 30, 74, 36, 79 }))
    }.Concat(ClassicalRhythmSongs.CreateLibrary()).ToArray();
}
