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

sealed class PianoRecording : IDisposable
{
    readonly Piano _piano;
    readonly Stopwatch _clock = new Stopwatch();
    readonly Timer _timer = new Timer { Interval = 10 };
    readonly List<RecordedEvent> _pending = new List<RecordedEvent>();
    readonly bool[] _sustain = new bool[Piano.LiveChannelCount];
    readonly int[] _pitch = new int[Piano.LiveChannelCount];
    readonly int[] _reverb = new int[Piano.LiveChannelCount];
    readonly EffectKind[] _effects = new EffectKind[Piano.LiveChannelCount];
    readonly Dictionary<int, RecordedEvent> _liveHeld = new Dictionary<int, RecordedEvent>();
    readonly Dictionary<int, bool[]> _playbackHeld = new Dictionary<int, bool[]>();
    readonly int[] _heldCounts = new int[128];
    RecordingTake _normalTake;
    RecordingTake _loopTake;
    RecordedEvent[] _cycle = new RecordedEvent[0];
    long _cycleStart;
    int _nextInput;
    int _nextLayer;
    int _layerStart;
    bool _pendingHasNotes;

    public PianoRecording(Piano piano)
    {
        _piano = piano;
        _timer.Tick += (sender, args) => Advance(_clock.Elapsed.Ticks);
    }

    public RecordingState State { get; private set; }
    public bool LoopMode { get; private set; }
    public int LoopBar { get; private set; }
    public RecordingTake Take { get { return LoopMode ? _loopTake : _normalTake; } }
    public bool HasTake { get { return (Take != null && Take.HasNotes) || _pendingHasNotes; } }
    public event Action StateChanged;
    public event Action<int, bool> KeyChanged;

    public RecordingTake TakeForMode(bool loop)
    {
        return loop ? _loopTake : _normalTake;
    }

    public void SelectMode(bool loop)
    {
        if (State != RecordingState.Idle)
            return;
        LoopMode = loop;
        NotifyState();
    }

    public void Load(RecordingTake take)
    {
        Stop();
        LoopMode = take.Loop;
        if (take.Loop)
        {
            _loopTake = take;
            _nextLayer = 0;
            foreach (RecordedEvent input in take.Events)
                _nextLayer = Math.Max(_nextLayer, input.Lane / Piano.LiveChannelCount + 1);
        }
        else
            _normalTake = take;
        NotifyState();
    }

    public void NewTake()
    {
        if (State != RecordingState.Idle)
            return;
        if (LoopMode)
        {
            _loopTake = null;
            _nextLayer = 0;
        }
        else
            _normalTake = null;
        NotifyState();
    }

    public void SetTempo(int tempo)
    {
        if (State == RecordingState.Idle && LoopMode && Take != null)
            Take.Retempo(tempo);
    }

    public void Record(int tempo, bool[] sustain, int[] pitch, int[] reverb, EffectKind effect = EffectKind.Hall)
    {
        if (State == RecordingState.Recording)
        {
            if (LoopMode && HasTake)
                Play();
            else
                Stop();
            return;
        }

        if (!LoopMode)
        {
            Stop();
            _normalTake = new RecordingTake(false, tempo);
            BeginCapture(sustain, pitch, reverb, effect);
            SeedControls(_normalTake.Events, 0, 0);
            _clock.Restart();
            SetState(RecordingState.Recording);
            return;
        }

        if (_loopTake == null)
            _loopTake = new RecordingTake(true, tempo);
        bool alreadyPlaying = State == RecordingState.Playing;
        long now = _clock.Elapsed.Ticks;
        if (alreadyPlaying)
            Advance(now);
        BeginCapture(sustain, pitch, reverb, effect);
        BeginLayer(alreadyPlaying ? now - _cycleStart : 0);
        if (alreadyPlaying)
            SetState(RecordingState.Recording);
        else
            StartPlayer(RecordingState.Recording);
    }

    void BeginCapture(bool[] sustain, int[] pitch, int[] reverb, EffectKind effect)
    {
        Array.Copy(sustain, _sustain, sustain.Length);
        Array.Copy(pitch, _pitch, pitch.Length);
        Array.Copy(reverb, _reverb, reverb.Length);
        for (int channel = 0; channel < _effects.Length; channel++)
            _effects[channel] = effect;
        _liveHeld.Clear();
    }

    void BeginLayer(long position)
    {
        _layerStart = _nextLayer * Piano.LiveChannelCount;
        SeedControls(_pending, position, _layerStart);
        foreach (RecordedEvent input in _liveHeld.Values)
            _pending.Add(new RecordedEvent(position, RecordedInput.Note, _layerStart + input.Lane,
                input.Note, input.Value, input.Instrument));
        _pendingHasNotes = _liveHeld.Count != 0;
    }

