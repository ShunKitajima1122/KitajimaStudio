using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

enum TransportButton
{
    Play,
    Stop,
    Record,
    Metronome
}

sealed class FlkeyPanel : Control
{
    const int PanelWidth = 1200;
    const int KeyboardTop = 246;
    const int KeyboardInset = 49;
    const int MinimumPanelHeight = 390;
    const int PadStart = 468;
    const int PadStep = 52;
    const int PadColumns = FlkeyPads.Count / 2;
    const int MidiMax = 127;
    const int WheelTop = 53;
    const int WheelWidth = 37;
    const int WheelHeight = 132;
    const int WheelInset = 19;
    const int ModulationX = 104;
    const int MaximumVolume = 200;
    const int VolumeStep = 2;
    const int PlayMessage = 0x73BF;
    const int StopMessage = 0x74BF;
    const int RecordMessage = 0x75BF;
    const int MetronomeMessage = 0x4BBF;
    const int PresetUp = 0x6ABF;
    const int PresetDown = 0x6BBF;
    const int RackUp = 0x68B0;
    const int RackDown = 0x69B0;
    const int TransportCount = 4;
    static readonly int[] InteractiveMessages =
    {
        PlayMessage, StopMessage, RecordMessage, MetronomeMessage, PresetUp, PresetDown, RackUp, RackDown
    };
    static readonly Color Surface = Color.FromArgb(29, 38, 52);
    static readonly Color Edge = Color.FromArgb(57, 73, 94);
    static readonly Color Recess = Color.FromArgb(15, 21, 30);
    static readonly Color Ink = Color.FromArgb(230, 238, 249);
    static readonly Color Muted = Color.FromArgb(171, 187, 209);
    static readonly Color Mint = Color.FromArgb(112, 231, 186);
    static readonly Color[] PadAccents =
    {
        Color.FromArgb(105, 167, 233), Color.FromArgb(120, 198, 171),
        Color.FromArgb(173, 152, 232), Color.FromArgb(221, 162, 126)
    };

    static readonly PanelButton[] Buttons =
    {
        new PanelButton(184, 53, "…"),
        new PanelButton(184, 95, "Scale", message: 0x0EBF),
        new PanelButton(184, 137, "+"),
        new PanelButton(184, 179, "−"),
        new PanelButton(278, 100, "Shift", message: 0x6CB0),
        new PanelButton(332, 100, "Settings"),
        new PanelButton(278, 146, "◀", message: 0x67BF),
        new PanelButton(332, 146, "▶", message: 0x66BF),
        new PanelButton(278, 179, "Fixed\nChord", 26),
        new PanelButton(332, 179, "Note\nRepeat", 26),
        new PanelButton(412, 100, "▲", 46, message: PresetUp),
        new PanelButton(412, 152, "▼", 46, message: PresetDown),
        new PanelButton(882, 29, "▶", message: 0x33BF),
        new PanelButton(882, 57, "◀", message: 0x34BF),
        new PanelButton(882, 100, "▲", 46, message: RackUp),
        new PanelButton(882, 152, "▼", 46, message: RackDown),
        new PanelButton(957, 146, "Quantise", message: 0x4ABF),
        new PanelButton(1010, 146, "Metro", message: MetronomeMessage),
        new PanelButton(1063, 146, "Undo", message: 0x4CBF),
        new PanelButton(1116, 146, "Redo", message: 0x4DBF),
        new PanelButton(957, 179, "▶", message: PlayMessage),
        new PanelButton(1010, 179, "■", message: StopMessage),
        new PanelButton(1063, 179, "●", message: RecordMessage),
        new PanelButton(1116, 179, "Score Log", message: 0x76BF)
    };

