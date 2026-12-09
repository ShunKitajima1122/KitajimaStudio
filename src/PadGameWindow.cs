using System;
using System.Drawing;
using System.Windows.Forms;

abstract class PadGameWindow : Form
{
    protected readonly Piano Audio;
    protected readonly FlkeyPads Pads = new FlkeyPads();
    protected readonly Timer GameTimer = new Timer();
    protected readonly Label Score;
    protected readonly Label Status;
    readonly Func<string> _findKeyboard;
    readonly Timer _monitor = new Timer { Interval = 1500 };
    readonly Button _start;
    Button _activity;
    bool _padsOpen;
    bool _playing;

    protected PadGameWindow(string title, string instructions, Func<string> findKeyboard, Piano piano, int optionsHeight = 0)
    {
        Audio = piano;
        _findKeyboard = findKeyboard;
        Text = title;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(440, 234 + optionsHeight);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(20, 25, 34);
        ForeColor = Color.FromArgb(239, 242, 249);
        Font = new Font("Yu Gothic UI", 10);

        AddLabel(instructions, 20, 48);
        Score = AddLabel("", 72, 27);
        Status = AddLabel("「開始」を押してください。", 106, 57);
        _start = AddButton("開始", 200);
        _start.Click += (sender, args) => StartGame(BeginGame, true);
        AcceptButton = _start;
        Button close = AddButton("閉じる", 312);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;

        GameTimer.Tick += (sender, args) => RunGame(Advance);
        _monitor.Tick += (sender, args) =>
        {
            if (!Pads.IsPresent())
                DeviceDisconnected();
        };
    }

    Label AddLabel(string text, int top, int height)
    {
        Label label = new Label { Text = text };
        label.SetBounds(22, top, 396, height);
        Controls.Add(label);
        return label;
    }

    Button AddButton(string text, int left)
    {
        Button button = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(36, 45, 59) };
        button.FlatAppearance.BorderColor = Color.FromArgb(66, 82, 105);
        button.SetBounds(left, ClientSize.Height - 58, 106, 36);
        Controls.Add(button);
        return button;
    }

    protected abstract void BeginGame();
    protected abstract void Advance();
    protected abstract void PressPad(int pad);

    protected void AddActivityButton(string text, Action begin)
    {
        _activity = AddButton(text, 88);
        _activity.Click += (sender, args) => StartGame(begin, false);
    }

    protected void PreviewPads(Action draw)
    {
        RunSafely(() =>
        {
            ConnectPads();
            draw();
        });
    }

    void ConnectPads()
    {
        if (_padsOpen)
            return;
        Pads.Open(_findKeyboard(), Handle);
        Pads.Clear();
        _padsOpen = true;
        _monitor.Start();
    }

    void StartGame(Action begin, bool mainGame)
    {
        RunSafely(() =>
        {
            ConnectPads();
            SetPlaying(true);
            if (mainGame)
                _start.Text = "再挑戦";
            begin();
        });
    }

    protected virtual void SetPlaying(bool playing)
    {
        _playing = playing;
        _start.Enabled = !playing;
        if (_activity != null)
            _activity.Enabled = !playing;
    }

    void RunGame(Action action)
    {
        if (_playing)
            RunSafely(action);
    }

    void RunSafely(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException error)
        {
            StopGame(error.Message);
        }
    }

    protected void StopGame(string message, bool keepPadsOpen = false)
    {
        SetPlaying(false);
        GameTimer.Stop();
        Audio.Clear(Piano.PadGameChannel, true);
        if (!keepPadsOpen)
            ReleasePads();
        Status.Text = message;
    }

    void ReleasePads()
    {
        _monitor.Stop();
        _padsOpen = false;
        Pads.Dispose();
    }

    void DeviceDisconnected()
    {
        StopGame("FLkey との接続が切れました。USB を接続し直してください。");
    }

    protected override void WndProc(ref Message message)
    {
        if (Pads != null && Pads.OwnsInput(message.WParam))
        {
            if (message.Msg == MidiInput.Data || message.Msg == MidiInput.MoreData)
            {
                int packed = unchecked((int)message.LParam.ToInt64());
                int pad = FlkeyPads.PressedPad(packed);
                if (pad >= 0)
                    RunGame(() => PressPad(pad));
                else if ((packed & 0xFFFF) == 0x03BF && ((packed >> 16) & 0x7F) != FlkeyPads.PadLayout)
                    StopGame("FLkey のパッドモードが変わりました。ゲームを開始し直してください。");
            }
            else if (message.Msg == MidiInput.Closed)
                DeviceDisconnected();
        }
        base.WndProc(ref message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Audio.Clear(Piano.PadGameChannel, true);
            ReleasePads();
            GameTimer.Dispose();
            _monitor.Dispose();
        }
        base.Dispose(disposing);
    }
}
