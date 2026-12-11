using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

enum RecordingState
{
    Idle,
    Recording,
    Playing
}

enum RecordedInput
{
    Note,
    Sustain,
    PitchBend,
    ReleaseAll,
    Silence
}

sealed class PianoRecording : IDisposable
{
    readonly Piano _piano;
    readonly Stopwatch _clock = new Stopwatch();
    readonly Timer _timer = new Timer { Interval = 10 };
    readonly List<Input> _take = new List<Input>();
    readonly bool[,] _held = new bool[Piano.LiveChannelCount, 128];
    long _duration;
    int _nextInput;

    public PianoRecording(Piano piano)
    {
        _piano = piano;
        _timer.Tick += (sender, args) => Advance();
    }

    public RecordingState State { get; private set; }
    public bool HasTake { get; private set; }
    public event Action StateChanged;
    public event Action<int, bool> KeyChanged;

    public void Record(bool[] sustain, int[] pitchBend)
    {
        if (State == RecordingState.Recording)
        {
            Stop();
            return;
        }

        Stop();
        _take.Clear();
        HasTake = false;
        for (int channel = 0; channel < sustain.Length; channel++)
        {
            if (sustain[channel])
                _take.Add(new Input(0, RecordedInput.Sustain, channel, 0, 1));
            if (pitchBend[channel] != 0)
                _take.Add(new Input(0, RecordedInput.PitchBend, channel, 0, pitchBend[channel]));
        }
        _clock.Restart();
        SetState(RecordingState.Recording);
    }

    public void Capture(RecordedInput kind, int channel, int note = 0, int value = 0)
    {
        if (State != RecordingState.Recording)
            return;
        _take.Add(new Input(_clock.ElapsedTicks, kind, channel, note, value));
        if (kind == RecordedInput.Note && value > 0)
            HasTake = true;
    }

    public void Play()
    {
        if (State == RecordingState.Playing)
            return;

        Stop();
        if (!HasTake)
            return;

        ClearPlayback(true);
        _nextInput = 0;
        _clock.Restart();
        SetState(RecordingState.Playing);
        _timer.Start();
        Advance();
    }

    public void Stop()
    {
        if (State == RecordingState.Recording)
        {
            _duration = _clock.ElapsedTicks;
            _clock.Stop();
            SetState(RecordingState.Idle);
        }
        else if (State == RecordingState.Playing)
            FinishPlayback(true);
    }

    public bool IsKeyHeld(int note)
    {
        for (int channel = 0; channel < Piano.LiveChannelCount; channel++)
            if (_held[channel, note])
                return true;
        return false;
    }

    void Advance()
    {
        long now = _clock.ElapsedTicks;
        while (_nextInput < _take.Count && _take[_nextInput].Time <= now)
            PlayInput(_take[_nextInput++]);

        if (_nextInput == _take.Count && now >= _duration)
            FinishPlayback(false);
    }

    void PlayInput(Input input)
    {
        int channel = Piano.PlaybackChannelStart + input.Channel;
        switch (input.Kind)
        {
            case RecordedInput.Note:
                _piano.Note(channel, input.Note, input.Value);
                _held[input.Channel, input.Note] = input.Value > 0;
                NotifyKey(input.Note, input.Value > 0);
                break;
            case RecordedInput.Sustain:
                _piano.Sustain(channel, input.Value != 0);
                break;
            case RecordedInput.PitchBend:
                _piano.PitchBend(channel, input.Value);
                break;
            default:
                _piano.Clear(channel, input.Kind == RecordedInput.Silence);
                ReleaseKeys(input.Channel);
                break;
        }
    }

    void FinishPlayback(bool immediate)
    {
        _timer.Stop();
        _clock.Stop();
        ClearPlayback(immediate);
        SetState(RecordingState.Idle);
    }

    void ClearPlayback(bool immediate)
    {
        for (int channel = 0; channel < Piano.LiveChannelCount; channel++)
        {
            int playbackChannel = Piano.PlaybackChannelStart + channel;
            _piano.Sustain(playbackChannel, false);
            _piano.Clear(playbackChannel, immediate);
            if (immediate)
                _piano.PitchBend(playbackChannel, 0);
            ReleaseKeys(channel);
        }
    }

    void ReleaseKeys(int channel)
    {
        for (int note = 0; note < 128; note++)
        {
            if (!_held[channel, note])
                continue;
            _held[channel, note] = false;
            NotifyKey(note, false);
        }
    }

    void NotifyKey(int note, bool pressed)
    {
        if (KeyChanged != null)
            KeyChanged(note, pressed);
    }

    void SetState(RecordingState state)
    {
        State = state;
        if (StateChanged != null)
            StateChanged();
    }

    public void Dispose()
    {
        _timer.Dispose();
    }

    struct Input
    {
        public readonly long Time;
        public readonly RecordedInput Kind;
        public readonly int Channel, Note, Value;

        public Input(long time, RecordedInput kind, int channel, int note, int value)
        {
            Time = time;
            Kind = kind;
            Channel = channel;
            Note = note;
            Value = value;
        }
    }
}