    readonly Font _labelFont = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
    readonly Font _buttonFont = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    readonly Font _displayFont = new Font("Consolas", 12, FontStyle.Bold, GraphicsUnit.Pixel);
    readonly Keyboard _keys;
    readonly Button[] _interactiveButtons = new Button[InteractiveMessages.Length];
    readonly Font _transportFont = new Font("Segoe UI Symbol", 8f);
    readonly Font _metronomeFont = new Font("Segoe UI", 6.5f);
    readonly ToolTip _buttonHints = new ToolTip();
    RecordingState _transportState;
    bool _metronome;
    int _volume = Piano.DefaultVolume;
    int _tempo = Piano.DefaultTempo;
    bool _tempoLocked;
    bool _shiftHeld;
    int _instrument;
    EffectKind _effect;
    PadMode _padMode;
    readonly int[] _pages = new int[PadPages.Titles.Length];
    int _mousePad = -1;
    readonly int?[] _hardwareKnobs = new int?[2];
    int _draggedKnob = -1;
    bool _draggingModulation;
    int _dragStartY;
    int _dragStartValue;
    readonly bool[] _padsHeld = new bool[FlkeyPads.Count];
    readonly int?[] _knobs = new int?[PadColumns];
    readonly bool[] _buttonsHeld = new bool[Buttons.Length];
    readonly long[] _buttonHighlightUntil = new long[Buttons.Length];
    readonly Stopwatch _inputClock = Stopwatch.StartNew();
    readonly Timer _highlightTimer = new Timer { Interval = 40 };
    int _pitch = Piano.PitchCenter;
    int _modulation;
    int _padLayout = FlkeyPads.PadLayout;
    string _deviceStatus;
    bool _dawConnected;
    string _range;
    bool _connected;

    public FlkeyPanel(Keyboard keys)
    {
        _keys = keys;
        _keys.BackColor = Recess;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleName = "FLkey 37 コントロールパネル";
        string[] labels =
        {
            "再生", "停止", "録音", "メトロノーム",
            "Preset 前のパッドモード", "Preset 次のパッドモード",
            "Channel Rack 前のページ", "Channel Rack 次のページ"
        };
        for (int i = 0; i < Buttons.Length; i++)
        {
            PanelButton definition = Buttons[i];
            int index = Array.IndexOf(InteractiveMessages, definition.Message);
            if (index < 0)
                continue;

            Button button = new Button
            {
                Text = definition.Label,
                Font = index == (int)TransportButton.Metronome || index >= TransportCount ? _metronomeFont : _transportFont,
                UseCompatibleTextRendering = true,
                AccessibleName = labels[index],
                FlatStyle = FlatStyle.Flat,
                Padding = Padding.Empty,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                TabIndex = index
            };
            button.FlatAppearance.BorderColor = Edge;
            button.FlatAppearance.MouseOverBackColor = Edge;
            button.Click += (sender, args) => PressButton(definition.Message);
            _interactiveButtons[index] = button;
            _buttonHints.SetToolTip(button, labels[index]);
        }
        Controls.AddRange(_interactiveButtons);
        Controls.Add(_keys);
        RefreshInteractiveButtons();
        _highlightTimer.Tick += (sender, args) => RefreshButtonHighlights();
    }

    public event Action<TransportButton> TransportPressed;
    public event Action<int> VolumeChanged;
    public event Action<int> TempoChanged;
    public event Action<int> ModulationChanged;

    public event Action<int> InstrumentSelected;
    public event Action<EffectKind> EffectSelected;
    public event Action<int, int> DrumPressed;

    int PadPage { get { return _pages[(int)_padMode]; } }

    public int Tempo { get { return _tempo; } }

    public void ShowTempo(int bpm, bool locked)
    {
        if (_tempo == bpm && _tempoLocked == locked)
            return;
        _tempo = bpm;
        _tempoLocked = locked;
        Invalidate();
    }

    public void SetMetronome(bool enabled)
    {
        _metronome = enabled;
        RefreshInteractiveButtons();
    }

    public void SetTransportState(RecordingState state)
    {
        if (_transportState == state)
            return;
        _transportState = state;
        RefreshInteractiveButtons();
    }

    void PressButton(int message)
    {
        SetButton(message, true);
        SetButton(message, false);
    }

    void RefreshInteractiveButtons()
    {
        long now = _inputClock.ElapsedMilliseconds;
        for (int i = 0; i < Buttons.Length; i++)
        {
            int index = Array.IndexOf(InteractiveMessages, Buttons[i].Message);
            if (index < 0)
                continue;

            bool recording = index == (int)TransportButton.Record;
            bool active = _buttonsHeld[i] || _buttonHighlightUntil[i] > now ||
                (recording && _transportState == RecordingState.Recording) ||
                (index == (int)TransportButton.Play && _transportState == RecordingState.Playing) ||
                (index == (int)TransportButton.Metronome && _metronome);
            Color accent = recording ? Color.FromArgb(240, 131, 133) : Mint;
            Button button = _interactiveButtons[index];
            button.BackColor = active ? accent : Color.FromArgb(39, 54, 72);
            button.ForeColor = active ? Recess : recording ? accent : Ink;
        }
    }

