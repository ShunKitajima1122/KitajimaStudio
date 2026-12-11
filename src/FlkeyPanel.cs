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
    Record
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
    const int PitchCenter = 8192;
    const int MidiMax = 127;
    const int PlayMessage = 0x73BF;
    const int StopMessage = 0x74BF;
    const int RecordMessage = 0x75BF;
    static readonly int[] TransportMessages = { PlayMessage, StopMessage, RecordMessage };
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
        new PanelButton(412, 100, "▲\nPreset", 46, message: 0x6ABF),
        new PanelButton(412, 152, "Preset\n▼", 46, message: 0x6BBF),
        new PanelButton(882, 29, "▶", message: 0x33BF),
        new PanelButton(882, 57, "◀", message: 0x34BF),
        new PanelButton(882, 100, "▲\nChannel\nRack", 46, message: 0x68B0),
        new PanelButton(882, 152, "Channel\nRack\n▼", 46, message: 0x69B0),
        new PanelButton(957, 146, "Quantise", message: 0x4ABF),
        new PanelButton(1010, 146, "Metronome", message: 0x4BBF),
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
    readonly Button[] _transportButtons = new Button[TransportMessages.Length];
    readonly Font _transportFont = new Font("Segoe UI Symbol", 8f);
    readonly ToolTip _transportHints = new ToolTip();
    RecordingState _transportState;
    readonly bool[] _padsHeld = new bool[FlkeyPads.Count];
    readonly int?[] _knobs = new int?[PadColumns];
    readonly bool[] _buttonsHeld = new bool[Buttons.Length];
    readonly long[] _buttonHighlightUntil = new long[Buttons.Length];
    readonly Stopwatch _inputClock = Stopwatch.StartNew();
    readonly Timer _highlightTimer = new Timer { Interval = 40 };
    int _pitch = PitchCenter;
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
        string[] labels = { "再生", "停止", "録音" };
        for (int i = 0; i < Buttons.Length; i++)
        {
            PanelButton definition = Buttons[i];
            int index = Array.IndexOf(TransportMessages, definition.Message);
            if (index < 0)
                continue;

            Button button = new Button
            {
                Text = definition.Label,
                Font = _transportFont,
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
            button.Click += (sender, args) => PressTransport(definition.Message);
            _transportButtons[index] = button;
            _transportHints.SetToolTip(button, labels[index]);
        }
        Controls.AddRange(_transportButtons);
        Controls.Add(_keys);
        RefreshTransport();
        _highlightTimer.Tick += (sender, args) => RefreshButtonHighlights();
    }

    public event Action<TransportButton> TransportPressed;

    public void SetTransportState(RecordingState state)
    {
        if (_transportState == state)
            return;
        _transportState = state;
        RefreshTransport();
    }

    void PressTransport(int message)
    {
        SetButton(message, true);
        SetButton(message, false);
    }

    void RefreshTransport()
    {
        long now = _inputClock.ElapsedMilliseconds;
        for (int i = 0; i < Buttons.Length; i++)
        {
            int index = Array.IndexOf(TransportMessages, Buttons[i].Message);
            if (index < 0)
                continue;

            bool recording = index == (int)TransportButton.Record;
            bool active = _buttonsHeld[i] || _buttonHighlightUntil[i] > now ||
                (recording && _transportState == RecordingState.Recording) ||
                (index == (int)TransportButton.Play && _transportState == RecordingState.Playing);
            Color accent = recording ? Color.FromArgb(240, 131, 133) : Mint;
            Button button = _transportButtons[index];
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
        Array.Clear(_padsHeld, 0, _padsHeld.Length);
        Array.Clear(_knobs, 0, _knobs.Length);
        Array.Clear(_buttonsHeld, 0, _buttonsHeld.Length);
        Array.Clear(_buttonHighlightUntil, 0, _buttonHighlightUntil.Length);
        _highlightTimer.Stop();
        RefreshTransport();
        UpdateDisplay();
    }

    public void ResetWheels()
    {
        _pitch = PitchCenter;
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
        else if ((status & 0xF0) == 0xB0 && controller == 1)
            _modulation = value;
        else if (!_dawConnected && (status == 0xFA || status == 0xFC))
        {
            int message = status == 0xFA ? PlayMessage : StopMessage;
            PressTransport(message);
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
            Array.Clear(_knobs, 0, _knobs.Length);
        else if (kind == 0x90 || kind == 0x80)
        {
            if (_padLayout != FlkeyPads.PadLayout)
                return;
            int pad = FlkeyPads.ChannelRackPadIndex(controller);
            if (pad < 0)
                return;
            _padsHeld[pad] = kind == 0x90 && value > 0;
        }
        else if ((packed & 0xFF) == 0xBF && controller >= 0x15 && controller < 0x15 + _knobs.Length)
            _knobs[controller - 0x15] = value;
        else if (!SetButton(message, value > 0))
            return;
        Invalidate();
    }

    bool SetButton(int message, bool held)
    {
        for (int i = 0; i < Buttons.Length; i++)
        {
            if (Buttons[i].Message != message)
                continue;
            bool pressed = held && !_buttonsHeld[i];
            _buttonsHeld[i] = held;
            if (held && message != 0x0EBF) // Scale reports its enabled state.
                _buttonHighlightUntil[i] = _inputClock.ElapsedMilliseconds + 150;
            if (!held && _buttonHighlightUntil[i] > _inputClock.ElapsedMilliseconds)
                _highlightTimer.Start();

            int index = Array.IndexOf(TransportMessages, message);
            if (index >= 0)
            {
                if (pressed && TransportPressed != null)
                    TransportPressed((TransportButton)index);
                RefreshTransport();
            }
            return true;
        }
        return false;
    }

    void RefreshButtonHighlights()
    {
        RefreshTransport();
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
            int index = Array.IndexOf(TransportMessages, definition.Message);
            if (index < 0)
                continue;

            RectangleF bounds = definition.Bounds;
            _transportButtons[index].Bounds = Rectangle.Round(new RectangleF(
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

        PaintWheel(graphics, 31, "Pitch", _pitch / 16383f, _pitch != PitchCenter);
        PaintWheel(graphics, 104, "Modulation", _modulation / (float)MidiMax, _modulation != 0);
        PaintLabel(graphics, "Scale/Root", _buttonFont, Muted, 184, 77, 48, 16);
        PaintLabel(graphics, "Octave", _buttonFont, Muted, 184, 160, 48, 18);
        PaintLabel(graphics, "Page", _buttonFont, Muted, 278, 125, 102, 20);
        PaintLabel(graphics, "Mixer", _buttonFont, Muted, 882, 10, 48, 18);
        PaintLabel(graphics, "FLkey 37", _labelFont, Ink, 1038, 31, 126, 26);

        PaintWell(graphics, new RectangleF(278, 30, 102, 43), 6, Recess, Edge);
        PaintLabel(graphics, _deviceStatus, _displayFont, _dawConnected ? Mint : Muted, 282, 32, 94, 20);
        PaintLabel(graphics, _range, _displayFont, Ink, 282, 50, 94, 20);

        long now = _inputClock.ElapsedMilliseconds;
        for (int i = 0; i < Buttons.Length; i++)
        {
            PanelButton button = Buttons[i];
            if (Array.IndexOf(TransportMessages, button.Message) >= 0)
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
            PaintPad(graphics, x, 100, accent, _padsHeld[column]);
            PaintPad(graphics, x, 152, accent, _padsHeld[column + PadColumns]);
        }
        string potLabel = _dawConnected && receivedKnobs < _knobs.Length
            ? "Knobs  ·  " + receivedKnobs + "/" + _knobs.Length + " received"
            : "Pot Mode";
        PaintLabel(graphics, potLabel, _buttonFont, Muted, PadStart, 75, 410, 20);
        PaintLabel(graphics, _dawConnected && _padLayout == FlkeyPads.PadLayout ? "Channel Rack" : "Pad Mode", _buttonFont, Muted, PadStart, 198, 410, 20);
        graphics.Restore(state);
    }

    void PaintWheel(Graphics graphics, int x, string label, float position, bool active)
    {
        RectangleF slot = new RectangleF(x, 53, 37, 132);
        PaintWell(graphics, slot, 8, Recess, Edge);
        PaintWell(graphics, RectangleF.Inflate(slot, -7, -8), 5, Surface, Edge);
        float gripY = slot.Bottom - 19 - position * (slot.Height - 38);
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

    static void PaintPad(Graphics graphics, int x, int y, Color accent, bool held)
    {
        Color fill = Color.FromArgb(accent.R / 3, accent.G / 3, accent.B / 3);
        PaintWell(graphics, new RectangleF(x, y, 46, 46), 6, Recess, Edge);
        PaintWell(graphics, new RectangleF(x + 4, y + 4, 38, 38), 4, held ? accent : fill, accent);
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
            _transportHints.Dispose();
            _transportFont.Dispose();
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
