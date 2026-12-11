using System;

enum PadMode
{
    Instrument,
    Effect,
    Drums
}

static class PadPages
{
    public static readonly string[] Titles = { "楽器選択", "エフェクト選択", "ドラムモード" };

    public sealed class Slot
    {
        public readonly int Value;
        public readonly string Label;

        public Slot(int value, string label)
        {
            Value = value;
            Label = label;
        }
    }

    static readonly Slot[][] InstrumentPages = MakeInstrumentPages();
    static readonly Slot[][] EffectPages =
    {
        new[] { Effect(EffectKind.Hall), Effect(EffectKind.Room), Effect(EffectKind.Plate), Effect(EffectKind.Off) },
        new[] { Effect(EffectKind.Echo), Effect(EffectKind.Chorus), Effect(EffectKind.Off) }
    };
    static readonly Slot[][] DrumPages =
    {
        new[]
        {
            new Slot(36, "Kick"), new Slot(38, "Snare"), new Slot(39, "Clap"), new Slot(42, "Clsd HH"),
            new Slot(46, "Open HH"), new Slot(44, "Pedal HH"), new Slot(49, "Crash"), new Slot(51, "Ride"),
            new Slot(35, "Kick 2"), new Slot(40, "E.Snare"), new Slot(37, "Stick"), new Slot(41, "FloorTm"),
            new Slot(45, "Low Tom"), new Slot(48, "Mid Tom"), new Slot(50, "High Tom"), new Slot(53, "Ride Bell")
        },
        new[]
        {
            new Slot(54, "Tamb."), new Slot(56, "Cowbell"), new Slot(52, "China"), new Slot(55, "Splash"),
            new Slot(57, "Crash 2"), new Slot(59, "Ride 2"), new Slot(60, "Hi Bongo"), new Slot(61, "Lo Bongo"),
            new Slot(62, "Mute Cga"), new Slot(63, "Open Cga"), new Slot(64, "Low Cga"), new Slot(65, "Hi Timb."),
            new Slot(66, "Lo Timb."), new Slot(75, "Claves"), new Slot(80, "Mute Tri."), new Slot(81, "Open Tri.")
        }
    };
    static readonly Slot[][][] Pages = { InstrumentPages, EffectPages, DrumPages };

    public static int PageCount(PadMode mode) { return Pages[(int)mode].Length; }

    public static Slot At(PadMode mode, int page, int pad)
    {
        Slot[] slots = Pages[(int)mode][page];
        return pad < slots.Length ? slots[pad] : null;
    }

    public static string EffectName(EffectKind effect)
    {
        return effect.ToString();
    }

    static Slot Effect(EffectKind effect)
    {
        return new Slot((int)effect, EffectName(effect));
    }

    static Slot[][] MakeInstrumentPages()
    {
        Slot[][] pages = new Slot[(Piano.Instruments.Length + FlkeyPads.Count - 1) / FlkeyPads.Count][];
        for (int page = 0; page < pages.Length; page++)
        {
            int first = page * FlkeyPads.Count;
            pages[page] = new Slot[Math.Min(FlkeyPads.Count, Piano.Instruments.Length - first)];
            for (int pad = 0; pad < pages[page].Length; pad++)
                pages[page][pad] = new Slot(first + pad, Piano.Instruments[first + pad].PadLabel);
        }
        return pages;
    }
}