    float PanelScale
    {
        get { return Math.Min(Width / (float)PanelWidth, Height / (float)MinimumPanelHeight); }
    }

    public void ShowStatus(bool connected, string range)
    {
        if (_range == range && _connected == connected)
            return;

        _connected = connected;
        _range = range;
        UpdateDisplay();
    }

    public void SetDawConnected(bool connected)
    {
        if (_dawConnected == connected)
            return;

        _dawConnected = connected;
        _padLayout = FlkeyPads.PadLayout;
        _shiftHeld = false;
        Array.Clear(_hardwareKnobs, 0, _hardwareKnobs.Length);
        Array.Clear(_padsHeld, 0, _padsHeld.Length);
        Array.Clear(_knobs, 0, _knobs.Length);
        Array.Clear(_buttonsHeld, 0, _buttonsHeld.Length);
        Array.Clear(_buttonHighlightUntil, 0, _buttonHighlightUntil.Length);
        _highlightTimer.Stop();
        RefreshInteractiveButtons();
        UpdateDisplay();
    }

    public void ShowModulation(int value)
    {
        if (_modulation == value)
            return;
        _modulation = value;
        Invalidate();
    }

    public void ResetWheels()
    {
        _pitch = Piano.PitchCenter;
        _modulation = 0;
        Invalidate();
    }

    void UpdateDisplay()
    {
        _deviceStatus = !_connected ? "OFFLINE" : _dawConnected ? "CONNECTED" : "DAW OFFLINE";
        AccessibleDescription = "FLkey 37 · " + _deviceStatus + " · " + _range;
        Invalidate();
    }

    public void ReceiveMidi(int packed)
    {
        int status = packed & 0xFF;
        int controller = (packed >> 8) & MidiMax;
        int value = (packed >> 16) & MidiMax;
        if ((status & 0xF0) == 0xE0)
            _pitch = (value << 7) | controller;
        else if ((status & 0xF0) == 0xB0 && controller == 121)
            ResetWheels();
        else if (!_dawConnected && (status == 0xFA || status == 0xFC))
        {
            int message = status == 0xFA ? PlayMessage : StopMessage;
            PressButton(message);
        }
        else
            return;
        Invalidate();
    }

    public void ReceiveDaw(int packed)
    {
        int message = packed & 0xFFFF;
        int kind = packed & 0xF0;
        int controller = (packed >> 8) & MidiMax;
        int value = (packed >> 16) & MidiMax;
        if (message == 0x03BF)
        {
            if (_padLayout == value)
                return;
            _padLayout = value;
            Array.Clear(_padsHeld, 0, _padsHeld.Length);
        }
        else if (message == 0x09BF)
        {
            Array.Clear(_knobs, 0, _knobs.Length);
            Array.Clear(_hardwareKnobs, 0, _hardwareKnobs.Length);
        }
        else if (kind == 0x90 || kind == 0x80)
        {
            if (_padLayout != FlkeyPads.PadLayout)
                return;
            int pad = FlkeyPads.ChannelRackPadIndex(controller);
            if (pad < 0)
                return;
            bool pressed = kind == 0x90 && value > 0;
            if (pressed && !_padsHeld[pad] && !_shiftHeld)
                PressPad(pad, value);
            _padsHeld[pad] = pressed;
        }
        else if ((packed & 0xFF) == 0xBF && controller >= 0x15 && controller < 0x15 + _knobs.Length)
            ReceiveKnob(controller - 0x15, value);
        else if (!SetButton(message, value > 0))
            return;
        Invalidate();
    }

    void Navigate(int message)
    {
        if (message == PresetUp || message == PresetDown)
        {
            int count = PadPages.Titles.Length;
            _padMode = (PadMode)(((int)_padMode + (message == PresetDown ? 1 : count - 1)) % count);
        }
        else
        {
            int count = PadPages.PageCount(_padMode);
            _pages[(int)_padMode] = (PadPage + (message == RackDown ? 1 : count - 1)) % count;
        }
        Invalidate();
    }

