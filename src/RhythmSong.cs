using System;

sealed class RhythmSong
{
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

    public const int ShortestStepMs = 250;
    public readonly string Title;
    public readonly int StepMs;
    public readonly int[] Melody;
    public readonly Chord[] Chords;
    public readonly int TargetCount;

    RhythmSong(string title, int stepMs, int[] melody, Chord[] chords)
    {
        Title = title;
        StepMs = stepMs;
        Melody = melody;
        Chords = chords;
        TargetCount = Array.FindAll(melody, note => note != 0).Length;
    }

    public override string ToString()
    {
        return Title;
    }

    static readonly Chord C = new Chord(48);
    static readonly Chord Am = new Chord(45, 3);
    static readonly Chord F = new Chord(41);
    static readonly Chord G = new Chord(43);
    static readonly Chord Dm = new Chord(50, 3);
    static readonly Chord Em = new Chord(52, 3);
    static readonly Chord D = new Chord(50);

    // Each chord covers four beats. Each group of four notes is a bar, and 0 is a rest.
    public static readonly RhythmSong[] Library =
    {
        new RhythmSong("青いステップ", ShortestStepMs, new[]
        {
            67, 72, 76, 74,   69, 72, 76,  0,
            65, 69, 72, 77,   74, 71, 67,  0,
            72, 74, 76, 79,   76, 72, 69,  0,
            69, 72, 77, 76,   74, 71, 67, 71,
            72, 76, 79, 76,   74, 72, 69, 72,
            65, 69, 72, 74,   71, 74, 72,  0
        }, new[] { C, Am, F, G, C, Am, F, G, C, Am, F, G }),
        new RhythmSong("朝の散歩", 312, new[]
        {
            64, 67, 72,  0,   69, 72, 77, 76,
            74, 71, 67,  0,   72, 67, 64,  0,
            65, 69, 74, 77,   76, 74, 72, 69,
            71, 74, 77,  0,   76, 67, 72,  0
        }, new[] { C, F, G, C, Dm, Am, G, C }),
        new RhythmSong("夜の窓", 300, new[]
        {
            69,  0, 72, 76,   74, 71, 67,  0,
            69, 72, 77, 76,   74, 69, 65,  0,
            69, 72, 76, 79,   76,  0, 71, 67,
            65, 69, 72, 77,   74, 77, 81,  0,
            79, 76, 72, 71,   69, 76, 69,  0
        }, new[] { Am, Em, F, Dm, Am, Em, F, Dm, Em, Am }),
        new RhythmSong("星のスキップ", 270, new[]
        {
            67, 71, 74, 79,   76, 79, 83,  0,
            74, 78, 81, 78,   79, 74, 71, 67,
            72, 76, 79, 84,   83, 79, 76,  0,
            78, 81, 86,  0,   83, 81, 79, 74,
            76, 72, 67, 76,   78, 74, 71,  0,
            69, 74, 78, 81,   79, 74, 79,  0
        }, new[] { G, Em, D, G, C, Em, D, G, C, G, D, G })
    };
}