    void SeedControls(List<RecordedEvent> destination, long position, int laneStart)
    {
        for (int channel = 0; channel < Piano.LiveChannelCount; channel++)
        {
            int lane = laneStart + channel;
            if (_sustain[channel])
                destination.Add(new RecordedEvent(position, RecordedInput.Sustain, lane, 0, 1));
            if (_pitch[channel] != 0)
                destination.Add(new RecordedEvent(position, RecordedInput.PitchBend, lane, 0, _pitch[channel]));
            if (_effects[channel] != EffectKind.Hall)
                destination.Add(new RecordedEvent(position, RecordedInput.Effect, lane, 0, (int)_effects[channel]));
            if (_reverb[channel] != 0)
                destination.Add(new RecordedEvent(position, RecordedInput.Reverb, lane, 0, _reverb[channel]));
        }
    }

    public void Capture(RecordedInput kind, int channel, int note = 0, int value = 0, int instrument = 0)
    {
        if (State != RecordingState.Recording)
            return;

        long now = _clock.Elapsed.Ticks;
        bool noteOn = (kind == RecordedInput.Note || kind == RecordedInput.Drum) && value > 0;
        if (!LoopMode)
        {
            _normalTake.Events.Add(new RecordedEvent(now, kind, channel, note, value, instrument));
            _normalTake.HasNotes |= noteOn;
            _normalTake.Dirty |= noteOn;
            return;
        }

        Advance(now);
        TrackHeld(kind, channel, note, value, instrument);
        _pending.Add(new RecordedEvent(now - _cycleStart, kind, _layerStart + channel, note, value, instrument));
        _pendingHasNotes |= noteOn;
    }

    void TrackHeld(RecordedInput kind, int channel, int note, int value, int instrument)
    {
        int key = channel * 128 + note;
        switch (kind)
        {
            case RecordedInput.Note:
                if (value > 0)
                    _liveHeld[key] = new RecordedEvent(0, kind, channel, note, value, instrument);
                else
                    _liveHeld.Remove(key);
                break;
            case RecordedInput.Sustain:
                _sustain[channel] = value != 0;
                break;
            case RecordedInput.PitchBend:
                _pitch[channel] = value;
                break;
            case RecordedInput.Reverb:
                _reverb[channel] = value;
                break;
            case RecordedInput.Effect:
                _effects[channel] = (EffectKind)value;
                break;
            case RecordedInput.Silence:
            case RecordedInput.ReleaseAll:
                for (int n = 0; n < 128; n++)
                    _liveHeld.Remove(channel * 128 + n);
                if (kind == RecordedInput.Silence)
                    _sustain[channel] = false;
                break;
        }
    }

    void CommitLayer(long position)
    {
        if (_pendingHasNotes)
        {
            foreach (RecordedEvent held in _liveHeld.Values)
                _pending.Add(new RecordedEvent(position, RecordedInput.Note, _layerStart + held.Lane, held.Note, 0));
            for (int channel = 0; channel < _sustain.Length; channel++)
                if (_sustain[channel])
                    _pending.Add(new RecordedEvent(position, RecordedInput.Sustain, _layerStart + channel, 0, 0));

            List<RecordedEvent> events = _loopTake.Events;
            List<RecordedEvent> merged = new List<RecordedEvent>(events.Count + _pending.Count);
            int previous = 0;
            foreach (RecordedEvent input in _pending)
            {
                while (previous < events.Count && events[previous].Time <= input.Time)
                    merged.Add(events[previous++]);
                merged.Add(input);
            }
            while (previous < events.Count)
                merged.Add(events[previous++]);
            events.Clear();
            events.AddRange(merged);
            _loopTake.HasNotes = _loopTake.Dirty = true;
            _nextLayer++;
        }
        _pending.Clear();
        _pendingHasNotes = false;
    }

    public void Play()
    {
        if (State == RecordingState.Playing)
            return;
        if (State == RecordingState.Recording && LoopMode)
        {
            long now = _clock.Elapsed.Ticks;
            Advance(now);
            CommitLayer(now - _cycleStart);
            _liveHeld.Clear();
            if (_loopTake.HasNotes)
                SetState(RecordingState.Playing);
            else
                FinishPlayback(true);
            return;
        }

        Stop();
        if (HasTake)
            StartPlayer(RecordingState.Playing);
    }