    void PressPad(int pad, int velocity)
    {
        PadPages.Slot slot = PadPages.At(_padMode, PadPage, pad);
        if (slot == null)
            return;

        switch (_padMode)
        {
            case PadMode.Instrument:
                SelectInstrument(slot.Value);
                break;
            case PadMode.Effect:
                _effect = (EffectKind)slot.Value;
                if (EffectSelected != null)
                    EffectSelected(_effect);
                break;
            case PadMode.Drums:
                if (DrumPressed != null)
                    DrumPressed(slot.Value, velocity);
                break;
        }
    }

    void SelectInstrument(int instrument)
    {
        if (_instrument == instrument)
            return;
        _instrument = instrument;
        if (InstrumentSelected != null)
            InstrumentSelected(instrument);
        Invalidate();
    }

    void ReceiveKnob(int index, int value)
    {
        _knobs[index] = value;
        if (index >= _hardwareKnobs.Length)
            return;
        int? previous = _hardwareKnobs[index];
        _hardwareKnobs[index] = value;
        // The first packet establishes the physical position. Shift can reposition the pot without changing the setting.
        if (!previous.HasValue || _shiftHeld || value == previous.Value)
            return;
        if (index == 0)
            AdjustKnob(index, _volume + (value - previous.Value) * VolumeStep);
        else
            AdjustKnob(index, ScaleTowardEnd(_tempo, previous.Value, value, Piano.MinimumTempo, Piano.MaximumTempo));
    }

    // The pot has only 128 positions but tempo spans 200 BPM, so a 1:1 step cannot cover the range in one sweep.
    // Scale each move by the distance left to the pot's end so that reaching the physical end always reaches
    // the matching limit, without jumping when the pot first moves.
    static int ScaleTowardEnd(int current, int previous, int value, int minimum, int maximum)
    {
        int end = value > previous ? MidiMax : 0;
        int target = value > previous ? maximum : minimum;
        if (value == end)
            return target;
        return current + (int)Math.Round((target - current) * (value - previous) / (double)(end - previous));
    }

    void AdjustKnob(int index, int value)
    {
        if (index == 0)
        {
            int percent = Math.Max(0, Math.Min(MaximumVolume, value));
            if (_volume == percent)
                return;
            _volume = percent;
            if (VolumeChanged != null)
                VolumeChanged(percent);
        }
        else if (!_tempoLocked)
        {
            int bpm = Math.Max(Piano.MinimumTempo, Math.Min(Piano.MaximumTempo, value));
            if (_tempo == bpm)
                return;
            _tempo = bpm;
            if (TempoChanged != null)
                TempoChanged(bpm);
        }
    }

    float PanelX(Point point)
    {
        return (point.X - (Width - PanelWidth * PanelScale) / 2) / PanelScale;
    }

    int PadAt(Point point)
    {
        if (PanelScale <= 0)
            return -1;
        float y = point.Y / PanelScale;
        int row = y >= 100 && y < 146 ? 0 : y >= 152 && y < 198 ? 1 : -1;
        float x = PanelX(point) - PadStart;
        if (row < 0 || x < 0)
            return -1;
        int column = (int)x / PadStep;
        return column < PadColumns && x - column * PadStep < 46 ? row * PadColumns + column : -1;
    }

    bool IsOverModulation(Point point)
    {
        float scale = PanelScale;
        return scale > 0 && new RectangleF(ModulationX, WheelTop, WheelWidth, WheelHeight)
            .Contains(PanelX(point), point.Y / scale);
    }

    void DragModulation(int y)
    {
        float scale = PanelScale;
        if (scale <= 0)
            return;

        float position = (WheelTop + WheelHeight - WheelInset - y / scale) / (WheelHeight - 2 * WheelInset);
        int value = Math.Max(0, Math.Min(MidiMax, (int)Math.Round(position * MidiMax)));
        if (value == _modulation)
            return;

        ShowModulation(value);
        if (ModulationChanged != null)
            ModulationChanged(value);
    }

