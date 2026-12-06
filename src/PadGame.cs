using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

sealed class PadGame : Form
{
    enum Phase { Idle, BeforeRound, ShowingPad, BetweenPads, Answering, Missed }

    static readonly Color Cue = Color.FromArgb(0, 88, 255);
    static readonly Color Correct = Color.FromArgb(0, 210, 40);
    static readonly Color Wrong = Color.FromArgb(255, 0, 0);
    const int FirstPadNote = 60;
    const int PadNoteVelocity = 94;
    const int PadNoteHold = 125;
    readonly Piano _piano;
    readonly Func<string> _findKeyboard;
    readonly FlkeyPads _pads = new FlkeyPads();
    readonly Random _random = new Random();
    readonly List<int> _sequence = new List<int>();
    readonly Timer _timer = new Timer();
    readonly Timer _monitor = new Timer { Interval = 1500 };
    readonly Label _score;
    readonly Label _status;
    readonly Button _start;
    Phase _phase;
    int _shown;
    int _answered;
    int _cleared;
    int _lit = -1;

    public PadGame(Func<string> findKeyboard, Piano piano)
    {
        _findKeyboard = findKeyboard;
        _piano = piano;
        Text = "パッド記憶ゲーム";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(440, 234);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(20, 25, 34);
        ForeColor = Color.FromArgb(239, 242, 249);
        Font = new Font("Yu Gothic UI", 10);

        AddLabel("FLkey のパッドが光った順に、同じパッドを押してください。", 20, 43);
        _score = AddLabel("", 72, 27);
        _status = AddLabel("「開始」を押すと、最初のパッドが光ります。", 106, 57);

        _start = AddButton("開始", 200);
        _start.Click += (sender, args) => StartGame();
        AcceptButton = _start;
        Button close = AddButton("閉じる", 312);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;

        _timer.Tick += (sender, args) => Advance();
        _monitor.Tick += (sender, args) =>
        {
            if (!_pads.IsPresent())
                Stop("FLkey との接続が切れました。接続し直して「再挑戦」を押してください。");
        };
        UpdateScore();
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
        button.SetBounds(left, 176, 106, 36);
        Controls.Add(button);
        return button;
    }

    void StartGame()
    {
        try
        {
            _pads.Open(_findKeyboard(), Handle);
            _pads.Clear();
            _lit = -1;
            _sequence.Clear();
            _cleared = 0;
            _start.Enabled = false;
            _monitor.Start();
            NextRound();
        }
        catch (InvalidOperationException error)
        {
            Stop(error.Message);
        }
    }

    void NextRound()
    {
        _sequence.Add(_random.Next(FlkeyPads.Count));
        _shown = 0;
        _answered = 0;
        UpdateScore();
        _status.Text = "光る順番を覚えてください。";
        After(Phase.BeforeRound, 650);
    }

    void UpdateScore()
    {
        _score.Text = _sequence.Count == 0 ? "クリア 0" : "ラウンド " + _sequence.Count + "　｜　クリア " + _cleared;
    }

    void After(Phase phase, int milliseconds)
    {
        _phase = phase;
        _timer.Stop();
        _timer.Interval = milliseconds;
        _timer.Start();
    }

    void Advance()
    {
        _timer.Stop();
        try
        {
            SetLight(-1, Color.Black);
            switch (_phase)
            {
                case Phase.BeforeRound:
                case Phase.BetweenPads:
                    PlayPad(_sequence[_shown++], Cue);
                    After(Phase.ShowingPad, Math.Max(250, 500 - (_sequence.Count - 1) * 18));
                    break;
                case Phase.ShowingPad:
                    if (_shown < _sequence.Count)
                        After(Phase.BetweenPads, 200);
                    else
                    {
                        _phase = Phase.Answering;
                        ShowAnswerProgress();
                    }
                    break;
                case Phase.Answering:
                    if (_answered == _sequence.Count)
                        NextRound();
                    break;
                case Phase.Missed:
                    Stop("ゲーム終了。クリアしたラウンドは " + _cleared + " です。");
                    break;
            }
        }
        catch (InvalidOperationException error)
        {
            Stop(error.Message);
        }
    }

    void Answer(int pad)
    {
        if (_phase != Phase.Answering || _answered == _sequence.Count)
            return;

        try
        {
            if (pad != _sequence[_answered])
            {
                SetLight(pad, Wrong);
                _piano.Clear(Piano.PadGameChannel, false);
                _piano.Note(Piano.PadGameChannel, 43, 94, 220);
                _piano.Note(Piano.PadGameChannel, 44, 86, 220);
                _status.Text = "順番が違います。";
                After(Phase.Missed, 550);
                return;
            }

            PlayPad(pad, Correct);
            _answered++;
            if (_answered == _sequence.Count)
            {
                _cleared++;
                UpdateScore();
                _status.Text = "正解！ 次のラウンドでは順番が1つ増えます。";
                After(Phase.Answering, 450);
            }
            else
            {
                ShowAnswerProgress();
                After(Phase.Answering, 150);
            }
        }
        catch (InvalidOperationException error)
        {
            Stop(error.Message);
        }
    }

    void ShowAnswerProgress()
    {
        _status.Text = "同じ順に押してください。  " + _answered + " / " + _sequence.Count;
    }

    void PlayPad(int pad, Color color)
    {
        SetLight(pad, color);
        _piano.Note(Piano.PadGameChannel, FirstPadNote + pad, PadNoteVelocity, PadNoteHold);
    }

    void SetLight(int pad, Color color)
    {
        if (_lit >= 0)
            _pads.SetColor(_lit, Color.Black);
        _lit = pad;
        if (pad >= 0)
            _pads.SetColor(pad, color);
    }

    void Stop(string message)
    {
        _timer.Stop();
        _monitor.Stop();
        _phase = Phase.Idle;
        _piano.Clear(Piano.PadGameChannel, true);
        _pads.Dispose();
        _lit = -1;
        _status.Text = message;
        _start.Text = "再挑戦";
        _start.Enabled = true;
    }

    protected override void WndProc(ref Message message)
    {
        if (_pads != null && _pads.OwnsInput(message.WParam))
        {
            if (message.Msg == MidiInput.Data || message.Msg == MidiInput.MoreData)
            {
                int packed = unchecked((int)message.LParam.ToInt64());
                int pad = FlkeyPads.PressedPad(packed);
                if (pad >= 0)
                    Answer(pad);
                else if ((packed & 0xFFFF) == 0x03BF && ((packed >> 16) & 0x7F) != FlkeyPads.PadLayout)
                    Stop("FLkey のパッドモードが変わりました。「再挑戦」でゲームに戻れます。");
            }
            else if (message.Msg == MidiInput.Closed)
                Stop("FLkey との接続が切れました。接続し直して「再挑戦」を押してください。");
        }
        base.WndProc(ref message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _monitor.Dispose();
            _piano.Clear(Piano.PadGameChannel, true);
            _pads.Dispose();
        }
        base.Dispose(disposing);
    }
}