    void StartPlayer(RecordingState state)
    {
        ClearPlayback(true);
        _cycleStart = 0;
        _nextInput = 0;
        _cycle = Take.Events.ToArray();
        LoopBar = LoopMode ? 1 : 0;
        _clock.Restart();
        SetState(state);
        _timer.Start();
        Advance(0);
    }

    public void Stop()
    {
        if (State == RecordingState.Recording && !LoopMode)
        {
            _normalTake.Duration = _clock.Elapsed.Ticks;
            _clock.Stop();
            SetState(RecordingState.Idle);
            return;
        }
        if (State == RecordingState.Idle)
            return;
        if (State == RecordingState.Recording)
        {
            long now = _clock.Elapsed.Ticks;
            Advance(now);
            CommitLayer(now - _cycleStart);
            _liveHeld.Clear();
        }
        FinishPlayback(true);
    }

    public bool IsKeyHeld(int note)
    {
        return _heldCounts[note] != 0;
    }

    void Advance(long now)
    {
        if (State == RecordingState.Idle || Take == null)
            return;
        long duration = Take.Duration;
        if (LoopMode)
        {
            long elapsed = now - _cycleStart;
            if (elapsed >= duration)
            {
                if (elapsed < 2 * duration)
                    PlayUntil(duration);
                if (State == RecordingState.Recording)
                    CommitLayer(duration);
                ClearPlayback(false);
                _cycleStart += elapsed / duration * duration;
                _cycle = _loopTake.Events.ToArray();
                _nextInput = 0;
                if (State == RecordingState.Recording)
                    BeginLayer(0);
            }
            long position = now - _cycleStart;
            PlayUntil(position);
            int bar = (int)(position * 4 / duration) + 1;
            if (bar != LoopBar)
            {
                LoopBar = bar;
                NotifyState();
            }
        }
        else if (State == RecordingState.Playing)
        {
            PlayUntil(now);
            if (_nextInput == _cycle.Length && now >= duration)
                FinishPlayback(false);
        }
    }

    void PlayUntil(long position)
    {
        while (_nextInput < _cycle.Length && _cycle[_nextInput].Time <= position)
            PlayInput(_cycle[_nextInput++]);
    }

    void PlayInput(RecordedEvent input)
    {
        int channel = Piano.PlaybackChannelStart + input.Lane;
        switch (input.Kind)
        {
            case RecordedInput.Note:
                _piano.Note(channel, input.Note, input.Value, instrument: input.Instrument);
                SetPlaybackKey(input.Lane, input.Note, input.Value > 0);
                break;
            case RecordedInput.Sustain:
                _piano.Sustain(channel, input.Value != 0);
                break;
            case RecordedInput.PitchBend:
                _piano.PitchBend(channel, input.Value);
                break;
            case RecordedInput.Reverb:
                _piano.SetEffectAmount(channel, input.Value);
                break;
            case RecordedInput.Effect:
                _piano.SelectEffect(channel, (EffectKind)input.Value);
                break;
            case RecordedInput.Drum:
                _piano.Drum(channel, input.Note, input.Value);
                break;
            default:
                _piano.Clear(channel, input.Kind == RecordedInput.Silence);
                if (_playbackHeld.ContainsKey(input.Lane))
                    for (int note = 0; note < 128; note++)
                        SetPlaybackKey(input.Lane, note, false);
                break;
        }
    }

    void SetPlaybackKey(int lane, int note, bool pressed)
    {
        bool[] keys;
        if (!_playbackHeld.TryGetValue(lane, out keys))
        {
            if (!pressed)
                return;
            keys = new bool[128];
            _playbackHeld.Add(lane, keys);
        }
        if (keys[note] == pressed)
            return;
        keys[note] = pressed;
        _heldCounts[note] += pressed ? 1 : -1;
        if (KeyChanged != null)
            KeyChanged(note, pressed);
    }

    void FinishPlayback(bool immediate)
    {
        _timer.Stop();
        _clock.Stop();
        ClearPlayback(immediate);
        LoopBar = 0;
        SetState(RecordingState.Idle);
    }

    void ClearPlayback(bool immediate)
    {
        _piano.ClearPlayback(immediate);
        _playbackHeld.Clear();
        for (int note = 0; note < _heldCounts.Length; note++)
        {
            if (_heldCounts[note] == 0)
                continue;
            _heldCounts[note] = 0;
            if (KeyChanged != null)
                KeyChanged(note, false);
        }
    }

    void SetState(RecordingState state)
    {
        State = state;
        NotifyState();
    }

    void NotifyState()
    {
        if (StateChanged != null)
            StateChanged();
    }

    public void Dispose()
    {
        _timer.Dispose();
    }
}