    int KnobAt(Point point)
    {
        float scale = PanelScale;
        if (scale <= 0)
            return -1;

        float x = PanelX(point);
        float y = point.Y / scale;
        if (y < 30 || y > 73)
            return -1;

        for (int index = 0; index < 2; index++)
            if (Math.Abs(x - (PadStart + PadStep * index + 23)) <= 21)
                return index;
        return -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;
        if (IsOverModulation(e.Location))
        {
            _draggingModulation = true;
            Capture = true;
            DragModulation(e.Y);
            return;
        }

        int pad = PadAt(e.Location);
        if (pad >= 0)
        {
            _mousePad = pad;
            Capture = true;
            PressPad(pad, 100);
            Invalidate();
            return;
        }

        _draggedKnob = KnobAt(e.Location);
        if (_draggedKnob == 1 && _tempoLocked)
            _draggedKnob = -1;
        if (_draggedKnob < 0)
            return;

        _dragStartY = e.Y;
        _dragStartValue = _draggedKnob == 0 ? _volume : _tempo;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_draggingModulation)
        {
            DragModulation(e.Y);
            return;
        }
        if (_draggedKnob < 0)
        {
            int knob = KnobAt(e.Location);
            Cursor = IsOverModulation(e.Location) || knob == 0 || (knob == 1 && !_tempoLocked) ? Cursors.SizeNS :
                PadAt(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
            return;
        }

        int before = _draggedKnob == 0 ? _volume : _tempo;
        int dragStep = _draggedKnob == 0 ? VolumeStep : 1;
        AdjustKnob(_draggedKnob, _dragStartValue + (_dragStartY - e.Y) * dragStep);
        int current = _draggedKnob == 0 ? _volume : _tempo;
        if (current == before)
            return;
        int minimum = _draggedKnob == 0 ? 0 : Piano.MinimumTempo;
        int maximum = _draggedKnob == 0 ? MaximumVolume : Piano.MaximumTempo;
        _knobs[_draggedKnob] = (int)Math.Round((current - minimum) * MidiMax / (double)(maximum - minimum));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && (_draggedKnob >= 0 || _draggingModulation || _mousePad >= 0))
            Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
        {
            _draggedKnob = -1;
            _draggingModulation = false;
            if (_mousePad >= 0)
            {
                _mousePad = -1;
                Invalidate();
            }
        }
    }

    bool SetButton(int message, bool held)
    {
        for (int i = 0; i < Buttons.Length; i++)
        {
            if (Buttons[i].Message != message)
                continue;
            bool pressed = held && !_buttonsHeld[i];
            _buttonsHeld[i] = held;
            if (message == 0x6CB0)
                _shiftHeld = held;
            if (held && message != 0x0EBF) // Scale reports its enabled state.
                _buttonHighlightUntil[i] = _inputClock.ElapsedMilliseconds + 150;
            if (!held && _buttonHighlightUntil[i] > _inputClock.ElapsedMilliseconds)
                _highlightTimer.Start();

            int index = Array.IndexOf(InteractiveMessages, message);
            if (index >= 0)
            {
                if (pressed)
                {
                    if (index >= TransportCount)
                        Navigate(message);
                    else if (TransportPressed != null)
                        TransportPressed((TransportButton)index);
                }
                RefreshInteractiveButtons();
            }
            return true;
        }
        return false;
    }

    void RefreshButtonHighlights()
    {
        RefreshInteractiveButtons();
        long now = _inputClock.ElapsedMilliseconds;
        for (int i = 0; i < Buttons.Length; i++)
        {
            if (!_buttonsHeld[i] && _buttonHighlightUntil[i] > now)
            {
                Invalidate();
                return;
            }
        }
        _highlightTimer.Stop();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        float scale = PanelScale;
        float panelLeft = (Width - PanelWidth * scale) / 2;
        int left = (int)Math.Round(panelLeft + KeyboardInset * scale);
        foreach (PanelButton definition in Buttons)
        {
            int index = Array.IndexOf(InteractiveMessages, definition.Message);
            if (index < 0)
                continue;

            RectangleF bounds = definition.Bounds;
            _interactiveButtons[index].Bounds = Rectangle.Round(new RectangleF(
                panelLeft + bounds.X * scale, bounds.Y * scale, bounds.Width * scale, bounds.Height * scale));
        }
        int top = (int)Math.Round(KeyboardTop * scale);
        int bottom = (int)Math.Round(Height - 12 * scale);
        _keys.SetBounds(left, top, Math.Max(0, Width - 2 * left), Math.Max(0, bottom - top));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        float scale = PanelScale;
        if (scale <= 0)
            return;

        Graphics graphics = e.Graphics;
        GraphicsState state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        graphics.TranslateTransform((Width - PanelWidth * scale) / 2, 0);
        graphics.ScaleTransform(scale, scale);

        PaintWell(graphics, new RectangleF(1, 1, PanelWidth - 2, Height / scale - 2), 16, Surface, Edge);
        PaintWell(graphics, new RectangleF(KeyboardInset - 4, KeyboardTop - 4,
            PanelWidth - 2 * KeyboardInset + 8, Height / scale - KeyboardTop - 4), 5, Recess, Edge);

        PaintWheel(graphics, 31, "Pitch", _pitch / 16383f, _pitch != Piano.PitchCenter);
        PaintWheel(graphics, ModulationX, "Modulation", _modulation / (float)MidiMax, _modulation != 0);
        int reverbPercent = Piano.EffectPercent(_modulation);
        string effectAmount = _effect == EffectKind.Off ? "FX Off" : PadPages.EffectName(_effect) + " " + reverbPercent + "%";
        PaintLabel(graphics, effectAmount, _buttonFont, Ink, ModulationX - 16, 202, 69, 16);
        PaintLabel(graphics, "Scale/Root", _buttonFont, Muted, 184, 77, 48, 16);
        PaintLabel(graphics, "Octave", _buttonFont, Muted, 184, 160, 48, 18);
        PaintLabel(graphics, "Page", _buttonFont, Muted, 278, 125, 102, 20);
        PaintLabel(graphics, "Mixer", _buttonFont, Muted, 882, 10, 48, 18);
        PaintLabel(graphics, "Preset", _buttonFont, Ink, 412, 81, 48, 17);
        PaintLabel(graphics, "Channel Rack", _buttonFont, Ink, 868, 81, 76, 17);
        PaintLabel(graphics, "FLkey 37", _labelFont, Ink, 1038, 31, 126, 26);

        PaintWell(graphics, new RectangleF(278, 30, 102, 43), 6, Recess, Edge);
        PaintLabel(graphics, _deviceStatus, _displayFont, _dawConnected ? Mint : Muted, 282, 32, 94, 20);
        PaintLabel(graphics, _range, _displayFont, Ink, 282, 50, 94, 20);

        long now = _inputClock.ElapsedMilliseconds;
        for (int i = 0; i < Buttons.Length; i++)
        {
            PanelButton button = Buttons[i];
            if (Array.IndexOf(InteractiveMessages, button.Message) >= 0)
                continue;
            bool active = _buttonsHeld[i] || _buttonHighlightUntil[i] > now;
            PaintWell(graphics, button.Bounds, 5, active ? Mint : Recess, active ? Mint : Edge);
            PaintLabel(graphics, button.Label, _buttonFont,
                active ? Recess : Ink,
                button.Bounds.X, button.Bounds.Y, button.Bounds.Width, button.Bounds.Height);
        }

        int receivedKnobs = 0;
        for (int column = 0; column < PadColumns; column++)
        {
            int x = PadStart + PadStep * column;
            int? knob = _knobs[column];
            PaintKnob(graphics, x + 23, knob);
            if (knob.HasValue)
                receivedKnobs++;

            Color accent = PadAccents[column / 2];
            PaintPad(graphics, x, 100, accent, column);
            PaintPad(graphics, x, 152, accent, column + PadColumns);
        }
        PaintLabel(graphics, "Vol " + _volume + "%", _buttonFont, Ink, PadStart - 1, 62, 48, 14);
        PaintLabel(graphics, Tempo + " BPM", _buttonFont, Ink, PadStart + PadStep - 1, 62, 48, 14);
        string potLabel = _dawConnected && receivedKnobs < _knobs.Length
            ? "Knob positions  ·  " + receivedKnobs + "/" + _knobs.Length
            : "Pot Mode";
        PaintLabel(graphics, potLabel, _buttonFont, Muted, PadStart, 75, 410, 20);
        string selection = _padMode == PadMode.Instrument ? Piano.Instruments[_instrument].Name :
            _padMode == PadMode.Effect ? PadPages.EffectName(_effect) : PadPage == 0 ? "Kit" : "Percussion";
        string pageStatus = PadPages.Titles[(int)_padMode] + "   " +
            (PadPage + 1) + "/" + PadPages.PageCount(_padMode) + "   ·   " + selection;
        PaintLabel(graphics, pageStatus, _buttonFont, Ink, PadStart, 199, 410, 20);
        graphics.Restore(state);
    }

    void PaintWheel(Graphics graphics, int x, string label, float position, bool active)
    {
        RectangleF slot = new RectangleF(x, WheelTop, WheelWidth, WheelHeight);
        PaintWell(graphics, slot, 8, Recess, Edge);
        PaintWell(graphics, RectangleF.Inflate(slot, -7, -8), 5, Surface, Edge);
        float gripY = slot.Bottom - WheelInset - position * (slot.Height - 2 * WheelInset);
        using (Pen grip = new Pen(active ? Mint : Muted, 1.5f))
            for (int offset = -10; offset <= 10; offset += 5)
                graphics.DrawLine(grip, x + 12, gripY + offset, x + 25, gripY + offset);
        PaintLabel(graphics, label, _buttonFont, Muted, x - 11, 187, 59, 18);
    }

    static void PaintKnob(Graphics graphics, int center, int? value)
    {
        using (SolidBrush fill = new SolidBrush(Recess))
        using (Pen rim = new Pen(Edge))
        {
            graphics.FillEllipse(fill, center - 15, 33, 30, 30);
            graphics.DrawEllipse(rim, center - 15, 33, 30, 30);
        }

        if (!value.HasValue)
            return;

        double angle = (135 + 270 * value.Value / (double)MidiMax) * Math.PI / 180;
        float x = (float)Math.Cos(angle);
        float y = (float)Math.Sin(angle);
        using (Pen position = new Pen(Mint, 2))
            graphics.DrawLine(position, center + 4 * x, 48 + 4 * y, center + 11 * x, 48 + 11 * y);
    }

    void PaintPad(Graphics graphics, int x, int y, Color accent, int index)
    {
        PadPages.Slot slot = PadPages.At(_padMode, PadPage, index);
        if (slot == null)
        {
            PaintWell(graphics, new RectangleF(x, y, 46, 46), 6, Recess, Edge);
            return;
        }

        bool held = _padsHeld[index] || _mousePad == index;
        bool selected = (_padMode == PadMode.Instrument && slot.Value == _instrument) ||
            (_padMode == PadMode.Effect && slot.Value == (int)_effect);
        Color fill = Color.FromArgb(accent.R / 3, accent.G / 3, accent.B / 3);
        PaintWell(graphics, new RectangleF(x, y, 46, 46), 6, selected ? Mint : Recess, selected ? Mint : Edge);
        PaintWell(graphics, new RectangleF(x + 4, y + 4, 38, 38), 4, held ? accent : fill, selected ? Mint : accent);
        PaintLabel(graphics, slot.Label, _buttonFont, held ? Recess : Ink, x, y, 46, 46);
    }

    static void PaintLabel(Graphics graphics, string text, Font font, Color color, float x, float y, float w, float h)
    {
        using (SolidBrush brush = new SolidBrush(color))
        using (StringFormat format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        })
            graphics.DrawString(text, font, brush, new RectangleF(x, y, w, h), format);
    }

    static void PaintWell(Graphics graphics, RectangleF bounds, float radius, Color fill, Color border)
    {
        float diameter = 2 * radius;
        using (GraphicsPath path = new GraphicsPath())
        using (SolidBrush brush = new SolidBrush(fill))
        using (Pen pen = new Pen(border))
        {
            path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            graphics.FillPath(brush, path);
            graphics.DrawPath(pen, path);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _highlightTimer.Dispose();
            _buttonHints.Dispose();
            _transportFont.Dispose();
            _metronomeFont.Dispose();
            _labelFont.Dispose();
            _buttonFont.Dispose();
            _displayFont.Dispose();
        }
        base.Dispose(disposing);
    }

    struct PanelButton
    {
        public readonly RectangleF Bounds;
        public readonly string Label;
        public readonly int Message;

        public PanelButton(int x, int y, string label, int height = 22, int message = -1)
        {
            Bounds = new RectangleF(x, y, 48, height);
            Label = label;
            Message = message;
        }
    }
}
