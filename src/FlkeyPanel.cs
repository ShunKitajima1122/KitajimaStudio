using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

sealed class FlkeyPanel : Control
{
    const int PanelWidth = 1200;
    const int KeyboardTop = 246;
    const int KeyboardInset = 49;
    const int MinimumPanelHeight = 390;
    const int PadStart = 468;
    const int PadStep = 52;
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
        new PanelButton(184, 95, "Scale"),
        new PanelButton(184, 137, "+"),
        new PanelButton(184, 179, "−"),
        new PanelButton(278, 100, "Shift"),
        new PanelButton(332, 100, "Settings"),
        new PanelButton(278, 146, "◀"),
        new PanelButton(332, 146, "▶"),
        new PanelButton(278, 179, "Fixed\nChord", 26),
        new PanelButton(332, 179, "Note\nRepeat", 26),
        new PanelButton(412, 100, "▲\nPreset", 46),
        new PanelButton(412, 152, "Preset\n▼", 46),
        new PanelButton(882, 29, "▶"),
        new PanelButton(882, 57, "◀"),
        new PanelButton(882, 100, "▲\nChannel\nRack", 46),
        new PanelButton(882, 152, "Channel\nRack\n▼", 46),
        new PanelButton(957, 146, "Quantise"),
        new PanelButton(1010, 146, "Metronome"),
        new PanelButton(1063, 146, "Undo"),
        new PanelButton(1116, 146, "Redo"),
        new PanelButton(957, 179, "▶"),
        new PanelButton(1010, 179, "■"),
        new PanelButton(1063, 179, "●"),
        new PanelButton(1116, 179, "Score Log")
    };

    readonly Font _labelFont = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
    readonly Font _buttonFont = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    readonly Font _displayFont = new Font("Consolas", 12, FontStyle.Bold, GraphicsUnit.Pixel);
    readonly Keyboard _keys;
    string _deviceStatus;
    string _range;
    bool _connected;

    public FlkeyPanel(Keyboard keys)
    {
        _keys = keys;
        _keys.BackColor = Recess;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleName = "FLkey 37 コントロールパネル";
        Controls.Add(_keys);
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
        _deviceStatus = connected ? "CONNECTED" : "OFFLINE";
        _range = range;
        AccessibleDescription = "FLkey 37 · " + _deviceStatus + " · " + range;
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        float scale = PanelScale;
        int left = (int)Math.Round((Width - PanelWidth * scale) / 2 + KeyboardInset * scale);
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

        PaintWheel(graphics, 31, "Pitch");
        PaintWheel(graphics, 104, "Modulation");
        PaintLabel(graphics, "Scale/Root", _buttonFont, Muted, 184, 77, 48, 16);
        PaintLabel(graphics, "Octave", _buttonFont, Muted, 184, 160, 48, 18);
        PaintLabel(graphics, "Page", _buttonFont, Muted, 278, 125, 102, 20);
        PaintLabel(graphics, "Mixer", _buttonFont, Muted, 882, 10, 48, 18);
        PaintLabel(graphics, "FLkey 37", _labelFont, Ink, 1038, 31, 126, 26);

        PaintWell(graphics, new RectangleF(278, 30, 102, 43), 6, Recess, Edge);
        PaintLabel(graphics, _deviceStatus, _displayFont, _connected ? Mint : Muted, 282, 32, 94, 20);
        PaintLabel(graphics, _range, _displayFont, Ink, 282, 50, 94, 20);

        foreach (PanelButton button in Buttons)
        {
            PaintWell(graphics, button.Bounds, 5, Recess, Edge);
            PaintLabel(graphics, button.Label, _buttonFont,
                button.Label == "●" ? Color.FromArgb(240, 131, 133) : Ink,
                button.Bounds.X, button.Bounds.Y, button.Bounds.Width, button.Bounds.Height);
        }

        for (int column = 0; column < 8; column++)
        {
            int x = PadStart + PadStep * column;
            PaintKnob(graphics, x + 23);
            PaintPad(graphics, x, 100, PadAccents[column / 2]);
            PaintPad(graphics, x, 152, PadAccents[column / 2]);
        }
        PaintLabel(graphics, "Pot Mode", _buttonFont, Muted, PadStart, 75, 410, 20);
        PaintLabel(graphics, "Pad Mode", _buttonFont, Muted, PadStart, 198, 410, 20);
        graphics.Restore(state);
    }

    void PaintWheel(Graphics graphics, int x, string label)
    {
        RectangleF slot = new RectangleF(x, 53, 37, 132);
        PaintWell(graphics, slot, 8, Recess, Edge);
        PaintWell(graphics, RectangleF.Inflate(slot, -7, -8), 5, Surface, Edge);
        using (Pen grip = new Pen(Muted, 1.5f))
            for (int y = 109; y <= 129; y += 5)
                graphics.DrawLine(grip, x + 12, y, x + 25, y);
        PaintLabel(graphics, label, _buttonFont, Muted, x - 11, 187, 59, 18);
    }

    static void PaintKnob(Graphics graphics, int center)
    {
        using (SolidBrush fill = new SolidBrush(Recess))
        using (Pen rim = new Pen(Edge))
        using (Pen position = new Pen(Mint, 2))
        {
            graphics.FillEllipse(fill, center - 15, 33, 30, 30);
            graphics.DrawEllipse(rim, center - 15, 33, 30, 30);
            graphics.DrawLine(position, center, 37, center, 44);
        }
    }

    static void PaintPad(Graphics graphics, int x, int y, Color accent)
    {
        Color fill = Color.FromArgb(accent.R / 3, accent.G / 3, accent.B / 3);
        PaintWell(graphics, new RectangleF(x, y, 46, 46), 6, Recess, Edge);
        PaintWell(graphics, new RectangleF(x + 4, y + 4, 38, 38), 4, fill, accent);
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

        public PanelButton(int x, int y, string label, int height = 22)
        {
            Bounds = new RectangleF(x, y, 48, height);
            Label = label;
        }
    }
}
